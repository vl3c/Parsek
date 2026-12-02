using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Rewind design section 1.8 rule 3 (owner rulings 2026-11-30): a slot a later committed
    /// mission used is sealed for good, so the seal is also written where every reader of a
    /// slot's open / closed bit looks: the slot's effective tip goes
    /// <c>CommittedProvisional -&gt; Immutable</c>, the same flip the player's Seal and the
    /// merge auto-seal make. <see cref="SlotInteractionSeal"/>'s derived predicate stays the
    /// authority for every gate; this only makes the seal visible to the readers of
    /// <see cref="Recording.MergeState"/> (the Seal / Stash affordances, the rewind point
    /// reaper, a save read by an older build).
    /// </summary>
    internal static partial class SupersedeCommit
    {
        internal struct InteractionSealPersistResult
        {
            public int Checked;
            public int Sealed;
            public int RewindPointsReaped;
            public bool SkippedLiveSession;
        }

        /// <summary>
        /// Writes the interaction seal into every open slot it covers: for each slot of each
        /// rewind point whose effective tip is <see cref="MergeState.CommittedProvisional"/>,
        /// a committed tree's claim on the slot vessel
        /// (<see cref="SlotInteractionSeal.TryFindCommittedTreeClaim"/>; the slot's own tree
        /// counts outside the slot's own re-fly closure) flips the tip to
        /// <see cref="MergeState.Immutable"/>. A route seal is not written: it lifts when the
        /// route is deleted. Skipped whole while a Re-Fly marker is live (the session's own
        /// tree is held out of the committed list while it runs, and its slot must never be
        /// sealed from under it); the next commit, the merge's marker clear or the next load
        /// writes it. Run after every tree commit, after a Re-Fly merge clears its marker, and
        /// by the load sweep. Idempotent: a written tip is Immutable, so a second pass finds
        /// nothing. A flip bumps the supersede version and runs the rewind point reaper, as
        /// the other seal paths do. Logs each flip and one summary line. Never throws into its
        /// caller (a tree commit, a merge past its durable save, OnLoad): a failure is a Warn,
        /// the derived seal still refuses, and the next commit or load writes it.
        /// </summary>
        internal static InteractionSealPersistResult PersistInteractionSeals(
            ParsekScenario scenario, string context)
        {
            try
            {
                return PersistInteractionSealsCore(scenario, context);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"Interaction seal persist ({context ?? "<none>"}) threw {ex.GetType().Name}: " +
                    $"{ex.Message} - the derived seal still refuses; the next commit or load writes it");
                return new InteractionSealPersistResult();
            }
        }

        private static InteractionSealPersistResult PersistInteractionSealsCore(
            ParsekScenario scenario, string context)
        {
            var result = new InteractionSealPersistResult();
            string ctx = context ?? "<none>";
            if (object.ReferenceEquals(null, scenario) || scenario.RewindPoints == null
                || scenario.RewindPoints.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    $"Interaction seal persist ({ctx}): no rewind points - nothing to write");
                return result;
            }

            ReFlySessionMarker marker = scenario.ActiveReFlySessionMarker;
            if (marker != null)
            {
                result.SkippedLiveSession = true;
                ParsekLog.Verbose(Tag,
                    $"Interaction seal persist ({ctx}) skipped: live Re-Fly session " +
                    $"sess={marker.SessionId ?? "<no-id>"} rp={marker.RewindPointId ?? "<no-id>"} - " +
                    "the derived seal still refuses; the marker clear or the next load writes it");
                return result;
            }

            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                scenario.RecordingSupersedes
                ?? (IReadOnlyList<RecordingSupersedeRelation>)Array.Empty<RecordingSupersedeRelation>();
            var ic = CultureInfo.InvariantCulture;
            for (int i = 0; i < scenario.RewindPoints.Count; i++)
            {
                RewindPoint rp = scenario.RewindPoints[i];
                if (rp?.ChildSlots == null) continue;
                for (int s = 0; s < rp.ChildSlots.Count; s++)
                {
                    ChildSlot slot = rp.ChildSlots[s];
                    if (slot == null) continue;
                    string tipId = slot.EffectiveRecordingId(supersedes);
                    Recording tip = EffectiveState.FindCommittedRecordingByIdRaw(tipId);
                    if (tip == null || tip.MergeState != MergeState.CommittedProvisional)
                        continue;
                    result.Checked++;

                    SlotInteractionSeal.SealingClaim claim;
                    if (!SlotInteractionSeal.TryFindCommittedTreeClaim(rp, slot, out claim))
                        continue;

                    tip.MergeState = MergeState.Immutable;
                    tip.FilesDirty = true;
                    result.Sealed++;
                    ParsekLog.Info(Tag,
                        $"Interaction seal written: rp={rp.RewindPointId ?? "<no-id>"} " +
                        $"slot={slot.SlotIndex.ToString(ic)} tip={tipId} " +
                        $"mergeState=CommittedProvisional->Immutable claimTree={claim.TreeId ?? "<none>"} " +
                        $"kind={claim.Kind} bp={claim.BranchPointId ?? "<none>"} " +
                        $"claimUT={claim.UT.ToString("F1", ic)} claimant={claim.ClaimantRecordingId ?? "<none>"} " +
                        $"pid={claim.Pid.ToString(ic)} slotRec={claim.SlotRecordingId ?? "<none>"} " +
                        $"context={ctx} (design section 1.8 rule 3)");
                }
            }

            if (result.Sealed > 0)
            {
                // The reaper reads the tip MergeState directly; the bump rebuilds every cache
                // keyed on the supersede version (the value gate, the Unfinished Flights rows).
                scenario.BumpSupersedeStateVersion();
                result.RewindPointsReaped = RewindPointReaper.ReapOrphanedRPs();
                ParsekLog.Info(Tag,
                    $"Interaction seal persist ({ctx}): checked={result.Checked.ToString(ic)} " +
                    $"sealed={result.Sealed.ToString(ic)} rpsReaped={result.RewindPointsReaped.ToString(ic)}");
            }
            else
            {
                ParsekLog.Verbose(Tag,
                    $"Interaction seal persist ({ctx}): checked={result.Checked.ToString(ic)} sealed=0");
            }
            return result;
        }
    }
}
