using System;

namespace Parsek
{
    /// <summary>
    /// A ship that stands on the ground (or floats) while time warp carries it on rails. Stock puts
    /// it back at the same latitude, longitude, altitude and surface rotation each step
    /// (<c>VesselPrecalculate</c>, KSP 1.12.5, decompiled), so every sample says the same thing.
    /// Its stay is recorded as two points, where it began and where it has come to; the second one
    /// is moved on instead of adding a third. At 1000x one physics step is 20 s of game time, so
    /// the sampler's largest gap would otherwise add a point at every step.
    /// </summary>
    internal static class StandingShip
    {
        /// <summary>A stay of a real ship repeats digit for digit; this only takes up rounding.</summary>
        internal const double SamePlaceMeters = 0.01;
        internal const float SameRotationComponent = 1e-4f;

        /// <summary>Pure: a surface situation on rails.</summary>
        internal static bool OnRails(bool packed, Vessel.Situations situation)
            => packed && (situation == Vessel.Situations.LANDED
                || situation == Vessel.Situations.SPLASHED
                || situation == Vessel.Situations.PRELAUNCH);

        /// <summary>
        /// Pure: <paramref name="next"/> may take the place of <paramref name="last"/>, the second
        /// point of a stay that began at <paramref name="first"/>. The place is compared with the
        /// first point, so a slow drift ends the stay. Flagged points (a dock, an EVA) stay where
        /// they are, and a change of the career's pools keeps its own time. Velocity is not compared:
        /// on rails it only says how fast the ground turns.
        /// </summary>
        internal static bool CanMoveOn(
            TrajectoryPoint first, TrajectoryPoint last, TrajectoryPoint next, double bodyRadius)
            => next.ut > last.ut
                && last.flags == 0 && next.flags == 0
                && SamePose(first, last, bodyRadius) && SamePose(first, next, bodyRadius)
                && SamePools(first, last) && SamePools(first, next);

        internal static bool SamePose(TrajectoryPoint a, TrajectoryPoint b, double bodyRadius)
        {
            if (!string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal)) return false;
            double metersPerDegree = Math.PI / 180.0 * (bodyRadius + Math.Max(0.0, a.altitude));
            double east = Math.IEEERemainder(b.longitude - a.longitude, 360.0)
                * Math.Cos(a.latitude * Math.PI / 180.0);
            return Math.Abs(b.latitude - a.latitude) * metersPerDegree <= SamePlaceMeters
                && Math.Abs(east) * metersPerDegree <= SamePlaceMeters
                && Math.Abs(b.altitude - a.altitude) <= SamePlaceMeters
                && Math.Abs(b.rotation.x - a.rotation.x) <= SameRotationComponent
                && Math.Abs(b.rotation.y - a.rotation.y) <= SameRotationComponent
                && Math.Abs(b.rotation.z - a.rotation.z) <= SameRotationComponent
                && Math.Abs(b.rotation.w - a.rotation.w) <= SameRotationComponent;
        }

        private static bool SamePools(TrajectoryPoint a, TrajectoryPoint b)
            => a.funds.Equals(b.funds) && a.science.Equals(b.science) && a.reputation.Equals(b.reputation);
    }
}
