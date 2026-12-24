using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Where the viewer is for the near-ghost rule (<see cref="UpdateNearWarpKeep"/>), at the clock
    /// of the frame being drawn. A ghost's transform still holds the place of the previous frame
    /// when the rule runs, and at 100x one physics tick is 2 s of game time, so in a near watch
    /// (the world stands still under the parked ship while the ghosts move) a distance from that
    /// transform to a place worked out at this frame's clock is wrong by speed times the step: the
    /// stage beside the watched ghost strobed above about 1150 m/s. Both places are therefore
    /// worked out from the recordings at the same clock, by the same resolver.
    /// </summary>
    internal partial class GhostPlaybackEngine
    {
        internal delegate bool PlaybackPlaceResolver(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, out Vector3d place);

        internal delegate bool HeldGhostPlaceResolver(
            int index, IPlaybackTrajectory traj, double currentUT, out Vector3d place);

        /// <summary>Host-supplied world place of a recording at a playback UT, in this frame's world
        /// frame. Null (headless): no ghost has a place, so none is near.</summary>
        internal PlaybackPlaceResolver ResolvePlaybackPlace;

        /// <summary>Host-supplied place, at the game clock, of a ghost the host keeps drawing past
        /// its recording's end (a continuation coast, an end orbit, an end pose fixed to the body).</summary>
        internal HeldGhostPlaceResolver ResolveHeldGhostPlace;

        // This frame's viewer. Not known on a frame the watched ghost has no place to work out (it
        // blew up, or its recording ended and nothing holds it yet): the near ghosts then keep the
        // answers they had.
        private bool nearViewerKnown;
        private Vector3d nearViewerPlace;

        private bool TryResolveNearViewer(
            IReadOnlyList<IPlaybackTrajectory> trajectories, FrameContext ctx, out Vector3d place)
        {
            int watched = ctx.protectedIndex;
            if (watched < 0 || watched >= trajectories.Count)
            {
                // No watch: the ship, which physics placed for this clock already.
                place = ctx.activeVesselPos;
                return true;
            }
            place = default(Vector3d);
            IPlaybackTrajectory traj = trajectories[watched];
            if (traj == null)
                return false;
            GhostPlaybackState state = FindWatchedCopy(watched, ctx.protectedLoopCycleIndex);
            if (!IsLoopDrivenIndex(watched, traj, trajectories))
            {
                if (ctx.currentUT > traj.EndUT)
                    return ResolveHeldGhostPlace != null
                        && ResolveHeldGhostPlace(watched, traj, ctx.currentUT, out place);
                // Before its start a rewatched root stands at its first point.
                return TryResolvePlace(watched, traj, state,
                    Math.Max(ctx.currentUT, ResolveGhostActivationStartUT(traj)), out place);
            }
            if (state == null)
                return false;
            if (traj.LoopAnchorVesselId != 0)
            {
                // Drawn on a live vessel, not where it was recorded: that vessel carries it.
                if (state.ghost == null)
                    return false;
                place = (Vector3d)ReadGhostWorldPosition(state);
                return true;
            }
            if (state.loopTurnBackBodies == null)
                return false;
            double drawnUT = ResolveWatchedLoopUT(watched, traj, state, ctx.currentUT);
            // The stamp this frame's loop gives the copy before it draws it; the resolver turns a
            // body-fixed stretch back by it.
            state.loopTurnBackLiveUT = ctx.currentUT;
            return TryResolvePlace(watched, traj, state, drawnUT, out place);
        }

        /// <summary>
        /// The recorded UT the watched loop copy is drawn at at <paramref name="currentUT"/>. A
        /// mission's current copy reads the mission's own clock; any other copy runs at the
        /// distance from the game clock it was last drawn with, which only changes when it starts
        /// again or stands still at the end of its window.
        /// </summary>
        private double ResolveWatchedLoopUT(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double currentUT)
        {
            double startUT;
            double endUT;
            double ut = currentUT - state.loopReplayOffsetSeconds;
            if (currentLoopUnits.TryGetUnitForMember(index, out GhostPlaybackLogic.LoopUnit unit))
            {
                startUT = unit.MemberStartUT(index, traj.StartUT);
                endUT = unit.MemberEndUT(index, traj.EndUT);
                if (ghostStates.TryGetValue(index, out GhostPlaybackState slot) && ReferenceEquals(slot, state)
                    && TryResolveUnitMemberPlaybackUT(
                        index, currentUT, traj.StartUT, traj.EndUT, out double missionUT))
                    ut = missionUT;
            }
            else
            {
                startUT = EffectiveLoopStartUT(traj);
                endUT = EffectiveLoopEndUT(traj);
            }
            return Math.Max(startUT, Math.Min(endUT, ut));
        }

        /// <summary>The copy of slot <paramref name="index"/> the camera is on: the overlap copy of
        /// the watched cycle (never the boundary secondary), else the slot's own.</summary>
        private GhostPlaybackState FindWatchedCopy(int index, long watchedCycle)
        {
            if (watchedCycle >= 0 && overlapGhosts.TryGetValue(index, out List<GhostPlaybackState> copies)
                && copies != null)
            {
                for (int k = 0; k < copies.Count; k++)
                {
                    GhostPlaybackState copy = copies[k];
                    if (copy != null && !copy.isBoundaryOverlapSecondary && copy.loopCycleIndex == watchedCycle)
                        return copy;
                }
            }
            ghostStates.TryGetValue(index, out GhostPlaybackState state);
            return state;
        }

        private bool TryResolvePlace(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, out Vector3d place)
        {
            place = default(Vector3d);
            // Asked first: debris outside its recorded coverage is not drawn, and the resolver
            // writes a warning for it.
            return ResolvePlaybackPlace != null
                && !ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                    Reaim.ReaimedTrajectory.DrawnSourceAt(traj, playbackUT), playbackUT, catalog)
                && ResolvePlaybackPlace(index, traj, state, playbackUT, out place);
        }

        /// <summary>
        /// Distance from this frame's viewer, both at the same clock. False outside the near-ghost
        /// warp band and when either place is not known.
        /// </summary>
        private bool TryResolveNearViewerDistance(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, out double distance)
        {
            distance = double.NaN;
            if (!nearWarpBand || !nearViewerKnown
                || !TryResolvePlace(index, traj, state, playbackUT, out Vector3d place))
                return false;
            distance = Vector3d.Distance(place, nearViewerPlace);
            return !double.IsNaN(distance) && !double.IsInfinity(distance);
        }
    }
}
