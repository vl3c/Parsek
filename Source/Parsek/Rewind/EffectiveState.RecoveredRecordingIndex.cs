using System;
using System.Collections.Generic;

namespace Parsek
{
    // The live half of RecoveredRecordingEvidence: whether the effective ledger (ComputeELS)
    // holds a recovery row for a recording, through an index cached per ELS list instance.
    // It reads effective state, so it lives here; the pure row predicates stay in GameActions.
    public static partial class EffectiveState
    {
        // Live index over the effective ledger, keyed by the ELS list instance:
        // EffectiveState.ComputeELS returns the same cached list until the ledger or the
        // tombstones change, so the per-recording lookup is O(1) on the spawn path.
        private static readonly object indexLock = new object();
        private static IReadOnlyList<GameAction> indexedEls;
        // Recording id to the UT of its earliest recovery / termination row.
        private static Dictionary<string, double> recoveryRowRecordingIds;
        private static Dictionary<string, double> terminatedRowRecordingIds;
        // Lost ship's recording id to the VesselDestroyed rows that name it.
        private static Dictionary<string, List<GameAction>> lossRowsByLostRecordingId;
        // The same for the VesselDamaged rows. They are never removal evidence.
        private static Dictionary<string, List<GameAction>> damageRowsByLostRecordingId;

        /// <summary>
        /// Live wrapper of <see cref="RecoveredRecordingEvidence.IsRecoveredByLedgerRow"/> over
        /// <see cref="EffectiveState.ComputeELS"/> (a tombstoned recovery row, e.g. one a
        /// Re-Fly retired, no longer counts).
        /// </summary>
        internal static bool IsRecoveredByLedgerRowLive(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) return false;
            if (rec.TerminalStateValue == TerminalState.Recovered) return false;
            if (!ResurrectionRetirementEligibility.VesselOutlivedTerminal(rec.TerminalStateValue))
                return false;

            IReadOnlyList<GameAction> els = ComputeELS();
            lock (indexLock)
            {
                EnsureEvidenceIndex(els);
                return recoveryRowRecordingIds.ContainsKey(rec.RecordingId);
            }
        }

        /// <summary>
        /// Live wrapper of <see cref="RecoveredRecordingEvidence.IsTerminatedByLedgerRow"/> over
        /// <see cref="EffectiveState.ComputeELS"/>: the player terminated the vessel this
        /// recording's end left in the world, or another flight destroyed it (a tombstoned row
        /// no longer counts, nor does a loss <see cref="EarliestLossRowUT"/> leaves out).
        /// </summary>
        internal static bool IsTerminatedByLedgerRowLive(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) return false;
            if (!ResurrectionRetirementEligibility.VesselOutlivedTerminal(rec.TerminalStateValue))
                return false;

