using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Cold load that ends a Mission Rewatch (todo REWATCH-RETURN-READS-EVERY-RECORDING): its
    /// snapshots are taken apart by <see cref="ConfigNodeTextReader"/>, which gives stock's own
    /// tree or refuses; nothing else about the load differs, so a file the visit changed or lost, a
    /// save that names other data and another save are read as in any Cold load.
    /// </summary>
    [Collection("Sequential")]
    public class RewatchReturnReadTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;

        public RewatchReturnReadTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = false;
            SnapshotQuickRead.ResetForTesting();
            saveRoot = NewSaveRoot();
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        public void Dispose()
        {
            SnapshotQuickRead.ResetForTesting();
            SidecarVersionResolution.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = null;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            try { Directory.Delete(saveRoot, true); } catch { }
        }

        private static string NewSaveRoot()
        {
            string dir = Path.Combine(Path.GetTempPath(), "parsek-rewatch-return-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        // ---- the text reader against stock ----

        private static string FirstDifference(ConfigNode a, ConfigNode b, string path)
        {
            path += "/" + a.name;
            if (a.name != b.name || a.id != b.id || a.comment != b.comment)
                return path + ": node name, id or comment";
            if (a.values.Count != b.values.Count || a.nodes.Count != b.nodes.Count)
                return path + ": number of values or nodes";
            for (int i = 0; i < a.values.Count; i++)
                if (a.values[i].name != b.values[i].name || a.values[i].value != b.values[i].value
                    || a.values[i].comment != b.values[i].comment)
                    return path + ": value " + i + " '" + a.values[i].name + "'";
            for (int i = 0; i < a.nodes.Count; i++)
            {
                string child = FirstDifference(a.nodes[i], b.nodes[i], path);
                if (child != null)
                    return child;
            }
            return null;
        }

        /// <summary>The reader either refuses or gives the tree stock's parser gives, which a
        /// stock copy leaves as it is. Returns whether it read the text.</summary>
        private static bool ReadsLikeStock(string text)
        {
            if (!ConfigNodeTextReader.TryRead(text, out ConfigNode quick))
            {
                Assert.Null(quick);
                return false;
            }
            ConfigNode stock = ConfigNode.Parse(text);
            Assert.True(FirstDifference(stock, quick, "") == null, FirstDifference(stock, quick, "") + " in: " + text);
            ConfigNode copy = quick.CreateCopy();
            Assert.True(FirstDifference(quick, copy, "") == null, "a copy differs, in: " + text);
            return true;
        }

        [Fact]
        public void EverySnapshotShapeOfTheCommittedSaves_ReadsAsStockReadsIt()
        {
            // One file of each length: the saves hold many copies of the same flight.
            var lengths = new HashSet<long>();
            int read = 0, refused = 0;
            foreach (string path in Directory.GetFiles(FixtureSaves(), "*.craft", SearchOption.AllDirectories)
                .Where(p => p.Contains("Recordings")).OrderBy(p => p, StringComparer.Ordinal))
            {
                if (read >= 60 || !lengths.Add(new FileInfo(path).Length / 200))
                    continue;
                SnapshotQuickRead.BeginColdLoad(rewatchReturn: false);
                if (!SnapshotSidecarCodec.TryLoad(path, out ConfigNode stock, out _))
                    continue;
                SnapshotQuickRead.BeginColdLoad(rewatchReturn: true);
                Assert.True(SnapshotSidecarCodec.TryLoad(path, out ConfigNode quick, out _));
                string difference = FirstDifference(stock, quick, "");
                Assert.True(difference == null, path + difference);
                read += SnapshotQuickRead.QuickCount;
                refused += SnapshotQuickRead.StockCount;
            }
            Assert.True(read >= 30, "read " + read + ", refused " + refused);
            // A few hold a trade mark sign in an experiment's title, which goes to stock.
            Assert.True(refused <= read / 10, "read " + read + ", refused " + refused);
        }

        private static string FixtureSaves() => Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "harness", "fixtures", "saves"));

        [Theory]
        [InlineData("")]
        [InlineData("\n\r\n  \t\n")]
        [InlineData("A\n{\n}\n")]
        [InlineData("A\r\n{\r\n\tx = 1\r\n}\r\n")]
        [InlineData("A\n\n{\n\n x=1 = 2 \n =\n = v\n n =\n}")]
        [InlineData("a = 1\nA\n{\n\tB\n\t{\n\t}\n\tB\n\t{\n\t\tk = v w\n\t}\n}\nb = 2\n")]
        [InlineData("url = Squad/Flags/default\n")]
        [InlineData("t = - ' ( ) [ ] , ; : ! ~\n")]
        public void PlainText_IsRead_AsStockReadsIt(string text)
        {
            Assert.True(ReadsLikeStock(text));
        }

        [Theory]
        [InlineData("A { }\n")]
        [InlineData("A {\n}\n")]
        [InlineData("A\n{ x = 1\n}\n")]
        [InlineData("{\n}\n")]
        [InlineData("A\n{\n}\n}\nb = 2\n")]
        [InlineData("A\n{\n")]
        [InlineData("A\n")]
        [InlineData("A\nB\n{\n}\n")]
        [InlineData("A\nx = 1\n{\n}\n")]
        [InlineData("A (7)\n{\n}\n")]
        [InlineData("A B\n{\n}\n")]
        [InlineData("x = 1 // why\n")]
        [InlineData("// x = 1\n")]
        [InlineData("x = a\tb\n")]
        [InlineData("x\ty = a\n")]
        [InlineData("x = \u00D8rsted\n")]
        [InlineData("x = a\u0001b\n")]
        [InlineData("x = a/-/b\n")]
        public void AnythingElse_IsLeftToStock(string text)
        {
            Assert.False(ConfigNodeTextReader.TryRead(text, out ConfigNode root));
            Assert.Null(root);
        }

        [Fact]
        public void EveryPrintableCharacter_InEveryPlace_IsReadAsStockReadsIt_OrRefused()
        {
            // The culture's search is stock's; each character stands alone, doubled and inside "//".
            int read = 0;
            for (int c = 0; c <= '~'; c++)
            {
                if (c == '\n' || c == '\r')
                    continue;
                string s = ((char)c).ToString();
                foreach (string piece in new[] { s, s + s, "/" + s + "/", "a" + s, s + "a", "a" + s + "b" })
                {
                    if (ReadsLikeStock("x = " + piece + "\n")) read++;
                    if (ReadsLikeStock(piece + " = 1\n")) read++;
                    if (ReadsLikeStock(piece + "\n{\n}\n")) read++;
                    if (ReadsLikeStock("A\n{\n" + piece + "\n}\n")) read++;
                }
            }
            Assert.True(read > 1000, "read " + read);
        }

        [Fact]
        public void RandomLines_AreReadAsStockReadsThem_OrRefused()
        {
            var random = new System.Random(20261227);
            string[] lines =
            {
                "A", "{", "}", "x = 1", "x = 1", " y=2 ", "\tB", "\t{", "\t}", "=", "", "A (1)", "a / b = c / d",
                "z = //", "C{", "}}", "k = {v}", "\u00E9 = 1",
            };
            int read = 0;
            for (int n = 0; n < 4000; n++)
            {
                var text = new StringBuilder();
                int depth = 0;
                int count = random.Next(1, 9);
                // Half of the texts are built well formed, so enough of them are read.
                bool wellFormed = n % 2 == 0;
                for (int i = 0; i < count; i++)
                {
                    if (!wellFormed)
                    {
                        text.Append(lines[random.Next(lines.Length)]).Append('\n');
                    }
                    else if (random.Next(3) == 0)
                    {
                        text.Append("N").Append(i).Append("\n{\n");
                        depth++;
                    }
                    else if (depth > 0 && random.Next(3) == 0)
                    {
                        text.Append("}\n");
                        depth--;
                    }
                    else
                    {
                        text.Append("v").Append(i).Append(" = ").Append(random.Next()).Append('\n');
                    }
                }
                while (depth-- > 0)
                    text.Append("}\n");
                if (ReadsLikeStock(text.ToString()))
                    read++;
            }
            Assert.True(read >= 2000, "read " + read);
        }

        // ---- the load ----

        private static ConfigNode Snapshot(string name, params string[] parts)
        {
            var builder = new VesselSnapshotBuilder().WithName(name);
            foreach (string part in parts)
                builder.AddPart(part);
            return builder.Build();
        }

        private static string Prec(string id) =>
            RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(id));
        private static string Vessel(string id) =>
            RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(id));
        private static string Ghost(string id) =>
            RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildGhostSnapshotRelativePath(id));

        private static void Age(string id)
        {
            DateTime old = DateTime.UtcNow.AddHours(-1);
            foreach (string path in new[] { Prec(id), Vessel(id), Ghost(id) })
                if (File.Exists(path))
                    File.SetLastWriteTimeUtc(path, old);
        }

        /// <summary>A recording with its files on disk, as the save before the visit left it.</summary>
        private static Recording Written(string id, string ship, double altitude)
        {
            var rec = new Recording
            {
                RecordingId = id,
                TreeId = "tree",
                VesselName = ship,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                SidecarEpoch = 1,
                FilesDirty = true,
                VesselSnapshot = Snapshot(ship, "mk1pod.v2", "fuelTankSmallFlat"),
                GhostVisualSnapshot = Snapshot(ship + " ghost", "mk1pod.v2"),
                GhostSnapshotMode = GhostSnapshotMode.Separate,
            };
            for (int i = 0; i < 6; i++)
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = 100.0 + i * 10.0, altitude = altitude, bodyName = "Kerbin",
                    rotation = Quaternion.identity, velocity = Vector3.zero,
                });
            rec.ExplicitStartUT = 100.0;
            rec.ExplicitEndUT = 150.0;
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec));
            Age(id);
            return rec;
        }

        /// <summary>The recording as the save's own node names it, with nothing read from its files.</summary>
        private static Recording AsNamedByTheSave(Recording written)
        {
            var rec = new Recording
            {
                RecordingId = written.RecordingId,
                TreeId = written.TreeId,
                VesselName = written.VesselName,
                RecordingFormatVersion = written.RecordingFormatVersion,
                RecordingSchemaGeneration = written.RecordingSchemaGeneration,
                SidecarEpoch = written.SidecarEpoch,
                GhostSnapshotMode = written.GhostSnapshotMode,
            };
            SidecarVersions.CopyHashes(rec, written);
            Assert.False(string.IsNullOrEmpty(rec.PrecHash));
            return rec;
        }

        /// <summary>Reads as the return's Cold load does: every store reset, the named versions resolved.</summary>
        private static bool LoadAfterTheVisit(Recording named)
        {
            RecordingStore.ResetSaveScopedStateForLoad(out _);
            SidecarVersionResolution.BeginForTesting(new Dictionary<string, int> { [named.RecordingId] = 1 });
            SnapshotQuickRead.BeginColdLoad(rewatchReturn: true);
            try
            {
                return RecordingSidecarStore.LoadRecordingFiles(named);
            }
            finally
            {
                SidecarVersionResolution.End("test");
                SnapshotQuickRead.End();
            }
        }

        private static string PartsOf(ConfigNode snapshot) =>
            string.Join(",", snapshot.GetNodes("PART").Select(p => p.GetValue("name")).ToArray());

        [Fact]
        public void Return_ReadsWhatAnyColdLoadReads_AndTheNextSaveReadsNoFile()
        {
            Recording written = Written("a", "Ship", 1000.0);
            Recording loaded = AsNamedByTheSave(written);
            Assert.True(LoadAfterTheVisit(loaded), loaded.SidecarLoadFailureReason);

            Assert.Null(FirstDifference(written.VesselSnapshot, loaded.VesselSnapshot, ""));
            Assert.Null(FirstDifference(written.GhostVisualSnapshot, loaded.GhostVisualSnapshot, ""));
            Assert.Equal(written.Points.Select(p => p.altitude), loaded.Points.Select(p => p.altitude));
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]")
                && l.Contains("Snapshot texts read after the rewatch: quick=2 stock=0"));

            long reads = SidecarVerifiedStamps.PayloadReads;
            Assert.True(RecordingSidecarStore.AreRecordingFilesCurrentForSave(loaded, out string reason), reason);
            Assert.Equal(reads, SidecarVerifiedStamps.PayloadReads);
        }

        [Fact]
        public void FileChangedDuringTheVisit_IsNotTakenForTheOneTheSaveNames()
        {
            Recording written = Written("a", "Ship", 1000.0);
            Recording named = AsNamedByTheSave(written);
            Assert.True(LoadAfterTheVisit(named), named.SidecarLoadFailureReason);

            // The visit wrote another ship over the snapshot, at the old time.
            DateTime time = File.GetLastWriteTimeUtc(Vessel("a"));
            SnapshotSidecarCodec.Write(Vessel("a"), Snapshot("Ship", "mk1pod.v2", "radialDecoupler"));
            File.SetLastWriteTimeUtc(Vessel("a"), time);

            Recording again = AsNamedByTheSave(written);
            Assert.False(LoadAfterTheVisit(again));
            Assert.Null(again.VesselSnapshot);
            Assert.Equal(written.VesselSnapshotHash, again.VesselSnapshotHash);
            Assert.NotNull(again.SidecarLoadFailureReason);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DamagedSnapshot_FailsTheSame_InEveryColdLoad(bool afterRewatch)
        {
            Recording written = Written("a", "Ship", 1000.0);
            byte[] bytes = File.ReadAllBytes(Vessel("a"));
            bytes[bytes.Length / 2] ^= 0xFF;
            File.WriteAllBytes(Vessel("a"), bytes);
            SnapshotQuickRead.BeginColdLoad(afterRewatch);
            Assert.False(SnapshotSidecarCodec.TryLoad(Vessel("a"), out ConfigNode node, out _));
            Assert.Null(node);
            Assert.Equal(0, SnapshotQuickRead.QuickCount);
            Assert.NotNull(written);
        }

        [Fact]
        public void FileMissingAfterTheVisit_IsReportedMissing()
        {
            Recording written = Written("a", "Ship", 1000.0);
            Assert.True(LoadAfterTheVisit(AsNamedByTheSave(written)));
            File.Delete(Prec("a"));
            Recording again = AsNamedByTheSave(written);
            Assert.False(LoadAfterTheVisit(again));
            Assert.Equal("trajectory-missing", again.SidecarLoadFailureReason);
            Assert.Empty(again.Points);
            Assert.Null(again.VesselSnapshot);
            Assert.Equal(written.PrecHash, again.PrecHash);
        }

        [Fact]
        public void SaveThatNamesOtherData_DoesNotGetTheDataOfBefore()
        {
            Recording written = Written("a", "Ship", 1000.0);
            Assert.True(LoadAfterTheVisit(AsNamedByTheSave(written)));
            Recording other = AsNamedByTheSave(written);
            other.GhostSnapshotHash = "0123456789abcdef";
            Assert.False(LoadAfterTheVisit(other));
            Assert.Null(other.GhostVisualSnapshot);
            Assert.Equal("stale-sidecar-epoch", other.SidecarLoadFailureReason);
        }

        [Fact]
        public void AnotherSaveOpenedNext_IsReadFromItsOwnFiles_WithStocksParser()
        {
            Recording written = Written("a", "Ship", 1000.0);
            Assert.True(LoadAfterTheVisit(AsNamedByTheSave(written)));

            string other = NewSaveRoot();
            try
            {
                RecordingPaths.SaveRootOverrideForTesting = other;
                Recording theirs = Written("a", "Other ship", 2000.0);
                theirs.VesselSnapshot = Snapshot("Other ship", "mk1pod.v2", "liquidEngine");
                theirs.FilesDirty = true;
                Assert.True(RecordingSidecarStore.SaveRecordingFiles(theirs));

                RecordingStore.ResetSaveScopedStateForLoad(out _);
                Assert.Equal(0, SidecarVerifiedStamps.Count);
                SnapshotQuickRead.BeginColdLoad(rewatchReturn: false);
                Recording loaded = AsNamedByTheSave(theirs);
                Assert.True(RecordingSidecarStore.LoadRecordingFiles(loaded), loaded.SidecarLoadFailureReason);
                Assert.Equal(0, SnapshotQuickRead.QuickCount);
                Assert.Equal("mk1pod.v2,liquidEngine", PartsOf(loaded.VesselSnapshot));
                Assert.Equal(2000.0, loaded.Points[0].altitude);
            }
            finally
            {
                RecordingPaths.SaveRootOverrideForTesting = saveRoot;
                try { Directory.Delete(other, true); } catch { }
            }
        }

        [Fact]
        public void OnLoad_OpensTheQuickReadForTheRewatchReturnAlone_AndAlwaysEndsIt()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", "ParsekScenario.cs");
            string code = SourceScanText.ReadCode(dir);
            Assert.Contains(
                "SnapshotQuickRead.BeginColdLoad(coldReason == LoadReconcilePolicy.ColdReasonRewatchReturn);", code);
            int final = code.IndexOf("SidecarVersionResolution.End(", StringComparison.Ordinal);
            int block = code.LastIndexOf("finally", final, StringComparison.Ordinal);
            int end = code.IndexOf("SnapshotQuickRead.End();", block, StringComparison.Ordinal);
            Assert.InRange(end, final, final + 200);
        }
    }
}
