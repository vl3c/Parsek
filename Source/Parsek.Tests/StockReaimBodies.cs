using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Parsek.Reaim;

namespace Parsek.Tests
{
    /// <summary>
    /// The stock planets, the Mun and Minmus as KSP's own <c>CelestialBody</c> / <c>OrbitDriver</c> / <c>Orbit</c> objects, so
    /// a test runs the resolver's real window build (<see cref="ReaimPlaybackResolver"/>, no builder
    /// override) headless: stock conics are managed maths over <c>Planetarium.Zup</c>. FlightGlobals
    /// cannot initialize in a test host, so the resolver finds its bodies through
    /// <see cref="ReaimPlaybackResolver.BodyLookupForTesting"/>. Stock's <c>CalculatePatch</c> needs live
    /// scenery and answers "no encounter" here, which is the case the synthesizer's own proximity sweep
    /// exists for. Everything replaced is put back on Dispose.
    /// </summary>
    internal sealed class StockReaimBodies : IDisposable
    {
        private readonly Dictionary<string, CelestialBody> bodies = new Dictionary<string, CelestialBody>();
        private readonly Planetarium.CelestialFrame priorZup = Planetarium.Zup;
        private readonly PatchedConics.CalculatePatchDelegate priorPatch = PatchedConics.CalculatePatch;
        private readonly Func<string, CelestialBody> priorLookup = ReaimPlaybackResolver.BodyLookupForTesting;

        /// <param name="zupAngleDeg">Where the turning world frame stands (stock rebuilds it every
        /// tick); no answer may depend on it.</param>
        internal StockReaimBodies(double zupAngleDeg = 0.0)
        {
            SetZup(zupAngleDeg);
            PatchedConics.CalculatePatch = (p, next, start, pars, target) => false;
            CelestialBody sun = Alive(TestBodyRegistry.CreateBody("Sun", 261600000.0, OrbitArrivalTurnFixtureTests.SunMu));
            sun.sphereOfInfluence = double.PositiveInfinity;
            bodies["Sun"] = sun;
            var facts = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
            foreach (string name in new[] { "Kerbin", "Moho", "Eve", "Duna", "Dres", "Jool", "Eeloo" })
            {
                OrbitArrivalTurnFixtureTests.Planet p = OrbitArrivalTurnFixtureTests.Body(name);
                CelestialBody b = Alive(TestBodyRegistry.CreateBody(name, facts.Radius(name), p.Mu));
                b.sphereOfInfluence = p.Soi;
                b.rotationPeriod = facts.RotationPeriod(name);
                b.initialRotation = InitialRotationDeg(name);
                OrbitSegment e = p.Elements;
                var driver = Alive((OrbitDriver)FormatterServices.GetUninitializedObject(typeof(OrbitDriver)));
                driver.orbit = new Orbit(e.inclination, e.eccentricity, e.semiMajorAxis, e.longitudeOfAscendingNode,
                    e.argumentOfPeriapsis, e.meanAnomalyAtEpoch, e.epoch, sun);
                b.orbitDriver = driver;
                bodies[name] = b;
            }
            foreach (string name in new[] { "Mun", "Minmus" })
            {
                SplitRuleV4.Body m = SplitRuleV4.BodyOf(name);
                CelestialBody b = Alive(TestBodyRegistry.CreateBody(name, m.Radius, m.GravParameter));
                b.sphereOfInfluence = m.SoiRadius;
                b.rotationPeriod = facts.RotationPeriod(name);
                b.initialRotation = InitialRotationDeg(name);
                var driver = Alive((OrbitDriver)FormatterServices.GetUninitializedObject(typeof(OrbitDriver)));
                driver.orbit = new Orbit(m.Inc, m.Ecc, m.Sma, m.Lan, m.ArgPe, m.MeanAnomalyAtEpoch, 0.0, bodies["Kerbin"]);
                b.orbitDriver = driver;
                bodies[name] = b;
            }
            ReaimPlaybackResolver.BodyLookupForTesting = n => n != null && bodies.TryGetValue(n, out CelestialBody b) ? b : null;
        }

        /// <summary>Stock's rotation angle at UT 0, which places a body's ground under the stars.</summary>
        internal static double InitialRotationDeg(string name) => name == "Mun" || name == "Minmus" ? 230.0 : 90.0;

        internal CelestialBody this[string name] => bodies[name];

        internal bool Has(string name) => name != null && bodies.ContainsKey(name);

        internal static void SetZup(double angleDeg)
            => Planetarium.CelestialFrame.PlanetaryFrame(0.0, 90.0, angleDeg, ref Planetarium.Zup);

        private static T Alive<T>(T obj) where T : UnityEngine.Object
            => StateVectorOrbitUpdateCharacterizationTests.Alive(obj);

        public void Dispose()
        {
            ReaimPlaybackResolver.BodyLookupForTesting = priorLookup;
            PatchedConics.CalculatePatch = priorPatch;
            Planetarium.Zup = priorZup;
        }

        /// <summary>What the builder reads of these bodies in the game, their orbits and turning too: a moon's launches are aimed
        /// with them. Without (<see cref="OrbitArrivalTurnFixtureTests.RotatingStockBodies"/>) they are only turned.</summary>
        internal IBodyInfo AsInTheGame() => new InGame(this);

        private sealed class InGame : IBodyInfo, IMoonOrbitSource, IStationGeometrySource
        {
            private readonly StockReaimBodies stock;
            private readonly OrbitArrivalTurnFixtureTests.RotatingStockBodies facts = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true);

            internal InGame(StockReaimBodies of) { stock = of; }

            public double RotationPeriod(string b) => facts.RotationPeriod(b);
            public double OrbitPeriod(string b) => facts.OrbitPeriod(b);
            public string ReferenceBodyName(string b) => facts.ReferenceBodyName(b);
            public double SoiRadius(string b) => facts.SoiRadius(b);
            public double OrbitalVelocity(string b) => facts.OrbitalVelocity(b);
            public double GravParameter(string b) => facts.GravParameter(b);
            public double Radius(string b) => facts.Radius(b);
            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
                => facts.TryGetVesselOrbit(pid, recordedVesselGuid, out periodSeconds, out orbitBodyName);

            public StationLiveOrbit ReadStationOrbit(uint vesselPid, string recordedGuid) => default(StationLiveOrbit);

            public StationLiveOrbit ReadBodyOrbit(string name)
                => stock.bodies.TryGetValue(name ?? "", out CelestialBody b) && !ReferenceEquals(b.orbitDriver, null)
                    ? FlightGlobalsBodyInfo.ReadBodyOrbitCore(b) : default(StationLiveOrbit);

            public TrajectoryMath.BoundaryFrame.BodyRotation? BodyRotationOf(string name)
                => !stock.bodies.TryGetValue(name ?? "", out CelestialBody b) ? (TrajectoryMath.BoundaryFrame.BodyRotation?)null
                    : new TrajectoryMath.BoundaryFrame.BodyRotation
                    {
                        BodyName = name, Radius = b.Radius, GravParameter = b.gravParameter, RotationPeriod = b.rotationPeriod,
                        InitialRotationDeg = b.initialRotation, Rotates = true,
                    };
        }
    }
}