            IReadOnlyList<GameAction> els = ComputeELS();
            lock (indexLock)
            {
                EnsureEvidenceIndex(els);
                return terminatedRowRecordingIds.ContainsKey(rec.RecordingId)
                    || !double.IsNaN(EarliestLossRowUT(rec.RecordingId));
            }
        }

        /// <summary>
        /// Live: when the vessel this recording's end left in the world left it, the UT of its
        /// earliest recovery, termination or loss row in the effective ledger, or NaN when it
        /// holds none (the same rows as <see cref="IsRecoveredByLedgerRowLive"/> and
        /// <see cref="IsTerminatedByLedgerRowLive"/>). Those two refuse the end spawn at every
        /// UT; map presence needs the moment, because until then the vessel was there.
        /// </summary>
        internal static double EarliestVesselRemovalRowUTLive(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) return double.NaN;
            if (!ResurrectionRetirementEligibility.VesselOutlivedTerminal(rec.TerminalStateValue))
                return double.NaN;
            if (LedgerHoldsNoActions) return double.NaN;

            IReadOnlyList<GameAction> els = ComputeELS();
            lock (indexLock)
            {
                EnsureEvidenceIndex(els);
                bool recovered = recoveryRowRecordingIds.TryGetValue(rec.RecordingId, out double recoveredUT);
                bool terminated = terminatedRowRecordingIds.TryGetValue(rec.RecordingId, out double terminatedUT);
                double lossUT = EarliestLossRowUT(rec.RecordingId);
                if (!double.IsNaN(lossUT) && (!terminated || lossUT < terminatedUT))
                {
                    terminated = true;
                    terminatedUT = lossUT;
                }
                if (recovered && terminated) return Math.Min(recoveredUT, terminatedUT);
                return recovered ? recoveredUT : terminated ? terminatedUT : double.NaN;
            }
        }

        /// <summary>
        /// Live: the effective ledger holds a recovery or termination row tagged to this
        /// recording, whatever its terminal. The predicted-crash reconciler reads it (owner
        /// ruling Q13b): a vessel the player recovered or terminated is not one stock removed,
        /// even under a Destroyed terminal (which <see cref="IsRecoveredByLedgerRowLive"/>
        /// refuses, because a Destroyed ending never left a vessel to spawn).
        /// </summary>
        internal static bool HasRecoveryOrTerminationRowLive(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) return false;
            IReadOnlyList<GameAction> els = ComputeELS();
            lock (indexLock)
            {
                EnsureEvidenceIndex(els);
                return recoveryRowRecordingIds.ContainsKey(rec.RecordingId)
                    || terminatedRowRecordingIds.ContainsKey(rec.RecordingId)
                    || !double.IsNaN(EarliestLossRowUT(rec.RecordingId));
            }
        }

        // Caller holds indexLock. The UT of the earliest loss of the ship recordingId left in the
        // world, NaN when none. While a Re-Fly runs, the flight it replaces has not happened from
        // the rewind point on (a loss before it stays), so a ship only that flight destroyed is in
        // the world and can be hit or missed again; the merge then retires the row for good.
        private static double EarliestLossRowUT(string recordingId)
        {
            if (!lossRowsByLostRecordingId.TryGetValue(recordingId, out List<GameAction> rows))
                return double.NaN;
            double earliest = double.NaN;
            foreach (GameAction row in RowsThatHappened(rows))
                if (double.IsNaN(earliest) || row.UT < earliest)
                    earliest = row.UT;
            return earliest;
        }

        // rows without those of the flight a running Re-Fly replaces, from its rewind point on.
        private static List<GameAction> RowsThatHappened(List<GameAction> rows)
        {
            var scenario = ParsekScenario.Instance;
            ReFlySessionMarker marker = object.ReferenceEquals(null, scenario)
                ? null : scenario.ActiveReFlySessionMarker;
            HashSet<string> replaced = marker == null
                ? null : ComputeSubtreeClosureInternal(marker, marker.OriginChildRecordingId);
            return replaced == null
                ? rows
                : rows.FindAll(row => !(row.UT >= marker.RewindPointUT
                    && !string.IsNullOrEmpty(row.RecordingId) && replaced.Contains(row.RecordingId)));
        }

        /// <summary>
        /// Live: when the ship <paramref name="rec"/> left in the world was last hit by a flight
        /// that does not record it (its latest <see cref="GameActionType.VesselDamaged"/> row, also
        /// one after the clock), NaN when never. A hit <see cref="EarliestLossRowUT"/> would leave
        /// out during a Re-Fly does not count. The ship still exists.
        /// </summary>
        internal static double LastDamageUTLive(Recording rec)
        {
            double last = double.NaN;
            List<GameAction> rows = DamageRowsLive(rec);
            if (rows == null) return last;
            foreach (GameAction row in rows)
                if (double.IsNaN(last) || row.UT > last)
                    last = row.UT;
            return last;
        }

        /// <summary>
        /// Live: the flightIDs of the parts that ship lost after <paramref name="afterUT"/> and up
        /// to and including <paramref name="untilUT"/>, by the same rows. Empty, never null, when none.
        /// </summary>
        internal static HashSet<uint> LostPartUidsLive(Recording rec, double afterUT, double untilUT)
        {
            var parts = new HashSet<uint>();
            List<GameAction> rows = DamageRowsLive(rec);
            if (rows == null) return parts;
            foreach (GameAction row in rows)
                if (row.LostPartUids != null && row.UT > afterUT && row.UT <= untilUT)
                    parts.UnionWith(row.LostPartUids);
            return parts;
        }

        /// <summary>
        /// Live: the hits <see cref="LostPartUidsLive"/> reads, each with its date and in the order of the dates; hits of one date
        /// are one. Empty, never null, when none.
        /// </summary>
        internal static SortedDictionary<double, HashSet<uint>> LossesLive(Recording rec, double afterUT, double untilUT)
        {
            var losses = new SortedDictionary<double, HashSet<uint>>();
            foreach (GameAction row in DamageRowsLive(rec) ?? new List<GameAction>())
            {
                if (row.LostPartUids == null || !(row.UT > afterUT && row.UT <= untilUT))
                    continue;
                if (!losses.TryGetValue(row.UT, out HashSet<uint> parts))
                    losses.Add(row.UT, parts = new HashSet<uint>());
                parts.UnionWith(row.LostPartUids);
            }
            return losses;
        }

        // Null for a ship nobody damaged, which is every one the scenes ask about each frame but a few.
        private static List<GameAction> DamageRowsLive(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId) || LedgerHoldsNoActions
                || !ResurrectionRetirementEligibility.VesselOutlivedTerminal(rec.TerminalStateValue))
                return null;
            IReadOnlyList<GameAction> els = ComputeELS();
            lock (indexLock)
            {
                EnsureEvidenceIndex(els);
                return damageRowsByLostRecordingId.TryGetValue(rec.RecordingId, out List<GameAction> rows)
                    ? RowsThatHappened(rows) : null;
            }
        }

        /// <summary>
        /// Live wrapper of <see cref="RecoveredRecordingEvidence.TryGetEarliestVesselRecoveredRowUT"/>
        /// over <see cref="EffectiveState.ComputeELS"/>: when the player recovered this
        /// recording's vessel, or NaN when the effective ledger holds no vessel-recovered row
        /// for it (a tombstoned row no longer counts). Read only for the rare recording the predicted-crash
        /// pass finds removed by the player, so a scan of the ledger is fine.
        /// </summary>
        internal static double EarliestVesselRecoveredRowUTLive(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) return double.NaN;
            return RecoveredRecordingEvidence.TryGetEarliestVesselRecoveredRowUT(
                rec.RecordingId, ComputeELS(), out double ut)
                ? ut
                : double.NaN;
        }

        // Caller holds indexLock. Rebuilds the id sets in one pass when the ELS list changed.
        private static void EnsureEvidenceIndex(IReadOnlyList<GameAction> els)
        {
            if (object.ReferenceEquals(els, indexedEls)
                && recoveryRowRecordingIds != null
                && terminatedRowRecordingIds != null
                && lossRowsByLostRecordingId != null
                && damageRowsByLostRecordingId != null)
                return;
            var recovered = new Dictionary<string, double>(StringComparer.Ordinal);
            var terminated = new Dictionary<string, double>(StringComparer.Ordinal);
            var losses = new Dictionary<string, List<GameAction>>(StringComparer.Ordinal);
            var damages = new Dictionary<string, List<GameAction>>(StringComparer.Ordinal);
            if (els != null)
            {
                for (int i = 0; i < els.Count; i++)
                {
                    var a = els[i];
                    bool destroyed = a != null && RecoveredRecordingEvidence.IsVesselDestroyedRow(a, a.LostRecordingId);
                    if (destroyed || (a != null && RecoveredRecordingEvidence.IsVesselDamagedRow(a, a.LostRecordingId)))
                    {
                        Dictionary<string, List<GameAction>> index = destroyed ? losses : damages;
                        if (!index.TryGetValue(a.LostRecordingId, out List<GameAction> rows))
                            index[a.LostRecordingId] = rows = new List<GameAction>();
                        rows.Add(a);
                        continue;
                    }
                    if (a == null || string.IsNullOrEmpty(a.RecordingId)) continue;
                    if (RecoveredRecordingEvidence.IsRecoveryRow(a, a.RecordingId, double.NegativeInfinity))
                        NoteEarliestRow(recovered, a);
                    else if (RecoveredRecordingEvidence.IsVesselTerminatedRow(a, a.RecordingId, double.NegativeInfinity))
                        NoteEarliestRow(terminated, a);
                }
            }
            recoveryRowRecordingIds = recovered;
            terminatedRowRecordingIds = terminated;
            lossRowsByLostRecordingId = losses;
            damageRowsByLostRecordingId = damages;
            indexedEls = els;
        }

        private static void NoteEarliestRow(Dictionary<string, double> index, GameAction row)
        {
            if (!index.TryGetValue(row.RecordingId, out double ut) || row.UT < ut)
                index[row.RecordingId] = row.UT;
        }

        internal static void ResetRecoveredIndexForTesting()
        {
            lock (indexLock)
            {
                indexedEls = null;
                recoveryRowRecordingIds = null;
                terminatedRowRecordingIds = null;
                lossRowsByLostRecordingId = null;
                damageRowsByLostRecordingId = null;
            }
        }
    }
}
