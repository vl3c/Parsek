using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The space a spawn needs: the craft's bounds in its own axes, about the point its spawn
    /// position names, and the attitude it appears with (todo SPAWN-BOX-IGNORES-ROTATION).
    /// </summary>
    internal struct SpawnBox
    {
        public Bounds Local;

        /// <summary>World rotation of the craft's axes at the spawn; null when unknown, and the
        /// box is then the cube that holds the craft at any attitude.</summary>
        public Quaternion? WorldRotation;

        /// <summary>The craft part by part, for the check of its recorded place, about the same point as
        /// <see cref="Local"/>; null when not known.</summary>
        public StandingShape Shape;

        /// <summary>An orbit puts the craft into the world: <see cref="Shape"/> has its open parts open.</summary>
        public bool PlacedByOrbit;

        /// <summary>A craft placed by its orbit that is tested part by part, not as one box.</summary>
        public bool OrbitShapeKnown => PlacedByOrbit && Shape != null && WorldRotation.HasValue;

        public SpawnBox(Bounds local, Quaternion? worldRotation, StandingShape shape = null, bool placedByOrbit = false)
        {
            PlacedByOrbit = placedByOrbit;
            Shape = shape;
            Local = local;
            WorldRotation = worldRotation;
        }
    }

    /// <summary>
    /// Where a walked-back ship is put at one spot (<c>VesselSpawner.BuildWalkbackAltitudeRule</c>)
    /// and the heights that decided it: altitudes over the body's datum, NaN when not read.
    /// </summary>
    internal struct WalkbackSpot
    {
        internal const string PlacedRecorded = "at the recorded altitude";
        internal const string PlacedLifted = "lifted out of the ground";
        internal const string PlacedDown = "put down on the ground";
        internal const string PlacedSplashed = "by the splashed rule";
        internal const string PlacedSeated = "seated as a placed ground part";

        /// <summary>The altitude of the root part, tested and spawned.</summary>
        public double Altitude;
        public double RecordedAltitude;
        public double Ground;
        public string GroundSource;
        /// <summary>The bare PQS terrain, to tell a building or a missed ray from it.</summary>
        public double Terrain;
        public double LowestPartBelowRoot;
        public string Placed;

        public string Describe()
        {
            double lowestPart = Altitude - LowestPartBelowRoot;
            return string.Format(CultureInfo.InvariantCulture,
                "alt={0:F2} ground={1:F2} ({2}) rootAboveGround={3:F2} lowestPartAlt={4:F2} " +
                "lowestPartAboveGround={5:F2} recordedAlt={6:F2} terrain={7:F2} placed={8}",
                Altitude, Ground, GroundSource ?? "not read", Altitude - Ground, lowestPart,
                lowestPart - Ground, RecordedAltitude, Terrain, Placed);
        }

        /// <summary>The one line per walked-back spawn, with the ground at the CHOSEN spot.</summary>
        public void LogChosen(Recording rec, int index, string site, double lat, double lon)
        {
            ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                "Walkback spot chosen for #{0} ({1}) site={2} lat={3:F6} lon={4:F6}: {5}",
                index, rec != null ? rec.VesselName : "(null)", site, lat, lon, Describe()));
        }
    }

    // The oriented spawn box: built from a snapshot and an attitude, placed at a spawn point.
    internal static partial class SpawnCollisionDetector
    {
        /// <summary>
        /// The world attitude a spawn of <paramref name="vesselSnapshot"/> appears with, null when
        /// unknown. A stored rotation is surface-relative, so it is <paramref name="bodyRotation"/>
        /// * <paramref name="surfaceRelativeRotation"/> (the rotation the spawn writes over the
        /// snapshot's), or * the snapshot's own <c>rot</c> when the spawn writes none. Pure.
        /// </summary>
        internal static Quaternion? ResolveSpawnWorldRotation(
            ConfigNode vesselSnapshot, Quaternion? surfaceRelativeRotation, Quaternion? bodyRotation)
        {
            if (!surfaceRelativeRotation.HasValue && vesselSnapshot != null
                && GhostVisualBuilder.TryParseQuaternion(vesselSnapshot.GetValue("rot"), out Quaternion stored)
                && stored.x * stored.x + stored.y * stored.y + stored.z * stored.z + stored.w * stored.w > 1e-6f)
                surfaceRelativeRotation = TrajectoryMath.SanitizeQuaternion(stored);
            return surfaceRelativeRotation.HasValue && bodyRotation.HasValue
                ? (Quaternion?)TrajectoryMath.PureMultiply(bodyRotation.Value, surfaceRelativeRotation.Value)
                : null;
        }

        /// <summary>
        /// The spawn box of <paramref name="vesselSnapshot"/>, whose part positions are in the root
        /// part's axes. A landed or splashed craft is put down by its root part (stock
        /// ProtoVessel.Load); one placed by an orbit (<paramref name="placedByOrbit"/>) by its
        /// centre of mass (stock OrbitDriver.updateFromParameters), so its bounds are taken about
        /// that. Pure.
        /// </summary>
        internal static SpawnBox BuildSpawnBox(
            ConfigNode vesselSnapshot, Quaternion? worldRotation, bool placedByOrbit)
        {
            Bounds local = ComputeVesselBounds(vesselSnapshot);
            if (placedByOrbit)
                local.center -= ReadCentreOfMass(vesselSnapshot);
            return new SpawnBox(local, worldRotation,
                placedByOrbit ? ReadOrbitShape(vesselSnapshot) : ReadStandingShape(vesselSnapshot), placedByOrbit);
        }

        /// <summary>
        /// The world box a spawn occupies at <paramref name="spawnWorldPos"/>, with
        /// <paramref name="padding"/> on every side: the craft's bounds turned with the craft, or,
        /// when its attitude is unknown, the cube around the spawn point that holds it at any
        /// attitude. Pure.
        /// </summary>
        internal static void ResolveSpawnOverlapBox(
            Vector3d spawnWorldPos, SpawnBox spawnBox, float padding,
            out Vector3 worldCenter, out Vector3 halfExtents, out Quaternion worldRotation)
        {
            Vector3 center = spawnBox.Local.center;
            Vector3 extents = spawnBox.Local.extents;
            if (spawnBox.WorldRotation.HasValue)
            {
                worldRotation = spawnBox.WorldRotation.Value;
                worldCenter = (Vector3)spawnWorldPos + TrajectoryMath.PureRotateVector(worldRotation, center);
                halfExtents = extents + Vector3.one * padding;
                return;
            }
            double x = Math.Abs(center.x) + extents.x;
            double y = Math.Abs(center.y) + extents.y;
            double z = Math.Abs(center.z) + extents.z;
            worldRotation = Quaternion.identity;
            worldCenter = (Vector3)spawnWorldPos;
            halfExtents = Vector3.one * ((float)Math.Sqrt(x * x + y * y + z * z) + padding);
        }

        /// <summary>The part positions of a snapshot in the root part's axes; empty without one.</summary>
        internal static List<Vector3> ReadPartPositions(ConfigNode vesselSnapshot)
        {
            var positions = new List<Vector3>();
            if (vesselSnapshot == null)
                return positions;
            foreach (var part in ParsePartPositions(vesselSnapshot.GetNodes("PART"), vesselSnapshot))
                positions.Add(part.localPos);
            return positions;
        }

        /// <summary>
        /// How far the lowest part's position lies below the root part along <paramref name="up"/>
        /// at this attitude; 0 when the root is the lowest or the attitude is unknown. Pure.
        /// </summary>
        internal static double LowestPartBelowRoot(
            List<Vector3> partPositions, Quaternion? worldRotation, Vector3 up)
        {
            double lowest = 0.0;
            if (partPositions == null || !worldRotation.HasValue)
                return lowest;
            for (int i = 0; i < partPositions.Count; i++)
                lowest = Math.Max(lowest, -(double)Vector3.Dot(
                    TrajectoryMath.PureRotateVector(worldRotation.Value, partPositions[i]), up));
            return lowest;
        }
    }
}
