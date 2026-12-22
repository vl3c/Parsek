using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The per-frame liveness check of the parked player ship (design-far-watch.md 7.6, todo
    /// FAR-WATCH-SHIP-REMOVED-AS-KSC-DEBRIS): a ship stock removes with no
    /// <c>onVesselWillDestroy</c> (the KSC debris cleanup, the vessel budget, FinePrint's expunge)
    /// is routed into the same ship-lost path a destroyed ship takes. Pure half in
    /// <see cref="FarWatchShipLiveness"/>.
    /// </summary>
    internal sealed partial class FarWatchController
    {
        // The ship's place at its last alive read, so a ship gone with no destroy callback (its
        // object already destroyed) still has a last place for the camera (7.6, V2).
        private bool shipLastSeenKnown;
        private CelestialBody shipLastSeenBody;
        private double shipLastSeenLat, shipLastSeenLon, shipLastSeenAlt;
        private uint shipLastSeenPid;

        private void ResetShipLiveness()
        {
            shipLastSeenKnown = false;
            shipLastSeenBody = null;
            shipLastSeenLat = shipLastSeenLon = shipLastSeenAlt = 0.0;
            shipLastSeenPid = 0;
        }

        /// <summary>
        /// Once per frame and per physics tick while the watch runs: a ship whose object is
        /// destroyed, marked DEAD or gone from the vessel list is the ship lost.
        /// </summary>
        private void CheckShipLiveness()
        {
            bool haveRef = !ReferenceEquals(ship, null);
            bool unityAlive = false, listed = false, dead = false;
            if (haveRef && IsRunning && !rewatch)
                ReadShipLivenessCore(ship, out unityAlive, out listed, out dead);
            FarWatchShipLivenessVerdict verdict = FarWatchShipLiveness.Classify(IsRunning, rewatch, haveRef,
                unityAlive, listed, dead);
            if (verdict == FarWatchShipLivenessVerdict.Alive)
            {
                RememberShipLastSeenCore(ship);
                return;
            }
            if (!FarWatchShipLiveness.IsLost(verdict))
                return;
            OnShipGoneWithoutDestroyEvent(verdict);
        }

        private void OnShipGoneWithoutDestroyEvent(FarWatchShipLivenessVerdict verdict)
        {
            ParsekLog.Error(Tag, FarWatchShipLiveness.FormatLostLine(state, shipLastSeenPid, verdict, shipLastSeenKnown));
            CaptureShipLastPlaceFromLastSeen();
            ship = null;
            FarWatchShipGoneRoute route = FarWatchShipLiveness.DecideGoneRoute(state, endSpawnTarget != null);
            if (route == FarWatchShipGoneRoute.KeepEndSpawnSwitch)
            {
                CameraDroneIdentity.MarkShipLost();
                ParsekLog.Info(Tag, "ship gone during the hand-back to the spawned vessel; the switch carries on");
                return;
            }
            if (route == FarWatchShipGoneRoute.TryEndSpawnFallback && TryFallBackToSpawnedVessel("ship-gone"))
            {
                CameraDroneIdentity.MarkShipLost();
                return;
            }
            HandleShipLost();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadShipLivenessCore(Vessel v, out bool unityAlive, out bool listed, out bool dead)
        {
            unityAlive = false;
            listed = false;
            dead = false;
            try
            {
                // Unity's null check: a DestroyImmediate'd vessel reads null with its reference kept.
                unityAlive = v != null;
                if (!unityAlive)
                    return;
                dead = v.state == Vessel.State.DEAD;
                var all = FlightGlobals.Vessels;
                listed = all != null && all.Contains(v);
            }
            catch (Exception ex)
            {
                // A read that throws is not a loss; the next frame reads again.
                unityAlive = true;
                listed = true;
                dead = false;
                ParsekLog.WarnRateLimited(Tag, "ship-liveness-read-threw",
                    "ship liveness read threw " + ex.GetType().Name + ": " + ex.Message, TickSummaryIntervalSeconds);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RememberShipLastSeenCore(Vessel v)
        {
            try
            {
                shipLastSeenPid = v.persistentId;
                if (v.mainBody == null)
                    return;
                shipLastSeenBody = v.mainBody;
                shipLastSeenLat = v.latitude;
                shipLastSeenLon = v.longitude;
                shipLastSeenAlt = v.altitude;
                shipLastSeenKnown = !double.IsNaN(shipLastSeenLat) && !double.IsNaN(shipLastSeenLon)
                    && !double.IsNaN(shipLastSeenAlt);
            }
            catch (Exception)
            {
                // Kept from the last good read.
            }
        }

        /// <summary>The ship's last place from its last alive read (its object is already gone).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void CaptureShipLastPlaceFromLastSeen()
        {
            shipLastPlaceKnown = false;
            if (!shipLastSeenKnown || shipLastSeenBody == null)
            {
                ParsekLog.Info(Tag, "ship last place unknown: no alive read of the ship this watch");
                return;
            }
            try
            {
                shipLastBody = shipLastSeenBody;
                shipLastWorld = shipLastSeenBody.GetWorldSurfacePosition(shipLastSeenLat, shipLastSeenLon, shipLastSeenAlt);
                shipLastPlaceKnown = true;
                ParsekLog.Info(Tag, string.Format(ic,
                    "ship last place captured from the last alive read body={0} altitude={1}",
                    shipLastBody.bodyName, shipLastSeenAlt.ToString("F0", ic)));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "ship last place not captured: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
