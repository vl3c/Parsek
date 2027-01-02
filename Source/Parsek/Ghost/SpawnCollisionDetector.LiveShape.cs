using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // The shape of a loaded ship, beside which another one is about to become real.
    internal static partial class SpawnCollisionDetector
    {
        /// <summary>
        /// A loaded ship's shape now, about its centre of mass and in its own axes: each part's drag cubes
        /// in the state it is in (<see cref="ShownCubes(List{PartCube})"/>) and the box of each of its
        /// colliders, which are what the spawn check tests (<see cref="CheckOverlapAgainstLoadedVessels"/>):
        /// a place clear of this shape is clear there. A rock has only its colliders. Null without parts.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static StandingShape ReadLiveShape(Vessel vessel)
        {
            if (vessel == null || !vessel.loaded || vessel.parts == null || vessel.transform == null)
                return null;
            var shape = new StandingShape();
            Quaternion toShip = Quaternion.Inverse(vessel.transform.rotation);
            Vector3d centreOfMass = vessel.CoMD;
            int bare = 0;
            for (int i = 0; i < vessel.parts.Count; i++)
            {
                Part part = vessel.parts[i];
                if (part == null)
                    continue;
                int before = shape.Boxes.Count;
                GhostPlaybackLogic.GhostSplashBox cube = BoxOfCubes(ShownCubes(ReadCubes(part.DragCubes)));
                if (cube.found)
                    AddLiveBox(shape, toShip, centreOfMass, part.transform.position + part.transform.rotation * cube.center,
                        cube.size * 0.5f, part.transform.rotation);
                Collider[] colliders = part.GetComponentsInChildren<Collider>();
                for (int c = 0; colliders != null && c < colliders.Length; c++)
                {
                    Collider collider = colliders[c];
                    if (collider == null || !collider.enabled || collider.isTrigger
                        || (PartOverlapLayerMask & (1 << collider.gameObject.layer)) == 0
                        || PartOf(collider) != part)
                        continue;
                    ReadColliderBox(collider, out Vector3 center, out Vector3 half, out Quaternion rotation);
                    AddLiveBox(shape, toShip, centreOfMass, center, half, rotation);
                }
                if (shape.Boxes.Count == before)
                {
                    bare++;
                    AddLiveBox(shape, toShip, centreOfMass, part.transform.position,
                        Vector3.one * DefaultPartHalfExtent, part.transform.rotation);
                }
            }
            ParsekLog.VerboseRateLimited(Tag, "live-shape|" + vessel.persistentId.ToString(IC),
                $"ReadLiveShape: pid={vessel.persistentId.ToString(IC)} {vessel.parts.Count.ToString(IC)} parts, " +
                $"{shape.Boxes.Count.ToString(IC)} boxes, {bare.ToString(IC)} parts of the default size, " +
                $"reach={shape.Reach.ToString("F1", IC)}m");
            return shape.Boxes.Count > 0 ? shape : null;
        }

        private static void AddLiveBox(
            StandingShape shape, Quaternion toShip, Vector3d centreOfMass,
            Vector3 worldCenter, Vector3 half, Quaternion worldRotation)
        {
            var box = new ShapeBox
            {
                Center = toShip * (Vector3)((Vector3d)worldCenter - centreOfMass),
                HalfExtents = half,
                Rotation = toShip * worldRotation,
            };
            shape.Boxes.Add(box);
            shape.Reach = Math.Max(shape.Reach, box.Center.magnitude + half.magnitude);
        }

        private static void ReadColliderBox(
            Collider collider, out Vector3 center, out Vector3 half, out Quaternion rotation)
        {
            Transform at = collider.transform;
            Vector3 localCenter, localHalf;
            if (collider is BoxCollider box)
            {
                localCenter = box.center;
                localHalf = box.size * 0.5f;
            }
            else if (collider is MeshCollider mesh && mesh.sharedMesh != null)
            {
                localCenter = mesh.sharedMesh.bounds.center;
                localHalf = mesh.sharedMesh.bounds.extents;
            }
            else
            {
                // A sphere, a capsule or a wheel: the box Unity keeps around it in the world's axes.
                center = collider.bounds.center;
                half = collider.bounds.extents;
                rotation = Quaternion.identity;
                return;
            }
            Vector3 scale = at.lossyScale;
            center = at.TransformPoint(localCenter);
            half = new Vector3(
                Math.Abs(localHalf.x * scale.x), Math.Abs(localHalf.y * scale.y), Math.Abs(localHalf.z * scale.z));
            rotation = at.rotation;
        }
    }
}
