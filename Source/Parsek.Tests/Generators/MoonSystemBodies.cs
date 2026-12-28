using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The stock bodies as the game answers for them, the moons' own orbits and every planet's turning
    /// included, plus bodies a test adds. A moon that always shows its planet the same side turns once
    /// per orbit (stock <c>CelestialBody.CBUpdate</c>: <c>if (tidallyLocked) rotationPeriod = orbit.period</c>).
    /// </summary>
    internal sealed class MoonSystemBodies : IBodyInfo, IStationGeometrySource, IMoonOrbitSource
    {
        internal sealed class Body
        {
            public string Name, Parent;
            public double GravParameter, Radius, SoiRadius, RotationPeriod;
            public bool Locked;
            public double Sma, Ecc, Inc, Lan, ArgPe, MeanAnomaly;
        }

        private readonly Dictionary<string, Body> bodies = new Dictionary<string, Body>(StringComparer.Ordinal);

        /// <summary>The stations a test's save holds.</summary>
        public IStationGeometrySource Stations;
        /// <summary>False: as a test's bodies that know nothing of a moon's orbit.</summary>
        public bool KnowsMoonOrbits = true;

        internal MoonSystemBodies()
        {
            foreach (string planet in new[] { "Sun", "Moho", "Eve", "Kerbin", "Duna", "Dres", "Jool", "Eeloo" })
                AddStock(planet, 0, 0, 0, 0, 0, false);
            AddStock("Gilly", 0.55, 12.0, 80.0, 10.0, 0.9, false);
            AddStock("Mun", 0.0, 0.0, 0.0, 0.0, 1.7, true);
            AddStock("Minmus", 0.0, 6.0, 78.0, 38.0, 0.9, false);
            AddStock("Ike", 0.03, 0.2, 0.0, 0.0, 1.7, true);
            AddStock("Laythe", 0.0, 0.0, 0.0, 0.0, 3.14, true);
            AddStock("Vall", 0.0, 0.0, 0.0, 0.0, 0.9, true);
            AddStock("Tylo", 0.0, 0.025, 0.0, 0.0, 3.14, true);
            AddStock("Bop", 0.235, 15.0, 10.0, 25.0, 0.9, true);
            AddStock("Pol", 0.17085, 4.25, 2.0, 15.0, 0.9, true);
        }

        private void AddStock(string name, double ecc, double inc, double lan, double argPe, double mean, bool locked)
        {
            SplitRuleV4.Body f = SplitRuleV4.BodyOf(name);
            if (!f.Known)
                throw new ArgumentException(name);
            bodies[name] = new Body
            {
                Name = name, Parent = f.Parent, GravParameter = f.GravParameter, Radius = f.Radius,
                SoiRadius = f.SoiRadius, RotationPeriod = f.RotationPeriod, Locked = locked,
                Sma = f.Sma, Ecc = ecc, Inc = inc, Lan = lan, ArgPe = argPe, MeanAnomaly = mean,
            };
        }

        /// <summary>Stock with Outer Planets Mod's bodies added or put in the place of stock's, read from the
        /// route simulator's body list (tools/route-simulator/src/bodies.json).</summary>
        internal static MoonSystemBodies WithOuterPlanets()
        {
            string file = Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..", "..",
                "tools", "route-simulator", "src", "bodies.json");
            string text = File.ReadAllText(file);
            // Its own block alone: the systems after it have bodies of the same names.
            text = Regex.Match(text, "\"opm\": \\{(?:[^{}]|\\{[^{}]*\\})*\\}").Value;
            if (text.Length == 0)
                throw new InvalidDataException(file);
            var system = new MoonSystemBodies();
            foreach (Match m in Regex.Matches(text, "\"(\\w+)\": \\{([^{}]+)\\}"))
            {
                Dictionary<string, string> f = Regex.Matches(m.Groups[2].Value, "\"(\\w+)\": (\"[^\"]*\"|[^,]+)").Cast<Match>()
                    .ToDictionary(x => x.Groups[1].Value, x => x.Groups[2].Value.Trim('"', ' ', '\r', '\n'));
                double Num(string key) => f.TryGetValue(key, out string v) && v != "null"
                    ? double.Parse(v, CultureInfo.InvariantCulture) : 0.0;
                var body = new Body
                {
                    Name = m.Groups[1].Value, Parent = f["par"], Radius = Num("R"), Sma = Num("a"), Ecc = Num("e"),
                    Inc = Num("inc"), Lan = Num("lan"), ArgPe = Num("arg"), RotationPeriod = Num("rot"),
                    Locked = f["rot"] == "null", GravParameter = f.ContainsKey("gm") ? Num("gm") : Num("g") * 9.80665 * Num("R") * Num("R"),
                };
                system.With(body);
                double parent = system[body.Parent].GravParameter;
                body.SoiRadius = f.ContainsKey("soi") ? Num("soi") : body.Sma * Math.Pow(body.GravParameter / parent, 0.4);
                body.MeanAnomaly = Num("M0") - 2.0 * Math.PI * Num("epoch") / system.OrbitPeriod(body.Name);
            }
            return system;
        }

        internal IEnumerable<string> Names => bodies.Keys;

        internal IEnumerable<string> Moons
            => bodies.Values.Where(b => b.Parent != null && b.Parent != "Sun").Select(b => b.Name);

        internal MoonSystemBodies With(Body body)
        {
            bodies[body.Name] = body;
            return this;
        }

        internal Body this[string name] => name != null && bodies.TryGetValue(name, out Body b) ? b : null;

        public double RotationPeriod(string name)
        {
            Body b = this[name];
            return b == null ? double.NaN : b.Locked ? OrbitPeriod(name) : b.RotationPeriod;
        }

        public double OrbitPeriod(string name)
        {
            Body b = this[name], parent = this[b?.Parent];
            return parent == null ? double.NaN : 2.0 * Math.PI * Math.Sqrt(b.Sma * b.Sma * b.Sma / parent.GravParameter);
        }

        public string ReferenceBodyName(string name) => this[name]?.Parent;
        public double SoiRadius(string name) => this[name]?.SoiRadius ?? double.NaN;
        public double OrbitalVelocity(string name)
            => this[name]?.Parent == null ? double.NaN : 2.0 * Math.PI * this[name].Sma / OrbitPeriod(name);
        public double GravParameter(string name) => this[name]?.GravParameter ?? double.NaN;
        public double Radius(string name) => this[name]?.Radius ?? double.NaN;

        public bool TryGetVesselOrbit(uint pid, string guid, out double periodSeconds, out string orbitBodyName)
        {
            periodSeconds = double.NaN;
            orbitBodyName = null;
            return Stations is IBodyInfo inner && inner.TryGetVesselOrbit(pid, guid, out periodSeconds, out orbitBodyName);
        }

        public TrajectoryMath.BoundaryFrame.BodyRotation? BodyRotationOf(string name)
        {
            Body b = this[name];
            return b == null ? (TrajectoryMath.BoundaryFrame.BodyRotation?)null : new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = name, Radius = b.Radius, GravParameter = b.GravParameter,
                RotationPeriod = RotationPeriod(name), Rotates = true,
            };
        }

        public StationLiveOrbit ReadStationOrbit(uint pid, string guid)
            => Stations != null ? Stations.ReadStationOrbit(pid, guid) : default(StationLiveOrbit);

        public StationLiveOrbit ReadBodyOrbit(string name)
        {
            Body b = this[name], parent = this[b?.Parent];
            if (parent == null || !KnowsMoonOrbits)
                return default(StationLiveOrbit);
            return new StationLiveOrbit
            {
                Found = true, BodyGravParameter = parent.GravParameter, BodyRadius = parent.Radius,
                Elements = new OrbitSegment
                {
                    bodyName = parent.Name, semiMajorAxis = b.Sma, eccentricity = b.Ecc, inclination = b.Inc,
                    longitudeOfAscendingNode = b.Lan, argumentOfPeriapsis = b.ArgPe, meanAnomalyAtEpoch = b.MeanAnomaly,
                },
            };
        }
    }
}
