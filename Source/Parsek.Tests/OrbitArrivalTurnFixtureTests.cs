using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The permanent property test of the orbit-arrival turn (todo REAIM-SOI-EDGE-ARRIVAL-JUMP):
    /// the six committed orbit-arrival recordings, each built into its loop unit by the REAL
    /// builder (so eligibility is the product's own stamp), then 20 loop windows on the unit's own
    /// schedule through the pure shell solve. Every window either turns, with the arrival gap
    /// (the conic's end against the TURNED recorded arrival segment's start, through the same
    /// LAN rotation the assembler applies) under 1 m, inbound, and the arc outside the recorded
    /// entry radius before the seam, or keeps today's look with a named reason. The per-fixture
    /// fallback counts are pinned.
    ///
    /// <para>The live solve reads stock orbits; this is the two-body model of them (stock KSP 1.12
    /// planet elements, the product's own Lambert solver and helpers), the same model
    /// <see cref="ReaimEccentricWindowMeasurementTests"/> ties to two flown lanes. Candidate 0 of
    /// the centre synthesis is modelled by its guard chain (sane, direction, tilt, encounter); a
    /// window it would not accept would use another tof candidate and keep today's look
    /// (<c>tof-candidate</c>).</para>
    /// </summary>
    [Collection("Sequential")]
    public class OrbitArrivalTurnFixtureTests : IDisposable
    {
        internal const double SunMu = 1.1723328e18;
        private const int Windows = 20;
        private readonly ITestOutputHelper output;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        public OrbitArrivalTurnFixtureTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ stock planets

        internal sealed class Planet
        {
            internal string Name;
            internal double IncDeg, Soi, Mu;
            internal OrbitSegment Elements;
            internal BallisticExtrapolator.TwoBodyOrbit Orbit;

            internal Planet(string name, double sma, double ecc, double incDeg, double lanDeg,
                double argPeDeg, double mna, double soi, double mu)
            {
                Name = name; IncDeg = incDeg; Soi = soi; Mu = mu;
                var seg = new OrbitSegment
                {
                    bodyName = "Sun", inclination = incDeg, eccentricity = ecc, semiMajorAxis = sma,
                    longitudeOfAscendingNode = lanDeg, argumentOfPeriapsis = argPeDeg,
                    meanAnomalyAtEpoch = mna, epoch = 0.0,
                };
                Elements = seg;
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, SunMu, out Orbit));
            }

            internal double Period => Orbit.Period;

            internal void State(double ut, out Vector3d r, out Vector3d v)
            {
                Orbit.GetStateAtUT(ut, out Vector3d p, out Vector3d q);
                r = p.xzy; v = q.xzy;
            }

            internal Vector3d Pos(double ut)
            {
                State(ut, out Vector3d r, out _);
                return r;
            }
        }

        // Stock KSP 1.12 planet elements (epoch 0); SOI radius and mu as stock prints them.
        internal static Planet Body(string n)
        {
            switch (n)
            {
                case "Kerbin": return new Planet(n, 13599840256.0, 0.0, 0.0, 0.0, 0.0, 3.14, 84159286.0, 3.5316e12);
                case "Moho": return new Planet(n, 5263138304.0, 0.2, 7.0, 70.0, 15.0, 3.14, 9646663.0, 1.6860938e11);
                case "Eve": return new Planet(n, 9832684544.0, 0.01, 2.1, 15.0, 0.0, 3.14, 85109365.0, 8.1717302e12);
                case "Duna": return new Planet(n, 20726155264.0, 0.051, 0.06, 135.5, 0.0, 3.14, 47921949.0, 3.0136321e11);
                case "Dres": return new Planet(n, 40839348203.0, 0.145, 5.0, 280.0, 90.0, 3.14, 32832840.0, 2.1484489e10);
                case "Jool": return new Planet(n, 68773560320.0, 0.05, 1.304, 52.0, 0.0, 0.1, 2.4559852e9, 2.82528e14);
                case "Eeloo": return new Planet(n, 90118820000.0, 0.26, 6.15, 50.0, 260.0, 3.14, 119082942.0, 7.4410815e10);
            }
            throw new ArgumentException(n);
        }

        // Stock bodies with sidereal rotation periods (the builder's pad alignment reads them).
        internal sealed class RotatingStockBodies : IBodyInfo
        {
            private readonly OptimizerBurnCutsPhase0Tests.StockBodies inner = new OptimizerBurnCutsPhase0Tests.StockBodies();
            private static readonly Dictionary<string, double> Rot = new Dictionary<string, double>
            {
                { "Kerbin", 21549.425183 }, { "Moho", 1210000.0 }, { "Eve", 80500.0 }, { "Duna", 65517.859 },
                { "Dres", 34800.0 }, { "Jool", 36000.0 }, { "Eeloo", 19460.0 },
            };
            public double RotationPeriod(string b) => Rot.TryGetValue(b ?? "", out double p) ? p : inner.RotationPeriod(b);
            // The planets' years as Orbit.period has them, 2 pi sqrt(a^3 / GM). The inner table rounds Kerbin's
            // to 9203545 s, which puts a loop anchor 1 to 2 s after the one the game logs; a test that holds a
            // lane's own numbers asks for these.
            private static readonly Dictionary<string, double> GameYears = new Dictionary<string, double>
            {
                { "Moho", 2215754.219684322 }, { "Eve", 5657995.146483038 }, { "Kerbin", 9203544.617501417 },
                { "Duna", 17315400.142569777 }, { "Dres", 47893063.1385932 }, { "Jool", 104661432.10798863 },
                { "Eeloo", 156992048.3973586 }, { "Mun", 138984.37657447575 }, { "Minmus", 1077310.5210188075 },
            };
            private readonly bool gameYears;
            internal RotatingStockBodies(bool gameYears = false) { this.gameYears = gameYears; }

            public double OrbitPeriod(string b)
                => gameYears && GameYears.TryGetValue(b ?? "", out double p) ? p : inner.OrbitPeriod(b);
            public string ReferenceBodyName(string b) => inner.ReferenceBodyName(b);
            public double SoiRadius(string b) => inner.SoiRadius(b);
            public double OrbitalVelocity(string b) => inner.OrbitalVelocity(b);
            public double GravParameter(string b) => inner.GravParameter(b);
            public double Radius(string b) => inner.Radius(b);
            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid,
                out double periodSeconds, out string orbitBodyName)
            { periodSeconds = double.NaN; orbitBodyName = null; return false; }
        }

        // ------------------------------------------------------------------ the unit

        internal struct LoadedUnit
        {
            internal ReaimMissionPlan Plan;
            internal ReaimWindowPlanner.ReaimWindowSchedule Schedule;
            internal int TransferMemberIndex;
            internal List<Recording> Committed;
            internal GhostPlaybackLogic.LoopUnit Unit;
        }

        /// <summary>Loads a committed fixture and builds its loop unit through the real builder.
        /// <paramref name="mutate"/>, when given, edits the committed list the builder reads
        /// before the build. <paramref name="bodies"/>, when given, replaces the stock rotating
        /// bodies (a test that needs a live station passes one that answers its vessel orbit).</summary>
        // optimized: through the save's own optimizer pass, as the game loads it. A flight it cuts plays its
        // transfer from a new row with a new id, which a pin on the stored id would never match.
        // keptLeg: aimed from its burn round the Sun where it flew one, as the game does; off, the shapes such a
        // flight has when that is refused (its landing timed on its own, a faithful Moho loop) are what is tested.
        internal static LoadedUnit BuildUnit(string fixture, Action<List<Recording>> mutate = null,
            IBodyInfo bodies = null, bool optimized = false, bool keptLeg = false)
        {
            bool offBefore = KeptFirstLeg.OffForTesting;
            KeptFirstLeg.OffForTesting = !keptLeg;
            try
            {
                return BuildUnitNow(fixture, mutate, bodies, optimized);
            }
            finally
            {
                KeptFirstLeg.OffForTesting = offBefore;
            }
        }

        private static LoadedUnit BuildUnitNow(
            string fixture, Action<List<Recording>> mutate, IBodyInfo bodies, bool optimized)
        {
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            if (optimized)
                CommittedListOptimizer.RunOptimizationPass();
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            Assert.NotEmpty(trees);
            var committed = RecordingStore.CommittedRecordings.ToList();
            mutate?.Invoke(committed);
            foreach (RecordingTree tree in trees)
            {
                var mission = new Mission("m-" + tree.Id, tree.Id, fixture)
                {
                    LoopPlayback = true,
                    LoopTimeUnit = LoopTimeUnit.Auto,
                    LoopIntervalSeconds = 0.0,
                };
                mission.LoopTrueWindowsFromUT = mission.LoopAnchorUT = 1.0;
                if (!MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                        mission, trees, committed, 30.0, bodies ?? new RotatingStockBodies(),
                        TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit unit))
                    continue;
                if (unit.IsReaim)
                    return new LoadedUnit
                    {
                        Plan = unit.ReaimPlan.Value,
                        Schedule = unit.ReaimSchedule.Value,
                        TransferMemberIndex = unit.TransferMemberIndex,
                        Committed = committed,
                        Unit = unit,
                    };
            }
            throw new Xunit.Sdk.XunitException(fixture + ": no tree built an engaged re-aim unit");
        }

        // ------------------------------------------------------------------ one window

        internal sealed class WindowOutcome
        {
            internal long Window;
            internal double DepartureUT, ArrivalUT;
            internal string Reason;          // null = turned
            internal OrbitArrivalTurn.ShellResult Shell;
            internal double ArrivalGapMeters = double.NaN;
            internal string CentreTilt;
            internal BallisticExtrapolator.TwoBodyOrbit Conic; // the turned window's shell conic, its second arc when folded
        }

        // Candidate 0 of the centre synthesis: the synthesizer's guard chain on the centre conic.
        private static bool CentreCandidateAccepted(Planet k, Planet t, double dep, double tof, bool prograde,
            out string tilt)
        {
            tilt = "fail";
            k.State(dep, out Vector3d r1, out Vector3d vK);
            t.State(dep + tof, out Vector3d rT, out Vector3d vT);
            if (!UvLambert.Solve(SunMu, r1, rT, tof, prograde, Vector3d.Cross(r1, vK), out Vector3d v1, out _))
                return false;
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreate(r1.xzy, v1.xzy, SunMu, dep, out var c)
                || !ReaimTransferSynthesizer.IsSaneTransferConic(c.Eccentricity, c.SemiMajorAxis))
                return false;
            double inc = c.Inclination * 180.0 / Math.PI;
            if (ReaimTransferSynthesizer.IsRetrogradeTransfer(inc) != !prograde)
                return false;
            double bound = ReaimTransferSynthesizer.InclinationBoundDegrees(k.IncDeg, t.IncDeg);
            Vector3d nT = Vector3d.zero;
            bool safe = false;
            if (ReaimTransferSynthesizer.IsExcessiveTiltTransfer(inc, bound))
            {
                nT = ReaimTransferSynthesizer.ComputeIntendedPlaneNormal(rT, vT);
                if (nT == Vector3d.zero) return false;
                safe = ReaimTransferSynthesizer.ConstrainTransferPlaneIsSafe(
                    r1, nT, t.IncDeg, ReaimTransferSynthesizer.InclinationToleranceDegrees);
            }
            var disp = ReaimTransferSynthesizer.DecideTiltDisposition(inc, bound, safe);
            tilt = disp.ToString();
            if (disp == ReaimTransferSynthesizer.TiltDisposition.Fire)
            {
                if (!ReaimTransferSynthesizer.ConstrainTransferPlane(r1, v1, nT, out Vector3d v1c)
                    || !BallisticExtrapolator.TwoBodyOrbit.TryCreate(r1.xzy, v1c.xzy, SunMu, dep, out var cc)
                    || !ReaimTransferSynthesizer.IsSaneTransferConic(cc.Eccentricity, cc.SemiMajorAxis)
                    || ReaimTransferSynthesizer.IsRetrogradeTransfer(cc.Inclination * 180.0 / Math.PI) != !prograde
                    || ReaimTransferSynthesizer.IsExcessiveTiltTransfer(cc.Inclination * 180.0 / Math.PI, bound))
                    return false;
                if (!Meets(cc, t, dep, tof))
                    tilt = "Fire-miss-retain";
            }
            return Meets(c, t, dep, tof); // the solver conic ends at the centre: always an encounter
        }

        private static bool Meets(BallisticExtrapolator.TwoBodyOrbit c, Planet t, double dep, double tof)
        {
            for (int i = 1; i <= 96; i++)
            {
                double ut = dep + tof * i / 96;
                if ((c.GetPositionAtUT(ut).xzy - t.Pos(ut)).magnitude <= t.Soi)
                    return true;
            }
            return false;
        }

        /// <summary>One window through the product's own solve. <paramref name="fold"/> defaults to one
        /// arc, today's look; a test of what playback draws passes
        /// <see cref="OrbitArrivalTurn.ShippedFoldPolicy"/>.</summary>
        internal static WindowOutcome SolveWindow(ReaimMissionPlan plan, Planet k, Planet t,
            long window, double dep, double tof, bool requireCentreCandidate = true,
            TransferFoldPolicy fold = TransferFoldPolicy.Never)
        {
            var o = new WindowOutcome { Window = window, DepartureUT = dep, ArrivalUT = dep + tof };
            bool prograde = !(plan.HeliocentricLeg.inclination > 90.0);
            if (requireCentreCandidate && !CentreCandidateAccepted(k, t, dep, tof, prograde, out o.CentreTilt))
            {
                o.Reason = OrbitArrivalTurn.ReasonTofCandidate;
                return o;
            }
            OrbitSegment leg = plan.ArrivalLeg;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(leg, t.Mu, out var legOrbit));
            legOrbit.GetStateAtUT(plan.RecordedArrivalUT, out Vector3d ep, out Vector3d ev);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(plan.ParkingOrbit, k.Mu, out var escape));
            escape.GetStateAtUT(plan.RecordedSoiExitUT, out _, out Vector3d xv);
            double arr = dep + tof;
            k.State(dep, out Vector3d r1, out Vector3d vK);
            t.State(arr, out Vector3d rT, out Vector3d vT);
            var inputs = new OrbitArrivalTurn.ShellInputs
            {
                Mu = SunMu, R1 = r1, LaunchVelocity = vK, DepartureUT = dep, TofSeconds = tof,
                Prograde = prograde, TargetPos = rT, TargetVel = vT,
                LaunchIncDeg = k.IncDeg, TargetIncDeg = t.IncDeg,
                EntryPos = ep.xzy, EntryVel = ev.xzy,
                TargetPositionAtUT = t.Pos, Solver = UvLambertTransferSolver.Default,
                CentreTiltRepinned = o.CentreTilt == "Fire",
                ExitVel = xv.xzy, Fold = fold,
            };
            o.Shell = OrbitArrivalTurn.SolveShell(inputs);
            o.Reason = o.Shell.Turned ? null : o.Shell.Reason;
            if (o.Shell.Turned)
            {
                // The arrival gap through the assembler's own LAN rotation of the recorded leg.
                OrbitSegment turned = ReaimSegmentAssembler.RotateLanForParkRephase(leg, o.Shell.PsiDeg);
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(turned, t.Mu, out var tOrbit));
                Vector3d chainStart = rT + tOrbit.GetPositionAtUT(plan.RecordedArrivalUT).xzy;
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(r1.xzy, o.Shell.V1.xzy, SunMu, dep, out var conic));
                if (o.Shell.Folded)
                {
                    // The first arc ends where the second starts.
                    Assert.True((conic.GetPositionAtUT(o.Shell.FoldUT).xzy - o.Shell.HingePos).magnitude < 1.0e4);
                    Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                        o.Shell.HingePos.xzy, o.Shell.HingeVelOut.xzy, SunMu, o.Shell.FoldUT, out conic));
                }
                o.Conic = conic;
                o.ArrivalGapMeters = (conic.GetPositionAtUT(arr).xzy - chainStart).magnitude;
            }
            return o;
        }

        // ------------------------------------------------------------------ the census on the loop clock

        internal struct CensusReading
        {
            internal double LiveUT, LoopUT, Shift, SeamUT, DestinationSeamUT;
            internal SeamEndpointOracleResult Result;
        }

        internal struct SeamEndpointOracleResult
        {
            internal double Ratio;
            internal bool OutsideSoi;
        }

        /// <summary>
        /// The seam-endpoint census (MapRenderProbe.ComputeSeamEndpointGeometry) on a turned
        /// window, read at live <paramref name="liveUT"/> on the unit's own loop clock: the shift
        /// the ghost's conic is baked with this frame, the seam on that conic's clock
        /// (ResolveSeamUTOnRenderedClock, baked), the live instant the clock reaches the seam
        /// (ResolveDestinationSeamUT), the conic's end there against the target there, through
        /// the product's oracle. The conic stands in for the drawn re-aimed leg: the resolver
        /// shifts it into recorded time by RecordedDepartureUT - departureUT and the director bakes
        /// the loop shift on top, so on its own clock it sits at departureUT + (t - shift - recDep).
        /// Null when the clock does not put the ghost on the heliocentric leg at
        /// <paramref name="liveUT"/>.
        /// </summary>
        internal static CensusReading? ReadCensus(LoadedUnit u, WindowOutcome o, Planet target, double liveUT)
        {
            if (!GhostPlaybackLogic.TryComputeUnitLoopUT(u.Unit, liveUT, out double loopUT, out _))
                return null;
            Recording member = u.Committed[u.TransferMemberIndex];
            int covering = MapRenderProbe.FindCoveringOrbitSegmentIndex(member.OrbitSegments, loopUT);
            if (covering < 0 || member.OrbitSegments[covering].bodyName != u.Plan.CommonAncestor)
                return null;
            int next = MapRenderProbe.FindCrossBodySuccessorIndex(
                member.OrbitSegments, covering, u.Plan.CommonAncestor);
            if (next < 0 || member.OrbitSegments[next].bodyName != u.Plan.TargetBody)
                return null;
            double recordedSeamUT = member.OrbitSegments[next].startUT;
            if (recordedSeamUT < loopUT)
                return null;
            double shift = liveUT - loopUT;
            double coveringEpoch = member.OrbitSegments[covering].epoch;
            double seamUT = MapRenderProbe.ResolveSeamUTOnRenderedClock(
                coveringEpoch + shift, coveringEpoch, shift, recordedSeamUT, out string convention);
            Assert.Equal(MapRenderProbe.SeamClockBaked, convention);
            double destinationSeamUT = MapRenderProbe.ResolveDestinationSeamUT(
                u.Unit, liveUT, shift, recordedSeamUT, seamUT);
            double conicUT = o.DepartureUT + (seamUT - shift - u.Plan.RecordedDepartureUT);
            Vector3d arcEnd = o.Conic.GetPositionAtUT(conicUT).xzy; // Sun-relative, the Sun does not move
            double dist = (arcEnd - target.Pos(destinationSeamUT)).magnitude;
            var result = Parsek.MapRender.SeamEndpointOracle.Evaluate(
                dist, target.Soi, Parsek.MapRender.SeamEndpointOracle.DefaultRatioTolerance);
            return new CensusReading
            {
                LiveUT = liveUT, LoopUT = loopUT, Shift = shift, SeamUT = seamUT,
                DestinationSeamUT = destinationSeamUT,
                Result = new SeamEndpointOracleResult { Ratio = result.Ratio, OutsideSoi = result.OutsideSoi },
            };
        }

        // Live instants of window w the census is read at: across the launch hold's SOI-exit repay
        // (the ship waits beside the launch planet there, so these read nothing; V10 jumped to D - 900),
        // at the departure and mid-transfer.
        private static readonly double[] CensusOffsetsBeforeDeparture = { 30000.0, 15000.0, 5000.0, 900.8, 300.0, 1.0, 0.0 };

        private static List<CensusReading> ReadWindowCensus(LoadedUnit u, WindowOutcome o, Planet target)
        {
            var list = new List<CensusReading>();
            foreach (double before in CensusOffsetsBeforeDeparture)
            {
                CensusReading? r = ReadCensus(u, o, target, o.DepartureUT - before);
                if (r.HasValue) list.Add(r.Value);
            }
            CensusReading? mid = ReadCensus(u, o, target, o.DepartureUT + (o.ArrivalUT - o.DepartureUT) * 0.5);
            if (mid.HasValue) list.Add(mid.Value);
            return list;
        }

        // V10 (2026-12-19, PR #3315): Dres window 0 turned, and the census raised
        // seam-endpoint-outside-soi ratio=1.0157 at a probe frame taken 900.8 s into the launch
        // hold's SOI-exit repay, reading Dres at the seam on THAT frame's loop shift although the
        // ghost reaches the seam 900.8 s later. The turned arc ends at 0.909 of Dres's SOI, where
        // the census must read it.
        [Fact]
        public void Dres_V10Window0_CensusReadsTheTargetWhenTheLoopClockReachesTheSeam()
        {
            LoadedUnit u = BuildUnit("dres-orbit-recorded");
            Assert.True(u.Unit.LaunchHoldEngaged, "the Dres unit flies the launch hold");
            Planet k = Body(u.Plan.LaunchBody), t = Body(u.Plan.TargetBody);
            double d0 = u.Schedule.DepartureUTForWindow(0);
            WindowOutcome o = SolveWindow(u.Plan, k, t, 0, d0, u.Schedule.TofSeconds);
            Assert.Null(o.Reason);

            // Since 2026-12-23 the ship waits the repay out beside Kerbin (todo REAIM-UNTURNED-WAIT-LEAVES-PLANET),
            // so the frame that read wrong is on Kerbin's leg and there is no Sun leg to read.
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(u.Unit, d0 - 900.8, out double waiting, out _));
            Assert.InRange(waiting, u.Plan.RecordedDepartureUT - 120.0, u.Plan.RecordedDepartureUT - 1e-3);
            Assert.Null(ReadCensus(u, o, t, d0 - 900.8));

            CensusReading? left = ReadCensus(u, o, t, d0 + 1.0);
            Assert.True(left.HasValue);
            Assert.Equal(u.Plan.RecordedDepartureUT + 1.0, left.Value.LoopUT, 3);
            Assert.False(left.Value.Result.OutsideSoi,
                "census ratio " + left.Value.Result.Ratio.ToString("F4", IC) + " just after the departure");
            Assert.True(left.Value.Result.Ratio < 1.0, "the turned arc ends inside the SOI, at the recorded entry radius");
            Assert.Equal(d0 + u.Schedule.TofSeconds, left.Value.DestinationSeamUT, 2);
        }

        private List<WindowOutcome> RunFixture(string fixture, out ReaimMissionPlan plan)
        {
            return RunFixture(fixture, out plan, out _);
        }

        private List<WindowOutcome> RunFixture(string fixture, out ReaimMissionPlan plan, out LoadedUnit unit)
        {
            LoadedUnit u = BuildUnit(fixture);
            unit = u;
            plan = u.Plan;
            Planet k = Body(plan.LaunchBody), t = Body(plan.TargetBody);
            var list = new List<WindowOutcome>();
            for (long w = 0; w <= Windows; w++)
            {
                double dep = u.Schedule.DepartureUTForWindow(w);
                list.Add(SolveWindow(plan, k, t, w, dep, u.Schedule.TofSeconds));
            }
            var sb = new StringBuilder();
            sb.AppendLine(fixture + " eligible=" + plan.OrbitArrivalTurnEligible + " decline=" + (plan.OrbitArrivalTurnDecline ?? "-"));
            foreach (WindowOutcome o in list)
                sb.AppendLine("  w" + o.Window.ToString("D2", IC) + " " + (o.Reason ?? "shell")
                    + " dep=" + o.DepartureUT.ToString("R", IC) + " arr=" + o.ArrivalUT.ToString("R", IC)
                    + " centreTilt=" + o.CentreTilt + " shellTilt=" + o.Shell.Tilt
                    + " psi=" + o.Shell.PsiDeg.ToString("F2", IC) + " step=" + o.Shell.LastStepDeg.ToString("G3", IC)
                    + " gap=" + o.ArrivalGapMeters.ToString("F3", IC) + " lat=" + o.Shell.CentreVinfLatitudeDeg.ToString("F1", IC)
                    + " inbound=" + o.Shell.InboundDot.ToString("F3", IC) + " minR=" + o.Shell.MinEntryRadiusRatio.ToString("F4", IC)
                    + " repin=" + o.Shell.RepinPlaneAngleDeg.ToString("F3", IC) + " " + o.Shell.Detail);
            output.WriteLine(sb.ToString());
            return list;
        }

        // The census the render probe runs on a turned window, on the unit's own loop clock: every
        // reading puts the target where the solve put it (departure + tof, the instant the clock
        // reaches the seam, holds included) and finds the arc's end inside the SOI. The shell
        // solve's own gates (gap, inbound, entry radius) are judged at one absolute instant and
        // cannot see the loop clock, which is how V10's repay-hold reading got past them.
        private static void AssertCensusOnTheLoopClock(string fixture, LoadedUnit unit, WindowOutcome o, Planet target)
        {
            List<CensusReading> readings = ReadWindowCensus(unit, o, target);
            Assert.NotEmpty(readings);
            foreach (CensusReading r in readings)
            {
                string at = fixture + " w" + o.Window + " live=" + r.LiveUT.ToString("R", IC)
                    + " shift=" + r.Shift.ToString("R", IC);
                Assert.True(Math.Abs(r.DestinationSeamUT - o.ArrivalUT) < 1.0,
                    at + ": the census reads the target at " + r.DestinationSeamUT.ToString("R", IC)
                    + ", the solve put it there at " + o.ArrivalUT.ToString("R", IC));
                Assert.False(r.Result.OutsideSoi, at + ": census ratio " + r.Result.Ratio.ToString("F4", IC));
            }
        }

        // A stage dropped at the target: an IsDebris recording parented to the transfer member, holding a
        // Duna orbit after the arrival, is not a member (MissionStructure leaves debris out) but replays on
        // the member's loop clock, so its orbit has to turn with the ship's.
        [Fact]
        public void DebrisDroppedAtTarget_TurnsWithTheShip()
        {
            LoadedUnit baseline = BuildUnit("duna-direct-recorded");
            Assert.True(baseline.Plan.OrbitArrivalTurnEligible, "baseline decline=" + baseline.Plan.OrbitArrivalTurnDecline);
            Recording tm = baseline.Committed[baseline.TransferMemberIndex];
            int tmIndex = baseline.TransferMemberIndex;
            double arr = baseline.Plan.RecordedArrivalUT;

            LoadedUnit withDebris = BuildUnit("duna-direct-recorded", committed =>
            {
                Recording parent = committed[tmIndex];
                var stage = new Recording
                {
                    RecordingId = "stage-at-duna",
                    VesselName = parent.VesselName + " Debris",
                    TreeId = parent.TreeId,
                    IsDebris = true,
                    ParentAnchorRecordingId = parent.RecordingId,
                    LoopSyncParentIdx = tmIndex,
                    TerminalStateValue = TerminalState.Orbiting,
                    TerminalOrbitBody = "Duna",
                };
                stage.OrbitSegments.Add(new OrbitSegment
                {
                    bodyName = "Duna", startUT = arr + 60.0, endUT = arr + 3600.0, epoch = arr + 60.0,
                    semiMajorAxis = 1.0e6, eccentricity = 0.1, inclination = 5.0,
                    longitudeOfAscendingNode = 30.0, argumentOfPeriapsis = 45.0, meanAnomalyAtEpoch = 0.5,
                });
                committed.Add(stage);
            });
            Assert.Equal(tm.RecordingId, withDebris.Committed[withDebris.TransferMemberIndex].RecordingId);
            Assert.True(withDebris.Plan.OrbitArrivalTurnEligible, withDebris.Plan.OrbitArrivalTurnDecline);
            Assert.Equal(new[] { "stage-at-duna" }, withDebris.Plan.LaterPieces.TurnedIds);
            Assert.True(withDebris.Plan.LaterPieces.SwitchOn);

            // The same stage dropped before the arrival (all its data ends earlier) does not count.
            LoadedUnit early = BuildUnit("duna-direct-recorded", committed =>
            {
                Recording parent = committed[tmIndex];
                var stage = new Recording
                {
                    RecordingId = "stage-early", TreeId = parent.TreeId, IsDebris = true,
                    ParentAnchorRecordingId = parent.RecordingId, LoopSyncParentIdx = tmIndex,
                };
                stage.OrbitSegments.Add(new OrbitSegment
                {
                    bodyName = "Sun", startUT = arr - 7200.0, endUT = arr - 3600.0, epoch = arr - 7200.0,
                    semiMajorAxis = 2.0e10, eccentricity = 0.1, inclination = 1.0,
                });
                committed.Add(stage);
            });
            Assert.True(early.Plan.OrbitArrivalTurnEligible, "early decline=" + early.Plan.OrbitArrivalTurnDecline);
        }

        // Measured fallbacks per fixture over windows 1..20 (see the todo entry for the reasons).
        [Theory]
        [InlineData("duna-direct-recorded", 0)]
        [InlineData("moho-orbit-recorded", 7)]
        [InlineData("eeloo-orbit-recorded", 0)]
        [InlineData("jool-orbit-recorded", 7)]
        [InlineData("dres-orbit-recorded", 0)]
        [InlineData("eve-orbit-recorded", 16)]
        public void FixtureWindows_TurnWithClosedGapOrNameTheirReason(string fixture, int expectedFallbacks)
        {
            List<WindowOutcome> windows = RunFixture(fixture, out ReaimMissionPlan plan, out LoadedUnit unit);
            Planet target = Body(plan.TargetBody);
            Assert.True(plan.OrbitArrivalTurnEligible,
                fixture + ": the builder must stamp the orbit-arrival turn eligible, decline=" + plan.OrbitArrivalTurnDecline);
            Assert.Equal(Windows, windows.Count(x => x.Window >= 1));
            int fallbacks = 0;
            foreach (WindowOutcome o in windows.Where(x => x.Window >= 1))
            {
                if (o.Reason != null)
                {
                    fallbacks++;
                    continue;
                }
                Assert.True(o.ArrivalGapMeters < 1.0, fixture + " w" + o.Window + " gap " + o.ArrivalGapMeters);
                Assert.True(o.Shell.InboundDot < 0.0, fixture + " w" + o.Window + " not inbound");
                Assert.True(o.Shell.MinEntryRadiusRatio >= 1.0 - OrbitArrivalTurn.InsideRadiusMargin,
                    fixture + " w" + o.Window + " inside the entry radius");
                AssertCensusOnTheLoopClock(fixture, unit, o, target);
            }
            Assert.Equal(expectedFallbacks, fallbacks);
        }
    }
}
