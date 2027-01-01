namespace Parsek
{
    /// <summary>
    /// The moment a hold puts a waiting ship back into the world although no recording of the ship ends there:
    /// after the last hit another flight does to it, or the last pickup of a kerbal out of it
    /// (<c>RewindVesselHold.ReleaseUT</c>). Real Spawn Control warps to it as to a recording's end
    /// (flight recorder design 14.6).
    /// </summary>
    internal sealed class HeldShipRelease
    {
        internal uint Pid;
        internal double UT;
        /// <summary>The copy's orbit, on which the ship comes back; null on the ground.</summary>
        internal OrbitSegment? Orbit;
    }
}
