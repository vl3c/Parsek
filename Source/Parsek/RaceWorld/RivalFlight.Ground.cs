using System;

namespace Parsek
{
    /// <summary>Where a rival's flight stood when it was over, for the ground of this PC (<see cref="RivalGroundLift"/>).</summary>
    internal sealed partial class RivalFlight
    {
        // The last sample is of the ship as it stood, whatever the header was rounded to; one farther off is of a ship
        // whose last stretch could not be placed.
        private const double SamePlaceMeters = 100.0;

        /// <summary>
        /// The last sample of a flight that ended on the ground, since when the ship stands there, and the altitude its
        /// stored terrain height goes with. Null, or why the height it was recorded over says nothing of that place.
        /// </summary>
        internal string TryGetGroundEnd(double bodyRadius, out TrajectoryPoint last, out double sinceUT, out double altitude)
        {
            last = default(TrajectoryPoint);
            sinceUT = altitude = double.NaN;
            if (points.Count == 0)
                return "no-points";
            last = points[points.Count - 1];
            altitude = last.altitude;
            if (TryGetEndPlace(out string endBody, out double endLatitude, out double endLongitude, out double endAltitude))
            {
                altitude = endAltitude;
                if (!string.Equals(endBody, last.bodyName, StringComparison.Ordinal)
                    || !(Apart(endLatitude, endLongitude, last, bodyRadius) <= SamePlaceMeters))
                    return "ends-elsewhere";
            }
            // A launch may come down over other ground than was flown to.
            if (copyOf != null && copyOf.points.Count > 0 && !IsAt(copyOf.points[copyOf.points.Count - 1], last, bodyRadius, SamePlaceMeters))
                return "lands-elsewhere";
            int i = points.Count - 1;
            while (i > 0 && Math.Abs(points[i - 1].altitude - last.altitude) < StandsWithinMeters && IsAt(points[i - 1], last, bodyRadius, StandsWithinMeters))
                i--;
            sinceUT = points[i].ut;
            return null;
        }

        private const double StandsWithinMeters = 0.5;

        private static bool IsAt(in TrajectoryPoint one, in TrajectoryPoint other, double radius, double within)
            => string.Equals(one.bodyName, other.bodyName, StringComparison.Ordinal) && Apart(one.latitude, one.longitude, other, radius) <= within;

        private static double Apart(double latitude, double longitude, in TrajectoryPoint point, double radius)
            => LaunchAreaGeometry.SurfaceDistanceMeters(latitude, longitude, point.latitude, point.longitude, radius);
    }
}
