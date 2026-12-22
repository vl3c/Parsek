using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Manual measurement of <c>ParsekScenario.SaveTreeRecordings</c> over a store shaped like
    /// the owner's career (todo SAVE-CLEAN-RECORDINGS-RECHECKED: 18 trees, 114 recordings, a
    /// ghost snapshot each, a vessel snapshot on half, about 1.4 MB of compressed .craft and
    /// 2.8 MB of .prec). Skips cleanly unless PARSEK_SAVE_BENCH_OUT names a file to append the
    /// timings to. Uses only APIs that predate the stamp so the same file measures a base build.
    /// </summary>
    [Collection("Sequential")]
    public class SaveGateBenchmarkTests : IDisposable
    {
        private readonly string saveRoot;

        public SaveGateBenchmarkTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = false;
            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-save-bench-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = null;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            try { Directory.Delete(saveRoot, true); } catch { }
        }

        private static ConfigNode BuildSnapshot(System.Random rng, string name, int parts)
        {
            var b = new VesselSnapshotBuilder().WithName(name);
            for (int p = 0; p < parts; p++)
            {
                b.AddPart(p % 3 == 0 ? "fuelTank" : (p % 3 == 1 ? "liquidEngine" : "structuralPanel1"));
                for (int m = 0; m < 4; m++)
                {
                    b.AddModuleToPart(p, "Module" + m.ToString(CultureInfo.InvariantCulture),
                        ("stagingEnabled", "True"),
                        ("value", rng.NextDouble().ToString("R", CultureInfo.InvariantCulture)),
                        ("other", rng.NextDouble().ToString("R", CultureInfo.InvariantCulture)),
                        ("persistentId", rng.Next().ToString(CultureInfo.InvariantCulture)));
                }
                b.AddResourceToPart(p, "LiquidFuel", rng.NextDouble() * 100.0, 100.0);
            }
            return b.Build();
        }

        [Fact]
        [Trait("Category", "Manual")]
        public void Manual_SaveTreeRecordings_CareerShapedStore()
        {
            string outPath = Environment.GetEnvironmentVariable("PARSEK_SAVE_BENCH_OUT");
            if (string.IsNullOrEmpty(outPath))
                return; // env unset -> skip cleanly (CI-safe)

            var rng = new System.Random(1234);
            var all = new List<Recording>();
            int recIndex = 0;
            for (int t = 0; t < 18; t++)
            {
                string treeId = "bench_tree_" + t.ToString(CultureInfo.InvariantCulture);
                int count = t < 6 ? 7 : 6; // 6*7 + 12*6 = 114
                var tree = new RecordingTree { Id = treeId, TreeName = treeId };
                for (int r = 0; r < count; r++, recIndex++)
                {
                    var rec = new Recording
                    {
                        RecordingId = "bench" + recIndex.ToString("D4", CultureInfo.InvariantCulture),
                        TreeId = treeId,
                        VesselName = "Bench " + recIndex.ToString(CultureInfo.InvariantCulture),
                        RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                        RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                        FilesDirty = true,
                    };
                    for (int i = 0; i < 400; i++)
                    {
                        rec.Points.Add(new TrajectoryPoint
                        {
                            ut = 1000.0 + i * 2.0 + rng.NextDouble(),
                            latitude = rng.NextDouble() * 10.0, longitude = rng.NextDouble() * 10.0,
                            altitude = 1000.0 + rng.NextDouble() * 70000.0, bodyName = "Kerbin",
                            rotation = new Quaternion((float)rng.NextDouble(), 0f, 0f, 1f),
                            velocity = new Vector3((float)rng.NextDouble(), (float)rng.NextDouble(), 0f),
                        });
                    }
                    rec.ExplicitStartUT = rec.Points[0].ut;
                    rec.ExplicitEndUT = rec.Points[rec.Points.Count - 1].ut;
                    rec.GhostVisualSnapshot = BuildSnapshot(rng, "Ghost " + recIndex, 24);
                    rec.GhostSnapshotMode = GhostSnapshotMode.Separate;
                    if (recIndex % 2 == 0)
                        rec.VesselSnapshot = BuildSnapshot(rng, "Vessel " + recIndex, 24);
                    if (r == 0) tree.RootRecordingId = rec.RecordingId;
                    tree.AddOrReplaceRecording(rec);
                    RecordingStore.AddCommittedInternal(rec);
                    all.Add(rec);
                }
                tree.RebuildBackgroundMap();
                RecordingStore.AddCommittedTreeForTesting(tree);
            }

            var sb = new StringBuilder();
            var sw = Stopwatch.StartNew();
            ParsekScenario.SaveTreeRecordings(new ConfigNode("PARSEK_SCENARIO"));
            sb.AppendLine("initial write: " + sw.ElapsedMilliseconds + " ms");

            // Age every file the way a real career's files are (written long ago).
            long craftBytes = 0, precBytes = 0;
            DateTime old = DateTime.UtcNow.AddDays(-1);
            foreach (string f in Directory.GetFiles(saveRoot, "*", SearchOption.AllDirectories))
            {
                File.SetLastWriteTimeUtc(f, old);
                if (f.EndsWith(".craft", StringComparison.Ordinal)) craftBytes += new FileInfo(f).Length;
                if (f.EndsWith(".prec", StringComparison.Ordinal)) precBytes += new FileInfo(f).Length;
            }
            sb.AppendLine("recordings=" + all.Count + " craftBytes=" + craftBytes + " precBytes=" + precBytes);

            for (int i = 1; i <= 6; i++)
            {
                sw.Restart();
                ParsekScenario.SaveTreeRecordings(new ConfigNode("PARSEK_SCENARIO"));
                sb.AppendLine("clean save " + i + ": " + sw.ElapsedMilliseconds + " ms");
            }
            foreach (Recording rec in all)
                Assert.False(rec.FilesDirty);

            File.AppendAllText(outPath, sb.ToString());
        }
    }
}
