using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Manual measuring tool (todo RECORDINGS-TAB-SLOW-FIRST-FRAME): what the Recordings tab works
    /// out for a career of 550 recordings, piece by piece, for the parts that need no Unity. For
    /// each piece the first run (which includes the JIT), a repeated one, the bytes it allocates
    /// and the log lines it writes. The row pieces run over every recording, as in the first draw
    /// after the tab opens. Runs only with PARSEK_RECORDINGS_TAB_COST=1.
    /// It does not show the Unity Mono JIT, the Boehm GC, a log line's file write or a stock GUI
    /// call: read ratios, bytes and line counts, not milliseconds.
    /// </summary>
    [Collection("Sequential")]
    public class RecordingsTabFrameCostProbe : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread", BindingFlags.Public | BindingFlags.Static);
        private readonly ITestOutputHelper output;
        private int lines;

        public RecordingsTabFrameCostProbe(ITestOutputHelper output)
        {
            this.output = output;
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static long Allocated()
            => AllocatedBytesMethod == null ? -1 : (long)AllocatedBytesMethod.Invoke(null, null);

        private void Measure(string name, Action body)
        {
            const int repeats = 5;
            int linesBefore = lines;
            var watch = Stopwatch.StartNew();
            body();
            double firstMs = watch.Elapsed.TotalMilliseconds;
            int firstLines = lines - linesBefore;
            long bytesBefore = Allocated();
            watch.Restart();
            for (int i = 0; i < repeats; i++) body();
            double steadyMs = watch.Elapsed.TotalMilliseconds / repeats;
            output.WriteLine(string.Format(IC,
                "{0,-26} first {1,7:F2} ms {2,4} lines | steady {3,7:F3} ms {4,8} B",
                name, firstMs, firstLines, steadyMs, (Allocated() - bytesBefore) / repeats));
        }

        [Fact]
        [Trait("Category", "Manual")]
        public void MeasureTabPieces()
        {
            if (Environment.GetEnvironmentVariable("PARSEK_RECORDINGS_TAB_COST") != "1")
            {
                output.WriteLine("PARSEK_RECORDINGS_TAB_COST not set - skipped");
                return;
            }

            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            RealCareerShape.Install(5);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = l => lines++;
            var committed = RecordingStore.CommittedRecordings;
            double now = RealCareerShape.NowUT;
            var ui = new RecordingsTableUI(null);
            EffectiveState.RewindSlotClaims pass = null;
            int[] sorted = null;
            Dictionary<string, List<int>> folders = null, chains = null;
            output.WriteLine("recordings=" + committed.Count + " points=" + committed.Sum(r => r.Points.Count));

            var storage = new EffectiveState.RewindSlotClaims();
            Measure("unfinished flights", () =>
            {
                storage.Forget();
                pass = storage;
                UnfinishedFlightsGroup.ComputeMembers(pass);
            });
            Measure("sort", () => sorted = RecordingsTableUI.BuildSortedIndices(
                committed, RecordingsTableUI.SortColumn.LaunchTime, true, now));
            Measure("folder tree, built", () => RecordingsTableUI.BuildGroupTreeData(
                committed, sorted, out folders, out chains, out _, out _, out _));
            Measure("folder blocks, built", () =>
            {
                foreach (string f in folders.Keys)
                    ui.ResolveFolderDisplayBlocks(f, committed, folders, chains, out _);
            });
            var tree = new RecordingsTableUI.TreeModel();
            Measure("folder tree, kept", () =>
            {
                RecordingsTableUI.RefreshTree(tree, committed, sorted, RecordingsTableUI.SortColumn.LaunchTime, true, now,
                    null, null, null, null);
                foreach (string f in folders.Keys) ui.GetFolder(tree, f, committed);
            });
            Measure("section maps, every tree", () =>
            {
                foreach (RecordingTree t in RecordingStore.CommittedTrees)
                    RecordingsTableUI.BuildSectionMap(t.Id);
            });
            Measure("row stats", () =>
            {
                foreach (Recording r in committed)
                    RecordingStatsCalculator.ComputePeakStats(r, n => new double[] { 600000, 3.5e12 });
            });
            Measure("row visual kind", () =>
            {
                foreach (Recording r in committed) RecordingVisualClassifier.Classify(r, committed);
            });
            var texts = new Dictionary<Recording, RecordingsTableUI.RecordingRowTexts>();
            foreach (Recording r in committed) texts[r] = new RecordingsTableUI.RecordingRowTexts();
            var figures = new KeptRowTexts(ut => "Y1, D1");
            Measure("row texts", () =>
            {
                foreach (Recording r in committed)
                {
                    RecordingsTableUI.RecordingRowTexts t = texts[r];
                    RecordingsTableUI.RowName(t, r);
                    RecordingsTableUI.RowPhaseLabel(t, r);
                    RecordingsTableUI.RowStatus(t, r, null, "Landed", r.CachedStats ?? default(RecordingStats), null, null, "", null);
                    figures.Number(1);
                    figures.Date(r.StartUT);
                    figures.Duration(r.EndUT - r.StartUT);
                }
            });
            Measure("row status word", () =>
            {
                foreach (Recording r in committed)
                    RecordingsTableUI.ResolveRecordingStatusText(r, now, out _, out _);
            });
            Measure("row EVA parent", () =>
            {
                foreach (Recording r in committed) RecordingsTableUI.ResolveParentVesselName(r, committed);
            });
            Measure("row Rewind cell", () =>
            {
                foreach (Recording r in committed)
                {
                    RecordingsTableUI.ShouldShowForwardButton(r, now);
                    RecordingsTableUI.ShouldShowLegacyRewindButton(r, now, pass);
                    EffectiveState.IsChainMemberOfUnfinishedFlight(r, pass);
                }
            });
            Measure("row Re-Fly cell", () =>
            {
                foreach (Recording r in committed) RecordingsTableUI.ResolveReFlyColumnAction(r, pass);
            });
        }
    }
}
