namespace Parsek
{
    /// <summary>
    /// A ship that begins to go round an orbit while it is still beside a station, off that orbit, and moves over to it from
    /// <see cref="FromUT"/> to <see cref="UntilUT"/>, slowly at first and at the end (<see cref="LoopCircling"/>).
    /// </summary>
    internal struct ShipAside
    {
        internal double FromUT, UntilUT;
        /// <summary>Where it is at first less its place on the orbit, in metres along the orbit's axes (<see cref="OrbitPointJoin.ToFrame"/>).</summary>
        internal Vector3d Offset;

        internal bool IsSame(in ShipAside other) => FromUT == other.FromUT && UntilUT == other.UntilUT && Offset == other.Offset;

        internal static bool IsSame(ShipAside? a, ShipAside? b) => a.HasValue == b.HasValue && (!a.HasValue || a.Value.IsSame(b.Value));
    }
}
