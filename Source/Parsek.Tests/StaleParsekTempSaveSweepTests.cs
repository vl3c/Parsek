using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// PARSEK-TEMP-SAVES-NEVER-SWEPT: a crash leaves Parsek's save-root temp saves
    /// (<c>Parsek_Rewind_*</c> from a Re-Fly invocation, <c>Parsek_TempRP_*</c> from
    /// rewind-point authoring, <c>parsek_rw_*</c> from a plain rewind) with their
    /// <c>.loadmeta</c>. The cold load sweeps all three, never the file a pending Re-Fly
    /// still needs, and never anything else in the save root.
    /// </summary>
    [Collection("Sequential")]
    public class StaleParsekTempSaveSweepTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string root;

        public StaleParsekTempSaveSweepTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            root = Path.Combine(Path.GetTempPath(), "parsek-tempsave-sweep-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            try { Directory.Delete(root, true); } catch { }
        }

        private string Touch(string name)
        {
            string path = Path.Combine(root, name);
            File.WriteAllText(path, "x");
            return path;
        }

        [Theory]
        [InlineData("Parsek_Rewind_abc123.sfs", true)]
        [InlineData("Parsek_Rewind_abc123.loadmeta", true)]
        [InlineData("Parsek_TempRP_rp_1.sfs", true)]
        [InlineData("Parsek_TempRP_rp_1.loadmeta", true)]
        [InlineData("parsek_rw_1234.sfs", true)]
        [InlineData("Parsek_Rewind_abc123.SFS", true)]
        [InlineData("persistent.sfs", false)]
        [InlineData("quicksave.sfs", false)]
        [InlineData("persistent.loadmeta", false)]
        [InlineData("parsek_rewind_abc.sfs", false)]
        [InlineData("Parsek_Rewind_abc123.sfs.tmp", false)]
        [InlineData("Parsek_Rewind_abc123.craft", false)]
        [InlineData("MyParsek_Rewind_x.sfs", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsStaleParsekTempSaveFileName_MatchesOnlyTheThreePrefixesWithSaveExtensions(
            string name, bool expected)
        {
            Assert.Equal(expected, ParsekScenario.IsStaleParsekTempSaveFileName(name));
        }

        [Fact]
        public void Sweep_DeletesEveryPrefixAndItsLoadMeta_LeavesTheRest()
        {
            string[] stale =
            {
                Touch("Parsek_Rewind_s1.sfs"), Touch("Parsek_Rewind_s1.loadmeta"),
                Touch("Parsek_TempRP_rp1.sfs"), Touch("Parsek_TempRP_rp1.loadmeta"),
                Touch("parsek_rw_99.sfs"),
            };
            string[] keep =
            {
                Touch("persistent.sfs"), Touch("persistent.loadmeta"),
                Touch("quicksave.sfs"), Touch("Parsek_Rewind_s1.craft"),
            };
            Directory.CreateDirectory(Path.Combine(root, "Parsek", "RewindPoints"));
            string nested = Path.Combine(root, "Parsek", "RewindPoints", "Parsek_TempRP_rp2.sfs");
            File.WriteAllText(nested, "x");

            int deleted = ParsekScenario.SweepStaleParsekTempSaves(root, null);

            Assert.Equal(5, deleted);
            foreach (string p in stale)
                Assert.False(File.Exists(p), p);
            foreach (string p in keep)
                Assert.True(File.Exists(p), p);
            Assert.True(File.Exists(nested), "the sweep is top level only");
            Assert.Contains(logLines, l => l.Contains("[Scenario]")
                && l.Contains("Swept stale Parsek temp saves from the save root: deleted=5 keptForPendingReFly=0 failed=0"));
            Assert.Contains(logLines, l => l.Contains("[Scenario]")
                && l.Contains("Deleted stale Parsek temp save 'Parsek_TempRP_rp1.loadmeta'"));
        }

        [Fact]
        public void Sweep_KeepsThePendingReFlyTempAndItsLoadMeta()
        {
            string pending = Touch("Parsek_Rewind_live.sfs");
            string pendingMeta = Touch("Parsek_Rewind_live.loadmeta");
            string stale = Touch("Parsek_Rewind_old.sfs");

            int deleted = ParsekScenario.SweepStaleParsekTempSaves(root, pending);

            Assert.Equal(1, deleted);
            Assert.True(File.Exists(pending));
            Assert.True(File.Exists(pendingMeta));
            Assert.False(File.Exists(stale));
            Assert.Contains(logLines, l => l.Contains("[Scenario]")
                && l.Contains("deleted=1 keptForPendingReFly=2 failed=0"));
        }

        [Fact]
        public void Sweep_NothingToSweep_LogsNothing()
        {
            Touch("persistent.sfs");

            Assert.Equal(0, ParsekScenario.SweepStaleParsekTempSaves(root, null));
            Assert.DoesNotContain(logLines, l => l.Contains("Swept stale Parsek temp saves"));
        }

        [Fact]
        public void Sweep_MissingOrEmptyDirectory_ReturnsZero()
        {
            Assert.Equal(0, ParsekScenario.SweepStaleParsekTempSaves(Path.Combine(root, "nope"), null));
            Assert.Equal(0, ParsekScenario.SweepStaleParsekTempSaves(null, null));
            Assert.Equal(0, ParsekScenario.SweepStaleParsekTempSaves("", null));
        }

        [Fact]
        public void ColdLoad_CallsTheSweep_ProtectingThePendingReFlyTemp()
        {
            string text = SourceScanText.StripCSharpComments(ParsekScenarioSourceFiles.ReadAll(
                ParsekScenarioOnLoadCharacterizationTests.ParsekSourceRoot()));
            int start = text.IndexOf("void LoadExternalFiles(", StringComparison.Ordinal);
            Assert.True(start >= 0, "LoadExternalFiles not found");
            int next = text.IndexOf("SweepStaleParsekTempSaves(", start, StringComparison.Ordinal);
            int end = text.IndexOf("\n        }\n", start, StringComparison.Ordinal);
            Assert.True(next > start && (end < 0 || next < end),
                "LoadExternalFiles must call SweepStaleParsekTempSaves");
            string call = text.Substring(next, text.IndexOf(';', next) - next);
            Assert.Contains("RewindInvokeContext.Pending", call);
            Assert.Contains("RewindInvokeContext.TempQuicksavePath", call);
        }
    }
}
