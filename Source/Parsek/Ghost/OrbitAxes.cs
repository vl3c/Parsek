namespace Parsek
{
    /// <summary>
    /// The axes that go round with a vessel on its orbit: x away from the planet, z out of the orbit's plane (r x v),
    /// y the third, forward. A place given in them stays beside the vessel wherever on its orbit it is. The recorded
    /// place and the live one are both read in a right-handed frame (an orbit's own, before it is swapped into the
    /// scene's axes). Pure.
    /// </summary>
    internal static class OrbitAxes
    {
        internal static bool TryInto(Vector3d position, Vector3d velocity, Vector3d offset, out Vector3d along)
        {
            along = Vector3d.zero;
            if (!TryRead(position, velocity, out Vector3d x, out Vector3d y, out Vector3d z))
                return false;
            along = new Vector3d(Vector3d.Dot(offset, x), Vector3d.Dot(offset, y), Vector3d.Dot(offset, z));
            return true;
        }

        internal static bool TryOutOf(Vector3d position, Vector3d velocity, Vector3d along, out Vector3d offset)
        {
            offset = Vector3d.zero;
            if (!TryRead(position, velocity, out Vector3d x, out Vector3d y, out Vector3d z))
                return false;
            offset = x * along.x + y * along.y + z * along.z;
            return true;
        }

        private static bool TryRead(Vector3d position, Vector3d velocity, out Vector3d x, out Vector3d y, out Vector3d z)
        {
            x = position.normalized;
            z = Vector3d.Cross(position, velocity).normalized;
            y = Vector3d.Cross(z, x);
            return x.sqrMagnitude > 0.5 && z.sqrMagnitude > 0.5; // false for NaN too
        }
    }
}
