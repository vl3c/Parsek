using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    // RecordingOptimizer.BodyFacts.RotationPeriod exists for the Mission Profile's measured
    // orbit tier (design-mission-profile.md 4.8.1). No optimizer rule may read it: the split
    // rules of a committed version must not move with a field they never had. The gate reads
    // the comment-stripped RecordingOptimizer*.cs text and allows exactly the declaration, the
    // stock table's helper and the live reader.
    public class BodyFactsRotationPeriodGateTests
    {
        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(Path.Combine(dir, "scripts")) && Directory.Exists(Path.Combine(dir, "Source")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException("repo root not found from " + AppContext.BaseDirectory);
        }

        private static string StripComments(string src)
        {
            src = Regex.Replace(src, @"/\*.*?\*/", "", RegexOptions.Singleline);
            return Regex.Replace(src, @"//[^\n]*", "");
        }

        internal static List<string> RotationPeriodSites()
        {
            string root = Path.Combine(RepoRoot(), "Source", "Parsek");
            var sites = new List<string>();
            foreach (string path in Directory.GetFiles(root, "RecordingOptimizer*.cs", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                string code = StripComments(File.ReadAllText(path));
                foreach (string line in code.Split('\n'))
                    if (Regex.IsMatch(line, @"\bRotationPeriod\b"))
                        sites.Add(Path.GetFileName(path) + ": " + Regex.Replace(line.Trim(), @"\s+", " "));
            }
            return sites;
        }

        [Fact]
        public void RotationPeriod_IsReadByNoOptimizerRule()
        {
            var expected = new List<string>
            {
                "RecordingOptimizer.BurnCuts.cs: internal double RotationPeriod;",
                "RecordingOptimizer.BurnCuts.cs: RotationPeriod = body.rotates ? body.rotationPeriod : double.NaN,",
                "RecordingOptimizer.BurnCuts.cs: RotationPeriod = rotationPeriod,",
            };
            expected.Sort(StringComparer.Ordinal);
            List<string> sites = RotationPeriodSites();
            sites.Sort(StringComparer.Ordinal);
            Assert.Equal(expected, sites);
        }

        [Fact]
        public void StockTable_CarriesStockRotationPeriods()
        {
            foreach (KeyValuePair<string, double> kv in MeasuredOrbitTests.StockRotationPeriods)
            {
                RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(kv.Key);
                Assert.True(f.Known, kv.Key);
                Assert.Equal(kv.Value, f.RotationPeriod);
            }
        }

        [Fact]
        public void UnknownBody_HasNoRotationPeriod()
        {
            Assert.Equal(0.0, RecordingOptimizer.StockBodyFacts("NotABody").RotationPeriod);
            Assert.False(RecordingOptimizer.StockBodyFacts("NotABody").Known);
        }
    }
}
