using System;

namespace Parsek
{
    /// <summary>Where a ship was over the ground of a world, at a date.</summary>
    internal struct FlightPlace
    {
        internal double UT;
        internal double Latitude;
        internal double Longitude;
        /// <summary>Above sea level, or the world's zero height.</summary>
        internal double Altitude;

        /// <summary>The angle between two places as the middle of the world sees it, in degrees.</summary>
        internal static double DegreesBetween(FlightPlace a, FlightPlace b)
        {
            const double toRadians = Math.PI / 180.0;
            double north = Math.Sin((b.Latitude - a.Latitude) * toRadians / 2);
            double east = Math.Sin((b.Longitude - a.Longitude) * toRadians / 2);
            double h = north * north + Math.Cos(a.Latitude * toRadians) * Math.Cos(b.Latitude * toRadians) * east * east;
            return 2 * Math.Asin(Math.Min(1, Math.Sqrt(h))) / toRadians;
        }

        /// <summary>The way over the ground between them, in metres.</summary>
        internal static double Between(FlightPlace a, FlightPlace b, double worldRadius) => DegreesBetween(a, b) * Math.PI / 180.0 * worldRadius;
    }
}
