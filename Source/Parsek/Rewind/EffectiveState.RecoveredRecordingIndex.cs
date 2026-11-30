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
        private static HashSet<string> recoveryRowRecordingIds;
        private static HashSet<string> terminatedRowRecordingIds;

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
                return recoveryRowRecordingIds.Contains(rec.RecordingId);
            }
        }

        /// <summary>
        /// Live wrapper of <see cref="RecoveredRecordingEvidence.IsTerminatedByLedgerRow"/> over
        /// <see cref="EffectiveState.ComputeELS"/>: the player terminated the vessel this
        /// recording's end left in the world (a tombstoned row no longer counts).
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
                return terminatedRowRecordingIds.Contains(rec.RecordingId);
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
                return recoveryRowRecordingIds.Contains(rec.RecordingId)
                    || terminatedRowRecordingIds.Contains(rec.RecordingId);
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

        // Caller holds indexLock. Rebuilds both id sets in one pass when the ELS list changed.
        private static void EnsureEvidenceIndex(IReadOnlyList<GameAction> els)
        {
            if (object.ReferenceEquals(els, indexedEls)
                && recoveryRowRecordingIds != null
                && terminatedRowRecordingIds != null)
                return;
            var recovered = new HashSet<string>(StringComparer.Ordinal);
            var terminated = new HashSet<string>(StringComparer.Ordinal);
            if (els != null)
            {
                for (int i = 0; i < els.Count; i++)
                {
                    var a = els[i];
                    if (a == null || string.IsNullOrEmpty(a.RecordingId)) continue;
                    if (RecoveredRecordingEvidence.IsRecoveryRow(a, a.RecordingId, double.NegativeInfinity))
                        recovered.Add(a.RecordingId);
                    else if (RecoveredRecordingEvidence.IsVesselTerminatedRow(a, a.RecordingId, double.NegativeInfinity))
                        terminated.Add(a.RecordingId);
                }
            }
            recoveryRowRecordingIds = recovered;
            terminatedRowRecordingIds = terminated;
            indexedEls = els;
        }

        internal static void ResetRecoveredIndexForTesting()
        {
            lock (indexLock)
            {
                indexedEls = null;
                recoveryRowRecordingIds = null;
                terminatedRowRecordingIds = null;
            }
        }
    }
}
