using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using Parsek.Logistics;
using Parsek.MapRender;
using Parsek.Reaim;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek.Tests
{
    /// <summary>
    /// A committed flight looped the way a lane's <c>MissionConfig loop=true</c> loops it, with no game: the save's
    /// own mission entry, the real optimizer pass and unit builder, all seventeen stock bodies as KSP's own
    /// <c>Orbit</c> objects, and the real crossing census fed the orbits the map draws. It has no timing of its own:
    /// every instant is asked of the unit's clock.
    /// </summary>
    internal sealed class ReplayLaneModel : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly string dir;
        internal readonly World Bodies;
        internal readonly GhostPlaybackLogic.LoopUnit Unit;
        internal readonly bool Built;
        internal readonly Mission Mission;
        internal readonly RecordingTree Tree;
        internal readonly List<Recording> Committed;
        internal readonly double SwitchOnUT;

        /// <param name="switchOnUT">When the lane switches the loop on; NaN is 5 s after the save's own clock.</param>
        internal ReplayLaneModel(string fixture, string treeId = null, double switchOnUT = double.NaN)
        {
            dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture);
            Bodies = new World();
            Bodies.AddStations(FixtureCorpus.LoadTextNode(Path.Combine(dir, "persistent.sfs")).GetNode("GAME").GetNode("FLIGHTSTATE"));
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.ClearOverridesForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(dir);
            // The game loads the save through the optimizer: a row it cuts plays under a new id.
            CommittedListOptimizer.RunOptimizationPass();
            Committed = RecordingStore.CommittedRecordings.ToList();
            CommittedListOptimizer.PopulateLoopSyncParentIndices(Committed);
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            Tree = treeId == null ? trees.Single() : trees.Single(t => t.Id == treeId);
            SwitchOnUT = double.IsNaN(switchOnUT) ? SaveUT(dir) + 5.0 : switchOnUT;
            ConfigNode saved = FixtureCorpus.ScenarioNode(dir).GetNodes("MISSION").FirstOrDefault(n => n.GetValue("treeId") == Tree.Id);
            Mission = saved != null ? Mission.Load(saved) : new Mission("m-" + Tree.Id, Tree.Id, Tree.TreeName);
            Mission.LoopPlayback = true;
            Mission.LoopAnchorUT = Mission.LoopTrueWindowsFromUT = SwitchOnUT;
            Built = MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(Mission, trees, Committed, 30.0, Bodies,
                TransitedBodyRotationMode.Loose, false, out Unit);
        }

        public void Dispose()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            Bodies.Dispose();
        }

        /// <summary>The unit a route of the save runs on once <c>RouteCommand action=activate</c> activates it.</summary>
        internal GhostPlaybackLogic.LoopUnit RouteUnit(string routeId, double activateUT, out Route route)
        {
            route = Route.DeserializeFrom(Named(FixtureCorpus.LoadTextNode(Path.Combine(dir, "persistent.sfs")), "ROUTE", routeId));
            RouteOrchestrator.LoopUnitBodyInfoForTesting = Bodies;
            try
            {
                Assert.True(RouteOrchestrator.TryActivate(route, activateUT));
                Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(RouteBackingMission.BuildMission(route, activateUT),
                    RecordingStore.CommittedTrees.ToList(), Committed, 30.0, Bodies, TransitedBodyRotationMode.Loose, false,
                    out GhostPlaybackLogic.LoopUnit unit));
                return unit;
            }
            finally { RouteOrchestrator.LoopUnitBodyInfoForTesting = null; }
        }

        private static ConfigNode Named(ConfigNode n, string name, string id)
            => n.name == name && n.GetValue("id") == id ? n
                : n.nodes.Cast<ConfigNode>().Select(c => Named(c, name, id)).FirstOrDefault(c => c != null);

        internal static double SaveUT(string dir) => double.Parse(FixtureCorpus.LoadTextNode(Path.Combine(dir, "persistent.sfs"))
            .GetNode("GAME").GetNode("FLIGHTSTATE").GetValue("UT"), IC);

        internal double LaunchUT(long cycle)
        {
            if (Unit.RelaunchSchedule == null)
                return Unit.LaunchUTForCycle(cycle);
            Assert.True(Unit.RelaunchSchedule.TryGetLaunchUT(cycle, out double at), "no launch " + cycle);
            return at;
        }

        /// <summary>The live instant at which launch <paramref name="cycle"/> first shows <paramref name="recordedUT"/>,
        /// read off the unit's own clock.</summary>
        internal double LiveAt(long cycle, double recordedUT)
        {
            bool Reached(double ut) => GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, ut, out double head, out long c)
                && (c > cycle || (c == cycle && head >= recordedUT));
            double lo = LaunchUT(cycle), step = Math.Max(1.0, recordedUT - Unit.SpanStartUT), hi = lo + step;
            for (int i = 0; i < 60 && !Reached(hi); i++)
                hi = lo + (step *= 1.5);
            for (int i = 0; i < 100 && hi - lo > 1e-4; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (Reached(mid)) hi = mid; else lo = mid;
            }
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, hi, out double at, out long got));
            Assert.True(got == cycle && at < recordedUT + 1.0, "launch " + cycle + " does not show " + recordedUT.ToString("R", IC)
                + ": " + at.ToString("R", IC) + " of launch " + got);
            return hi;
        }

        /// <summary>The orbits the map draws <paramref name="rec"/> on in launch <paramref name="cycle"/>.</summary>
        internal IReadOnlyList<OrbitSegment> Drawn(Recording rec, long cycle)
        {
            if (Unit.IsReaim && ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                    Unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments), rec.OrbitSegments,
                    Unit.ReaimPlan.Value, Unit.ReaimSchedule.Value, cycle, out List<OrbitSegment> segs, out _))
                return segs;
            return rec.OrbitSegments;
        }

        internal struct Edge { internal Recording Before, After; internal double UT; internal string From, To; }

        /// <summary>The changes of body of the vessel that flies on through the most of them, in order.</summary>
        internal List<Edge> Edges()
        {
            var best = new List<Edge>();
            foreach (int start in Unit.MemberIndices)
            {
                var edges = new List<Edge>();
                Recording rec = Committed[start], lastRec = null;
                string body = null;
                for (int hop = 0; hop < 64 && rec != null; hop++)
                {
                    foreach (OrbitSegment s in rec.OrbitSegments ?? new List<OrbitSegment>())
                    {
                        if (body != null && s.bodyName != body)
                            edges.Add(new Edge { Before = lastRec, After = rec, UT = s.startUT, From = body, To = s.bodyName });
                        body = s.bodyName;
                        lastRec = rec;
                    }
                    rec = GhostMapPresence.TryResolveNextRecordingOfVessel(rec, out Recording next) ? next : null;
                }
                if (edges.Count > best.Count)
                    best = edges;
            }
            return best;
        }

        /// <summary>Flies the ghost over the edge as a lane's two stops do and gives what the census says of it.</summary>
        internal SeamCrossingTracker.Crossing Cross(Edge e, long cycle, double before = 48.0, double after = 180.0)
        {
            var census = new SeamCrossingTracker(new Geometry(this));
            var found = new List<SeamCrossingTracker.Crossing>();
            double at = LiveAt(cycle, e.UT);
            Observe(census, e.Before, cycle, at - before, found);
            Observe(census, e.After, cycle, at + after, found);
            return found.Count == 1 ? found[0] : default(SeamCrossingTracker.Crossing);
        }

        private void Observe(SeamCrossingTracker census, Recording rec, long cycle, double live, List<SeamCrossingTracker.Crossing> found)
        {
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, live, out double head, out long _));
            IReadOnlyList<OrbitSegment> segs = Drawn(rec, cycle);
            OrbitSegment leg = segs.Where(s => s.startUT <= head + 1.0).OrderByDescending(s => s.startUT).FirstOrDefault();
            if (leg.bodyName == null)
                leg = segs[0];
            OrbitSegment drawn = leg;
            drawn.epoch += live - head;
            census.Observe(new SeamCrossingTracker.Sample
            {
                Pid = 100000, RecId = rec.RecordingId, Cycle = "u" + cycle.ToString(IC), HeadUT = head, Shift = live - head,
                Conic = drawn, Seed = leg, OnConic = true, Reaimed = Unit.IsReaim, Segments = rec.OrbitSegments,
            }, found);
        }

        internal SeamCrossingTracker NewCensus() => new SeamCrossingTracker(new Geometry(this));

        /// <summary>The rows of the vessel <see cref="Edges"/> follows, in flight order.</summary>
        internal List<int> ShipRows()
        {
            var best = new List<int>();
            foreach (int start in Unit.MemberIndices)
            {
                var rows = new List<int>();
                Recording rec = Committed[start];
                for (int hop = 0; hop < 64 && rec != null; hop++)
                {
                    rows.Add(Committed.IndexOf(rec));
                    rec = GhostMapPresence.TryResolveNextRecordingOfVessel(rec, out Recording next) ? next : null;
                }
                if (!Committed[start].IsDebris && rows.Count > best.Count)
                    best = rows;
            }
            return best;
        }

        /// <summary>The row of that vessel the loop shows at a live instant, -1 for none.</summary>
        internal int WatchedRowAt(double live, out string body, out double head)
        {
            body = null;
            if (!GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, live, out head, out long cycle))
                return -1;
            foreach (int i in ShipRows())
            {
                Recording r = Committed[i];
                if (head < r.StartUT || head >= r.EndUT)
                    continue;
                double at = head;
                OrbitSegment leg = Drawn(r, cycle)?.FirstOrDefault(s => s.startUT <= at && at < s.endUT) ?? default(OrbitSegment);
                body = leg.bodyName ?? r.Points.Last(p => p.ut <= at + 1e-6).bodyName;
                return i;
            }
            return -1;
        }

        /// <summary>What the census says of that vessel on one drawn frame.</summary>
        internal List<SeamCrossingTracker.Crossing> ObserveAt(SeamCrossingTracker census, double live)
        {
            var found = new List<SeamCrossingTracker.Crossing>();
            int row = WatchedRowAt(live, out _, out _);
            if (row >= 0 && Committed[row].OrbitSegments?.Count > 0)
            {
                GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, live, out _, out long cycle);
                Observe(census, Committed[row], cycle, live, found);
            }
            return found;
        }

        private sealed class Geometry : SeamCrossingTracker.IGeometry
        {
            private readonly ReplayLaneModel m;
            internal Geometry(ReplayLaneModel model) { m = model; }

            private Vector3d Place(OrbitSegment s, double ut, double liveUT)
            {
                Vector3d at = new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                    s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, m.Bodies[s.bodyName]).getRelativePositionAtUT(ut);
                return at + m.Bodies.PositionAt(s.bodyName, liveUT);
            }

            public bool TryGapMeters(OrbitSegment a, double aUT, OrbitSegment b, double bUT, double liveUT, out double meters)
            {
                meters = (Place(a, aUT, liveUT) - Place(b, bUT, liveUT)).magnitude;
                return true;
            }
            public double SoiRadius(string b) => m.Bodies.SoiRadius(b);
            public double PhaseLockAllowance(string body, double shift)
            {
                SeamEndpointOracle.RatioToleranceDecision d = MapRenderProbe.ResolveSeamRatioTolerance(
                    faithfulSeed: true, shiftedClock: true, loopShiftSeconds: shift, destinationBodyName: body, bodyInfo: m.Bodies);
                return d.Source == SeamEndpointOracle.ToleranceSourcePhaseLock
                    ? d.Tolerance - SeamEndpointOracle.DefaultRatioTolerance : 0.0;
            }
            public bool TryNextRecording(string rec, out string next, out IReadOnlyList<OrbitSegment> legs)
            {
                Recording r = m.Committed.FirstOrDefault(x => x.RecordingId == rec), n = null;
                if (r != null)
                    GhostMapPresence.TryResolveNextRecordingOfVessel(r, out n);
                next = n?.RecordingId;
                legs = n?.OrbitSegments;
                return n != null;
            }
        }

        /// <summary>The stock bodies, moons included, as stock objects and as the builder's body source over the same
        /// numbers (the frozen <c>SplitRuleV4</c> table).</summary>
        internal sealed class World : IBodyInfo, IStationGeometrySource, IDisposable
        {
            private readonly Dictionary<string, CelestialBody> bodies = new Dictionary<string, CelestialBody>(StringComparer.Ordinal);
            private readonly StockReaimBodies seams = new StockReaimBodies();
            private readonly Func<string, CelestialBody> prior = ReaimPlaybackResolver.BodyLookupForTesting;

            internal World()
            {
                for (int i = 0; i < 17; i++)
                {
                    SplitRuleV4.Body f = SplitRuleV4.BodyOf(SplitRuleV4.BodyNameOfIndex(i));
                    CelestialBody b = StateVectorOrbitUpdateCharacterizationTests.Alive(TestBodyRegistry.CreateBody(f.Name, f.Radius, f.GravParameter));
                    b.sphereOfInfluence = f.SoiRadius;
                    b.rotationPeriod = f.Name == "Kerbin" ? 21549.425183089825 : f.RotationPeriod;
                    b.initialRotation = StockReaimBodies.InitialRotationDeg(f.Name);
                    bodies[f.Name] = b;
                }
                foreach (string name in bodies.Keys.Where(n => n != "Sun").ToList())
                {
                    SplitRuleV4.Body f = SplitRuleV4.BodyOf(name);
                    var driver = StateVectorOrbitUpdateCharacterizationTests.Alive((OrbitDriver)FormatterServices.GetUninitializedObject(typeof(OrbitDriver)));
                    driver.orbit = new Orbit(f.Inc, f.Ecc, f.Sma, f.Lan, f.ArgPe, f.MeanAnomalyAtEpoch, 0.0, bodies[f.Parent]);
                    bodies[name].orbitDriver = driver;
                    if (name == "Mun" || name == "Ike" || f.Parent == "Jool") // tidally locked in stock
                        bodies[name].rotationPeriod = driver.orbit.period;
                }
                ReaimPlaybackResolver.BodyLookupForTesting = n => n != null && bodies.TryGetValue(n, out CelestialBody b) ? b : null;
            }

            public void Dispose()
            {
                ReaimPlaybackResolver.BodyLookupForTesting = prior;
                seams.Dispose();
            }

            internal CelestialBody this[string n] => bodies[n];
            private bool Has(string n) => n != null && bodies.ContainsKey(n);
            internal Vector3d PositionAt(string n, double ut)
            {
                Vector3d p = Vector3d.zero;
                for (string b = n; ReferenceBodyName(b) != null; b = ReferenceBodyName(b))
                    p += bodies[b].orbitDriver.orbit.getRelativePositionAtUT(ut);
                return p;
            }
            public double RotationPeriod(string n) => Has(n) ? bodies[n].rotationPeriod : double.NaN;
            public double OrbitPeriod(string n) => ReferenceBodyName(n) != null ? bodies[n].orbitDriver.orbit.period : double.NaN;
            public string ReferenceBodyName(string n) => Has(n) ? SplitRuleV4.BodyOf(n).Parent : null;
            public double SoiRadius(string n) => Has(n) ? bodies[n].sphereOfInfluence : double.NaN;
            public double OrbitalVelocity(string n) => ReferenceBodyName(n) != null
                ? 2.0 * Math.PI * bodies[n].orbitDriver.orbit.semiMajorAxis / OrbitPeriod(n) : double.NaN;
            public double GravParameter(string n) => Has(n) ? bodies[n].gravParameter : double.NaN;
            public double Radius(string n) => Has(n) ? bodies[n].Radius : double.NaN;

            private readonly List<TestLiveVessel> stations = new List<TestLiveVessel>();
            private readonly List<OrbitSegment> stationOrbits = new List<OrbitSegment>();
            private readonly LiveStationIdentityCache identities = new LiveStationIdentityCache("Test", "replay-lane");

            /// <summary>The vessels the save holds in orbit, where they are.</summary>
            internal void AddStations(ConfigNode flightState)
            {
                foreach (ConfigNode v in flightState.GetNodes("VESSEL").Where(v => v.GetValue("sit") == "ORBITING"))
                {
                    ConfigNode o = v.GetNode("ORBIT");
                    double N(string k) => double.Parse(o.GetValue(k), IC);
                    stations.Add(TestLiveVessel.Of(uint.Parse(v.GetValue("persistentId"), IC), v.GetValue("pid")));
                    stationOrbits.Add(new OrbitSegment
                    {
                        bodyName = SplitRuleV4.BodyNameOfIndex((int)N("REF")), semiMajorAxis = N("SMA"), eccentricity = N("ECC"),
                        inclination = N("INC"), longitudeOfAscendingNode = N("LAN"), argumentOfPeriapsis = N("LPE"),
                        meanAnomalyAtEpoch = N("MNA"), epoch = N("EPH"),
                    });
                }
            }

            public BodyRotation? BodyRotationOf(string n)
            {
                if (!Has(n))
                    return null;
                var r = new BodyRotation
                {
                    BodyName = n, Radius = bodies[n].Radius, GravParameter = bodies[n].gravParameter,
                    RotationPeriod = bodies[n].rotationPeriod, InitialRotationDeg = bodies[n].initialRotation, Rotates = true,
                };
                return TrajectoryMath.BoundaryFrame.IsUsable(r) ? r : (BodyRotation?)null;
            }

            public StationLiveOrbit ReadStationOrbit(uint pid, string guid)
            {
                LiveStationMatch match = TestLiveVesselSet.Resolve(identities.For(pid, guid), stations, out int at, out _);
                if (pid == 0 || at < 0)
                    return default(StationLiveOrbit);
                OrbitSegment o = stationOrbits[at];
                return new StationLiveOrbit
                {
                    Found = true, Match = match, LaunchGuid = stations[at].Guid?.ToString("N"), VesselName = "station", Packed = true, Elements = o,
                    BodyGravParameter = bodies[o.bodyName].gravParameter, BodyRadius = bodies[o.bodyName].Radius,
                    BodyHasAtmosphere = SplitRuleV4.BodyOf(o.bodyName).AtmosphereDepth > 0.0,
                    BodyAtmosphereDepth = SplitRuleV4.BodyOf(o.bodyName).AtmosphereDepth,
                };
            }

            public bool TryGetVesselOrbit(uint pid, string guid, out double period, out string body)
                => FlightGlobalsBodyInfo.TryAsPhaseAnchor(ReadStationOrbit(pid, guid), out period, out body);
        }
    }
}
