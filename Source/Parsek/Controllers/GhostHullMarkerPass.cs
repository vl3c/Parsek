using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Finds the map vessel of every ghost the flight scene draws and puts its target marker on the
    /// hull (<see cref="GhostHullMarker"/>). Runs in <see cref="ParsekFlight"/>.LateUpdate after the
    /// last write to the ghosts' places.
    /// </summary>
    internal static class GhostHullMarkerPass
    {
        internal static void Run(
            GhostPlaybackEngine engine,
            Dictionary<uint, GhostChain> chains,
            VesselGhoster ghoster,
            Dictionary<uint, ParsekFlight.ClaimedVesselHoldGhostState> heldShips,
            Dictionary<string, ParsekFlight.ClaimedVesselHoldGhostState> heldSiblings)
        {
            if (engine != null)
            {
                foreach (KeyValuePair<int, GhostPlaybackState> kv in engine.ghostStates)
                    PutRow(kv.Key, kv.Value, primary: true);
                foreach (KeyValuePair<int, List<GhostPlaybackState>> kv in engine.overlapGhosts)
                    for (int i = 0; kv.Value != null && i < kv.Value.Count; i++)
                        PutRow(kv.Key, kv.Value[i], primary: false);
            }
            // The ships drawn without a playback state. Launches of one craft share their number, so the map vessel
            // is found by number and launch.
            if (chains != null && ghoster != null)
                foreach (KeyValuePair<uint, GhostChain> kv in chains)
                    PutStandIn(kv.Value.OriginalVesselPid, kv.Value.LaunchGuid,
                        ghoster.GetGhostedInfo(kv.Value.OriginalVesselPid)?.ghostGO);
            if (heldShips != null)
                foreach (KeyValuePair<uint, ParsekFlight.ClaimedVesselHoldGhostState> kv in heldShips)
                    PutStandIn(kv.Key, kv.Value.mapHold?.Entry?.LaunchGuid, kv.Value.ghost);
            if (heldSiblings != null)
                foreach (KeyValuePair<string, ParsekFlight.ClaimedVesselHoldGhostState> kv in heldSiblings)
                    PutStandIn(kv.Value.pid, kv.Value.mapHold?.Entry?.LaunchGuid, kv.Value.ghost);
            GhostHullMarker.EndFrame();
        }

        private static void PutRow(int index, GhostPlaybackState state, bool primary)
        {
            if (state == null || !IsDrawn(state.ghost))
                return;
            Vessel vessel = GhostMapPresence.MapVesselOfDrawnGhost(index, state.loopCycleIndex, primary);
            if (vessel != null && GhostHullCentre.TryRead(state, out Vector3 centre))
                GhostHullMarker.Put(vessel, centre);
        }

        /// <summary>The same for a rival's ghost, whose map vessel the rivals' own list names.</summary>
        internal static void PutRival(uint mapPid, GhostPlaybackState state)
        {
            if (mapPid == 0 || state == null || !IsDrawn(state.ghost) || !GhostMapPresence.IsGhostMapVessel(mapPid)
                || !FlightGlobals.FindVessel(mapPid, out Vessel vessel) || vessel == null)
                return;
            if (GhostHullCentre.TryRead(state, out Vector3 centre))
                GhostHullMarker.Put(vessel, centre);
        }

        private static void PutStandIn(uint pid, string launchGuid, GameObject ghost)
        {
            if (!IsDrawn(ghost))
                return;
            Vessel vessel = GhostMapPresence.MapVesselOfStandIn(pid, launchGuid);
            if (vessel != null && GhostHullCentre.TryRead(ghost, out Vector3 centre))
                GhostHullMarker.Put(vessel, centre);
        }

        private static bool IsDrawn(GameObject ghost) => ghost != null && ghost.activeInHierarchy;
    }
}
