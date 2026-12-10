using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The cost of one <see cref="FlightRecorder.TryBackupSnapshot(Vessel)"/> call, split by
    /// phase: the stock backup (<c>Vessel.BackupVessel</c>, which saves every part module), the
    /// stock <c>ProtoVessel.Save</c> into the snapshot node, and the Parsek passes that follow
    /// (name / situation normalize, fairing structure stamp, crew inventory capture, crew-name
    /// reverse map). <see cref="gcCollections"/> counts the collections that ran inside the
    /// call (<c>GC.CollectionCount(0)</c> delta; KSP's Boehm collector reports every
    /// collection at generation 0), so a collection pause can be told from snapshot work.
    /// Filled by the live capture; the formatting here is pure.
    /// </summary>
    internal struct SnapshotBackupCost
    {
        public double totalMs;
        public double backupMs;
        public double saveMs;
        public double normalizeMs;
        public double fairingMs;
        public double crewInventoryMs;
        public double crewNamesMs;
        public int gcCollections;
        public int partCount;

        /// <summary>Milliseconds for a <c>Stopwatch</c> tick span. Pure.</summary>
        internal static double TicksToMs(long ticks, long ticksPerSecond)
        {
            if (ticksPerSecond <= 0)
                return 0.0;
            return ticks * 1000.0 / ticksPerSecond;
        }

        /// <summary>
        /// The phase block shared by the per-backup cost line and the per-recording summary:
        /// <c>[backup=1.00 save=2.00 normalize=0.10 fairing=0.20 crewInventory=0.30 crewNames=0.40]</c>.
        /// Invariant culture. Pure.
        /// </summary>
        internal static string FormatPhases(
            double backupMs, double saveMs, double normalizeMs,
            double fairingMs, double crewInventoryMs, double crewNamesMs)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "[backup=" + backupMs.ToString("F2", ic)
                + " save=" + saveMs.ToString("F2", ic)
                + " normalize=" + normalizeMs.ToString("F2", ic)
                + " fairing=" + fairingMs.ToString("F2", ic)
                + " crewInventory=" + crewInventoryMs.ToString("F2", ic)
                + " crewNames=" + crewNamesMs.ToString("F2", ic)
                + "]";
        }

        /// <summary>
        /// The <c>Snapshot backup cost</c> line <c>FlightRecorder.RefreshBackupSnapshot</c>
        /// writes for a backup at or over its log threshold. The prefix up to
        /// <c>points=N</c> is the line's historical text; the parts, phase split and
        /// collection count follow it. Invariant culture. Pure.
        /// </summary>
        internal static string FormatCostLine(string reason, SnapshotBackupCost cost, uint pid, int points)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "Snapshot backup cost (" + (reason ?? "?") + "): "
                + cost.totalMs.ToString("F1", ic) + "ms"
                + " pid=" + pid.ToString(ic)
                + ", points=" + points.ToString(ic)
                + " parts=" + cost.partCount.ToString(ic)
                + " phasesMs" + FormatPhases(
                    cost.backupMs, cost.saveMs, cost.normalizeMs,
                    cost.fairingMs, cost.crewInventoryMs, cost.crewNamesMs)
                + " gcCollections=" + cost.gcCollections.ToString(ic);
        }
    }

    /// <summary>
    /// Running totals of the recorder's backup snapshots for one recording leg, so the stop
    /// can log one summary line (count, mean and max total, mean per phase, collections)
    /// even when no single backup crosses the per-backup log threshold. Pure.
    /// </summary>
    internal struct SnapshotBackupCostAccumulator
    {
        public int count;
        public int periodicCount;
        public int failedCount;
        public double totalMsSum;
        public double totalMsMax;
        public double backupMsSum;
        public double saveMsSum;
        public double normalizeMsSum;
        public double fairingMsSum;
        public double crewInventoryMsSum;
        public double crewNamesMsSum;
        public int gcCollections;
        public int maxParts;

        /// <summary>Adds one backup. A failed backup (null snapshot) still cost its time.</summary>
        internal void Add(SnapshotBackupCost cost, bool periodic, bool succeeded)
        {
            count++;
            if (periodic) periodicCount++;
            if (!succeeded) failedCount++;
            totalMsSum += cost.totalMs;
            if (cost.totalMs > totalMsMax) totalMsMax = cost.totalMs;
            backupMsSum += cost.backupMs;
            saveMsSum += cost.saveMs;
            normalizeMsSum += cost.normalizeMs;
            fairingMsSum += cost.fairingMs;
            crewInventoryMsSum += cost.crewInventoryMs;
            crewNamesMsSum += cost.crewNamesMs;
            gcCollections += cost.gcCollections;
            if (cost.partCount > maxParts) maxParts = cost.partCount;
        }

        internal void Reset()
        {
            this = default(SnapshotBackupCostAccumulator);
        }

        internal double Mean(double sum)
        {
            return count > 0 ? sum / count : 0.0;
        }

        /// <summary>
        /// The per-leg summary line, or null when no backup was taken. Invariant culture.
        /// Pure.
        /// </summary>
        internal string FormatSummary(string stopKind, uint pid)
        {
            if (count <= 0)
                return null;
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "Snapshot backup summary (" + (stopKind ?? "?") + "): pid=" + pid.ToString(ic)
                + " backups=" + count.ToString(ic)
                + " periodic=" + periodicCount.ToString(ic)
                + " failed=" + failedCount.ToString(ic)
                + " meanMs=" + Mean(totalMsSum).ToString("F2", ic)
                + " maxMs=" + totalMsMax.ToString("F2", ic)
                + " totalMs=" + totalMsSum.ToString("F1", ic)
                + " maxParts=" + maxParts.ToString(ic)
                + " phasesMeanMs" + SnapshotBackupCost.FormatPhases(
                    Mean(backupMsSum), Mean(saveMsSum), Mean(normalizeMsSum),
                    Mean(fairingMsSum), Mean(crewInventoryMsSum), Mean(crewNamesMsSum))
                + " gcCollections=" + gcCollections.ToString(ic);
        }
    }
}
