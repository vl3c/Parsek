using System;
using System.Collections.Generic;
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

        public SpawnBox(Bounds local, Quaternion? worldRotation)
        {
            Local = local;
            WorldRotation = worldRotation;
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
            if (placedByOrbit && vesselSnapshot != null
                && GhostVisualBuilder.TryParseVector3(vesselSnapshot.GetValue("CoM"), out Vector3 centreOfMass)
                && !float.IsNaN(centreOfMass.sqrMagnitude) && !float.IsInfinity(centreOfMass.sqrMagnitude))
                local.center -= centreOfMass;
            return new SpawnBox(local, worldRotation);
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
