using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Logistics;
using Parsek.Reaim;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>One body of a <see cref="LoopWorld"/> table, elements as KSP writes them (degrees, mean anomaly in
    /// radians). <see cref="TidallyLocked"/> makes the rotation period the orbit's own (stock
    /// <c>CelestialBody.CBUpdate</c>: <c>if (tidallyLocked) rotationPeriod = orbit.period</c>).</summary>
    internal sealed class LoopWorldBody
    {
        internal string Name, Parent;
        internal double Sma, Ecc, IncDeg, LanDeg, ArgPeDeg, MeanAnomalyAtEpoch, Epoch;
        internal double Radius, Mu, RotationPeriod, InitialRotationDeg, Soi, AtmosphereDepth;
        /// <summary>Stock <c>inverseRotThresholdAltitude</c>: below it the game turns the world with the body, and a recorded speed
        /// is one over the ground. 0 where nobody has read it from the game.</summary>
        internal double TurnsBelow;
        internal bool TidallyLocked;

        internal LoopWorldBody Copy() => (LoopWorldBody)MemberwiseClone();

        public override string ToString() => string.Join(" ", typeof(LoopWorldBody)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic).OrderBy(f => f.Name, StringComparer.Ordinal).Select(f =>
                f.GetValue(this) is double d ? d.ToString("R", CultureInfo.InvariantCulture) : Convert.ToString(f.GetValue(this), CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// The bodies a loop rule test runs in, as KSP's own <c>CelestialBody</c> / <c>OrbitDriver</c> / <c>Orbit</c> objects
    /// and as the <see cref="IBodyInfo"/> the unit builder asks, over the SAME numbers, with the live stations beside them.
    /// The stock table is one table; a planet pack is another (<see cref="From"/>).
    ///
    /// <para>One frame for every position: inertial, relative to the Sun, in the axes of
    /// <c>Orbit.getRelativePositionAtUT</c> (z = north), metres. A world made with another Zup angle turns every
    /// position by that angle, so distances are the same and no answer may depend on it.</para>
    ///
    /// <para>FlightGlobals cannot initialize in a test host, so the product finds these bodies through its own test
    /// seams; Dispose puts every seam back. Stock's <c>CalculatePatch</c> needs live scenery and answers "no
    /// encounter" here, which is the case the synthesizer's proximity sweep exists for.</para>
    /// </summary>
    internal sealed class LoopWorld : IDisposable
    {
        private readonly Dictionary<string, CelestialBody> bodies = new Dictionary<string, CelestialBody>(StringComparer.Ordinal);
        private readonly List<LoopWorldBody> table;
        private readonly Dictionary<string, LoopWorldBody> rowOf;
        private readonly int[] parentAt;
        private readonly Vector3d[] fromParent;
        private CelestialBody[] bodyAt;
        private (double UT, string Origin)? standsAt;
        private readonly Source source;
        private readonly double zupDeg;
        private readonly Dictionary<(string, double, double, double, (double, double, double, double)), Orbit> orbitsBySegment =
            new Dictionary<(string, double, double, double, (double, double, double, double)), Orbit>();

        private readonly Planetarium.CelestialFrame priorZup = Planetarium.Zup;
        private readonly PatchedConics.CalculatePatchDelegate priorPatch = PatchedConics.CalculatePatch;
        private readonly Func<string, CelestialBody> priorReaim = ReaimPlaybackResolver.BodyLookupForTesting;
        private readonly List<CelestialBody> priorPlayback = ParsekFlight.PlaybackBodiesForTesting;
        private readonly Func<CelestialBody, UnityEngine.Quaternion> priorRotation = ParsekFlight.PlaybackBodyRotationForTesting;
        private readonly LiveVesselSnapshot.ResolveBodyByNameDelegate priorByName = LiveVesselSnapshot.BodyResolverForTesting;
        private readonly LiveVesselSnapshot.ResolveBodyNameByIndexDelegate priorNameByIndex = LiveVesselSnapshot.BodyNameResolverForTesting;
        private readonly LiveVesselSnapshot.ResolveBodyIndexDelegate priorIndex = LiveVesselSnapshot.BodyIndexResolverForTesting;
        private readonly Func<string, UnrecordedCoastBridge.BridgeBody?> priorCircling = GhostPlaybackLogic.CirclingBodyForTesting;
        private readonly Func<string, CelestialBody> priorMapBody = GhostMapVessels.FindBodyByNameForTesting;
        private readonly IStationApproachLiveQuery priorLive = GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting;
        private readonly IBodyInfo priorRoutes = RouteOrchestrator.LoopUnitBodyInfoForTesting;
        /// <summary>The game time the next loop units are built at (<see cref="LoopFlight"/> sets it).</summary>
        internal double BuildUT = double.NaN;
        private readonly Planetarium priorClock = Planetarium.fetch;
        private Planetarium clock;

        /// <summary>Every number of its bodies: the same for two worlds in which everything stands and turns alike.</summary>
        internal string Numbers { get; }

        /// <summary>All 17 stock bodies.</summary>
        internal static LoopWorld Stock(double zupAngleDeg = 0.0) => new LoopWorld(StockTable(), zupAngleDeg);

        /// <summary>All 17 stock bodies with the digits the game computes with: the Sun's pull unrounded and the
        /// orbits as the single-precision numbers its files hold, which the flown pins of V10, V12A and V13A give away. A window's times and orbits then agree
        /// with a flight's as far as a lane pins them.</summary>
        internal static LoopWorld StockAsTheGameReadsIt()
        {
            LoopWorldBody[] rows = StockTable();
            foreach (LoopWorldBody r in rows)
            {
                r.MeanAnomalyAtEpoch = (float)r.MeanAnomalyAtEpoch;
                if (r.Name == "Dres" || r.Name == "Eeloo") // these two hold the rest in full
                    continue;
                r.Ecc = (float)r.Ecc;
                r.IncDeg = (float)r.IncDeg;
            }
            rows.Single(r => r.Name == "Sun").Mu = 1.1723327948324897e18;
            rows.Single(r => r.Name == "Jool").Soi = 2455985185.0;
            rows.Single(r => r.Name == "Eeloo").Soi = 119082942.0;
            return new LoopWorld(rows, 0.0);
        }

        /// <summary>A planet pack. Parents may stand after their moons; the one body without a parent is the root.</summary>
        internal static LoopWorld From(LoopWorldBody[] table, double zupAngleDeg = 0.0) => new LoopWorld(table, zupAngleDeg);

        /// <summary>A fresh copy of the stock table (KSP 1.12, the frozen <c>SplitRuleV4.BodyTable</c>), to change before
        /// <see cref="From"/>. Kerbin's rotation is its sidereal day out of a 21600 s solar day.</summary>
        internal static LoopWorldBody[] StockTable()
        {
            var rows = new List<LoopWorldBody>();
            for (int i = 0; i < 17; i++)
            {
                SplitRuleV4.Body b = SplitRuleV4.BodyOf(SplitRuleV4.BodyNameOfIndex(i));
                rows.Add(new LoopWorldBody
                {
                    Name = b.Name, Parent = b.Parent, Sma = b.Sma, Ecc = b.Ecc, IncDeg = b.Inc, LanDeg = b.Lan,
                    ArgPeDeg = b.ArgPe, MeanAnomalyAtEpoch = b.MeanAnomalyAtEpoch, Radius = b.Radius, Mu = b.GravParameter,
                    RotationPeriod = b.Name == "Kerbin" ? 21549.425183089825 : b.RotationPeriod,
                    InitialRotationDeg = StockInitialRotationDeg(b.Name), Soi = b.SoiRadius,
                    AtmosphereDepth = b.AtmosphereDepth, TidallyLocked = StockTidallyLocked.Contains(b.Name),
                });
            }
            return rows.ToArray();
        }

        private static readonly HashSet<string> StockTidallyLocked =
            new HashSet<string>(StringComparer.Ordinal) { "Mun", "Ike", "Laythe", "Vall", "Tylo", "Bop", "Pol" };

        // CelestialBody.initialRotation of the stock bodies. LoopWorldTests holds each one a committed recording can
        // witness to that recording: a burn or climb is drawn over the ground, the coast after it on an orbit, and the
        // two meet only when this angle is right.
        internal static double StockInitialRotationDeg(string name)
        {
            switch (name)
            {
                case "Kerbin": case "Duna": case "Laythe": return 90.0;
                case "Mun": case "Minmus": case "Bop": return 230.0;
                case "Moho": return 190.0;
                case "Gilly": return 5.0;
                case "Dres": case "Pol": case "Eeloo": return 25.0;
                default: return 0.0;
            }
        }

        private LoopWorld(LoopWorldBody[] rows, double zupAngleDeg)
        {
            zupDeg = zupAngleDeg;
            table = rows.Select(r => r.Copy()).ToList();
            rowOf = table.ToDictionary(r => r.Name, StringComparer.Ordinal);
            parentAt = table.Select(r => table.FindIndex(p => p.Name == r.Parent)).ToArray();
            fromParent = new Vector3d[table.Count];
            Numbers = zupAngleDeg.ToString("R", CultureInfo.InvariantCulture) + "\n" + string.Join("\n", table.Select(r => r.ToString()));
            try
            {
                Planetarium.CelestialFrame.PlanetaryFrame(0.0, 90.0, zupAngleDeg, ref Planetarium.Zup);
                PatchedConics.CalculatePatch = (p, next, start, pars, target) => false;
                foreach (LoopWorldBody row in table)
                    bodies.Add(row.Name, MakeBody(row));
                foreach (LoopWorldBody row in table.Where(r => r.Parent != null))
                {
                    CelestialBody b = bodies[row.Name], parent = bodies[row.Parent];
                    var driver = Alive((OrbitDriver)FormatterServices.GetUninitializedObject(typeof(OrbitDriver)));
                    driver.orbit = new Orbit(row.IncDeg, row.Ecc, row.Sma, row.LanDeg, row.ArgPeDeg, row.MeanAnomalyAtEpoch, row.Epoch, parent);
                    driver.celestialBody = b;
                    b.orbitDriver = driver;
                    parent.orbitingBodies.Add(b);
                    if (row.TidallyLocked)
                        b.rotationPeriod = row.RotationPeriod = driver.orbit.period;
                }
                Root = table.Single(r => r.Parent == null).Name;
                bodyAt = table.Select(r => bodies[r.Name]).ToArray();
                source = new Source(this);
                List<CelestialBody> all = table.Select(r => bodies[r.Name]).ToList();
                ReaimPlaybackResolver.BodyLookupForTesting = n => Has(n) ? bodies[n] : null;
                ParsekFlight.PlaybackBodiesForTesting = all;
                ParsekFlight.PlaybackBodyRotationForTesting = b => GroundAttitude(b.bodyName, clock.time);
                LiveVesselSnapshot.BodyResolverForTesting = (string n, out CelestialBody b) => { b = Has(n) ? bodies[n] : null; return Has(n); };
                LiveVesselSnapshot.BodyNameResolverForTesting = (int i, out string n) => { n = i >= 0 && i < all.Count ? all[i].bodyName : null; return n != null; };
                GhostMapVessels.FindBodyByNameForTesting = n => Has(n) ? bodies[n] : null;
                LetGhostsSeeIt();
                CoastBridgePlayback.BridgeBodiesForTesting = BridgeBodyOf;
                LoopTails.BodiesForTesting = ExtrapolationBodies;
                // A route reads a body here to cut its docked stays; without it every stay is kept (body-lookup-failed).
                RouteOrchestrator.LoopUnitBodyInfoForTesting = source;
                clock = Alive((Planetarium)FormatterServices.GetUninitializedObject(typeof(Planetarium)));
                Planetarium.fetch = clock;
                LiveVesselSnapshot.BodyIndexResolverForTesting = (CelestialBody b, out int i) => { i = all.FindIndex(x => ReferenceEquals(x, b)); return i >= 0; };
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static CelestialBody MakeBody(LoopWorldBody row)
        {
            CelestialBody b = Alive(TestBodyRegistry.CreateBody(row.Name, row.Radius, row.Mu));
            b.sphereOfInfluence = row.Parent == null ? double.PositiveInfinity : row.Soi;
            b.rotationPeriod = row.RotationPeriod;
            b.inverseRotThresholdAltitude = (float)row.TurnsBelow;
            b.initialRotation = row.InitialRotationDeg;
            b.rotates = row.TidallyLocked || row.RotationPeriod != 0.0; // a locked body turns once per orbit
            b.tidallyLocked = row.TidallyLocked;
            b.atmosphere = row.AtmosphereDepth > 0.0;
            b.atmosphereDepth = row.AtmosphereDepth;
            b.orbitingBodies = new List<CelestialBody>();
            return b;
        }

        // GhostPlaybackLogic.ResetForTesting takes these away.
        private void LetGhostsSeeIt()
        {
            GhostPlaybackLogic.CirclingBodyForTesting = BridgeBodyOf;
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = new LiveQuery(this);
        }

        /// <summary>Takes the stations and the last flight away, for another flight in the same world.</summary>
        internal void StandEmpty()
        {
            RecordingStore.ResetForTesting();
            foreach (uint pid in new List<uint>(StationPids))
                RemoveStation(pid);
            LoopFlight.ResetStores();
            LetGhostsSeeIt();
        }

        private static T Alive<T>(T obj) where T : UnityEngine.Object
            => StateVectorOrbitUpdateCharacterizationTests.Alive(obj);

        public void Dispose()
        {
            ReaimPlaybackResolver.BodyLookupForTesting = priorReaim;
            ParsekFlight.PlaybackBodiesForTesting = priorPlayback;
            ParsekFlight.PlaybackBodyRotationForTesting = priorRotation;
            LiveVesselSnapshot.BodyResolverForTesting = priorByName;
            LiveVesselSnapshot.BodyNameResolverForTesting = priorNameByIndex;
            LiveVesselSnapshot.BodyIndexResolverForTesting = priorIndex;
            GhostPlaybackLogic.CirclingBodyForTesting = priorCircling;
            CoastBridgePlayback.BridgeBodiesForTesting = null;
            OrbitPointJoin.BodiesForTesting = null;
            LoopTails.BodiesForTesting = null;
            LoopTails.Forget();
            PlaybackRows.Clear();
            GhostMapVessels.FindBodyByNameForTesting = priorMapBody;
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = priorLive;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = priorRoutes;
            Planetarium.fetch = priorClock;
            PatchedConics.CalculatePatch = priorPatch;
            Planetarium.Zup = priorZup;
        }

        // ------------------------------------------------------------------ the live instant

        /// <summary>Stands the game at <paramref name="liveUT"/>: its clock, every body's ground
        /// (<c>CelestialBody.CBUpdate</c>) and every body's place, with <paramref name="origin"/> at the world's origin
        /// as the floating origin keeps it near the ship.</summary>
        internal void StandAt(double liveUT, string origin)
        {
            // Nothing else moves the bodies, and a probe asks for one instant several times over.
            if (standsAt == (liveUT, origin))
                return;
            standsAt = (liveUT, origin);
            clock.time = liveUT;
            // Every body's own orbit once: a probe stands the game at a new instant for each place it reads.
            for (int i = 0; i < fromParent.Length; i++)
                fromParent[i] = parentAt[i] < 0 ? Vector3d.zero : bodyAt[i].orbit.getRelativePositionAtUT(liveUT);
            Vector3d FromRoot(int i)
            {
                Vector3d p = Vector3d.zero;
                for (; parentAt[i] >= 0; i = parentAt[i])
                    p += fromParent[i];
                return p;
            }
            Vector3d at = FromRoot(table.IndexOf(Row(origin)));
            for (int i = 0; i < fromParent.Length; i++)
            {
                CelestialBody b = bodyAt[i];
                double turn = b.rotates ? 360.0 * (liveUT / b.rotationPeriod % 1.0) : 0.0;
                Planetarium.CelestialFrame.PlanetaryFrame(0.0, 90.0, b.initialRotation + turn - zupDeg, ref b.BodyFrame);
                SetPosition(b, (FromRoot(i) - at).xzy);
            }
        }

        /// <summary>Gives every body the spin the game's own update gives it (<c>CelestialBody.CBUpdate</c>). The flight scene draws a
        /// burn bent by its recorded velocities, up to 46 m beside the straight line between two points of a flown one, and reads
        /// the spin for it (<see cref="CoastArc"/>). Without this call a burn stays straight, as the map draws it.</summary>
        internal void SpinBodies()
        {
            foreach (CelestialBody b in bodies.Values.Where(b => b.rotates && b.rotationPeriod != 0.0))
                b.angularVelocity = Vector3d.down * (Math.PI * 2.0 / b.rotationPeriod);
        }

        // CelestialBody.position's setter also moves the body's Unity transform, which there is none of here.
        private static readonly Action<CelestialBody, Vector3d> SetPosition = PositionSetter();

        private static Action<CelestialBody, Vector3d> PositionSetter()
        {
            FieldInfo field = typeof(CelestialBody).GetField("_position", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            ParameterExpression body = Expression.Parameter(typeof(CelestialBody)), value = Expression.Parameter(typeof(Vector3d));
            return Expression.Lambda<Action<CelestialBody, Vector3d>>(Expression.Assign(Expression.Field(body, field), value), body, value).Compile();
        }

        /// <summary>The bodies the coast bridges and the circling orbits are built with.</summary>
        internal UnrecordedCoastBridge.BridgeBody? BridgeBodyOf(string name)
        {
            BodyRotation? r = source.BodyRotationOf(name);
            return r == null ? (UnrecordedCoastBridge.BridgeBody?)null : new UnrecordedCoastBridge.BridgeBody { Rotation = r.Value, InverseRotThresholdAltitude = rowOf[name].TurnsBelow };
        }

        /// <summary>How every station in orbit is turned in space: as recorded, unless a test turns them.</summary>
        internal UnityEngine.Quaternion StationAttitude = UnityEngine.Quaternion.identity;

        /// <summary>Draws every orbit joined to the points recorded beside it, as the game does (<see cref="OrbitPointJoin"/>).
        /// The other checks of a loop hold a ghost to the bare orbit.</summary>
        internal void JoinOrbits() => OrbitPointJoin.BodiesForTesting = BridgeBodyOf;

        /// <summary>The same until it is disposed.</summary>
        internal IDisposable OrbitsJoined()
        {
            Func<string, UnrecordedCoastBridge.BridgeBody?> before = OrbitPointJoin.BodiesForTesting;
            JoinOrbits();
            return new Until { End = () => OrbitPointJoin.BodiesForTesting = before };
        }

        private sealed class Until : IDisposable
        {
            internal Action End;
            public void Dispose() => End();
        }

        /// <summary>The bodies as the trajectory finalizer reads them, every ground at sea level.</summary>
        internal Dictionary<string, ExtrapolationBody> ExtrapolationBodies()
            => bodies.Values.ToDictionary(b => b.bodyName, b => new ExtrapolationBody
            {
                Name = b.bodyName, ParentBodyName = ParentOf(b.bodyName), GravitationalParameter = b.gravParameter, Radius = b.Radius,
                AtmosphereDepth = b.atmosphereDepth, SphereOfInfluence = b.sphereOfInfluence,
                ParentFrameState = ParentOf(b.bodyName) == null ? null : (ParentFrameStateResolver)((double ut, out Vector3d position, out Vector3d velocity) =>
                {
                    position = b.orbitDriver.orbit.getRelativePositionAtUT(ut);
                    velocity = b.orbitDriver.orbit.getOrbitalVelocityAtUT(ut);
                }),
            });

        private sealed class LiveQuery : IStationApproachLiveQuery
        {
            private readonly LoopWorld w;
            internal LiveQuery(LoopWorld world) { w = world; }
            public bool IsStationLive(LoopStationApproachPlan plan, double frameUT)
                => w.TryFindStation(plan.StationPid, plan.StationGuid, out _);
        }

        // ------------------------------------------------------------------ bodies

        /// <summary>The body without a parent.</summary>
        internal string Root { get; }
        internal IEnumerable<string> Names => table.Select(r => r.Name);
        internal bool Has(string name) => name != null && bodies.ContainsKey(name);
        internal CelestialBody this[string name] => Has(name) ? bodies[name] : throw new ArgumentException("no body named " + (name ?? "(null)"));
        internal LoopWorldBody Row(string name) => rowOf[name];
        internal string ParentOf(string name) => Row(name).Parent;

        /// <summary>The unit builder's body source. It is also the <see cref="IStationGeometrySource"/> and the
        /// <see cref="IBodyOrbitLimitsSource"/>, as the live one is.</summary>
        internal IBodyInfo Bodies => MoonOrbitsKnown ? source : new BodiesWithoutOrbits(source);

        /// <summary>False: the builder is not told how the moons go round, so it turns the way out from a tilted moon as it did
        /// before it aimed it.</summary>
        internal bool MoonOrbitsKnown { get; set; } = true;

        internal Vector3d BodyPos(string name, double ut)
        {
            Vector3d p = Vector3d.zero;
            for (string b = name; ParentOf(b) != null; b = ParentOf(b))
                p += this[b].orbit.getRelativePositionAtUT(ut);
            return p;
        }

        internal Vector3d BodyVel(string name, double ut)
        {
            Vector3d v = Vector3d.zero;
            for (string b = name; ParentOf(b) != null; b = ParentOf(b))
                v += this[b].orbit.getOrbitalVelocityAtUT(ut);
            return v;
        }

        /// <summary>A place over a body's ground as it stands at <paramref name="ut"/>, relative to the Sun.</summary>
        internal Vector3d SurfacePos(string body, double lat, double lon, double alt, double ut)
            => BodyPos(body, ut) + SurfaceOffset(body, lat, lon, alt, ut);

        /// <summary>The same relative to the body's centre.</summary>
        internal Vector3d SurfaceOffset(string body, double lat, double lon, double alt, double ut)
        {
            CelestialBody b = this[body];
            double turn = b.rotates ? 360.0 * (ut / b.rotationPeriod % 1.0) : 0.0;
            double la = lat * Math.PI / 180.0, lo = (lon + b.initialRotation + turn - zupDeg) * Math.PI / 180.0;
            return new Vector3d(Math.Cos(la) * Math.Cos(lo), Math.Cos(la) * Math.Sin(lo), Math.Sin(la)) * (b.Radius + alt);
        }

        /// <summary>How a body's ground stands, as the rotation of its body-fixed axes in Unity's order (north second).</summary>
        internal UnityEngine.Quaternion GroundAttitude(string body, double ut)
        {
            Vector3d x = SurfaceOffset(body, 0.0, 0.0, 0.0, ut);
            double half = -0.5 * Math.Atan2(x.y, x.x);
            return new UnityEngine.Quaternion(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half));
        }

        // ------------------------------------------------------------------ orbits

        private Orbit OrbitOf(in OrbitSegment s)
        {
            var key = (s.bodyName, s.inclination, s.eccentricity, s.semiMajorAxis,
                (s.longitudeOfAscendingNode, s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch));
            if (!orbitsBySegment.TryGetValue(key, out Orbit o))
                orbitsBySegment[key] = o = new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                    s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, this[s.bodyName]);
            return o;
        }

        /// <summary>Relative to the segment's body, whatever UT is asked (the segment's own span is not checked).</summary>
        internal Vector3d OrbitPos(OrbitSegment s, double ut) => OrbitOf(s).getRelativePositionAtUT(ut);

        internal Vector3d OrbitVel(OrbitSegment s, double ut) => OrbitOf(s).getOrbitalVelocityAtUT(ut);

        // ------------------------------------------------------------------ stations

        private sealed class Station
        {
            internal uint Pid;
            internal string Guid, Name;
            internal OrbitSegment Orbit;
            internal bool OnSurface;
            internal double Lat, Lon, Alt;
            internal UnityEngine.Quaternion Turned = UnityEngine.Quaternion.identity;
        }

        private readonly List<Station> stations = new List<Station>();

        internal void AddStation(uint pid, string launchGuid, string name, OrbitSegment orbit)
            => SetStation(new Station { Pid = pid, Guid = VesselLaunchIdentity.NormalizeGuid(launchGuid), Name = name, Orbit = orbit });

        /// <summary>A landed craft: a base, a rover. No phase reference, but a real place.</summary>
        internal void AddBase(uint pid, string launchGuid, string name, string body, double lat, double lon, double alt)
            => SetStation(new Station
            {
                Pid = pid, Guid = VesselLaunchIdentity.NormalizeGuid(launchGuid), Name = name, OnSurface = true,
                Orbit = new OrbitSegment { bodyName = body }, Lat = lat, Lon = lon, Alt = alt,
            });

        private void SetStation(Station s)
        {
            this[s.Orbit.bodyName].GetHashCode();
            stations.RemoveAll(x => x.Pid == s.Pid);
            stations.Add(s);
            ReadVessels();
        }

        // The stations as the product's identity rule reads them, in the same order.
        private List<TestLiveVessel> vessels = new List<TestLiveVessel>();

        private void ReadVessels() => vessels = stations.Select(s => TestLiveVessel.Of(s.Pid, s.Guid)).ToList();

        /// <summary>The same stations as a save written at <paramref name="ut"/> holds them: each orbit told from that time on.</summary>
        internal void TellStationsAnewAt(double ut)
        {
            foreach (Station s in stations.Where(x => !x.OnSurface))
            {
                OrbitSegment o = s.Orbit;
                double n = Math.Sqrt(this[o.bodyName].gravParameter / Math.Pow(o.semiMajorAxis, 3));
                o.meanAnomalyAtEpoch = Math.IEEERemainder(o.meanAnomalyAtEpoch + n * (ut - o.epoch), 2.0 * Math.PI);
                o.epoch = ut;
                s.Orbit = o;
            }
        }

        /// <summary>The game's clock as a build reads it with the stations; 0 while nothing asks for one.</summary>
        internal double ClockUT;

        /// <summary>Every station <paramref name="seconds"/> further along its own orbit than it was.</summary>
        internal void PushStationsAlong(double seconds, uint onlyPid = 0)
        {
            foreach (Station s in stations.Where(x => !x.OnSurface && (onlyPid == 0 || x.Pid == onlyPid)))
            {
                OrbitSegment o = s.Orbit;
                o.meanAnomalyAtEpoch += Math.Sqrt(this[o.bodyName].gravParameter / Math.Pow(o.semiMajorAxis, 3)) * seconds;
                s.Orbit = o;
            }
        }

        /// <summary>The station on the same orbit, <paramref name="degrees"/> ahead of where it was.</summary>
        internal void DriftStation(uint pid, double degrees)
        {
            Station s = Get(pid);
            OrbitSegment o = s.Orbit;
            o.meanAnomalyAtEpoch += degrees * Math.PI / 180.0;
            s.Orbit = o;
        }

        /// <summary>The orbit of a station that shook a little while it was loaded.</summary>
        internal void ShakeStation(uint pid, double share, double eccentricity, double inclination)
        {
            Station s = Get(pid);
            OrbitSegment o = s.Orbit;
            o.semiMajorAxis *= 1.0 + share;
            o.eccentricity += eccentricity;
            o.inclination += inclination;
            s.Orbit = o;
        }

        /// <summary>A base so many metres north of where it stood.</summary>
        internal void MoveBase(uint pid, double metersNorth)
        {
            Station s = Get(pid);
            s.Lat += metersNorth / this[s.Orbit.bodyName].Radius * 180.0 / Math.PI;
        }

        /// <summary>A base turned about its vertical, where it stands. Only what is read of the live base turns.</summary>
        internal void TurnBase(uint pid, double degrees)
        {
            Station s = Get(pid);
            Vector3d up = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(s.Lat, s.Lon, 0.0, 1.0).xzy;
            s.Turned = TrajectoryMath.PureAngleAxis((float)degrees, up);
        }

        /// <summary>So many metres north of a base, along the axes it has while it is not turned.</summary>
        internal Vector3d NorthOfBase(uint pid, double meters)
        {
            Station s = Get(pid);
            return TrajectoryMath.BoundaryFrame.BodyFixedCartesian(s.Lat + 90.0, s.Lon, 0.0, meters).xzy;
        }

        internal void RemoveStation(uint pid)
        {
            stations.RemoveAll(x => x.Pid == pid);
            ReadVessels();
        }

        internal bool HasStation(uint pid) => stations.Any(x => x.Pid == pid);
        internal IEnumerable<uint> StationPids => stations.Select(x => x.Pid);

        /// <summary>Puts a station so many seconds ahead on its own orbit, as the seam's op=phase does.</summary>
        internal void PutStationAhead(uint pid, double seconds)
        {
            Station s = Get(pid);
            OrbitSegment o = s.Orbit;
            o.epoch -= seconds;
            s.Orbit = o;
        }

        /// <summary>Makes a station's orbit so many times as large: it is not where any recording left it.</summary>
        internal void PushStation(uint pid, double times)
        {
            Station s = Get(pid);
            OrbitSegment o = s.Orbit;
            o.semiMajorAxis *= times;
            s.Orbit = o;
        }

        /// <summary>A burn of the station at <paramref name="ut"/>, so many m/s ahead, outward and across its way: it is where it was
        /// then, on another orbit.</summary>
        internal void BurnStation(uint pid, double ut, double ahead, double outward, double across)
        {
            Station s = Get(pid);
            double mu = this[s.Orbit.bodyName].gravParameter;
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s.Orbit, mu, out TwoBodyOrbit orbit))
                throw new InvalidOperationException("no orbit of station " + pid);
            orbit.GetStateAtUT(ut, out Vector3d p, out Vector3d v);
            Vector3d side = Vector3d.Cross(p, v).normalized;
            v += v.normalized * ahead + p.normalized * outward + side * across;
            if (!TwoBodyOrbit.TryCreate(p, v, mu, ut, out TwoBodyOrbit now))
                throw new InvalidOperationException("no orbit of station " + pid + " after the burn");
            s.Orbit = BallisticExtrapolator.CreateSegmentStoredFrame(now, s.Orbit.bodyName, s.Orbit.startUT, s.Orbit.endUT);
        }

        /// <summary>The station on an orbit so many metres higher at <paramref name="ut"/>, all else the same, as the seam's
        /// op=shift dSma= leaves it.</summary>
        internal void ShiftStation(uint pid, double ut, double meters, double degrees = 0.0)
        {
            Station s = Get(pid);
            OrbitSegment o = s.Orbit;
            o.meanAnomalyAtEpoch += Math.Sqrt(this[o.bodyName].gravParameter / Math.Pow(o.semiMajorAxis, 3)) * (ut - o.epoch);
            o.epoch = ut;
            o.semiMajorAxis += meters;
            o.inclination += degrees;
            s.Orbit = o;
        }

        internal string StationBody(uint pid) => Get(pid).Orbit.bodyName;
        internal OrbitSegment StationOrbit(uint pid) => Get(pid).Orbit;
        internal bool StationOnSurface(uint pid) => Get(pid).OnSurface;

        private Station Get(uint pid) => stations.FirstOrDefault(x => x.Pid == pid)
            ?? throw new ArgumentException("no live station " + pid);

        /// <summary>The live station that is the recorded (pid, launch guid), by the product's own identity rule.</summary>
        internal bool TryFindStation(uint pid, string launchGuid, out uint livePid)
        {
            livePid = 0;
            LiveStationMatch m = TestLiveVesselSet.Resolve(source.Identities.For(pid, launchGuid), vessels, out int index, out _);
            if (m == LiveStationMatch.None)
                return false;
            livePid = stations[index].Pid;
            return true;
        }

        /// <summary>Where the live station is, relative to the Sun.</summary>
        internal Vector3d StationPos(uint pid, double ut)
        {
            Station s = Get(pid);
            return s.OnSurface ? SurfacePos(s.Orbit.bodyName, s.Lat, s.Lon, s.Alt, ut) : BodyPos(s.Orbit.bodyName, ut) + OrbitPos(s.Orbit, ut);
        }

        /// <summary>Its velocity relative to the body it orbits.</summary>
        internal Vector3d StationVel(uint pid, double ut) => OrbitVel(Get(pid).Orbit, ut);

        /// <summary>Every vessel of a save's FLIGHTSTATE as a live station, orbiting or landed (a VESSEL node's ORBIT
        /// REF is the body's index, which is its place in the table).</summary>
        internal int AddStationsFromSave(ConfigNode node)
        {
            int added = 0;
            if (node == null)
                return 0;
            if (node.name == "VESSEL" && node.GetNode("ORBIT") != null && node.GetValue("persistentId") != null)
            {
                ConfigNode o = node.GetNode("ORBIT");
                double N(ConfigNode n, string k) => double.Parse(n.GetValue(k), System.Globalization.CultureInfo.InvariantCulture);
                string body = table[(int)N(o, "REF")].Name;
                uint pid = uint.Parse(node.GetValue("persistentId"), System.Globalization.CultureInfo.InvariantCulture);
                string sit = node.GetValue("sit") ?? "";
                if (sit == "LANDED" || sit == "SPLASHED" || sit == "PRELAUNCH")
                    AddBase(pid, node.GetValue("pid"), node.GetValue("name"), body, N(node, "lat"), N(node, "lon"), N(node, "alt"));
                else
                    AddStation(pid, node.GetValue("pid"), node.GetValue("name"), new OrbitSegment
                    {
                        bodyName = body, semiMajorAxis = N(o, "SMA"), eccentricity = N(o, "ECC"), inclination = N(o, "INC"),
                        longitudeOfAscendingNode = N(o, "LAN"), argumentOfPeriapsis = N(o, "LPE"),
                        meanAnomalyAtEpoch = N(o, "MNA"), epoch = N(o, "EPH"),
                    });
                return 1;
            }
            foreach (ConfigNode child in node.nodes)
                added += AddStationsFromSave(child);
            return added;
        }

        // ------------------------------------------------------------------ the product's body source

        private sealed class BodiesWithoutOrbits : IBodyInfo
        {
            private readonly IBodyInfo all;
            internal BodiesWithoutOrbits(IBodyInfo all) { this.all = all; }
            public double RotationPeriod(string n) => all.RotationPeriod(n);
            public double OrbitPeriod(string n) => all.OrbitPeriod(n);
            public string ReferenceBodyName(string n) => all.ReferenceBodyName(n);
            public double SoiRadius(string n) => all.SoiRadius(n);
            public double OrbitalVelocity(string n) => all.OrbitalVelocity(n);
            public double GravParameter(string n) => all.GravParameter(n);
            public double Radius(string n) => all.Radius(n);
            public bool TryGetVesselOrbit(uint pid, string guid, out double period, out string body) => all.TryGetVesselOrbit(pid, guid, out period, out body);
        }

        // What FlightGlobalsBodyInfo reads from the live game, read from this world's objects.
        private sealed class Source : IBodyInfo, IStationGeometrySource, IBodyOrbitLimitsSource, ITourBodies, IMoonOrbitSource, ILaunchClock
        {
            public double NowUT => w.BuildUT;
            private readonly LoopWorld w;
            internal readonly LiveStationIdentityCache Identities = new LiveStationIdentityCache("Test", "loop-world");
            internal Source(LoopWorld world) { w = world; }

            private CelestialBody B(string n) => w.Has(n) ? w.bodies[n] : null;
            private static bool None(CelestialBody b) => ReferenceEquals(b, null);
            private Orbit O(string n) => w.Has(n) && w.ParentOf(n) != null ? w.bodies[n].orbitDriver.orbit : null;

            public string HomeName => "Kerbin";
            public StationLiveOrbit ReadBodyOrbit(string n) => O(n) == null ? default(StationLiveOrbit) : FlightGlobalsBodyInfo.ReadBodyOrbitCore(B(n));
            public TourBody Find(string n) => None(B(n)) ? null : FlightGlobalsBodyInfo.ReadTourBodyCore(B(n));

            public double RotationPeriod(string n) => None(B(n)) ? double.NaN : B(n).rotationPeriod;
            public double OrbitPeriod(string n) => O(n)?.period ?? double.NaN;
            public string ReferenceBodyName(string n) => w.Has(n) ? w.ParentOf(n) : null;
            public double SoiRadius(string n) => None(B(n)) ? double.NaN : B(n).sphereOfInfluence;
            public double OrbitalVelocity(string n) => O(n) == null ? double.NaN : 2.0 * Math.PI * O(n).semiMajorAxis / O(n).period;
            public double GravParameter(string n) => None(B(n)) ? double.NaN : B(n).gravParameter;
            public double Radius(string n) => None(B(n)) ? double.NaN : B(n).Radius;

            public BodyRotation? BodyRotationOf(string n)
            {
                CelestialBody b = B(n);
                if (None(b))
                    return null;
                var r = new BodyRotation
                {
                    BodyName = b.bodyName, Radius = b.Radius, GravParameter = b.gravParameter, RotationPeriod = b.rotationPeriod,
                    InitialRotationDeg = b.initialRotation, Rotates = b.rotates,
                };
                return TrajectoryMath.BoundaryFrame.IsUsable(r) ? r : (BodyRotation?)null;
            }

            public StationLiveOrbit ReadStationOrbit(uint vesselPid, string recordedGuid)
            {
                if (vesselPid == 0 || !w.TryFindStation(vesselPid, recordedGuid, out uint pid))
                    return new StationLiveOrbit { ReadUT = w.ClockUT };
                Station s = w.Get(pid);
                CelestialBody b = B(s.Orbit.bodyName);
                return new StationLiveOrbit
                {
                    Found = true, ReadUT = w.ClockUT,
                    Match = TestLiveVesselSet.Resolve(Identities.For(vesselPid, recordedGuid),
                        new List<TestLiveVessel> { TestLiveVessel.Of(s.Pid, s.Guid) }, out _, out _),
                    LaunchGuid = s.Guid, VesselName = s.Name, VesselPid = s.Pid,
                    // ReplayProbe.AttitudeOf: a base turns with its ground, a station does not turn in space.
                    SurfaceAttitude = s.OnSurface ? s.Turned : TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(w.GroundAttitude(s.Orbit.bodyName, w.ClockUT > 0.0 ? w.ClockUT : w.clock.time)), w.StationAttitude), OnSurface = s.OnSurface, Latitude = s.Lat, Longitude = s.Lon, Altitude = s.Alt, Packed = true, Elements = s.Orbit,
                    BodyGravParameter = b.gravParameter, BodyRadius = b.Radius, BodyHasAtmosphere = b.atmosphere,
                    BodyAtmosphereDepth = b.atmosphereDepth,
                };
            }

            public bool TryGetVesselOrbit(uint vesselPid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
                => FlightGlobalsBodyInfo.TryAsPhaseAnchor(ReadStationOrbit(vesselPid, recordedVesselGuid), out periodSeconds, out orbitBodyName);

            public bool TryGetOrbitLimits(string n, out BodyOrbitLimits limits)
            {
                limits = default(BodyOrbitLimits);
                CelestialBody b = B(n);
                if (None(b))
                    return false;
                limits = new BodyOrbitLimits
                {
                    BodyName = n, Radius = b.Radius, GravParameter = b.gravParameter, HasAtmosphere = b.atmosphere,
                    AtmosphereDepth = b.atmosphereDepth, SoiRadius = b.sphereOfInfluence,
                    Moons = b.orbitingBodies.Select(m => new MoonBand
                    {
                        Name = m.bodyName, PeriapsisRadius = m.orbit.PeR, ApoapsisRadius = m.orbit.ApR, SoiRadius = m.sphereOfInfluence,
                    }).ToArray(),
                };
                return true;
            }
        }
    }
}
