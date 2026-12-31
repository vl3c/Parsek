using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The point inside a drawn ghost that stands for the whole ship: the middle of the parts it
    /// shows, kept on a part. The target marker sits there
    /// (<see cref="GhostMapPresence.PutMapVesselOnHull"/>). The ghost's own root is a part at some
    /// end of the ship, so it is the wrong point to show or to measure a distance to.
    /// </summary>
    internal static class GhostHullCentre
    {
        /// <summary>
        /// The middle of an L-shaped or ring-shaped ship can lie in empty space. Farther than this
        /// from every part's origin, the nearest part is taken instead.
        /// </summary>
        internal const float OnPartMeters = 2.5f;

        /// <summary>PURE: the middle when a part is there, else the part nearest to it.</summary>
        internal static Vector3 Choose(Vector3 middle, Vector3 nearestPart)
        {
            float dx = nearestPart.x - middle.x, dy = nearestPart.y - middle.y, dz = nearestPart.z - middle.z;
            return dx * dx + dy * dy + dz * dz <= OnPartMeters * OnPartMeters ? middle : nearestPart;
        }

        /// <summary>
        /// Reads the parts a ghost shows now. Returns how many there are; with none, both points are
        /// the ghost's root. Walks every part and reads its name, so callers keep the answer.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int Measure(Transform ghost, out Vector3 middle, out Vector3 centre)
        {
            middle = centre = Vector3.zero;
            Transform parts = GhostVisualBuilder.GetGhostPartContainer(ghost);
            if (parts == null)
                return 0;
            int count = 0;
            Vector3 min = Vector3.zero, max = Vector3.zero;
            for (int i = 0; i < parts.childCount; i++)
            {
                if (!TryReadPart(ghost, parts.GetChild(i), out Vector3 pos))
                    continue;
                if (count == 0) { min = max = pos; }
                else { min = Vector3.Min(min, pos); max = Vector3.Max(max, pos); }
                count++;
            }
            if (count == 0)
                return 0;

            middle = (min + max) * 0.5f;
            Vector3 nearest = middle;
            float nearestSqr = float.PositiveInfinity;
            for (int i = 0; i < parts.childCount; i++)
            {
                if (!TryReadPart(ghost, parts.GetChild(i), out Vector3 pos))
                    continue;
                float sqr = (pos - middle).sqrMagnitude;
                if (sqr < nearestSqr)
                {
                    nearestSqr = sqr;
                    nearest = pos;
                }
            }
            centre = Choose(middle, nearest);
            return count;
        }

        /// <summary>The hull's centre of a playback ghost, in the world. False without a ghost.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryRead(GhostPlaybackState state, out Vector3 world)
        {
            world = Vector3.zero;
            if (state == null || state.ghost == null)
                return false;
            if (!state.hullCentre.HasValue)
                return TryRead(state.ghost, out world);
            world = state.ghost.transform.TransformPoint(state.hullCentre.Value);
            return true;
        }

        /// <summary>
        /// The same for a ghost that is drawn without a playback state and never loses a part (the
        /// stand-in of a ship held for a later flight). Measured once per ghost object.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryRead(GameObject ghost, out Vector3 world)
        {
            world = Vector3.zero;
            if (ghost == null)
                return false;
            GhostHullCentreMark mark = ghost.GetComponent<GhostHullCentreMark>();
            if (mark == null)
            {
                mark = ghost.AddComponent<GhostHullCentreMark>();
                Measure(ghost.transform, out _, out mark.Local);
            }
            world = ghost.transform.TransformPoint(mark.Local);
            return true;
        }

        private static bool TryReadPart(Transform ghost, Transform child, out Vector3 pos)
        {
            pos = Vector3.zero;
            if (!child.gameObject.activeSelf || !child.name.StartsWith("ghost_part_", StringComparison.Ordinal))
                return false;
            pos = ghost.InverseTransformPoint(child.position);
            return true;
        }
    }

    /// <summary>Keeps the measured hull centre on a ghost object that has no playback state.</summary>
    internal sealed class GhostHullCentreMark : MonoBehaviour
    {
        internal Vector3 Local;
    }
}
