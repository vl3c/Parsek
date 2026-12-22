using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The few ghosts around the viewer stay drawn up to 100x (owner words 2026-12-16;
    /// docs/dev/design-part-ghost-parity.md G.7 "Near ghosts keep their fire"). Between the ghost
    /// hide rate and <see cref="WarpThresholds.NearGhostHide"/>, in flight view, a pass before the
    /// frame's loop counts the moving timeline ghosts within
    /// <see cref="DistanceThresholds.GhostFlight.NearGhostRangeMeters"/> and, when they are at most
    /// <see cref="WarpThresholds.NearGhostKeepLimit"/>, takes them out of the warp mesh hide.
    /// Burning or not: a hidden ghost's fire is never evaluated, so a count of burning ghosts could
    /// not be taken while they are hidden, and a ghost that flares up would pop others in and out.
    /// The watched ghost, its loop unit, its successor, a coast's takeover, parked ghosts and
    /// looped copies keep the rules they had and are not counted.
    /// </summary>
    internal partial class GhostPlaybackEngine
    {
        private const byte NearWarpInRange = 1;
        private const byte NearWarpKept = 2;

        // Per committed index, grown only. A list shift under warp misplaces a slot's bits for one
        // frame at most: every bit is worked out again from the trajectory each frame, and the old
        // ones only widen the range a ghost leaves at.
        private byte[] nearWarpSlots = new byte[0];
        private bool nearWarpBand;
        private bool nearWarpKeeping;
        private int nearWarpOverLimitFrames;
        private int nearWarpLoggedCount = -1;
        private bool nearWarpLoggedKeeping;

        /// <summary>
        /// Works out which near ghosts stay drawn this frame. Cheap outside the warp band (the
        /// state is dropped once); no allocation unless the committed list grew.
        /// </summary>
        internal void UpdateNearWarpKeep(IReadOnlyList<IPlaybackTrajectory> trajectories,
            TrajectoryPlaybackFlags[] flags, FrameContext ctx)
        {
            if (!GhostPlaybackLogic.IsNearGhostWarpBand(ctx.mapViewEnabled, ctx.warpRate))
            {
                if (nearWarpBand) EndNearWarpKeep(ctx.warpRate);
                return;
            }
            nearWarpBand = true;
            int count = trajectories.Count;
            if (nearWarpSlots.Length < count)
                System.Array.Resize(ref nearWarpSlots, System.Math.Max(count, nearWarpSlots.Length * 2));

            nearViewerKnown = TryResolveNearViewer(trajectories, ctx, out nearViewerPlace);
            int near = 0;
            for (int i = 0; i < count; i++)
            {
                byte old = nearWarpSlots[i];
                IPlaybackTrajectory traj = trajectories[i];
                if (IsNearWarpCandidate(i, traj, flags[i], trajectories, ctx))
                {
                    ghostStates.TryGetValue(i, out GhostPlaybackState state);
                    bool inRange = (old & NearWarpInRange) != 0;
                    if (TryResolveNearViewerDistance(i, traj, state, ctx.currentUT, out double distance))
                        inRange = GhostPlaybackLogic.IsNearGhostAtWarp(distance, inRange);
                    if (inRange) near++;
                    nearWarpSlots[i] = (byte)((inRange ? NearWarpInRange : 0) | (old & NearWarpKept));
                }
                else if ((old & NearWarpKept) != 0 && traj != null && ctx.currentUT >= traj.EndUT
                    && !completedEventFired.Contains(i))
                {
                    // Drawn until its recording ended under warp: its own end (explosion, hold,
                    // clean-up) still has to run, which the hide would put off until the warp drops.
                    nearWarpSlots[i] = NearWarpKept;
                }
                else
                {
                    nearWarpSlots[i] = 0;
                }
            }

            nearWarpOverLimitFrames = near > WarpThresholds.NearGhostKeepLimit
                ? System.Math.Min(nearWarpOverLimitFrames + 1, int.MaxValue - 1) : 0;
            nearWarpKeeping = near <= WarpThresholds.NearGhostKeepLimit;
            for (int i = 0; i < count; i++)
            {
                byte slot = nearWarpSlots[i];
                if ((slot & NearWarpInRange) != 0)
                {
                    bool keep = GhostPlaybackLogic.KeepNearGhostAtWarp(
                        near, (slot & NearWarpKept) != 0, nearWarpOverLimitFrames);
                    nearWarpSlots[i] = (byte)(NearWarpInRange | (keep ? NearWarpKept : 0));
                }
                else if (slot != 0 && ctx.currentUT < trajectories[i].EndUT)
                {
                    nearWarpSlots[i] = 0;   // left the range
                }
            }
            if (near != nearWarpLoggedCount || nearWarpKeeping != nearWarpLoggedKeeping)
            {
                nearWarpLoggedCount = near;
                nearWarpLoggedKeeping = nearWarpKeeping;
                ParsekLog.Verbose("Engine",
                    GhostPlaybackLogic.FormatNearGhostWarpLine(near, nearWarpKeeping, ctx.warpRate));
            }
        }

        private void EndNearWarpKeep(float warpRate)
        {
            System.Array.Clear(nearWarpSlots, 0, nearWarpSlots.Length);
            nearWarpBand = false;
            nearViewerKnown = false;
            nearWarpKeeping = false;
            nearWarpOverLimitFrames = 0;
            nearWarpLoggedCount = -1;
            ParsekLog.Verbose("Engine", "near ghosts at warp: rule off, warp="
                + warpRate.ToString("0.##", CultureInfo.InvariantCulture) + "x");
        }

        /// <summary>Does slot <paramref name="i"/> stay drawn past the ghost hide rate this frame?</summary>
        internal bool IsNearWarpKept(int i)
            => nearWarpBand && i >= 0 && i < nearWarpSlots.Length && (nearWarpSlots[i] & NearWarpKept) != 0;

        /// <summary>
        /// A ghost the warp hide would take this frame and nothing else keeps: a timeline
        /// recording the clock is inside of, moving, with nothing to skip it, driven by no loop.
        /// </summary>
        private bool IsNearWarpCandidate(int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f,
            IReadOnlyList<IPlaybackTrajectory> trajectories, FrameContext ctx)
        {
            if (traj == null || f.skipGhost || f.sessionSuppressed || f.anchorReFlyUnstable)
                return false;
            if (!(ctx.currentUT < traj.EndUT) || ctx.currentUT < ResolveGhostActivationStartUT(traj))
                return false;
            if (currentLoopUnits.OwnerByIndex.ContainsKey(i) || ShouldLoopPlayback(traj))
                return false;
            int parent = traj.LoopSyncParentIdx;
            if (parent >= 0 && parent < trajectories.Count
                && (ShouldLoopPlayback(trajectories[parent]) || currentLoopUnits.OwnerByIndex.ContainsKey(parent)))
                return false;
            if (ClassifyWarpHideWatchExemptionFor(i, ctx.protectedIndex) != GhostPlaybackLogic.WarpHideWatchExemption.None
                || IsWatchSuccessorSlot(i, ctx) || IsCoastTakeoverSlot(i, ctx.currentUT))
                return false;
            return GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(ctx.warpRate, traj, ctx.currentUT)
                && HasRenderableGhostData(traj)
                && !ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(traj, ctx.currentUT, catalog);
        }

        /// <summary>
        /// The same rule for a ghost the policy keeps drawing past its recording's end (a
        /// continuation coast): near by its own drawn position while the near ghosts are kept. It
        /// is not counted. Asked after the host placed the coast for this frame, so its transform
        /// and this frame's viewer are at one clock.
        /// </summary>
        private bool IsNearWarpKeptPastEnd(int i)
        {
            if (!nearWarpBand || !nearWarpKeeping) return false;
            if (!ghostStates.TryGetValue(i, out GhostPlaybackState state) || state?.ghost == null) return false;
            return IsNearThisFramesViewer((Vector3d)ReadGhostWorldPosition(state), IsGhostMeshActive(state));
        }

        /// <summary>Is a ghost drawn at <paramref name="place"/> this frame near the viewer? Its
        /// last answer while the viewer's place is not known.</summary>
        internal bool IsNearThisFramesViewer(Vector3d place, bool wasNear)
            => nearViewerKnown
                ? GhostPlaybackLogic.IsNearGhostAtWarp(Vector3d.Distance(place, nearViewerPlace), wasNear)
                : wasNear;
    }
}
