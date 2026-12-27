using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Manual measuring tool (todo MISSIONS-WINDOW-REBUILDS-EVERY-FRAME): what the Missions
    /// window's per-frame rebuild costs. Loads every committed fixture tree, then for each
    /// tree runs what <c>MissionsWindowUI.GetMissionView</c>, <c>GetCompositionRoots</c>,
    /// <c>GetVesselRows</c> and <c>GetSummaryFacts</c> rebuild on the first lookup of every
    /// frame (the vessel names are cached across frames in production and are built once
    /// here; the KSP date strings are left out). Prints the time and bytes per tree and per
    /// frame, and what a steady frame of the cross-frame cache costs instead (the key check:
    /// <c>MissionsWindowUI.TreesFingerprint</c> over every tree). Runs only with
    /// PARSEK_MISSIONS_FRAME_COST=1.
    /// It does not show the Unity Mono JIT or Boehm GC: read ratios and bytes, not milliseconds.
    /// </summary>
    [Collection("Sequential")]
    public class MissionsWindowFrameCostProbe : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread", BindingFlags.Public | BindingFlags.Static);
        private readonly ITestOutputHelper output;

        public MissionsWindowFrameCostProbe(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = false;
            MissionStructureBuilder.SuppressLogging = false;
        }

        private static long Allocated()
            => AllocatedBytesMethod == null ? -1 : (long)AllocatedBytesMethod.Invoke(null, null);

        [Fact]
        [Trait("Category", "Manual")]
        public void MeasurePerFrameRebuild()
        {
            if (Environment.GetEnvironmentVariable("PARSEK_MISSIONS_FRAME_COST") != "1")
            {
                output.WriteLine("PARSEK_MISSIONS_FRAME_COST not set - skipped");
                return;
            }

            var trees = new List<RecordingTree>();
            foreach (string fixture in FixtureCorpus.FixturesWithTrees())
                trees.AddRange(StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1));

            MissionCompositionBuilder.SuppressLogging = true;
            var names = new Dictionary<string, Dictionary<string, string>>();
            var partners = new Dictionary<string, HashSet<string>>();
            var index = MissionVesselNaming.LaunchIndex.Build(trees);
            foreach (RecordingTree t in trees)
            {
                var p = new HashSet<string>(StringComparer.Ordinal);
                names[t.Id] = MissionVesselNaming.Build(t, MissionStructureBuilder.BuildForDisplay(t),
                    index, id => "M " + id, out MissionVesselNaming.Tally _, null, p);
                partners[t.Id] = p;
            }

            // Warm up the JIT.
            foreach (RecordingTree t in trees) RebuildLikeOneFrame(t, names[t.Id], partners[t.Id]);

            const int frames = 20;
            var perTree = new List<(string id, int recs, double ms, long bytes)>();
            double totalMs = 0;
            long totalBytes = 0;
            foreach (RecordingTree t in trees)
            {
                long b0 = Allocated();
                var sw = Stopwatch.StartNew();
                for (int f = 0; f < frames; f++)
                    RebuildLikeOneFrame(t, names[t.Id], partners[t.Id]);
                sw.Stop();
                long bytes = (Allocated() - b0) / frames;
                double ms = sw.Elapsed.TotalMilliseconds / frames;
                perTree.Add((t.Id, t.Recordings.Count, ms, bytes));
                totalMs += ms;
                totalBytes += bytes;
            }

            // A steady frame with the cross-frame cache: only the key check runs.
            MissionsWindowUI.TreesFingerprint(trees, null);
            const int keyFrames = 1000;
            long k0 = Allocated();
            var ksw = Stopwatch.StartNew();
            for (int f = 0; f < keyFrames; f++)
                MissionsWindowUI.TreesFingerprint(trees, null);
            ksw.Stop();
            double keyMs = ksw.Elapsed.TotalMilliseconds / keyFrames;
            long keyBytes = (Allocated() - k0) / keyFrames;
            string keyLine = string.Format(IC, "steady frame key check (cached): {0:F4} ms, {1} bytes", keyMs, keyBytes);
            output.WriteLine(keyLine);

            perTree.Sort((a, b) => b.bytes.CompareTo(a.bytes));
            output.WriteLine(string.Format(IC, "trees={0} frame (all trees drawn once): {1:F3} ms, {2} bytes",
                trees.Count, totalMs, totalBytes));
            output.WriteLine(string.Format(IC, "mean per tree: {0:F4} ms, {1} bytes",
                totalMs / trees.Count, totalBytes / trees.Count));
            for (int i = 0; i < Math.Min(10, perTree.Count); i++)
                output.WriteLine(string.Format(IC, "  tree={0} recordings={1} {2:F4} ms {3} bytes",
                    perTree[i].id, perTree[i].recs, perTree[i].ms, perTree[i].bytes));
            string results = Environment.GetEnvironmentVariable("PARSEK_MISSIONS_FRAME_COST_RESULTS");
            if (!string.IsNullOrEmpty(results))
            {
                var lines = new List<string>
                {
                    string.Format(IC, "trees={0} frame: {1:F3} ms {2} bytes; per tree {3:F4} ms {4} bytes",
                        trees.Count, totalMs, totalBytes, totalMs / trees.Count, totalBytes / trees.Count),
                    keyLine,
                };
                foreach (var r in perTree)
                    lines.Add(string.Format(IC, "tree={0} recordings={1} ms={2:F4} bytes={3}",
                        r.id, r.recs, r.ms, r.bytes));
                System.IO.File.WriteAllLines(results, lines);
            }
        }

        /// <summary>
        /// What the Rewatch buttons' disk check costs a pass (todo LIST-WINDOW-HITCH-EVERY-5-S):
        /// a save folder of 550 recordings, read whole in one pass as the window did every 5 s,
        /// and in the steps it takes now. A Windows disk is many times slower for each file.
        /// </summary>
        [Fact]
        [Trait("Category", "Manual")]
        public void MeasureRewatchDiskCheck()
        {
            if (Environment.GetEnvironmentVariable("PARSEK_MISSIONS_FRAME_COST") != "1")
            {
                output.WriteLine("PARSEK_MISSIONS_FRAME_COST not set - skipped");
                return;
            }

            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "parsek_diskcost_" + Guid.NewGuid().ToString("N"));
            string recordings = System.IO.Path.Combine(root, "Parsek", "Recordings");
            System.IO.Directory.CreateDirectory(recordings);
            try
            {
                for (int i = 0; i < 550; i++)
                    foreach (string end in new[] { ".prec", "_vessel.craft", "_ghost.craft" })
                        System.IO.File.WriteAllBytes(
                            System.IO.Path.Combine(recordings, Guid.NewGuid().ToString("N") + end), new byte[100]);
                var watch = Stopwatch.StartNew();
                var facts = new RewatchDiskFacts(f => f);
                for (int run = 0; run < 3; run++)
                {
                    facts.Reset();
                    watch.Restart();
                    facts.ReadWhole(root, 0f);
                    output.WriteLine(string.Format(IC, "one pass, whole folder: {0:F2} ms, {1} bytes",
                        watch.Elapsed.TotalMilliseconds, facts.FolderBytes));
                }
                for (int run = 0; run < 3; run++)
                {
                    facts.Reset();
                    double longest = 0, sum = 0;
                    int passes = 0, frame = 0;
                    while (facts.FolderBytes < 550 * 3 * 100)
                    {
                        watch.Restart();
                        facts.Step(root, 0f, ++frame);
                        double ms = watch.Elapsed.TotalMilliseconds;
                        longest = Math.Max(longest, ms);
                        sum += ms;
                        passes++;
                    }
                    output.WriteLine(string.Format(IC, "in steps: longest pass {0:F2} ms, {1} passes, {2:F2} ms in all",
                        longest, passes, sum));
                }
            }
            finally
            {
                System.IO.Directory.Delete(root, true);
            }
        }

        private static void RebuildLikeOneFrame(RecordingTree tree,
            Dictionary<string, string> vesselNames, HashSet<string> partnerLegs)
        {
            MissionStructure structure = MissionStructureBuilder.BuildForDisplay(tree);
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
            List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);
            MissionVesselRowBuilder.BuildForMission(roots, structure, view, vesselNames, partnerLegs);
            var facts = MissionPresentation.ComputeSummaryFacts(structure, view, roots, partnerLegs);
            string primaryHeadId = roots.Count > 0 && roots[0] != null ? roots[0].OwnerHeadId : null;
            facts.BodyPath = MissionPresentation.BuildBodyPathText(
                MissionsWindowUI.CollectMainLineBodySequences(tree, view, primaryHeadId));
            facts.DetailTooltip = MissionPresentation.BuildSummaryDetailTooltip(
                "Y1 D1", "Y1 D2", facts.VesselCount, facts.CrewNames);
        }
    }
}
