using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Shared Unfinished Flights predicate and lookup helpers. UI, original
    /// tree commit, and re-fly merge classification all route through this
    /// class so stable-leaf membership cannot drift between call sites.
    /// </summary>
    internal static class UnfinishedFlightClassifier
    {
        private const string Tag = "UnfinishedFlights";
        internal const string RecordingActionReasonPrefix = "recordingAction:";

        /// <summary>What the player reads in place of a <c>recordingAction:</c> token.</summary>
        internal const string EarnedAfterSeparationText =
            "This flight earned something after the separation, so it stays as flown.";

        /// <summary>
        /// A refusal reason as the player reads it. Display sites only: the log and the command
        /// seam keep the token.
        /// </summary>
        internal static string PlayerReason(string reason)
            => reason != null
                && reason.StartsWith(RecordingActionReasonPrefix, StringComparison.Ordinal)
                ? EarnedAfterSeparationText
                : reason;

        /// <summary>
        /// Non-qualifying verdict for an EVA kerbal recording. Re-Fly is for
        /// vessel separations only, so an EVA kerbal never becomes an
        /// Unfinished Flight (owner ruling 2026-09-27).
        /// </summary>
        internal const string EvaNotSeparationReason = "evaNotSeparation";

        /// <summary>
        /// Classifier reason for a Landed / Splashed ending Parsek predicted (a chute descent
        /// it extrapolated to touchdown, <see cref="Recording.TerminalPredicted"/>): the
        /// separation stays an Unfinished Flight until it is flown or dismissed (owner ruling
        /// Q4c); a landing the player flew closes it as a stable terminal.
        /// </summary>
        internal const string PredictedTouchdownReason = "predictedTouchdown";

        /// <summary>Pure: a Landed / Splashed ending that is Parsek's own prediction.</summary>
        internal static bool IsPredictedTouchdown(Recording rec)
        {
            return rec != null
                && rec.TerminalPredicted
                && (rec.TerminalStateValue == TerminalState.Landed
                    || rec.TerminalStateValue == TerminalState.Splashed);
        }

        /// <summary>
        /// Non-qualifying verdict for a separation slot whose vessel put a crew
        /// member out on EVA after the separation, and that kerbal then joined a
        /// DIFFERENT vessel (boarded it, or his EVA history otherwise merged into a
        /// foreign vessel). A downstream structural / world interaction, like
        /// <c>downstreamBp</c> (owner ruling 2026-09-27, rule 2).
        /// </summary>
        internal const string EvaCrewJoinedForeignVesselReason = "evaCrewJoinedForeignVessel";

        /// <summary>
        /// Non-qualifying verdict for an asteroid or comet's own recording (a released
        /// rock). A released rock is never a Re-Fly slot (owner ruling 2026-11-15, "No
        /// Re-Fly for rocks"); the split author no longer gives it a slot, and this refuses
        /// one held by a Rewind Point authored before that ruling.
        /// </summary>
        internal const string SpaceObjectNotFlyableReason = "spaceObjectNotFlyable";

        /// <summary>
        /// True when <paramref name="rec"/> is an asteroid or comet's own recording: its
        /// vessel snapshot (the ghost snapshot when the vessel snapshot is gone) is a
        /// SpaceObject or carries only rock parts. A ship holding a grabbed rock is not one.
        /// Pure over the recording's snapshots.
        /// </summary>
        internal static bool IsSpaceObjectRecording(Recording rec, out string rule)
        {
            if (rec == null)
            {
                rule = "null-recording";
                return false;
            }
            ConfigNode snapshot = rec.VesselSnapshot ?? rec.GhostVisualSnapshot;
            return VesselSnapshotOps.IsSpaceObjectOnlySnapshot(snapshot, out rule);
        }

        /// <summary>
        /// Resolves the type of the branch point <paramref name="rp"/> was
        /// authored at, through the tree that owns <paramref name="rec"/>
        /// (the pending <paramref name="treeContext"/> first, then the committed
        /// trees). Null when the branch point cannot be found.
        /// </summary>
        internal static BranchPointType? ResolveRewindPointBranchType(
            Recording rec, RewindPoint rp, RecordingTree treeContext)
        {
            if (rp == null || string.IsNullOrEmpty(rp.BranchPointId)) return null;
            RecordingTree tree = EffectiveState.ResolveOwningTree(rec, treeContext);
            var bps = tree?.BranchPoints;
            if (bps == null) return null;
            for (int i = 0; i < bps.Count; i++)
            {
                var bp = bps[i];
                if (bp != null && string.Equals(bp.Id, rp.BranchPointId, StringComparison.Ordinal))
                    return bp.Type;
            }
            return null;
        }

        /// <summary>True when the recording is an EVA kerbal's own recording.</summary>
        internal static bool IsEvaKerbalRecording(Recording rec)
        {
            return rec != null && !string.IsNullOrEmpty(rec.EvaCrewName);
        }

        internal static bool Qualifies(
            Recording rec,
            ChildSlot slot,
            RewindPoint rp)
        {
            string reason;
            return TryQualify(rec, slot, rp, out reason);
        }

        internal static bool TryQualify(
            Recording rec,
            ChildSlot slot,
            RewindPoint rp,
            out string reason,
            RecordingTree treeContext = null,
            bool allowNotCommitted = false,
            int? focusSlotOverride = null,
            string askedForRecordingId = null)
        {
            reason = null;
            // Log lines only. A recording judged on behalf of another row may be asked about with
            // another rewind point than its own row uses, so it gets a line of its own: under one
            // key the two verdicts would replace each other at every draw.
            string recId = rec?.RecordingId ?? "<no-id>";
            if (askedForRecordingId != null)
                recId += " for=" + askedForRecordingId;

            if (rec == null)
            {
                reason = "nullRecording";
                LogVerdict(false, recId, reason, null);
                return false;
            }

            if (rec.MergeState != MergeState.Immutable
                && rec.MergeState != MergeState.CommittedProvisional
                && !(allowNotCommitted && rec.MergeState == MergeState.NotCommitted))
            {
                reason = "mergeState:" + rec.MergeState;
                LogVerdict(false, recId, reason, null);
                return false;
            }

            if (rp == null)
            {
                reason = "noMatchingRP";
                LogVerdict(false, recId, reason, null);
                return false;
            }

            if (slot == null)
            {
                reason = "noMatchingRpSlot";
                LogVerdict(false, recId, reason, $"rp={rp.RewindPointId ?? "<no-rp>"}");
                return false;
            }

            string parentBpId = rec.ParentBranchPointId;
            string childBpId = rec.ChildBranchPointId;
            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                GetScenarioSupersedes(ParsekScenario.Instance);
            bool matchesByOrigin = SlotMatchesRecordingOrigin(rec, slot, rp, supersedes);
            if (string.IsNullOrEmpty(parentBpId)
                && string.IsNullOrEmpty(childBpId)
                && !matchesByOrigin)
            {
                reason = "noParentBp";
                LogVerdict(false, recId, reason, null);
                return false;
            }

            bool matchesParent = !string.IsNullOrEmpty(parentBpId)
                && string.Equals(rp.BranchPointId, parentBpId, StringComparison.Ordinal);
            bool matchesChild = !string.IsNullOrEmpty(childBpId)
                && string.Equals(rp.BranchPointId, childBpId, StringComparison.Ordinal);
            if (!matchesParent && !matchesChild && !matchesByOrigin)
            {
                reason = "branchMismatch";
                LogVerdict(false, recId, reason,
                    $"parentBp={parentBpId ?? "<none>"} childBp={childBpId ?? "<none>"} rpBp={rp.BranchPointId ?? "<none>"}");
                return false;
            }

            string branchSide = matchesByOrigin && !matchesParent && !matchesChild
                ? "origin-only"
                : matchesChild && !matchesParent
                ? "active-parent-child"
                : "child";

            // A legacy Rewind Point authored at an EVA split (before the
            // 2026-09-27 ruling) offers no Re-Fly on EITHER side: rewinding to
            // the EVA moment to fly the vessel back is still an EVA Re-Fly. The
            // load-time sweep reaps such RPs; this closes the window before it
            // runs (for example a pending tree committed mid-session).
            BranchPointType? rpBranchType = ResolveRewindPointBranchType(rec, rp, treeContext);
            if (rpBranchType.HasValue && !RewindPointAuthor.IsReFlySplitType(rpBranchType.Value))
            {
                reason = EvaNotSeparationReason;
                LogVerdict(false, recId, reason,
                    WithBranchSide(
                        $"rp={rp.RewindPointId ?? "<no-rp>"} rpBp={rp.BranchPointId ?? "<none>"} rpBpType={rpBranchType.Value}",
                        branchSide));
                return false;
            }

            string spaceObjectRule;
            if (IsSpaceObjectRecording(rec, out spaceObjectRule))
            {
                reason = SpaceObjectNotFlyableReason;
                LogVerdict(false, recId, reason,
                    WithBranchSide(
                        $"rule={spaceObjectRule} rp={rp.RewindPointId ?? "<no-rp>"} slotControllable={slot.Controllable}",
                        branchSide));
                return false;
            }

            if (rec.IsDebris || !slot.Controllable)
            {
                reason = "notControllable";
                LogVerdict(false, recId, reason,
                    $"headIsDebris={rec.IsDebris} slotControllable={slot.Controllable}");
                return false;
            }

            // Owner ruling 2026-11-30 (design section 1.8): once a later committed mission
            // docks with, boards, grabs, adopts or otherwise uses this slot's vessel, the
            // slot is sealed - that mission fixed the vessel's history. Read before the
            // terminal so Stash (which overrides only the stable-terminal reasons) and the
            // merge-time classification see it too.
            SlotInteractionSeal.SealingClaim sealingClaim;
            if (SlotInteractionSeal.IsSlotSealed(rp, slot, rec, treeContext, out sealingClaim))
            {
                reason = sealingClaim.ReasonCode;
                LogVerdict(false, recId, reason,
                    WithBranchSide(
                        $"claimTree={sealingClaim.TreeId ?? "<none>"} route={sealingClaim.RouteId ?? "<none>"} " +
                        $"kind={sealingClaim.Kind} " +
                        $"bp={sealingClaim.BranchPointId ?? "<none>"} " +
                        $"claimUT={sealingClaim.UT.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)} " +
                        $"claimant={sealingClaim.ClaimantRecordingId ?? "<none>"}",
                        branchSide));
                return false;
            }

            // Walks chain hops, VesselSwitchContinuation branch points, and (owner
            // ruling 2026-09-27) the vessel's own EVA branch points plus a Board
            // that re-merges the same vessel with its own EVA crew. A stock Fly /
            // Switch-To glance, or a crew member stepping out for a report and
            // climbing back in, does not end the vessel's flight: the terminal
            // lives on the segment after it. Real splits (Undock / Dock /
            // JointBreak / Breakup / a Board by a foreign kerbal) still stop the
            // walk, so the downstreamBp reject below keeps its original meaning.
            // The (rec, slot, rp) subject and branchSide stay the ORIGIN's - only
            // the terminal is read through the walked segments.
            //
            // The walk starts at the slot stretch's HEAD, not at rec: a later vessel
            // segment of the same walked stretch (the continuation after an EVA) is a
            // slot member too, and it must reach the same verdict as the origin -
            // including the own-EVA crew registered at an EVA it never crossed itself
            // (rule 2) and the retry-blocking science they earned.
            Recording stretchHead = ResolveSlotStretchHead(rec, slot, treeContext);
            SlotVesselWalk walk = EffectiveState.WalkSlotVessel(
                stretchHead, treeContext, followOwnEvaBoard: true, collectDetail: true);
            Recording chainTip = walk?.Tip;
            if (chainTip == null)
            {
                reason = "noTerminal";
                LogVerdict(false, recId, reason, "tip=<null>");
                return false;
            }
            branchSide = WithWalkCounts(branchSide, walk);

            if (!string.IsNullOrEmpty(chainTip.ChildBranchPointId)
                && !string.Equals(chainTip.ChildBranchPointId, rp.BranchPointId, StringComparison.Ordinal))
            {
                bool destroyedTerminal = chainTip.TerminalStateValue.HasValue
                    && chainTip.TerminalStateValue.Value == TerminalState.Destroyed;
                bool hasResolvedDownstreamRp = HasResolvedRewindPointForBranch(
                    rec,
                    chainTip.ChildBranchPointId);

                // Owner ruling 2026-09-28: a debris-only staging the vessel flew past, and the
                // post-switch Launch branch a switch-away stamps on it, leave nothing re-flyable
                // downstream, so they do not end the Unfinished Flight at the earlier split.
                string blockingBpId = null;
                bool downstreamBlocks = !destroyedTerminal
                    && !hasResolvedDownstreamRp
                    && HasBlockingDownstreamBranch(
                        rec,
                        chainTip,
                        rp.BranchPointId,
                        EffectiveState.ResolveOwningTree(chainTip, treeContext),
                        out blockingBpId);
                if (!destroyedTerminal && !hasResolvedDownstreamRp && !downstreamBlocks)
                {
                    ParsekLog.VerboseOnChange(Tag,
                        $"uf-downstream-{recId}", chainTip.ChildBranchPointId,
                        $"TryQualify: rec={recId} downstream bp={chainTip.ChildBranchPointId} ignored " +
                        "(debris-only staging or post-switch Launch; nothing re-flyable downstream)");
                }

                if (downstreamBlocks || hasResolvedDownstreamRp)
                {
                    reason = "downstreamBp";
                    LogVerdict(false, recId, reason,
                        WithBranchSide(
                            $"chainTipChildBp={chainTip.ChildBranchPointId} matchedRpBp={rp.BranchPointId ?? "<none>"} " +
                            $"blockingBp={blockingBpId ?? chainTip.ChildBranchPointId} " +
                            $"downstreamRp={hasResolvedDownstreamRp} walkStop={walk.StopReason ?? "<none>"}",
                            branchSide));
                    return false;
                }
            }

            // Owner ruling 2026-09-27 rule 2: a crew member who stepped out of this
            // vessel after the separation and joined a DIFFERENT vessel (boarded it,
            // or his EVA history otherwise merged into a foreign vessel) is a
            // downstream structural / world interaction - the re-fly could not
            // rewrite the other vessel's history. A kerbal left standing on EVA, or
            // who died on it, does not block.
            if (walk.HasForeignJoin)
            {
                reason = EvaCrewJoinedForeignVesselReason;
                LogVerdict(false, recId, reason,
                    WithBranchSide(
                        $"kerbalRec={walk.ForeignJoinKerbalRecordingId ?? "<none>"} " +
                        $"joinBp={walk.ForeignJoinBranchPointId} joinType={walk.ForeignJoinBranchPointType}",
                        branchSide));
                return false;
            }

            if (chainTip.TerminalStateValue.HasValue
                && chainTip.TerminalStateValue.Value == TerminalState.Destroyed)
            {
                // Destruction is conclusive unless the child BranchPoint has a
                // real rewind route of its own. Crash/debris bookkeeping BPs do
                // not suppress the older playable split.
                return TerminalOutcomeQualifiesInternal(
                    rec, recId, chainTip, slot, rp, out reason, branchSide,
                    focusSlotOverride, safetySubject: stretchHead);
            }

            return TerminalOutcomeQualifiesInternal(
                rec, recId, chainTip, slot, rp, out reason, branchSide,
                focusSlotOverride, safetySubject: stretchHead);
        }

        /// <summary>
        /// The head of the own-vessel stretch <paramref name="rec"/> sits on: walked
        /// BACKWARD across switch-continuation, own-EVA and same-vessel-Board branch
        /// points (<see cref="EffectiveState.CollectOwnVesselStretchBackward"/>), stopping
        /// at the slot's origin and at a re-fly fork. <paramref name="rec"/> itself when
        /// it heads its stretch (the common case: a slot origin or a fork).
        /// </summary>
        internal static Recording ResolveSlotStretchHead(
            Recording rec, ChildSlot slot, RecordingTree treeContext)
        {
            if (rec == null) return null;
            if (slot != null
                && string.Equals(rec.RecordingId, slot.OriginChildRecordingId, StringComparison.Ordinal))
                return rec;
            if (string.IsNullOrEmpty(rec.ParentBranchPointId) && string.IsNullOrEmpty(rec.ChainId))
                return rec;
            List<Recording> back = EffectiveState.CollectOwnVesselStretchBackward(
                rec, treeContext, slot?.OriginChildRecordingId, double.NaN,
                stopBeforeSpanningRewind: false,
                alsoStopAtRecordingIds: EffectiveState.CollectSupersedeDestinationIds(
                    GetScenarioSupersedes(ParsekScenario.Instance)));
            return back.Count > 0 ? back[back.Count - 1] : rec;
        }

        private static bool TerminalOutcomeQualifiesInternal(
            Recording rec,
            string recId,
            Recording chainTip,
            ChildSlot slot,
            RewindPoint rp,
            out string reason,
            string branchSide,
            int? focusSlotOverride,
            Recording safetySubject = null)
        {
            reason = null;
            TerminalState? terminal = chainTip?.TerminalStateValue;
            // The retry-blocking action scan reads the slot stretch's head so every
            // stretch member sees the same walked history (see TryQualify).
            Recording safetyRec = safetySubject ?? rec;

            // Re-Fly is for vessel separations only (owner ruling 2026-09-27): an
            // EVA kerbal is never an Unfinished Flight, whatever its terminal
            // (Destroyed included). Checked before the terminal so a legacy EVA
            // Rewind Point in an existing career cannot surface a Re-Fly.
            if (IsEvaKerbalRecording(chainTip) || IsEvaKerbalRecording(rec))
            {
                string evaCrew = !string.IsNullOrEmpty(chainTip?.EvaCrewName)
                    ? chainTip.EvaCrewName
                    : rec?.EvaCrewName;
                reason = EvaNotSeparationReason;
                LogVerdict(false, recId, reason,
                    WithBranchSide(
                        $"terminal={(terminal.HasValue ? terminal.Value.ToString() : "<none>")} crew={evaCrew}",
                        branchSide));
                return false;
            }

            if (!terminal.HasValue)
            {
                reason = "noTerminal";
                LogVerdict(false, recId, reason, WithBranchSide("terminal=<none>", branchSide));
                return false;
            }

            if (terminal.Value == TerminalState.Destroyed)
            {
                if (TryRejectRecordingScopedWorldAction(
                    safetyRec, rp, slot, recId, out reason, WithBranchSide("terminal=Destroyed", branchSide)))
                    return false;

                reason = "crashed";
                LogVerdict(true, recId, reason, WithBranchSide("terminal=Destroyed", branchSide));
                return true;
            }

            // Owner ruling Q4c: a touchdown Parsek only predicted keeps the slot open, like a
            // suborbital arc, ahead of the Re-Fly focus override and the stable-terminal close.
            if (IsPredictedTouchdown(chainTip))
            {
                int predictedSlotListIndex = ResolveSlotListIndexByReference(rp, slot);
                string predictedDetail = WithBranchSide(
                    $"slot={predictedSlotListIndex} focusSlot={(rp != null ? rp.FocusSlotIndex : -1)} " +
                    $"terminal={terminal.Value} predicted=True",
                    branchSide);
                if (TryRejectRecordingScopedWorldAction(
                    safetyRec, rp, slot, recId, out reason, predictedDetail))
                    return false;

                reason = PredictedTouchdownReason;
                LogVerdict(true, recId, reason, predictedDetail);
                return true;
            }

            // Re-Fly merge focus override (v0.9.1, design §4.6).
            // The Re-Fly merge call site passes the merge-time slot index in
            // focusSlotOverride. When the slot the player chose to fly
            // matches the override and the chain tip is a stable terminal,
            // the merge concludes the engagement: return
            // stableTerminalFocusSlot so SupersedeCommit closes the slot
            // (the slot's effective tip MergeState becomes Immutable). The override path
            // intentionally precedes the stashed-keep-open branch (a
            // stashed slot Re-Flown to a stable conclusion also seals) and
            // the noFocusSignalOrbiting / static focus checks below (the
            // override IS the focus signal for THIS merge regardless of
            // rp.FocusSlotIndex). World-action seals still fire here so
            // recordingAction:* wins ahead of stableTerminalFocusSlot when
            // applicable. Recovered/Docked are excluded from the override
            // path because they fall through to the existing stableTerminal
            // close + IsHardSafetyTerminal auto-seal; Boarded / Destroyed
            // returned earlier above. SubOrbital is also excluded: a
            // suborbital arc is "still in flight" (the vessel will crash,
            // land, splash, or with a burn reach orbit) and is not a
            // conclusive outcome, so it falls through to the
            // stableLeafUnconcluded branch below and keeps the slot open.
            // Non-Re-Fly callers pass null and follow the existing stashed
            // / focus / orbit flow unchanged.
            if (focusSlotOverride.HasValue && rp != null
                && IsReFlyOverrideStableTerminal(terminal.Value))
            {
                int overrideSlotListIndex = ResolveSlotListIndexByReference(rp, slot);
                if (overrideSlotListIndex == focusSlotOverride.Value)
                {
                    string overrideDetail = WithBranchSide(
                        $"slot={overrideSlotListIndex} focusSlot={rp.FocusSlotIndex} focusSlotOverride={focusSlotOverride.Value} terminal={terminal.Value}",
                        branchSide);
                    if (TryRejectRecordingScopedWorldAction(
                        safetyRec, rp, slot, recId, out reason, overrideDetail))
                        return false;

                    reason = "stableTerminalFocusSlot";
                    LogVerdict(false, recId, reason, overrideDetail);
                    return false;
                }
            }

            if (slot?.Stashed == true && StashedTerminalQualifies(chainTip))
            {
                int stashedSlotListIndex = ResolveSlotListIndexByReference(rp, slot);
                int focusSlotIndex = rp != null ? rp.FocusSlotIndex : -1;
                string detail = WithBranchSide(
                    $"slot={stashedSlotListIndex} focusSlot={focusSlotIndex} terminal={terminal.Value} stashedRealTime={slot.StashedRealTime ?? "<none>"}",
                    branchSide);
                if (TryRejectRecordingScopedWorldAction(
                    safetyRec, rp, slot, recId, out reason, detail))
                    return false;

                reason = "stashedStableLeaf";
                LogVerdict(true, recId, reason, detail);
                return true;
            }

            if (terminal.Value != TerminalState.Orbiting
                && terminal.Value != TerminalState.SubOrbital)
            {
                reason = "stableTerminal";
                LogVerdict(false, recId, reason,
                    WithBranchSide($"terminal={terminal.Value}", branchSide));
                return false;
            }

            if (rp == null)
            {
                int fallbackSlotListIndex = ResolveSlotListIndexByReference(null, slot);
                reason = "noFocusSignalOrbiting";
                LogVerdict(false, recId, reason,
                    WithBranchSide(
                        $"terminal={terminal.Value} slot={fallbackSlotListIndex} focusSlot=-1",
                        branchSide));
                return false;
            }

            int slotListIndex = ResolveSlotListIndexByReference(rp, slot);
            string focusSlotLogValue = focusSlotOverride.HasValue
                ? $"{rp.FocusSlotIndex} focusSlotOverride={focusSlotOverride.Value}"
                : rp.FocusSlotIndex.ToString();
            if (rp.FocusSlotIndex < 0)
            {
                reason = "noFocusSignalOrbiting";
                LogVerdict(false, recId, reason,
                    WithBranchSide(
                        $"terminal={terminal.Value} slot={slotListIndex} focusSlot={focusSlotLogValue}",
                        branchSide));
                return false;
            }

            // Static-focus seal: only Orbiting concludes the engagement on the
            // focus slot. SubOrbital falls through to the stableLeafUnconcluded
            // branch below because a suborbital arc is still in flight: the
            // vessel will crash, land, splash, or with a burn reach orbit.
            // Sealing the slot here would close the loop before the outcome is
            // known. Keeping the slot open for SubOrbital lines up with the
            // Re-Fly override path above (which also excludes SubOrbital) and
            // with TerminalKindClassifier.Classify (which routes SubOrbital to
            // InFlight, not Landed).
            if (slotListIndex == rp.FocusSlotIndex
                && terminal.Value == TerminalState.Orbiting)
            {
                reason = "stableTerminalFocusSlot";
                LogVerdict(false, recId, reason,
                    WithBranchSide(
                        $"slot={slotListIndex} focusSlot={focusSlotLogValue} terminal={terminal.Value}",
                        branchSide));
                return false;
            }

            if (terminal.Value == TerminalState.Orbiting
                || terminal.Value == TerminalState.SubOrbital)
            {
                string detail = WithBranchSide(
                    $"slot={slotListIndex} focusSlot={focusSlotLogValue} terminal={terminal.Value}",
                    branchSide);
                if (TryRejectRecordingScopedWorldAction(
                    safetyRec, rp, slot, recId, out reason, detail))
                    return false;

                reason = "stableLeafUnconcluded";
                LogVerdict(true, recId, reason, detail);
                return true;
            }

            reason = "stableTerminal";
            LogVerdict(false, recId, reason,
                WithBranchSide(
                    $"slot={slotListIndex} focusSlot={focusSlotLogValue} terminal={terminal.Value}",
                    branchSide));
            return false;
        }

        /// <summary>
        /// Stable terminals that the Re-Fly merge focus override seals on the
        /// player-chosen slot. Recovered / Docked / Boarded are excluded
        /// because they reach the slot-close path through their own existing
        /// branches (Boarded EVA returns at the EVA branch above, Recovered /
        /// Docked fall through to <c>stableTerminal</c> +
        /// <c>IsHardSafetyTerminal</c> auto-seal in
        /// <see cref="SupersedeCommit"/>). Destroyed returned earlier as
        /// <c>crashed</c>. SubOrbital is also excluded: a suborbital arc is
        /// still in flight (the vessel will crash, land, splash, or with a
        /// burn reach orbit), so it falls through to
        /// <c>stableLeafUnconcluded</c> and keeps the slot open. This aligns
        /// the slot-close contract with <see cref="TerminalKindClassifier.Classify"/>,
        /// which already routes SubOrbital to <c>InFlight</c>.
        /// </summary>
        private static bool IsReFlyOverrideStableTerminal(TerminalState terminal)
        {
            switch (terminal)
            {
                case TerminalState.Orbiting:
                case TerminalState.Landed:
                case TerminalState.Splashed:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Site A of design section 2.12 Rule 1: a slot whose retire set holds a
        /// sealing row (anything the flight gained, a contract outcome, a flight-tagged
        /// spend) is not an Unfinished Flight, reason <c>recordingAction:Type:ActionId</c>.
        /// </summary>
        private static bool TryRejectRecordingScopedWorldAction(
            Recording rec,
            RewindPoint rp,
            ChildSlot slot,
            string recId,
            out string reason,
            string detail)
        {
            reason = null;
            if (rec == null)
                return false;

            string actionSummary;
            if (!SupersedeCommit.RetireSetHoldsSealingRow(
                    rec, rp, slot, out actionSummary))
                return false;

            reason = RecordingActionReasonPrefix + actionSummary;
            LogVerdict(false, recId, reason, detail);
            return true;
        }

        /// <summary>
        /// The closed slot of a safely ended ship that can still be flown again: the row's Fly
        /// (<c>RecordingsTableUI.TryResolveSafeEndingRewindPoint</c>, one row per slot) and the
        /// StashSlot test command, which opens the slot, both read it.
        /// </summary>
        internal static bool TryResolveStashableRewindPointForRecording(
            Recording rec,
            out RewindPoint rp,
            out int slotListIndex,
            out string reason,
            EffectiveState.RewindSlotClaims claims = null)
        {
            rp = null;
            slotListIndex = -1;
            reason = null;

            if (rec == null)
            {
                reason = "recording-null";
                return false;
            }

            var scenario = ParsekScenario.Instance;
            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                !object.ReferenceEquals(null, scenario)
                    ? scenario.RecordingSupersedes
                    : null;
            if (!EffectiveState.IsVisible(rec, supersedes))
            {
                reason = "recording is superseded";
                return false;
            }

            string resolveReason;
            if (!TryResolveRewindPointForRecording(rec, out rp, out slotListIndex, out resolveReason, claims)
                || rp?.ChildSlots == null
                || slotListIndex < 0
                || slotListIndex >= rp.ChildSlots.Count)
            {
                reason = resolveReason ?? "noMatchingRpSlot";
                rp = null;
                slotListIndex = -1;
                return false;
            }

            var slot = rp.ChildSlots[slotListIndex];
            if (slot == null)
            {
                reason = "slot-null";
                rp = null;
                slotListIndex = -1;
                return false;
            }

            if (slot.Stashed)
            {
                reason = "alreadyStashed";
                rp = null;
                slotListIndex = -1;
                return false;
            }

            if (slot.SealedForGood)
            {
                reason = "sealedForGood";
                rp = null;
                slotListIndex = -1;
                return false;
            }

            string defaultReason;
            Recording openReFlight;
            if (TryQualify(rec, slot, rp, out defaultReason)
                || HoldsOpenReFlight(rec, slot, rp, out openReFlight))
            {
                reason = "alreadyUnfinishedFlight";
                rp = null;
                slotListIndex = -1;
                return false;
            }

            // The good ending is no longer the ship's: the Re-Fly that replaced it has its own row,
            // and a Seal here would close that flight's slot.
            if (OwnEndingWasReplaced(rec, supersedes))
            {
                reason = "endingReplaced";
                rp = null;
                slotListIndex = -1;
                return false;
            }

            if (!IsManualStashOverrideReason(defaultReason))
            {
                reason = defaultReason ?? "notStashable";
                rp = null;
                slotListIndex = -1;
                return false;
            }

            // REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE: the stash terminal read pairs
            // with the TryQualify reject above, which already hops switch
            // continuations, so it must read the terminal over the same recording.
            Recording chainTip = EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(rec, null);
            TerminalState? terminal = chainTip?.TerminalStateValue;
            if (!terminal.HasValue)
            {
                reason = "noTerminal";
                rp = null;
                slotListIndex = -1;
                return false;
            }

            if (!StashedTerminalQualifies(chainTip))
            {
                reason = StashedTerminalQualifies(terminal.Value)
                    ? "unsafeTerminal:recoveredAfterCommit"
                    : "unsafeTerminal:" + terminal.Value;
                rp = null;
                slotListIndex = -1;
                return false;
            }

            string actionSummary;
            if (SupersedeCommit.RetireSetHoldsSealingRow(rec, rp, slot, out actionSummary))
            {
                reason = RecordingActionReasonPrefix + actionSummary;
                rp = null;
                slotListIndex = -1;
                return false;
            }

            reason = null;
            return true;
        }

        internal static bool TryResolveRewindPointForRecording(
            Recording rec,
            out RewindPoint rp,
            out int slotListIndex)
        {
            string reason;
            return TryResolveRewindPointForRecording(rec, out rp, out slotListIndex, out reason);
        }

        internal static bool TryResolveRewindPointForRecording(
            Recording rec,
            out RewindPoint rp,
            out int slotListIndex,
            out string rejectReason,
            EffectiveState.RewindSlotClaims claims = null)
        {
            rp = null;
            slotListIndex = -1;
            rejectReason = null;
            if (rec == null)
            {
                rejectReason = "recording-null";
                return false;
            }

            string parentBp = rec.ParentBranchPointId;
            string childBp = rec.ChildBranchPointId;
            bool hasBranchLink =
                !string.IsNullOrEmpty(parentBp)
                || !string.IsNullOrEmpty(childBp);

            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario) || scenario.RewindPoints == null)
            {
                rejectReason = "noScenario";
                return false;
            }

            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                scenario.RecordingSupersedes
                ?? (IReadOnlyList<RecordingSupersedeRelation>)Array.Empty<RecordingSupersedeRelation>();
            bool matchedRp = false;
            List<string> matchedRps = null;

            if (TryResolveRewindPointForBranch(
                rec,
                childBp,
                supersedes,
                claims,
                ref matchedRp,
                ref matchedRps,
                out rp,
                out slotListIndex))
            {
                return true;
            }

            if (!string.Equals(parentBp, childBp, StringComparison.Ordinal)
                && TryResolveRewindPointForBranch(
                    rec,
                    parentBp,
                    supersedes,
                    claims,
                    ref matchedRp,
                    ref matchedRps,
                    out rp,
                    out slotListIndex))
            {
                return true;
            }

            if (rec.MergeState != MergeState.NotCommitted
                && TryResolveRewindPointByOriginSlot(
                    rec,
                    scenario.RewindPoints,
                    supersedes,
                    out rp,
                    out slotListIndex,
                    claims))
            {
                return true;
            }

            if (!hasBranchLink)
            {
                rejectReason = "noParentBp";
                return false;
            }

            rejectReason = matchedRp ? "noMatchingRpSlot" : "noMatchingRP";
            if (matchedRp)
            {
                string recId = rec.RecordingId ?? "<no-id>";
                ParsekLog.VerboseOnChange(
                    Tag,
                    $"uf-resolve-{recId}",
                    rejectReason,
                    $"IsUnfinishedFlight=false rec={recId} reason={rejectReason} " +
                    $"matches={(matchedRps?.Count ?? 0)} [{string.Join(",", matchedRps ?? (IEnumerable<string>)Array.Empty<string>())}]");
            }

            return false;
        }

        internal static bool TryResolveRewindPointByOriginSlot(
            Recording rec,
            IReadOnlyList<RewindPoint> rewindPoints,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            out RewindPoint rp,
            out int slotListIndex,
            EffectiveState.RewindSlotClaims claims = null)
        {
            rp = null;
            slotListIndex = -1;
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                return false;
            if (rewindPoints == null)
                return false;

            double bestUt = double.NegativeInfinity;
            for (int i = 0; i < rewindPoints.Count; i++)
            {
                var candidate = rewindPoints[i];
                if (candidate == null) continue;
                int resolved = EffectiveState.ResolveRewindPointSlotIndexForRecording(
                    candidate, rec, supersedes, claims);
                if (resolved < 0)
                    continue;

                double candidateUt = candidate.UT;
                if (rp != null && candidateUt < bestUt)
                    continue;

                rp = candidate;
                slotListIndex = resolved;
                bestUt = candidateUt;
            }

            return rp != null;
        }

        private static bool TryResolveRewindPointForBranch(
            Recording rec,
            string branchPointId,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            EffectiveState.RewindSlotClaims claims,
            ref bool matchedRp,
            ref List<string> matchedRps,
            out RewindPoint rp,
            out int slotListIndex)
        {
            rp = null;
            slotListIndex = -1;
            if (rec == null || string.IsNullOrEmpty(branchPointId))
                return false;

            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario) || scenario.RewindPoints == null)
                return false;

            for (int i = 0; i < scenario.RewindPoints.Count; i++)
            {
                var candidate = scenario.RewindPoints[i];
                if (candidate == null) continue;
                if (!string.Equals(candidate.BranchPointId, branchPointId, StringComparison.Ordinal))
                    continue;

                matchedRp = true;
                if (matchedRps == null)
                    matchedRps = new List<string>();
                matchedRps.Add($"{candidate.RewindPointId ?? "<no-rp>"}@{candidate.BranchPointId ?? "<no-bp>"}");
                int resolved = EffectiveState.ResolveRewindPointSlotIndexForRecording(
                    candidate, rec, supersedes, claims);
                if (resolved < 0)
                    continue;

                rp = candidate;
                slotListIndex = resolved;
                return true;
            }

            return false;
        }

        /// <summary>
        /// True when a branch point the walked tip is a parent of (other than the rewind point's
        /// own) ends re-flyability at the earlier split. Every such branch is checked by parent
        /// id, not only the tip's <c>ChildBranchPointId</c>, because a later staging overwrites
        /// that link; one before the rewind point's own branch is not downstream and is skipped.
        /// Non-blocking (owner ruling 2026-09-28): a post-switch Launch branch, and a
        /// Breakup / JointBreak with at least one recorded child, all of them debris with another
        /// pid, and no rewind point of its own. Anything unresolvable or childless blocks, as
        /// before. The same shape does not count as a structural mutation at a Re-Fly merge
        /// (<c>SupersedeCommit.HasReFlySessionStructuralMutation</c>).
        /// </summary>
        internal static bool HasBlockingDownstreamBranch(
            Recording rec,
            Recording chainTip,
            string rewindBranchPointId,
            RecordingTree tree,
            out string blockingBranchPointId)
        {
            blockingBranchPointId = null;
            if (chainTip == null || tree?.BranchPoints == null)
            {
                blockingBranchPointId = chainTip?.ChildBranchPointId;
                return !string.IsNullOrEmpty(blockingBranchPointId);
            }

            double rewindUT = double.NegativeInfinity;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint candidate = tree.BranchPoints[b];
                if (candidate != null
                    && string.Equals(candidate.Id, rewindBranchPointId, StringComparison.Ordinal))
                {
                    rewindUT = candidate.UT;
                    break;
                }
            }

            bool sawChildLink = false;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (bp == null || string.Equals(bp.Id, rewindBranchPointId, StringComparison.Ordinal))
                    continue;
                bool isChildLink = string.Equals(bp.Id, chainTip.ChildBranchPointId, StringComparison.Ordinal);
                bool isParent = bp.ParentRecordingIds != null
                    && bp.ParentRecordingIds.Contains(chainTip.RecordingId);
                if (!isChildLink && !isParent)
                    continue;
                if (isChildLink)
                    sawChildLink = true;
                // Only a branch at or after the rewind point is downstream of it.
                if (!isChildLink && bp.UT < rewindUT)
                    continue;
                if (RecordingTree.IsKerbalSideBranch(bp.Type))
                    continue;
                if (!IsNonBlockingDownstreamBranch(bp, chainTip, tree)
                    || (rec != null && HasResolvedRewindPointForBranch(rec, bp.Id)))
                {
                    blockingBranchPointId = bp.Id;
                    return true;
                }
            }

            // A dangling child link (branch point missing from the tree) blocks, as before.
            if (!sawChildLink && !string.IsNullOrEmpty(chainTip.ChildBranchPointId)
                && !string.Equals(chainTip.ChildBranchPointId, rewindBranchPointId, StringComparison.Ordinal))
            {
                blockingBranchPointId = chainTip.ChildBranchPointId;
                return true;
            }
            return false;
        }

        internal static bool IsNonBlockingDownstreamBranch(
            BranchPoint bp, Recording chainTip, RecordingTree tree)
        {
            if (bp == null || chainTip == null)
                return false;
            if (bp.Type == BranchPointType.Launch)
                return true;
            if (bp.Type != BranchPointType.Breakup && bp.Type != BranchPointType.JointBreak)
                return false;
            // At least one recorded child, all debris: an empty branch has not shown that
            // it dropped only debris, so it keeps blocking as before.
            if (bp.ChildRecordingIds == null || bp.ChildRecordingIds.Count == 0
                || tree?.Recordings == null)
                return false;
            for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
            {
                if (bp.ChildRecordingIds[c] == null
                    || !tree.Recordings.TryGetValue(bp.ChildRecordingIds[c], out Recording child)
                    || child == null
                    || !child.IsDebris
                    || child.VesselPersistentId == chainTip.VesselPersistentId)
                    return false;
            }
            return true;
        }

        private static bool HasResolvedRewindPointForBranch(
            Recording rec,
            string branchPointId)
        {
            bool matchedRp = false;
            List<string> matchedRps = null;
            RewindPoint rp;
            int slotListIndex;
            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                ParsekScenario.Instance?.RecordingSupersedes
                ?? (IReadOnlyList<RecordingSupersedeRelation>)Array.Empty<RecordingSupersedeRelation>();

            return TryResolveRewindPointForBranch(
                rec,
                branchPointId,
                supersedes,
                null,
                ref matchedRp,
                ref matchedRps,
                out rp,
                out slotListIndex);
        }

        internal static int ResolveSlotListIndexForRecording(RewindPoint rp, Recording rec)
        {
            var supersedes = ParsekScenario.Instance?.RecordingSupersedes
                ?? (IReadOnlyList<RecordingSupersedeRelation>)Array.Empty<RecordingSupersedeRelation>();
            return EffectiveState.ResolveRewindPointSlotIndexForRecording(rp, rec, supersedes);
        }

        internal static bool IsUnfinishedFlightCandidateShape(Recording rec)
            => IsUnfinishedFlightCandidateShape(rec, null);

        internal static bool IsUnfinishedFlightCandidateShape(
            Recording rec,
            RecordingTree treeContext,
            EffectiveState.RewindSlotClaims claims = null)
        {
            if (rec == null) return false;
            if (rec.MergeState != MergeState.Immutable
                && rec.MergeState != MergeState.CommittedProvisional)
                return false;
            bool hasBranchLink =
                !string.IsNullOrEmpty(rec.ParentBranchPointId)
                || !string.IsNullOrEmpty(rec.ChildBranchPointId);
            if (!hasBranchLink && !HasOriginSlotMatchForRecording(rec, claims))
                return false;

            // Same switch-continuation walk as TryQualify: a recording whose own
            // terminal was left unstamped because a stock Fly / Switch-To glance
            // closed it mid-flight still has a candidate SHAPE — the terminal
            // lives on the continuation segment downstream of the
            // VesselSwitchContinuation branch point.
            Recording terminalRec = EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(
                rec, treeContext);
            if (terminalRec == null || !terminalRec.TerminalStateValue.HasValue)
                return false;

            // Same EVA gate as TerminalOutcomeQualifiesInternal: an EVA kerbal
            // never has an Unfinished Flight shape.
            if (IsEvaKerbalRecording(rec) || IsEvaKerbalRecording(terminalRec))
                return false;

            var terminal = terminalRec.TerminalStateValue.Value;
            if (terminal == TerminalState.Destroyed)
                return true;
            if (IsPredictedTouchdown(terminalRec))
                return true;
            return terminal == TerminalState.Orbiting
                || terminal == TerminalState.SubOrbital;
        }

        internal static bool IsVisibleUnfinishedFlight(
            Recording rec, out string reason, EffectiveState.RewindSlotClaims claims = null)
        {
            reason = null;
            bool defaultCandidate = IsUnfinishedFlightCandidateShape(rec, null, claims);
            bool stashedCandidate = !defaultCandidate
                && AnySlotStashed()
                && IsPotentialManualStashShape(rec, claims)
                && HasStashedResolvedSlot(rec, claims);
            if (!defaultCandidate && !stashedCandidate && !OriginSlotHoldsOpenReFlight(rec, claims))
            {
                reason = "not an unfinished flight";
                return false;
            }

            var scenario = ParsekScenario.Instance;
            var supersedes = !object.ReferenceEquals(null, scenario)
                ? scenario.RecordingSupersedes
                : null;
            if (!EffectiveState.IsVisible(rec, supersedes))
            {
                reason = "recording is superseded";
                return false;
            }

            if (!EffectiveState.IsUnfinishedFlight(rec, claims))
            {
                reason = "no matching rewind point or slot";
                return false;
            }

            return true;
        }

        /// <summary>
        /// True when <paramref name="rec"/> is the slot's origin, still visible in front of a good
        /// ending that a merged Re-Fly replaced, and that Re-Fly left the slot open (it crashed, or
        /// ended sub-orbital). A merge cuts an origin that began before the separation: its first
        /// piece stays, and only the later one is superseded. That piece draws the slot's row, but
        /// its own walk (<see cref="EffectiveState.WalkSlotVessel"/>) follows no supersede and
        /// still reads the replaced ending, so the row is judged by the Re-Fly.
        /// </summary>
        internal static bool HoldsOpenReFlight(
            Recording rec, ChildSlot slot, RewindPoint rp, out Recording reFlight)
        {
            reFlight = null;
            if (rec == null || slot == null || rp == null
                || !string.Equals(rec.RecordingId, slot.OriginChildRecordingId, StringComparison.Ordinal))
                return false;

            var supersedes = GetScenarioSupersedes(ParsekScenario.Instance);
            if (supersedes.Count == 0 || !EffectiveState.IsVisible(rec, supersedes))
                return false;
            string tipId = slot.EffectiveRecordingId(supersedes);
            if (string.IsNullOrEmpty(tipId)
                || string.Equals(tipId, rec.RecordingId, StringComparison.Ordinal))
                return false;
            Recording tip = EffectiveState.FindCommittedRecordingByIdRaw(tipId);
            if (tip == null || tip.MergeState != MergeState.CommittedProvisional)
                return false;
            if (!OwnEndingWasReplaced(rec, supersedes))
                return false;

            string reason;
            if (!TryQualify(tip, slot, rp, out reason, askedForRecordingId: rec.RecordingId))
                return false;
            reFlight = tip;
            return true;
        }

        /// <summary>
        /// Whether an open Unfinished Flight is one the player has to look at, and so is listed
        /// (owner ruling 2026-12-29, rewind design 1.9): it crashed, it is still falling, or its
        /// landing is only Parsek's prediction. A ship left in orbit or on its way out of its
        /// body's pull needs nothing: its slot stays open, and Fly and Seal are on its own row.
        /// This decides only what is listed. Whether a slot is open, keeps its rewind point and
        /// can be flown is <see cref="TryQualify"/>'s to say, so nothing may be closed by this.
        /// Call it for a recording <see cref="EffectiveState.IsUnfinishedFlight(Recording)"/>
        /// admits.
        /// </summary>
        internal static bool NeedsAttention(Recording rec, ChildSlot slot, RewindPoint rp)
        {
            // Asked first: a Re-Fly that replaced this row's ending is what the row stands for,
            // also when the replaced ending would qualify by itself.
            Recording reFlight;
            Recording subject = HoldsOpenReFlight(rec, slot, rp, out reFlight) ? reFlight : rec;
            // The ending TryQualify judged: the same head and the same walk.
            Recording ending = EffectiveState.WalkSlotVessel(
                ResolveSlotStretchHead(subject, slot, null), null,
                followOwnEvaBoard: true, collectDetail: false)?.Tip;

            string reason;
            bool listed = EndingNeedsAttention(ending, slot != null && slot.Stashed, out reason);
            string recId = rec?.RecordingId ?? "<no-id>";
            string verdict = $"UnfinishedFlightListed={(listed ? "true" : "false")} rec={recId} reason={reason} " +
                $"terminal={(ending?.TerminalStateValue.HasValue == true ? ending.TerminalStateValue.Value.ToString() : "<none>")} " +
                $"ending={ending?.RecordingId ?? "<none>"} rp={rp?.RewindPointId ?? "<no-rp>"} " +
                $"slot={ResolveSlotListIndexByReference(rp, slot)}";
            ParsekLog.VerboseOnChange(Tag, $"uf-listed-{recId}", verdict, verdict);
            return listed;
        }

        /// <summary>
        /// The rule of <see cref="NeedsAttention"/> over the ending alone. A slot an older version
        /// stashed stays listed whatever its ending: the player put it there. An ending that
        /// cannot be read is listed, so no flight goes missing.
        /// </summary>
        internal static bool EndingNeedsAttention(Recording ending, bool stashed, out string reason)
        {
            if (stashed)
            {
                reason = "stashed";
                return true;
            }
            TerminalState? terminal = ending?.TerminalStateValue;
            if (!terminal.HasValue)
            {
                reason = "endingUnknown";
                return true;
            }
            if (terminal.Value == TerminalState.Destroyed)
            {
                reason = "crashed";
                return true;
            }
            if (IsPredictedTouchdown(ending))
            {
                reason = PredictedTouchdownReason;
                return true;
            }
            if (terminal.Value == TerminalState.SubOrbital && !EscapingEnding.Is(ending))
            {
                reason = "falling";
                return true;
            }
            reason = terminal.Value == TerminalState.SubOrbital ? "escaping" : "safe";
            return false;
        }

        /// <summary>True when a merged Re-Fly replaced the ending that the recording's own walk
        /// reads.</summary>
        private static bool OwnEndingWasReplaced(
            Recording rec, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (supersedes == null || supersedes.Count == 0)
                return false;
            Recording ownEnding = EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(rec, null);
            return ownEnding != null && !EffectiveState.IsVisible(ownEnding, supersedes);
        }

        private static bool IsSlotOrigin(Recording rec)
        {
            var scenario = ParsekScenario.Instance;
            List<RewindPoint> points = object.ReferenceEquals(null, scenario) ? null : scenario.RewindPoints;
            for (int i = 0; points != null && i < points.Count; i++)
            {
                List<ChildSlot> slots = points[i]?.ChildSlots;
                for (int s = 0; slots != null && s < slots.Count; s++)
                    if (string.Equals(slots[s]?.OriginChildRecordingId, rec.RecordingId, StringComparison.Ordinal))
                        return true;
            }
            return false;
        }

        private static bool OriginSlotHoldsOpenReFlight(
            Recording rec, EffectiveState.RewindSlotClaims claims)
        {
            RewindPoint rp;
            int slotListIndex;
            string reason;
            Recording reFlight;
            return rec != null
                && GetScenarioSupersedes(ParsekScenario.Instance).Count > 0
                && IsSlotOrigin(rec)
                && TryResolveRewindPointForRecording(rec, out rp, out slotListIndex, out reason, claims)
                && rp?.ChildSlots != null
                && slotListIndex >= 0 && slotListIndex < rp.ChildSlots.Count
                && HoldsOpenReFlight(rec, rp.ChildSlots[slotListIndex], rp, out reFlight);
        }

        /// <summary>Whether any slot of the save is stashed: most saves have none, and then no
        /// drawn row needs the slot walks below.</summary>
        private static bool AnySlotStashed()
        {
            var scenario = ParsekScenario.Instance;
            List<RewindPoint> points = object.ReferenceEquals(null, scenario) ? null : scenario.RewindPoints;
            for (int i = 0; points != null && i < points.Count; i++)
            {
                List<ChildSlot> slots = points[i]?.ChildSlots;
                for (int s = 0; slots != null && s < slots.Count; s++)
                    if (slots[s] != null && slots[s].Stashed)
                        return true;
            }
            return false;
        }

        internal static bool IsPotentialManualStashShape(
            Recording rec, EffectiveState.RewindSlotClaims claims = null)
        {
            if (rec == null) return false;
            if (rec.MergeState != MergeState.Immutable
                && rec.MergeState != MergeState.CommittedProvisional)
                return false;
            // The first piece of a launch the optimizer cut has no branch link of its own (the
            // cut moves the child link to the last piece), yet it is the slot's origin and the
            // one row that draws the slot's buttons, as in IsUnfinishedFlightCandidateShape.
            if (string.IsNullOrEmpty(rec.ParentBranchPointId)
                && string.IsNullOrEmpty(rec.ChildBranchPointId)
                && !HasOriginSlotMatchForRecording(rec, claims))
                return false;

            // REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE: mirrors the candidate-shape gate
            // IsUnfinishedFlightCandidateShape, which hops switch continuations; a
            // stash shape read on the bare chain walk would see no terminal at all.
            Recording terminalRec = EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(rec, null);
            // An EVA kerbal is never re-flyable, so it has no stash shape either.
            if (IsEvaKerbalRecording(rec) || IsEvaKerbalRecording(terminalRec))
                return false;
            return terminalRec != null
                && terminalRec.TerminalStateValue.HasValue
                && StashedTerminalQualifies(terminalRec);
        }

        /// <summary>
        /// Returns true only for open manual-stash slots. A stashed slot
        /// whose effective tip has been sealed to
        /// <see cref="MergeState.Immutable"/> is closed; the tip MergeState
        /// is the single open/closed source of truth, matching
        /// <see cref="RewindPointReaper.IsReapEligible"/>'s closed-slot rule.
        /// </summary>
        internal static bool HasStashedResolvedSlot(
            Recording rec, EffectiveState.RewindSlotClaims claims = null)
        {
            RewindPoint rp;
            int slotListIndex;
            string reason;
            if (!TryResolveRewindPointForRecording(rec, out rp, out slotListIndex, out reason, claims))
                return false;

            if (rp?.ChildSlots == null
                || slotListIndex < 0
                || slotListIndex >= rp.ChildSlots.Count)
                return false;

            var slot = rp.ChildSlots[slotListIndex];
            // Pass rec as the candidate: when rec is itself the slot's effective
            // tip (the common stashed-leaf case) its MergeState is read directly,
            // so this works without rec being registered in CommittedRecordings
            // (unit-test fixtures pass an unregistered recording).
            return slot?.Stashed == true && IsSlotEffectiveTipOpen(slot, rec);
        }

        /// <summary>
        /// Returns true iff the slot's effective chain+supersede tip is a
        /// re-flyable OPEN Unfinished Flight, i.e. the tip MergeState is
        /// <see cref="MergeState.CommittedProvisional"/>. A tip that is
        /// <see cref="MergeState.Immutable"/> (sealed / concluded / canon),
        /// <see cref="MergeState.NotCommitted"/> (recorder still running, not a
        /// re-flyable row yet), or unresolved (null / orphan) returns false.
        /// This is the UI / UF-row "show as re-flyable" predicate, derived from
        /// the same tip MergeState that is the single open/closed source of
        /// truth after the slot.Sealed bit was collapsed into MergeState.
        /// NOTE the reaper's reap-eligibility rule is RELATED but not identical:
        /// it keeps an RP alive when a tip is CommittedProvisional OR
        /// NotCommitted (never reap a live recorder), and reaps only when every
        /// tip is Immutable. So this predicate and the reaper agree on CP (open)
        /// and Immutable (closed) but differ on NotCommitted by design.
        /// </summary>
        internal static bool IsSlotEffectiveTipOpen(ChildSlot slot)
            => IsSlotEffectiveTipOpen(slot, null);

        /// <param name="candidate">The recording being classified; when it is
        /// itself the slot's effective tip its MergeState is read directly,
        /// avoiding a committed-store lookup for the common case.</param>
        internal static bool IsSlotEffectiveTipOpen(ChildSlot slot, Recording candidate)
        {
            if (slot == null) return false;
            var supersedes = GetScenarioSupersedes(ParsekScenario.Instance);
            string tipId = slot.EffectiveRecordingId(supersedes);
            if (string.IsNullOrEmpty(tipId)) return false;

            if (candidate != null
                && string.Equals(candidate.RecordingId, tipId, StringComparison.Ordinal))
                return candidate.MergeState == MergeState.CommittedProvisional;

            // EffectiveState owns the raw committed read (allowlisted for the
            // ERS/ELS grep gate); open/closed must see the tip's
            // CommittedProvisional / Immutable / NotCommitted state directly.
            Recording tip = EffectiveState.FindCommittedRecordingByIdRaw(tipId);
            return tip != null && tip.MergeState == MergeState.CommittedProvisional;
        }

        /// <summary>
        /// <see cref="StashedTerminalQualifies(TerminalState)"/> over the recording that
        /// carries the terminal, plus the recovered-after-commit rule (operator ruling
        /// 2026-10-01: a recovered flight is never offered for Stash / Re-Fly): a
        /// Landed / Splashed / Orbiting / SubOrbital recording whose vessel a recovery row
        /// says was recovered (committed before the recovery fired) does not qualify.
        /// </summary>
        private static bool StashedTerminalQualifies(Recording terminalRec)
        {
            if (terminalRec == null || !terminalRec.TerminalStateValue.HasValue)
                return false;
            if (!StashedTerminalQualifies(terminalRec.TerminalStateValue.Value))
                return false;
            if (EffectiveState.IsRecoveredByLedgerRowLive(terminalRec))
            {
                ParsekLog.Verbose(Tag,
                    $"Stash terminal rejected: rec={terminalRec.RecordingId} " +
                    $"terminal={terminalRec.TerminalStateValue.Value} recoveredAfterCommit=true " +
                    "(recovery ledger row)");
                return false;
            }
            return true;
        }

        private static bool StashedTerminalQualifies(TerminalState terminal)
        {
            // The offer of a closed slot is intentionally narrower than "stable terminal":
            // recovery, dock/merge, and board/absorb outcomes have already
            // changed career state or another vessel and are not safe to re-fly.
            return terminal == TerminalState.Landed
                || terminal == TerminalState.Splashed
                || terminal == TerminalState.Orbiting
                || terminal == TerminalState.SubOrbital;
        }

        private static bool IsManualStashOverrideReason(string reason)
        {
            // Only default-excluded stable leaves. Crashed rows are already
            // Unfinished Flights, so they reject earlier as alreadyUnfinishedFlight.
            // An EVA kerbal (evaNotSeparation) never qualifies either.
            return string.Equals(reason, "stableTerminal", StringComparison.Ordinal)
                || string.Equals(reason, "stableTerminalFocusSlot", StringComparison.Ordinal)
                || string.Equals(reason, "noFocusSignalOrbiting", StringComparison.Ordinal);
        }

        private static int ResolveSlotListIndexByReference(RewindPoint rp, ChildSlot slot)
        {
            if (rp?.ChildSlots != null && slot != null)
            {
                for (int i = 0; i < rp.ChildSlots.Count; i++)
                    if (object.ReferenceEquals(rp.ChildSlots[i], slot))
                        return i;
            }

            return slot != null ? slot.SlotIndex : -1;
        }

        /// <summary>
        /// Appends the slot-vessel walk's EVA / Board hop counts to the verdict's side
        /// token (<c>side=child walkedEva=1 walkedBoard=1</c>) when the walk crossed any,
        /// so a verdict read through a crew member's EVA is greppable. A walk with no
        /// EVA / Board hop leaves the token unchanged.
        /// </summary>
        internal static string WithWalkCounts(string branchSide, SlotVesselWalk walk)
        {
            if (walk == null || (walk.EvaHops == 0 && walk.BoardHops == 0))
                return branchSide;
            string counts = $"walkedEva={walk.EvaHops} walkedBoard={walk.BoardHops}";
            return string.IsNullOrEmpty(branchSide) ? counts : branchSide + " " + counts;
        }

        private static string WithBranchSide(string details, string branchSide)
        {
            if (string.IsNullOrEmpty(branchSide)) return details;
            if (string.IsNullOrEmpty(details)) return $"side={branchSide}";
            return details + $" side={branchSide}";
        }

        private static bool HasOriginSlotMatchForRecording(
            Recording rec, EffectiveState.RewindSlotClaims claims)
        {
            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario) || scenario.RewindPoints == null)
                return false;

            RewindPoint rp;
            int slotListIndex;
            return TryResolveRewindPointByOriginSlot(
                rec,
                scenario.RewindPoints,
                GetScenarioSupersedes(scenario),
                out rp,
                out slotListIndex,
                claims);
        }

        private static bool SlotMatchesRecordingOrigin(
            Recording rec,
            ChildSlot slot,
            RewindPoint rp,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            int slotListIndex = ResolveSlotListIndexByReference(rp, slot);
            if (slotListIndex < 0)
                return false;

            if (EffectiveState.ResolveRewindPointSlotIndexForRecording(
                    rp, rec, supersedes) == slotListIndex)
                return true;

            string supersedeTarget = rec?.SupersedeTargetId;
            if (string.IsNullOrEmpty(supersedeTarget))
                return false;

            var targetRec = new Recording { RecordingId = supersedeTarget };
            return EffectiveState.ResolveRewindPointSlotIndexForRecording(
                rp, targetRec, supersedes) == slotListIndex;
        }

        private static IReadOnlyList<RecordingSupersedeRelation> GetScenarioSupersedes(
            ParsekScenario scenario)
        {
            return !object.ReferenceEquals(null, scenario)
                && scenario.RecordingSupersedes != null
                ? scenario.RecordingSupersedes
                : (IReadOnlyList<RecordingSupersedeRelation>)Array.Empty<RecordingSupersedeRelation>();
        }

        private static void LogVerdict(bool qualifies, string recId, string reason, string details)
        {
            // On change, not by time: the Recordings window asks about every recording per draw.
            // The verdict with its details is the state, so a changed slot or terminal prints.
            string verdict = $"IsUnfinishedFlight={(qualifies ? "true" : "false")} rec={recId} reason={reason}"
                + (string.IsNullOrEmpty(details) ? "" : " " + details);
            ParsekLog.VerboseOnChange(Tag, $"uf-verdict-{recId}", verdict, verdict);
        }
    }
}
