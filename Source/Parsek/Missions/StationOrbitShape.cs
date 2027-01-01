using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// An orbit in the numbers a player flies by, for the text of a route that waits for its station (owner,
    /// 2027-01-01: say why, and which orbit the route expects). No rule reads it. The angles are stock's own
    /// (<c>Orbit.inclination</c>, <c>LAN</c>, <c>argumentOfPeriapsis</c>), which the flight view's advanced orbit panel
    /// shows: the recorded place and velocity are in the stored element frame, whose x axis LAN is measured from.
    /// </summary>
    internal struct StationOrbitShape
    {
        public bool Known;
        public string BodyName;
        /// <summary>Above the surface.</summary>
        public double ApoapsisMeters, PeriapsisMeters;
        public double InclinationDegrees, NodeDegrees, PeriapsisDegrees;
        /// <summary>Turning the plane, or the long axis in it, can alone take a station on this orbit out of
        /// its place, so the text names that angle. Read for a recorded orbit only.</summary>
        public bool NodeCounts, PeriapsisCounts;

        /// <summary>The orbit the station is on now; not known for one that is on the surface or on its way out.</summary>
        internal static StationOrbitShape Live(in StationLiveOrbit live)
        {
            OrbitSegment e = live.Elements;
            if (!live.Found || live.OnSurface || !(e.eccentricity < 1.0) || !(e.semiMajorAxis > 0.0))
                return default(StationOrbitShape);
            return new StationOrbitShape
            {
                Known = true,
                BodyName = e.bodyName,
                ApoapsisMeters = e.semiMajorAxis * (1.0 + e.eccentricity) - live.BodyRadius,
                PeriapsisMeters = e.semiMajorAxis * (1.0 - e.eccentricity) - live.BodyRadius,
                InclinationDegrees = e.inclination,
                NodeDegrees = e.longitudeOfAscendingNode,
                PeriapsisDegrees = e.argumentOfPeriapsis,
            };
        }

        /// <summary>
        /// "Ap 152.1 km, Pe 148.9 km, inclination 0.1 (degree sign)", with the LAN and the argument of Pe where they count
        /// for <paramref name="expected"/>, the recorded orbit (pass it as <paramref name="orbit"/> too for its own text).
        /// On a flat orbit only the two together say where the Pe is. An orbit round another body than the recorded one
        /// always names its body, and no angle that says nothing there. Null when <paramref name="orbit"/> is not known. Pure.
        /// </summary>
        internal static string Describe(in StationOrbitShape orbit, in StationOrbitShape expected, bool nameBody)
        {
            if (!orbit.Known)
                return null;
            bool elsewhere = !string.Equals(orbit.BodyName, expected.BodyName, StringComparison.Ordinal);
            string text = "Ap " + FormatKm(orbit.ApoapsisMeters) + " km, Pe " + FormatKm(orbit.PeriapsisMeters) + " km"
                + (nameBody || elsewhere ? " round " + orbit.BodyName : "") + ", inclination " + Angle(orbit.InclinationDegrees);
            if (elsewhere)
                return text;
            if (expected.NodeCounts)
                text += ", LAN " + Angle(orbit.NodeDegrees);
            if (expected.PeriapsisCounts && expected.NodeCounts)
                text += ", argument of Pe " + Angle(orbit.PeriapsisDegrees);
            else if (expected.PeriapsisCounts)
                text += orbit.InclinationDegrees > 90.0
                    ? ", LAN - argument of Pe " + Angle(orbit.NodeDegrees - orbit.PeriapsisDegrees)
                    : ", LAN + argument of Pe " + Angle(orbit.NodeDegrees + orbit.PeriapsisDegrees);
            return text;
        }

        internal static string FormatKm(double meters)
        {
            return (meters / 1000.0).ToString(Math.Abs(meters) < 1e6 ? "F1" : "F0", CultureInfo.InvariantCulture);
        }

        // Its own, not ProfileLabels': that would tie the station types to the Profile window.
        private const string Degree = "\u00B0";

        // 0.0 to 359.9, as stock prints it.
        private static string Angle(double degrees)
        {
            double tenths = Math.Round(degrees * 10.0) % 3600.0;
            return ((tenths < 0.0 ? tenths + 3600.0 : tenths) / 10.0).ToString("F1", CultureInfo.InvariantCulture) + Degree;
        }
    }
}
