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
        /// it hidden for the rest of a pause of any length. <paramref name="leftOutOn"/> names the launch site it is not
        /// drawn on, or null; its model is then not built for it.
        /// </summary>
        internal void DrawStandingGhost(int i, IPlaybackTrajectory traj, GhostPlaybackState state, double currentUT,
            string leftOutOn = null)
        {
            if (leftOutOn != null && positioner != null && state != null && !HasLoadedGhostVisuals(state))
            {
                ReadStandingGhostDistances(i, traj, state);
                return;
            }
            if (positioner == null || state == null
                || (!HasLoadedGhostVisuals(state)
                    && !TryLoadGhostKeptPastEnd(i, traj, state, ReadStandingGhostDistances(i, traj, state))))
                return;
            state.anchorRetiredThisFrame = false;
            PositionGhostAtRecordingEndpoint(i, traj, state);

            string hiddenBy = null;
            if (RelativeAnchorResolution.ShouldSkipPostPositionPipeline(state.anchorRetiredThisFrame))
                hiddenBy = "no-place";
            else if (leftOutOn != null)
            {
                // Hidden, but Watch and the far watch still read how far it is.
                ReadStandingGhostDistances(i, traj, state);
                hiddenBy = "launch-site";
            }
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

        /// <summary>
        /// Registers a ghost with no model for a recording that is over: the ship waits there for its next flight,
        /// but no ghost of it reached the end in this scene. Its distance is unknown until the first reading: the
        /// field's own 0 would pass for near, and Watch would leave the player's ship with no check that it is safe.
        /// </summary>
        internal GhostPlaybackState KeepGhostWithoutModel(int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags flags)
        {
            GhostPlaybackState state = CreatePendingSpawnState(traj, traj.EndUT, PendingSpawnLifecycle.None, flags);
            state.lastDistance = double.MaxValue;
            ghostStates[i] = state;
            return state;
        }

        /// <summary>
        /// Is the model of a ghost kept past its end there, built now, as the ship was at its end, when
        /// <paramref name="renderDistance"/> is within the render range? It stays hidden until the caller places it.
        /// </summary>
        internal bool TryLoadGhostKeptPastEnd(int i, IPlaybackTrajectory traj, GhostPlaybackState state, double renderDistance)
        {
            if (HasLoadedGhostVisuals(state))
                return true;
            if (positioner == null || state == null || double.IsNaN(renderDistance)
                || positioner.ApplyZoneRendering(i, state, traj, renderDistance, traj.EndUT, lastFrameProtectedIndex).hiddenByZone
                || !TryReserveSpawnSlot(i, "kept-past-end"))
                return false;
            if (LoadKeptGhostOverrideForTesting != null)
                LoadKeptGhostOverrideForTesting(i, state);
            else
                EnsureGhostVisualsLoaded(i, traj, state, traj.EndUT, "near a ghost kept past its end");
            if (!HasLoadedGhostVisuals(state))
                return false;
            ParsekLog.Info("Engine", string.Format(CultureInfo.InvariantCulture,
                "Kept ghost built near the player: #{0} \"{1}\" id={2} endUT={3:F1} distance={4:F0}m",
                i, traj.VesselName, traj.RecordingId ?? "(none)", traj.EndUT, renderDistance));
            return true;
        }

        // Stands in for the model build of a kept ghost.
        internal Action<int, GhostPlaybackState> LoadKeptGhostOverrideForTesting;

        /// <summary>
        /// Reads how far a standing ghost is from the player's ship and from the camera's anchor, with a model or
        /// without: the Watch controls judge its range by the first. Returns the second.
        /// </summary>
        internal double ReadStandingGhostDistances(int i, IPlaybackTrajectory traj, GhostPlaybackState state)
        {
            double renderDistance = ResolvePlaybackDistance(i, traj, state, traj.EndUT, lastFrameActiveVesselPos);
            CachePlaybackDistances(state, ResolvePlaybackActiveVesselDistance(
                i, traj, state, traj.EndUT, lastFrameActiveVesselPos), renderDistance);
            return renderDistance;
        }

        private bool IsStandingGhostTooFar(int i, IPlaybackTrajectory traj, GhostPlaybackState state)
        {
            double renderDistance = ReadStandingGhostDistances(i, traj, state);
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
