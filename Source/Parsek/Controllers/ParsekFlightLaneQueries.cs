using UnityEngine;

namespace Parsek
{
    // What a positioner asks the watch about the ghosts of its own lane. ParsekFlight answers for the
    // player's own flights from the scene's watch controller. Watched and protected ghosts are named
    // by recording index, and indices repeat between engines, so a second engine needs a watch of
    // its own: asked through the first one's, its ghosts would be taken for the watched one.
    internal interface IGhostLaneWatch
    {
        /// <summary>The watched ghost's world anchor. False when no ghost of this lane is watched or
        /// its anchor does not resolve.</summary>
        bool TryGetWatchedGhostAnchorWorldPosition(out Vector3d anchorWorldPosition);

        /// <summary>The watched recording's primary ghost object; null when no ghost of this lane is
        /// watched or it has no ghost state.</summary>
        GameObject WatchedGhostObject { get; }

        /// <summary>The zone, watch cutoff and watch protection of one ghost
        /// (<see cref="IGhostPositioner.ApplyZoneRendering"/>).</summary>
        ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state,
            IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex);
    }
}
