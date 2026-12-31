using System;

namespace Parsek
{
    /// <summary>
    /// A coasting ship is recorded on the orbit it had when its segment opened, and stock
    /// changes an on-rails orbit only at a sphere change (`OrbitDriver.UpdateOrbit` in mode
    /// UPDATE moves the ship along unchanged elements). A mod can still give it another one,
    /// with no event to hear, so both recorders compare the live orbit with the open segment's
    /// once per <see cref="CheckFrames"/> frames: the background recorder for the ships beside
    /// the player (todo UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT), the flight recorder for the
    /// flown one (todo FLOWN-SHIP-LOWERED-IN-WARP-REPLAYS-THE-OLD-ORBIT).
    /// </summary>
    internal static class MovedOrbit
    {
        internal const int CheckFrames = 30;

        /// <summary>How far the two orbits may put the ship apart, now or a quarter turn on,
        /// before the segment is cut: a mod that lowers an orbit little by little then writes one
        /// segment per step of this size, not one per look.</summary>
        internal const double ToleranceMeters = 100.0;

        /// <summary>
        /// Pure: true when <paramref name="live"/> is another orbit than <paramref name="recorded"/>.
        /// An untouched on-rails orbit has the same elements to the last bit. Otherwise the two
        /// places are compared, not the elements (a mod that rewrites a near-circular orbit turns
        /// its periapsis at will), now and a quarter turn on, which sees a changed speed too.
        /// </summary>
        internal static bool WasMoved(
            OrbitSegment recorded, OrbitSegment live, double gravParameter, double ut, out double missMeters)
        {
            missMeters = 0.0;
            if (!string.Equals(recorded.bodyName, live.bodyName, StringComparison.Ordinal))
            {
                missMeters = double.PositiveInfinity;
                return true;
            }
            if (recorded.semiMajorAxis == live.semiMajorAxis
                && recorded.eccentricity == live.eccentricity
                && recorded.inclination == live.inclination
                && recorded.longitudeOfAscendingNode == live.longitudeOfAscendingNode
                && recorded.argumentOfPeriapsis == live.argumentOfPeriapsis
                && recorded.meanAnomalyAtEpoch == live.meanAnomalyAtEpoch
                && recorded.epoch == live.epoch)
                return false;
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    recorded, gravParameter, out BallisticExtrapolator.TwoBodyOrbit before)
                || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    live, gravParameter, out BallisticExtrapolator.TwoBodyOrbit after))
                return false;
            double quarterTurn = 0.5 * Math.PI
                * Math.Sqrt(Math.Pow(Math.Abs(live.semiMajorAxis), 3.0) / gravParameter);
            missMeters = Math.Max(
                (before.GetPositionAtUT(ut) - after.GetPositionAtUT(ut)).magnitude,
                (before.GetPositionAtUT(ut + quarterTurn) - after.GetPositionAtUT(ut + quarterTurn)).magnitude);
            return missMeters > ToleranceMeters && !double.IsInfinity(missMeters);
        }

        /// <summary>
        /// Pure: true when a ship on <paramref name="orbit"/> is at <paramref name="ut"/> more than
        /// <see cref="ToleranceMeters"/> above or below <paramref name="ground"/>, or at another
        /// body. A ship that stands there has an orbit too, the one its place turning with the
        /// ground gives, and at that instant it is at the ground's height.
        /// </summary>
        internal static bool IsOffTheGround(
            OrbitSegment orbit, double gravParameter, double bodyRadius, SurfacePosition ground, double ut,
            out double heightMeters)
        {
            heightMeters = double.NaN;
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    orbit, gravParameter, out BallisticExtrapolator.TwoBodyOrbit path))
                return false;
            double height = path.GetPositionAtUT(ut).magnitude - bodyRadius;
            if (double.IsNaN(height) || double.IsInfinity(height))
                return false;
            heightMeters = height;
            return !string.Equals(orbit.bodyName, ground.body, StringComparison.Ordinal)
                || Math.Abs(height - ground.altitude) > ToleranceMeters;
        }
    }
}
