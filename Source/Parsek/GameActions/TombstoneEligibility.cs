using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Phase 9 of Rewind-to-Staging: tombstone-eligibility classifiers for ledger
    /// actions in the supersede subtree of a merged re-fly session.
    ///
    /// <para>
    /// Merge tombstoning now retires all non-seed, recording-scoped career actions
    /// from the superseded subtree so the Effective Ledger Set models the merged
    /// timeline rather than retaining the old branch's contract, milestone, science,
    /// facility, reputation, and crew consequences. The older death-only helper is
    /// still exposed for retry/autoseal classifiers that need to distinguish
    /// non-player-attributable kerbal-death cleanup from retry-blocking player actions.
    /// </para>
    ///
    /// <para>
    /// Null-scoped actions (<see cref="GameAction.RecordingId"/> == null) are
    /// never tombstoned, because "no recording is the source" means the action
    /// isn't attributable to the superseded subtree (§7.41).
    /// </para>
    /// </summary>
    internal static class TombstoneEligibility
    {
        /// <summary>
        /// Maximum allowed |UT delta| between a <see cref="GameActionType.ReputationPenalty"/>
        /// candidate and the <see cref="GameActionType.KerbalAssignment"/>+Dead action it
        /// pairs with, for candidates that do not declare
        /// <see cref="ReputationPenaltySource.KerbalDeath"/> themselves.
        ///
        /// <para>
        /// THE UT DELTA IS NOT ZERO IN PRACTICE, contrary to what this comment used to
        /// assert. A KerbalAssignment row is stamped at the recording's START
        /// (<c>LedgerOrchestrator.CreateKerbalAssignmentActions</c> uses <c>startUT</c> -
        /// the crew boards at launch), while the death's <c>VesselLoss</c> reputation hit
        /// lands at the recording's END, which is where
        /// <c>CreateKerbalDeathRepPenaltyActions</c> stamps its row. Any flight longer
        /// than a second fails this window. It is kept for source-agnostic candidates,
        /// whose only available evidence of bundling IS coincident timing; a
        /// KerbalDeath-sourced candidate carries its own proof and pairs on recording
        /// identity instead - see <see cref="TryPairBundledRepPenalty"/>.
        /// </para>
        /// </summary>
        internal const double BundledRepUtWindow = 1.0;

        /// <summary>
        /// True iff <paramref name="action"/> is merge-tombstone-eligible when its
        /// <see cref="GameAction.RecordingId"/> is in the superseded subtree.
        /// Null-scoped actions and ledger seed rows are preserved. Rollout build
        /// cost rows stay preserved because Re-Fly reuses the already-paid launch
        /// rather than issuing a second stock rollout charge. Future action types
        /// default to preserved until their merge semantics are reviewed.
        /// </summary>
        public static bool IsSupersedeTombstoneEligible(GameAction action)
        {
            if (action == null) return false;
            if (string.IsNullOrEmpty(action.RecordingId)) return false;

            switch (action.Type)
            {
                case GameActionType.FundsInitial:
                case GameActionType.ScienceInitial:
                case GameActionType.ReputationInitial:
                // A measured stock pool adjustment is filed untagged (the RecordingId guard
                // above already answers), listed so a stray tagged copy stays a
                // pool-baseline row like the seeds: no flight owns it.
                case GameActionType.StockPoolAdjustment:
                // A Space Center firing (design 9.12.1) is the player's own act, never a
                // flight's: a Re-Fly never takes it back, so a stray tagged copy stays.
                case GameActionType.KerbalDismissal:
                    return false;

                case GameActionType.ScienceEarning:
                case GameActionType.ScienceSpending:
                // Strategy currency-exchange science leg: listed EXPLICITLY rather than
                // left to the default. The default PRESERVES unknown types, so a
                // superseded branch's exchange debit would survive a re-fly merge and
                // keep debiting science for a flight the merge deleted. Note the method
                // already returns false for a null RecordingId above, so the ordinary
                // KSC-path row (recordingId null) is untouched - this governs only a
                // flight-tagged capture.
                case GameActionType.StrategyScienceDebit:
                case GameActionType.StrategyScienceCredit:
                case GameActionType.FundsEarning:
                case GameActionType.MilestoneAchievement:
                case GameActionType.ContractAccept:
                case GameActionType.ContractComplete:
                // A superseded flight's parameter reward retires with it, as its contract
                // completion does (listed: the default preserves an unknown type).
                case GameActionType.ContractParameterComplete:
                case GameActionType.ContractFail:
                case GameActionType.ContractCancel:
                case GameActionType.ReputationEarning:
                case GameActionType.ReputationPenalty:
                case GameActionType.KerbalAssignment:
                case GameActionType.KerbalHire:
                case GameActionType.KerbalRescue:
                case GameActionType.KerbalStandIn:
                // P9a: explicitly listed rather than left to the default. The default
                // PRESERVES unknown types, so a KerbalExperience row from a superseded
                // branch would survive the merge and the monotone roster re-assert would
                // put that branch's XP back on the next recalc - re-earning experience for
                // a flight the merge deleted.
                case GameActionType.KerbalExperience:
                // KerbalRecovered: the recovery closed a hold of the owner recording's
                // tree. A re-fly that supersedes the owner deletes the flight the recovered
                // vessel continued, so the closure must go with it; the default would
                // PRESERVE it and keep ending holds of a flight that no longer exists.
                case GameActionType.KerbalRecovered:
                // VesselRecovered: the recovery ended the owner recording's vessel. A re-fly
                // that supersedes the owner deletes that flight, so its recovery evidence
                // must go with it; the default would PRESERVE it and keep refusing the
                // spawn of a flight that no longer exists. VesselTerminated is the same
                // evidence for a terminated vessel.
                case GameActionType.VesselRecovered:
                case GameActionType.VesselTerminated:
                // VesselEnded: a race fact that the owner recording's vessel ended outside a
                // recording. A re-fly that supersedes the owner deletes that flight, so the
                // end goes with it, like the recovery above; the default would PRESERVE it
                // and keep ending a leftover of a flight that no longer exists.
                case GameActionType.VesselEnded:
                // VesselDestroyed: tagged to the flight that destroyed the ship. A re-fly that
                // supersedes that flight and misses the ship has not destroyed it; the default
                // would PRESERVE the row and keep the ship out of the world. VesselDamaged is the
                // same for a ship that lost parts: a miss puts it back whole.
                case GameActionType.VesselDestroyed:
                case GameActionType.VesselDamaged:
                // ResourceScanUnlocked: a scan a superseded flight made. The Re-Fly's
                // quicksave predates it, so the scan exists again only if the new attempt
                // makes it; the default would PRESERVE the row and the patcher would
                // re-apply a scan from a flight the merge deleted.
                case GameActionType.ResourceScanUnlocked:
                // MilestoneKindAchieved: a crew kind a superseded flight gave a progress
                // node. The default would PRESERVE it and the replay would mark the node
                // crewed (or uncrewed) by a flight the merge deleted (REPLAY-MANNED-UPGRADE-LOST).
                case GameActionType.MilestoneKindAchieved:
                // MilestoneRecordReached: an unpaid world record a superseded flight reached.
                // The default would PRESERVE it and the replay would restore a record the
                // merge deleted (REPLAY-RECORD-UNPAID-REACH-LOST).
                case GameActionType.MilestoneRecordReached:
                // ModProgress: another mod's progress a superseded flight made. The default
                // would PRESERVE it and the keeper would give back a find the merge deleted.
                // A row no flight made is untagged and in no retire set.
                case GameActionType.ModProgress:
                // ScienceLabEarning: lab science a superseded flight transmitted or
                // recovered. Like a ScienceEarning, it goes with the flight; the default
                // would PRESERVE it and keep crediting science the merge deleted.
                case GameActionType.ScienceLabEarning:
                case GameActionType.FacilityUpgrade:
                case GameActionType.FacilityDestruction:
                case GameActionType.FacilityRepair:
                case GameActionType.StrategyActivate:
                case GameActionType.StrategyDeactivate:
                    return true;

                case GameActionType.FundsSpending:
                    return action.FundsSpendingSource != FundsSpendingSource.VesselBuild;

                default:
                    return false;
            }
        }

        /// <summary>
        /// True iff <paramref name="action"/> is the legacy death-cleanup case on its
        /// own — i.e. a <see cref="GameActionType.KerbalAssignment"/> whose
        /// <see cref="GameAction.KerbalEndStateField"/> is
        /// <see cref="KerbalEndState.Dead"/> and whose
        /// <see cref="GameAction.RecordingId"/> is non-null (§7.16, §7.41).
        ///
        /// Bundled <see cref="GameActionType.ReputationPenalty"/> actions are NOT
        /// eligible via this helper; retry/autoseal callers that still need the old
        /// death-bundle carve-out must route through <see cref="TryPairBundledRepPenalty"/>.
        /// </summary>
        public static bool IsEligible(GameAction action)
        {
            if (action == null) return false;
            if (string.IsNullOrEmpty(action.RecordingId)) return false; // §7.41
            if (action.Type != GameActionType.KerbalAssignment) return false;
            return action.KerbalEndStateField == KerbalEndState.Dead;
        }

        /// <summary>
        /// Pairing rule for <see cref="GameActionType.ReputationPenalty"/>
        /// actions. A rep penalty is v1 tombstone-eligible iff it shares a
        /// <see cref="GameAction.RecordingId"/> with a tombstone-eligible
        /// kerbal-death action (per <see cref="IsEligible"/>) AND either declares
        /// <see cref="ReputationPenaltySource.KerbalDeath"/> itself, or carries a
        /// UT within <see cref="BundledRepUtWindow"/> seconds of the death
        /// action's.
        ///
        /// <para>
        /// The source arm exists because the timing arm cannot see the bundle it was
        /// written for: the death row sits at the recording's START and the penalty at
        /// its END (see <see cref="BundledRepUtWindow"/>). A KerbalDeath-sourced row is
        /// produced from that recording's OWN captured <c>VesselLoss</c> event by
        /// <c>LedgerOrchestrator.CreateKerbalDeathRepPenaltyActions</c>, so shared
        /// recording identity IS the bundle - stronger evidence than coincident UT, not
        /// weaker. Without this arm a crew death would start strict-blocking and
        /// retry-blocking auto-seal through
        /// <c>SupersedeCommit.IsWorldStateChangingRecordingAction</c>, which design
        /// section 2.8 says the pair must not do.
        /// </para>
        ///
        /// <para>
        /// Null-scoped candidates (<see cref="GameAction.RecordingId"/> == null)
        /// are not eligible (§7.41); a non-matching
        /// <see cref="GameAction.Type"/> is not eligible either. If no paired
        /// death action is found (e.g. vessel-destruction rep, which carries no
        /// kerbal death on its recording — §7.44), the method returns false
        /// and <paramref name="pairedDeathAction"/> is null.
        /// </para>
        ///
        /// <para>
        /// <paramref name="sameRecordingActions"/> is expected to be the slice
        /// of the ledger whose <see cref="GameAction.RecordingId"/> matches
        /// <paramref name="candidate"/>'s — the caller builds this once per
        /// supersede-scope pass (see <see cref="SupersedeCommit"/>). Null or
        /// empty list returns false.
        /// </para>
        /// </summary>
        public static bool TryPairBundledRepPenalty(
            GameAction candidate,
            IReadOnlyList<GameAction> sameRecordingActions,
            out GameAction pairedDeathAction)
        {
            pairedDeathAction = null;
            if (candidate == null) return false;
            if (candidate.Type != GameActionType.ReputationPenalty) return false;
            if (string.IsNullOrEmpty(candidate.RecordingId)) return false; // §7.41
            if (sameRecordingActions == null || sameRecordingActions.Count == 0) return false;

            for (int i = 0; i < sameRecordingActions.Count; i++)
            {
                var other = sameRecordingActions[i];
                if (other == null) continue;
                if (!IsEligible(other)) continue;
                if (!string.Equals(other.RecordingId, candidate.RecordingId, StringComparison.Ordinal))
                    continue;

                if (candidate.RepPenaltySource == ReputationPenaltySource.KerbalDeath)
                {
                    pairedDeathAction = other;
                    return true;
                }

                double delta = Math.Abs(other.UT - candidate.UT);
                if (delta <= BundledRepUtWindow)
                {
                    pairedDeathAction = other;
                    return true;
                }
            }
            return false;
        }
    }
}
