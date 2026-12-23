using System;

namespace Parsek
{
    /// <summary>The shape of a <see cref="LaunchArea"/>.</summary>
    internal enum LaunchAreaKind
    {
        /// <summary>A circle around one point (a launch pad, a runway threshold).</summary>
        Circle,

        /// <summary>A rectangle around a centre line, grown by a margin (a whole runway).</summary>
        Strip,
    }

    /// <summary>
    /// One launch area on a body's surface: positions in degrees, lengths in metres. Tested
    /// with <see cref="LaunchAreaGeometry.Contains"/>. The margin is the radius of a circle; for
    /// a strip it is how far the area reaches past the rectangle, so it must be positive for
    /// either shape to contain anything.
    /// </summary>
    internal readonly struct LaunchArea
    {
        internal readonly LaunchAreaKind Kind;

        /// <summary>Circle centre, or the start of a strip's centre line (degrees).</summary>
        internal readonly double Latitude;
        internal readonly double Longitude;

        /// <summary>End of a strip's centre line (degrees); unused for a circle.</summary>
        internal readonly double EndLatitude;
        internal readonly double EndLongitude;

        /// <summary>Half the width of a strip's rectangle; unused for a circle.</summary>
        internal readonly double HalfWidthMeters;

        /// <summary>Radius of a circle; reach beyond a strip's rectangle.</summary>
        internal readonly double MarginMeters;

        internal LaunchArea(
            LaunchAreaKind kind,
            double latitude, double longitude,
            double endLatitude, double endLongitude,
            double halfWidthMeters, double marginMeters)
        {
            Kind = kind;
            Latitude = latitude;
            Longitude = longitude;
            EndLatitude = endLatitude;
            EndLongitude = endLongitude;
            HalfWidthMeters = halfWidthMeters;
            MarginMeters = marginMeters;
        }

        internal static LaunchArea Circle(double latitude, double longitude, double radiusMeters)
            => new LaunchArea(LaunchAreaKind.Circle, latitude, longitude,
                latitude, longitude, 0.0, radiusMeters);

        internal static LaunchArea Strip(double startLatitude, double startLongitude,
            double endLatitude, double endLongitude, double halfWidthMeters, double marginMeters)
            => new LaunchArea(LaunchAreaKind.Strip, startLatitude, startLongitude,
                endLatitude, endLongitude, halfWidthMeters, marginMeters);
    }

    /// <summary>
    /// The one launch-area shape test: pure, silent, flat-earth (valid for areas much smaller
    /// than the body). Longitude differences are wrapped, because recorded longitudes are not
    /// always in [-180, 180]: a point over the pad stored wound by a full turn must still read
    /// as over the pad.
    /// </summary>
    internal static class LaunchAreaGeometry
    {
        /// <summary>
        /// <paramref name="lon1"/> - <paramref name="lon2"/> brought into (-180, 180]. A
        /// difference already in that range is returned unchanged, bit for bit; only a wound
        /// difference (a stored longitude such as -434.5, which is -74.5) moves. NaN or
        /// infinity gives NaN.
        /// </summary>
        internal static double WrappedDeltaLongitudeDegrees(double lon1, double lon2)
        {
            double delta = lon1 - lon2;
            if (delta > -180.0 && delta <= 180.0)
                return delta;
            if (double.IsNaN(delta) || double.IsInfinity(delta))
                return double.NaN;
            double wrapped = delta % 360.0;
            if (wrapped > 180.0)
                wrapped -= 360.0;
            else if (wrapped <= -180.0)
                wrapped += 360.0;
            return wrapped;
        }

        /// <summary>
        /// Flat-earth surface distance in metres with the longitude difference wrapped. The
        /// same arithmetic in the same order as <c>SpawnCollisionDetector.SurfaceDistance</c>,
        /// so the two are bit-identical whenever the longitudes differ by at most 180 degrees.
        /// </summary>
        internal static double SurfaceDistanceMeters(
            double lat1, double lon1, double lat2, double lon2, double bodyRadius)
        {
            double dLat = (lat1 - lat2) * Math.PI / 180.0;
            double dLon = WrappedDeltaLongitudeDegrees(lon1, lon2) * Math.PI / 180.0;
            double avgLat = (lat1 + lat2) * 0.5 * Math.PI / 180.0;
            double dx = dLon * Math.Cos(avgLat) * bodyRadius;
            double dy = dLat * bodyRadius;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>
        /// Whether a point lies in the area; the edge itself is outside. A NaN position or
        /// radius, a body radius that is not positive, and a strip with no length (it has no
        /// direction) give false.
        /// </summary>
        internal static bool Contains(
            in LaunchArea area, double latitude, double longitude, double bodyRadius)
        {
            if (double.IsNaN(latitude) || double.IsNaN(longitude)
                || double.IsNaN(bodyRadius) || bodyRadius <= 0.0)
                return false;

            if (area.Kind == LaunchAreaKind.Circle)
                return SurfaceDistanceMeters(
                    latitude, longitude, area.Latitude, area.Longitude, bodyRadius) < area.MarginMeters;

            // East-north metres about the strip's start.
            double metersPerDegree = bodyRadius * Math.PI / 180.0;
            double eastPerDegree = metersPerDegree * Math.Cos(area.Latitude * Math.PI / 180.0);
            double endEast = WrappedDeltaLongitudeDegrees(area.EndLongitude, area.Longitude) * eastPerDegree;
            double endNorth = (area.EndLatitude - area.Latitude) * metersPerDegree;
            double length = Math.Sqrt(endEast * endEast + endNorth * endNorth);
            if (!(length > 0.0))
                return false;
            double east = WrappedDeltaLongitudeDegrees(longitude, area.Longitude) * eastPerDegree;
            double north = (latitude - area.Latitude) * metersPerDegree;

            double along = (east * endEast + north * endNorth) / length;
            double across = (east * endNorth - north * endEast) / length;
            double pastEnds = Math.Max(0.0, Math.Max(-along, along - length));
            double pastSides = Math.Max(0.0, Math.Abs(across) - area.HalfWidthMeters);
            return Math.Sqrt(pastEnds * pastEnds + pastSides * pastSides) < area.MarginMeters;
        }
    }
}
