using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // Loop falls in flight: a unit member or ride-along debris whose predicted tail outlasts the
    // unit's recorded span plays to its own end beside the next launches, without changing their
    // cadence (owner ruling 2026-11-24). The ending and edit rules here serve every own-end copy of a
    // self-overlapping mission, recorded ends included (GhostPlaybackEngine.LoopCopyEnds.cs).
    internal partial class GhostPlaybackEngine
    {
        /// <summary>
        /// Handover from the first run while it is still falling: the slot's ORDINARY ghost (no loop
        /// path created it) keeps falling on the real clock as an overlap copy of
        /// <see cref="GhostPlaybackLogic.FirstRunFallCycleIndex"/>, so the loop's first copy never cuts
        /// it. False, and nothing changes, when the slot holds a loop ghost, no ghost, or one past its
        /// recording's end. Muted like every overlap copy.
        /// </summary>
        internal bool TryKeepFirstRunFall(
            int i, IPlaybackTrajectory traj, FrameContext ctx, double anchorUT,
            ref GhostPlaybackState state, ref bool ghostActive)
        {
            if (!ShouldKeepFirstRunFall(state, ctx.currentUT, traj.EndUT))
                return false;

            ParsekLog.Info("Engine",
                "Loop first-run handover: #" + i.ToString(CultureInfo.InvariantCulture)
                + " \"" + (traj.VesselName ?? "?") + "\" UT="
                + ctx.currentUT.ToString("F2", CultureInfo.InvariantCulture)
                + " anchor=" + anchorUT.ToString("F2", CultureInfo.InvariantCulture)
                + " endUT=" + traj.EndUT.ToString("F2", CultureInfo.InvariantCulture)
                + " - the first run's fall keeps playing beside the loop copies");
            MoveToOverlapCopies(i, state, GhostPlaybackLogic.FirstRunFallCycleIndex);
            state.fallClockOffsetUT = 0.0; // the real clock
            state = null;
            ghostActive = false;
            return true;
        }

        /// <summary>Moves a slot's primary ghost into the overlap list as the copy of
        /// <paramref name="cycle"/>: muted, with no pending spawn event left to fire.</summary>
        private void MoveToOverlapCopies(int i, GhostPlaybackState state, long cycle)
        {
            ghostStates.Remove(i);
            state.pendingSpawnLifecycle = PendingSpawnLifecycle.None;
            state.pendingSpawnFlags = default(TrajectoryPlaybackFlags);
            state.loopCycleIndex = cycle;
            if (state.ghost != null)
                GhostPlaybackLogic.MuteAllAudio(state);
            if (!overlapGhosts.TryGetValue(i, out List<GhostPlaybackState> overlaps))
            {
                overlaps = new List<GhostPlaybackState>();
                overlapGhosts[i] = overlaps;
            }
            overlaps.Add(state);
        }

        /// <summary>
        /// Before a falling member's first loop copy starts, its only copy can be the first run's kept
        /// fall: drives it. False when there is none, so the caller clears the overlap list as before.
        /// </summary>
        private bool UpdateFirstRunFallBeforeFirstCopy(
            int index, IPlaybackTrajectory traj, TrajectoryPlaybackFlags flags, FrameContext ctx,
            double duration, double playbackStartUT, double scheduleStartUT, bool suppressVisualFx,
            in GhostPlaybackLogic.OverlapCopyEnds ends)
        {
            if (!overlapGhosts.TryGetValue(index, out List<GhostPlaybackState> overlaps) || overlaps == null)
                return false;
            for (int k = overlaps.Count - 1; k >= 0; k--)
            {
                GhostPlaybackState copy = overlaps[k];
                if (copy == null || copy.loopCycleIndex == GhostPlaybackLogic.FirstRunFallCycleIndex)
                    continue;
                DestroyOverlapGhostState(copy, index, traj, "before activation start UT");
                overlaps.RemoveAt(k);
            }
            if (overlaps.Count == 0)
                return false;
            UpdateExpireAndPositionOverlaps(index, traj, flags, ctx, overlaps,
                duration, 0.0, playbackStartUT, scheduleStartUT, suppressVisualFx, ends: ends);
            return true;
        }

        /// <summary>
        /// Ends the newest copy once it has played past its own end, while its period leaves the next
        /// launch still ahead: the primary joins the overlap list, where the expiry places it at its end
        /// and gives it its ending (the explosion, the watch hold), and the slot stays empty until that
        /// launch. Older copies keep playing. A primary from no loop cycle just goes. A watched copy whose
        /// vessel carries on stays in the slot, invisible, until the watch is handed to the next row: high
        /// warp keeps the watched slot, so the camera never loses its target there.
        /// </summary>
        private void EndNewestCopy(
            int index, IPlaybackTrajectory traj, IPlaybackTrajectory slotTraj, TrajectoryPlaybackFlags flags, FrameContext ctx,
            GhostPlaybackState primaryState, long newestCycle,
            double duration, double cycleDuration, double playbackStartUT, double scheduleStartUT,
            bool suppressVisualFx, long oldestDrawnCycle, in GhostPlaybackLogic.OverlapCopyEnds ends)
        {
            GhostRenderTrace.EmitGuardSkip(
                traj, index, ctx.currentUT, ends.Recorded ? "loop-newest-copy-ended" : "fall-newest-copy-ended");
            CountFrameSkip(GhostPlaybackSkipReason.MissionLoopUnitInactive);
            if (primaryState != null)
            {
                if (!ends.Recorded)
                    ParsekLog.VerboseRateLimited("Engine",
                        "fall-ended-" + index.ToString(CultureInfo.InvariantCulture),
                        "Fall copy reached its end before the next launch: #"
                            + index.ToString(CultureInfo.InvariantCulture)
                            + " \"" + (traj.VesselName ?? "?") + "\" cycle="
                            + primaryState.loopCycleIndex.ToString(CultureInfo.InvariantCulture)
                            + " newestCycle=" + newestCycle.ToString(CultureInfo.InvariantCulture)
                            + " UT=" + ctx.currentUT.ToString("F2", CultureInfo.InvariantCulture)
                            + " duration=" + duration.ToString("F2", CultureInfo.InvariantCulture));
                bool explodes = !primaryState.explosionFired
                    && !flags.endIsLinkedOldTip
                    && GhostPlaybackLogic.OverlapCopyExplodes(ends, traj);
                bool heldForWatch = GhostPlaybackLogic.DecideWatchedCopyEnd(
                        ends, primaryState.loopCycleIndex, explodes)
                        == GhostPlaybackLogic.WatchedCopyEnd.HoldForNextRow
                    && TryHoldEndedWatchedCopy(
                        index, traj, flags, ctx, primaryState,
                        GhostPlaybackLogic.OverlapCopyPhaseSeconds(
                            ctx.currentUT, primaryState.loopCycleIndex, scheduleStartUT, cycleDuration,
                            playbackStartUT),
                        duration, playbackStartUT, ends.WindowEndUT, suppressVisualFx,
                        GhostPlaybackLogic.WatchedCopyEnd.HoldForNextRow);
                if (!heldForWatch && primaryState.loopCycleIndex < 0)
                    DestroyGhost(index, traj, flags,
                        reason: ends.Recorded ? "loop copy past its end" : "fall copy past its end");
                else if (!heldForWatch)
                    MoveToOverlapCopies(index, primaryState, primaryState.loopCycleIndex);
            }
            if (overlapGhosts.TryGetValue(index, out List<GhostPlaybackState> overlaps) && overlaps.Count > 0)
                UpdateExpireAndPositionOverlaps(index, slotTraj, flags, ctx, overlaps,
                    duration, cycleDuration, playbackStartUT, scheduleStartUT, suppressVisualFx,
                    oldestDrawnCycle, ends: ends);
        }

        /// <summary>Ends a non-uniform unit's debris fall that played to its end in the wait, with the
        /// overlap expiry's ending. The copy's window is taken as already over.</summary>
        private void ExpireEndedFallCopy(
            int index, IPlaybackTrajectory traj, TrajectoryPlaybackFlags flags, FrameContext ctx,
            GhostPlaybackState state, bool suppressVisualFx)
        {
            MoveToOverlapCopies(index, state, state.loopCycleIndex);
            List<GhostPlaybackState> overlaps = overlapGhosts[index];
            UpdateExpireAndPositionOverlaps(index, traj, flags, ctx, overlaps,
                -1.0, 0.0, traj.StartUT, ctx.currentUT, suppressVisualFx,
                ends: new GhostPlaybackLogic.OverlapCopyEnds(traj.EndUT, recorded: false));
            if (overlaps.Count == 0)
                overlapGhosts.Remove(index);
        }

        /// <summary>
        /// While high warp hides a copy's mesh, its primary goes as soon as its own copy has ended: kept,
        /// it would be given its ending after the warp, long after its end. The watched ghost is kept
        /// hidden, so the camera never loses its target here.
        /// </summary>
        private void DropEndedCopyAtWarp(
            int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f, FrameContext ctx,
            double intervalSeconds, double duration, double scheduleStartUT, bool keepCadence,
            in GhostPlaybackLogic.OverlapCopyEnds ends,
            ref GhostPlaybackState state, ref bool ghostActive)
        {
            double cycleDuration = GhostPlaybackLogic.ResolveOverlapCadence(intervalSeconds, duration, keepCadence);
            if (state == null || i == ctx.protectedIndex
                || !GhostPlaybackLogic.HasOverlapCopyEnded(
                    ctx.currentUT, state.loopCycleIndex, scheduleStartUT, cycleDuration, duration))
                return;
            DestroyGhost(i, traj, f, reason: ends.Recorded
                ? "loop copy ended under high warp" : "fall copy ended under high warp");
            state = null;
            ghostActive = false;
        }

        /// <summary>
        /// Ends quietly every own-end copy (and the slot's, <paramref name="primaryState"/>) of a schedule
        /// the unit no longer flies (<see cref="GhostPlaybackLogic.IsStaleFallCopy"/>), and stamps the
        /// clocks of the others. Returns the primary, or null once it was ended. Runs before any copy is
        /// placed, ended or demoted, so a frame after an edit reads current copies only.
        /// </summary>
        private GhostPlaybackState DropStaleFallCopies(
            int index, IPlaybackTrajectory traj, TrajectoryPlaybackFlags flags, FrameContext ctx,
            GhostPlaybackState primaryState, long newestCycle, double duration, double cycleDuration,
            double playbackStartUT, double scheduleStartUT, bool recordedEnd = false,
            GhostPlaybackLogic.LoopUnit? fallUnit = null)
        {
            if (primaryState != null && primaryState.loopCycleIndex >= 0)
                primaryState.recordedEndCopy = recordedEnd;
            if (primaryState != null && IsStaleFallCopyNow(
                    ctx.currentUT, primaryState, newestCycle, true, duration, cycleDuration,
                    playbackStartUT, scheduleStartUT, fallUnit))
            {
                MoveToOverlapCopies(index, primaryState, primaryState.loopCycleIndex);
                EndOverlapCopyAt(index, traj, flags, ctx, overlapGhosts[index], overlapGhosts[index].Count - 1);
                primaryState = null;
            }
            if (overlapGhosts.TryGetValue(index, out List<GhostPlaybackState> overlaps))
                for (int k = overlaps.Count - 1; k >= 0; k--)
                    if (overlaps[k] != null && IsStaleFallCopyNow(
                            ctx.currentUT, overlaps[k], newestCycle, false, duration, cycleDuration,
                            playbackStartUT, scheduleStartUT, fallUnit))
                        EndOverlapCopyAt(index, traj, flags, ctx, overlaps, k);
            return primaryState;
        }

        private void EndOverlapCopyAt(
            int index, IPlaybackTrajectory traj, TrajectoryPlaybackFlags flags, FrameContext ctx,
            List<GhostPlaybackState> overlaps, int k)
        {
            EndFallCopyQuietly(index, traj, flags, ctx, overlaps[k], overlaps[k].loopCycleIndex,
                "the loop's schedule changed under it",
                overlaps[k].recordedEndCopy ? "loop schedule changed" : "fall schedule changed", "");
            overlaps.RemoveAt(k);
        }

        // Whether one fall copy is stale this frame; stamps the clock of a copy that is not. The Space
        // Center's non-uniform fall copies read it too (ParsekKSC.UpdateNonUniformFallKsc).
        internal static bool IsStaleFallCopyNow(
            double currentUT, GhostPlaybackState copy, long newestCycle, bool inSlot, double duration,
            double cycleDuration, double playbackStartUT, double scheduleStartUT,
            GhostPlaybackLogic.LoopUnit? fallUnit)
        {
            if (copy.loopCycleIndex < 0)
                return false;
            double phase = GhostPlaybackLogic.OverlapCopyPhaseSeconds(
                currentUT, copy.loopCycleIndex, scheduleStartUT, cycleDuration, playbackStartUT, fallUnit);
            double offsetUT = currentUT - phase - playbackStartUT;
            if (GhostPlaybackLogic.IsStaleFallCopy(
                    copy.loopCycleIndex, newestCycle, inSlot, copy.fallClockOffsetUT, offsetUT, phase, duration))
                return true;
            // An edit gave a copy that had ended more to play: its parts are hidden, so a new one plays it.
            if (copy.endedCopyHeld && phase <= duration)
                return true;
            if (double.IsNaN(copy.fallClockOffsetUT) && !double.IsInfinity(offsetUT))
                copy.fallClockOffsetUT = offsetUT;
            return false;
        }

        /// <summary>
        /// Ends quietly the own-end copies (the stamped ones) of an index no mission overlap path drives
        /// this frame: an edit took the fall, the overlap, its uniform cycles or its unit away, or the slot
        /// is skipped. Undriven they would stay in the sky. Copies the standalone overlap and boundary
        /// paths own are left to them.
        /// </summary>
        internal void DropUndrivenFallCopies(
            int index, IPlaybackTrajectory traj, TrajectoryPlaybackFlags flags, FrameContext ctx)
        {
            if (!overlapGhosts.TryGetValue(index, out List<GhostPlaybackState> overlaps))
                return;
            for (int k = overlaps.Count - 1; k >= 0; k--)
                if (overlaps[k] != null && !double.IsNaN(overlaps[k].fallClockOffsetUT))
                    EndOverlapCopyAt(index, traj, flags, ctx, overlaps, k);
        }

        /// <summary>
        /// The single copy of a non-uniform unit's debris fall, against an edited schedule: true (after
        /// destroying it quietly) when its clock moved while it falls through the wait. Stamps it otherwise.
        /// </summary>
        private bool TryDropStaleDebrisFall(
            int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f,
            in GhostPlaybackLogic.LoopUnit unit, long unitCycle, bool falling, bool ended,
            GhostPlaybackState state)
        {
            if (state == null || state.loopCycleIndex != unitCycle
                || !GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(unit, unitCycle, out double spanEndLiveUT))
                return false;
            double offsetUT = spanEndLiveUT - unit.SpanEndUT;
            if (falling && (GhostPlaybackLogic.FallClockMoved(state.fallClockOffsetUT, offsetUT)
                    || (ended && double.IsNaN(state.fallClockOffsetUT))))
            {
                DestroyGhost(i, traj, f, reason: "fall schedule changed");
                return true;
            }
            state.fallClockOffsetUT = offsetUT;
            return false;
        }

        /// <summary>
        /// Ends a copy with no explosion (the per-recording fall cap retires it, or its schedule is gone);
        /// the watch camera (when it follows this copy) bridges as at any quiet expiry.
        /// </summary>
        private void EndFallCopyQuietly(
            int index, IPlaybackTrajectory traj, TrajectoryPlaybackFlags flags, FrameContext ctx,
            GhostPlaybackState copy, long cycle, string why, string reason, string detail)
        {
            if (cycle != GhostPlaybackLogic.FirstRunFallCycleIndex)
            {
                Vector3 position = copy.ghost != null ? ReadGhostWorldPosition(copy) : Vector3.zero;
                OnOverlapCameraAction?.Invoke(new CameraActionEvent
                {
                    Index = index,
                    Action = CameraActionType.ExplosionHoldEnd,
                    NewCycleIndex = cycle,
                    AnchorPosition = position,
                    HoldUntilUT = ctx.currentUT,
                    Trajectory = traj, Flags = flags
                });
                OnOverlapExpired?.Invoke(new OverlapExpiredEvent
                {
                    Index = index, Trajectory = traj, State = copy, Flags = flags,
                    CycleIndex = cycle,
                    ExplosionFired = false,
                    ExplosionPosition = position
                });
            }
            ParsekLog.VerboseRateLimited("Engine",
                reason + "-" + index.ToString(CultureInfo.InvariantCulture),
                (copy.recordedEndCopy ? "Loop copy ended quietly " : "Fall copy ended quietly ") + why + ": #" + index.ToString(CultureInfo.InvariantCulture)
                    + " \"" + (traj.VesselName ?? "?") + "\" cycle=" + cycle.ToString(CultureInfo.InvariantCulture)
                    + detail);
            DestroyOverlapGhostState(copy, index, traj, reason);
        }

        /// <summary>
        /// Step 2c of <see cref="UpdateUnitMemberPlayback"/> for a uniform unit that does not overlap
        /// itself: the falling member is a per-recording overlap loop on the unit's launch cadence, so
        /// each launch's copy plays to its own end while the rest of the mission keeps its single
        /// span-clock instance. The cadence is never raised; copies past the cap end quietly. The
        /// caller returns after it.
        /// </summary>
        internal void UpdateUnitMemberFallSchedule(
            int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f, FrameContext ctx,
            in GhostPlaybackLogic.LoopUnit unit, string unitKey, double memberStartUT, double memberEndUT,
            bool suppressGhosts, bool suppressVisualFx,
            ref GhostPlaybackState state, ref bool ghostActive)
        {
            TryKeepFirstRunFall(i, traj, ctx, unit.PhaseAnchorUT, ref state, ref ghostActive);
            if (ShouldRetireOrdinaryStateAtUnitHandover(state))
            {
                DestroyGhost(i, traj, f, reason: "first run handed to the loop unit");
                state = null;
                ghostActive = false;
            }

            double cadence = GhostPlaybackLogic.UnitLaunchCadenceSeconds(unit);
            double memberDuration = memberEndUT - memberStartUT;
            double scheduleStartUT = GhostPlaybackLogic.ComputeMemberOverlapScheduleStartUT(
                unit.PhaseAnchorUT, unit.SpanStartUT, memberStartUT);

            var ends = new GhostPlaybackLogic.OverlapCopyEnds(memberEndUT, recorded: false);
            bool suppressOverlapGhosts = false;
            if (suppressGhosts)
            {
                if (!GhostPlaybackLogic.TryComputeNewestOverlapPlaybackUT(
                        ctx.currentUT, cadence, memberDuration, memberStartUT, scheduleStartUT,
                        out double newestUT, out _, keepCadence: true)
                    || GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(ctx.warpRate, traj, newestUT))
                {
                    DropEndedCopyAtWarp(
                        i, traj, f, ctx, cadence, memberDuration, scheduleStartUT, true, ends,
                        ref state, ref ghostActive);
                    HideFallAtWarp(i, traj, ctx, state, ghostActive);
                    return;
                }
                suppressOverlapGhosts = true;
            }

            ParsekLog.VerboseRateLimited(
                "Engine", unitKey + "-fall-" + i.ToString(CultureInfo.InvariantCulture),
                "Mission fall unit owner=" + unit.OwnerIndex.ToString(CultureInfo.InvariantCulture)
                    + " member #" + i.ToString(CultureInfo.InvariantCulture)
                    + " launchCadence=" + cadence.ToString("F2", CultureInfo.InvariantCulture)
                    + " span=" + (unit.SpanEndUT - unit.SpanStartUT).ToString("F2", CultureInfo.InvariantCulture)
                    + " memberDur=" + memberDuration.ToString("F2", CultureInfo.InvariantCulture)
                    + " schedStart=" + scheduleStartUT.ToString("F2", CultureInfo.InvariantCulture),
                5.0);

            UpdateOverlapPlayback(
                i, traj, f, ctx, state, cadence, memberDuration, memberStartUT, scheduleStartUT,
                suppressVisualFx, suppressOverlapGhosts, keepCadence: true, ends: ends);
        }

        /// <summary>The fall's high-warp hide: the mesh is hidden and its copies are dropped, as in every
        /// overlap branch.</summary>
        private void HideFallAtWarp(
            int i, IPlaybackTrajectory traj, FrameContext ctx, GhostPlaybackState state, bool ghostActive)
        {
            GhostRenderTrace.EmitGuardSkip(traj, i, ctx.currentUT, "unit-fall-warp-hidden");
            if (ghostActive && state != null && state.ghost != null && IsGhostMeshActive(state))
            {
                DeactivateGhostMesh(state);
                ResetGhostAppearanceTracking(state);
            }
            DestroyAllOverlapGhosts(i);
            CountFrameSkip(GhostPlaybackSkipReason.WarpHidden);
        }

        /// <summary>
        /// Step 2c of <see cref="UpdateUnitMemberPlayback"/> for a unit whose cycles are not uniform
        /// (a relaunch schedule, loiter cuts, holds, the descent trigger): the span-clock primary plays
        /// on into its fall through the wait between cycles, and a copy still falling when the next
        /// cycle takes the slot is kept as an overlap copy on the fall clock until its own end. With
        /// the launch alignment engaged the overlap list belongs to the boundary secondary, so the
        /// primary alone is drawn and the next relaunch cuts it; so it is for a ship that waits for the
        /// others of its flight (<see cref="GhostPlaybackLogic.StaysAfterTheSpan"/>). Returns true while fall copies live in
        /// the overlap list (the caller must not clear it).
        /// </summary>
        internal bool UpdateNonUniformFall(
            int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f, FrameContext ctx,
            in GhostPlaybackLogic.LoopUnit unit, long unitCycle, double memberStartUT, double memberEndUT,
            bool suppressGhosts, bool suppressVisualFx,
            ref GhostPlaybackLogic.UnitMemberRenderDecision decision, ref double spanLoopUT,
            ref GhostPlaybackState state, ref bool ghostActive)
        {
            if (GhostPlaybackLogic.IsDescentDrivenMember(unit, i))
            {
                DropUndrivenFallCopies(i, traj, f, ctx);
                return false;
            }
            bool inWait = decision == GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail;
            GhostPlaybackLogic.TryExtendRenderIntoFall(
                unit, i, ctx.currentUT, memberStartUT, memberEndUT, unitCycle, ref decision, ref spanLoopUT);
            if (unit.LaunchHoldEngaged || GhostPlaybackLogic.StaysAfterTheSpan(unit, i))
            {
                DropUndrivenFallCopies(i, traj, f, ctx);
                return false;
            }
            if (suppressGhosts)
            {
                // High warp hides every fall: the copies go, and so does a primary of an older cycle,
                // which would be given its ending after the warp, long after its impact.
                if (overlapGhosts.ContainsKey(i))
                {
                    DestroyAllOverlapGhosts(i);
                    overlapGhosts.Remove(i);
                }
                if (state != null && i != ctx.protectedIndex
                    && state.loopCycleIndex >= 0 && state.loopCycleIndex < unitCycle)
                {
                    DestroyGhost(i, traj, f, reason: "fall copy ended under high warp");
                    state = null;
                    ghostActive = false;
                }
                return false;
            }

            // The slot's copy is read on the fall clock only once its fall began: an older cycle's, or this
            // cycle's in the wait. Before that the span clock draws it, and its clock is only stamped.
            bool firstRunKept = TryKeepFirstRunFall(
                i, traj, ctx, unit.PhaseAnchorUT, ref state, ref ghostActive);
            bool slotFalls = state != null
                && GhostPlaybackLogic.NonUniformSlotFalls(state.loopCycleIndex, unitCycle, inWait);
            GhostPlaybackState keptSlot = DropStaleFallCopies(
                i, traj, f, ctx, slotFalls ? state : null, unitCycle, memberEndUT - memberStartUT, 0.0,
                memberStartUT, double.NaN, fallUnit: unit);
            if (slotFalls && keptSlot == null)
            {
                state = null;
                ghostActive = false;
            }
            else if (!slotFalls && state != null && state.loopCycleIndex == unitCycle
                && GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(unit, unitCycle, out double spanEndLiveUT))
                state.fallClockOffsetUT = spanEndLiveUT - unit.SpanEndUT;

            if (!firstRunKept
                && state != null
                && GhostPlaybackLogic.NonUniformSlotJoinsFallCopies(
                    state.loopCycleIndex, unitCycle, inWait, decision))
            {
                // An older cycle's fall, or this cycle's fall past its end: the overlap list plays the
                // one out and expires the other with its ending.
                MoveToOverlapCopies(i, state, state.loopCycleIndex);
                state = null;
                ghostActive = false;
            }

            var ends = new GhostPlaybackLogic.OverlapCopyEnds(memberEndUT, recorded: false);
            AddMissingOlderCopies(
                i, traj, f, ctx, unitCycle, memberEndUT - memberStartUT, 0.0, memberStartUT, double.NaN, ends, unit);
            if (!overlapGhosts.TryGetValue(i, out List<GhostPlaybackState> overlaps)
                || overlaps == null || overlaps.Count == 0)
                return false;
            UpdateExpireAndPositionOverlaps(i, traj, f, ctx, overlaps,
                memberEndUT - memberStartUT, 0.0, memberStartUT, double.NaN, suppressVisualFx,
                GhostPlaybackLogic.OldestDrawnFallCycle(unitCycle), unit, ends);
            return overlaps.Count > 0;
        }

        /// <summary>
        /// Gives every launch before <paramref name="newestCycle"/> that is under way and has no copy an empty one in the
        /// overlap list. The list's own update builds it, within the frame's spawn budget, and places it. Such a launch
        /// lost its ghost to high warp, or was under way already when the scene was entered, the save loaded or the time
        /// jumped. At most <see cref="GhostPlayback.MaxOverlapGhostsPerRecording"/> launches are drawn, the newest included.
        /// Never called while high warp takes the older copies away.
        /// </summary>
        private void AddMissingOlderCopies(
            int index, IPlaybackTrajectory slotTraj, TrajectoryPlaybackFlags flags, FrameContext ctx,
            long newestCycle, double duration, double cycleDuration, double playbackStartUT, double scheduleStartUT,
            in GhostPlaybackLogic.OverlapCopyEnds ends, GhostPlaybackLogic.LoopUnit? fallUnit = null)
        {
            long oldest = Math.Max(0L, GhostPlaybackLogic.OldestDrawnFallCycle(newestCycle));
            int added = 0;
            long last = -1;
            for (long cycle = newestCycle - 1; cycle >= oldest; cycle--)
            {
                double phase = GhostPlaybackLogic.OverlapCopyPhaseSeconds(
                    ctx.currentUT, cycle, scheduleStartUT, cycleDuration, playbackStartUT, fallUnit);
                GhostPlaybackLogic.OlderCopy older = GhostPlaybackLogic.DecideOlderCopy(phase, duration);
                if (older == GhostPlaybackLogic.OlderCopy.Over)
                    break;
                if (older != GhostPlaybackLogic.OlderCopy.UnderWay || TryGetCopyOfCycle(index, cycle, out _)
                    || GhostPlaybackLogic.LaunchStayedHome(currentLoopUnits, index, slotTraj.LoopSyncParentIdx, cycle, ctx.currentUT))
                    continue;
                GhostPlaybackState copy = CreatePendingSpawnState(
                    CopyTrajectory(index, slotTraj, cycle), playbackStartUT + phase, PendingSpawnLifecycle.None, flags);
                copy.pendingSpawnFlags = default(TrajectoryPlaybackFlags);
                copy.loopCycleIndex = cycle;
                if (ends.AtOwnEnd)
                {
                    copy.fallClockOffsetUT = ctx.currentUT - phase - playbackStartUT;
                    copy.recordedEndCopy = ends.Recorded;
                }
                if (fallUnit.HasValue)
                {
                    // What the copy would have kept from the slot: its own launch's turn with the planet, which stays the
                    // same all through the fall.
                    GhostPlaybackLogic.LoopUnit unit = fallUnit.Value;
                    double headUT = playbackStartUT + phase;
                    copy.launchCut = unit.TakesLaunchCut ? unit.LaunchCutForCycle(cycle, index) : null;
                    copy.bodyFixedShiftSeconds = GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(
                        index, ctx.currentUT, headUT, currentLoopUnits);
                }
                if (!overlapGhosts.TryGetValue(index, out List<GhostPlaybackState> overlaps) || overlaps == null)
                    overlapGhosts[index] = overlaps = new List<GhostPlaybackState>();
                overlaps.Add(copy);
                added++;
                last = cycle;
            }
            if (added > 0)
                ParsekLog.Info("Engine",
                    "Older launches drawn again: #" + index.ToString(CultureInfo.InvariantCulture)
                        + " \"" + (slotTraj.VesselName ?? "?") + "\" added=" + added.ToString(CultureInfo.InvariantCulture)
                        + " oldest=" + last.ToString(CultureInfo.InvariantCulture)
                        + " newest=" + newestCycle.ToString(CultureInfo.InvariantCulture)
                        + " UT=" + ctx.currentUT.ToString("F2", CultureInfo.InvariantCulture));
        }
    }
}
