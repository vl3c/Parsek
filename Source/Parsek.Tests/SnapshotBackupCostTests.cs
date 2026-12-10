using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The recorder's backup snapshot cost split (todo RECORDER-SNAPSHOT-BACKUP-SPIKES): the
    /// per-backup cost line, the per-leg summary line, the recording budget line's GC count,
    /// and the crew reverse map's output after its allocation cut.
    /// </summary>
    [Collection("Sequential")]
    public class SnapshotBackupCostTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SnapshotBackupCostTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ResetRateLimitsForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            CrewReservationManager.ResetReplacementsForTesting();
        }

        private static SnapshotBackupCost Cost(
            double total, double backup, double save, double normalize,
            double fairing, double crewInventory, double crewNames, int gc, int parts)
        {
            return new SnapshotBackupCost
            {
                totalMs = total,
                backupMs = backup,
                saveMs = save,
                normalizeMs = normalize,
                fairingMs = fairing,
                crewInventoryMs = crewInventory,
                crewNamesMs = crewNames,
                gcCollections = gc,
                partCount = parts,
            };
        }

        private static string[] ValuesOf(ConfigNode node)
        {
            var list = new List<string>();
            for (int i = 0; i < node.values.Count; i++)
                list.Add(node.values[i].name + "=" + node.values[i].value);
            return list.ToArray();
        }

        [Fact]
        public void TicksToMs_ConvertsAndGuardsAZeroFrequency()
        {
            Assert.Equal(1.5, SnapshotBackupCost.TicksToMs(15000, 10000000), 9);
            Assert.Equal(0.0, SnapshotBackupCost.TicksToMs(15000, 0));
        }

        [Fact]
        public void CostLine_KeepsTheHistoricalPrefixAndAddsPartsPhasesAndGc()
        {
            string line = SnapshotBackupCost.FormatCostLine(
                "periodic", Cost(48.34, 30.1, 12.0, 0.2, 0.3, 0.1, 0.05, 1, 35), 123u, 456);
            Assert.Equal(
                "Snapshot backup cost (periodic): 48.3ms pid=123, points=456 parts=35"
                + " phasesMs[backup=30.10 save=12.00 normalize=0.20 fairing=0.30"
                + " crewInventory=0.10 crewNames=0.05] gcCollections=1",
                line);
        }

        [Fact]
        public void CostLine_IsInvariantUnderACommaDecimalCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string line = SnapshotBackupCost.FormatCostLine(
                    "record_start", Cost(2.5, 1.25, 1, 0, 0, 0, 0, 0, 3), 7u, 0);
                Assert.Contains("(record_start): 2.5ms", line);
                Assert.Contains("backup=1.25 save=1.00", line);
                Assert.DoesNotContain(",25", line);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void Accumulator_SumsCountsMaxAndMeans()
        {
            var acc = default(SnapshotBackupCostAccumulator);
            acc.Add(Cost(10, 6, 3, 0.4, 0.2, 0.2, 0.2, 0, 30), periodic: false, succeeded: true);
            acc.Add(Cost(50, 30, 15, 2, 1, 1, 1, 2, 35), periodic: true, succeeded: true);
            acc.Add(Cost(30, 18, 9, 1.2, 0.6, 0.6, 0.6, 1, 34), periodic: true, succeeded: false);

            Assert.Equal(3, acc.count);
            Assert.Equal(2, acc.periodicCount);
            Assert.Equal(1, acc.failedCount);
            Assert.Equal(90.0, acc.totalMsSum, 9);
            Assert.Equal(50.0, acc.totalMsMax, 9);
            Assert.Equal(30.0, acc.Mean(acc.totalMsSum), 9);
            Assert.Equal(18.0, acc.Mean(acc.backupMsSum), 9);
            Assert.Equal(3, acc.gcCollections);
            Assert.Equal(35, acc.maxParts);

            Assert.Equal(
                "Snapshot backup summary (recording stop): pid=99 backups=3 periodic=2 failed=1"
                + " meanMs=30.00 maxMs=50.00 totalMs=90.0 maxParts=35"
                + " phasesMeanMs[backup=18.00 save=9.00 normalize=1.20 fairing=0.60"
                + " crewInventory=0.60 crewNames=0.60] gcCollections=3",
                acc.FormatSummary("recording stop", 99u));

            acc.Reset();
            Assert.Equal(0, acc.count);
            Assert.Equal(0.0, acc.totalMsMax);
            Assert.Null(acc.FormatSummary("recording stop", 99u));
        }

        [Fact]
        public void Accumulator_EmptyHasNoSummaryAndZeroMeans()
        {
            var acc = default(SnapshotBackupCostAccumulator);
            Assert.Null(acc.FormatSummary("force stop", 1u));
            Assert.Equal(0.0, acc.Mean(acc.totalMsSum));
        }

        [Fact]
        public void RecorderSummary_LogsOneInfoLineAndResets()
        {
            var recorder = new FlightRecorder();
            recorder.snapshotBackupCosts.Add(Cost(40, 25, 10, 1, 2, 1, 1, 1, 35), periodic: true, succeeded: true);

            recorder.EmitSnapshotBackupSummary("chain boundary stop");

            Assert.Single(logLines.FindAll(l => l.Contains("Snapshot backup summary")));
            Assert.Contains(logLines, l =>
                l.Contains("[INFO]") && l.Contains("[Recorder]")
                && l.Contains("Snapshot backup summary (chain boundary stop): pid=0 backups=1 periodic=1")
                && l.Contains("maxMs=40.00") && l.Contains("gcCollections=1"));
            Assert.Equal(0, recorder.snapshotBackupCosts.count);

            // A second stop with no backup since logs nothing.
            logLines.Clear();
            recorder.EmitSnapshotBackupSummary("force stop");
            Assert.DoesNotContain(logLines, l => l.Contains("Snapshot backup summary"));
        }

        [Fact]
        public void RecordingBudgetLine_NamesTheGcCollections()
        {
            DiagnosticsComputation.CheckRecordingBudgetThreshold(48000, "Mun Lander", 2);

            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") && l.Contains("[Diagnostics]")
                && l.Contains("Recording frame exceeded budget: 48.00ms for vessel \"Mun Lander\" gcCollections=2"));
        }

        [Fact]
        public void RecordingBudgetLine_ZeroCollectionsAreNamedToo()
        {
            DiagnosticsComputation.CheckRecordingBudgetThreshold(9750, "A", 0);

            Assert.Contains(logLines, l =>
                l.Contains("Recording frame exceeded budget: 9.75ms for vessel \"A\" gcCollections=0"));
        }

        /// <summary>
        /// The reverse map builds its per-part list only once a seat is renamed. This pins the
        /// full serialized snapshot for a part whose stand-in sits after an empty and an
        /// unchanged name (the names before the first rename are copied in order), a part
        /// with no stand-in (left untouched, crew values keep their place between other
        /// values), and a part with two stand-ins.
        /// </summary>
        [Fact]
        public void ReverseMap_OutputIsTheSameNodeTextAfterTheLazyListCut()
        {
            CrewReservationManager.SetReplacement("Jebediah Kerman", "Leia Kerman");
            CrewReservationManager.SetReplacement("Bill Kerman", "Dudrey Kerman");

            var snap = new ConfigNode("VESSEL");
            var p0 = snap.AddNode("PART");
            p0.AddValue("name", "mk3Cockpit");
            p0.AddValue("crew", "Bob Kerman");
            p0.AddValue("crew", "");
            p0.AddValue("crew", "Leia Kerman");
            p0.AddValue("crew", "Valentina Kerman");
            p0.AddValue("mass", "3.5");
            var p1 = snap.AddNode("PART");
            p1.AddValue("name", "crewCabin");
            p1.AddValue("crew", "Valentina Kerman");
            p1.AddValue("mass", "2");
            var p2 = snap.AddNode("PART");
            p2.AddValue("name", "lander");
            p2.AddValue("crew", "Dudrey Kerman");
            p2.AddValue("crew", "Leia Kerman");

            int rewritten = KerbalsModule.ReverseMapCrewNamesInSnapshot(
                snap, CrewReservationManager.CrewReplacements, "test");

            Assert.Equal(3, rewritten);
            ConfigNode[] parts = snap.GetNodes("PART");
            Assert.Equal(
                new[] { "name=mk3Cockpit", "mass=3.5", "crew=Bob Kerman", "crew=",
                        "crew=Jebediah Kerman", "crew=Valentina Kerman" },
                ValuesOf(parts[0]));
            Assert.Equal(
                new[] { "name=crewCabin", "crew=Valentina Kerman", "mass=2" },
                ValuesOf(parts[1]));
            Assert.Equal(
                new[] { "name=lander", "crew=Bill Kerman", "crew=Jebediah Kerman" },
                ValuesOf(parts[2]));
            ConfigNode seats = snap.GetNode(KerbalsModule.SeatedStandInNodeName);
            Assert.Equal(
                new[] { "Jebediah Kerman|Leia Kerman", "Bill Kerman|Dudrey Kerman" },
                seats.GetValues("seat"));
        }
    }
}
