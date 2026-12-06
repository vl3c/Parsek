using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The shared "bound and clear" formula (docs/dev/design-map-lines-by-section.md 2.3):
    /// <see cref="ProfileOrbitShape.Classify"/> gives the analyzer's two orbit axes for every
    /// stored conic of every committed fixture, so the map and the Profile cannot drift apart.
    /// </summary>
    [Collection("Sequential")]
    public class ProfileOrbitShapeTests : IDisposable
    {
        public ProfileOrbitShapeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        // The analyzer's reading of a stored conic as it was written before the helper was
        // factored out (MissionPhaseAnalyzer.FromSegment, design-mission-profile.md 4.3).
        private static void Reference(double a, double e, RecordingOptimizer.BodyFacts f,
            out ProfileOrbitEnergy energy, out ProfilePeriapsis periapsis)
        {
            bool closed = e < 1 && a > 0;
            double ap = closed ? a * (1 + e) : double.PositiveInfinity;
            double pe = a * (1 - e);
            double soi = double.IsNaN(f.SoiRadius) || f.SoiRadius <= 0 ? double.PositiveInfinity : f.SoiRadius;
            energy = closed && ap <= soi ? ProfileOrbitEnergy.Bound : ProfileOrbitEnergy.Escaping;
            double floor = f.Radius + Math.Max(0, f.AtmosphereDepth);
            periapsis = pe < f.Radius ? ProfilePeriapsis.SubSurface
                : pe < floor ? ProfilePeriapsis.InAir : ProfilePeriapsis.Clear;
        }

        private static IEnumerable<OrbitSegment> Conics(Recording r)
        {
            if (r.OrbitSegments != null) foreach (OrbitSegment s in r.OrbitSegments) yield return s;
            if (r.TrackSections == null) yield break;
            foreach (TrackSection t in r.TrackSections)
                if (t.checkpoints != null) foreach (OrbitSegment s in t.checkpoints) yield return s;
        }

        // catches: the helper and the analyzer disagreeing on bound / clear for any stored
        // conic of a committed fixture (or the helper drifting from the formula it replaced).
        [Fact]
        public void Classify_AgreesWithFromSegment_OnEveryFixtureConic()
        {
            int conics = 0, bodies = 0;
            var kinds = new HashSet<string>(StringComparer.Ordinal);
            var seenBodies = new HashSet<string>(StringComparer.Ordinal);
            foreach (string fixture in MissionProfileFixtureTests.FixturesWithTrees())
                foreach (RecordingTree t in StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1))
                    foreach (Recording r in t.Recordings.Values)
                        foreach (OrbitSegment s in Conics(r))
                        {
                            RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(s.bodyName);
                            if (!f.Known) continue;
                            conics++;
                            if (seenBodies.Add(s.bodyName)) bodies++;
                            ProfileOrbitShape shape = ProfileOrbitShape.Classify(
                                s.semiMajorAxis, s.eccentricity, f.Radius, f.AtmosphereDepth, f.SoiRadius);
                            Reference(s.semiMajorAxis, s.eccentricity, f, out ProfileOrbitEnergy energy, out ProfilePeriapsis pe);
                            ProfileOrbit o = MissionPhaseAnalyzer.FromSegment(s, f, ProfileEvidenceTier.Stored);
                            string at = fixture + "/" + r.RecordingId + "@" + s.startUT;
                            Assert.True(energy == shape.Energy, at);
                            Assert.True(pe == shape.Periapsis, at);
                            Assert.True(o.Energy == shape.Energy && o.Periapsis == shape.Periapsis, at);
                            Assert.Equal(o.Kind == ProfileOrbitKind.InOrbit && string.IsNullOrEmpty(o.Encounter),
                                shape.IsBoundAndClear);
                            kinds.Add(shape.Energy + "/" + shape.Periapsis);
                        }
            Assert.True(conics > 500, "conics=" + conics);
            Assert.True(bodies >= 3, "bodies=" + bodies);
            // The fixtures reach every reading the map tells apart.
            Assert.Contains("Bound/Clear", kinds);
            Assert.Contains("Escaping/Clear", kinds);
            Assert.Contains("Bound/SubSurface", kinds);
            Assert.Contains("Bound/InAir", kinds);
        }

        // catches: the edges of each axis (apoapsis on the SOI, periapsis on the surface or the
        // atmosphere top, no SOI limit, an airless body, a parabola).
        [Theory]
        [InlineData(700000, 0.0, 600000, 70000, 84159286, "Bound", "Clear")]
        [InlineData(670000, 0.0, 600000, 70000, 84159286, "Bound", "Clear")]
        [InlineData(669999, 0.0, 600000, 70000, 84159286, "Bound", "InAir")]
        [InlineData(600000, 0.0, 600000, 70000, 84159286, "Bound", "InAir")]
        [InlineData(599999, 0.0, 600000, 70000, 84159286, "Bound", "SubSurface")]
        [InlineData(42079643, 1.0, 600000, 70000, 84159286, "Escaping", "SubSurface")]
        [InlineData(42079643, 0.0, 600000, 70000, 84159286, "Bound", "Clear")]
        [InlineData(84159286, 0.0, 600000, 70000, 84159286, "Bound", "Clear")]
        [InlineData(84159287, 0.0, 600000, 70000, 84159286, "Escaping", "Clear")]
        [InlineData(84159287, 0.0, 600000, 70000, double.NaN, "Bound", "Clear")]
        [InlineData(84159287, 0.0, 600000, 70000, 0, "Bound", "Clear")]
        [InlineData(210000, 0.0, 200000, 0, 2429559, "Bound", "Clear")]
        [InlineData(210000, 0.0, 200000, -1, 2429559, "Bound", "Clear")]
        [InlineData(-900000, 1.3, 200000, 0, 2429559, "Escaping", "Clear")]
        public void Classify_AxisEdges(double a, double e, double radius, double atm, double soi, string energy, string periapsis)
        {
            ProfileOrbitShape s = ProfileOrbitShape.Classify(a, e, radius, atm, soi);
            Assert.Equal(energy, s.Energy.ToString());
            Assert.Equal(periapsis, s.Periapsis.ToString());
            Assert.Equal(energy == "Bound" && periapsis == "Clear", s.IsBoundAndClear);
        }
    }
}
