namespace Parsek
{
    /// <summary>
    /// When a ghost low over the ground needs the camera drone although it is within the near watch's
    /// range (design-far-watch.md 8.4). Stock builds a body's ground round the active vessel and only
    /// while that vessel is low (decompiled 1.12.5 <c>PQSMod_CelestialBodyTransform.OnPreUpdate</c>:
    /// the sphere's target is <c>FlightGlobals.activeVessel</c> and the sphere is off above its
    /// deactivate altitude; <c>PQ.UpdateTargetRelativity</c> subdivides by the distance to that
    /// target). A near watch keeps the player's ship active, so a landed ghost 160 km from a ship in
    /// orbit stood on the smeared map picture of the planet. The drone beside the ghost brings the
    /// ground. Pure.
    /// </summary>
    internal static class FarWatchGroundView
    {
        /// <summary>A ghost lower than this over the ground needs the real ground in the picture.</summary>
        internal const double EnterHeightMeters = 10_000.0;
        /// <summary>A ghost the drone follows is handed back (by the distance rules) once it is higher than this.</summary>
        internal const double LeaveHeightMeters = 15_000.0;
        /// <summary>Within this of the ship the near watch is right: the ground there is the ship's own.</summary>
        internal const double EnterDistanceMeters = 40_000.0;
        /// <summary>The drone hands a low ghost back once it is this close to the ship
        /// (the closest of a pass, <c>FarWatchPass.MinPassDistanceMeters</c>).</summary>
        internal const double LeaveDistanceMeters = 30_000.0;
        /// <summary>A ghost slower than this over the ground counts as standing on it (the pass rule).</summary>
        internal const double StandingSpeed = 10.0;
        /// <summary>The closest a player's ship may come to a standing ghost and still only pass it: twice stock's
        /// load distance for a ship in orbit (<c>VesselRanges</c>: 2.25 km).</summary>
        internal const double MinStandingPassMeters = 5_000.0;

        /// <summary>The ghost's height over the ground or the sea below it.</summary>
        internal static double HeightOverGround(double altitude, double terrain, bool ocean)
        {
            return altitude - (ocean && terrain < 0.0 ? 0.0 : terrain);
        }

        /// <summary>Whether the near watch gives the ghost to the drone for the ground's sake.</summary>
        internal static bool Needs(bool onShipBody, double heightOverGround, double distanceToShip)
        {
            return onShipBody && heightOverGround < EnterHeightMeters
                && distanceToShip >= EnterDistanceMeters && distanceToShip < double.MaxValue;
        }

        /// <summary>Whether the far watch keeps a ghost that came within the hand-back distance.</summary>
        internal static bool Keeps(double heightOverGround, double distanceToShip)
        {
            return heightOverGround < LeaveHeightMeters && distanceToShip >= LeaveDistanceMeters;
        }

        /// <summary>Whether the ghost stands on the ground, so only the ship moves past it.</summary>
        internal static bool Stands(double heightOverGround, double surfaceSpeed)
        {
            return heightOverGround < LeaveHeightMeters && surfaceSpeed < StandingSpeed;
        }
    }
}
