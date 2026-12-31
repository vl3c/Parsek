using System.Collections.Generic;
using System.Globalization;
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
            public double AskUT;
            public bool Coasts;
            /// <summary>The dock with the live station the line ended at, or null: the ghost is not drawn then.</summary>
            public LoopStationApproachPlan StationDock;
        }

        /// <summary>
        /// Draws a line-end ghost, already placed at its end, <paramref name="coastSeconds"/> further on the
        /// orbit it ended on; <paramref name="start"/> chooses that orbit. False when the end has none to coast on.
        /// </summary>
        internal delegate bool LineEndCoaster(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double endUT, double coastSeconds, bool start);

        /// <summary>Host-supplied. Null (headless): every line-end ghost stays at its end spot.</summary>
        internal LineEndCoaster CoastLineEndGhost;

        // Member index -> the cycle whose line-end hold was asked, and whether the watch was seen holding.
        // Index-keyed: cleared on every index shift and session reset (a hold is a few seconds).
        private readonly Dictionary<int, UnitLineEndHold> unitLineEndHolds = new Dictionary<int, UnitLineEndHold>();

        /// <summary>True while the line-end hold of this member was asked and not yet ended (watch mode
        /// reads it when the member is its unit's own through-line root, so the post-hold step does not
        /// fall back onto the ended member's own ghost). False once the member's next copy has taken the
        /// slot: the mission relaunched during the hold, and the ghost there is the one to follow.</summary>
        internal bool IsUnitLineEndHeld(int memberIndex) =>
            unitLineEndHolds.TryGetValue(memberIndex, out UnitLineEndHold hold)
            && (!ghostStates.TryGetValue(memberIndex, out GhostPlaybackState inSlot) || inSlot == null
                || inSlot.loopCycleIndex == hold.Cycle);

        /// <summary>Whether a unit member flies at <paramref name="ut"/>, in its trimmed window, and the unit's launch
        /// at that instant. False for a member of no unit, or before the unit's clock runs.</summary>
        internal bool TryReadUnitMemberFlight(
            int memberIndex, double ut, double startUT, double endUT, out long cycle, out bool flies)
        {
            cycle = -1;
            flies = false;
            if (!currentLoopUnits.TryGetUnitForMember(memberIndex, out GhostPlaybackLogic.LoopUnit unit)
                || !GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out _, out cycle))
                return false;
            // No playback time: a fall drawn as one copy per launch is over until the next launch. It does not fly.
            flies = TryResolveUnitMemberPlaybackUT(memberIndex, ut, startUT, endUT, out double loopUT, out bool betweenLaunches)
                && !betweenLaunches && GhostPlaybackLogic.IsLoopUTInMemberWindow(
                loopUT, unit.MemberStartUT(memberIndex, startUT), unit.MemberEndUT(memberIndex, endUT));
            return true;
        }

        /// <summary>True while that hold draws its ghost coasting on the orbit it ended on, false while it
        /// keeps the ghost at its end spot.</summary>
        internal bool IsUnitLineEndCoasting(int memberIndex) =>
            unitLineEndHolds.TryGetValue(memberIndex, out UnitLineEndHold hold) && hold.Coasts;

        /// <summary>The station dock the held line of this member ended at, and its ghost, which is not drawn any
        /// more. False for any other end.</summary>
        internal bool TryGetStationDockLineEnd(int memberIndex, out LoopStationApproachPlan plan, out GhostPlaybackState ended)
        {
            plan = unitLineEndHolds.TryGetValue(memberIndex, out UnitLineEndHold hold) ? hold.StationDock : null;
            ended = null;
            if (plan != null)
                ghostStates.TryGetValue(memberIndex, out ended);
            return plan != null;
        }

        /// <summary>The ghost that hold coasts: the ended copy itself, not the member's next copy, which
        /// takes the slot when the mission relaunches before the hold is over.</summary>
        internal bool TryGetCoastingLineEndGhost(int memberIndex, out GhostPlaybackState ended)
        {
            ended = null;
            return unitLineEndHolds.TryGetValue(memberIndex, out UnitLineEndHold hold) && hold.Coasts
                && ghostStates.TryGetValue(memberIndex, out ended) && ended != null
                && ended.loopCycleIndex == hold.Cycle;
        }

        /// <summary>
        /// One frame of a line-end ghost's coast: chosen on the ask frame, then moved on by the game time
        /// since. A coast that cannot be drawn any more is over for this hold, and the ghost goes back to
        /// its end spot.
        /// </summary>
        internal bool TryCoastLineEnd(
            int i, IPlaybackTrajectory traj, GhostPlaybackState state, double memberEndUT, double currentUT, bool ask)
        {
            if (CoastLineEndGhost == null)
                return false;
            if (ask)
                return CoastLineEndGhost(i, traj, state, memberEndUT, 0.0, start: true);
            if (!unitLineEndHolds.TryGetValue(i, out UnitLineEndHold hold) || !hold.Coasts)
                return false;
            if (CoastLineEndGhost(i, traj, state, memberEndUT, System.Math.Max(0.0, currentUT - hold.AskUT), start: false))
                return true;
            hold.Coasts = false;
            unitLineEndHolds[i] = hold;
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "unit watch: the line-end coast of #{0} could not be drawn after {1:F1} s, back at its end spot",
                i, System.Math.Max(0.0, currentUT - hold.AskUT)));
            return false;
        }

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
            // A dock with the live station ends the line also when the ship is drawn again after its
            // undock, unless the ship stood on the port until then: its next piece takes the watch.
            bool laterRow = GhostPlaybackLogic.HasLaterSameVesselRow(unit, trajectories, i, memberEndUT)
                && (!IsWatchedLineEndAtStationDock(unit, i, ctx.currentUT, spanLoopUT)
                    || GhostPlaybackLogic.DockedHoldLeadsOn(unit, i, ctx.currentUT));
            if (laterRow && unit.StationApproach != null)
            {
                GhostPlaybackLogic.LoopUnit u = unit;
                double nowUT = ctx.currentUT;
                double loopUT = spanLoopUT;
                laterRow = GhostPlaybackLogic.HasLaterSameVesselRow(unit, trajectories, i, memberEndUT,
                    idx => IsUnitMemberHiddenByStationApproach(u, idx, nowUT, loopUT));
            }
            // Its later row may be drawn with another ship of the flight: one lets the other go, and the vessel goes on there.
            laterRow |= currentLoopUnits.GoesOnWithAnotherShip(unit, i, trajectories, memberEndUT);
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
        /// moves), or coasting on the orbit it ended on (<see cref="TryCoastLineEnd"/>), and, on the first
        /// frame, applies its end's part events, records the hold and asks the watch for it (<see cref="CameraActionType.EndHoldStart"/> on the loop channel, the quiet twin of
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
            bool coasts = false;
            bool atStationDock = IsWatchedLineEndAtStationDock(unit, i, ctx.currentUT, spanLoopUT);
            if (atStationDock)
            {
                // The ship docked with the live station and no piece of it is drawn from here on: the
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
                coasts = !ask && TryCoastLineEnd(i, traj, state, memberEndUT, ctx.currentUT, ask: false);
                if (!coasts)
                    PositionGhostAtLoopEndUT(i, traj, state, memberEndUT);
                if (!RelativeAnchorResolution.ShouldSkipPostPositionPipeline(state.anchorRetiredThisFrame))
                {
                    if (ask)
                    {
                        ApplyEndPartEvents(i, traj, state, memberEndUT,
                            System.Math.Max(0.0, spanLoopUT - memberEndUT), suppressVisualFx);
                        coasts = TryCoastLineEnd(i, traj, state, memberEndUT, ctx.currentUT, ask: true);
                    }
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
            unitLineEndHolds[i] = new UnitLineEndHold
            {
                Cycle = unitCycle, HoldSeen = false, AskUT = ctx.currentUT, Coasts = coasts,
                StationDock = atStationDock ? unit.StationApproachOf(i) : null
            };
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
