using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>A ship that is not loaded, where it is at the moment of a spawn.</summary>
    internal struct UnloadedShip
    {
        /// <summary>Its centre of mass, or its root part when it stands.</summary>
        public Vector3d Centre;
        /// <summary>A ball about <see cref="Centre"/> that holds it.</summary>
        public double Radius;
        /// <summary>Its parts about <see cref="Centre"/> in the world axes of now; null when they or its
        /// attitude are not known, and the ball is then all that is known of it.</summary>
        public List<ShapeBox> Boxes;
        public string Name;
        public uint Pid;
        public string LaunchGuid;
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
        /// (by its colliders) or not (by its saved parts, <see cref="GatherUnloadedShips"/>)? Wreckage and kerbals count, except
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
            double radius = ReachOf(spawnBox);
            notLoaded = notLoaded ?? GatherUnloadedShips(
                spawnPos, radius, ut, body, exemptVesselPid, spawningRecording);
            if (!TryHitUnloadedShip(notLoaded, spawnPos, radius, padding, out UnloadedShip hit, out double distance,
                    BoxesAbout(spawnBox)))
                return loaded;
            ParsekLog.VerboseRateLimited(Tag, "overlap-unloaded-" + hit.Pid.ToString(IC),
                $"Spawn overlaps with {hit.Name} (pid={hit.Pid.ToString(IC)}, not loaded) at {distance.ToString("F1", IC)}m, " +
                (hit.Boxes != null && spawnBox.WorldRotation.HasValue ? "part by part" : "by its size alone") +
                $", padding={padding.ToString("F1", IC)}m");
            return (true, (float)distance, hit.Name, (Vessel)null);
        }

        /// <summary>No point of the ship lies farther than this from the point it is put at. Pure.</summary>
        internal static double ReachOf(SpawnBox spawnBox)
            => Math.Max(OrbitSpawnClearance.ResolveBoundsRadius(spawnBox.Local),
                spawnBox.OrbitShapeKnown ? spawnBox.Shape.Reach : 0.0);

        /// <summary>
        /// The ship about the point it is put at, in the world axes: a box per part where the loaded ships
        /// are met part by part too, else the one box around it; null when its attitude is not known. Pure.
        /// </summary>
        internal static List<ShapeBox> BoxesAbout(SpawnBox spawnBox)
        {
            if (spawnBox.OrbitShapeKnown)
                return PlaceBoxes(spawnBox.Shape, spawnBox.WorldRotation.Value);
            return spawnBox.WorldRotation.HasValue
                ? new List<ShapeBox>
                {
                    PlaceBox(new ShapeBox
                    {
                        Center = spawnBox.Local.center,
                        HalfExtents = spawnBox.Local.extents,
                        Rotation = Quaternion.identity,
                    }, spawnBox.WorldRotation.Value, Vector3.zero),
                }
                : null;
        }

        private static List<ShapeBox> PlaceBoxes(StandingShape shape, Quaternion attitude)
        {
            var placed = new List<ShapeBox>(shape.Boxes.Count);
            for (int i = 0; i < shape.Boxes.Count; i++)
                placed.Add(PlaceBox(shape.Boxes[i], attitude, Vector3.zero));
            return placed;
        }

        /// <summary>The nearest of <paramref name="ships"/> that a ship at <paramref name="at"/> comes closer to
        /// than <paramref name="padding"/>: part against part where the parts of both are known
        /// (<paramref name="own"/>, <see cref="BoxesAbout"/>), else the ball of <paramref name="radius"/> against
        /// the other's. Pure.</summary>
        internal static bool TryHitUnloadedShip(
            List<UnloadedShip> ships, Vector3d at, double radius, double padding, out UnloadedShip hit, out double distance,
            List<ShapeBox> own = null)
        {
            hit = default;
            distance = double.MaxValue;
            for (int i = 0; ships != null && i < ships.Count; i++)
            {
                double apart = (at - ships[i].Centre).magnitude;
                if (apart >= radius + ships[i].Radius + padding || apart >= distance
                    || (own != null && ships[i].Boxes != null
                        && !AnyBoxesMeet(own, ships[i].Boxes, ships[i].Centre - at, (float)padding)))
                    continue;
                distance = apart;
                hit = ships[i];
            }
            return distance < double.MaxValue;
        }

        private static bool AnyBoxesMeet(List<ShapeBox> own, List<ShapeBox> other, Vector3d offset, float margin)
        {
            var shift = new Vector3((float)offset.x, (float)offset.y, (float)offset.z);
            for (int j = 0; j < other.Count; j++)
            {
                ShapeBox there = other[j];
                there.Center += shift;
                for (int i = 0; i < own.Count; i++)
                    if (BoxesMeet(own[i], there, margin))
                        return true;
            }
            return false;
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
                bool stands = v.LandedOrSplashed || v.orbit == null;
                // In orbit nothing turns a ship that is not loaded: stock reads its saved attitude once, at the
                // load, and afterwards keeps srfRelRotation in step with the transform (Vessel.UpdatePosVel).
                AddUnloadedShip(ships, around, range,
                    stands ? body.GetWorldSurfacePosition(v.latitude, v.longitude, v.altitude) : v.orbit.getPositionAtUT(ut),
                    stands ? body.bodyTransform.rotation * v.srfRelRotation : v.transform.rotation, stands,
                    v.protoVessel, v.vesselType, v.persistentId, v.id.ToString("N", IC), exemptVesselPid, spawning);
            }
            List<ProtoVessel> saved = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (saved == null || VesselSpawner.LiveVesselsAreAll(HighLogic.LoadedSceneIsFlight, live?.Count ?? 0))
                return;
            for (int i = 0; i < saved.Count; i++)
                if (saved[i] != null && (saved[i].vesselRef == null
                        || (!saved[i].vesselRef.loaded && live?.Contains(saved[i].vesselRef) != true)))
                    AddSavedShip(ships, around, range, ut, body, saved[i], exemptVesselPid, spawning);
        }

        /// <summary>
        /// The ships of a saved world around a place, when no vessel of it is live yet (the load of a rewind).
        /// Throws where KSP cannot be read: the caller decides what "not known" means.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<UnloadedShip> GatherSavedShips(
            List<ProtoVessel> saved, Vector3d around, double rangeMeters, double ut, CelestialBody body)
        {
            var ships = new List<UnloadedShip>();
            for (int i = 0; saved != null && i < saved.Count; i++)
                if (saved[i] != null)
                    AddSavedShip(ships, around, rangeMeters + UnloadedShipReachMeters, ut, body, saved[i], 0u, null);
            return ships;
        }

        private static void AddSavedShip(
            List<UnloadedShip> ships, Vector3d around, double range, double ut, CelestialBody body, ProtoVessel pv,
            uint exemptVesselPid, Recording spawning)
        {
            bool stands = pv.landed || pv.splashed;
            Vector3d centre;
            if (stands)
            {
                if (!VesselSpawner.ProtoVesselIsOnSameBodySurface(pv, body)) return;
                centre = body.GetWorldSurfacePosition(pv.latitude, pv.longitude, pv.altitude);
            }
            else
            {
                Orbit orbit = pv.orbitSnapShot?.Load();
                if (orbit == null || orbit.referenceBody != body) return;
                centre = orbit.getPositionAtUT(ut);
            }
            // Stock gives it this attitude when it loads it (ProtoVessel.Load).
            AddUnloadedShip(ships, around, range, centre, body.bodyTransform.rotation * pv.rotation, stands, pv,
                pv.vesselType, pv.persistentId, VesselLaunchIdentity.ReadLaunchGuid(pv), exemptVesselPid, spawning);
        }

        private static void AddUnloadedShip(
            List<UnloadedShip> ships, Vector3d around, double range, Vector3d centre, Quaternion attitude,
            bool stands, ProtoVessel pv, VesselType type, uint pid, string launchGuid, uint exemptVesselPid, Recording spawning)
        {
            if (!((centre - around).magnitude < range) || ChainTipStaleVessel.IsLeaving(pid)) return;
            bool exempt = exemptVesselPid != 0 && pid == exemptVesselPid
                    && !VesselSpawner.IsRelaunchOfParentShip(spawning, pid, launchGuid)
                || VesselSpawner.IsKerbalsOwnShip(spawning, pid, launchGuid);
            if (!IsUnloadedObstacle(type, GhostMapPresence.IsGhostOrDroneVessel(pid), exempt,
                    CoexistingTreeSiblingSpawn.IsOfOwnFlight(spawning, pid, launchGuid)))
                return;
            ConfigNode layout = VesselSpawner.BuildPartLayoutNode(pv);
            layout.AddValue("CoM", string.Format(IC, "{0:R},{1:R},{2:R}", pv.CoM.x, pv.CoM.y, pv.CoM.z));
            ships.Add(MeasureUnloadedShip(layout, stands, centre, attitude,
                Recording.ResolveLocalizedName(pv.vesselName), pid, launchGuid));
        }

        /// <summary>
        /// One ship that is not loaded as its saved parts give it: about its centre of mass where an orbit
        /// carries it, about its root part where it stands. <paramref name="cubesOf"/>: for tests. Pure.
        /// </summary>
        internal static UnloadedShip MeasureUnloadedShip(
            ConfigNode layout, bool stands, Vector3d centre, Quaternion attitude, string name, uint pid,
            string launchGuid, Func<string, List<PartCube>> cubesOf = null)
        {
            StandingShape shape = stands ? ReadStandingShape(layout) : ReadOrbitShape(layout, cubesOf);
            float size = attitude.x * attitude.x + attitude.y * attitude.y + attitude.z * attitude.z + attitude.w * attitude.w;
            return new UnloadedShip
            {
                Centre = centre,
                Radius = shape != null ? shape.Reach : UnknownShipRadiusMeters,
                Boxes = shape != null && size > 1e-6f && !float.IsInfinity(size)
                    ? PlaceBoxes(shape, TrajectoryMath.SanitizeQuaternion(attitude)) : null,
                Name = name,
                Pid = pid,
                LaunchGuid = launchGuid,
            };
        }
    }
}
