using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The live check of todo TARGET-MARKER-BESIDE-THE-HULL: a replayed ship is set as the target. Stock's marker,
    /// its distance and the navball read the transform of the ship's map vessel, which must stand at the middle of
    /// the drawn hull while the map icon's point stays on the recorded orbit. The ghost is a real one of the flight
    /// scene (lane CN-2's relays, 54 and 90 km off); its hull centre is set 12 m from its root for the test, as on a
    /// station whose root part is at one end.
    /// </summary>
    public class TargetMarkerOnHullInGameTest
    {
        private const float WaitSeconds = 15f;
        private const int Frames = 60;
        private const double OnHullMeters = 0.5, OnOrbitMeters = 0.5;
        // Stock may read a frame old: the two ships pass each other at up to about 30 m/s.
        private const double StockMeters = 4.0;
        private static readonly Vector3 AsideOfRoot = new Vector3(0f, 12f, 0f);

        [InGameTest(Category = "TargetMarker", Scene = GameScenes.FLIGHT,
            Description = "The target marker of a drawn ghost sits in the middle of its hull, and its map icon stays on the orbit")]
        public IEnumerator TargetMarker_SitsOnTheHull_AndTheIconOnTheOrbit()
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || flight.Engine == null || FlightGlobals.ActiveVessel == null)
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");

            GhostPlaybackState state = null;
            Vessel marker = null;
            float started = Time.realtimeSinceStartup;
            while (!TryFind(flight, out state, out marker) && Time.realtimeSinceStartup - started < WaitSeconds)
                yield return null;
            if (marker == null)
                InGameAssert.Skip("no drawn ghost with a map vessel on an orbit within " + WaitSeconds.ToString("F0", ic)
                    + " s; needs an orbiting ghost near the active vessel, such as lane CN-2's relays");

            Vector3? hullBefore = state.hullCentre;
            ITargetable targetBefore = FlightGlobals.fetch.VesselTarget;
            try
            {
                InGameAssert.IsTrue(hullBefore.HasValue, "the hull centre of a spawned ghost was never measured");
                state.hullCentre = AsideOfRoot;
                FlightGlobals.fetch.SetVesselTarget(marker, true);
                for (int i = 0; i < 3; i++)
                    yield return null;

                double worstHull = 0.0, worstStock = 0.0, worstOrbit = 0.0, leastOff = double.MaxValue;
                for (int i = 0; i < Frames; i++)
                {
                    yield return new WaitForEndOfFrame();
                    InGameAssert.IsTrue(state.ghost != null && marker != null, "the ghost or its map vessel went away");
                    Vector3d hull = state.ghost.transform.TransformPoint(AsideOfRoot);
                    Vector3d shown = marker.GetTransform().position;
                    Vector3d orbit = marker.orbitDriver.referenceBody.position + marker.orbitDriver.pos;
                    worstHull = Math.Max(worstHull, (shown - hull).magnitude);
                    // Stock reads it before the late update: this is the place the orbit driver's writer gave it.
                    Vector3d stock = (Vector3d)FlightGlobals.fetch.vesselTargetDelta
                        + (Vector3d)ControlPoint(FlightGlobals.ActiveVessel);
                    worstStock = Math.Max(worstStock, (stock - hull).magnitude);
                    worstOrbit = Math.Max(worstOrbit, (marker.GetWorldPos3D() - orbit).magnitude);
                    leastOff = Math.Min(leastOff, (shown - orbit).magnitude);
                    yield return null;
                }
                ParsekLog.Info("TestRunner", string.Format(ic,
                    "TargetMarkerOnHull: ghost='{0}' frames={1} worstOffHullM={2:F2} worstStockOffHullM={3:F2} iconOffOrbitM={4:F2} markerOffOrbitM={5:F1}",
                    marker.vesselName, Frames, worstHull, worstStock, worstOrbit, leastOff));
                InGameAssert.IsTrue(FlightGlobals.fetch.VesselTarget != null, "stock dropped the target");
                InGameAssert.IsLessThan(worstHull, OnHullMeters, "the marker is not in the middle of the hull");
                InGameAssert.IsLessThan(worstStock, StockMeters, "stock read the marker somewhere else than on the hull");
                InGameAssert.IsLessThan(worstOrbit, OnOrbitMeters, "the map icon left the orbit");
                InGameAssert.IsTrue(leastOff > 5.0, "the hull was not aside of the orbit: " + leastOff.ToString("F1", ic));
            }
            finally
            {
                if (state != null)
                    state.hullCentre = hullBefore;
                FlightGlobals.fetch.SetVesselTarget(targetBefore, true);
            }
        }

        // The point stock measures the target from (FlightGlobals.UpdateInformation).
        private static Vector3 ControlPoint(Vessel active)
        {
            Part control = active.GetReferenceTransformPart();
            return control != null ? control.partTransform.position : active.transform.position;
        }

        private static bool TryFind(ParsekFlight flight, out GhostPlaybackState state, out Vessel marker)
        {
            foreach (KeyValuePair<int, GhostPlaybackState> kv in flight.Engine.ghostStates)
            {
                state = kv.Value;
                if (state?.ghost == null || !state.ghost.activeInHierarchy)
                    continue;
                marker = GhostMapPresence.MapVesselOfDrawnGhost(kv.Key, state.loopCycleIndex, primary: true);
                if (marker != null && marker.orbitDriver != null && GhostHullMarker.TryGetOffset(marker.persistentId, out _))
                    return true;
            }
            state = null;
            marker = null;
            return false;
        }
    }
}
