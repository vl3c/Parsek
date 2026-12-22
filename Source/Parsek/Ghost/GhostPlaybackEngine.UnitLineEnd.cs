using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    // The end of the watched line in a mission loop unit that draws one copy at a time: the camera holds
    // at the end with the ghost drawn there, then the watch's post-hold step (TryResolveOverlapRetarget)
    // moves to the mission's next copy or ends the watch (todo FAR-WATCH-CHAIN-LOOP-END-TRAP).
    internal partial class GhostPlaybackEngine
    {
        private struct UnitLineEndHold
        {
            public long Cycle;
            public bool HoldSeen;
        }

        // Member index -> the cycle whose line-end hold was asked, and whether the watch was seen holding.
        // Index-keyed: cleared on every index shift and session reset (a hold is a few seconds).
        private readonly Dictionary<int, UnitLineEndHold> unitLineEndHolds = new Dictionary<int, UnitLineEndHold>();

        /// <summary>True while the line-end hold of this member was asked and not yet ended (watch mode
        /// reads it when the member is its unit's own through-line root, so the post-hold step does not
        /// fall back onto the ended member's own ghost).</summary>
        internal bool IsUnitLineEndHeld(int memberIndex) => unitLineEndHolds.ContainsKey(memberIndex);

        /// <summary>
        /// The watched member's step while it is hidden (<see cref="GhostPlaybackLogic.DecideWatchedLineEnd"/>):
        /// reads whether its line is over, whether the unit's handoff to a next row is pending this frame,
        /// and the hold bookkeeping, and records that the watch was seen holding.
        /// </summary>
        internal WatchedLineEndStep DecideWatchedLineEndStep(
            int i, IPlaybackTrajectory traj, FrameContext ctx, in GhostPlaybackLogic.LoopUnit unit,
            GhostPlaybackLogic.UnitMemberRenderDecision decision, double spanLoopUT, double memberEndUT,
            bool hiddenForDescentHandoff, long unitCycle, IReadOnlyList<IPlaybackTrajectory> trajectories)
        {
            // The station approach rule (looped station dock step 5): a member it hides is over for
            // the watch now (the carrier docked early), and a later row of the vessel that it hides
            // (the merged ship and station while the live station exists) does not go on.
            bool hiddenByStation = IsUnitMemberHiddenByStationApproach(unit, i, ctx.currentUT, spanLoopUT);
            bool laterRow = GhostPlaybackLogic.HasLaterSameVesselRow(unit, trajectories, i, memberEndUT);
            if (laterRow && unit.StationApproach != null)
            {
                GhostPlaybackLogic.LoopUnit u = unit;
                double nowUT = ctx.currentUT;
                double loopUT = spanLoopUT;
                laterRow = GhostPlaybackLogic.HasLaterSameVesselRow(unit, trajectories, i, memberEndUT,
                    idx => IsUnitMemberHiddenByStationApproach(u, idx, nowUT, loopUT));
            }
            bool lineOver = GhostPlaybackLogic.IsWatchedUnitLineOver(
                decision, hiddenForDescentHandoff, spanLoopUT, memberEndUT, laterRow, hiddenByStation);
            bool handoffPending = lastUnitSelection.TryGetValue(unit.OwnerIndex, out var sel) && sel.handoffFrom == i;
            bool watchHolding = ctx.protectedLoopCycleIndex == WatchHoldCycleIndex;
            bool known = unitLineEndHolds.TryGetValue(i, out UnitLineEndHold hold);
            bool asked = known && hold.Cycle == unitCycle;
            // A hold asked for an earlier cycle is over once the watch is not holding any more.
            if (known && !asked && !watchHolding)
                unitLineEndHolds.Remove(i);
            if (asked && watchHolding && !hold.HoldSeen)
            {
                hold.HoldSeen = true;
                unitLineEndHolds[i] = hold;
            }
            return GhostPlaybackLogic.DecideWatchedLineEnd(
                lineOver, handoffPending, asked, asked && hold.HoldSeen, watchHolding);
        }

        /// <summary>
        /// Keeps the ended watched member drawn at its end spot (re-placed each frame: the floating origin
        /// moves) and, on the first frame, applies its end's part events, records the hold and asks the
        /// watch for it (<see cref="CameraActionType.EndHoldStart"/> on the loop channel, the quiet twin of
        /// the explosion hold). A ghost whose anchor is gone is hidden and the camera holds where it is.
        /// </summary>
        private void HoldWatchedLineEnd(
            int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f, FrameContext ctx,
            in GhostPlaybackLogic.LoopUnit unit, GhostPlaybackLogic.UnitMemberRenderDecision decision,
            double spanLoopUT, double memberEndUT, long unitCycle, GhostPlaybackState state,
            bool suppressVisualFx, bool ask)
        {
            bool anchorUnresolved = true;
            Vector3 anchor = Vector3.zero;
            bool atStationDock = IsWatchedLineEndAtStationDock(unit, i, ctx.currentUT, spanLoopUT);
            if (atStationDock)
            {
                // The ship docked with the live station and disappears (owner decision Q4): the
                // camera holds where it was last drawn, at the port, and the ghost is not redrawn
                // at the recorded dock spot.
                if (state != null && state.ghost != null && IsGhostMeshActive(state))
                {
                    if (ask)
                    {
                        anchor = ReadGhostWorldPosition(state);
                        anchorUnresolved = false;
                    }
                    DeactivateGhostMesh(state);
                    ResetGhostAppearanceTracking(state);
                }
            }
            else if (state != null && state.ghost != null)
            {
                state.anchorRetiredThisFrame = false;
                PositionGhostAtLoopEndUT(i, traj, state, memberEndUT);
                if (!RelativeAnchorResolution.ShouldSkipPostPositionPipeline(state.anchorRetiredThisFrame))
                {
                    if (ask)
                        ApplyEndPartEvents(i, traj, state, memberEndUT,
                            System.Math.Max(0.0, spanLoopUT - memberEndUT), suppressVisualFx);
                    anchor = ReadGhostWorldPosition(state);
                    anchorUnresolved = false;
                }
                else if (IsGhostMeshActive(state))
                {
                    DeactivateGhostMesh(state);
                    ResetGhostAppearanceTracking(state);
                }
            }
            if (!ask)
                return;
            unitLineEndHolds[i] = new UnitLineEndHold { Cycle = unitCycle, HoldSeen = false };
            ParsekLog.Info("CameraFollow", GhostPlaybackLogic.FormatWatchedLineEndLine(
                unit.OwnerIndex, i, traj?.RecordingId, unitCycle, traj?.TerminalStateValue, spanLoopUT,
                memberEndUT,
                decision == GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail,
                anchorUnresolved, atStationDock));
            OnLoopCameraAction?.Invoke(new CameraActionEvent
            {
                Index = i,
                Action = CameraActionType.EndHoldStart,
                NewCycleIndex = unitCycle,
                AnchorPosition = anchor,
                AnchorUnresolved = anchorUnresolved,
                HoldUntilUT = ctx.currentUT + GhostPlayback.OverlapExplosionHoldSeconds,
                Trajectory = traj,
                Flags = f
            });
        }
    }
}
