using System;
using System.Collections;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The live check of todo TARGET-MARKER-BESIDE-THE-HULL: a replayed ship is set as the target. Stock's marker,
    /// its distance and the navball read the transform of the ship's map vessel, which must stand inside the drawn
    /// hull while the map icon's point stays on the recorded orbit. The ship is a made-up long station 300 m ahead,
    /// more than one orbit into its coast (<see cref="MadeUpStation"/>), drawn by the flight scene itself: its root
    /// part is at one end, about 11 m from the middle, as on the station that showed the fault.
    /// </summary>
    public class TargetMarkerOnHullInGameTest
    {
        private const float WaitSeconds = 30f;
        private const int Frames = 60;
        private const double OnHullMeters = 0.5, OnOrbitMeters = 0.5, FromRootMeters = 7.0;
        // The station's centre of mass is the middle of its length, the marker the middle of its parts, 2 m lower.
        private const double HullOffOrbitMeters = 4.0;
        // Stock may read the place of the frame before.
        private const double StockMeters = 4.0;

        [InGameTest(Category = "TargetMarker", Scene = GameScenes.FLIGHT,
            Description = "The target marker of a long replayed station sits inside its hull, and its map icon stays on the orbit")]
        public IEnumerator TargetMarker_SitsOnTheHull_AndTheIconOnTheOrbit()
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || flight.Engine == null || FlightGlobals.ActiveVessel == null)
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");

            ITargetable targetBefore = FlightGlobals.fetch.VesselTarget;
            MadeUpStation station = MadeUpStation.Commit(FlightGlobals.ActiveVessel, "marker");
            try
            {
                GhostPlaybackState state = null;
                Vessel marker = null;
                float started = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - started < WaitSeconds)
                {
                    state = station.Drawn(flight, out marker);
                    if (marker != null && marker.orbitDriver != null && GhostHullMarker.TryGetOffset(marker.persistentId, out _))
                        break;
                    yield return null;
                }
                InGameAssert.IsTrue(state != null, "the flight scene never drew the station");
                InGameAssert.IsTrue(marker != null, "the station has no map vessel");
                InGameAssert.IsTrue(state.hullCentre.HasValue, "the hull centre of a spawned ghost was never measured");
                FlightGlobals.fetch.SetVesselTarget(marker, true);
                for (int i = 0; i < 3; i++)
                    yield return null;

                double worstHull = 0.0, worstStock = 0.0, worstOrbit = 0.0, leastFromRoot = double.MaxValue, markerOffOrbit = 0.0;
                int inside = 0;
                for (int i = 0; i < Frames; i++)
                {
                    yield return new WaitForEndOfFrame();
                    InGameAssert.IsTrue(state.ghost != null && marker != null, "the ghost or its map vessel went away");
                    Vector3d hull = state.ghost.transform.TransformPoint(state.hullCentre.Value);
                    Vector3d shown = marker.GetTransform().position;
                    Vector3d orbit = marker.orbitDriver.referenceBody.position + marker.orbitDriver.pos;
                    worstHull = Math.Max(worstHull, (shown - hull).magnitude);
                    // Stock reads it before the late update: this is the place the orbit driver's writer gave it.
                    Vector3d stock = (Vector3d)FlightGlobals.fetch.vesselTargetDelta
                        + (Vector3d)ControlPoint(FlightGlobals.ActiveVessel);
                    worstStock = Math.Max(worstStock, (stock - hull).magnitude);
                    worstOrbit = Math.Max(worstOrbit, (marker.GetWorldPos3D() - orbit).magnitude);
                    markerOffOrbit = Math.Max(markerOffOrbit, (shown - orbit).magnitude);
                    leastFromRoot = Math.Min(leastFromRoot, (shown - (Vector3d)state.ghost.transform.position).magnitude);
                    inside += MadeUpStation.IsInsideTheHull(state.ghost, marker.GetTransform().position) ? 1 : 0;
                    yield return null;
                }
                ParsekLog.Info("TestRunner", string.Format(ic,
                    "TargetMarkerOnHull: ghost='{0}' frames={1} insideHull={2} worstOffHullM={3:F2} worstStockOffHullM={4:F2} iconOffOrbitM={5:F2} markerFromRootM={6:F1} markerOffOrbitM={7:F1}",
                    marker.vesselName, Frames, inside, worstHull, worstStock, worstOrbit, leastFromRoot, markerOffOrbit));
                InGameAssert.IsTrue(FlightGlobals.fetch.VesselTarget != null, "stock dropped the target");
                InGameAssert.AreEqual(Frames, inside, "the marker left the drawn hull");
                InGameAssert.IsLessThan(worstHull, OnHullMeters, "the marker is not in the middle of the hull");
                InGameAssert.IsLessThan(worstStock, StockMeters, "stock read the marker somewhere else than on the hull");
                InGameAssert.IsLessThan(worstOrbit, OnOrbitMeters, "the map icon left the orbit");
                InGameAssert.IsTrue(leastFromRoot > FromRootMeters,
                    "the marker sits at the root part, not in the middle: " + leastFromRoot.ToString("F1", ic) + " m");
                InGameAssert.IsLessThan(markerOffOrbit, HullOffOrbitMeters, "the hull is drawn beside its orbit in mid-coast");
            }
            finally
            {
                FlightGlobals.fetch.SetVesselTarget(targetBefore, true);
                station.Dispose();
            }
        }

        // The point stock measures the target from (FlightGlobals.UpdateInformation).
        private static Vector3 ControlPoint(Vessel active)
        {
            Part control = active.GetReferenceTransformPart();
            return control != null ? control.partTransform.position : active.transform.position;
        }
    }
}
