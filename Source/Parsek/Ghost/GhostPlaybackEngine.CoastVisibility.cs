using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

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
        private Vector3d lastFrameActiveVesselPos;

        // Stands in for the mesh switch (SetCoastGhostMeshVisible) of a standing ghost.
        internal Func<GhostPlaybackState, bool, bool> SetStandingGhostVisibleOverrideForTesting;

        private void NoteWarpHideFrameInputs(FrameContext ctx)
        {
            lastFrameWarpRate = ctx.warpRate;
            lastFrameMapViewEnabled = ctx.mapViewEnabled;
            lastFrameProtectedIndex = ctx.protectedIndex;
            lastFrameActiveVesselPos = ctx.activeVesselPos;
        }

        /// <summary>Set by the policy: does the slot's ghost stand on the ground past the end of its recording
        /// until the next flight of its ship (a standing continuation coast)?</summary>
        internal Func<int, bool> IsGhostStandingPastEnd;

        /// <summary>
        /// Does the slot's ghost stand where its recording ended on the ground, waiting for the next piece of
        /// its chain or the next flight of its ship? It does not move, so like a parked ship inside its
        /// recording it stays drawn at every warp, and the flight map marks it at its end.
        /// </summary>
        internal bool StandsPastItsEnd(int i, IPlaybackTrajectory traj, double currentUT)
            => EndedOnTheGround(traj, currentUT)
                && (chainBridgeOpenedUT.ContainsKey(i) || (IsGhostStandingPastEnd != null && IsGhostStandingPastEnd(i)));

        /// <summary>
        /// Has the clock passed the end of a recording that ended on the ground and brings no ship there, with its end
        /// still to run? The warp hide lets it through, or the ship would be gone from there until the warp drops: only
        /// its completion tells the policy that it stands on for a later flight. An end that brings a ship waits for the
        /// slower warp as before.
        /// </summary>
        internal bool IsGroundEndDue(int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f, GhostPlaybackState state, double currentUT)
            => !f.needsSpawn && EndedOnTheGround(traj, currentUT) && !completedEventFired.Contains(i) && HasLoadedGhostVisuals(state);

        private static bool EndedOnTheGround(IPlaybackTrajectory traj, double currentUT)
            => traj != null && currentUT > traj.EndUT
                && (traj.TerminalStateValue == TerminalState.Landed || traj.TerminalStateValue == TerminalState.Splashed);

        /// <summary>
        /// One frame of a ghost that stands where its recording ended until the next piece of its chain
        /// or the next flight of its ship starts: placed again, because the world's origin moves with the player's ship, and shown or hidden by the rules of a ghost
        /// inside its recording. No draw path runs for it, so a warp or a distance that hid it once would otherwise keep
        /// it hidden for the rest of a pause of any length.
        /// </summary>
        internal void DrawStandingGhost(int i, IPlaybackTrajectory traj, GhostPlaybackState state, double currentUT)
        {
            if (positioner == null || !HasLoadedGhostVisuals(state))
                return;
            state.anchorRetiredThisFrame = false;
            PositionGhostAtRecordingEndpoint(i, traj, state);

            string hiddenBy = null;
            if (RelativeAnchorResolution.ShouldSkipPostPositionPipeline(state.anchorRetiredThisFrame))
                hiddenBy = "no-place";
            else if (!StandsPastItsEnd(i, traj, currentUT) && IsWarpHidingGhostMesh(i, traj, currentUT))
                hiddenBy = "warp";
            else if (IsStandingGhostTooFar(i, traj, state))
                hiddenBy = "distance";

            bool visible = hiddenBy == null;
            bool changed = SetStandingGhostVisibleOverrideForTesting != null
                ? SetStandingGhostVisibleOverrideForTesting(state, visible)
                : SetCoastGhostMeshVisible(state, visible);
            if (changed)
                ParsekLog.VerboseRateLimited("Engine", "standing-ghost-" + i.ToString(CultureInfo.InvariantCulture)
                        + (hiddenBy ?? "shown"),
                    "Standing ghost " + (visible ? "shown" : "hidden by " + hiddenBy) + ": #"
                    + i.ToString(CultureInfo.InvariantCulture) + " id=" + (traj.RecordingId ?? "(none)")
                    + " ut=" + currentUT.ToString("F1", CultureInfo.InvariantCulture), 5.0);
        }

        private bool IsStandingGhostTooFar(int i, IPlaybackTrajectory traj, GhostPlaybackState state)
        {
            double renderDistance = ResolvePlaybackDistance(i, traj, state, traj.EndUT, lastFrameActiveVesselPos);
            CachePlaybackDistances(state, ResolvePlaybackActiveVesselDistance(
                i, traj, state, traj.EndUT, lastFrameActiveVesselPos), renderDistance);
            ZoneRenderingResult zone = positioner.ApplyZoneRendering(
                i, state, traj, renderDistance, traj.EndUT, lastFrameProtectedIndex);
            if (!zone.hiddenByZone)
                GhostPlaybackLogic.ApplyDistanceLodFidelity(state, zone.reduceFidelity);
            return zone.hiddenByZone;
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
