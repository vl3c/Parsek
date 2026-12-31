using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Where a ghost's root goes when the ship is shown turned another way than where its place was worked out
    /// (todo HULL-ASIDE-IN-MID-COAST). A ghost is placed by its root part, but a ship flies, and turns, about its
    /// centre of mass: turned about the root part the whole hull swings beside its path, by up to twice the distance
    /// between the two. So the centre of mass stays where the placement has it, and the root moves instead. Pure.
    /// </summary>
    internal static class GhostMassCentre
    {
        /// <summary>
        /// What to add to the root's place, in the world. <paramref name="centre"/> is the centre of mass in the root
        /// part's axes (zero when it is not known: then nothing moves), <paramref name="arm"/> the way from the placed
        /// root to it in the world, or null for a placement that puts the ship down turned as
        /// <paramref name="placed"/>; <paramref name="shown"/> is the attitude it is drawn with.
        /// </summary>
        internal static Vector3 Shift(Vector3 centre, Vector3? arm, Quaternion placed, Quaternion shown)
        {
            if (centre.x == 0f && centre.y == 0f && centre.z == 0f)
                return new Vector3(0f, 0f, 0f);
            if (!arm.HasValue && placed.x == shown.x && placed.y == shown.y && placed.z == shown.z && placed.w == shown.w)
                return new Vector3(0f, 0f, 0f);
            Vector3 from = arm ?? TrajectoryMath.PureRotateVector(placed, centre);
            Vector3 to = TrajectoryMath.PureRotateVector(shown, centre);
            var shift = new Vector3(from.x - to.x, from.y - to.y, from.z - to.z);
            float size = shift.x * shift.x + shift.y * shift.y + shift.z * shift.z;
            return float.IsNaN(size) || float.IsInfinity(size) ? new Vector3(0f, 0f, 0f) : shift;
        }
    }
}
