using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The warp mesh hide as a query, for a ghost the policy keeps drawing past its end (the
    /// continuation coast): the engine's per-frame hide branch runs before its past-end tail
    /// and re-shows a ghost only where it draws one inside its recording, so a held ghost the
    /// policy moves past its end must ask the same rule to come back after the warp drops.
    /// </summary>
    internal partial class GhostPlaybackEngine
    {
        // The last UpdatePlayback frame's warp-hide inputs; a coast runs after the engine in
        // the same frame, so these are the inputs the engine's own hide branch just used.
        internal float lastFrameWarpRate = 1f;
        internal bool lastFrameMapViewEnabled;
        internal int lastFrameProtectedIndex = -1;

        private void NoteWarpHideFrameInputs(FrameContext ctx)
        {
            lastFrameWarpRate = ctx.warpRate;
            lastFrameMapViewEnabled = ctx.mapViewEnabled;
            lastFrameProtectedIndex = ctx.protectedIndex;
        }

        /// <summary>
        /// Would this frame's warp hide hide index <paramref name="i"/>'s mesh at
        /// <paramref name="playbackUT"/>? The engine's own rule: ghosts are suppressed in this
        /// view at this rate (<see cref="GhostPlaybackLogic.ShouldSuppressGhostsInView"/>), no
        /// watch exempts the index (<see cref="GhostPlaybackLogic.ClassifyWarpHideWatchExemption"/>),
        /// it is not one of the few near ghosts kept up to 100x (<see cref="UpdateNearWarpKeep"/>),
        /// and the trajectory is not surface-stationary there
        /// (<see cref="GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp"/>).
        /// </summary>
        internal bool IsWarpHidingGhostMesh(int i, IPlaybackTrajectory traj, double playbackUT)
        {
            if (!GhostPlaybackLogic.ShouldSuppressGhostsInView(lastFrameMapViewEnabled, lastFrameWarpRate))
                return false;
            if (ClassifyWarpHideWatchExemptionFor(i, lastFrameProtectedIndex)
                != GhostPlaybackLogic.WarpHideWatchExemption.None)
                return false;
            if (IsNearWarpKeptPastEnd(i))
                return false;
            return GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(lastFrameWarpRate, traj, playbackUT);
        }

        /// <summary>
        /// Shows or hides a held ghost's mesh the way the hide branch and the draw path do (a
        /// hide resets the appearance tracking; a show runs the deferred-visibility activation).
        /// True when the mesh changed. Kept out of line: it calls Unity.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool SetCoastGhostMeshVisible(GhostPlaybackState state, bool visible)
        {
            if (state?.ghost == null)
                return false;
            bool active = state.ghost.activeSelf;
            if (visible == active)
                return false;
            if (visible)
            {
                ActivateGhostVisualsIfNeeded(state);
            }
            else
            {
                state.ghost.SetActive(false);
                ResetGhostAppearanceTracking(state);
            }
            return true;
        }
    }
}
