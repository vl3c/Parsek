using System;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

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

        /// <summary>The orbit to put the station back on: the one the recordings leave it on when that is known, else
        /// the one at the meeting. Not known without a recorded velocity, or when it is no closed orbit clear of the
        /// surface. Pure.</summary>
        internal static StationOrbitShape Recorded(in StationMeetingPoint meeting, double gravParameter, double bodyRadius)
        {
            var shape = default(StationOrbitShape);
            if (!(gravParameter > 0.0) || !meeting.HasLeft && !meeting.HasVelocity)
                return shape;
            Vector3d place = meeting.HasLeft ? meeting.LeftInertial : meeting.Inertial;
            Vector3d velocity = meeting.HasLeft ? meeting.LeftVelocity
                : meeting.HasSettledVelocity ? meeting.SettledVelocity : meeting.InertialVelocity;
            if (!TwoBodyOrbit.TryCreate(place, velocity, gravParameter, meeting.HasLeft ? meeting.LeftUT : meeting.UT, out TwoBodyOrbit orbit)
                || !(orbit.Eccentricity < 1.0) || !(orbit.PeriapsisRadius > bodyRadius) || !StationOrbitMatch.IsFinite(orbit.ApoapsisRadius))
                return shape;
            const double toDegrees = 180.0 / Math.PI;
            shape.Known = true;
            shape.BodyName = meeting.BodyName;
            shape.ApoapsisMeters = orbit.ApoapsisRadius - bodyRadius;
            shape.PeriapsisMeters = orbit.PeriapsisRadius - bodyRadius;
            shape.InclinationDegrees = orbit.Inclination * toDegrees;
            shape.NodeDegrees = orbit.LongitudeOfAscendingNode * toDegrees;
            shape.PeriapsisDegrees = orbit.ArgumentOfPeriapsis * toDegrees;
            StationOrbitMatch.ReachOfAPush(orbit, gravParameter, orbit.SemiMajorAxis, out double inPlace, out _);
            shape.NodeCounts = 2.0 * orbit.SemiMajorAxis * Math.Sin(orbit.Inclination) > inPlace;
            shape.PeriapsisCounts = orbit.ApoapsisRadius - orbit.PeriapsisRadius > inPlace;
            return shape;
        }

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
        /// "Ap 152.1 km, Pe 148.9 km, inclination 0.3 (degree sign)", with the LAN and the argument of Pe where they count
        /// for <paramref name="expected"/>, the recorded orbit (pass it as <paramref name="orbit"/> too for its own text).
        /// On a flat orbit only the two together say where the Pe is. Names the body when the two differ. Null when
        /// <paramref name="orbit"/> is not known. Pure.
        /// </summary>
        internal static string Describe(in StationOrbitShape orbit, in StationOrbitShape expected, bool nameBody)
        {
            if (!orbit.Known)
                return null;
            string text = "Ap " + StationLoopCancel.FormatKm(orbit.ApoapsisMeters) + " km, Pe "
                + StationLoopCancel.FormatKm(orbit.PeriapsisMeters) + " km, inclination " + Angle(orbit.InclinationDegrees);
            if (nameBody)
                return text + " round " + orbit.BodyName;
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

        // 0.0 to 359.9, as stock prints it.
        private static string Angle(double degrees)
        {
            double tenths = Math.Round(degrees * 10.0) % 3600.0;
            return ((tenths < 0.0 ? tenths + 3600.0 : tenths) / 10.0).ToString("F1", CultureInfo.InvariantCulture) + ProfileLabels.Degree;
        }
    }
}
