using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>A ship that is not loaded, where it is at the moment of a spawn: a ball that holds it.</summary>
    internal struct UnloadedShip
    {
        public Vector3d Centre;
        public double Radius;
        public string Name;
    }

    // In orbit and in the air a ship that is not loaded has no colliders to meet (everything in the
    // Tracking Station and at the Space Center, everything far from the player in flight), so it is asked
    // for by its orbit at the spawn UT and its saved parts (owner ruling 2027-01-02).
    internal static partial class SpawnCollisionDetector
    {
        /// <summary>A ship whose centre is farther off than this plus the spawn's own size is not measured.</summary>
        private const double UnloadedShipReachMeters = 1000.0;

        /// <summary>A ship whose parts cannot be read is taken to be this big.</summary>
        internal const double UnknownShipRadiusMeters = 25.0;

        /// <summary>
        /// Does a ship put in orbit or in the air at <paramref name="spawnPos"/> meet any real one, loaded
        /// (by its colliders) or not (<see cref="GatherUnloadedShips"/>)? Wreckage and kerbals count, except
        /// the pieces and kerbals of the ship's own flight: those were beside it when it was recorded.
        /// <paramref name="notLoaded"/> null: gathered here.
        /// </summary>
        internal static (bool overlap, float closestDistance, string blockerName, Vessel blockerVessel) CheckOverlapOffTheGround(
            Vector3d spawnPos, SpawnBox spawnBox, float padding, uint exemptVesselPid,
            Recording spawningRecording, string site, CelestialBody body, double ut,
            List<UnloadedShip> notLoaded = null, Part ignorePart = null)
        {
            var loaded = CheckOverlapAgainstLoadedVessels(spawnPos, spawnBox, padding, exemptVesselPid,
                spawningRecording: spawningRecording, site: site, ignorePart: ignorePart,
                byOwnShape: spawnBox.OrbitShapeKnown, offTheGround: true);
            if (loaded.overlap)
                return loaded;
            double radius = OrbitSpawnClearance.ResolveBoundsRadius(spawnBox.Local);
            notLoaded = notLoaded ?? GatherUnloadedShips(
                spawnPos, radius, ut, body, exemptVesselPid, spawningRecording);
            return TryHitUnloadedShip(notLoaded, spawnPos, radius, padding, out UnloadedShip hit, out double distance)
                ? (true, (float)distance, hit.Name, (Vessel)null)
                : loaded;
        }

        /// <summary>The nearest of <paramref name="ships"/> a ball of <paramref name="radius"/> plus
        /// <paramref name="padding"/> at <paramref name="at"/> meets. Pure.</summary>
        internal static bool TryHitUnloadedShip(
            List<UnloadedShip> ships, Vector3d at, double radius, double padding, out UnloadedShip hit, out double distance)
        {
            hit = default;
            distance = double.MaxValue;
            for (int i = 0; ships != null && i < ships.Count; i++)
            {
                double apart = (at - ships[i].Centre).magnitude;
                if (apart >= radius + ships[i].Radius + padding || apart >= distance)
                    continue;
                distance = apart;
                hit = ships[i];
            }
            return distance < double.MaxValue;
        }

        /// <summary>
        /// Is a vessel that is not loaded an obstacle for a spawn off the ground? A flag and a rock are not
        /// (a rock is pushed away from, <see cref="TryFindRockBlocker"/>), nor is the kerbal's own ship, nor
        /// wreckage and kerbals of the ship's own flight. Pure.
        /// </summary>
        internal static bool IsUnloadedObstacle(
            VesselType type, bool isGhost, bool isExemptShip, bool isOfOwnFlight)
            => !isGhost && !isExemptShip && !ShouldSkipVesselType(type, surfaceReturn: true)
                && !(isOfOwnFlight && ShouldSkipVesselType(type));

        /// <summary>
        /// The ships that are not loaded around <paramref name="around"/> at <paramref name="ut"/>, in the
        /// same sphere of influence. An unknown body gives an empty list: the caller has asked for it.
        /// </summary>
        internal static List<UnloadedShip> GatherUnloadedShips(
            Vector3d around, double rangeMeters, double ut, CelestialBody body, uint exemptVesselPid, Recording spawning)
        {
            var ships = new List<UnloadedShip>();
            if (body == null)
                return ships;
            try
            {
                ReadUnloadedShips(ships, around, rangeMeters + UnloadedShipReachMeters, ut, body, exemptVesselPid, spawning);
            }
            catch (Exception ex) when (VesselSpawner.IsHeadlessKspAccessFailure(ex))
            {
                ParsekLog.Verbose(Tag, $"GatherUnloadedShips: KSP unavailable, {ships.Count} so far");
            }
            return ships;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadUnloadedShips(
            List<UnloadedShip> ships, Vector3d around, double range, double ut, CelestialBody body,
            uint exemptVesselPid, Recording spawning)
        {
            List<Vessel> live = FlightGlobals.Vessels;
            for (int i = 0; live != null && i < live.Count; i++)
            {
                Vessel v = live[i];
                if (v == null || v.loaded || v.mainBody != body || v.protoVessel == null) continue;
                Vector3d centre = v.LandedOrSplashed || v.orbit == null
                    ? body.GetWorldSurfacePosition(v.latitude, v.longitude, v.altitude)
                    : v.orbit.getPositionAtUT(ut);
                AddUnloadedShip(ships, around, range, centre, v.protoVessel, v.vesselType, v.persistentId,
                    v.id.ToString("N", IC), exemptVesselPid, spawning);
            }
            List<ProtoVessel> saved = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (saved == null || VesselSpawner.LiveVesselsAreAll(HighLogic.LoadedSceneIsFlight, live?.Count ?? 0))
                return;
            for (int i = 0; i < saved.Count; i++)
            {
                ProtoVessel pv = saved[i];
                if (pv == null || (pv.vesselRef != null && (pv.vesselRef.loaded || live?.Contains(pv.vesselRef) == true)))
                    continue;
                Vector3d centre;
                if (pv.landed || pv.splashed)
                {
                    if (!VesselSpawner.ProtoVesselIsOnSameBodySurface(pv, body)) continue;
                    centre = body.GetWorldSurfacePosition(pv.latitude, pv.longitude, pv.altitude);
                }
                else
                {
                    Orbit orbit = pv.orbitSnapShot?.Load();
                    if (orbit == null || orbit.referenceBody != body) continue;
                    centre = orbit.getPositionAtUT(ut);
                }
                AddUnloadedShip(ships, around, range, centre, pv, pv.vesselType, pv.persistentId,
                    VesselLaunchIdentity.ReadLaunchGuid(pv), exemptVesselPid, spawning);
            }
        }

        private static void AddUnloadedShip(
            List<UnloadedShip> ships, Vector3d around, double range, Vector3d centre, ProtoVessel pv,
            VesselType type, uint pid, string launchGuid, uint exemptVesselPid, Recording spawning)
        {
            if (!((centre - around).magnitude < range)) return;
            bool exempt = exemptVesselPid != 0 && pid == exemptVesselPid
                    && !VesselSpawner.IsRelaunchOfParentShip(spawning, pid, launchGuid)
                || VesselSpawner.IsKerbalsOwnShip(spawning, pid, launchGuid);
            if (!IsUnloadedObstacle(type, GhostMapPresence.IsGhostOrDroneVessel(pid), exempt,
                    CoexistingTreeSiblingSpawn.IsOfOwnFlight(spawning, pid, launchGuid)))
                return;
            StandingShape shape = ReadStandingShape(VesselSpawner.BuildPartLayoutNode(pv));
            ships.Add(new UnloadedShip
            {
                Centre = centre,
                // The orbit runs through the centre of mass, the parts are measured from the root part.
                Radius = shape != null ? shape.Reach + pv.CoM.magnitude : UnknownShipRadiusMeters,
                Name = Recording.ResolveLocalizedName(pv.vesselName),
            });
        }
    }
}
