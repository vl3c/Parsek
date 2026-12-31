using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// One answer to "was this recording's vessel recovered?", shared by every reader that
    /// must not treat a recovered flight as a vessel still in the world: the end-of-recording
    /// spawn (<see cref="GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(Recording, bool, RecordingTree, bool)"/>),
    /// the manual Stash classifier (<c>UnfinishedFlightClassifier</c>) and the Re-Fly
    /// resurrected-recovery retirement (<see cref="ResurrectionRetirementEligibility"/>).
    ///
    /// <para>
    /// A recording is recovered when its terminal is <see cref="TerminalState.Recovered"/>,
    /// or when its terminal left the vessel in the world
    /// (<see cref="ResurrectionRetirementEligibility.VesselOutlivedTerminal"/>) and the
    /// effective ledger holds a recovery row tagged to it: a
    /// <see cref="GameActionType.FundsEarning"/> with <see cref="FundsEarningSource.Recovery"/>,
    /// a <see cref="GameActionType.KerbalRecovered"/> crew-close row, or a
    /// <see cref="GameActionType.VesselRecovered"/> row. All three are written only from a
    /// real <c>onVesselRecovered</c> (or the commit-time pairing of a Recovered terminal),
    /// so a row means the vessel was recovered.
    /// </para>
    ///
    /// <para>
    /// The funds row needs stock's <c>FundsChanged(VesselRecovery)</c> (never raised on a
    /// sandbox save) and the crew-close row needs crew aboard, so the
    /// <see cref="GameActionType.VesselRecovered"/> row is the one written on every player
    /// recovery that maps to a committed recording, in every game mode. No reader filters
    /// by UT: a recovered recording's vessel never spawns again, also after a rewind to
    /// before the recovery. Only a tombstone (a Re-Fly supersede or resurrection) retires
    /// the evidence.
    /// </para>
    ///
    /// <para>
    /// The row half exists because the terminal alone under-reports. A recording committed
    /// before its vessel was recovered keeps its situation terminal (committed recordings
    /// are never re-stamped by a live event): a Tracking Station or KSC-marker recovery of
    /// an older flight, and every save written before the in-flight Recover started
    /// committing Recovered (<see cref="InFlightRecoveryRequest"/>).
    /// </para>
    /// </summary>
    internal static class RecoveredRecordingEvidence
    {
        /// <summary>Evidence tag: the recording's own terminal is Recovered.</summary>
        internal const string EvidenceTerminal = "terminal-recovered";

        /// <summary>Evidence tag: a recovery ledger row is tagged to the recording.</summary>
        internal const string EvidenceLedgerRow = "recovery-row";

        /// <summary>
        /// True for a <see cref="GameActionType.FundsEarning"/> recovery payout tagged to
        /// <paramref name="recordingId"/> with a UT after <paramref name="afterUT"/>.
        /// </summary>
        internal static bool IsRecoveryFundsRow(GameAction action, string recordingId, double afterUT)
        {
            if (!IsTaggedAfter(action, recordingId, afterUT)) return false;
            return action.Type == GameActionType.FundsEarning
                && action.FundsSource == FundsEarningSource.Recovery;
        }

        /// <summary>
        /// True for a <see cref="GameActionType.KerbalRecovered"/> crew-close row tagged to
        /// <paramref name="recordingId"/> with a UT after <paramref name="afterUT"/>.
        /// </summary>
        internal static bool IsCrewCloseRow(GameAction action, string recordingId, double afterUT)
        {
            if (!IsTaggedAfter(action, recordingId, afterUT)) return false;
            return action.Type == GameActionType.KerbalRecovered;
        }

        /// <summary>
        /// True for a <see cref="GameActionType.VesselRecovered"/> row tagged to
        /// <paramref name="recordingId"/> with a UT after <paramref name="afterUT"/>.
        /// </summary>
        internal static bool IsVesselRecoveredRow(GameAction action, string recordingId, double afterUT)
        {
            if (!IsTaggedAfter(action, recordingId, afterUT)) return false;
            return action.Type == GameActionType.VesselRecovered;
        }

        /// <summary>
        /// True for a <see cref="GameActionType.VesselTerminated"/> row tagged to
        /// <paramref name="recordingId"/> with a UT after <paramref name="afterUT"/>. Not a
        /// recovery row (<see cref="IsRecoveryRow"/> does not count it): the vessel left the
        /// world through the player's Terminate, so its end spawn is refused
        /// (<see cref="IsTerminatedByLedgerRow"/>) but nothing reads it as recovered.
        /// </summary>
        internal static bool IsVesselTerminatedRow(GameAction action, string recordingId, double afterUT)
        {
            if (!IsTaggedAfter(action, recordingId, afterUT)) return false;
            return action.Type == GameActionType.VesselTerminated;
        }

        /// <summary>
        /// True for a <see cref="GameActionType.VesselDestroyed"/> row whose lost ship is the one
        /// <paramref name="recordingId"/> left in the world (<see cref="GameAction.LostRecordingId"/>;
        /// the row's own <see cref="GameAction.RecordingId"/> is the flight that destroyed it).
        /// </summary>
        internal static bool IsVesselDestroyedRow(GameAction action, string recordingId)
        {
            return action != null
                && action.Type == GameActionType.VesselDestroyed
                && !string.IsNullOrEmpty(recordingId)
                && string.Equals(action.LostRecordingId, recordingId, StringComparison.Ordinal);
        }

        /// <summary>
        /// True for a <see cref="GameActionType.VesselDamaged"/> row whose ship is the one
        /// <paramref name="recordingId"/> left in the world. Never evidence that the ship is gone.
        /// </summary>
        internal static bool IsVesselDamagedRow(GameAction action, string recordingId)
        {
            return action != null
                && action.Type == GameActionType.VesselDamaged
                && !string.IsNullOrEmpty(recordingId)
                && string.Equals(action.LostRecordingId, recordingId, StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure predicate, the termination twin of <see cref="IsRecoveredByLedgerRow"/>: the
        /// recording's terminal left the vessel in the world
        /// (<see cref="ResurrectionRetirementEligibility.VesselOutlivedTerminal"/>) and
        /// <paramref name="ledger"/> holds a <see cref="GameActionType.VesselTerminated"/> row
        /// tagged to it, or a <see cref="GameActionType.VesselDestroyed"/> row that names it as
        /// the lost ship. No UT filter, as for a recovery: a terminated or destroyed vessel never
        /// spawns again, also after a rewind to before it. Only a tombstone (a Re-Fly supersede
        /// of the owner, or of the flight that destroyed it) retires the evidence.
        /// </summary>
        internal static bool IsTerminatedByLedgerRow(Recording rec, IReadOnlyList<GameAction> ledger)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId) || ledger == null) return false;
            if (!ResurrectionRetirementEligibility.VesselOutlivedTerminal(rec.TerminalStateValue))
                return false;
            for (int i = 0; i < ledger.Count; i++)
            {
                if (IsVesselTerminatedRow(ledger[i], rec.RecordingId, double.NegativeInfinity)
                    || IsVesselDestroyedRow(ledger[i], rec.RecordingId))
                    return true;
            }
            return false;
        }

        /// <summary>Any recovery row kind (funds payout, crew close or vessel recovered).</summary>
        internal static bool IsRecoveryRow(GameAction action, string recordingId, double afterUT)
        {
            return IsRecoveryFundsRow(action, recordingId, afterUT)
                || IsCrewCloseRow(action, recordingId, afterUT)
                || IsVesselRecoveredRow(action, recordingId, afterUT);
        }

        /// <summary>
        /// The UT of the earliest <see cref="GameActionType.VesselRecovered"/> row in
        /// <paramref name="ledger"/> tagged to <paramref name="recordingId"/>: when the player
        /// recovered that recording's vessel in the kept timeline. Only that row kind counts:
        /// it is the one row a recovery writes in every game mode, and the one a Re-Fly Merge
        /// writes for the recoveries the session skipped (never while the session runs, never on
        /// a Discard). A payout or crew-close row is not that evidence: an in-flight payout
        /// pairs under the flight that caused it (design section 2.12 Rule 3), and a crew close
        /// needs an open-ended hold a predicted crash does not have. False when no such row exists.
        /// Rows with a non-finite UT are ignored.
        /// </summary>
        internal static bool TryGetEarliestVesselRecoveredRowUT(
            string recordingId,
            IReadOnlyList<GameAction> ledger,
            out double recoveryUT)
        {
            recoveryUT = double.NaN;
            if (string.IsNullOrEmpty(recordingId) || ledger == null) return false;
            bool found = false;
            for (int i = 0; i < ledger.Count; i++)
            {
                GameAction action = ledger[i];
                if (!IsVesselRecoveredRow(action, recordingId, double.NegativeInfinity)) continue;
                if (double.IsNaN(action.UT) || double.IsInfinity(action.UT)) continue;
                if (!found || action.UT < recoveryUT)
                {
                    recoveryUT = action.UT;
                    found = true;
                }
            }
            return found;
        }

        /// <summary>True when any row of <paramref name="ledger"/> is a recovery row for the recording.</summary>
        internal static bool HasRecoveryRow(
            string recordingId,
            IReadOnlyList<GameAction> ledger,
            double afterUT = double.NegativeInfinity)
        {
            if (string.IsNullOrEmpty(recordingId) || ledger == null) return false;
            for (int i = 0; i < ledger.Count; i++)
            {
                if (IsRecoveryRow(ledger[i], recordingId, afterUT))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Pure predicate: Recovered terminal, or an outlived terminal with a recovery row in
        /// <paramref name="ledger"/>. <paramref name="evidence"/> names which (null when false).
        /// </summary>
        internal static bool IsRecovered(
            Recording rec,
            IReadOnlyList<GameAction> ledger,
            out string evidence)
        {
            evidence = null;
            if (rec == null) return false;
            if (rec.TerminalStateValue == TerminalState.Recovered)
            {
                evidence = EvidenceTerminal;
                return true;
            }
            if (!ResurrectionRetirementEligibility.VesselOutlivedTerminal(rec.TerminalStateValue))
                return false;
            if (!HasRecoveryRow(rec.RecordingId, ledger))
                return false;
            evidence = EvidenceLedgerRow;
            return true;
        }

        /// <summary>
        /// The row half only: an outlived terminal (not Recovered) whose recording carries a
        /// recovery row in <paramref name="ledger"/>. The readers that already reject a
        /// Recovered terminal on their own call this.
        /// </summary>
        internal static bool IsRecoveredByLedgerRow(Recording rec, IReadOnlyList<GameAction> ledger)
        {
            return IsRecovered(rec, ledger, out string evidence)
                && string.Equals(evidence, EvidenceLedgerRow, StringComparison.Ordinal);
        }

        private static bool IsTaggedAfter(GameAction action, string recordingId, double afterUT)
        {
            if (action == null || string.IsNullOrEmpty(recordingId)) return false;
            if (!string.Equals(action.RecordingId, recordingId, StringComparison.Ordinal))
                return false;
            return action.UT > afterUT;
        }
    }
}
