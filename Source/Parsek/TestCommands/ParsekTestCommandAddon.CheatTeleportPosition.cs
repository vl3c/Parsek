using System;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>The thin Unity applier of <c>CheatTeleport op=position-direct</c>; the contract is on <see cref="TestCommandCheatTeleportPosition"/>.</summary>
    public partial class ParsekTestCommandAddon
    {
        private void CheatTeleportPositionImpl(ParsedCommand cmd)
        {
            string bodyArg = ArgOrNull(cmd, TestCommandCheatTeleport.BodyKey), atArg = ArgOrNull(cmd, TestCommandCheatTeleportPosition.AtKey),
                altArg = ArgOrNull(cmd, TestCommandCheatTeleportPosition.AltKey);
            string body, at;
            double alt;
            string reason = TestCommandCheatTeleportPosition.ParseArgs(bodyArg, atArg, altArg, out body, out at, out alt);
            string detail = "op=" + TestCommandCheatTeleportPosition.Op + " body=" + bodyArg + " at=" + atArg + " alt=" + altArg;
            Vessel active = FlightGlobals.ActiveVessel;
            CelestialBody world = null;
            Transform place = null;
            if (reason == null && active == null)
                reason = TestCommandCheatTeleport.NoActiveVesselReason;
            if (reason == null && FindBodyIndexForCheatTeleport(body, out world) < 0)
                reason = TestCommandCheatTeleport.BodyNotFoundReason;
            if (reason == null && (place = FindPlaceForCheatTeleport(world, at)) == null)
                reason = TestCommandCheatTeleport.PlaceNotFoundReason;
            if (reason != null)
            {
                RejectCheatTeleport(reason, detail);
                return;
            }

            double latitude, longitude, altitude;
            world.GetLatLonAlt(place.position, out latitude, out longitude, out altitude);
            double ground = world.pqsController.GetSurfaceHeight(world.GetRelSurfaceNVector(latitude, longitude)) - world.Radius;
            string vesselName = active.vesselName;
            // An inclination of 0 lays a rocket on its side: 90 stands it on its tail.
            FlightGlobals.fetch.SetVesselPosition(world.flightGlobalsIndex, latitude, longitude,
                TestCommandCheatTeleportPosition.StockAltitude(altitude, alt, LowestPart(active), ground), 90.0, 90.0, true,
                alt < TestCommandCheatTeleportPosition.EaseBelowMeters);
            double ut = Planetarium.GetUniversalTime();
            ParsekLog.Info(Tag, TestCommandCheatTeleportPosition.FormatLine(vesselName, body, at, alt, latitude, longitude, ut));
            SetExecResult("OK", TestCommandCheatTeleportPosition.BuildOkPayload(vesselName, body, at, alt, latitude, longitude, ut), null);
        }

        private static Transform FindPlaceForCheatTeleport(CelestialBody world, string at)
        {
            if (world.pqsController == null)
                return null;
            bool onPad = at == TestCommandCheatTeleportPosition.PadPlace;
            if (onPad || at == TestCommandCheatTeleportPosition.RunwayPlace)
            {
                PSystemSetup.SpaceCenterFacility facility = !world.isHomeWorld ? null
                    : PSystemSetup.Instance.SpaceCenterFacilityLaunchSites.Find(f => f.facilityName == (onPad ? "LaunchPad" : "Runway"));
                return facility == null || facility.spawnPoints == null || facility.spawnPoints.Length == 0 ? null
                    : facility.spawnPoints[0].GetSpawnPointTransform();
            }
            foreach (PQSSurfaceObject thing in world.pqsController.GetComponentsInChildren<PQSSurfaceObject>(true))
            {
                if (thing.gameObject.name == at)
                    return thing.transform;
            }
            return null;
        }

        /// <summary>How far the vessel's lowest point is below its own, standing on its tail.</summary>
        private static double LowestPart(Vessel craft)
        {
            Vector3 up = craft.ReferenceTransform.up, own = craft.GetWorldPos3D();
            float below = 0f;
            foreach (Part part in craft.parts)
            {
                foreach (Collider shape in part.FindModelComponents<Collider>())
                {
                    var mesh = shape as MeshCollider;
                    // Unity knows the closest point of these alone.
                    bool closed = mesh != null ? mesh.convex : shape is BoxCollider || shape is SphereCollider || shape is CapsuleCollider;
                    if (!shape.enabled || shape.isTrigger || !closed)
                        continue;
                    below = Math.Max(below, Vector3.Dot(own - shape.ClosestPoint(own - up * 100f), up));
                }
            }
            return below;
        }
    }
}
