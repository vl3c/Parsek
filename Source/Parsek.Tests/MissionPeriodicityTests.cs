using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    // Phase 0 of mission periodicity (docs/dev/design-mission-periodicity.md): the pure
    // constraint extractor. These drive MissionPeriodicity.ExtractConstraints with synthetic
    // recordings (TrackSections + OrbitSegments) and a fake IBodyInfo, covering every case in
    // the design's Test Plan. Each test states the regression it guards.
    [Collection("Sequential")]
    public class MissionPeriodicityTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public MissionPeriodicityTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            // PhaseLock SKIPPED is now VerboseRateLimited (was Info), so the assertion that
            // it fired needs verbose explicitly enabled.
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionStructureBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.ResetDriftAmberLogForTesting();
            MissionLoopUnitBuilder.ResetArrivalAmberLogForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionStructureBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        // --- Fake IBodyInfo (synthetic stock-like system) ---

        // Stock-like values (read at "build time" through the seam, never hardcoded in
        // production). Kerbin sidereal day ~21549 s, Mun orbit ~138984 s.
        private const double KerbinRotation = 21549.425;
        private const double KerbinOrbit = 9203545.0;     // around the Sun
        private const double MunOrbit = 138984.38;        // around Kerbin
        private const double MunRotation = 138984.38;     // tidally locked == orbit period
        private const double MinmusOrbit = 1077311.0;     // around Kerbin
        private const double DunaOrbit = 17315400.0;      // around the Sun

        internal sealed class FakeBodyInfo : IBodyInfo, IHomeWorldInfo
        {
            // The home world the exo-lock wait cap reads its solar day from; null = unknown (no cap).
            public string Home;
            public string HomeBodyName => Home;
            public readonly Dictionary<string, double> Rotation = new Dictionary<string, double>();
            public readonly Dictionary<string, double> Orbit = new Dictionary<string, double>();
            public readonly Dictionary<string, string> Parent = new Dictionary<string, string>();
            public readonly Dictionary<string, double> Soi = new Dictionary<string, double>();
            public readonly Dictionary<string, double> Velocity = new Dictionary<string, double>();
            public readonly Dictionary<string, double> Mu = new Dictionary<string, double>();
            // M4a: configurable live vessel orbits (pid -> period + orbited body); a pid not in the
            // dict does not resolve (vanished / hyperbolic anchor).
            public readonly Dictionary<uint, (double period, string body)> VesselOrbits =
                new Dictionary<uint, (double period, string body)>();

            public double RotationPeriod(string b) => Rotation.TryGetValue(b ?? "", out double v) ? v : double.NaN;
            public double OrbitPeriod(string b) => Orbit.TryGetValue(b ?? "", out double v) ? v : double.NaN;
            public string ReferenceBodyName(string b) => Parent.TryGetValue(b ?? "", out string v) ? v : null;
            public double SoiRadius(string b) => Soi.TryGetValue(b ?? "", out double v) ? v : double.NaN;
            public double OrbitalVelocity(string b) => Velocity.TryGetValue(b ?? "", out double v) ? v : double.NaN;
            public double GravParameter(string b) => Mu.TryGetValue(b ?? "", out double v) ? v : double.NaN;
            public double Radius(string b) => 6.0e5;
            // M4a: optional LIVE launch guid per pid; a recorded guid that conclusively
            // differs makes the pid a DIFFERENT launch of the same craft (craft-baked pid), so
            // it does not resolve. Absent entry = unknown live guid = pid-only fallback.
            public readonly Dictionary<uint, string> VesselGuids = new Dictionary<uint, string>();

            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
            {
                if (VesselOrbits.TryGetValue(pid, out var o)
                    && !(VesselGuids.TryGetValue(pid, out string liveGuid)
                        && VesselLaunchIdentity.GuidsConclusivelyDiffer(recordedVesselGuid, liveGuid)))
                {
                    periodSeconds = o.period;
                    orbitBodyName = o.body;
                    return true;
                }
                periodSeconds = double.NaN;
                orbitBodyName = null;
                return false;
            }
        }

        // A stock-like Sun/Kerbin/Mun/Minmus/Duna fake.
        internal static FakeBodyInfo StockFake()
        {
            var f = new FakeBodyInfo();
            // Rotation periods.
            f.Rotation["Kerbin"] = KerbinRotation;
            f.Rotation["Mun"] = MunRotation;
            f.Rotation["Minmus"] = 40400.0;
            f.Rotation["Duna"] = 65517.86;
            f.Rotation["Sun"] = 432000.0;
            // Orbit periods (about the reference body).
            f.Orbit["Kerbin"] = KerbinOrbit;
            f.Orbit["Mun"] = MunOrbit;
            f.Orbit["Minmus"] = MinmusOrbit;
            f.Orbit["Duna"] = DunaOrbit;
            f.Orbit["Sun"] = double.NaN;
            // Parents (reference bodies).
            f.Parent["Kerbin"] = "Sun";
            f.Parent["Mun"] = "Kerbin";
            f.Parent["Minmus"] = "Kerbin";
            f.Parent["Duna"] = "Sun";
            f.Parent["Sun"] = null;
            // SOI radii + velocities (only used by the Phase 2 tolerance; present for completeness).
            f.Soi["Mun"] = 2429559.0;
            f.Soi["Minmus"] = 2247428.0;
            f.Soi["Duna"] = 47921949.0;
            f.Velocity["Mun"] = 543.0;
            f.Velocity["Minmus"] = 274.0;
            f.Velocity["Duna"] = 5670.0;
            return f;
        }

        // --- Synthetic recording builders (direct Recording construction) ---

        private static TrajectoryPoint Pt(double ut, string body)
        {
            return new TrajectoryPoint { ut = ut, bodyName = body, rotation = Quaternion.identity };
        }

        // A controlled (non-debris) member recording with a single surface/atmospheric section.
        private static Recording SurfaceLeg(string id, double start, double end, string body)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "V",
                IsDebris = false,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                StartBodyName = body,
                SegmentBodyName = body
            };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = start,
                endUT = end,
                frames = new List<TrajectoryPoint> { Pt(start, body), Pt(end, body) },
                checkpoints = new List<OrbitSegment>()
            });
            return rec;
        }

        // A controlled member recording with an inertial orbit section only (ExoBallistic),
        // backed by a flat OrbitSegment on the given body.
        private static Recording OrbitLeg(string id, double start, double end, string body,
            bool predicted = false)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "V",
                IsDebris = false,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                StartBodyName = body,
                SegmentBodyName = body
            };
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = start,
                endUT = end,
                bodyName = body,
                semiMajorAxis = 700000,
                isPredicted = predicted
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint,
                startUT = start,
                endUT = end,
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment>
                {
                    new OrbitSegment { startUT = start, endUT = end, bodyName = body,
                        semiMajorAxis = 700000, isPredicted = predicted }
                }
            });
            return rec;
        }

        // Adds an orbit segment (and matching checkpoint section) on another body to an existing
        // leg - the SOI handoff. checkpointOnly = true emits ONLY the OrbitalCheckpoint section's
        // checkpoint (no flat OrbitSegment) to model a backgrounded / on-rails SOI change.
        private static Recording WithSoiEntry(Recording rec, double start, double end, string body,
            bool checkpointOnly = false)
        {
            var seg = new OrbitSegment
            {
                startUT = start,
                endUT = end,
                bodyName = body,
                semiMajorAxis = -720000,
                eccentricity = 1.38
            };
            if (!checkpointOnly)
                rec.OrbitSegments.Add(seg);
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint,
                startUT = start,
                endUT = end,
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment> { seg }
            });
            if (end > rec.ExplicitEndUT)
                rec.ExplicitEndUT = end;
            return rec;
        }

        private static RecordingTree TreeOf(string id, params Recording[] recs)
        {
            var tree = new RecordingTree
            {
                Id = id,
                RootRecordingId = recs.Length > 0 ? recs[0].RecordingId : null
            };
            foreach (var r in recs)
                tree.Recordings[r.RecordingId] = r;
            return tree;
        }

        // Builds the (view, compRoots) read models for a tree.
        private static (MissionThroughLineView, List<MissionCompositionNode>) Models(RecordingTree tree)
        {
            var structure = MissionStructureBuilder.Build(tree);
            var view = MissionThroughLineBuilder.Build(structure);
            var compRoots = MissionCompositionBuilder.Build(structure);
            return (view, compRoots);
        }

        internal static ConstraintExtraction Extract(RecordingTree tree, IBodyInfo bodyInfo,
            HashSet<string> excluded = null, List<Recording> extraCommitted = null)
        {
            var committed = new List<Recording>(tree.Recordings.Values);
            if (extraCommitted != null)
                committed.AddRange(extraCommitted); // e.g. a station's own recording (another tree)
            var (view, compRoots) = Models(tree);
            return MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, committed, excluded ?? new HashSet<string>(), bodyInfo);
        }

        // ===================== Tests =====================

        [Fact]
        public void Extract_SingleBodyOrbit_NoSurface_EmptyConstraintSet()
        {
            // Guards: a bare inertial orbit (ascent trimmed off) imposes NO phase constraint -
            // we never invent a rotation lock for a single-body orbit. P will collapse to
            // MinCycleDuration (Phase 1).
            var tree = TreeOf("t", OrbitLeg("o", 1000, 2000, "Kerbin"));
            var ex = Extract(tree, StockFake());

            Assert.Empty(ex.Constraints);
            Assert.Equal(Support.Supported, ex.Support);
            Assert.Equal("Kerbin", ex.LaunchBodyName); // launch body = earliest orbit body
            Assert.Equal(1000.0, ex.UT0);
        }

        [Fact]
        public void Extract_LaunchPlusKerbinOrbit_OneRotationConstraint()
        {
            // Guards: a surface/atmospheric segment produces a Rotation constraint; the inertial
            // orbit that follows it adds NOTHING new (rotation inheritance is a property of the
            // included set, already covered by the surface segment).
            var surface = SurfaceLeg("s", 100, 200, "Kerbin");
            var orbit = OrbitLeg("o", 200, 800, "Kerbin");
            // Chain them as a continuous vessel so they form one through-line.
            surface.ChainId = "C"; surface.ChainIndex = 0;
            orbit.ChainId = "C"; orbit.ChainIndex = 1;
            var tree = TreeOf("t", surface, orbit);

            var ex = Extract(tree, StockFake());

            Assert.Single(ex.Constraints);
            Assert.Equal(ConstraintKind.Rotation, ex.Constraints[0].Kind);
            Assert.Equal("Kerbin", ex.Constraints[0].BodyName);
            Assert.Equal(KerbinRotation, ex.Constraints[0].PeriodSeconds);
            Assert.Equal(0.0, ex.Constraints[0].PhaseOffsetSeconds); // surface starts at UT0
            Assert.Equal(Support.Supported, ex.Support);
            Assert.Equal("Kerbin", ex.LaunchBodyName);
        }

        [Fact]
        public void Extract_AtmosphericOnly_NoOrbit_NoRotationConstraint()
        {
            // Guards (Q3 fix): a pure atmospheric/surface arc of B with NO inertial orbit of B to
            // hand off to imposes NO phase constraint - it is recorded surface-relative and renders
            // at its correct ground location at ANY universe time. The rotation constraint requires
            // the surface<->inertial-orbit hand-off, NOT a bare surface segment. Without it the
            // config is unconstrained and Solve collapses P to MinCycleDuration (free loop).
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin"); // atmospheric ascent only, no orbit
            var tree = TreeOf("t", ascent);

            var ex = Extract(tree, StockFake());

            Assert.Empty(ex.Constraints); // no Rotation(Kerbin) - no hand-off
            Assert.Equal(Support.Supported, ex.Support);
            Assert.Equal("Kerbin", ex.LaunchBodyName);

            // End-to-end: an empty constraint set solves to the free-loop MinCycleDuration.
            var sol = MissionPeriodicity.Solve(
                ex.Constraints, ex.Support, ex.UT0, ex.UT0, StockFake());
            Assert.Equal(LoopTiming.MinCycleDuration, sol.P);
            Assert.Equal("unconstrained", sol.Method);
        }

        [Fact]
        public void Extract_LaunchPlusOrbit_StillLocksRotation_HandoffRegressionGuard()
        {
            // Guards (Q3 fix regression): the launch + Kerbin orbit config (an atmospheric ascent
            // that hands off to an inertial Kerbin orbit) STILL yields Rotation(Kerbin) - the
            // hand-off case must keep locking. This is the partner guard to the atmospheric-only
            // test above: surface alone -> no lock; surface + orbit of the same body -> lock.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var orbit = OrbitLeg("o", 1100, 5000, "Kerbin");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            orbit.ChainId = "C"; orbit.ChainIndex = 1;
            var tree = TreeOf("t", ascent, orbit);

            var ex = Extract(tree, StockFake());

            PhaseConstraint rot = ex.Constraints.Single(c => c.Kind == ConstraintKind.Rotation);
            Assert.Equal("Kerbin", rot.BodyName);
            Assert.Equal(KerbinRotation, rot.PeriodSeconds);
            Assert.Equal(Support.Supported, ex.Support);

            // End-to-end: the single Rotation locks to the rotation period (not the free loop).
            var sol = MissionPeriodicity.Solve(
                ex.Constraints, ex.Support, ex.UT0, ex.UT0, StockFake());
            Assert.Equal(KerbinRotation, sol.P);
            Assert.Equal("single-rotation", sol.Method);
        }

        [Fact]
        public void Extract_MunMission_RotationKerbinPlusOrbitalMunDirectChild()
        {
            // Guards: an SOI entry into a direct-child target (Mun from Kerbin) produces an
            // Orbital constraint with the right offset and same-parent (RelativeToParent==false);
            // the launch ascent still produces Rotation(Kerbin). The flagship two-constraint case.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            // Mun SOI entry at 1600.
            WithSoiEntry(transfer, 1600, 2000, "Mun");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);

            var ex = Extract(tree, StockFake());

            Assert.Equal(2, ex.Constraints.Count);
            // Ordered by recorded UT: Rotation(Kerbin) at offset 0, Orbital(Mun) at offset 600.
            PhaseConstraint rot = ex.Constraints.Single(c => c.Kind == ConstraintKind.Rotation);
            PhaseConstraint orb = ex.Constraints.Single(c => c.Kind == ConstraintKind.Orbital);
            Assert.Equal("Kerbin", rot.BodyName);
            Assert.Equal(KerbinRotation, rot.PeriodSeconds);
            Assert.Equal(0.0, rot.PhaseOffsetSeconds);
            Assert.Equal("Mun", orb.BodyName);
            Assert.Equal(MunOrbit, orb.PeriodSeconds);
            Assert.False(orb.RelativeToParent);                 // Mun is a direct child of Kerbin
            Assert.Equal(600.0, orb.PhaseOffsetSeconds);        // 1600 - 1000
            Assert.Equal(Support.Supported, ex.Support);
            Assert.Equal("Kerbin", ex.LaunchBodyName);
        }

        [Fact]
        public void Extract_CrossParentDuna_UnsupportedCrossParent()
        {
            // Guards: a heliocentric (sibling) target never emits a same-parent orbit.period
            // constraint - it is detected as cross-parent and reported "not yet supported"
            // (Phase 4). The constraint is still recorded (RelativeToParent==true) for diagnostics.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 5000, "Kerbin");
            WithSoiEntry(transfer, 5000, 6000, "Duna"); // Sun-orbiting sibling of Kerbin
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);

            var ex = Extract(tree, StockFake());

            Assert.Equal(Support.UnsupportedCrossParent, ex.Support);
            PhaseConstraint orb = ex.Constraints.Single(c => c.Kind == ConstraintKind.Orbital);
            Assert.Equal("Duna", orb.BodyName);
            Assert.True(orb.RelativeToParent); // cross-parent flagged
            Assert.Contains("Duna", ex.UnsupportedReason);
        }

        // === Moon-rooted frame (rule 4a, todo MOON-TO-MOON-LOOP-NOT-RETIMED) ===

        private const double LaythePeriod = 52980.88;
        private const double VallPeriod = 105962.09;

        // StockFake plus Jool with Laythe and Vall (the 1:2 resonance) and Duna's moon Ike.
        private static FakeBodyInfo JoolFake()
        {
            var f = StockFake();
            f.Orbit["Jool"] = 104661432.0;
            f.Parent["Jool"] = "Sun";
            f.Orbit["Laythe"] = LaythePeriod;
            f.Parent["Laythe"] = "Jool";
            f.Rotation["Laythe"] = LaythePeriod;
            f.Soi["Laythe"] = 3723645.8;
            f.Velocity["Laythe"] = 3224.0;
            f.Orbit["Vall"] = VallPeriod;
            f.Parent["Vall"] = "Jool";
            f.Rotation["Vall"] = VallPeriod;
            f.Soi["Vall"] = 2406401.4;
            f.Velocity["Vall"] = 2558.0;
            return f;
        }

        [Fact]
        public void Extract_MunToMinmus_MoonRootedFrame_SupportedWithBothMoons()
        {
            // Guards: a hop that starts parked at the Mun and ends at Minmus stays inside Kerbin's
            // SOI, so the Mun's and Minmus's phases around Kerbin are the whole constraint set and
            // the mission phase-locks instead of falling to the fixed cross-parent cadence.
            var hop = OrbitLeg("o", 1000, 3000, "Mun");
            WithSoiEntry(hop, 3000, 50000, "Kerbin");
            WithSoiEntry(hop, 50000, 60000, "Minmus");
            var tree = TreeOf("t", hop);

            var ex = Extract(tree, StockFake());

            Assert.Equal(Support.Supported, ex.Support);
            Assert.Equal("Mun", ex.LaunchBodyName);
            Assert.Null(ex.UnsupportedReason);
            Assert.Equal(2, ex.Constraints.Count);
            PhaseConstraint minmus = ex.Constraints.Single(c => c.BodyName == "Minmus");
            PhaseConstraint mun = ex.Constraints.Single(c => c.BodyName == "Mun");
            Assert.Equal(ConstraintKind.Orbital, minmus.Kind);
            Assert.Equal(MinmusOrbit, minmus.PeriodSeconds);
            Assert.False(minmus.RelativeToParent);
            Assert.Equal(49000.0, minmus.PhaseOffsetSeconds);
            Assert.Equal(ConstraintKind.Orbital, mun.Kind);
            Assert.Equal(MunOrbit, mun.PeriodSeconds);
            Assert.Equal(2000.0, mun.PhaseOffsetSeconds);      // the Mun SOI exit (3000 - 1000)
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("moon-rooted frame launchMoon=Mun planet=Kerbin"));
        }

        [Fact]
        public void Schedule_MunParkThenMinmus_LaunchMoonPinnedAtSoiExit_UnderPhasingKnob()
        {
            // Guards the review finding on rule 4a: the launch moon's phase must be pinned at the
            // moment the mission LEAVES it, not at its parking-orbit entry. A recording that parks
            // around the Mun before leaving gives the phasing knob a loiter run there; when the knob
            // adds or drops revs the Mun SOI exit moves by d * T_park, so Orbital(Mun) must sit in
            // the shifted group and every launch must still meet the Mun at the exit.
            const double TPark = 2716.0;
            const long Revs = 5;
            var ascent = SurfaceLeg("s", 1000, 1100, "Mun");
            var park = OrbitLeg("o", 1100, 15000, "Mun");
            WithSoiEntry(park, 15000, 60000, "Kerbin");
            WithSoiEntry(park, 60000, 70000, "Minmus");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            park.ChainId = "C"; park.ChainIndex = 1;
            var fake = StockFake();
            var ex = Extract(TreeOf("t", ascent, park), fake);

            Assert.Equal(Support.Supported, ex.Support);
            PhaseConstraint munOrbital = ex.Constraints.Single(
                c => c.Kind == ConstraintKind.Orbital && c.BodyName == "Mun");
            Assert.Equal(14000.0, munOrbital.PhaseOffsetSeconds);  // SOI exit 15000 - ut0 1000

            var knob = new PhasingKnobInput
            {
                RunStartUT = 1300.0,
                RunEndUT = 1300.0 + Revs * TPark,
                PeriodSeconds = TPark,
                RecordedRevs = Revs,
                StaticCuts = new List<GhostPlaybackLogic.LoopCut>(),
                SpanSeconds = 69000.0,
            };
            bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                ex.Constraints, ex.Support, ex.UT0, ex.UT0, fake,
                out MissionRelaunchSchedule sched, 0.0, ex.LaunchBodyName,
                TransitedBodyRotationMode.Loose, knob);
            Assert.True(ok);

            double munTol = MissionPeriodicity.ToleranceSecondsFor(munOrbital, fake);
            double launch = sched.FirstLaunchUT;
            for (long n = 0; n < 4; n++)
            {
                long d = 0;
                if (sched.HasPhasingKnob)
                {
                    Assert.True(sched.TryGetLaunchTiming(n, out LaunchTimingEntry timing));
                    d = timing.KeptRevs - Revs;
                }
                // The Mun's phase at the shifted SOI exit, relative to the recorded exit.
                double drift = Math.Abs(Math.IEEERemainder(launch - ex.UT0 + d * TPark, MunOrbit));
                Assert.True(drift <= munTol,
                    $"launch {n} at {launch} with d={d} meets the Mun {drift}s off (tol {munTol}s)");
                launch = sched.NextLaunchAfter(launch + 1.0);
            }
        }

        [Fact]
        public void Solve_MunToMinmus_MoonRootedFrame_PhaseLocksOnBothMoons()
        {
            var hop = OrbitLeg("o", 1000, 3000, "Mun");
            WithSoiEntry(hop, 3000, 50000, "Kerbin");
            WithSoiEntry(hop, 50000, 60000, "Minmus");
            var fake = StockFake();
            var ex = Extract(TreeOf("t", hop), fake);

            PeriodicitySolution sol = MissionPeriodicity.Solve(
                ex.Constraints, ex.Support, ex.UT0, 1.0e6, fake);

            Assert.True(sol.ShouldPhaseLock);
            // Minmus (the longer orbit) dominates, so every relaunch is a whole Minmus period.
            double m = sol.P / MinmusOrbit;
            Assert.True(Math.Abs(m - Math.Round(m)) < 1e-9, $"P={sol.P} is not a whole Minmus multiple");
        }

        [Fact]
        public void Extract_LaytheToVall_MoonRootedFrame_ResonantPairLocksEveryVallPeriod()
        {
            var hop = OrbitLeg("o", 1000, 2000, "Laythe");
            WithSoiEntry(hop, 2000, 20000, "Jool");
            WithSoiEntry(hop, 20000, 30000, "Vall");
            var fake = JoolFake();
            var ex = Extract(TreeOf("t", hop), fake);

            Assert.Equal(Support.Supported, ex.Support);
            Assert.Equal(new[] { "Laythe", "Vall" },
                ex.Constraints.Select(c => c.BodyName).OrderBy(b => b, StringComparer.Ordinal).ToArray());

            PeriodicitySolution sol = MissionPeriodicity.Solve(
                ex.Constraints, ex.Support, ex.UT0, 1.0e6, fake);
            Assert.True(sol.ShouldPhaseLock);
            Assert.Equal(VallPeriod, sol.P, 6);
            Assert.True(sol.WithinTolerance);
        }

        [Fact]
        public void Extract_LaytheToJoolOrbit_MoonRootedFrame_OnlyTheLaunchMoonConstrains()
        {
            // Moon -> planet: the planet-relative legs only need the launch moon back in place.
            var hop = OrbitLeg("o", 1000, 2000, "Laythe");
            WithSoiEntry(hop, 2000, 90000, "Jool");
            var ex = Extract(TreeOf("t", hop), JoolFake());

            Assert.Equal(Support.Supported, ex.Support);
            PhaseConstraint only = Assert.Single(ex.Constraints);
            Assert.Equal("Laythe", only.BodyName);
            Assert.Equal(LaythePeriod, only.PeriodSeconds);
        }

        [Fact]
        public void Extract_MoonLaunchLeavingThePlanet_KeepsTheCrossParentPath()
        {
            // A Laythe start that leaves Jool's SOI for the Sun is interplanetary: unchanged, and
            // no launch-moon constraint is added.
            var hop = OrbitLeg("o", 1000, 2000, "Laythe");
            WithSoiEntry(hop, 2000, 9000, "Jool");
            WithSoiEntry(hop, 9000, 90000, "Sun");
            var ex = Extract(TreeOf("t", hop), JoolFake());

            Assert.Equal(Support.UnsupportedCrossParent, ex.Support);
            Assert.DoesNotContain(ex.Constraints, c => c.BodyName == "Laythe");
            Assert.DoesNotContain(logLines, l => l.Contains("moon-rooted frame"));
        }

        [Fact]
        public void Extract_MoonOrbitOnly_NoConstraint()
        {
            var ex = Extract(TreeOf("t", OrbitLeg("o", 1000, 9000, "Mun")), StockFake());
            Assert.Equal(Support.Supported, ex.Support);
            Assert.Empty(ex.Constraints);
        }

        // === Launch body = the earliest included segment (todo
        //     MISSION-LOOP-LAUNCH-BODY-PREFERS-LATER-APPROACH) ===

        [Theory]
        [InlineData("Kerbin", 100.0, "Kerbin", 200.0, "Kerbin")]  // ascent then its orbit
        [InlineData("Mun", 100.0, "Kerbin", 200.0, "Mun")]        // a pad launch elsewhere
        [InlineData("Tylo", 900.0, "Vall", 100.0, "Vall")]        // orbit start, later low pass
        [InlineData("Mun", 100.0, "Kerbin", 100.0, "Mun")]        // a tie goes to the surface
        [InlineData(null, double.PositiveInfinity, "Vall", 100.0, "Vall")]
        [InlineData("Mun", 100.0, null, double.PositiveInfinity, "Mun")]
        [InlineData(null, double.PositiveInfinity, null, double.PositiveInfinity, null)]
        public void ResolveLaunchBody_TruthTable(
            string surfaceBody, double surfaceStart, string orbitBody, double orbitStart, string expected)
        {
            Assert.Equal(expected,
                MissionPeriodicity.ResolveLaunchBody(surfaceBody, surfaceStart, orbitBody, orbitStart));
        }

        // The KSP 1.12.5 periods the V43M flight logged (rotation == orbit: both tidally locked).
        private const double KspVallPeriod = 105962.08889392365;
        private const double KspTyloPeriod = 211926.35802123015;

        private static FakeBodyInfo VallTyloFake()
        {
            var f = StockFake();
            f.Orbit["Jool"] = 104661432.0;
            f.Rotation["Jool"] = 36000.0;
            f.Parent["Jool"] = "Sun";
            f.Soi["Jool"] = 2.4559852e9;
            f.Velocity["Jool"] = 4129.0;
            foreach (var (moon, period, soi, vel) in new[]
            {
                ("Vall", KspVallPeriod, 2406401.4, 2558.8),
                ("Tylo", KspTyloPeriod, 10856518.0, 2030.9),
            })
            {
                f.Orbit[moon] = period;
                f.Rotation[moon] = period;
                f.Parent[moon] = "Jool";
                f.Soi[moon] = soi;
                f.Velocity[moon] = vel;
            }
            return f;
        }

        private static TrackSection AbsoluteSection(
            SegmentEnvironment env, double start, double end, string body)
        {
            return new TrackSection
            {
                environment = env,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = start,
                endUT = end,
                frames = new List<TrajectoryPoint> { Pt(start, body), Pt(end, body) },
                checkpoints = new List<OrbitSegment>()
            };
        }

        private static void AddCheckpoint(Recording rec, double start, double end, string body)
        {
            var seg = new OrbitSegment { startUT = start, endUT = end, bodyName = body, semiMajorAxis = 500000 };
            rec.OrbitSegments.Add(seg);
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint,
                startUT = start,
                endUT = end,
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment> { seg }
            });
        }

        // The `vall-tylo-recorded` fixture's tree (harvested from B43, flown by V43M), at its real
        // UTs: the root starts IN ORBIT around Vall (a 2.6 s Absolute coast, then Vall / Jool / Tylo
        // checkpoints), the second segment is one 5.4 s Approach section at Tylo (~87 km), and the
        // tip is Tylo coast and burn sections with no orbit segment.
        private static RecordingTree VallTyloFixtureTree()
        {
            const double Ut0 = 28896849.902240183;
            const double VallCheckpoint = 28896852.522240125;
            const double JoolCheckpoint = 28907041.339236677;
            const double TyloCheckpoint = 29158571.426788919;
            const double TyloCoast = 29178742.565943848;
            const double ApproachStart = 29178745.62594378;
            const double ApproachEnd = 29178751.025943659;
            const double TipBurnEnd = 29178764.523526371;
            const double TipEnd = 29178823.7341452;

            var root = new Recording
            {
                RecordingId = "ef", VesselName = "V", IsDebris = false,
                ExplicitStartUT = Ut0, ExplicitEndUT = ApproachStart,
                StartBodyName = "Vall", SegmentBodyName = "Vall",
                ChainId = "C", ChainIndex = 0
            };
            root.TrackSections.Add(AbsoluteSection(SegmentEnvironment.ExoBallistic, Ut0, VallCheckpoint, "Vall"));
            AddCheckpoint(root, VallCheckpoint, JoolCheckpoint, "Vall");
            AddCheckpoint(root, JoolCheckpoint, TyloCheckpoint, "Jool");
            AddCheckpoint(root, TyloCheckpoint, TyloCoast, "Tylo");
            root.TrackSections.Add(AbsoluteSection(SegmentEnvironment.ExoBallistic, TyloCoast, ApproachStart, "Tylo"));

            var approach = new Recording
            {
                RecordingId = "6a", VesselName = "V", IsDebris = false,
                ExplicitStartUT = ApproachStart, ExplicitEndUT = ApproachEnd,
                StartBodyName = "Tylo", SegmentBodyName = "Tylo",
                ChainId = "C", ChainIndex = 1
            };
            approach.TrackSections.Add(AbsoluteSection(SegmentEnvironment.Approach, ApproachStart, ApproachEnd, "Tylo"));

            var tip = new Recording
            {
                RecordingId = "a0", VesselName = "V", IsDebris = false,
                ExplicitStartUT = ApproachEnd, ExplicitEndUT = TipEnd,
                StartBodyName = "Tylo", SegmentBodyName = "Tylo",
                ChainId = "C", ChainIndex = 2
            };
            tip.TrackSections.Add(AbsoluteSection(SegmentEnvironment.ExoPropulsive, ApproachEnd, TipBurnEnd, "Tylo"));
            tip.TrackSections.Add(AbsoluteSection(SegmentEnvironment.ExoBallistic, TipBurnEnd, TipEnd, "Tylo"));

            return TreeOf("t", root, approach, tip);
        }

        [Fact]
        public void Extract_VallOrbitStartThenTyloApproach_LaunchBodyStaysVall()
        {
            // Guards MISSION-LOOP-LAUNCH-BODY-PREFERS-LATER-APPROACH (V43M flight 2026-11-16): the
            // launch body used to be ANY surface-class body ahead of the orbit fallback, so the Tylo
            // Approach pass at the end of a mission that starts in orbit around Vall made Tylo the
            // "launch moon". The launch body is the earliest included segment's: Vall.
            // Rule 2 still emits Rotation(Tylo): the Approach arc is body-fixed and Tylo has an
            // inertial orbit segment in the set, so its hand-off needs Tylo's spin; Tylo is tidally
            // locked, so that rotation shares Orbital(Tylo)'s period and costs no extra window.
            // Rule 2 also emits Rotation(Vall) (todo LOOP-BODY-FIXED-PHASE-MISMATCH): the 2.6 s
            // off-rails coast at the start is stored against Vall and hands off to the on-rails
            // Vall conic; Vall is tidally locked too, so it shares Orbital(Vall)'s period.
            var ex = Extract(VallTyloFixtureTree(), VallTyloFake());

            Assert.Equal("Vall", ex.LaunchBodyName);
            Assert.Equal(Support.Supported, ex.Support);
            Assert.Equal(
                "Rotation(Vall) exo-body-fixed P=105962.08889392365 off=0; " +
                "Rotation(Tylo) P=211926.35802123015 off=281895.72370359674; " +
                "Orbital(Tylo) same-parent P=211926.35802123015 off=261721.52454873547; " +
                "Orbital(Vall) same-parent P=105962.08889392365 off=10191.436996493489",
                string.Join("; ", ex.Constraints.Select(c => c.ToString())));

            // The exact lines the V43M spec pins.
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("ExtractConstraints: moon-rooted frame launchMoon=Vall planet=Jool " +
                    "launchMoonPeriod=105962.08889392365s"));
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("ExtractConstraints: launch body Vall from the earliest segment " +
                    "(first orbit Vall off=2.6199999414384365, first surface Tylo off=281895.72370359674)"));
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("ExtractConstraints: tree=t members=3 launchBody=Vall ut0=28896849.902240183 " +
                    "support=Supported constraints=4 [Rotation(Vall) exo-body-fixed P=105962.08889392365 off=0; " +
                    "Rotation(Tylo) P=211926.35802123015 off=281895.72370359674; " +
                    "Orbital(Tylo) same-parent P=211926.35802123015 off=261721.52454873547; " +
                    "Orbital(Vall) same-parent P=105962.08889392365 off=10191.436996493489]"));
            Assert.DoesNotContain(logLines, l => l.Contains("launchMoon=Tylo"));
        }

        [Fact]
        public void Build_VallOrbitStartThenTyloApproach_LocksOnTyloWithVallInTolerance()
        {
            // Guards the V43M phase-lock decision after the launch-body fix: Orbital(Tylo) dominates
            // (the longer orbit), Rotation(Tylo) collapses with it (same period), and Vall sits at
            // ~2 s of the 2:1 resonance, so the fixed cadence is one Tylo period within tolerance.
            // Under the shipped Loose landing alignment the zero-drift schedule anchors on
            // Orbital(Vall) (the tightest duty cycle) and still flies within tolerance.
            var tree = VallTyloFixtureTree();
            var fake = VallTyloFake();
            var committed = new List<Recording>(tree.Recordings.Values);

            var ex = Extract(tree, fake);
            PeriodicitySolution sol = MissionPeriodicity.Solve(
                ex.Constraints, ex.Support, ex.UT0, 29178825.894145153, fake);
            Assert.True(sol.ShouldPhaseLock);
            Assert.Equal("dominant-intercept", sol.Method);
            Assert.Equal(KspTyloPeriod, sol.P, 6);
            Assert.True(sol.WithinTolerance);
            Assert.True(sol.ResidualSeconds < 3.0, $"residual {sol.ResidualSeconds}");

            int anchorIdx = MissionPeriodicity.SelectAnchorConstraintIndex(
                ex.Constraints, fake, ex.LaunchBodyName, TransitedBodyRotationMode.Loose);
            Assert.Equal("Vall", ex.Constraints[anchorIdx].BodyName);

            logLines.Clear();
            var set = MissionLoopUnitBuilder.Build(
                new[] { LoopMissionFor("t", 29178825.894145153) }, new[] { tree }, committed, 30.0, fake,
                TransitedBodyRotationMode.Loose);
            Assert.True(set.TryGetUnitForMember(0, out var unit));
            Assert.NotNull(unit.RelaunchSchedule);
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("PhaseLock APPLIED") && l.Contains("P=211926.35802123015 method=dominant-intercept")
                && l.Contains("fixedCadenceWithinTol=yes") && l.Contains("zeroDrift=yes")
                && l.Contains("scheduleWithinTol=yes"));
        }

        // === The off-rails orbit side of the launch-body comparison (todo
        //     MISSION-LOOP-LAUNCH-BODY-PHYSICS-COAST-UNCOUNTED) ===

        [Theory]
        [InlineData("Tylo", 900.0, null, double.PositiveInfinity, "Vall", 100.0, "Vall")]  // off-rails start, later low pass
        [InlineData("Tylo", 100.0, null, double.PositiveInfinity, "Vall", 900.0, "Tylo")]  // the coast starts later
        [InlineData("Tylo", 100.0, null, double.PositiveInfinity, "Vall", 100.0, "Tylo")]  // a tie goes to the surface
        [InlineData("Tylo", 900.0, "Tylo", 800.0, "Vall", 100.0, "Vall")]                // coast before the first on-rails segment
        [InlineData("Tylo", 900.0, "Jool", 100.0, "Vall", 100.0, "Jool")]                // a tie on the orbit side keeps the OrbitSegment
        [InlineData("Mun", 100.0, "Kerbin", 200.0, "Kerbin", 150.0, "Mun")]              // a pad launch is unchanged
        [InlineData(null, double.PositiveInfinity, "Jool", 500.0, "Laythe", 100.0, "Laythe")]
        [InlineData("Mun", 100.0, "Kerbin", 50.0, null, double.PositiveInfinity, "Kerbin")] // no coast: the four-argument rule
        [InlineData(null, double.PositiveInfinity, null, double.PositiveInfinity, null, double.PositiveInfinity, null)]
        public void ResolveLaunchBody_WithOffRailsCoast_TruthTable(
            string surfaceBody, double surfaceStart, string orbitBody, double orbitStart,
            string exoBody, double exoStart, string expected)
        {
            Assert.Equal(expected, MissionPeriodicity.ResolveLaunchBody(
                surfaceBody, surfaceStart, orbitBody, orbitStart, exoBody, exoStart));
        }

        private static Recording ChainLeg(string id, int chainIndex, double start, double end, string body)
        {
            return new Recording
            {
                RecordingId = id, VesselName = "V", IsDebris = false,
                ExplicitStartUT = start, ExplicitEndUT = end,
                StartBodyName = body, SegmentBodyName = body,
                ChainId = "C", ChainIndex = chainIndex
            };
        }

        [Fact]
        public void Extract_OffRailsVallStartThenTyloApproach_LaunchBodyIsVall()
        {
            // Guards MISSION-LOOP-LAUNCH-BODY-PHYSICS-COAST-UNCOUNTED: a mission that starts in Vall
            // orbit and never goes on rails before its Tylo Approach pass writes no OrbitSegment,
            // so the orbit side of the launch-body comparison used to be empty and Tylo won. The
            // earliest off-rails Exo section now names the launch body. The Exo sections do NOT
            // feed the SOI rules: the Jool and Tylo coasts emit no Orbital constraint, and with no
            // inertial orbit of Tylo the Approach arc emits no Rotation(Tylo).
            var root = ChainLeg("r", 0, 1000, 8000, "Vall");
            root.TrackSections.Add(AbsoluteSection(SegmentEnvironment.ExoBallistic, 1000, 3000, "Vall"));
            root.TrackSections.Add(AbsoluteSection(SegmentEnvironment.ExoPropulsive, 3000, 6000, "Jool"));
            root.TrackSections.Add(AbsoluteSection(SegmentEnvironment.ExoBallistic, 6000, 8000, "Tylo"));
            var approach = ChainLeg("a", 1, 8000, 8010, "Tylo");
            approach.TrackSections.Add(AbsoluteSection(SegmentEnvironment.Approach, 8000, 8010, "Tylo"));

            var ex = Extract(TreeOf("t", root, approach), VallTyloFake());

            Assert.Equal("Vall", ex.LaunchBodyName);
            Assert.Equal(Support.Supported, ex.Support);
            Assert.Empty(ex.Constraints);
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("ExtractConstraints: launch body Vall from the earliest segment " +
                    "(first orbit <none>, first surface Tylo off=7000, first off-rails coast Vall off=0)"));
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("ExtractConstraints: tree=t members=2 launchBody=Vall"));
            Assert.DoesNotContain(logLines, l => l.Contains("launchBody=Tylo"));
        }

        [Fact]
        public void Extract_TyloApproachBeforeOffRailsVallCoast_LaunchBodyStaysTylo()
        {
            // The mirror: an off-rails Exo section that starts AFTER the first surface-class
            // section must not win the launch body.
            var approach = ChainLeg("a", 0, 1000, 1010, "Tylo");
            approach.TrackSections.Add(AbsoluteSection(SegmentEnvironment.Approach, 1000, 1010, "Tylo"));
            var coast = ChainLeg("c", 1, 1010, 3000, "Vall");
            coast.TrackSections.Add(AbsoluteSection(SegmentEnvironment.ExoBallistic, 1010, 3000, "Vall"));

            var ex = Extract(TreeOf("t", approach, coast), VallTyloFake());

            Assert.Equal("Tylo", ex.LaunchBodyName);
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("ExtractConstraints: launch body Tylo from the earliest segment " +
                    "(first orbit <none>, first surface Tylo off=0, first off-rails coast Vall off=10)"));
            Assert.DoesNotContain(logLines, l => l.Contains("launchBody=Vall"));
        }

        [Fact]
        public void Extract_OffRailsVallStartBeforeOnRailsJoolAndTylo_IsMoonRootedAtVall()
        {
            // The orbit-side mirror: the off-rails Vall coast starts before the first on-rails
            // segment (Jool), so Vall is the launch moon, not Jool. The SOI rules still read only
            // the OrbitSegments: Jool is the shared planet's frame, Tylo a sibling entry, and the
            // launch moon is pinned at its SOI exit (the Jool checkpoint start).
            var root = ChainLeg("r", 0, 1000, 9000, "Vall");
            root.TrackSections.Add(AbsoluteSection(SegmentEnvironment.ExoBallistic, 1000, 3000, "Vall"));
            AddCheckpoint(root, 3000, 6000, "Jool");
            AddCheckpoint(root, 6000, 9000, "Tylo");

            var ex = Extract(TreeOf("t", root), VallTyloFake());

            Assert.Equal("Vall", ex.LaunchBodyName);
            Assert.Equal(Support.Supported, ex.Support);
            Assert.Equal(
                "Orbital(Tylo) same-parent P=211926.35802123015 off=5000; " +
                "Orbital(Vall) same-parent P=105962.08889392365 off=2000",
                string.Join("; ", ex.Constraints.Select(c => c.ToString())));
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("ExtractConstraints: launch body Vall from the earliest segment " +
                    "(first orbit Jool off=2000, first surface <none>, first off-rails coast Vall off=0)"));
            Assert.Contains(logLines, l => l.Contains("moon-rooted frame launchMoon=Vall planet=Jool"));
        }

        // === Body-fixed exo sections in the rotation hand-off (todo
        //     LOOP-BODY-FIXED-PHASE-MISMATCH) ===
        //
        // An off-rails (Absolute) ExoBallistic / ExoPropulsive section is stored as lat/lon/alt
        // against the body and replayed with its current turn, while the on-rails conic it hands
        // off to replays where it was in space. So it counts as a body-fixed segment for rule 2:
        // with an inertial orbit of the same body in the set, the body's rotation is locked.

        // GA-2's host shape (minmus-orbit-recorded, B12): a Kerbin pad ascent, a Kerbin orbit,
        // the off-rails node line-up at Minmus, the on-rails Minmus approach, the 1x warp-out and
        // the capture burn, at the fixture's real UTs.
        private const double Ga2Ut0 = 34.44;
        private const double Ga2LineUpStart = 276404.2;
        private const double Ga2CheckpointStart = 276411.27;
        private const double Ga2WarpOut = 277001.13;
        private const double Ga2BurnStart = 277007.09;
        private const double Ga2BurnEnd = 277024.79;

        internal static RecordingTree Ga2LikeTree(ReferenceFrame minmusFrame = ReferenceFrame.Absolute,
            bool withMinmusApproach = false)
        {
            var ascent = SurfaceLeg("s", Ga2Ut0, 212.2, "Kerbin");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            var main = OrbitLeg("o", 212.2, 270000.0, "Kerbin");
            main.ChainId = "C"; main.ChainIndex = 1;
            var lineUp = AbsoluteSection(SegmentEnvironment.ExoBallistic, Ga2LineUpStart, Ga2CheckpointStart, "Minmus");
            lineUp.referenceFrame = minmusFrame;
            main.TrackSections.Add(lineUp);
            WithSoiEntry(main, Ga2CheckpointStart, Ga2WarpOut, "Minmus", checkpointOnly: true);
            var warpOut = AbsoluteSection(SegmentEnvironment.ExoBallistic, Ga2WarpOut, Ga2BurnStart, "Minmus");
            warpOut.referenceFrame = minmusFrame;
            main.TrackSections.Add(warpOut);
            var burn = AbsoluteSection(SegmentEnvironment.ExoPropulsive, Ga2BurnStart, Ga2BurnEnd, "Minmus");
            burn.referenceFrame = minmusFrame;
            main.TrackSections.Add(burn);
            if (withMinmusApproach)
                main.TrackSections.Add(AbsoluteSection(SegmentEnvironment.Approach, Ga2BurnEnd, Ga2BurnEnd + 300.0, "Minmus"));
            main.ExplicitEndUT = withMinmusApproach ? Ga2BurnEnd + 300.0 : Ga2BurnEnd;
            return TreeOf("t", ascent, main);
        }

        [Fact]
        public void Extract_OffRailsBurnAtMinmusHandingOffToItsConic_LocksMinmusRotation()
        {
            // The confirmed defect: an orbit-only Minmus arrival emitted no Rotation(Minmus), so
            // a loop offset that is not whole Minmus days put the warp-out and the capture burn
            // off the conic (GA-2 cycle 1: 241.2 deg). The off-rails Minmus sections are now
            // body-fixed segments, referenced at the earliest of them (the node line-up).
            var ex = Extract(Ga2LikeTree(), StockFake());

            Assert.Equal("Kerbin", ex.LaunchBodyName);
            Assert.Equal(Support.Supported, ex.Support);
            Assert.Equal(3, ex.Constraints.Count);
            PhaseConstraint kerbin = ex.Constraints.Single(c => c.Kind == ConstraintKind.Rotation && c.BodyName == "Kerbin");
            Assert.False(kerbin.FromExoBodyFixed);
            Assert.Equal(0.0, kerbin.PhaseOffsetSeconds);
            PhaseConstraint minmusRot = ex.Constraints.Single(c => c.Kind == ConstraintKind.Rotation && c.BodyName == "Minmus");
            Assert.True(minmusRot.FromExoBodyFixed);
            Assert.Equal(40400.0, minmusRot.PeriodSeconds);
            Assert.Equal(Ga2LineUpStart - Ga2Ut0, minmusRot.PhaseOffsetSeconds, 6);
            Assert.Contains(" exo-body-fixed P=40400 ", minmusRot.ToString());
            Assert.Single(ex.Constraints, c => c.Kind == ConstraintKind.Orbital && c.BodyName == "Minmus");
            Assert.True(MissionPeriodicity.IsTransitedBodyRotation(minmusRot, ex.LaunchBodyName));

            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("ExtractConstraints: Rotation(Minmus) from an off-rails exo section off=276369.76")
                && l.Contains("no surface segment of Minmus"));
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("ExtractConstraints: tree=t members=2 launchBody=Kerbin")
                && l.Contains("constraints=3")
                && l.Contains("Rotation(Minmus) exo-body-fixed P=40400 off=276369.76"));
        }

        [Fact]
        public void Extract_RelativeFrameSectionsAtMinmus_DoNotLockItsRotation()
        {
            // Anchor-local Relative sections are not body-fixed: no Rotation(Minmus).
            var ex = Extract(Ga2LikeTree(ReferenceFrame.Relative), StockFake());

            Assert.DoesNotContain(ex.Constraints, c => c.Kind == ConstraintKind.Rotation && c.BodyName == "Minmus");
            Assert.Equal(2, ex.Constraints.Count);
            Assert.DoesNotContain(logLines, l => l.Contains("from an off-rails exo section"));
        }

        [Fact]
        public void Extract_OffRailsSectionWithNoConicOfItsBody_ImposesNothing()
        {
            // The hand-off gate is unchanged: an off-rails coast at Minmus with no inertial
            // Minmus orbit in the set is body-fixed end to end and free at any time.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            var orbit = OrbitLeg("o", 1100, 5000, "Kerbin");
            orbit.ChainId = "C"; orbit.ChainIndex = 1;
            orbit.TrackSections.Add(AbsoluteSection(SegmentEnvironment.ExoBallistic, 5000, 6000, "Minmus"));

            var ex = Extract(TreeOf("t", ascent, orbit), StockFake());

            Assert.Single(ex.Constraints);
            Assert.Equal("Kerbin", ex.Constraints[0].BodyName);
            Assert.False(ex.Constraints[0].FromExoBodyFixed);
        }

        [Fact]
        public void Extract_LandingWithAnEarlierCaptureBurn_KeepsTheSurfaceReference()
        {
            // A body with both a surface-class segment and an earlier off-rails burn keeps the
            // surface start as its rotation reference (and is not marked exo): the deorbit
            // alignment and the pre-landing trim read the same UT as before.
            var ex = Extract(Ga2LikeTree(withMinmusApproach: true), StockFake());

            PhaseConstraint minmusRot = ex.Constraints.Single(c => c.Kind == ConstraintKind.Rotation && c.BodyName == "Minmus");
            Assert.False(minmusRot.FromExoBodyFixed);
            Assert.Equal(Ga2BurnEnd - Ga2Ut0, minmusRot.PhaseOffsetSeconds, 6);
            Assert.DoesNotContain(logLines, l => l.Contains("from an off-rails exo section"));
        }

        [Fact]
        public void Extract_OrbitStartOffRailsThenOnRails_LocksTheLaunchBodyRotation()
        {
            // The launch side: a mission that starts off rails in Kerbin orbit and then warps
            // hands a body-fixed stretch to a Kerbin conic, so Kerbin's turn is locked. It is a
            // seam, not a pad, so the alignment knob governs it like a transited body's (Loose,
            // dropped under Drop). A bare on-rails orbit still imposes nothing
            // (Extract_SingleBodyOrbit_NoSurface_EmptyConstraintSet).
            var start = ChainLeg("r", 0, 1000, 1100, "Kerbin");
            start.TrackSections.Add(AbsoluteSection(SegmentEnvironment.ExoBallistic, 1000, 1100, "Kerbin"));
            var orbit = OrbitLeg("o", 1100, 5000, "Kerbin");
            orbit.ChainId = "C"; orbit.ChainIndex = 1;

            var ex = Extract(TreeOf("t", start, orbit), StockFake());

            Assert.Equal("Kerbin", ex.LaunchBodyName);
            PhaseConstraint rot = Assert.Single(ex.Constraints);
            Assert.Equal(ConstraintKind.Rotation, rot.Kind);
            Assert.Equal("Kerbin", rot.BodyName);
            Assert.True(rot.FromExoBodyFixed);
            Assert.Equal(0.0, rot.PhaseOffsetSeconds);
            Assert.True(MissionPeriodicity.IsTransitedBodyRotation(rot, ex.LaunchBodyName));
        }

        [Fact]
        public void ExoOnlyLaunchBodyRotation_IsKnobGoverned_ThePadIsNot()
        {
            var pad = new PhaseConstraint
            {
                Kind = ConstraintKind.Rotation, BodyName = "Kerbin", PeriodSeconds = KerbinRotation,
            };
            var exo = pad;
            exo.FromExoBodyFixed = true;
            var fake = StockFake();

            Assert.False(MissionPeriodicity.IsTransitedBodyRotation(pad, "Kerbin"));
            Assert.True(MissionPeriodicity.IsTransitedBodyRotation(exo, "Kerbin"));
            Assert.False(MissionPeriodicity.IsTransitedBodyRotation(exo, null));
            // Loose widens only the knob-governed one to 5 deg of spin; Tight keeps both tight.
            double padTol = MissionPeriodicity.ScheduleToleranceSecondsFor(
                pad, fake, "Kerbin", TransitedBodyRotationMode.Loose);
            double exoTol = MissionPeriodicity.ScheduleToleranceSecondsFor(
                exo, fake, "Kerbin", TransitedBodyRotationMode.Loose);
            Assert.Equal(KerbinRotation * 5.0 / 360.0, exoTol, 6);
            Assert.True(padTol < exoTol / 10.0, "pad " + padTol + " exo " + exoTol);
            Assert.Equal(padTol, MissionPeriodicity.ScheduleToleranceSecondsFor(
                exo, fake, "Kerbin", TransitedBodyRotationMode.Tight), 9);
        }

        [Theory]
        [InlineData("Loose", 150)]
        [InlineData("Drop", 50)]
        public void Build_Ga2LikeMinmusLoop_RelaunchesOnlyWhereMinmusHasTurnedWhole(
            string modeName, int expectedKerbinDays)
        {
            var mode = (TransitedBodyRotationMode)Enum.Parse(typeof(TransitedBodyRotationMode), modeName);
            // GA-2's loop: pad-aligned, Minmus intercept within its SOI band. Before the fix the
            // first window was 50 Kerbin days (Minmus 241.2 deg off its recorded turn). With the
            // exo lock and the shipped Loose band (5 deg = 561 s of Minmus spin) the first window
            // is 150 days, where Minmus is 3.7 deg (415 s) off; Drop removes the transited lock
            // and the 50-day window comes back.
            var tree = Ga2LikeTree();
            var committed = new List<Recording>(tree.Recordings.Values);
            var fake = StockFake();

            var set = MissionLoopUnitBuilder.Build(
                new[] { LoopMissionFor("t", Ga2BurnEnd + 100.0) }, new[] { tree }, committed, 30.0, fake, mode);

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            Assert.NotNull(unit.RelaunchSchedule);
            double first = unit.RelaunchSchedule.FirstLaunchUT;
            Assert.Equal(Ga2Ut0 + expectedKerbinDays * KerbinRotation, first, 3);
            if (mode == TransitedBodyRotationMode.Loose)
            {
                double minmusResidual = MissionPeriodicity.CircularPhaseError(first - Ga2Ut0, 40400.0);
                Assert.InRange(minmusResidual, 413.0, 416.0);
            }
        }

        // --- The exo-lock wait cap (owner ruling 2026-12-08: 120 home-world solar days) ---

        private const string ExoCapLine = "exo lock wait over the cap";

        private static GhostPlaybackLogic.LoopUnit BuildGa2Like(FakeBodyInfo fake,
            TransitedBodyRotationMode mode = TransitedBodyRotationMode.Loose)
        {
            var tree = Ga2LikeTree();
            var committed = new List<Recording>(tree.Recordings.Values);
            var set = MissionLoopUnitBuilder.Build(
                new[] { LoopMissionFor("t", Ga2BurnEnd + 100.0) }, new[] { tree }, committed, 30.0, fake, mode);
            Assert.True(set.TryGetUnitForMember(0, out var unit));
            return unit;
        }

        [Fact]
        public void Build_Ga2LikeMinmusLoop_HomeKerbin_TakesTheLinedUpCycleUnderTheCap()
        {
            // GA-2's Minmus loop: lining Minmus's turn up costs 100 Kerbin days beyond the 50-day
            // window it had without the exo lock, under the 120-day cap read from Kerbin, so the
            // loop takes the lined-up 150-day cycle, with no cap line and no cap amber.
            var fake = StockFake();
            fake.Home = "Kerbin";
            var unit = BuildGa2Like(fake);
            Assert.NotNull(unit.RelaunchSchedule);
            Assert.Equal(Ga2Ut0 + 150 * KerbinRotation, unit.RelaunchSchedule.FirstLaunchUT, 3);
            Assert.Null(unit.ExoLockAmberReason);
            Assert.DoesNotContain(logLines, l => l.Contains(ExoCapLine));
        }

        [Fact]
        public void Build_GillyLikeSpin_LinedUpWindowOverTheCap_KeepsTodaysWindowWithAmber()
        {
            // The same loop around a moon that spins like Gilly (28255 s): its turn lines up only
            // 750 Kerbin days out, about 698 solar days past the window without the lock, so the
            // loop keeps that 50-day window, says why (amber) and logs one line naming the body,
            // the would-be wait and the cap.
            var fake = StockFake();
            fake.Rotation["Minmus"] = 28255.0;
            fake.Home = "Kerbin";
            var unit = BuildGa2Like(fake);
            Assert.NotNull(unit.RelaunchSchedule);
            Assert.Equal(Ga2Ut0 + 50 * KerbinRotation, unit.RelaunchSchedule.FirstLaunchUT, 3);
            Assert.NotNull(unit.ExoLockAmberReason);
            Assert.Contains("Minmus", unit.ExoLockAmberReason);
            Assert.Contains("over the 120-day limit", unit.ExoLockAmberReason);
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains(ExoCapLine)
                && l.Contains("body=Minmus") && l.Contains("wait=1508459") && l.Contains("cap=2592000s")
                && l.Contains("(120 home solar days)"));

            // Without a known home world there is no cap: the far lined-up window (750 days).
            logLines.Clear();
            fake.Home = null;
            var uncapped = BuildGa2Like(fake);
            Assert.Equal(Ga2Ut0 + 750 * KerbinRotation, uncapped.RelaunchSchedule.FirstLaunchUT, 3);
            Assert.Null(uncapped.ExoLockAmberReason);
            Assert.DoesNotContain(logLines, l => l.Contains(ExoCapLine));
        }

        [Fact]
        public void ExoLockWaitCap_ReadsTheHomeWorldSolarDay()
        {
            // Stock Kerbin: sidereal 21549.425 s, year 9203545 s -> a 21600 s solar day.
            Assert.Equal(21600.0, MissionPeriodicity.SolarDaySeconds(KerbinRotation, KerbinOrbit), 1);
            Assert.Equal(432000.0, MissionPeriodicity.SolarDaySeconds(432000.0, double.NaN), 6);
            Assert.True(double.IsNaN(MissionPeriodicity.SolarDaySeconds(65517.86, 65517.86)));
            Assert.True(double.IsNaN(MissionPeriodicity.SolarDaySeconds(double.NaN, KerbinOrbit)));

            var fake = StockFake();
            Assert.True(double.IsNaN(MissionPeriodicity.ExoLockWaitCapSeconds(fake)));   // no home: no cap
            fake.Home = "Kerbin";
            Assert.InRange(MissionPeriodicity.ExoLockWaitCapSeconds(fake), 120.0 * 21599.9, 120.0 * 21600.1);
            // A planet pack's home world: its own solar day, never a hardcoded 21600 s.
            fake.Home = "Duna";
            double dunaDay = MissionPeriodicity.SolarDaySeconds(65517.86, DunaOrbit);
            Assert.Equal(120.0 * dunaDay, MissionPeriodicity.ExoLockWaitCapSeconds(fake), 6);
            Assert.True(dunaDay > 65517.86);
            fake.Home = "Nowhere";
            Assert.True(double.IsNaN(MissionPeriodicity.ExoLockWaitCapSeconds(fake)));

            // The decision itself: over the cap only strictly past it; unknown cap keeps the lock.
            Assert.True(MissionPeriodicity.ExoLockWaitWithinCap(100.0, 0.0, 100.0, out double w));
            Assert.Equal(100.0, w, 6);
            Assert.False(MissionPeriodicity.ExoLockWaitWithinCap(100.5, 0.0, 100.0, out _));
            Assert.True(MissionPeriodicity.ExoLockWaitWithinCap(1.0e12, 0.0, double.NaN, out _));
        }

        [Fact]
        public void PadAndLandingLocks_AreNeverCapped()
        {
            // Only exo-body-fixed rotations leave the alternate set; the pad, a landing and every
            // orbital constraint stay, so a loop with no exo lock never runs the cap at all.
            var pad = new PhaseConstraint { Kind = ConstraintKind.Rotation, BodyName = "Kerbin", PeriodSeconds = KerbinRotation };
            var landing = new PhaseConstraint { Kind = ConstraintKind.Rotation, BodyName = "Mun", PeriodSeconds = MunRotation };
            var exo = new PhaseConstraint { Kind = ConstraintKind.Rotation, BodyName = "Minmus", PeriodSeconds = 40400.0, FromExoBodyFixed = true };
            var orbit = new PhaseConstraint { Kind = ConstraintKind.Orbital, BodyName = "Minmus", PeriodSeconds = MinmusOrbit, RelativeToParent = true };
            var all = new List<PhaseConstraint> { pad, landing, exo, orbit };
            Assert.True(MissionPeriodicity.HasExoBodyFixedRotation(all));
            Assert.Equal(new[] { pad, landing, orbit }, MissionPeriodicity.WithoutExoBodyFixedRotations(all));
            Assert.Equal("Minmus", MissionPeriodicity.DescribeExoBodyFixedBodies(all));
            Assert.False(MissionPeriodicity.HasExoBodyFixedRotation(new List<PhaseConstraint> { pad, landing, orbit }));

            // The GA-2 loop under Drop keeps only the pad and Minmus's orbit: a home world whose
            // solar day is a fraction of a second (cap ~0) leaves its 50-day pad window alone.
            var fake = StockFake();
            fake.Rotation["Tiny"] = 1.0e-3;
            fake.Home = "Tiny";
            Assert.True(MissionPeriodicity.ExoLockWaitCapSeconds(fake) < 1.0);
            var unit = BuildGa2Like(fake, TransitedBodyRotationMode.Drop);
            Assert.Equal(Ga2Ut0 + 50 * KerbinRotation, unit.RelaunchSchedule.FirstLaunchUT, 3);
            Assert.Null(unit.ExoLockAmberReason);
            Assert.DoesNotContain(logLines, l => l.Contains(ExoCapLine));
        }

        [Theory]
        [InlineData("Mun", new[] { "Kerbin", "Minmus" }, "Kerbin")]
        [InlineData("Mun", new[] { "Kerbin" }, "Kerbin")]
        [InlineData("Mun", new string[0], null)]                   // never leaves the moon
        [InlineData("Mun", new[] { "Kerbin", "Duna" }, null)]      // leaves the planet's SOI
        [InlineData("Mun", new[] { "Kerbin", "Sun" }, null)]
        [InlineData("Kerbin", new[] { "Mun" }, null)]              // launch body is a planet
        [InlineData("Kerbin", new[] { "Duna" }, null)]
        [InlineData("Sun", new[] { "Kerbin" }, null)]
        [InlineData(null, new[] { "Kerbin" }, null)]
        public void ResolveMoonRootedFrameParent_TruthTable(string launch, string[] others, string expected)
        {
            var bodies = new List<KeyValuePair<string, double>>();
            if (launch != null)
                bodies.Add(new KeyValuePair<string, double>(launch, 0.0));
            for (int i = 0; i < others.Length; i++)
                bodies.Add(new KeyValuePair<string, double>(others[i], i + 1.0));
            Assert.Equal(expected,
                MissionPeriodicity.ResolveMoonRootedFrameParent(launch, bodies, StockFake()));
        }

        [Fact]
        public void Extract_TransientFlyby_OrbitalConstraintPresent()
        {
            // Guards: a NON-capturing flyby (the recording still only reaches the body where it
            // will be) is just as binding as a capture - the SOI-change rule registers it via the
            // bodyName field. The transfer enters Mun's SOI then leaves back to Kerbin.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithSoiEntry(transfer, 1600, 1900, "Mun");    // brief Mun pass
            WithSoiEntry(transfer, 1900, 3000, "Kerbin"); // back out to Kerbin (no capture)
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);

            var ex = Extract(tree, StockFake());

            Assert.Contains(ex.Constraints, c => c.Kind == ConstraintKind.Orbital && c.BodyName == "Mun");
            Assert.Equal(Support.Supported, ex.Support); // same-parent Mun pass is solvable
        }

        [Fact]
        public void Extract_BackgroundedCheckpointBridgedSoi_SurfacesBodyChange()
        {
            // Guards: a backgrounded/on-rails SOI change that only appears in the
            // OrbitalCheckpoint section's checkpoints (NOT the flat OrbitSegments cache) still
            // surfaces the Mun bodyName change - otherwise a backgrounded transfer would silently
            // extract zero Orbital(Mun) constraints and mis-schedule (CLAUDE.md / design Edge case).
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithSoiEntry(transfer, 1600, 2000, "Mun", checkpointOnly: true); // checkpoint only
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);

            // Confirm the flat cache has NO Mun segment (only the checkpoint section does).
            Assert.DoesNotContain(transfer.OrbitSegments, s => s.bodyName == "Mun");

            var ex = Extract(tree, StockFake());

            Assert.Contains(ex.Constraints, c => c.Kind == ConstraintKind.Orbital && c.BodyName == "Mun");
        }

        [Fact]
        public void Extract_PredictedTail_DoesNotEmitConstraint()
        {
            // Guards: a predicted (extrapolated ballistic) tail into Mun is NOT a recorded
            // intercept and must not become an Orbital constraint.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            // Predicted Mun segment.
            var predicted = new OrbitSegment { startUT = 1600, endUT = 2000, bodyName = "Mun",
                semiMajorAxis = -720000, isPredicted = true };
            transfer.OrbitSegments.Add(predicted);
            transfer.ExplicitEndUT = 2000;
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);

            var ex = Extract(tree, StockFake());

            Assert.DoesNotContain(ex.Constraints, c => c.Kind == ConstraintKind.Orbital && c.BodyName == "Mun");
        }

        [Fact]
        public void Extract_AscentTrimmed_DropsRotationConstraint()
        {
            // Guards: trimming the launch interval away removes the inherited rotation constraint
            // (the bare inertial orbit alone is free). A pod "L" records a surface section [100,200]
            // then continues to orbit [200,800]; a probe decouples at 200, creating two composition
            // intervals on L's through-line (launch [100,200] head "L", post-decouple orbit
            // [200,800] head "L/seg1"). Excluding "L" start-trims the pod to the decouple (200), so
            // the surface section falls outside the window and the rotation constraint drops.
            var pod = new Recording
            {
                RecordingId = "L",
                VesselName = "Pod",
                IsDebris = false,
                ExplicitStartUT = 100,
                ExplicitEndUT = 800,
                StartBodyName = "Kerbin",
                SegmentBodyName = "Kerbin"
            };
            // Surface ascent [100,200] then orbit [200,800], both Kerbin.
            pod.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = 100,
                endUT = 200,
                frames = new List<TrajectoryPoint> { Pt(100, "Kerbin"), Pt(200, "Kerbin") },
                checkpoints = new List<OrbitSegment>()
            });
            pod.OrbitSegments.Add(new OrbitSegment { startUT = 200, endUT = 800, bodyName = "Kerbin",
                semiMajorAxis = 700000 });
            pod.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint,
                startUT = 200,
                endUT = 800,
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment> { new OrbitSegment { startUT = 200, endUT = 800,
                    bodyName = "Kerbin", semiMajorAxis = 700000 } }
            });
            // A probe decouples at 200 (a structural peel) -> the post-decouple survivor interval.
            var probe = new Recording
            {
                RecordingId = "p",
                VesselName = "Probe",
                IsDebris = false,
                ExplicitStartUT = 200,
                ExplicitEndUT = 260,
                StartBodyName = "Kerbin",
                ParentAnchorRecordingId = "L"
            };
            var tree = new RecordingTree { Id = "t", RootRecordingId = "L" };
            tree.Recordings["L"] = pod;
            tree.Recordings["p"] = probe;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "dp",
                Type = BranchPointType.JointBreak,
                UT = 200,
                SplitCause = "DECOUPLE",
                ParentRecordingIds = new List<string> { "L" },
                ChildRecordingIds = new List<string> { "p" }
            });

            // Sanity: with no exclusions the launch rotation constraint IS present.
            var full = Extract(tree, StockFake());
            Assert.Contains(full.Constraints, c => c.Kind == ConstraintKind.Rotation && c.BodyName == "Kerbin");

            // Exclude the launch interval ("L") + the peeled probe ("p"): start-trim the pod to 200,
            // dropping the surface ascent. The bare orbit is free -> no rotation constraint.
            var ex = Extract(tree, StockFake(), new HashSet<string> { "L", "p" });
            Assert.DoesNotContain(ex.Constraints, c => c.Kind == ConstraintKind.Rotation);
            Assert.Equal(200.0, ex.UT0); // start-trimmed to the decouple
        }

        [Fact]
        public void Extract_NoMembers_EmptyAndNaNUt0()
        {
            // Guards: an empty included set (no committed members) returns empty with NaN UT0
            // and Supported - it does not throw or invent a body.
            var tree = TreeOf("t", OrbitLeg("o", 100, 200, "Kerbin"));
            var committed = new List<Recording>(); // nothing committed
            var (view, compRoots) = Models(tree);

            var ex = MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, committed, new HashSet<string>(), StockFake());

            Assert.Empty(ex.Constraints);
            Assert.True(double.IsNaN(ex.UT0));
            Assert.Equal(Support.Supported, ex.Support);
        }

        [Fact]
        public void Extract_ZeroRotationPeriod_NoRotationConstraint()
        {
            // Guards: a body with rotationPeriod == 0 (or NaN) produces no rotation constraint
            // (no divide-by-zero downstream). Includes the surface<->inertial-orbit hand-off so the
            // zero-rotation-period guard is the reason the constraint is dropped, not the missing
            // hand-off.
            var fake = StockFake();
            fake.Rotation["Kerbin"] = 0.0;
            var surface = SurfaceLeg("s", 100, 200, "Kerbin");
            var orbit = OrbitLeg("o", 200, 800, "Kerbin");
            surface.ChainId = "C"; surface.ChainIndex = 0;
            orbit.ChainId = "C"; orbit.ChainIndex = 1;
            var tree = TreeOf("t", surface, orbit);

            var ex = Extract(tree, fake);

            Assert.DoesNotContain(ex.Constraints, c => c.Kind == ConstraintKind.Rotation);
        }

        [Fact]
        public void Extract_RetrogradeRotation_UsesMagnitude()
        {
            // Guards: a retrograde (negative) rotation period is read by magnitude, not skipped.
            // Needs the surface<->inertial-orbit hand-off (surface + orbit of the same body) for the
            // Rotation(B) constraint to be emitted at all (a bare surface arc imposes no constraint).
            var fake = StockFake();
            fake.Rotation["Kerbin"] = -KerbinRotation;
            var surface = SurfaceLeg("s", 100, 200, "Kerbin");
            var orbit = OrbitLeg("o", 200, 800, "Kerbin");
            surface.ChainId = "C"; surface.ChainIndex = 0;
            orbit.ChainId = "C"; orbit.ChainIndex = 1;
            var tree = TreeOf("t", surface, orbit);

            var ex = Extract(tree, fake);

            PhaseConstraint rot = ex.Constraints.Single(c => c.Kind == ConstraintKind.Rotation);
            Assert.Equal(KerbinRotation, rot.PeriodSeconds); // magnitude
        }

        [Fact]
        public void Extract_MunSurfaceAndIntercept_TidallyLockedSharePeriod()
        {
            // Guards: a Mun-surface segment's rotation constraint and a Mun intercept's orbital
            // constraint carry the SAME period (Mun is tidally locked, rotationPeriod==orbit.period)
            // - the joint-resonance solver collapses these for free (Phase 1 tidal-lock case).
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithSoiEntry(transfer, 1600, 2000, "Mun");
            var munLanding = SurfaceLeg("m", 2000, 2500, "Mun");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            munLanding.ChainId = "C"; munLanding.ChainIndex = 2;
            var tree = TreeOf("t", ascent, transfer, munLanding);

            var ex = Extract(tree, StockFake());

            PhaseConstraint munRot = ex.Constraints.Single(
                c => c.Kind == ConstraintKind.Rotation && c.BodyName == "Mun");
            PhaseConstraint munOrb = ex.Constraints.Single(
                c => c.Kind == ConstraintKind.Orbital && c.BodyName == "Mun");
            Assert.Equal(munRot.PeriodSeconds, munOrb.PeriodSeconds); // both == MunOrbit
            Assert.Equal(MunOrbit, munRot.PeriodSeconds);
        }

        [Fact]
        public void Extract_RendezvousRelativeSection_UnsupportedRendezvous()
        {
            // Guards: a controlled member with a Relative TrackSection anchored to another vessel
            // (a rendezvous/dock) is detected and reported unsupported - the body-only solver
            // cannot model alignment to a vessel.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var rendezvous = OrbitLeg("o", 1100, 1600, "Kerbin");
            rendezvous.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Relative,
                source = TrackSectionSource.Active,
                startUT = 1200,
                endUT = 1500,
                anchorVesselId = 4242, // anchored to a live vessel
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment>()
            });
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            rendezvous.ChainId = "C"; rendezvous.ChainIndex = 1;
            var tree = TreeOf("t", ascent, rendezvous);

            var ex = Extract(tree, StockFake());

            Assert.Equal(Support.UnsupportedRendezvous, ex.Support);
            Assert.Contains("rendezvous", ex.UnsupportedReason);
        }

        [Fact]
        public void Extract_LogsVerboseSummary()
        {
            // Guards: the per-extraction Verbose summary (the Diagnostic Logging contract) is
            // emitted with the mission tag, support flag, and constraint list.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithSoiEntry(transfer, 1600, 2000, "Mun");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);

            Extract(tree, StockFake());

            Assert.Contains(logLines, l =>
                l.Contains("[MissionPeriodicity]") && l.Contains("ExtractConstraints") &&
                l.Contains("support=Supported") && l.Contains("Orbital(Mun)"));
        }

        [Fact]
        public void Extract_MinmusAlsoDirectChild_Supported()
        {
            // Guards: Minmus (also a direct child of Kerbin) is same-parent and solvable, distinct
            // from Mun, with its own orbit period.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 2000, "Kerbin");
            WithSoiEntry(transfer, 2000, 2500, "Minmus");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);

            var ex = Extract(tree, StockFake());

            PhaseConstraint orb = ex.Constraints.Single(c => c.Kind == ConstraintKind.Orbital);
            Assert.Equal("Minmus", orb.BodyName);
            Assert.Equal(MinmusOrbit, orb.PeriodSeconds);
            Assert.False(orb.RelativeToParent);
            Assert.Equal(Support.Supported, ex.Support);
        }

        // ===================== M4a: VesselOrbital (station rendezvous) =====================
        // Tier 1 of docs/dev/design-mission-phasing-alignment.md: the extraction flip from
        // blanket UnsupportedRendezvous to a VesselOrbital constraint for the supported shape
        // (exactly ONE same-parent closed-orbit vessel anchor), the fail-closed rejects, the D3
        // drift amber, the tolerance, and the solver integration.

        private const double StationPeriod = 1800.0;       // a ~100 km LKO-ish station orbit
        private const uint StationPid = 4242;
        private const double KerbinMu = 3.5316e12;

        // Adds a vessel-anchored Relative section (a rendezvous/dock leg) to a member recording.
        private static Recording WithRendezvous(Recording rec, double start, double end,
            uint anchorPid, string anchorRecId = null)
        {
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Relative,
                source = TrackSectionSource.Active,
                startUT = start,
                endUT = end,
                anchorVesselId = anchorPid,
                anchorRecordingId = anchorRecId,
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment>()
            });
            return rec;
        }

        // The canonical LKO-resupply shape: Kerbin ascent + Kerbin orbit with a rendezvous
        // Relative section [1200,1500] anchored to the station pid.
        private static RecordingTree ResupplyTree(uint anchorPid = StationPid,
            string anchorRecId = null)
        {
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var rendezvous = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithRendezvous(rendezvous, 1200, 1500, anchorPid, anchorRecId);
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            rendezvous.ChainId = "C"; rendezvous.ChainIndex = 1;
            return TreeOf("t", ascent, rendezvous);
        }

        // A StockFake whose live save contains the station: pid -> (period, orbited body).
        private static FakeBodyInfo StationFake(
            double period = StationPeriod, string body = "Kerbin")
        {
            var f = StockFake();
            f.VesselOrbits[StationPid] = (period, body);
            f.Mu["Kerbin"] = KerbinMu;
            return f;
        }

        // Semi-major axis whose elliptical period around mu is t (inverse of OrbitalPeriod).
        private static double SmaForPeriod(double t, double mu)
            => Math.Pow(mu * Math.Pow(t / (2.0 * Math.PI), 2.0), 1.0 / 3.0);

        // A committed (non-member) station recording with one non-predicted OrbitSegment.
        private static Recording StationRecording(string id, double start, double end,
            string body, double sma)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Station",
                IsDebris = false,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                StartBodyName = body,
                SegmentBodyName = body
            };
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = start,
                endUT = end,
                bodyName = body,
                semiMajorAxis = sma
            });
            return rec;
        }

        [Fact]
        public void Extract_SingleSameParentAnchor_EmitsVesselOrbital()
        {
            // Test 1: the supported shape (exactly one same-parent closed-orbit anchor) emits a
            // VesselOrbital constraint - live period, offset = first rendezvous UT - UT0, anchor
            // pid - and Support stays Supported (no more blanket UnsupportedRendezvous).
            var ex = Extract(ResupplyTree(), StationFake());

            Assert.Equal(Support.Supported, ex.Support);
            Assert.Null(ex.UnsupportedReason);
            PhaseConstraint vo = ex.Constraints.Single(c => c.Kind == ConstraintKind.VesselOrbital);
            Assert.Equal("Kerbin", vo.BodyName);                 // the ORBITED body
            Assert.Equal(StationPeriod, vo.PeriodSeconds);       // the LIVE period
            Assert.Equal(StationPid, vo.AnchorVesselPid);
            Assert.Equal(200.0, vo.PhaseOffsetSeconds);          // 1200 - 1000
            Assert.False(vo.RelativeToParent);
            Assert.Null(ex.DriftAmberReason);                    // no anchor recording -> no compare
            // The pad rotation is still extracted alongside (the LKO-resupply two-constraint shape).
            Assert.Contains(ex.Constraints,
                c => c.Kind == ConstraintKind.Rotation && c.BodyName == "Kerbin");
        }

        [Fact]
        public void Extract_MultipleSectionsSamePid_CollapseToEarliestUT()
        {
            // Test 2: several Relative sections to the SAME pid (approach, dock, undock, redock)
            // collapse to ONE constraint at the EARLIEST overlap UT (timeline rigidity aligns the
            // later same-vessel events automatically, design note 5.2).
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var rendezvous = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithRendezvous(rendezvous, 1400, 1500, StationPid);  // the LATER redock first in list
            WithRendezvous(rendezvous, 1200, 1300, StationPid);
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            rendezvous.ChainId = "C"; rendezvous.ChainIndex = 1;
            var tree = TreeOf("t", ascent, rendezvous);

            var ex = Extract(tree, StationFake());

            PhaseConstraint vo = ex.Constraints.Single(c => c.Kind == ConstraintKind.VesselOrbital);
            Assert.Equal(200.0, vo.PhaseOffsetSeconds); // earliest overlap (1200), not the redock
        }

        [Fact]
        public void Extract_TwoDistinctPids_UnsupportedRendezvous()
        {
            // Test 3: a multi-rendezvous tour (two DISTINCT vessel anchors in one window) stays
            // fail-closed - one constraint cannot phase two independent stations.
            var fake = StationFake();
            fake.VesselOrbits[5555] = (2400.0, "Kerbin"); // second station, also resolvable
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var rendezvous = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithRendezvous(rendezvous, 1200, 1300, StationPid);
            WithRendezvous(rendezvous, 1400, 1500, 5555);
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            rendezvous.ChainId = "C"; rendezvous.ChainIndex = 1;
            var tree = TreeOf("t", ascent, rendezvous);

            var ex = Extract(tree, fake);

            Assert.Equal(Support.UnsupportedRendezvous, ex.Support);
            Assert.Contains("multi-rendezvous", ex.UnsupportedReason);
            Assert.DoesNotContain(ex.Constraints, c => c.Kind == ConstraintKind.VesselOrbital);
        }

        // A committed station recording (its own flight, typically another tree) the
        // anchor-recording-only sections resolve through.
        private static Recording StationRecording(string recId, uint pid, string guid = null)
            => new Recording { RecordingId = recId, VesselPersistentId = pid, RecordedVesselGuid = guid };

        [Fact]
        public void Extract_AnchorRecordingOnlySection_ResolvesThroughCommittedRecording()
        {
            // Test 4 (contract OVERTURNED by the 2026-06-11 playtest): the recorder deliberately
            // ZEROES anchorVesselId whenever it stamps anchorRecordingId (FlightRecorder
            // serialization checkpoints), so anchor-recording-only is the NORMAL recorded shape
            // for a station rendezvous. The pid resolves through the committed anchor recording
            // (recorded pid + launch guid), then the live orbit as usual.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var rendezvous = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithRendezvous(rendezvous, 1200, 1500, 0, "station-rec");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            rendezvous.ChainId = "C"; rendezvous.ChainIndex = 1;
            var tree = TreeOf("t", ascent, rendezvous);
            var fake = StationFake();
            fake.VesselGuids[StationPid] = "11111111-1111-1111-1111-111111111111";
            var station = StationRecording("station-rec", StationPid,
                "11111111-1111-1111-1111-111111111111");

            var ex = Extract(tree, fake, extraCommitted: new List<Recording> { station });

            Assert.Equal(Support.Supported, ex.Support);
            PhaseConstraint vo = ex.Constraints.Single(c => c.Kind == ConstraintKind.VesselOrbital);
            Assert.Equal(StationPid, vo.AnchorVesselPid);
            Assert.Equal(200.0, vo.PhaseOffsetSeconds);
        }

        [Fact]
        public void Extract_AnchorRecordingNotCommitted_UnsupportedRendezvous()
        {
            // An anchor-recording-only section whose recording id resolves to NOTHING in the
            // committed set cannot identify the live anchor - fail closed.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var rendezvous = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithRendezvous(rendezvous, 1200, 1500, 0, "station-rec");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            rendezvous.ChainId = "C"; rendezvous.ChainIndex = 1;
            var tree = TreeOf("t", ascent, rendezvous);

            var ex = Extract(tree, StationFake());

            Assert.Equal(Support.UnsupportedRendezvous, ex.Support);
            Assert.Contains("not in the committed set", ex.UnsupportedReason);
        }

        [Fact]
        public void Extract_AnchorRecordingIsDifferentLaunch_UnsupportedRendezvous()
        {
            // The craft-baked-pid trap: the live vessel carrying the recorded pid is a DIFFERENT
            // launch of the same craft (launch guids conclusively differ) - it must not read as
            // the recorded station.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var rendezvous = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithRendezvous(rendezvous, 1200, 1500, 0, "station-rec");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            rendezvous.ChainId = "C"; rendezvous.ChainIndex = 1;
            var tree = TreeOf("t", ascent, rendezvous);
            var fake = StationFake();
            fake.VesselGuids[StationPid] = "22222222-2222-2222-2222-222222222222";
            var station = StationRecording("station-rec", StationPid,
                "11111111-1111-1111-1111-111111111111");

            var ex = Extract(tree, fake, extraCommitted: new List<Recording> { station });

            Assert.Equal(Support.UnsupportedRendezvous, ex.Support);
            Assert.Contains("different launch", ex.UnsupportedReason);
        }

        [Fact]
        public void Extract_MixedPidAndRecordingSections_SameAnchor_OneConstraintAtEarliest()
        {
            // One pid-stamped section and one anchor-recording-only section to the SAME station
            // merge into a single constraint at the EARLIEST rendezvous (timeline rigidity,
            // design note 5.2).
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var rendezvous = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithRendezvous(rendezvous, 1200, 1250, 0, "station-rec"); // earliest, recId shape
            WithRendezvous(rendezvous, 1300, 1400, StationPid);       // later, pid shape
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            rendezvous.ChainId = "C"; rendezvous.ChainIndex = 1;
            var tree = TreeOf("t", ascent, rendezvous);
            var station = StationRecording("station-rec", StationPid);

            var ex = Extract(tree, StationFake(), extraCommitted: new List<Recording> { station });

            Assert.Equal(Support.Supported, ex.Support);
            PhaseConstraint vo = ex.Constraints.Single(c => c.Kind == ConstraintKind.VesselOrbital);
            Assert.Equal(200.0, vo.PhaseOffsetSeconds); // 1200 - ut0(1000)
        }

        [Fact]
        public void Extract_MutualDockAnchoring_ReattributesToPartner_OneConstraintAtFirstRendezvous()
        {
            // The 2026-06-11 retest topology (Depot resupply): the dock merge pulls the PARTNER's
            // segments into the tree, and anchoring is MUTUAL - the partner's sections anchor the
            // mission's own craft (BG recording relative to the active vessel), the craft's
            // post-undock section anchors the partner. The classifier partitions against the SELF
            // launch line: the partner-to-self section REATTRIBUTES to its owner (the partner),
            // the self-to-partner section is a direct target, and both merge to ONE constraint at
            // the FIRST rendezvous UT (the partner-side 1200, not the later direct 1400).
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            ascent.VesselPersistentId = 111;
            ascent.RecordedVesselGuid = "aaaaaaaa-1111-1111-1111-111111111111";
            var rendezvous = OrbitLeg("o", 1100, 1600, "Kerbin");
            rendezvous.VesselPersistentId = 111;
            rendezvous.RecordedVesselGuid = "aaaaaaaa-1111-1111-1111-111111111111";
            var partner = OrbitLeg("partner-rec", 1150, 1600, "Kerbin");
            partner.VesselPersistentId = 222;
            partner.RecordedVesselGuid = "bbbbbbbb-2222-2222-2222-222222222222";
            WithRendezvous(partner, 1200, 1250, 111);            // partner -> self (mutual shape)
            WithRendezvous(rendezvous, 1400, 1450, 0, "partner-rec"); // self -> partner (direct)
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            rendezvous.ChainId = "C"; rendezvous.ChainIndex = 1;
            var tree = TreeOf("t", ascent, rendezvous, partner);
            var fake = StationFake();
            fake.VesselOrbits.Remove(StationPid);
            fake.VesselOrbits[222] = (1958.0, "Kerbin");

            var ex = Extract(tree, fake);

            Assert.Equal(Support.Supported, ex.Support);
            PhaseConstraint vo = ex.Constraints.Single(c => c.Kind == ConstraintKind.VesselOrbital);
            Assert.Equal(222u, vo.AnchorVesselPid);
            Assert.Equal(200.0, vo.PhaseOffsetSeconds); // first rendezvous = the partner-side 1200
        }

        [Fact]
        public void Extract_AllSelfAnchoring_NoForeignAnchor_NoConstraintNoReject()
        {
            // A mission whose only vessel-anchored sections are intra-self pairs (its own
            // continuation segment anchoring its own launch line) has NO foreign rendezvous
            // target: no VesselOrbital constraint, and crucially NOT an UnsupportedRendezvous
            // reject - the mission keeps its normal body-rule Support.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            ascent.VesselPersistentId = 111;
            ascent.RecordedVesselGuid = "aaaaaaaa-1111-1111-1111-111111111111";
            var coast = OrbitLeg("o", 1100, 1600, "Kerbin");
            coast.VesselPersistentId = 111;
            coast.RecordedVesselGuid = "aaaaaaaa-1111-1111-1111-111111111111";
            WithRendezvous(coast, 1200, 1300, 111); // anchors its own launch line
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            coast.ChainId = "C"; coast.ChainIndex = 1;
            var tree = TreeOf("t", ascent, coast);

            var ex = Extract(tree, StockFake());

            Assert.Equal(Support.Supported, ex.Support);
            Assert.DoesNotContain(ex.Constraints, c => c.Kind == ConstraintKind.VesselOrbital);
        }

        [Fact]
        public void Extract_DriftAmber_BackfilledRecordingCoveringEarliestUT_StillCompares()
        {
            // Scoped-review finding pin: the EARLIEST rendezvous entry is pid-shape (no
            // recording id) and a LATER rec-shape entry backfills the drift-comparison
            // recording. The backfill is safe by construction: merged entries are guid-gated to
            // the SAME vessel, and the comparison only runs when the backfilled recording has a
            // segment COVERING the earliest UT - here it does (900-2000), so the drifted period
            // still ambers while the constraint keeps the earliest entry's UT.
            double recordedPeriod = StationPeriod * 1.056; // ~5.6% drift
            var station = StationRecording(
                "station-rec", 900, 2000, "Kerbin", SmaForPeriod(recordedPeriod, KerbinMu));
            station.VesselPersistentId = StationPid;
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var rendezvous = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithRendezvous(rendezvous, 1200, 1250, StationPid);        // earliest: pid-shape
            WithRendezvous(rendezvous, 1400, 1450, 0, "station-rec");  // later: rec-shape
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            rendezvous.ChainId = "C"; rendezvous.ChainIndex = 1;
            var tree = TreeOf("t", ascent, rendezvous);

            var ex = Extract(tree, StationFake(), extraCommitted: new List<Recording> { station });

            Assert.Equal(Support.Supported, ex.Support);
            PhaseConstraint vo = ex.Constraints.Single(c => c.Kind == ConstraintKind.VesselOrbital);
            Assert.Equal(200.0, vo.PhaseOffsetSeconds);   // the earliest entry wins the UT
            Assert.NotNull(ex.DriftAmberReason);          // the later entry's recording compares
            Assert.Contains("drifted", ex.DriftAmberReason);
        }

        [Fact]
        public void Extract_SamePidDifferentLaunches_UnsupportedRendezvous()
        {
            // Two anchor recordings share the craft-baked pid but are conclusively different
            // launches: two distinct physical anchors - multi-rendezvous, fail closed.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var rendezvous = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithRendezvous(rendezvous, 1200, 1250, 0, "station-a");
            WithRendezvous(rendezvous, 1300, 1400, 0, "station-b");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            rendezvous.ChainId = "C"; rendezvous.ChainIndex = 1;
            var tree = TreeOf("t", ascent, rendezvous);
            var stations = new List<Recording>
            {
                StationRecording("station-a", StationPid, "11111111-1111-1111-1111-111111111111"),
                StationRecording("station-b", StationPid, "22222222-2222-2222-2222-222222222222"),
            };

            var ex = Extract(tree, StationFake(), extraCommitted: stations);

            Assert.Equal(Support.UnsupportedRendezvous, ex.Support);
            Assert.Contains("multi-rendezvous", ex.UnsupportedReason);
        }

        [Fact]
        public void Extract_AnchorNotResolvable_UnsupportedRendezvous()
        {
            // Test 5: a vanished (recovered/deorbited) or hyperbolic anchor does not resolve a
            // live closed orbit - fail closed (design D1: never derive a period from recorded
            // data while the live anchor is gone).
            var fake = StockFake(); // no VesselOrbits entry: TryGetVesselOrbit false
            var ex = Extract(ResupplyTree(), fake);

            Assert.Equal(Support.UnsupportedRendezvous, ex.Support);
            Assert.Contains("not in save / no closed orbit", ex.UnsupportedReason);
        }

        [Fact]
        public void Extract_NonTransitedStation_UnsupportedRendezvous()
        {
            // Test 6 (M4c revision of the M4a cross-parent reject): a station orbiting a body
            // the mission's included window never TRANSITS (here the Mun - the resupply tree has
            // no Mun orbit segments) has no alignment basis - still fail closed. The M4c-lifted
            // shape (station around a TRANSITED body) is covered by the M4c tests below.
            var ex = Extract(ResupplyTree(), StationFake(body: "Mun"));

            Assert.Equal(Support.UnsupportedRendezvous, ex.Support);
            Assert.Contains("emitted no Orbital constraint", ex.UnsupportedReason);
        }

        [Fact]
        public void Extract_NullLaunchBody_VesselAnchor_UnsupportedRendezvous()
        {
            // Test 6b: an orbit-only / degenerate config with NO resolvable launch body but a
            // vessel anchor never emits a constraint (the same-parent check is meaningless), even
            // when the anchor itself resolves - rule 0 fires before resolution.
            var rec = new Recording
            {
                RecordingId = "r",
                VesselName = "V",
                IsDebris = false,
                ExplicitStartUT = 1000,
                ExplicitEndUT = 1600,
                StartBodyName = "Kerbin",
                SegmentBodyName = "Kerbin"
            };
            WithRendezvous(rec, 1200, 1500, StationPid); // ONLY a Relative section: no launch body
            var tree = TreeOf("t", rec);

            var ex = Extract(tree, StationFake());

            Assert.Null(ex.LaunchBodyName);
            Assert.Equal(Support.UnsupportedRendezvous, ex.Support);
            Assert.Contains("no launch body", ex.UnsupportedReason);
            Assert.DoesNotContain(ex.Constraints, c => c.Kind == ConstraintKind.VesselOrbital);
        }

        [Fact]
        public void Extract_ParentAnchoredRecording_RelativeSectionNotARendezvous()
        {
            // Test 7 (existing rule preserved): a parent-anchored (debris / decoupled-child)
            // recording's Relative sections anchor to its OWN parent - never a rendezvous, so the
            // mission stays Supported with no VesselOrbital even when the pid would resolve.
            var pod = SurfaceLeg("L", 100, 200, "Kerbin");
            pod.OrbitSegments.Add(new OrbitSegment { startUT = 200, endUT = 800,
                bodyName = "Kerbin", semiMajorAxis = 700000 });
            pod.ExplicitEndUT = 800; // continues past the decouple (as Extract_AscentTrimmed)
            var probe = new Recording
            {
                RecordingId = "p",
                VesselName = "Probe",
                IsDebris = false,
                ExplicitStartUT = 200,
                ExplicitEndUT = 260,
                StartBodyName = "Kerbin",
                ParentAnchorRecordingId = "L"
            };
            WithRendezvous(probe, 210, 250, StationPid); // parent-anchored: must not collect
            var tree = new RecordingTree { Id = "t", RootRecordingId = "L" };
            tree.Recordings["L"] = pod;
            tree.Recordings["p"] = probe;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "dp",
                Type = BranchPointType.JointBreak,
                UT = 200,
                SplitCause = "DECOUPLE",
                ParentRecordingIds = new List<string> { "L" },
                ChildRecordingIds = new List<string> { "p" }
            });

            var ex = Extract(tree, StationFake());

            Assert.Equal(Support.Supported, ex.Support);
            Assert.DoesNotContain(ex.Constraints, c => c.Kind == ConstraintKind.VesselOrbital);
        }

        [Fact]
        public void Tolerance_VesselOrbital_ThreeDegreesOfPeriod_NotTheSoiFormula()
        {
            // Test 8: the VesselOrbital tolerance is period * 3deg/360 (design note 5.3; widened
            // from 1 degree on 2026-06-11 playtest evidence - see StationPhaseToleranceDegrees).
            // It must NOT fall into the Orbital SoiRadius/OrbitalVelocity formula - here the
            // constraint's BodyName is Mun, whose StockFake SOI tolerance would be ~4474 s, wildly
            // wrong for a 1800 s station orbit.
            var c = new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital,
                BodyName = "Mun",
                PeriodSeconds = StationPeriod,
                PhaseOffsetSeconds = 0.0,
                AnchorVesselPid = StationPid
            };
            double tol = MissionPeriodicity.ToleranceSecondsFor(c, StockFake());
            Assert.Equal(StationPeriod * 3.0 / 360.0, tol, 9); // 15 s, 3 degrees of the station orbit
            // And the schedule tolerance falls through unchanged (the Loose special-case is
            // Rotation-only, so a VesselOrbital is never loosened).
            Assert.Equal(tol, MissionPeriodicity.ScheduleToleranceSecondsFor(
                c, StockFake(), "Kerbin", TransitedBodyRotationMode.Loose), 9);
        }

        [Fact]
        public void Extract_DriftAmber_BeyondTolerance_SetsReason_SupportUnaffected()
        {
            // Test 11a (D3): the anchor recording's rendezvous-time orbit period differs from the
            // LIVE period by > 2% -> DriftAmberReason set; Support and the emitted (live) period
            // unaffected (display-only, live wins).
            double recordedPeriod = StationPeriod * 1.056; // ~5.6% drift
            var station = StationRecording(
                "station-rec", 900, 2000, "Kerbin", SmaForPeriod(recordedPeriod, KerbinMu));
            var tree = ResupplyTree(anchorRecId: "station-rec");
            var committed = new List<Recording>(tree.Recordings.Values) { station };
            var (view, compRoots) = Models(tree);

            var ex = MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, committed, new HashSet<string>(), StationFake());

            Assert.Equal(Support.Supported, ex.Support);
            Assert.NotNull(ex.DriftAmberReason);
            Assert.Contains("drifted", ex.DriftAmberReason);
            PhaseConstraint vo = ex.Constraints.Single(c => c.Kind == ConstraintKind.VesselOrbital);
            Assert.Equal(StationPeriod, vo.PeriodSeconds); // live period emitted, never the recorded
        }

        [Fact]
        public void Extract_DriftAmber_WithinTolerance_NoReason()
        {
            // Test 11b (D3): a recorded period within 2% of live -> no amber.
            double recordedPeriod = StationPeriod * 1.008; // ~0.8% drift, within tolerance
            var station = StationRecording(
                "station-rec", 900, 2000, "Kerbin", SmaForPeriod(recordedPeriod, KerbinMu));
            var tree = ResupplyTree(anchorRecId: "station-rec");
            var committed = new List<Recording>(tree.Recordings.Values) { station };
            var (view, compRoots) = Models(tree);

            var ex = MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, committed, new HashSet<string>(), StationFake());

            Assert.Equal(Support.Supported, ex.Support);
            Assert.Null(ex.DriftAmberReason);
        }

        [Fact]
        public void Extract_DriftAmber_NoAnchorRecording_NoComparisonNoAmber()
        {
            // Test 11c (D3): no resolvable anchor recording (or no covering segment) -> no
            // comparison, no amber - a live-only (class b) anchor never false-positives.
            var ex = Extract(ResupplyTree(anchorRecId: "no-such-recording"), StationFake());

            Assert.Equal(Support.Supported, ex.Support);
            Assert.Null(ex.DriftAmberReason);
        }

        [Fact]
        public void Extract_DriftAmber_TransitionLoggedOncePerChange()
        {
            // Logging contract (plan 2.6): the drift-amber Info line fires once per TRANSITION
            // (set / clear), keyed per mission tag - repeated extractions with the same state log
            // nothing new.
            double recordedPeriod = StationPeriod * 1.056;
            var station = StationRecording(
                "station-rec", 900, 2000, "Kerbin", SmaForPeriod(recordedPeriod, KerbinMu));
            var tree = ResupplyTree(anchorRecId: "station-rec");
            var committed = new List<Recording>(tree.Recordings.Values) { station };
            var (view, compRoots) = Models(tree);

            var drifted = StationFake();
            MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, committed, new HashSet<string>(), drifted);
            MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, committed, new HashSet<string>(), drifted);
            Assert.Equal(1, logLines.Count(l =>
                l.Contains("[INFO]") && l.Contains("[MissionPeriodicity]")
                && l.Contains("Drift amber SET") && l.Contains("tree=t")));

            // The station boosts back to the recorded period -> the amber clears, logged once.
            var aligned = StationFake(period: recordedPeriod);
            MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, committed, new HashSet<string>(), aligned);
            MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, committed, new HashSet<string>(), aligned);
            Assert.Equal(1, logLines.Count(l =>
                l.Contains("[INFO]") && l.Contains("Drift amber CLEARED") && l.Contains("tree=t")));
        }

        // PERIODICITY-LANDED-ANCHOR-PHASE-LOCK: the live-anchor seam
        // (IBodyInfo.TryGetVesselOrbit) filtered only on ecc >= 1 and a non-positive /
        // NaN period. A LANDED vessel passes both - stock keeps a pseudo-orbit on it
        // (e ~0.9948, P ~550 s, drifting as the craft settles) - so a surface-only relay
        // tree acquired an orbital phase lock: cadence 162.74 s became 549.47 s and the
        // dispatch anchor jumped 274.18 -> 660.91. The Unity-bound seam reads the live
        // Vessel, so the DECISION is this pure predicate.
        //
        // The contract is PHYSICAL, not a situation list (the #1623 review's follow-up):
        // the anchor's orbit must not intersect the surface or the atmosphere. That is
        // what rejects an aircraft FLYING and an ascending SUB_ORBITAL rocket, both of
        // which carry a closed stock orbit with a finite period and would phase-lock a
        // mission to a meaningless number exactly as a landed rover did. It SUBSUMES the
        // old list: a surface pseudo-orbit's periapsis is hundreds of kilometres below
        // the surface (the first row below is that shape).
        // catches: the floor dropping to the surface on an atmospheric body (which would
        // re-admit every low-flying aircraft), the boundary going non-strict, an input
        // guard going missing, or the predicate inverting (which would reject every
        // genuine orbiting anchor).
        [Theory]
        // A stock surface pseudo-orbit on Kerbin: e ~0.9948 puts periapsis ~600 km below
        // the surface, so the orbit test alone rejects the whole old LANDED/SPLASHED/
        // PRELAUNCH list without naming a single situation.
        [InlineData(-597000.0, true, 70000.0)]
        // An aircraft cruising at 5 km and an ascending rocket whose periapsis is still
        // in the air: closed orbits, finite periods, no phase reference.
        [InlineData(-600000.0, true, 70000.0)]
        [InlineData(35000.0, true, 70000.0)]
        [InlineData(69999.0, true, 70000.0)]
        // Boundary: periapsis EXACTLY at the atmosphere top is rejected (fail closed).
        [InlineData(70000.0, true, 70000.0)]
        // Airless body (the Mun): the floor is the surface, and 0 itself is rejected.
        [InlineData(-1000.0, false, 0.0)]
        [InlineData(0.0, false, 0.0)]
        // Non-finite / nonsensical inputs fail closed.
        [InlineData(double.NaN, true, 70000.0)]
        [InlineData(double.PositiveInfinity, true, 70000.0)]
        [InlineData(100000.0, true, double.NaN)]
        [InlineData(100000.0, true, double.PositiveInfinity)]
        [InlineData(100000.0, true, -1.0)]
        public void IsPhaseAnchorEligible_RejectsSurfaceAndAtmosphereIntersectingAnchors(
            double periapsisAltitude, bool bodyHasAtmosphere, double atmosphereDepth)
        {
            Assert.False(MissionPeriodicity.IsPhaseAnchorEligible(
                periapsisAltitude, bodyHasAtmosphere, atmosphereDepth));
        }

        // catches: the guard over-reaching into the genuinely orbiting anchors a real
        // rendezvous target reports (the design's supported shape).
        [Theory]
        // Kerbin: one metre above the atmosphere top, an 80 km LKO station, a keo orbit.
        [InlineData(70001.0, true, 70000.0)]
        [InlineData(80000.0, true, 70000.0)]
        [InlineData(2863330.0, true, 70000.0)]
        // Airless bodies (Mun / Minmus): anything above the surface qualifies.
        [InlineData(1.0, false, 0.0)]
        [InlineData(14000.0, false, 0.0)]
        // An airless body's atmosphereDepth is ignored outright, even if stock left junk
        // in it - the floor is the surface.
        [InlineData(14000.0, false, double.NaN)]
        public void IsPhaseAnchorEligible_AcceptsOrbitingAnchors(
            double periapsisAltitude, bool bodyHasAtmosphere, double atmosphereDepth)
        {
            Assert.True(MissionPeriodicity.IsPhaseAnchorEligible(
                periapsisAltitude, bodyHasAtmosphere, atmosphereDepth));
        }

        // The seam's cheap surface pre-check: it exists ONLY so the flight log can name a
        // surface rejection (harness lane RVR-9 reads that line) without reading the
        // pseudo-orbit first. It decides nothing the orbit test above does not already
        // decide, so it is pinned as a classifier of SITUATIONS, not as the contract.
        // catches: the landed/splashed/prelaunch set shrinking (which would silently
        // change the logged reason), or the predicate inverting.
        [Theory]
        [InlineData(true, Vessel.Situations.LANDED, true)]
        [InlineData(true, Vessel.Situations.SPLASHED, true)]
        [InlineData(true, Vessel.Situations.PRELAUNCH, true)]
        // LandedOrSplashed and situation are read independently: either one alone matches.
        [InlineData(false, Vessel.Situations.LANDED, true)]
        [InlineData(false, Vessel.Situations.SPLASHED, true)]
        [InlineData(false, Vessel.Situations.PRELAUNCH, true)]
        [InlineData(true, Vessel.Situations.ORBITING, true)]
        // Airborne / orbiting situations are NOT surface: they fall through to the orbit
        // test, which is what rejects FLYING and SUB_ORBITAL.
        [InlineData(false, Vessel.Situations.ORBITING, false)]
        [InlineData(false, Vessel.Situations.SUB_ORBITAL, false)]
        [InlineData(false, Vessel.Situations.ESCAPING, false)]
        [InlineData(false, Vessel.Situations.FLYING, false)]
        [InlineData(false, Vessel.Situations.DOCKED, false)]
        public void IsSurfaceAnchorSituation_ClassifiesTheLoggedSurfaceCase(
            bool landedOrSplashed, Vessel.Situations situation, bool expected)
        {
            Assert.Equal(expected,
                MissionPeriodicity.IsSurfaceAnchorSituation(landedOrSplashed, situation));
        }

        [Fact]
        public void Solve_LoneVesselOrbital_LocksStationPeriod_SingleVesselOrbitalMethod()
        {
            // Test 12a: a lone VesselOrbital locks P to the station period with its own method
            // label (it must not read "single-rotation" or fall to the free loop).
            var sol = MissionPeriodicity.Solve(
                new[] { new PhaseConstraint
                {
                    Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin",
                    PeriodSeconds = StationPeriod, PhaseOffsetSeconds = 200.0,
                    AnchorVesselPid = StationPid
                } },
                Support.Supported, 1000.0, 1000.0, StockFake());

            Assert.True(sol.ShouldPhaseLock);
            Assert.Equal(StationPeriod, sol.P);
            Assert.Equal("single-vessel-orbital", sol.Method);
            Assert.True(sol.WithinTolerance);
        }

        [Fact]
        public void Solve_PadPlusStation_VesselOrbitalDominatesLikeOrbital()
        {
            // Test 12b: in dominant selection a VesselOrbital ranks WITH Orbital (an
            // intercept-style constraint), so it outranks the pad rotation; the joint best-fit
            // locks a whole multiple of the STATION period.
            var constraints = new List<PhaseConstraint>
            {
                Rotation("Kerbin", KerbinRotation, 0.0),
                new PhaseConstraint
                {
                    Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin",
                    PeriodSeconds = StationPeriod, PhaseOffsetSeconds = 200.0,
                    AnchorVesselPid = StationPid
                }
            };
            Assert.Equal(1, MissionPeriodicity.SelectDominantConstraintIndex(constraints));

            var sol = MissionPeriodicity.Solve(
                constraints, Support.Supported, 1000.0, 1000.0, StockFake());
            Assert.True(sol.ShouldPhaseLock);
            double ratio = sol.P / StationPeriod;
            Assert.Equal(Math.Round(ratio), ratio, 6); // P = whole multiple of the station period
            Assert.Equal("joint-best-fit", sol.Method); // m=12 best re-aligns the pad (~50 s residual)
        }

        [Fact]
        public void Extract_VesselOrbital_LogsConstraintInSummary()
        {
            // Test 14a: the extraction summary line renders the new kind as
            // VesselOrbital(pid@Body) so the log shows WHICH station the loop phases against.
            Extract(ResupplyTree(), StationFake());

            Assert.Contains(logLines, l =>
                l.Contains("[MissionPeriodicity]") && l.Contains("ExtractConstraints") &&
                l.Contains("VesselOrbital(4242@Kerbin)") && l.Contains("support=Supported"));
        }

        [Fact]
        public void Extract_RejectedRendezvous_LogsReason()
        {
            // Test 14b: a reject flows through the summary's why= field with the specific reason
            // (here a station around a never-transited body), so a fail-closed shape is never a
            // silent branch.
            Extract(ResupplyTree(), StationFake(body: "Mun"));

            Assert.Contains(logLines, l =>
                l.Contains("[MissionPeriodicity]") && l.Contains("ExtractConstraints") &&
                l.Contains("support=UnsupportedRendezvous") &&
                l.Contains("emitted no Orbital constraint"));
        }

        // ===================== M4c: cross-parent station (Tier 2) =====================
        // docs/dev/plans/mission-station-arrival-hold.md: the rule-3 split (a station around a
        // TRANSITED body emits; emission never touches Support), the destination-station arrival
        // hold, and the D8 dual-constraint amber.

        // The cross-parent resupply shape: Kerbin ascent + Kerbin orbit, then a Duna orbit leg
        // carrying the rendezvous Relative section anchored to the station.
        private static RecordingTree CrossParentResupplyTree(uint anchorPid = StationPid)
        {
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            var arrival = OrbitLeg("a", 1600, 2600, "Duna");
            WithRendezvous(arrival, 1800, 2200, anchorPid);
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            arrival.ChainId = "C"; arrival.ChainIndex = 2;
            return TreeOf("t", ascent, transfer, arrival);
        }

        [Fact]
        public void Extract_CrossParentTransitedStation_EmitsVesselOrbital_SupportUntouched()
        {
            // M4c test 1a: a station orbiting the cross-parent DESTINATION (Duna, which the
            // mission transits - Orbital(Duna) emitted) emits the VesselOrbital constraint, and
            // the emit NEVER touches Support: the mission stays UnsupportedCrossParent (set by
            // the step-4 orbital scan), so the builder's re-aim branch still runs and the
            // arrival hold can consume the constraint. Flipping Support here would phase-lock
            // the mission and silently skip the re-aim transfer (the regression the
            // DestinationConstraintExtractor header warns about).
            var ex = Extract(CrossParentResupplyTree(), StationFake(body: "Duna"));

            Assert.Equal(Support.UnsupportedCrossParent, ex.Support);
            Assert.Contains("synodic", ex.UnsupportedReason); // the cross-parent reason, not a rendezvous reject
            PhaseConstraint vo = ex.Constraints.Single(c => c.Kind == ConstraintKind.VesselOrbital);
            Assert.Equal("Duna", vo.BodyName);                 // the ORBITED body (the destination)
            Assert.Equal(StationPeriod, vo.PeriodSeconds);     // the LIVE station period
            Assert.Equal(StationPid, vo.AnchorVesselPid);
            Assert.Equal(800.0, vo.PhaseOffsetSeconds);        // 1800 - 1000
        }

        [Fact]
        public void Extract_SameParentTransitedStation_EmitsVesselOrbital_StaysSupported()
        {
            // M4c test 1b (the Mun-depot shape): a station orbiting a TRANSITED same-parent body
            // emits the constraint and Support stays Supported, so the zero-drift schedule + M4b
            // knob align the station with ZERO new scheduling code. The other polarity of the
            // "emit never touches Support" invariant.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            var munLeg = OrbitLeg("m", 1600, 2600, "Mun");
            WithRendezvous(munLeg, 1800, 2200, StationPid);
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            munLeg.ChainId = "C"; munLeg.ChainIndex = 2;
            var tree = TreeOf("t", ascent, transfer, munLeg);

            var ex = Extract(tree, StationFake(body: "Mun"));

            Assert.Equal(Support.Supported, ex.Support);
            Assert.Null(ex.UnsupportedReason);
            PhaseConstraint vo = ex.Constraints.Single(c => c.Kind == ConstraintKind.VesselOrbital);
            Assert.Equal("Mun", vo.BodyName);
            Assert.Equal(StationPid, vo.AnchorVesselPid);
            // The transited-body Orbital constraint coexists (the joint schedule solves both).
            Assert.Contains(ex.Constraints,
                c => c.Kind == ConstraintKind.Orbital && c.BodyName == "Mun");
        }

        [Fact]
        public void Extract_CrossParentStation_VanishedAnchor_Rejected()
        {
            // M4c test 4: the M4a anchor policy applies unchanged to the new shape - a vanished
            // (recovered/deorbited) anchor on a cross-parent destination fails closed to
            // UnsupportedRendezvous (which deliberately overwrites UnsupportedCrossParent for
            // the report; the re-aim transfer still runs off !phaseLocked, just with no station
            // constraint and no hold).
            var ex = Extract(CrossParentResupplyTree(), StockFake()); // no VesselOrbits entry

            Assert.Equal(Support.UnsupportedRendezvous, ex.Support);
            Assert.Contains("not in save / no closed orbit", ex.UnsupportedReason);
        }

        [Fact]
        public void Build_SameParentDepot_AttachesScheduleNoHold()
        {
            // M4c shape A end-to-end through the live Build if-chain: pad Rotation(Kerbin) +
            // Orbital(Mun) + VesselOrbital(station@Mun) is a drifting multi-constraint config -
            // the zero-drift schedule attaches (the station is just one more constraint), and
            // the arrival hold stays zero (the hold is re-aim-only).
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithSoiEntry(transfer, 1600, 2000, "Mun");
            WithRendezvous(transfer, 1700, 1900, StationPid);
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);
            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = LoopMissionFor("t", 1000.0 + 1.5 * MunOrbit);

            var set = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, StationFake(body: "Mun"));

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            Assert.NotNull(unit.RelaunchSchedule);
            Assert.Equal(0.0, unit.ArrivalHoldSeconds);
            Assert.Null(unit.ArrivalAmberReason);
            // The discriminating residual pin (review finding 5): the scheduled launches must
            // honor the STATION tolerance (period * 3deg/360 = 15s for the 1800s fake station).
            // Had the station constraint been silently dropped from the solve, pad+Mun windows
            // would land at an arbitrary station phase and fail this with ~98% probability per
            // launch (the inputs are fixed, so the test is deterministic either way).
            double stationTol = StationPeriod * (3.0 / 360.0);
            double ut0 = 1000.0;
            double launch = unit.RelaunchSchedule.FirstLaunchUT;
            for (int i = 0; i < 3; i++)
            {
                double residual = MissionPeriodicity.CircularPhaseError(launch - ut0, StationPeriod);
                Assert.True(residual <= stationTol + 1e-6,
                    $"launch {i} at {launch} has station residual {residual} > {stationTol}");
                launch = unit.RelaunchSchedule.NextLaunchAfter(launch);
            }
        }

        [Fact]
        public void ScheduleK_TwoShiftableConstraints_JointlySatisfied()
        {
            // M4c (plan test 5, knob half): the M4b shiftable-group scan serves TWO shiftable
            // constraints jointly (the Mun-window Orbital and the Mun-depot VesselOrbital both
            // sit after the phasing loiter, so one rev shift d must satisfy both). Synthetic
            // commensurate geometry: anchor 600, shiftables 3600 + 900, T_park 100 -> the value
            // k*600 + d*100 must be a multiple of 3600 (which covers 900); the first (k, d) by
            // k-then-|d| order is k=5, d=6 (6*5 + 6 = 36 -> 3600).
            bool found = MissionPeriodicity.TryFindNextScheduleK(
                600.0,
                new double[0], new double[0],                  // no unshiftable others
                new[] { 3600.0, 900.0 }, new[] { 50.0, 10.0 }, // Mun-like + station-like, both shiftable
                100.0, -2, 10,                                 // T_park, d bounds
                1, 64,
                out long k, out long d, out double residual, out bool withinTol);

            Assert.True(found);
            Assert.True(withinTol);
            Assert.Equal(5, k);
            Assert.Equal(6, d);
            Assert.True(residual <= 10.0 + 1e-9);
            // Cross-check: the shifted event satisfies BOTH periods.
            double shifted = k * 600.0 + d * 100.0;
            Assert.True(MissionPeriodicity.CircularPhaseError(shifted, 3600.0) <= 50.0);
            Assert.True(MissionPeriodicity.CircularPhaseError(shifted, 900.0) <= 10.0);
        }

        [Fact]
        public void Extract_CrossParentStation_DifferentLaunchGuid_Rejected()
        {
            // M4c (plan test 4, guid variant): the craft-baked-pid trap on the NEW cross-parent
            // shape - the live vessel carrying the recorded pid is a DIFFERENT launch of the
            // same craft, so it must not read as the recorded Duna depot.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            var arrival = OrbitLeg("a", 1600, 2600, "Duna");
            WithRendezvous(arrival, 1800, 2200, 0, "station-rec");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            arrival.ChainId = "C"; arrival.ChainIndex = 2;
            var tree = TreeOf("t", ascent, transfer, arrival);
            var fake = StationFake(body: "Duna");
            fake.VesselGuids[StationPid] = "22222222-2222-2222-2222-222222222222";
            var station = StationRecording("station-rec", StationPid,
                "11111111-1111-1111-1111-111111111111");

            var ex = Extract(tree, fake, extraCommitted: new List<Recording> { station });

            Assert.Equal(Support.UnsupportedRendezvous, ex.Support);
            Assert.Contains("different launch", ex.UnsupportedReason);
        }

        [Fact]
        public void Extract_CrossParentStation_AnchorRecordingUnresolvable_Rejected()
        {
            // M4c (plan test 4, anchor-recording variant): an anchor-recording-only section on
            // the cross-parent shape whose recording id resolves to nothing committed.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            var arrival = OrbitLeg("a", 1600, 2600, "Duna");
            WithRendezvous(arrival, 1800, 2200, 0, "missing-rec");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            arrival.ChainId = "C"; arrival.ChainIndex = 2;
            var tree = TreeOf("t", ascent, transfer, arrival);

            var ex = Extract(tree, StationFake(body: "Duna"));

            Assert.Equal(Support.UnsupportedRendezvous, ex.Support);
            Assert.Contains("not in the committed set", ex.UnsupportedReason);
        }

        // The full re-aim chain with a destination station: ascent (Kerbin surface) + one
        // journey member whose OrbitSegments classify as Kerbin parking -> Sun coast -> Duna
        // arrival, with the rendezvous Relative section inside the Duna window.
        private static RecordingTree ReaimStationTree(bool withDunaLanding = false)
        {
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var journey = OrbitLeg("o", 1100, 6000, "Kerbin");          // parking (closed, sma 700000)
            WithSoiEntry(journey, 6000, 1000000, "Sun");                 // heliocentric coast
            WithSoiEntry(journey, 1000000, 1005000, "Duna");             // arrival leg
            WithRendezvous(journey, 1001000, 1004000, StationPid);       // dock with the depot
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            journey.ChainId = "C"; journey.ChainIndex = 1;
            if (!withDunaLanding)
                return TreeOf("t", ascent, journey);
            // A Duna landing leg: surface section of Duna -> Rotation(Duna) emitted (the Duna
            // orbit handoff already exists on the journey member) -> the D8 dual shape.
            var landing = SurfaceLeg("d", 1005000, 1005100, "Duna");
            landing.ChainId = "C"; landing.ChainIndex = 2;
            return TreeOf("t", ascent, journey, landing);
        }

        [Fact]
        public void Build_ReaimWithDestinationStation_AppliesStationHold()
        {
            // M4c headline E2E (plan test 14): the integration-only hazard is the
            // ReaimClassifier's plan.TargetBody vs the station constraint's BodyName (from
            // TryGetVesselOrbit) silently mismatching - then HasStation never fires and the hold
            // no-ops with no amber. Drive the live Build if-chain and assert the hold IS the
            // station kind: nonzero hold, align period == T_station (the fake's Duna rotation
            // would give a different period), no amber, kind=station log line.
            var tree = ReaimStationTree();
            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = LoopMissionFor("t", 1.2e6);

            var set = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, StationFake(body: "Duna"));

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            Assert.True(unit.IsReaim);
            Assert.True(unit.ArrivalHoldSeconds > 0.0,
                $"expected a station hold, got {unit.ArrivalHoldSeconds}");
            Assert.Equal(StationPeriod, unit.ArrivalAlignPeriodSeconds, 9);
            Assert.True(unit.ArrivalHoldSeconds < StationPeriod); // W in [0, T_station)
            Assert.Null(unit.ArrivalAmberReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Reaim]") && l.Contains("ARRIVAL HOLD") &&
                l.Contains("kind=station") && l.Contains("pid=4242") && l.Contains("dest=Duna"));
        }

        [Fact]
        public void Build_ReaimWithStationAndLanding_Loose_EngagesJointHold()
        {
            // Post-M4c SolveArrivalWindow wiring E2E (supersedes the M4c fail-closed pin for D8
            // shape a): under Loose (the shipped default TransitedBodyRotationMode) the
            // landing+station dual now ENGAGES the joint hold - the 1800s station lattice
            // reaches the 65517.86s Duna rotation's 5-degree Loose tolerance within a worst
            // miss-run of 36 whole station periods (inside the 64 budget). The unit carries the
            // station-exact align period + the joint secondary (rotation) fields, no amber, and
            // the ARRIVAL HOLD line logs kind=joint with the consumed window pick.
            var tree = ReaimStationTree(withDunaLanding: true);
            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = LoopMissionFor("t", 1.2e6);

            var set = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, StationFake(body: "Duna"),
                TransitedBodyRotationMode.Loose);

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            Assert.True(unit.IsReaim);
            Assert.True(unit.ArrivalHoldSeconds > 0.0,
                $"expected a joint hold, got {unit.ArrivalHoldSeconds}");
            Assert.True(unit.ArrivalHoldSeconds <= StationPeriod + 1e-9); // station-lattice base
            Assert.Equal(StationPeriod, unit.ArrivalAlignPeriodSeconds, 9);
            Assert.Equal(65517.86, unit.ArrivalJointSecondaryPeriodSeconds, 6);
            Assert.Equal(65517.86 * 5.0 / 360.0, unit.ArrivalJointSecondaryToleranceSeconds, 6);
            Assert.True(unit.ArrivalJointMaxWholeHoldPeriods > 0);
            Assert.Null(unit.ArrivalAmberReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Reaim]") && l.Contains("ARRIVAL HOLD") &&
                l.Contains("kind=joint") && l.Contains("dest=Duna") && l.Contains("k="));
            Assert.DoesNotContain(logLines, l => l.Contains("Arrival amber SET"));
        }

        [Fact]
        public void Build_ReaimWithStationAndLanding_Tight_FailsClosedWithAmber()
        {
            // The tolerance-miss polarity of the joint wiring: under Tight (0.25 deg -> 45.5s)
            // the same geometry's lattice needs thousands of whole station periods (past the 64
            // budget), so the joint solve declines - hold zero, the unit carries the amber
            // naming the miss, and the transition logs SET once. Never a silent partial
            // alignment.
            var tree = ReaimStationTree(withDunaLanding: true);
            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = LoopMissionFor("t", 1.2e6);

            var set = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, StationFake(body: "Duna"),
                TransitedBodyRotationMode.Tight);

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            Assert.True(unit.IsReaim); // the transfer still re-aims; only the arrival is faithful
            Assert.Equal(0.0, unit.ArrivalHoldSeconds);
            Assert.True(double.IsNaN(unit.ArrivalJointSecondaryPeriodSeconds));
            Assert.NotNull(unit.ArrivalAmberReason);
            Assert.Contains("misses tolerance", unit.ArrivalAmberReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Reaim]") && l.Contains("Arrival amber SET") &&
                l.Contains("tree=t") && l.Contains("misses tolerance"));
        }

        // === M-MIS-6: the multi-moon (Jool-5) configuration hold ==========================

        // Stock Jool-system values (docs/dev/design-mission-multimoon-alignment.md section 2).
        private const double LaytheOrbit = 52980.9;
        private const double VallOrbit = 105962.1;
        private const double TyloOrbit = 211926.4;
        private const double JoolOrbit = 104661432.0;

        // StockFake extended with the Jool system: Jool as a Sun child plus the tidally locked
        // resonant inner three (rotation == orbit period; SOI + velocity drive the Orbital
        // constraint tolerance).
        private static FakeBodyInfo JoolSystemFake()
        {
            var f = StockFake();
            f.Orbit["Jool"] = JoolOrbit;
            f.Rotation["Jool"] = 36000.0;
            f.Parent["Jool"] = "Sun";
            f.Soi["Jool"] = 2.4559852e9;
            f.Velocity["Jool"] = 4129.0;
            foreach (var (moon, period, soi, vel) in new[]
            {
                ("Laythe", LaytheOrbit, 3723645.8, 3223.8),
                ("Vall", VallOrbit, 2406401.4, 2558.8),
                ("Tylo", TyloOrbit, 10856518.0, 2030.9),
            })
            {
                f.Orbit[moon] = period;
                f.Rotation[moon] = period; // tidally locked
                f.Parent[moon] = "Jool";
                f.Soi[moon] = soi;
                f.Velocity[moon] = vel;
            }
            return f;
        }

        // The looped "Jool-5" (inner-three) tour: Kerbin ascent + one journey member classified
        // Kerbin parking -> Sun coast -> Jool arrival, then Laythe/Vall/Tylo SOI entries inside
        // the Jool window. No Jool landing, no station.
        private static RecordingTree ReaimJoolTourTree()
        {
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var journey = OrbitLeg("o", 1100, 6000, "Kerbin");           // parking
            WithSoiEntry(journey, 6000, 1000000, "Sun");                  // heliocentric coast
            WithSoiEntry(journey, 1000000, 1005000, "Jool");              // arrival leg
            WithSoiEntry(journey, 1005000, 1010000, "Laythe");
            WithSoiEntry(journey, 1010000, 1015000, "Vall");
            WithSoiEntry(journey, 1015000, 1020000, "Tylo");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            journey.ChainId = "C"; journey.ChainIndex = 1;
            return TreeOf("t", ascent, journey);
        }

        [Fact]
        public void Build_ReaimJoolMultiMoonTour_EngagesConfigHold()
        {
            // M-MIS-6 headline E2E (written FAILING before the implementation, the re-aim
            // failing-test-first discipline): the resonant inner-three tour engages the
            // configuration hold through the live Build if-chain - a plain single-period
            // per-loop hold whose align period is the joint configuration period
            // T_config = 2*P_Vall (~= T_Tylo; the smallest-duty anchor's lattice), no joint
            // secondary fields (the clock runs the shipped single-period path), no amber.
            // Pre-M-MIS-6 the extractor fails closed at 2+ moons and no hold applies.
            var tree = ReaimJoolTourTree();
            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = LoopMissionFor("t", 1.2e6);

            var set = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, JoolSystemFake(),
                TransitedBodyRotationMode.Loose);

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            Assert.True(unit.IsReaim);
            Assert.True(unit.ArrivalHoldSeconds > 0.0,
                $"expected the multi-moon config hold, got {unit.ArrivalHoldSeconds}");
            Assert.Equal(2.0 * VallOrbit, unit.ArrivalAlignPeriodSeconds, 3);
            Assert.True(unit.ArrivalHoldSeconds <= 2.0 * VallOrbit + 1e-9); // W in (0, T_config]
            Assert.True(double.IsNaN(unit.ArrivalJointSecondaryPeriodSeconds));
            Assert.Null(unit.ArrivalAmberReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Reaim]") && l.Contains("ARRIVAL HOLD") &&
                l.Contains("kind=config") && l.Contains("dest=Jool"));
            Assert.DoesNotContain(logLines, l => l.Contains("Arrival amber SET"));
        }

        [Fact]
        public void BuildSignature_StationAnchorDigest_TracksLivePeriodAndPresence()
        {
            // M4c plan test 17 (closes the M4a design debt, design doc section 8): the build
            // signature folds in the rendezvous anchor's LIVE orbit identity, so a boosted
            // station (period change past the 1s quantum) or a vanished/recovered one (found
            // flip) rebuilds the cached unit instead of keeping a stale T_station. Lives here
            // (not MissionLoopUnitBuilderTests) for the FakeBodyInfo.VesselOrbits fixture.
            var tree = CrossParentResupplyTree();
            var committed = new List<Recording>(tree.Recordings.Values);
            var missions = new[] { LoopMissionFor("t", 5000.0) };

            var fakeA = StationFake(body: "Duna");
            string sigA = MissionLoopUnitBuilder.BuildSignature(
                missions, new[] { tree }, committed, 30.0, fakeA);
            string sigA2 = MissionLoopUnitBuilder.BuildSignature(
                missions, new[] { tree }, committed, 30.0, fakeA);
            Assert.Equal(sigA, sigA2); // same inputs -> identical (no churn)

            // Boosted station: period moves past the whole-second quantum -> signature moves.
            var fakeB = StationFake(period: StationPeriod + 5.0, body: "Duna");
            string sigB = MissionLoopUnitBuilder.BuildSignature(
                missions, new[] { tree }, committed, 30.0, fakeB);
            Assert.NotEqual(sigA, sigB);

            // Vanished station (recovered/deorbited): the found flag flips -> signature moves.
            var fakeC = StockFake();
            string sigC = MissionLoopUnitBuilder.BuildSignature(
                missions, new[] { tree }, committed, 30.0, fakeC);
            Assert.NotEqual(sigA, sigC);

            // A NON-looping tree's anchors contribute nothing: the same station change leaves
            // the signature unchanged when the mission is not looping (the digest only runs for
            // looping missions).
            var offMissions = new[] { new Mission("m1", "t", "Off") { LoopPlayback = false } };
            string offA = MissionLoopUnitBuilder.BuildSignature(
                offMissions, new[] { tree }, committed, 30.0, fakeA);
            string offC = MissionLoopUnitBuilder.BuildSignature(
                offMissions, new[] { tree }, committed, 30.0, fakeC);
            Assert.Equal(offA, offC);
        }

        [Fact]
        public void AddAnchorIdentity_OrderIndependentMerge()
        {
            // M4c review finding 1: the station-anchor digest's per-pid guid merge must be
            // order-independent so the signature never flips across save/load enumeration order.
            // Net contract: "ordinal-min of all non-null offers for a pid, else null". The
            // single-anchor digest test above never exercises these branches, so pin them
            // directly (AddAnchorIdentity is internal for this).
            const uint pid = 7u;

            // Non-null beats null regardless of arrival order.
            foreach (var order in new[] { new[] { (string)null, "B" }, new[] { "B", (string)null } })
            {
                var d = new Dictionary<uint, string>();
                foreach (var g in order) MissionLoopUnitBuilder.AddAnchorIdentity(d, pid, g);
                Assert.Equal("B", d[pid]);
            }

            // Ordinal-min wins among differing non-null guids, in every permutation.
            foreach (var order in new[]
            {
                new[] { "A", "B", "C" }, new[] { "C", "B", "A" },
                new[] { "B", "A", "C" }, new[] { "C", "A", "B" },
            })
            {
                var d = new Dictionary<uint, string>();
                foreach (var g in order) MissionLoopUnitBuilder.AddAnchorIdentity(d, pid, g);
                Assert.Equal("A", d[pid]);
            }

            // null + null stays null; the null-then-non-null mix lands ordinal-min too.
            var dn = new Dictionary<uint, string>();
            MissionLoopUnitBuilder.AddAnchorIdentity(dn, pid, null);
            MissionLoopUnitBuilder.AddAnchorIdentity(dn, pid, null);
            Assert.Null(dn[pid]);
            var dm = new Dictionary<uint, string>();
            foreach (var g in new[] { (string)null, "B", (string)null, "A" })
                MissionLoopUnitBuilder.AddAnchorIdentity(dm, pid, g);
            Assert.Equal("A", dm[pid]);
        }

        [Fact]
        public void BuildSignature_StationAnchorDigest_StableAcrossAnchorOrder()
        {
            // M4c review finding 1 (end-to-end): the SAME station referenced once pid-only
            // (guid-less section) and once recording-resolved (guid-bearing) must yield an
            // identical signature regardless of which member the recordings dictionary
            // enumerates first - the order-independence merge applied through the real digest.
            const uint depotPid = 9090u;
            string depotGuid = "33333333-3333-3333-3333-333333333333";
            var fake = StockFake();
            fake.VesselOrbits[depotPid] = (1800.0, "Kerbin");
            fake.Mu["Kerbin"] = KerbinMu;
            fake.VesselGuids[depotPid] = depotGuid;

            // The depot's own committed recording (supplies the guid for the recording-resolved
            // section), and two craft members: one anchors the depot by pid, one by recording id.
            var depotRec = StationRecording("depot-rec", depotPid, depotGuid);

            RecordingTree BuildTree(bool pidMemberFirst)
            {
                var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
                var byPid = OrbitLeg("p", 1100, 1600, "Kerbin");
                WithRendezvous(byPid, 1200, 1300, depotPid);            // guid-less direct pid
                var byRec = OrbitLeg("r", 1600, 2100, "Kerbin");
                WithRendezvous(byRec, 1700, 1800, 0, "depot-rec");      // recording-resolved guid
                ascent.ChainId = "C"; ascent.ChainIndex = 0;
                byPid.ChainId = "C"; byPid.ChainIndex = 1;
                byRec.ChainId = "C"; byRec.ChainIndex = 2;
                return pidMemberFirst
                    ? TreeOf("t", ascent, byPid, byRec)
                    : TreeOf("t", ascent, byRec, byPid);
            }

            var missions = new[] { LoopMissionFor("t", 5000.0) };
            string sigPidFirst = MissionLoopUnitBuilder.BuildSignature(
                missions, new[] { BuildTree(true) }, new List<Recording> { depotRec }, 30.0, fake);
            string sigRecFirst = MissionLoopUnitBuilder.BuildSignature(
                missions, new[] { BuildTree(false) }, new List<Recording> { depotRec }, 30.0, fake);

            Assert.Equal(sigPidFirst, sigRecFirst);
        }

        // ===================== Phase 1: Solve (Tier-1 phase-lock) =====================

        private static PhaseConstraint Rotation(string body, double period, double offset)
            => new PhaseConstraint { Kind = ConstraintKind.Rotation, BodyName = body,
                PeriodSeconds = period, PhaseOffsetSeconds = offset, RelativeToParent = false };

        private static PhaseConstraint Orbital(string body, double period, double offset,
            bool crossParent = false)
            => new PhaseConstraint { Kind = ConstraintKind.Orbital, BodyName = body,
                PeriodSeconds = period, PhaseOffsetSeconds = offset, RelativeToParent = crossParent };

        [Fact]
        public void Solve_ZeroConstraints_UsesMinCycleDuration()
        {
            // Guards: an unconstrained config = free loop at MinCycleDuration; it still phase-locks
            // (cycle 0 lands at UT0) but P is the minimum cycle.
            var sol = MissionPeriodicity.Solve(
                new List<PhaseConstraint>(), Support.Supported, 1000.0, 1000.0, StockFake());

            Assert.Equal(LoopTiming.MinCycleDuration, sol.P);
            Assert.True(sol.ShouldPhaseLock);
            Assert.Equal("unconstrained", sol.Method);
            Assert.Equal(0.0, sol.ResidualSeconds);
            Assert.True(sol.WithinTolerance);
        }

        [Fact]
        public void Solve_SingleRotation_PIsRotationPeriod_ResidualZero()
        {
            // Guards: one Rotation constraint -> P = rotation period; nothing dropped -> residual 0,
            // within tolerance.
            var sol = MissionPeriodicity.Solve(
                new[] { Rotation("Kerbin", KerbinRotation, 0.0) }, Support.Supported,
                1000.0, 1000.0, StockFake());

            Assert.Equal(KerbinRotation, sol.P);
            Assert.Equal("single-rotation", sol.Method);
            Assert.Equal(0.0, sol.ResidualSeconds);
            Assert.True(sol.WithinTolerance);
            Assert.True(sol.ShouldPhaseLock);
        }

        [Fact]
        public void Solve_SingleDirectChildOrbital_PIsOrbitPeriod()
        {
            // Guards: one direct-child Orbital -> P = C.orbit.period.
            var sol = MissionPeriodicity.Solve(
                new[] { Orbital("Mun", MunOrbit, 600.0) }, Support.Supported,
                1000.0, 1000.0, StockFake());

            Assert.Equal(MunOrbit, sol.P);
            Assert.Equal("single-orbital", sol.Method);
            Assert.Equal(0.0, sol.ResidualSeconds);
            Assert.True(sol.WithinTolerance);
        }

        [Fact]
        public void Solve_MunCase_JointBestFitLocksMunAndMinimizesRotationDrift()
        {
            // Guards the flagship Mun case (Rotation(Kerbin) + Orbital(Mun), incommensurate periods)
            // under the Phase-2 JOINT best-fit: P is a whole multiple of the Mun period (the intercept
            // stays locked at every relaunch), and the multiple is chosen to MINIMIZE the Kerbin-
            // rotation drift over one cadence step. For these stock-like periods the best multiple
            // within the search bound is m=9 (~14.5 days): the launch-pad residual drops from
            // ~9688s/161deg at m=1 to ~993s/16deg. Still amber (a fixed cadence can't hit the
            // quarter-degree rotation tolerance; the zero-drift follow-up closes that).
            var constraints = new List<PhaseConstraint>
            {
                Rotation("Kerbin", KerbinRotation, 0.0),
                Orbital("Mun", MunOrbit, 600.0)
            };
            var sol = MissionPeriodicity.Solve(
                constraints, Support.Supported, 1000.0, 1000.0, StockFake());

            Assert.True(sol.ShouldPhaseLock);
            Assert.Equal("joint-best-fit", sol.Method);
            // P is the joint window = 9 * Mun period (the intercept is locked at every relaunch).
            Assert.Equal(9 * MunOrbit, sol.P, 1);
            // The residual is the per-cycle Kerbin-rotation drift at m=9 (~993 s), strictly better
            // than the m=1 wholesale drop (the circular phase error of one Mun period vs the rotation).
            double m1Residual = MissionPeriodicity.CircularPhaseError(MunOrbit, KerbinRotation);
            Assert.True(sol.ResidualSeconds > 0.0);
            Assert.True(sol.ResidualSeconds < m1Residual);
            Assert.Equal(992.77, sol.ResidualSeconds, 1);
            Assert.False(sol.WithinTolerance); // ~993 s >> the quarter-degree rotation tolerance
        }

        [Fact]
        public void FindBestJointMultiple_ExactResonance_PicksSmallestResonantMultiple()
        {
            // Guards the joint search core: dominant period 100, one dropped period 30. m*100 mod 30
            // is 0 at m=3 (300 = 10*30), so the smallest exactly-resonant multiple is 3 (residual 0).
            // Larger resonant multiples (6, 9, ...) must NOT win the tie - the shortest period wins.
            var constraints = new List<PhaseConstraint>
            {
                Orbital("X", 100.0, 0.0),   // dominant (longer period)
                Rotation("Y", 30.0, 0.0)    // dropped
            };
            int m = MissionPeriodicity.FindBestJointMultiple(
                constraints, dominantIdx: 0, dominantPeriod: 100.0, out double residual);
            Assert.Equal(3, m);
            Assert.Equal(0.0, residual, 6);
        }

        [Fact]
        public void FindBestJointMultiple_NoBetterMultiple_StaysAtOne()
        {
            // Guards: when m=1 already gives the smallest dropped phase error within the bound, the
            // search keeps m=1 (no needless period lengthening). Dominant 1000 just over dropped 999:
            // m*1000 mod 999 == m (for m <= 16), so the error grows monotonically (m=1 -> 1, m=2 ->
            // 2, ...), and m=1 wins.
            var constraints = new List<PhaseConstraint>
            {
                Orbital("X", 1000.0, 0.0),
                Rotation("Y", 999.0, 0.0)
            };
            int m = MissionPeriodicity.FindBestJointMultiple(
                constraints, dominantIdx: 0, dominantPeriod: 1000.0, out double residual);
            Assert.Equal(1, m);
            Assert.Equal(1.0, residual, 6); // circular phase error of 1000 vs 999
        }

        [Fact]
        public void AllDroppedWithinTolerance_JudgesEachConstraintAgainstItsOwnTolerance()
        {
            // Guards the 3+-dropped fix: a SHORT-period dropped constraint whose phase error exceeds
            // ITS OWN (tiny) tolerance must fail the check, even though that error is within the
            // LONGEST-period constraint's larger tolerance (a max-residual vs max-tolerance check
            // would wrongly read OK). Rotation tolerance = period * 0.25/360. At step = 30 s:
            //   B(3600): tol ~2.5 s, err 30 s -> OUT of its own tolerance.
            //   C(100000): tol ~69.4 s, err 30 s -> within its own tolerance.
            var constraints = new List<PhaseConstraint>
            {
                Rotation("A", 10000.0, 0.0), // dominant (idx 0) - skipped
                Rotation("B", 3600.0, 0.0),
                Rotation("C", 100000.0, 0.0)
            };
            Assert.False(MissionPeriodicity.AllDroppedWithinTolerance(
                constraints, dominantIdx: 0, step: 30.0, bodyInfo: StockFake()));

            // A step where BOTH dropped constraints are within their own tolerance -> true. step = 1 s
            // is < both tolerances (~2.5 s and ~69.4 s).
            Assert.True(MissionPeriodicity.AllDroppedWithinTolerance(
                constraints, dominantIdx: 0, step: 1.0, bodyInfo: StockFake()));
        }

        [Fact]
        public void JointStepResidual_WorstDroppedError_OverOneCadenceStep()
        {
            // Guards: the per-step residual is the MAX circular phase error across all dropped
            // constraints (not the dominant) at step = multiple * dominantPeriod.
            var constraints = new List<PhaseConstraint>
            {
                Orbital("D", 100.0, 0.0),   // dominant (idx 0) - excluded
                Rotation("A", 30.0, 0.0),   // 200 mod 30 = 20 -> circ 10
                Rotation("B", 70.0, 0.0)    // 200 mod 70 = 60 -> circ 10
            };
            // step = 2*100 = 200. A: circ(200,30)=10; B: circ(200,70)=10. Worst = 10.
            double r = MissionPeriodicity.JointStepResidual(
                constraints, dominantIdx: 0, dominantPeriod: 100.0, multiple: 2);
            Assert.Equal(10.0, r, 6);
        }

        [Fact]
        public void Solve_TidallyLockedMun_RotationAndOrbitalCollapse()
        {
            // Guards: a Mun-surface Rotation + a Mun Orbital share the SAME period (tidal lock), so
            // the residual collapses to 0 and WithinTolerance is true (no double-counting).
            var constraints = new List<PhaseConstraint>
            {
                Orbital("Mun", MunOrbit, 600.0),
                Rotation("Mun", MunRotation, 1000.0) // same period as the orbit
            };
            var sol = MissionPeriodicity.Solve(
                constraints, Support.Supported, 1000.0, 1000.0 + 3 * MunOrbit, StockFake());

            Assert.Equal(MunOrbit, sol.P);
            Assert.Equal(0.0, sol.ResidualSeconds);   // same period -> collapses
            Assert.True(sol.WithinTolerance);
            Assert.Equal("tidal-collapse", sol.Method);
        }

        [Fact]
        public void Solve_NextWindow_FutureWindowK()
        {
            // Guards: NextWindowUT is the smallest UT0 + k*P >= now. With now well past UT0, k>0.
            double ut0 = 1000.0;
            double p = KerbinRotation;
            double now = ut0 + 3.5 * p; // between k=3 and k=4
            var sol = MissionPeriodicity.Solve(
                new[] { Rotation("Kerbin", p, 0.0) }, Support.Supported, ut0, now, StockFake());

            // Smallest k with ut0 + k*p >= now is k=4.
            Assert.Equal(ut0 + 4 * p, sol.NextWindowUT, 3);
            Assert.True(sol.NextWindowUT >= now);
        }

        [Fact]
        public void Solve_FutureDatedUT0_NegativeK_ResolvesToFirstWindowAtOrAfterNow()
        {
            // Guards: a future-dated recording (UT0 > now, e.g. after a career rewind) -> the
            // smallest UT0 + k*P >= now uses a NEGATIVE k, landing on the first window at or after now.
            double ut0 = 100000.0;
            double p = KerbinRotation;
            double now = 1000.0; // far before UT0
            var sol = MissionPeriodicity.Solve(
                new[] { Rotation("Kerbin", p, 0.0) }, Support.Supported, ut0, now, StockFake());

            Assert.True(sol.NextWindowUT >= now);
            Assert.True(sol.NextWindowUT < now + p); // first window at/after now, not skipping one
            // It must be of the form ut0 + k*p.
            double k = (sol.NextWindowUT - ut0) / p;
            Assert.Equal(Math.Round(k), k, 3); // integer k
        }

        [Fact]
        public void Solve_NowEqualsUT0_WindowIsUT0()
        {
            // Guards: when now == UT0 the next window IS UT0 (k=0), not the next cycle.
            double ut0 = 5000.0;
            var sol = MissionPeriodicity.Solve(
                new[] { Rotation("Kerbin", KerbinRotation, 0.0) }, Support.Supported,
                ut0, ut0, StockFake());

            Assert.Equal(ut0, sol.NextWindowUT, 3);
        }

        [Fact]
        public void Solve_ZeroRotationPeriodConstraint_NeverReachesSolve_ButGuardedAnyway()
        {
            // Guards: a degenerate dominant period (P <= 0) falls back to the free loop rather than
            // dividing by zero / refusing. (Extraction already drops zero-period constraints, so
            // this guards the solver's own defense.)
            var sol = MissionPeriodicity.Solve(
                new[] { Rotation("Kerbin", 0.0, 0.0) }, Support.Supported, 1000.0, 1000.0, StockFake());

            Assert.Equal(LoopTiming.MinCycleDuration, sol.P);
            Assert.True(sol.ShouldPhaseLock);
            Assert.False(double.IsNaN(sol.NextWindowUT));
        }

        [Fact]
        public void Solve_Unsupported_ReturnsNoLockSentinel()
        {
            // Guards: an unsupported config (cross-parent / rendezvous / multi-constraint-pre-P2)
            // returns the no-lock sentinel - the caller keeps today's behavior, never mis-scheduling.
            var crossParent = MissionPeriodicity.Solve(
                new[] { Orbital("Duna", DunaOrbit, 4000.0, crossParent: true) },
                Support.UnsupportedCrossParent, 1000.0, 1000.0, StockFake());
            Assert.False(crossParent.ShouldPhaseLock);
            Assert.True(double.IsNaN(crossParent.P));
            Assert.True(double.IsNaN(crossParent.NextWindowUT));
            Assert.Equal(Support.UnsupportedCrossParent, crossParent.Support);

            var rendezvous = MissionPeriodicity.Solve(
                new[] { Rotation("Kerbin", KerbinRotation, 0.0) },
                Support.UnsupportedRendezvous, 1000.0, 1000.0, StockFake());
            Assert.False(rendezvous.ShouldPhaseLock);
        }

        [Fact]
        public void Solve_OverConstrainedTwoRotations_BestEffortLockNonZeroResidual_NeverThrows()
        {
            // Guards: two Rotation(Kerbin) at incompatible offsets (the over-constrained Mun
            // landing-and-return case, modeled as two distinct same-body rotation constraints with
            // different periods to force a residual) still locks the dominant one and reports a
            // non-zero residual without throwing. (The accurate joint best-fit is Phase 2.)
            var constraints = new List<PhaseConstraint>
            {
                Rotation("Kerbin", KerbinRotation, 0.0),
                Rotation("Minmus", 40400.0, 5000.0) // different period -> incommensurate
            };
            var sol = MissionPeriodicity.Solve(
                constraints, Support.Supported, 1000.0, 1000.0 + 2.3 * 40400.0, StockFake());

            Assert.True(sol.ShouldPhaseLock);
            // Both are Rotation constraints, so the longer period dominates: 40400 (Minmus) >
            // KerbinRotation (21549). Phase-2 joint best-fit locks a whole MULTIPLE of 40400 (so the
            // dominant stays locked) chosen to minimize the Kerbin-rotation drift; the residual is
            // non-zero but strictly better than the m=1 wholesale drop, and it never throws.
            double ratio = sol.P / 40400.0;
            Assert.Equal(Math.Round(ratio), ratio, 3); // P is a whole multiple of the dominant period
            Assert.True(ratio >= 1.0);
            Assert.True(sol.ResidualSeconds > 0.0); // Kerbin rotation residual is non-zero
            double m1Residual = MissionPeriodicity.CircularPhaseError(40400.0, KerbinRotation);
            Assert.True(sol.ResidualSeconds <= m1Residual); // best-fit never worse than m=1
        }

        [Fact]
        public void Solve_ToleranceBoundary_FlipsWithinTolerance()
        {
            // Guards: the green/amber readout threshold. A dropped rotation constraint's residual
            // just within vs just outside the rotation tolerance flips WithinTolerance. The rotation
            // tolerance is RotationToleranceFraction (0.25/360) of the period. We construct a
            // dominant orbital with period chosen so the residual lands either side of the boundary.
            // Use a Rotation drop: lock an Orbital with P, drop a Rotation. Choose periods so that
            // k*P mod rotPeriod is a controlled small value.
            double rotPeriod = 36000.0;
            double tol = rotPeriod * (0.25 / 360.0); // 25 s
            // Dominant orbital period = rotPeriod + delta, so after one cycle k=1, residual = delta.
            // Within: delta < tol; outside: delta > tol.
            double deltaWithin = tol * 0.5;
            double deltaOutside = tol * 2.0;

            var within = MissionPeriodicity.Solve(
                new List<PhaseConstraint>
                {
                    Orbital("Mun", rotPeriod + deltaWithin, 0.0),
                    Rotation("Kerbin", rotPeriod, 0.0)
                },
                Support.Supported, 1000.0, 1000.0 + (rotPeriod + deltaWithin), StockFake());
            Assert.True(within.ResidualSeconds <= tol);
            Assert.True(within.WithinTolerance);

            var outside = MissionPeriodicity.Solve(
                new List<PhaseConstraint>
                {
                    Orbital("Mun", rotPeriod + deltaOutside, 0.0),
                    Rotation("Kerbin", rotPeriod, 0.0)
                },
                Support.Supported, 1000.0, 1000.0 + (rotPeriod + deltaOutside), StockFake());
            Assert.True(outside.ResidualSeconds > tol);
            Assert.False(outside.WithinTolerance);
        }

        [Fact]
        public void Solve_LogsVerboseSummary()
        {
            // Guards: the per-solve Verbose summary (Diagnostic Logging contract) with P, the next
            // window, residual, within-tolerance, and method.
            MissionPeriodicity.Solve(
                new[] { Orbital("Mun", MunOrbit, 600.0) }, Support.Supported, 1000.0, 1000.0, StockFake());

            Assert.Contains(logLines, l =>
                l.Contains("[MissionPeriodicity]") && l.Contains("Solve:") &&
                l.Contains("method=single-orbital") && l.Contains("nextWindow="));
        }

        [Fact]
        public void Solve_OverConstrainedLogsWarn()
        {
            // Guards: the over-constrained Warn (residual exceeds tolerance) so a config that cannot
            // loop accurately is never a silent branch.
            var constraints = new List<PhaseConstraint>
            {
                Rotation("Kerbin", KerbinRotation, 0.0),
                Orbital("Mun", MunOrbit, 600.0)
            };
            MissionPeriodicity.Solve(
                constraints, Support.Supported, 1000.0, 1000.0 + MunOrbit + 5000.0, StockFake());

            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") && l.Contains("[MissionPeriodicity]") &&
                l.Contains("exceeds tolerance"));
        }

        // ===================== Quantize helper =====================

        [Fact]
        public void Quantize_RaisesToMultipleOfP_AtOrAboveCadence()
        {
            // Guards: the cadence is quantized UP to the nearest multiple of P (never below the
            // existing floor). cadence 50, P 30 -> 60 (2*P).
            Assert.Equal(60.0, MissionPeriodicity_QuantizePublic(50.0, 30.0), 6);
            // cadence exactly a multiple stays put.
            Assert.Equal(90.0, MissionPeriodicity_QuantizePublic(90.0, 30.0), 6);
            // cadence below P -> P.
            Assert.Equal(30.0, MissionPeriodicity_QuantizePublic(10.0, 30.0), 6);
            // degenerate P leaves cadence unchanged.
            Assert.Equal(50.0, MissionPeriodicity_QuantizePublic(50.0, 0.0), 6);
        }

        // Thin wrapper so the quantize test reads through the builder's internal helper.
        private static double MissionPeriodicity_QuantizePublic(double cadence, double p)
            => MissionLoopUnitBuilder.QuantizeCadenceToMultipleOfP(cadence, p);

        // ===================== Phase 1: builder wiring (gated) =====================

        private static Mission LoopMissionFor(string treeId, double anchorUT,
            LoopTimeUnit unit = LoopTimeUnit.Auto, double interval = 0.0)
        {
            return new Mission("m1", treeId, "Loopy")
            {
                LoopPlayback = true,
                LoopTimeUnit = unit,
                LoopIntervalSeconds = interval,
                LoopAnchorUT = anchorUT
            };
        }

        [Fact]
        public void Build_SupportedSingleBody_SnapsPhaseAnchorToNextWindow()
        {
            // Guards: a supported single-body config (a Kerbin-rotation constraint) SNAPS
            // phaseAnchorUT to the next faithful launch (UT0 + k*rotationPeriod >= LoopAnchorUT),
            // instead of leaving it at the raw LoopAnchorUT. The lock is applied.
            var surface = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var orbit = OrbitLeg("o", 1100, 5000, "Kerbin");
            surface.ChainId = "C"; surface.ChainIndex = 0;
            orbit.ChainId = "C"; orbit.ChainIndex = 1;
            var tree = TreeOf("t", surface, orbit);
            var committed = new List<Recording>(tree.Recordings.Values);

            // Loop enabled at UT0 + 2.5 rotation periods -> next window is UT0 + 3*period.
            double ut0 = 1000.0;
            double anchorEnable = ut0 + 2.5 * KerbinRotation;
            var mission = LoopMissionFor("t", anchorEnable);

            var set = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, StockFake());

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            double expectedWindow = ut0 + 3 * KerbinRotation;
            Assert.Equal(expectedWindow, unit.PhaseAnchorUT, 3); // snapped, NOT anchorEnable
            Assert.NotEqual(anchorEnable, unit.PhaseAnchorUT);
            // The applied-phase-lock Info line fired.
            Assert.Contains(logLines, l =>
                l.Contains("[MissionPeriodicity]") && l.Contains("PhaseLock APPLIED") &&
                l.Contains("method=single-rotation"));
        }

        [Fact]
        public void Build_SupportedSameParentMun_AttachesZeroDriftSchedule()
        {
            // Guards: a supported same-parent Mun config (Rotation(Kerbin) + Orbital(Mun), two
            // incommensurate constraints) is a DRIFTING config, so the builder attaches the zero-drift
            // per-window schedule. The schedule anchors on the TIGHTEST constraint - the launch-pad
            // ROTATION (a fraction of a degree), NOT the Mun (a generous SOI tolerance) - so the launch
            // lands PIXEL-PERFECT over the pad (UT0 + k*KerbinRotation) with the Mun within its SOI
            // tolerance, and faithful windows recur every few days instead of the ~3.5 years the
            // wrong "lock the Mun exactly" choice produced. The unit is non-overlapping (the INVARIANT),
            // and the log says zeroDrift=yes.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithSoiEntry(transfer, 1600, 2000, "Mun");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);
            var committed = new List<Recording>(tree.Recordings.Values);

            double ut0 = 1000.0;
            double anchorEnable = ut0 + 1.5 * MunOrbit;
            var mission = LoopMissionFor("t", anchorEnable);

            var set = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, StockFake());

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            Assert.NotNull(unit.RelaunchSchedule);                       // zero-drift schedule attached
            // INVARIANT: a scheduled unit is non-overlapping (the overlap engine path never sees it).
            Assert.False(GhostPlaybackLogic.UnitMemberOverlaps(unit));
            Assert.Equal(unit.RelaunchSchedule.FirstLaunchUT, unit.PhaseAnchorUT, 3);
            Assert.True(unit.PhaseAnchorUT >= anchorEnable);             // first-play / enable floor honored
            // The PAD (Kerbin rotation, the tightest constraint) is locked EXACTLY: the launch is
            // UT0 + k*KerbinRotation for integer k >= 1, so the pad residual is ZERO.
            double k = (unit.PhaseAnchorUT - ut0) / KerbinRotation;
            Assert.Equal(Math.Round(k), k, 3);
            Assert.True(k >= 1.0);
            double padResidual = MissionPeriodicity.CircularPhaseError(unit.PhaseAnchorUT - ut0, KerbinRotation);
            Assert.True(padResidual < 1e-3, $"pad residual {padResidual} should be ~0 (pad locked exactly)");
            // The Mun is WITHIN its SOI tolerance (SoiRadius/OrbitalVelocity), so the transfer reaches it.
            double munTol = 2429559.0 / 543.0; // StockFake Mun SoiRadius / OrbitalVelocity
            double munResidual = MissionPeriodicity.CircularPhaseError(unit.PhaseAnchorUT - ut0, MunOrbit);
            Assert.True(munResidual <= munTol,
                $"Mun residual {munResidual} should be within SOI tolerance {munTol}");
            // The window is FREQUENT (found within a few dozen pad rotations of the enable time), not
            // the ~3.5 years the old exact-Mun lock produced.
            Assert.True(unit.PhaseAnchorUT - anchorEnable < 100.0 * KerbinRotation,
                "the first faithful window should be reached within ~100 pad rotations (days), not years");
            // The scheduled line surfaces the schedule's OWN aggregate tolerance (not the fixed-cadence
            // fallback), so a reader sees the windows actually flown. Assert the exact CONTRAST the fix
            // exists to surface for this drifting same-parent Mun config: the fixed-cadence fallback is
            // amber (fixedCadenceWithinTol=no - the dropped pad-rotation cannot hold at a whole Mun
            // multiple), while the zero-drift schedule flies faithful (scheduleWithinTol=yes - the pad
            // is locked exactly and the Mun sits within its SOI tolerance).
            Assert.Contains(logLines, l =>
                l.Contains("[MissionPeriodicity]") && l.Contains("PhaseLock APPLIED") &&
                l.Contains("zeroDrift=yes") && l.Contains("scheduleWithinTol=yes") &&
                l.Contains("scheduleWorstResidual=") && l.Contains("fixedCadenceWithinTol=no"));
        }

        [Fact]
        public void Build_SingleConstraint_NoZeroDriftSchedule_KeepsFixedCadence()
        {
            // Guards: a single-constraint (Kerbin-rotation only) config does NOT drift, so it gets the
            // FIXED cadence (no schedule). RelaunchSchedule is null and the log says zeroDrift=no.
            var surface = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var orbit = OrbitLeg("o", 1100, 5000, "Kerbin");
            surface.ChainId = "C"; surface.ChainIndex = 0;
            orbit.ChainId = "C"; orbit.ChainIndex = 1;
            var tree = TreeOf("t", surface, orbit);
            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = LoopMissionFor("t", 1000.0 + 2.5 * KerbinRotation);

            var set = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, StockFake());

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            Assert.Null(unit.RelaunchSchedule);
            Assert.Contains(logLines, l =>
                l.Contains("[MissionPeriodicity]") && l.Contains("PhaseLock APPLIED") &&
                l.Contains("zeroDrift=no"));
        }

        [Fact]
        public void Build_DriftingLongSpan_ThrottleFlooredAtSpan_NonOverlappingByConstruction()
        {
            // Guards the non-overlap INVARIANT under the span-floored throttle (review S1): a drifting
            // Mun config whose mission SPAN is very long would, without the floor, produce faithful
            // windows closer together than the span (overlap). The builder floors the throttle
            // (minSpacing) at the span, so consecutive launches are >= span apart and the unit is
            // non-overlapping BY CONSTRUCTION (not by an after-the-fact min-interval probe). Here the
            // transfer member spans 2000 Mun periods; the schedule is still ATTACHED (not rejected),
            // throttled to >= span, and UnitMemberOverlaps is false.
            double ut0 = 1000.0;
            double hugeEnd = 1100.0 + 2000.0 * MunOrbit;
            double span = hugeEnd - ut0;
            var ascent = SurfaceLeg("s", ut0, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, hugeEnd, "Kerbin");
            WithSoiEntry(transfer, 1600, 2000, "Mun");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);
            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = LoopMissionFor("t", hugeEnd + MunOrbit);

            var set = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, StockFake());

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            Assert.NotNull(unit.RelaunchSchedule);                       // attached, throttled to >= span
            Assert.False(GhostPlaybackLogic.UnitMemberOverlaps(unit));   // non-overlapping by construction
            Assert.True(unit.RelaunchSchedule.MinIntervalSeconds >= span);
            Assert.Contains(logLines, l =>
                l.Contains("[MissionPeriodicity]") && l.Contains("PhaseLock APPLIED") &&
                l.Contains("zeroDrift=yes"));
        }

        [Fact]
        public void Build_Scheduled_HasNoLoiterCutsOrArrivalHold()
        {
            // INV-3 (4.3): the schedule branch of the span clock (TryComputeSpanLoopUT) returns early
            // BEFORE the loiterCut / arrival-hold remap. That early return is correct ONLY because a
            // scheduled unit is mutually exclusive with cuts/hold BY CONSTRUCTION: the schedule attaches
            // exclusively in the same-parent phase-locked block, and the re-aim (cross-parent) block -
            // the only producer of LoiterCuts / ArrivalHoldSeconds - sets RelaunchSchedule=null. This
            // test drives the live Build if-chain (NOT the private TryBuildMissionUnit) with a same-parent
            // drifting Mun config and asserts the mutual-exclusion delta directly on the LoopUnit: a unit
            // with a non-null schedule carries NO loiter cuts and a zero arrival hold, so the span clock's
            // bypass can never silently drop a cut/hold. The first three assertions overlap the existing
            // Build_SupportedSameParentMun.../Build_DriftingLongSpan... tests; the LoiterCuts/ArrivalHold
            // pair is the new INV-3 delta.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithSoiEntry(transfer, 1600, 2000, "Mun");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);
            var committed = new List<Recording>(tree.Recordings.Values);

            double ut0 = 1000.0;
            double spanEnd = 2000.0;            // last member end = the first play's span end
            double span = spanEnd - ut0;
            double anchorEnable = ut0 + 1.5 * MunOrbit;
            var mission = LoopMissionFor("t", anchorEnable);

            var set = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, StockFake());

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            // Schedule attached, anchored on its own first launch, throttled to >= the span (overlap
            // invariant). These overlap the existing same-parent / long-span tests.
            Assert.NotNull(unit.RelaunchSchedule);
            Assert.Equal(unit.RelaunchSchedule.FirstLaunchUT, unit.PhaseAnchorUT, 3);
            Assert.True(unit.RelaunchSchedule.MinIntervalSeconds >= span);
            // The INV-3 mutual-exclusion delta: a scheduled unit NEVER carries a loiter cut or an arrival
            // hold (those are re-aim-only, and re-aim nulls the schedule). The span clock's early return
            // before the cut/hold remap is therefore safe.
            Assert.Null(unit.LoiterCuts);
            Assert.Equal(0.0, unit.ArrivalHoldSeconds);
        }

        [Theory]
        // configKind drives which same-parent (or unsupported) tree is built; each must attach NO schedule.
        [InlineData("single-kerbin")]   // single Rotation(Kerbin) constraint - no drift -> fixed cadence
        [InlineData("tidal-mun")]       // a Mun surface<->orbit handoff (tidally-locked body) - no drift
        [InlineData("cross-parent")]    // UnsupportedCrossParent (Kerbin -> Duna) - never phase-locks
        public void Build_NonDriftingOrUnsupportedConfigs_AttachNoSchedule(string configKind)
        {
            // Matrix (complements Build_SingleConstraint_NoZeroDriftSchedule... at :1145 and
            // Build_UnsupportedCrossParent... at :1248, driven through the live Build if-chain): a
            // single-constraint config, a tidally-locked-body handoff, and an UnsupportedCrossParent
            // config all leave RelaunchSchedule NULL (only a same-parent DRIFTING multi-constraint config
            // attaches the zero-drift schedule). Asserting the matrix here pins that the schedule-attach
            // gate is selective, not "attach for anything supported".
            RecordingTree tree;
            switch (configKind)
            {
                case "single-kerbin":
                {
                    // Kerbin surface ascent + Kerbin orbit handoff = ONE Rotation(Kerbin) constraint.
                    var surface = SurfaceLeg("s", 1000, 1100, "Kerbin");
                    var orbit = OrbitLeg("o", 1100, 5000, "Kerbin");
                    surface.ChainId = "C"; surface.ChainIndex = 0;
                    orbit.ChainId = "C"; orbit.ChainIndex = 1;
                    tree = TreeOf("t", surface, orbit);
                    break;
                }
                case "tidal-mun":
                {
                    // A Mun-only surface<->orbit handoff: the only constraint is Rotation(Mun) (the body is
                    // tidally locked, rotationPeriod == orbit period), so there is nothing incommensurate to
                    // drift against -> no schedule. No Kerbin pad rotation in the included set.
                    var munSurface = SurfaceLeg("s", 1000, 1100, "Mun");
                    var munOrbit = OrbitLeg("o", 1100, 5000, "Mun");
                    munSurface.ChainId = "C"; munSurface.ChainIndex = 0;
                    munOrbit.ChainId = "C"; munOrbit.ChainIndex = 1;
                    tree = TreeOf("t", munSurface, munOrbit);
                    break;
                }
                case "cross-parent":
                {
                    // Kerbin ascent + a heliocentric Duna SOI entry = UnsupportedCrossParent.
                    var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
                    var transfer = OrbitLeg("o", 1100, 5000, "Kerbin");
                    WithSoiEntry(transfer, 5000, 6000, "Duna");
                    ascent.ChainId = "C"; ascent.ChainIndex = 0;
                    transfer.ChainId = "C"; transfer.ChainIndex = 1;
                    tree = TreeOf("t", ascent, transfer);
                    break;
                }
                default:
                    throw new ArgumentException("unknown configKind " + configKind);
            }

            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = LoopMissionFor("t", 123456.0);

            var set = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, StockFake());

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            Assert.Null(unit.RelaunchSchedule);
            // No schedule => the cut/hold remap is also absent (re-aim-only), so the mutual-exclusion
            // delta holds vacuously here too.
            Assert.Null(unit.LoiterCuts);
            Assert.Equal(0.0, unit.ArrivalHoldSeconds);
        }

        [Fact]
        public void Schedule_SaveLoadRoundTrip_RederivesIdentical()
        {
            // INV-4 (4.5): the MissionRelaunchSchedule is NEVER serialized; it is rebuilt on every load
            // from the persisted Mission.LoopAnchorUT plus the live body geometry (folded into
            // MissionLoopUnitBuilder.BuildSignature). So a save/reload must re-derive a BYTE-IDENTICAL
            // launch sequence, or the engine would relaunch at different UTs after a reload than before.
            //
            // We model the round-trip with the actually-serialized inputs: Mission.LoopAnchorUT survives
            // OnSave/OnLoad as a scalar, and the body geometry is re-read each Build from the live
            // IBodyInfo seam (the same value StockFake() returns on every call). We do NOT drive
            // ParsekScenario.OnSave/OnLoad in xUnit (Planetarium / GameEvents are unguarded there); the
            // source-gate / pure equivalent is: persist LoopAnchorUT through a ConfigNode scalar, rebuild
            // a SECOND Mission from the parsed value, Build both with a freshly-constructed StockFake()
            // body digest, and assert the resolved launch sequence over k=0..K is identical.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithSoiEntry(transfer, 1600, 2000, "Mun");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);
            var committed = new List<Recording>(tree.Recordings.Values);

            double anchorEnable = 1000.0 + 1.5 * MunOrbit;

            // --- PRE-SAVE: build the schedule from the in-memory mission. ---
            var missionBefore = LoopMissionFor("t", anchorEnable);
            var setBefore = MissionLoopUnitBuilder.Build(
                new[] { missionBefore }, new[] { tree }, committed, 30.0, StockFake());
            Assert.True(setBefore.TryGetUnitForMember(0, out var unitBefore));
            Assert.NotNull(unitBefore.RelaunchSchedule);

            // --- SAVE: the only persisted schedule INPUT is the LoopAnchorUT scalar (round-tripped via a
            // ConfigNode value using the project's InvariantCulture "R" contract). ---
            var node = new ConfigNode("MISSION");
            node.AddValue("LoopAnchorUT",
                missionBefore.LoopAnchorUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture));

            // --- LOAD: parse the scalar back and reconstruct a fresh Mission. The body geometry is NOT
            // persisted; it is re-read from a freshly-constructed StockFake() (the live-seam equivalent). ---
            double parsedAnchorUT = double.Parse(
                node.GetValue("LoopAnchorUT"), System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(missionBefore.LoopAnchorUT, parsedAnchorUT, 6); // the scalar survives the trip
            var missionAfter = LoopMissionFor("t", parsedAnchorUT);
            var setAfter = MissionLoopUnitBuilder.Build(
                new[] { missionAfter }, new[] { tree }, committed, 30.0, StockFake());
            Assert.True(setAfter.TryGetUnitForMember(0, out var unitAfter));
            Assert.NotNull(unitAfter.RelaunchSchedule);

            // --- ASSERT: the re-derived schedule resolves an IDENTICAL launch sequence. ---
            var a = unitBefore.RelaunchSchedule;
            var b = unitAfter.RelaunchSchedule;
            Assert.Equal(a.FirstLaunchUT, b.FirstLaunchUT, 6);
            Assert.Equal(unitBefore.PhaseAnchorUT, unitAfter.PhaseAnchorUT, 6);
            Assert.Equal(a.MinIntervalSeconds, b.MinIntervalSeconds, 6);

            // Resolve over k=0..K through the assembled schedule object: every launch UT + cycle index
            // matches pre/post. Sweep UTs that step across the first ~K launches (one anchor period per
            // step easily clears each non-uniform relaunch gap), plus a pre-first-launch parked probe and
            // a far-future warp probe.
            const int K = 64;
            double firstLaunch = a.FirstLaunchUT;
            var probes = new List<double> { firstLaunch - MunOrbit }; // parked before L_0
            for (int k = 0; k <= K; k++)
                probes.Add(firstLaunch + k * MunOrbit);
            probes.Add(firstLaunch + 5e8); // far-future warp

            foreach (double probe in probes)
            {
                bool ra = a.TryResolveActiveLaunch(probe, out double la, out long ca);
                bool rb = b.TryResolveActiveLaunch(probe, out double lb, out long cb);
                Assert.Equal(ra, rb);
                if (ra)
                {
                    Assert.Equal(la, lb, 6);
                    Assert.Equal(ca, cb);
                }
                Assert.Equal(a.NextLaunchAfter(probe), b.NextLaunchAfter(probe), 6);
            }
        }

        [Fact]
        public void Build_LoopAnchorBeforeFirstPlay_ClampsAnchorToAfterTheFirstPlay()
        {
            // Guards: a looped mission must never relaunch before its first real play completes - the
            // original recording, [spanStart, spanEnd], which spawns a real vessel at spanEnd. A
            // LoopAnchorUT set BEFORE the recording finished (e.g. a future-dated recording after a
            // career rewind, or a NaN anchor) must be clamped so the phase anchor lands at/after
            // spanEndUT, since the span clock plays nothing before the phase anchor.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithSoiEntry(transfer, 1600, 2000, "Mun");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);
            var committed = new List<Recording>(tree.Recordings.Values);
            const double spanEnd = 2000.0; // last member end (the first play's end)
            const double ut0 = 1000.0;     // recorded launch (= spanStart)

            // Anchor BEFORE the recorded LAUNCH (a future-dated recording, e.g. after a career
            // reset): the loop was enabled at UT 500 but the mission is not flown until UT 1000.
            // WITHOUT the clamp the locked path would snap to the window at UT0=1000 (k=0, < spanEnd
            // = a relaunch during/before the first play) and the unlocked path to 500 (the raw
            // anchor); the floor must push both to >= spanEnd.
            var mission = LoopMissionFor("t", anchorUT: 500.0);

            // Phase-locked path: the zero-drift schedule's first launch stays a faithful window
            // (UT0 + k*KerbinRotation, the pad locked exactly) AND is clamped >= spanEnd. Without the
            // floor the first window could fall at/before spanEnd (a relaunch during the first play);
            // the floor pushes the schedule's first launch past it.
            var locked = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, StockFake());
            Assert.True(locked.TryGetUnitForMember(0, out var lockedUnit));
            Assert.NotNull(lockedUnit.RelaunchSchedule);
            Assert.True(lockedUnit.PhaseAnchorUT >= spanEnd,
                $"locked anchor {lockedUnit.PhaseAnchorUT} must be >= first-play end {spanEnd}");
            double k = (lockedUnit.PhaseAnchorUT - ut0) / KerbinRotation; // pad (Kerbin rot) locked exactly
            Assert.Equal(Math.Round(k), k, 3); // still a faithful UT0 + k*KerbinRotation window
            Assert.True(k >= 1.0, "the clamp pushed past the k=0 (UT0) window that precedes spanEnd");

            // No-body-info (no phase-lock) path: clamps the raw anchor straight to spanEnd.
            var today = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, null);
            Assert.True(today.TryGetUnitForMember(0, out var todayUnit));
            Assert.Equal(spanEnd, todayUnit.PhaseAnchorUT, 3);
        }

        [Fact]
        public void Build_UnsupportedCrossParent_LeavesAnchorAtRawLoopAnchorUT_NoRegression()
        {
            // Guards: an unsupported (cross-parent Duna) config does NOT phase-lock - the anchor
            // stays at the raw LoopAnchorUT and the cadence is the today's-behavior value, so
            // nothing regresses for cases we don't yet handle.
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 5000, "Kerbin");
            WithSoiEntry(transfer, 5000, 6000, "Duna");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);
            var committed = new List<Recording>(tree.Recordings.Values);

            double anchorEnable = 123456.0;
            var mission = LoopMissionFor("t", anchorEnable);

            // With body-info (phase-lock wired) but unsupported config.
            var lockedSet = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, StockFake());
            Assert.True(lockedSet.TryGetUnitForMember(0, out var lockedUnit));

            // Without body-info (today's behavior).
            var todaySet = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0, null);
            Assert.True(todaySet.TryGetUnitForMember(0, out var todayUnit));

            // The unsupported config is byte-identical to today's behavior: same anchor + cadences.
            Assert.Equal(anchorEnable, lockedUnit.PhaseAnchorUT);
            Assert.Equal(todayUnit.PhaseAnchorUT, lockedUnit.PhaseAnchorUT);
            Assert.Equal(todayUnit.CadenceSeconds, lockedUnit.CadenceSeconds);
            Assert.Equal(todayUnit.OverlapCadenceSeconds, lockedUnit.OverlapCadenceSeconds);
            // The skipped verdict line fired with the unsupported reason (now
            // VerboseRateLimited, demoted from Info so it never spams with verbose off).
            Assert.Contains(logLines, l =>
                l.Contains("[VERBOSE]") &&
                l.Contains("[MissionPeriodicity]") && l.Contains("PhaseLock SKIPPED") &&
                l.Contains("UnsupportedCrossParent"));
            // Regression guard for the route log flood: the verdict must NEVER be Info
            // (Info bypasses the verbose-off setting and spammed ~4.2k lines per playtest).
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[INFO]") && l.Contains("PhaseLock SKIPPED"));
        }

        // Mirrors the contract RouteOrchestrator.ResolveLoopUnit relies on: with the three
        // builder SuppressLogging flags set, a Build emits NONE of the pure-derivation
        // diagnostic lines (BuildMissionStructure / ExtractConstraints / Solve / ReaimDiag /
        // MissionLoopUnit / PhaseLock) - yet still builds the unit. This is what stops the
        // per-tick / per-frame route resolve from flooding the log under time warp.
        [Fact]
        public void Build_AllSuppressFlags_EmitsNoPipelineDiagnostics()
        {
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 5000, "Kerbin");
            WithSoiEntry(transfer, 5000, 6000, "Duna");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);
            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = LoopMissionFor("t", 123456.0);

            MissionStructureBuilder.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            GhostPlaybackLogic.LoopUnitSet set;
            try
            {
                set = MissionLoopUnitBuilder.Build(
                    new[] { mission }, new[] { tree }, committed, 30.0, StockFake());
            }
            finally
            {
                MissionStructureBuilder.SuppressLogging = false;
                MissionPeriodicity.SuppressLogging = false;
                MissionLoopUnitBuilder.SuppressLogging = false;
            }

            // Suppression is logging-only: the unit is still built.
            Assert.True(set.TryGetUnitForMember(0, out _));
            // No pipeline diagnostics leaked.
            Assert.DoesNotContain(logLines, l => l.Contains("BuildMissionStructure:"));
            Assert.DoesNotContain(logLines, l => l.Contains("[MissionPeriodicity]"));
            Assert.DoesNotContain(logLines, l => l.Contains("MissionLoopUnit:"));
            Assert.DoesNotContain(logLines, l => l.Contains("[ReaimDiag]"));
        }

        [Fact]
        public void Build_NoBodyInfo_ByteIdenticalToTodaysBehavior()
        {
            // Guards: with no IBodyInfo (the default overload, used by every existing caller/test),
            // the builder NEVER phase-locks - the result is byte-identical to the merged #958 loop
            // behavior (anchor = LoopAnchorUT, raw cadences). This is the strict-superset guarantee.
            var surface = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var orbit = OrbitLeg("o", 1100, 5000, "Kerbin");
            surface.ChainId = "C"; surface.ChainIndex = 0;
            orbit.ChainId = "C"; orbit.ChainIndex = 1;
            var tree = TreeOf("t", surface, orbit);
            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = LoopMissionFor("t", 8888.0);

            var set = MissionLoopUnitBuilder.Build(
                new[] { mission }, new[] { tree }, committed, 30.0); // no bodyInfo overload

            Assert.True(set.TryGetUnitForMember(0, out var unit));
            Assert.Equal(8888.0, unit.PhaseAnchorUT); // raw LoopAnchorUT, no snap
        }

        [Fact]
        public void BuildSignature_BodyGeometryChange_Rebuilds()
        {
            // Guards: a body-geometry change (the live rotation/orbit period of a transited body)
            // moves the signature when bodyInfo is supplied, so the cached unit re-derives P.
            var surface = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var orbit = OrbitLeg("o", 1100, 5000, "Kerbin");
            surface.ChainId = "C"; surface.ChainIndex = 0;
            orbit.ChainId = "C"; orbit.ChainIndex = 1;
            var tree = TreeOf("t", surface, orbit);
            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = LoopMissionFor("t", 8888.0);

            var fakeA = StockFake();
            var fakeB = StockFake();
            fakeB.Rotation["Kerbin"] = KerbinRotation + 100.0; // a planet-pack-like change

            string sigA = MissionLoopUnitBuilder.BuildSignature(
                new[] { mission }, new[] { tree }, committed, 30.0, fakeA);
            string sigB = MissionLoopUnitBuilder.BuildSignature(
                new[] { mission }, new[] { tree }, committed, 30.0, fakeB);

            Assert.NotEqual(sigA, sigB);
        }

        [Fact]
        public void BuildSignature_NoBodyInfo_ByteIdenticalToOldSignature()
        {
            // Guards: without bodyInfo the signature is byte-identical to the pre-periodicity
            // signature (no transited-body digest appended), so nothing about the cache changes for
            // the non-phase-lock path.
            var surface = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var orbit = OrbitLeg("o", 1100, 5000, "Kerbin");
            surface.ChainId = "C"; surface.ChainIndex = 0;
            orbit.ChainId = "C"; orbit.ChainIndex = 1;
            var tree = TreeOf("t", surface, orbit);
            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = LoopMissionFor("t", 8888.0);

            string noBody = MissionLoopUnitBuilder.BuildSignature(
                new[] { mission }, new[] { tree }, committed, 30.0);
            string nullBody = MissionLoopUnitBuilder.BuildSignature(
                new[] { mission }, new[] { tree }, committed, 30.0, null);

            Assert.Equal(noBody, nullBody);
            // And the body-info variant DIFFERS (it appends the digest).
            string withBody = MissionLoopUnitBuilder.BuildSignature(
                new[] { mission }, new[] { tree }, committed, 30.0, StockFake());
            Assert.NotEqual(noBody, withBody);
        }

        // ===== Body-hierarchy walk (salvaged from PR #968; re-aim segment classification) =====

        [Theory]
        [InlineData("Sun", "Sun")]
        [InlineData("Kerbin", "Kerbin,Sun")]
        [InlineData("Mun", "Mun,Kerbin,Sun")]
        [InlineData("Minmus", "Minmus,Kerbin,Sun")]
        [InlineData("Duna", "Duna,Sun")]
        public void AncestorChain_StockBodies_ChildToRootInclusive(string body, string expectedCsv)
        {
            var chain = MissionPeriodicity.AncestorChain(body, StockFake());
            Assert.Equal(expectedCsv, string.Join(",", chain));
        }

        [Fact]
        public void AncestorChain_NullOrUnknown_HandledCleanly()
        {
            Assert.Empty(MissionPeriodicity.AncestorChain(null, StockFake()));
            Assert.Empty(MissionPeriodicity.AncestorChain("", StockFake()));
            // Unknown body: ReferenceBodyName returns null, so the chain is just the body itself.
            Assert.Equal(new[] { "Nope" }, MissionPeriodicity.AncestorChain("Nope", StockFake()));
        }

        [Fact]
        public void AncestorChain_CyclicGraph_TerminatesNoHang()
        {
            var f = new FakeBodyInfo();
            f.Parent["A"] = "B";
            f.Parent["B"] = "A"; // cycle
            Assert.Equal(new[] { "A", "B" }, MissionPeriodicity.AncestorChain("A", f));
        }

        [Theory]
        // launch, target, expectedAncestor, launchToAnc(csv), targetToAnc(csv)
        [InlineData("Kerbin", "Mun", "Kerbin", "", "Mun")]
        [InlineData("Kerbin", "Minmus", "Kerbin", "", "Minmus")]
        [InlineData("Kerbin", "Duna", "Sun", "Kerbin", "Duna")]
        public void TryFindCommonAncestor_StockPairs(
            string launch, string target, string expAnc, string expLaunchCsv, string expTargetCsv)
        {
            bool ok = MissionPeriodicity.TryFindCommonAncestor(
                launch, target, StockFake(), out string anc, out var l2a, out var t2a);
            Assert.True(ok);
            Assert.Equal(expAnc, anc);
            Assert.Equal(expLaunchCsv, string.Join(",", l2a));
            Assert.Equal(expTargetCsv, string.Join(",", t2a));
        }

        [Fact]
        public void TryFindCommonAncestor_SameBody_AncestorIsItselfBothChainsEmpty()
        {
            bool ok = MissionPeriodicity.TryFindCommonAncestor(
                "Kerbin", "Kerbin", StockFake(), out string anc, out var l2a, out var t2a);
            Assert.True(ok);
            Assert.Equal("Kerbin", anc);
            Assert.Empty(l2a);
            Assert.Empty(t2a);
        }

        [Fact]
        public void TryFindCommonAncestor_SameParentVsCrossParent_DistinguishesReaimMode()
        {
            // The re-aim mode switch: launchToAnc EMPTY == same-parent (faithful replay);
            // launchToAnc NON-EMPTY == cross-parent (re-aim).
            MissionPeriodicity.TryFindCommonAncestor("Kerbin", "Mun", StockFake(), out _, out var munLaunch, out _);
            Assert.Empty(munLaunch);                 // Mun is same-parent -> faithful
            MissionPeriodicity.TryFindCommonAncestor("Kerbin", "Duna", StockFake(), out _, out var dunaLaunch, out _);
            Assert.NotEmpty(dunaLaunch);             // Duna is cross-parent -> re-aim
        }

        [Fact]
        public void TryFindCommonAncestor_Disconnected_ReturnsFalse()
        {
            var f = new FakeBodyInfo();
            f.Parent["Kerbin"] = "Sun"; f.Parent["Sun"] = null;
            f.Parent["X"] = "OtherStar"; f.Parent["OtherStar"] = null;
            bool ok = MissionPeriodicity.TryFindCommonAncestor(
                "Kerbin", "X", f, out string anc, out var l2a, out var t2a);
            Assert.False(ok);
            Assert.Null(anc);
            Assert.Empty(l2a);
            Assert.Empty(t2a);
        }

        // ===================== M-MIS-10 archetype 3: launch from a NON-Kerbin body =====================
        // Every pre-existing extraction fixture in this file launches from KERBIN (the earliest
        // surface/orbit body is always "Kerbin"; Mun/Minmus/Duna appear only as later SOI targets or
        // transited landings). The extraction + scheduler are body-name-parametric by construction,
        // but the 2026-07-06 verification sweep marked the off-Kerbin PAD launch AUTO-NONE. These
        // run the REAL ExtractConstraints + TryBuildRelaunchSchedule on Mun-pad fixtures.

        [Fact]
        public void Extract_MunPadLaunch_EmitsRotationMunPad_LaunchBodyMun()
        {
            // Guards: a Mun surface ascent -> Mun orbit hand-off makes MUN the launch body and
            // emits the Rotation(Mun) PAD constraint with Mun's own rotation period - never
            // Kerbin's. The launch body's own orbit is not an SOI entry, so a bare ascent is a
            // single-constraint config: no zero-drift schedule (free cadence), same as the
            // equivalent Kerbin-only shape.
            var ascent = SurfaceLeg("s", 1000, 1100, "Mun");
            var orbit = OrbitLeg("o", 1100, 1600, "Mun");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            orbit.ChainId = "C"; orbit.ChainIndex = 1;
            var tree = TreeOf("t", ascent, orbit);
            var fake = StockFake();

            var ex = Extract(tree, fake);

            Assert.Equal("Mun", ex.LaunchBodyName);
            Assert.Equal(Support.Supported, ex.Support);
            PhaseConstraint pad = Assert.Single(ex.Constraints);
            Assert.Equal(ConstraintKind.Rotation, pad.Kind);
            Assert.Equal("Mun", pad.BodyName);
            Assert.Equal(MunRotation, pad.PeriodSeconds);
            Assert.NotEqual(KerbinRotation, pad.PeriodSeconds);
            Assert.Equal(0.0, pad.PhaseOffsetSeconds);
            Assert.False(pad.RelativeToParent);

            bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                ex.Constraints, ex.Support, ex.UT0, ex.UT0, fake,
                out MissionRelaunchSchedule schedule,
                launchBodyName: ex.LaunchBodyName);
            Assert.False(ok);       // single constraint -> fixed cadence, no drift schedule
            Assert.Null(schedule);
        }

        [Fact]
        public void Extract_MunPadStationResupply_ScheduleAnchorsToMunPadRotation()
        {
            // Guards the full off-Kerbin pad pipeline: a Mun surface launch rendezvousing with a
            // station in MUN orbit (the supported same-parent VesselOrbital shape) extracts
            // Rotation(Mun) pad + VesselOrbital(Mun), stays Supported, and the REAL zero-drift
            // scheduler anchors on the MUN pad: every launch is an exact whole multiple of Mun's
            // rotation period after UT0, and never lands on a Kerbin-rotation multiple.
            // Hand-checkable: T_station=2500 -> tolerance 2500*(3/360) ~ 20.83s;
            // k*138984.38 mod 2500 first falls within it at k=32 (residual 0.16s), and
            // 32*138984.38 sits 8318.6s from the nearest Kerbin-rotation multiple.
            var ascent = SurfaceLeg("s", 1000, 1100, "Mun");
            var rendezvous = OrbitLeg("o", 1100, 1600, "Mun");
            WithRendezvous(rendezvous, 1200, 1500, StationPid);
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            rendezvous.ChainId = "C"; rendezvous.ChainIndex = 1;
            var tree = TreeOf("t", ascent, rendezvous);
            var fake = StockFake();
            fake.VesselOrbits[StationPid] = (2500.0, "Mun");    // low-Mun-orbit station

            var ex = Extract(tree, fake);

            Assert.Equal("Mun", ex.LaunchBodyName);
            Assert.Equal(Support.Supported, ex.Support);
            Assert.Null(ex.UnsupportedReason);
            PhaseConstraint pad = ex.Constraints.Single(c => c.Kind == ConstraintKind.Rotation);
            Assert.Equal("Mun", pad.BodyName);
            Assert.Equal(MunRotation, pad.PeriodSeconds);
            PhaseConstraint vo = ex.Constraints.Single(c => c.Kind == ConstraintKind.VesselOrbital);
            Assert.Equal("Mun", vo.BodyName);                   // the ORBITED body is Mun
            Assert.Equal(2500.0, vo.PeriodSeconds);
            Assert.Equal(StationPid, vo.AnchorVesselPid);

            // The tightest duty cycle is the Mun pad (0.25deg/360 < station 3deg/360).
            int anchorIdx = MissionPeriodicity.SelectAnchorConstraintIndex(
                ex.Constraints, fake, launchBodyName: ex.LaunchBodyName);
            Assert.Equal(ConstraintKind.Rotation, ex.Constraints[anchorIdx].Kind);
            Assert.Equal("Mun", ex.Constraints[anchorIdx].BodyName);

            bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                ex.Constraints, ex.Support, ex.UT0, ex.UT0, fake,
                out MissionRelaunchSchedule schedule,
                launchBodyName: ex.LaunchBodyName);
            Assert.True(ok);
            Assert.NotNull(schedule);

            double sinceUT0 = schedule.FirstLaunchUT - ex.UT0;
            Assert.Equal(32.0 * MunRotation, sinceUT0, 3);
            double munResidual = Math.Abs(Math.IEEERemainder(sinceUT0, MunRotation));
            Assert.True(munResidual < 1e-3,
                $"first launch must pin exactly to the Mun pad rotation (residual {munResidual})");
            double kerbinRem = sinceUT0 % KerbinRotation;
            double kerbinDist = Math.Min(kerbinRem, KerbinRotation - kerbinRem);
            Assert.True(kerbinDist > 60.0,
                $"the schedule must anchor on Mun's rotation, not Kerbin's (distance {kerbinDist}s)");
        }

        [Fact]
        public void Extract_MunLaunchKerbinReturn_MoonRootedFrame_LocksOnMunAndKerbinRotation()
        {
            // Guards the Mun-launch + Kerbin-return shape under the moon-rooted frame (rule 4a):
            // the whole trip happens inside Kerbin's SOI, so Kerbin's orbit around the Sun does
            // not matter. Kerbin (the launch moon's planet) emits no Orbital constraint; the
            // launch moon emits Orbital(Mun) because the mission left it, and both rotation
            // constraints (Mun pad + transited Kerbin landing) still extract with their own
            // bodies' periods. The extraction is Supported, so the loop is phase-locked instead
            // of falling back to fixed spacing.
            var ascent = SurfaceLeg("s", 1000, 1100, "Mun");
            var transfer = OrbitLeg("o", 1100, 1600, "Mun");
            WithSoiEntry(transfer, 1600, 2000, "Kerbin");
            var landing = SurfaceLeg("l", 2000, 2500, "Kerbin");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            landing.ChainId = "C"; landing.ChainIndex = 2;
            var tree = TreeOf("t", ascent, transfer, landing);
            var fake = StockFake();

            var ex = Extract(tree, fake);

            Assert.Equal("Mun", ex.LaunchBodyName);
            Assert.Equal(Support.Supported, ex.Support);

            PhaseConstraint orb = ex.Constraints.Single(c => c.Kind == ConstraintKind.Orbital);
            Assert.Equal("Mun", orb.BodyName);
            Assert.False(orb.RelativeToParent);

            var rotations = ex.Constraints.Where(c => c.Kind == ConstraintKind.Rotation).ToList();
            Assert.Equal(2, rotations.Count);
            Assert.Equal("Mun", rotations[0].BodyName);         // the pad, earliest surface start
            Assert.Equal(MunRotation, rotations[0].PeriodSeconds);
            Assert.Equal("Kerbin", rotations[1].BodyName);      // the transited landing
            Assert.Equal(KerbinRotation, rotations[1].PeriodSeconds);

            bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                ex.Constraints, ex.Support, ex.UT0, ex.UT0, fake,
                out MissionRelaunchSchedule schedule,
                launchBodyName: ex.LaunchBodyName);
            Assert.True(ok);
            Assert.NotNull(schedule);
        }

        // ===================== Extraction answer pins (wave 2 W1c) =====================
        // The extractor's answer for a spread of fixtures, captured from the extractor as it
        // was before it took the trimmed member windows as an input (it used to compute them
        // itself through MissionLoopUnitBuilder). The re-pointed callers (the loop-unit
        // builder, the Missions window, the in-game real-save finder) all go through
        // MissionLoopUnitBuilder.ExtractPeriodicityConstraints, which these drive.

        private static string DescribeExtraction(ConstraintExtraction ex)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            return "support=" + ex.Support
                + " launch=" + (ex.LaunchBodyName ?? "null")
                + " ut0=" + ex.UT0.ToString("R", ic)
                + " unsupported=" + (ex.UnsupportedReason ?? "null")
                + " drift=" + (ex.DriftAmberReason ?? "null")
                + " constraints=[" + (ex.Constraints == null
                    ? "null"
                    : string.Join("; ", ex.Constraints.Select(c => c.ToString()))) + "]";
        }

        private static IEnumerable<(string name, ConstraintExtraction ex)> PinnedExtractions()
        {
            yield return ("bare-orbit", Extract(TreeOf("t", OrbitLeg("o", 1000, 2000, "Kerbin")), StockFake()));

            var surface = SurfaceLeg("s", 100, 200, "Kerbin");
            var orbit = OrbitLeg("o", 200, 800, "Kerbin");
            surface.ChainId = "C"; surface.ChainIndex = 0;
            orbit.ChainId = "C"; orbit.ChainIndex = 1;
            yield return ("launch-orbit", Extract(TreeOf("t", surface, orbit), StockFake()));

            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithSoiEntry(transfer, 1600, 2000, "Mun");
            var munLanding = SurfaceLeg("m", 2000, 2500, "Mun");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            munLanding.ChainId = "C"; munLanding.ChainIndex = 2;
            var munTree = TreeOf("t", ascent, transfer, munLanding);
            yield return ("mun-landing", Extract(munTree, StockFake()));
            yield return ("mun-landing-excluded", Extract(munTree, StockFake(), new HashSet<string> { "s" }));

            yield return ("resupply", Extract(ResupplyTree(), StationFake()));
            yield return ("cross-parent-resupply", Extract(CrossParentResupplyTree(), StationFake(body: "Duna")));
            yield return ("cross-parent-no-anchor", Extract(CrossParentResupplyTree(), StockFake()));
            yield return ("jool-tour", Extract(ReaimJoolTourTree(), JoolSystemFake()));

            var (view, compRoots) = Models(TreeOf("t", OrbitLeg("o", 100, 200, "Kerbin")));
            yield return ("nothing-committed", MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, new List<Recording>(), new HashSet<string>(), StockFake()));
            yield return ("null-committed", MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, null, new HashSet<string>(), StockFake()));
            yield return ("null-body-info", MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, new List<Recording>(), new HashSet<string>(), null));
        }

        [Fact]
        public void ExtractPeriodicityConstraints_AnswersArePinnedToThePreDecoupleExtractor()
        {
            var expected = new Dictionary<string, string>
            {
                { "bare-orbit", "support=Supported launch=Kerbin ut0=1000 unsupported=null drift=null constraints=[]" },
                { "launch-orbit", "support=Supported launch=Kerbin ut0=100 unsupported=null drift=null constraints=[Rotation(Kerbin) P=21549.425 off=0]" },
                { "mun-landing", "support=Supported launch=Kerbin ut0=1000 unsupported=null drift=null constraints=[Rotation(Kerbin) P=21549.425 off=0; Rotation(Mun) P=138984.38 off=1000; Orbital(Mun) same-parent P=138984.38 off=600]" },
                { "mun-landing-excluded", "support=Supported launch=null ut0=NaN unsupported=null drift=null constraints=[]" },
                { "resupply", "support=Supported launch=Kerbin ut0=1000 unsupported=null drift=null constraints=[Rotation(Kerbin) P=21549.425 off=0; VesselOrbital(4242@Kerbin) P=1800 off=200]" },
                { "cross-parent-resupply", "support=UnsupportedCrossParent launch=Kerbin ut0=1000 unsupported=orbital target 'Duna' is not a direct child of launch body 'Kerbin' (synodic, Phase 4) drift=null constraints=[Rotation(Kerbin) P=21549.425 off=0; Orbital(Duna) cross-parent P=17315400 off=600; VesselOrbital(4242@Duna) P=1800 off=800]" },
                { "cross-parent-no-anchor", "support=UnsupportedRendezvous launch=Kerbin ut0=1000 unsupported=rendezvous anchor vessel pid=4242 not in save / no closed orbit (or a different launch of the same craft) drift=null constraints=[Rotation(Kerbin) P=21549.425 off=0; Orbital(Duna) cross-parent P=17315400 off=600]" },
                { "jool-tour", "support=UnsupportedCrossParent launch=Kerbin ut0=1000 unsupported=orbital target 'Jool' is not a direct child of launch body 'Kerbin' (synodic, Phase 4) drift=null constraints=[Rotation(Kerbin) P=21549.425 off=0; Orbital(Jool) cross-parent P=104661432 off=999000; Orbital(Laythe) cross-parent P=52980.9 off=1004000; Orbital(Vall) cross-parent P=105962.1 off=1009000; Orbital(Tylo) cross-parent P=211926.4 off=1014000]" },
                { "nothing-committed", "support=Supported launch=null ut0=NaN unsupported=null drift=null constraints=[]" },
                { "null-committed", "support=Supported launch=null ut0=NaN unsupported=null drift=null constraints=[]" },
                { "null-body-info", "support=Supported launch=null ut0=NaN unsupported=null drift=null constraints=[]" },
            };
            var actual = PinnedExtractions().ToList();
            foreach (var (name, ex) in actual)
                Assert.Equal(name + " " + expected[name], name + " " + DescribeExtraction(ex));
            Assert.Equal(expected.Count, actual.Count);
        }

        [Fact]
        public void ExtractPeriodicityConstraints_EqualsTheExtractorOverTheBuildersMemberWindows()
        {
            var ascent = SurfaceLeg("s", 1000, 1100, "Kerbin");
            var transfer = OrbitLeg("o", 1100, 1600, "Kerbin");
            WithSoiEntry(transfer, 1600, 2000, "Mun");
            ascent.ChainId = "C"; ascent.ChainIndex = 0;
            transfer.ChainId = "C"; transfer.ChainIndex = 1;
            var tree = TreeOf("t", ascent, transfer);
            var committed = new List<Recording>(tree.Recordings.Values);
            var excluded = new HashSet<string>();
            var (view, compRoots) = Models(tree);

            ConstraintExtraction viaBuilder = MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, committed, excluded, StockFake());
            var windows = MissionLoopUnitBuilder.ComputeTrimmedMemberWindows(
                view, compRoots, committed, excluded, null, out _, out _);
            ConstraintExtraction direct = MissionPeriodicity.ExtractConstraints(
                view, windows, committed, StockFake());

            Assert.Equal(DescribeExtraction(direct), DescribeExtraction(viaBuilder));
            Assert.Equal(2, viaBuilder.Constraints.Count);

            // An empty window set reads as "no included members", as the extractor's own
            // empty-set branch did.
            ConstraintExtraction empty = MissionPeriodicity.ExtractConstraints(
                view, new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>(), committed, StockFake());
            Assert.Empty(empty.Constraints);
            Assert.True(double.IsNaN(empty.UT0));
        }
    }
}
