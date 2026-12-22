using System;

namespace Parsek
{
    /// <summary>
    /// The two orbit axes of design section 4.3 read from EXACT elements (a stored conic, a
    /// proto vessel's orbit): bound when closed with the apoapsis inside the SOI, escaping
    /// otherwise; the periapsis under the surface, in the air (under the atmosphere top), or
    /// clear. One formula shared by the phase analyzer (<c>MissionPhaseAnalyzer.FromSegment</c>)
    /// and the map's group builder and arc clip (docs/dev/design-map-lines-by-section.md 2.3),
    /// so both call a conic "bound and clear" the same way. A MEASURED orbit (4.8.1) is not
    /// read here: its thresholds carry the radius margin (<c>MissionPhaseAnalyzer.FromMeasured</c>).
    /// Pure.
    /// </summary>
    internal struct ProfileOrbitShape
    {
        public ProfileOrbitEnergy Energy;
        public ProfilePeriapsis Periapsis;

        /// <summary>Stock's in-orbit kind: bound and clear of the floor.</summary>
        public bool IsBoundAndClear => Energy == ProfileOrbitEnergy.Bound && Periapsis == ProfilePeriapsis.Clear;

        /// <summary>
        /// Classifies semi-major axis <paramref name="a"/> and eccentricity <paramref name="e"/>
        /// around a KNOWN body of <paramref name="radius"/>, <paramref name="atmosphereDepth"/>
        /// (0 or less: airless) and <paramref name="soiRadius"/> (NaN or 0 or less: no SOI
        /// limit). A caller with no body facts reads no periapsis (the analyzer then takes a
        /// closed orbit as bound).
        /// </summary>
        internal static ProfileOrbitShape Classify(double a, double e, double radius, double atmosphereDepth,
            double soiRadius)
        {
            var s = new ProfileOrbitShape();
            bool closed = e < 1 && a > 0;
            double ap = closed ? a * (1 + e) : double.PositiveInfinity;
            double pe = a * (1 - e);
            double soi = double.IsNaN(soiRadius) || soiRadius <= 0 ? double.PositiveInfinity : soiRadius;
            s.Energy = closed && ap <= soi ? ProfileOrbitEnergy.Bound : ProfileOrbitEnergy.Escaping;
            double floor = radius + Math.Max(0, atmosphereDepth);
            s.Periapsis = pe < radius ? ProfilePeriapsis.SubSurface
                : pe < floor ? ProfilePeriapsis.InAir : ProfilePeriapsis.Clear;
            return s;
        }
    }
}
