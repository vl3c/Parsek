using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    // The pure rules of the orbit-arrival turn (todo REAIM-SOI-EDGE-ARRIVAL-JUMP): the structural
    // eligibility scan (one cell per reason, in its fixed order), the fixed-pass shell solve and its
    // gates, the pole rotation's sign against the LAN advance the assembler applies, the live
    // endpoint accept, the terminal LAN turn, the assembler's predicted-tail flag and the adapter's
    // turned terminal LAN.
    public class OrbitArrivalTurnTests
    {
        private const double SunMu = 1.1723328e18;
        private const double KerbinR = 13_599_840_256.0;
        private const double DunaR = 20_726_155_264.0;
        private const double DunaSoi = 47_921_949.0;

        // ------------------------------------------------------------ eligibility

        private static OrbitSegment Seg(string body, double start, double end, bool predicted = false)
        {
            return new OrbitSegment
            {
                bodyName = body, startUT = start, endUT = end, epoch = start,
                semiMajorAxis = 1.0e7, eccentricity = 0.1, inclination = 5.0,
                longitudeOfAscendingNode = 30.0, argumentOfPeriapsis = 45.0, meanAnomalyAtEpoch = 0.5,
                isPredicted = predicted,
            };
        }

        // A Kerbin -> Sun -> Duna orbit arrival: arrival at 1000, ends in orbit about Duna.
        private static Recording TransferMember()
        {
            var rec = new Recording { RecordingId = "tm", VesselName = "Transfer" };
            rec.OrbitSegments.Add(Seg("Kerbin", 0, 100));
            rec.OrbitSegments.Add(Seg("Sun", 100, 1000));
            rec.OrbitSegments.Add(Seg("Duna", 1000, 2000));
            rec.OrbitSegments.Add(Seg("Duna", 2000, 9000, predicted: true));
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.TerminalOrbitBody = "Duna";
            return rec;
        }

        private static string Parent(string body)
        {
            switch (body)
            {
                case "Ike": return "Duna";
                case "Duna": return "Sun";
                case "Kerbin": return "Sun";
                case "Mun": return "Kerbin";
                default: return null;
            }
        }

        private static OrbitArrivalTurn.EligibilityInputs Inputs(Recording tm, params Recording[] others)
        {
            var members = new List<Recording> { tm };
            members.AddRange(others);
            return new OrbitArrivalTurn.EligibilityInputs
            {
                TargetBody = "Duna",
                CommonAncestor = "Sun",
                RecordedArrivalUT = 1000.0,
                TransferMember = tm,
                Members = members,
                ReferenceBodyOf = Parent,
            };
        }

        [Fact]
        public void Eligibility_OrbitOnlyArrival_IsEligible()
        {
            Assert.Null(OrbitArrivalTurn.DecideEligibility(Inputs(TransferMember())));
        }

        [Fact]
        public void Eligibility_UnterminatedTransferMember_IsEligible()
        {
            Recording tm = TransferMember();
            tm.TerminalStateValue = null;
            Assert.Null(OrbitArrivalTurn.DecideEligibility(Inputs(tm)));
        }

        [Fact]
        public void Eligibility_EachReason_InItsFixedOrder()
        {
            var i = Inputs(TransferMember());
            i.TransferMember = null;
            Assert.Equal(OrbitArrivalTurn.ReasonNoTransferMember, OrbitArrivalTurn.DecideEligibility(i));

            i = Inputs(TransferMember());
            i.CommonAncestor = "Kerbin";
            i.DepartedFromHeliocentricPark = true; // a later reason must not win
            Assert.Equal(OrbitArrivalTurn.ReasonNotHeliocentric, OrbitArrivalTurn.DecideEligibility(i));

            i = Inputs(TransferMember());
            i.DepartedFromHeliocentricPark = true;
            i.LandingEngaged = true; // a later reason must not win
            Assert.Equal(OrbitArrivalTurn.ReasonSolarPark, OrbitArrivalTurn.DecideEligibility(i));

            i = Inputs(TransferMember());
            i.LandingEngaged = true;
            Assert.Equal(OrbitArrivalTurn.ReasonLanding, OrbitArrivalTurn.DecideEligibility(i));
            i = Inputs(TransferMember());
            i.HasLandingRotation = true;
            Assert.Equal(OrbitArrivalTurn.ReasonLanding, OrbitArrivalTurn.DecideEligibility(i));
            Recording landed = TransferMember();
            landed.TerminalStateValue = TerminalState.Landed;
            Assert.Equal(OrbitArrivalTurn.ReasonLanding, OrbitArrivalTurn.DecideEligibility(Inputs(landed)));

            i = Inputs(TransferMember());
            i.HasStation = true;
            i.ConstrainedMoonCount = 1;
            Assert.Equal(OrbitArrivalTurn.ReasonStation, OrbitArrivalTurn.DecideEligibility(i));

            i = Inputs(TransferMember());
            i.ConstrainedMoonCount = 1;
            Assert.Equal(OrbitArrivalTurn.ReasonMoon, OrbitArrivalTurn.DecideEligibility(i));

            i = Inputs(TransferMember());
            i.DropMode = true;
            Assert.Equal(OrbitArrivalTurn.ReasonDropMode, OrbitArrivalTurn.DecideEligibility(i));

            Recording anchored = new Recording { RecordingId = "other", LoopAnchorVesselId = 77u };
            Assert.Equal(OrbitArrivalTurn.ReasonLoopAnchor,
                OrbitArrivalTurn.DecideEligibility(Inputs(TransferMember(), anchored)));

            Recording destroyed = TransferMember();
            destroyed.TerminalStateValue = TerminalState.Destroyed;
            Assert.Equal(OrbitArrivalTurn.ReasonNotInOrbit, OrbitArrivalTurn.DecideEligibility(Inputs(destroyed)));
        }

        [Fact]
        public void Eligibility_LeavesTarget_TerminalBodySegmentOrPoint()
        {
            Recording a = TransferMember();
            a.TerminalOrbitBody = "Ike";
            Assert.Equal(OrbitArrivalTurn.ReasonLeavesTarget, OrbitArrivalTurn.DecideEligibility(Inputs(a)));

            Recording b = TransferMember();
            b.OrbitSegments.Add(Seg("Ike", 9000, 9500, predicted: true)); // predicted counts too
            Assert.Equal(OrbitArrivalTurn.ReasonLeavesTarget, OrbitArrivalTurn.DecideEligibility(Inputs(b)));

            Recording c = TransferMember();
            c.Points.Add(new TrajectoryPoint { ut = 1500, bodyName = "Sun" });
            Assert.Equal(OrbitArrivalTurn.ReasonLeavesTarget, OrbitArrivalTurn.DecideEligibility(Inputs(c)));

            // A point at the arrival itself (within 1 s) on the Sun is the crossing, not a leave.
            Recording d = TransferMember();
            d.Points.Add(new TrajectoryPoint { ut = 1000.5, bodyName = "Sun" });
            Assert.Null(OrbitArrivalTurn.DecideEligibility(Inputs(d)));
        }

        [Fact]
        public void Eligibility_AtmosphereSurfaceApproachAndRelativeSections()
        {
            foreach (SegmentEnvironment env in new[]
            {
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceMobile,
                SegmentEnvironment.SurfaceStationary, SegmentEnvironment.Approach,
            })
            {
                Recording tm = TransferMember();
                tm.TrackSections.Add(new TrackSection { environment = env, startUT = 1200, endUT = 1300 });
                Assert.Equal(OrbitArrivalTurn.ReasonAtmosphereOrSurface,
                    OrbitArrivalTurn.DecideEligibility(Inputs(tm)));
            }

            // The same environment wholly before the arrival does not count.
            Recording early = TransferMember();
            early.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric, startUT = 0, endUT = 50,
            });
            Assert.Null(OrbitArrivalTurn.DecideEligibility(Inputs(early)));

            Recording rel = TransferMember();
            rel.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Relative,
                startUT = 1200, endUT = 1300,
            });
            Assert.Equal(OrbitArrivalTurn.ReasonRelativeSection, OrbitArrivalTurn.DecideEligibility(Inputs(rel)));
        }

        [Fact]
        public void Eligibility_OtherMemberAtTargetOrItsMoon_Declines()
        {
            Recording atDuna = new Recording { RecordingId = "probe" };
            atDuna.OrbitSegments.Add(Seg("Duna", 1100, 1500));
            Assert.Equal(OrbitArrivalTurn.ReasonMemberAtTarget,
                OrbitArrivalTurn.DecideEligibility(Inputs(TransferMember(), atDuna)));

            Recording atIke = new Recording { RecordingId = "ike-probe" };
            atIke.Points.Add(new TrajectoryPoint { ut = 1600, bodyName = "Ike" });
            Assert.Equal(OrbitArrivalTurn.ReasonMemberAtTarget,
                OrbitArrivalTurn.DecideEligibility(Inputs(TransferMember(), atIke)));

            // Kerbin-side debris (a booster that fell back) does not stop the turn.
            Recording debris = new Recording { RecordingId = "debris" };
            debris.OrbitSegments.Add(Seg("Kerbin", 10, 400));
            debris.Points.Add(new TrajectoryPoint { ut = 1500, bodyName = "Kerbin" });
            Assert.Null(OrbitArrivalTurn.DecideEligibility(Inputs(TransferMember(), debris)));

            // A member whose Duna data all ended before the arrival does not count either.
            Recording before = new Recording { RecordingId = "before" };
            before.OrbitSegments.Add(Seg("Duna", 500, 900));
            Assert.Null(OrbitArrivalTurn.DecideEligibility(Inputs(TransferMember(), before)));
        }

        // A moon-to-moon re-aim under a planet (owner ruling: never per-leg Lambert inside moon
        // systems) keeps today's look; so does a plan with no common ancestor.
        [Fact]
        public void Eligibility_TransferNotAboutTheSun_NotHeliocentric()
        {
            Func<string, string> parent = b =>
            {
                switch (b)
                {
                    case "Laythe": case "Tylo": return "Jool";
                    case "Jool": return "Sun";
                    default: return null;
                }
            };
            Recording tm = new Recording { RecordingId = "tm" };
            tm.OrbitSegments.Add(Seg("Laythe", 0, 100));
            tm.OrbitSegments.Add(Seg("Jool", 100, 1000));
            tm.OrbitSegments.Add(Seg("Tylo", 1000, 2000));
            tm.TerminalStateValue = TerminalState.Orbiting;
            tm.TerminalOrbitBody = "Tylo";
            var i = new OrbitArrivalTurn.EligibilityInputs
            {
                TargetBody = "Tylo", CommonAncestor = "Jool", RecordedArrivalUT = 1000.0,
                TransferMember = tm, Members = new List<Recording> { tm }, ReferenceBodyOf = parent,
            };
            Assert.Equal(OrbitArrivalTurn.ReasonNotHeliocentric, OrbitArrivalTurn.DecideEligibility(i));

            i.CommonAncestor = null;
            Assert.Equal(OrbitArrivalTurn.ReasonNotHeliocentric, OrbitArrivalTurn.DecideEligibility(i));

            // The same unit with the Sun as its common ancestor passes this gate.
            Assert.Null(OrbitArrivalTurn.DecideEligibility(Inputs(TransferMember())));
        }

        [Fact]
        public void IsSystemRoot_NoParentOrSelfParent()
        {
            Assert.True(OrbitArrivalTurn.IsSystemRoot("Sun", Parent));
            Assert.True(OrbitArrivalTurn.IsSystemRoot("Sun", b => b == "Sun" ? "Sun" : null));
            Assert.False(OrbitArrivalTurn.IsSystemRoot("Kerbin", Parent));
            Assert.False(OrbitArrivalTurn.IsSystemRoot("Duna", Parent));
            Assert.False(OrbitArrivalTurn.IsSystemRoot("", Parent));
            Assert.False(OrbitArrivalTurn.IsSystemRoot(null, Parent));
            Assert.False(OrbitArrivalTurn.IsSystemRoot("Sun", null));
        }

        // A stage or debris dropped at the target rides its parent's loop clock unturned: the
        // window keeps today's look (owner ruling 2026-12-19). Debris elsewhere, or whose target
        // data ended before the arrival, does not count.
        [Fact]
        public void Eligibility_LoopRiderAtTarget_DebrisAtTarget()
        {
            Recording stage = new Recording { RecordingId = "stage", IsDebris = true };
            stage.OrbitSegments.Add(Seg("Duna", 1050, 1800));
            var i = Inputs(TransferMember());
            i.LoopRiders = new List<Recording> { stage };
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisAtTarget, OrbitArrivalTurn.DecideEligibility(i));

            Recording atIke = new Recording { RecordingId = "ike-debris", IsDebris = true };
            atIke.Points.Add(new TrajectoryPoint { ut = 1600, bodyName = "Ike" });
            i.LoopRiders = new List<Recording> { atIke };
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisAtTarget, OrbitArrivalTurn.DecideEligibility(i));

            Recording terminal = new Recording { RecordingId = "terminal", IsDebris = true,
                TerminalStateValue = TerminalState.Orbiting, TerminalOrbitBody = "Duna" };
            terminal.OrbitSegments.Add(Seg("Sun", 500, 1200));
            i.LoopRiders = new List<Recording> { terminal };
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisAtTarget, OrbitArrivalTurn.DecideEligibility(i));

            Recording booster = new Recording { RecordingId = "booster", IsDebris = true };
            booster.OrbitSegments.Add(Seg("Kerbin", 10, 400));
            Recording before = new Recording { RecordingId = "before", IsDebris = true };
            before.OrbitSegments.Add(Seg("Duna", 500, 900));
            i.LoopRiders = new List<Recording> { booster, before };
            Assert.Null(OrbitArrivalTurn.DecideEligibility(i));

            // A member at the target is named before a rider.
            Recording probe = new Recording { RecordingId = "probe" };
            probe.OrbitSegments.Add(Seg("Duna", 1100, 1500));
            i = Inputs(TransferMember(), probe);
            i.LoopRiders = new List<Recording> { stage };
            Assert.Equal(OrbitArrivalTurn.ReasonMemberAtTarget, OrbitArrivalTurn.DecideEligibility(i));
        }

        // The builder's rider set: debris linked to a member's clock, and the tree's own debris
        // even before the optimizer linked it; never a member, never another tree's recording.
        [Fact]
        public void CollectLoopRiders_LinkedOrTreeDebris_NotMembers()
        {
            var member = new Recording { RecordingId = "m", TreeId = "t1" };
            var linked = new Recording { RecordingId = "linked", TreeId = "t2", LoopSyncParentIdx = 0 };
            var treeDebris = new Recording { RecordingId = "debris", TreeId = "t1", IsDebris = true };
            var otherDebris = new Recording { RecordingId = "other", TreeId = "t9", IsDebris = true };
            var memberDebris = new Recording { RecordingId = "md", TreeId = "t1", IsDebris = true };
            var unrelated = new Recording { RecordingId = "u", TreeId = "t1", LoopSyncParentIdx = 3 };
            // The half a port let go is on no loop's clock, so it holds back no turn of the arrival.
            var undocked = new Recording { RecordingId = "undocked", TreeId = "t1", IsDebris = true, UndockedHalf = true };
            var committed = new List<Recording> { member, linked, treeDebris, otherDebris, memberDebris, unrelated, undocked };
            var tree = new RecordingTree { Id = "t1" };
            foreach (Recording r in new[] { member, treeDebris, memberDebris, unrelated, undocked })
                tree.Recordings[r.RecordingId] = r;
            List<Recording> riders = MissionLoopUnitBuilder.CollectLoopRiders(
                committed, new List<int> { 0, 4 }, tree.WithoutUndockedHalves());
            Assert.Equal(new[] { "linked", "debris" }, riders.ConvertAll(r => r.RecordingId).ToArray());
        }

        // ------------------------------------------------------------ pure helpers

        [Fact]
        public void FormatAnchor_ShellOrCentreWithReason()
        {
            Assert.Equal("shell", OrbitArrivalTurn.FormatAnchor(null));
            Assert.Equal("centre(vinf-latitude)", OrbitArrivalTurn.FormatAnchor(OrbitArrivalTurn.ReasonVinfLatitude));
        }

        [Fact]
        public void EndpointWithinTolerance_IsRelativeToTheSoi()
        {
            Assert.True(OrbitArrivalTurn.EndpointWithinTolerance(47_000.0, DunaSoi));
            Assert.False(OrbitArrivalTurn.EndpointWithinTolerance(48_000.0, DunaSoi));
            Assert.False(OrbitArrivalTurn.EndpointWithinTolerance(double.NaN, DunaSoi));
            Assert.False(OrbitArrivalTurn.EndpointWithinTolerance(1.0, 0.0));
        }

        [Fact]
        public void TurnTerminalLan_WrapsAndOnlyTurnsTheTargetBody()
        {
            Assert.Equal(10.0, OrbitArrivalTurn.TurnTerminalLan(350.0, "Duna", "Duna", 20.0), 9);
            Assert.Equal(340.0, OrbitArrivalTurn.TurnTerminalLan(10.0, "Duna", "Duna", -30.0), 9);
            Assert.Equal(350.0, OrbitArrivalTurn.TurnTerminalLan(350.0, "Ike", "Duna", 20.0), 9);
            Assert.Equal(350.0, OrbitArrivalTurn.TurnTerminalLan(350.0, "Duna", "Duna", 0.0), 9);
        }

        [Fact]
        public void Wrap180_MapsIntoHalfOpenRange()
        {
            Assert.Equal(180.0, OrbitArrivalTurn.Wrap180(-180.0), 9);
            Assert.Equal(-170.0, OrbitArrivalTurn.Wrap180(190.0), 9);
            Assert.Equal(10.0, OrbitArrivalTurn.Wrap180(370.0), 9);
        }

        [Fact]
        public void RotateAboutPole_MatchesTheAssemblersLanAdvance()
        {
            // The turn the shell solve aims with (RotateAboutPole on the .xzy state) must be the
            // turn the assembler applies to the chain (a LAN advance): otherwise the drawn chain
            // would start psi away from the conic's end.
            var seg = new OrbitSegment
            {
                bodyName = "Duna", startUT = 0, endUT = 1000, epoch = 0,
                semiMajorAxis = 2.0e7, eccentricity = 0.3, inclination = 25.0,
                longitudeOfAscendingNode = 40.0, argumentOfPeriapsis = 70.0, meanAnomalyAtEpoch = 1.1,
            };
            const double mu = 3.0136321e11;
            foreach (double turn in new[] { 37.0, -112.0 })
            {
                OrbitSegment turned = ReaimSegmentAssembler.RotateLanForParkRephase(seg, turn);
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, mu, out var a));
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(turned, mu, out var b));
                Vector3d expected = OrbitArrivalTurn.RotateAboutPole(a.GetPositionAtUT(400.0).xzy, turn);
                Vector3d actual = b.GetPositionAtUT(400.0).xzy;
                Assert.True((expected - actual).magnitude < 1e-3,
                    "turn " + turn + " gap " + (expected - actual).magnitude);
            }
        }

        [Fact]
        public void TryBearing_ReadsBearingAndLatitude_RefusesPolar()
        {
            Assert.True(OrbitArrivalTurn.TryBearing(new Vector3d(0, 1, 1), out double b, out double lat));
            Assert.Equal(90.0, b, 9);
            Assert.Equal(45.0, lat, 9);
            Assert.False(OrbitArrivalTurn.TryBearing(new Vector3d(0, 5, 0), out _, out _));
            Assert.False(OrbitArrivalTurn.TryBearing(new Vector3d(double.NaN, 0, 1), out _, out _));
        }

        // ------------------------------------------------------------ the shell solve

        private sealed class CountingSolver : ITransferSolver
        {
            internal int Calls;
            internal bool Fail;

            public bool Solve(double mu, Vector3d r1, Vector3d r2, double tof, bool prograde, Vector3d planeNormal,
                out Vector3d v1, out Vector3d v2)
            {
                Calls++;
                if (Fail)
                {
                    v1 = Vector3d.zero;
                    v2 = Vector3d.zero;
                    return false;
                }
                return UvLambert.Solve(mu, r1, r2, tof, prograde, planeNormal, out v1, out v2);
            }
        }

        private static Vector3d Circ(double r, double angDeg)
        {
            double a = angDeg * Math.PI / 180.0;
            return new Vector3d(r * Math.Cos(a), 0.0, r * Math.Sin(a));
        }

        private static Vector3d CircVel(double r, double angDeg)
        {
            double a = angDeg * Math.PI / 180.0;
            double v = Math.Sqrt(SunMu / r);
            return new Vector3d(-v * Math.Sin(a), 0.0, v * Math.Cos(a));
        }

        // A coplanar Kerbin -> Duna window in the .xzy frame (pole +Y, prograde = increasing
        // atan2(z, x)): Kerbin at 0 deg at departure, Duna at 150 deg at arrival, both circular.
        private static OrbitArrivalTurn.ShellInputs CoplanarWindow(CountingSolver solver)
        {
            double tof = 0.85 * Math.PI * Math.Sqrt(Math.Pow((KerbinR + DunaR) / 2.0, 3) / SunMu);
            const double dep = 5_000_000.0;
            double nDuna = Math.Sqrt(SunMu / (DunaR * DunaR * DunaR)) * 180.0 / Math.PI;
            const double arrAng = 150.0;
            return new OrbitArrivalTurn.ShellInputs
            {
                Mu = SunMu,
                R1 = Circ(KerbinR, 0.0),
                LaunchVelocity = CircVel(KerbinR, 0.0),
                DepartureUT = dep,
                TofSeconds = tof,
                Prograde = true,
                TargetPos = Circ(DunaR, arrAng),
                TargetVel = CircVel(DunaR, arrAng),
                LaunchIncDeg = 0.0,
                TargetIncDeg = 0.06,
                // Recorded entry: on the SOI sphere, moving roughly towards the centre.
                EntryPos = new Vector3d(DunaSoi * 0.98, 0.0, DunaSoi * 0.2),
                EntryVel = new Vector3d(-900.0, 0.0, -150.0),
                TargetPositionAtUT = t => Circ(DunaR, arrAng + nDuna * (t - (dep + tof))),
                Solver = solver,
            };
        }

        [Fact]
        public void SolveShell_CoplanarWindow_TurnsWithClosedGap_FixedPasses()
        {
            var solver = new CountingSolver();
            OrbitArrivalTurn.ShellInputs i = CoplanarWindow(solver);
            OrbitArrivalTurn.ShellResult r = OrbitArrivalTurn.SolveShell(i);

            Assert.True(r.Turned, r.Reason + " " + r.Detail);
            Assert.Null(r.Reason);
            Assert.Equal(1 + OrbitArrivalTurn.ShellPasses, solver.Calls); // centre + fixed passes, no more
            // r2 is the target centre plus the recorded entry turned by the psi that built it.
            Vector3d expectedR2 = i.TargetPos + OrbitArrivalTurn.RotateAboutPole(i.EntryPos, r.PsiDeg);
            Assert.True((r.R2 - expectedR2).magnitude < 1e-6);
            Assert.True(Math.Abs((r.R2 - i.TargetPos).magnitude - i.EntryPos.magnitude) < 1e-3);
            Assert.True(r.EndpointGapMeters < 1.0, "gap " + r.EndpointGapMeters);
            Assert.True(r.InboundDot < 0.0);
            Assert.True(r.MinEntryRadiusRatio >= 1.0 - OrbitArrivalTurn.InsideRadiusMargin);
            // psi turns the recorded entry bearing onto the arrival v-infinity bearing (to within
            // the last pass's step).
            Assert.True(OrbitArrivalTurn.TryBearing(
                OrbitArrivalTurn.RotateAboutPole(i.EntryVel, r.PsiDeg), out double turnedBearing, out _));
            Assert.True(OrbitArrivalTurn.TryBearing(r.V2 - i.TargetVel, out double vinfBearing, out _));
            Assert.True(Math.Abs(OrbitArrivalTurn.Wrap180(turnedBearing - vinfBearing)) <= r.LastStepDeg + 1e-9);
            Assert.True(r.LastStepDeg < 1.0, "step " + r.LastStepDeg);
        }

        [Fact]
        public void SolveShell_IsDeterministic()
        {
            OrbitArrivalTurn.ShellResult a = OrbitArrivalTurn.SolveShell(CoplanarWindow(new CountingSolver()));
            OrbitArrivalTurn.ShellResult b = OrbitArrivalTurn.SolveShell(CoplanarWindow(new CountingSolver()));
            Assert.Equal(a.PsiDeg, b.PsiDeg);
            Assert.Equal(a.R2.x, b.R2.x);
            Assert.Equal(a.R2.z, b.R2.z);
            Assert.Equal(a.V1.x, b.V1.x);
            Assert.Equal(a.Detail, b.Detail);
        }

        [Fact]
        public void SolveShell_SolverFailure_DeclinesAfterOneCall()
        {
            var solver = new CountingSolver { Fail = true };
            OrbitArrivalTurn.ShellResult r = OrbitArrivalTurn.SolveShell(CoplanarWindow(solver));
            Assert.False(r.Turned);
            Assert.Equal(OrbitArrivalTurn.ReasonSolver, r.Reason);
            Assert.Equal(1, solver.Calls);
        }

        [Fact]
        public void SolveShell_DegenerateEntry_DeclinesEntryState()
        {
            OrbitArrivalTurn.ShellInputs i = CoplanarWindow(new CountingSolver());
            i.EntryVel = Vector3d.zero;
            Assert.Equal(OrbitArrivalTurn.ReasonEntryState, OrbitArrivalTurn.SolveShell(i).Reason);
        }

        [Fact]
        public void SolveShell_SteepVinf_DeclinesVinfLatitude()
        {
            var solver = new CountingSolver();
            OrbitArrivalTurn.ShellInputs i = CoplanarWindow(solver);
            // A target moving fast along the pole makes the arrival v-infinity near-polar.
            i.TargetVel = new Vector3d(0.0, 1.0e5, 0.0);
            OrbitArrivalTurn.ShellResult r = OrbitArrivalTurn.SolveShell(i);
            Assert.Equal(OrbitArrivalTurn.ReasonVinfLatitude, r.Reason);
            Assert.True(Math.Abs(r.CentreVinfLatitudeDeg) > OrbitArrivalTurn.MaxVinfLatitudeDeg);
            Assert.Equal(1, solver.Calls); // gated on the centre solution, before any shell pass
        }

        [Fact]
        public void SolveShell_OutboundEntry_DeclinesNotInbound()
        {
            OrbitArrivalTurn.ShellInputs i = CoplanarWindow(new CountingSolver());
            i.EntryPos = -1.0 * i.EntryPos; // same velocity, entry point on the far side: moving out
            OrbitArrivalTurn.ShellResult r = OrbitArrivalTurn.SolveShell(i);
            Assert.Equal(OrbitArrivalTurn.ReasonNotInbound, r.Reason);
            Assert.True(r.InboundDot >= 0.0);
        }

        [Fact]
        public void SolveShell_ArcInsideTheEntryRadius_Declines()
        {
            OrbitArrivalTurn.ShellInputs i = CoplanarWindow(new CountingSolver());
            OrbitArrivalTurn.ShellResult first = OrbitArrivalTurn.SolveShell(i);
            Assert.True(first.Turned);
            // A target that sits ON the drawn arc before the seam: the arc passes through its SOI.
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                i.R1.xzy, first.V1.xzy, SunMu, i.DepartureUT, out var conic));
            double arrival = i.DepartureUT + i.TofSeconds;
            Func<double, Vector3d> real = i.TargetPositionAtUT;
            i.TargetPositionAtUT = t => t < arrival - 0.1 * i.TofSeconds ? conic.GetPositionAtUT(t).xzy : real(t);
            OrbitArrivalTurn.ShellResult r = OrbitArrivalTurn.SolveShell(i);
            Assert.Equal(OrbitArrivalTurn.ReasonInsideEntryRadius, r.Reason);
            Assert.True(r.MinEntryRadiusRatio < 1e-3);
        }

        [Fact]
        public void SolveShell_CentreRepinnedWindow_KeepsTheShellConicWithinOneDegree()
        {
            // Coplanar: the shell conic lies in the re-pin plane, so the tilt rule keeps it.
            OrbitArrivalTurn.ShellInputs i = CoplanarWindow(new CountingSolver());
            i.CentreTiltRepinned = true;
            OrbitArrivalTurn.ShellResult r = OrbitArrivalTurn.SolveShell(i);
            Assert.True(r.Turned, r.Reason + " " + r.Detail);
            Assert.True(r.RepinPlaneAngleDeg <= OrbitArrivalTurn.TiltRepinKeepDeg);
        }

        [Fact]
        public void SolveShell_CentreRepinnedWindow_OffPlaneShellConic_KeepsTodaysLook()
        {
            // The target's orbit inclined 6 degrees about the line through 90 deg: the re-pin plane
            // (the target's plane through r1) sits several degrees off the shell conic's plane.
            OrbitArrivalTurn.ShellInputs i = CoplanarWindow(new CountingSolver());
            Vector3d Tilt(Vector3d v)
            {
                double a = 6.0 * Math.PI / 180.0;
                // Rotate about the node line (z axis of the .xzy frame): x stays in plane, y gains.
                return new Vector3d(v.x * Math.Cos(a), v.x * Math.Sin(a), v.z);
            }
            i.TargetPos = Tilt(i.TargetPos);
            i.TargetVel = Tilt(i.TargetVel);
            i.TargetIncDeg = 6.0;
            i.CentreTiltRepinned = true;
            OrbitArrivalTurn.ShellResult kept = OrbitArrivalTurn.SolveShell(i);
            Assert.False(kept.Turned);
            Assert.Equal(OrbitArrivalTurn.ReasonTiltRepin, kept.Reason);
            Assert.True(kept.RepinPlaneAngleDeg > OrbitArrivalTurn.TiltRepinKeepDeg, "angle " + kept.RepinPlaneAngleDeg);

            // The same window not re-pinned by the centre synthesis turns.
            i.CentreTiltRepinned = false;
            Assert.True(OrbitArrivalTurn.SolveShell(i).Turned);
        }

        // ------------------------------------------------------------ the folded leg

        // The coplanar window with the target's orbit inclined 6 degrees about the line through 90
        // deg, so one arc leaves Kerbin's plane at once. repinned = one arc keeps today's look.
        private static OrbitArrivalTurn.ShellInputs InclinedWindow(bool repinned, bool retrograde = false)
        {
            OrbitArrivalTurn.ShellInputs i = CoplanarWindow(new CountingSolver());
            double nDuna = Math.Sqrt(SunMu / (DunaR * DunaR * DunaR)) * 180.0 / Math.PI;
            double arrival = i.DepartureUT + i.TofSeconds, at = retrograde ? -150.0 : 150.0;
            Vector3d Tilt(Vector3d v)
            {
                double a = 6.0 * Math.PI / 180.0;
                return new Vector3d(v.x * Math.Cos(a), v.x * Math.Sin(a), v.z);
            }
            i.Prograde = !retrograde;
            i.TargetPos = Tilt(Circ(DunaR, at));
            i.TargetVel = Tilt(CircVel(DunaR, at));
            i.TargetPositionAtUT = t => Tilt(Circ(DunaR, at + nDuna * (t - arrival)));
            i.TargetIncDeg = 6.0;
            i.ExitVel = new Vector3d(100.0, 0.0, 900.0);
            i.CentreTiltRepinned = repinned;
            i.Fold = TransferFoldPolicy.WhereSmaller;
            return i;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Fold_TurnsAnArrivalOneArcLeavesAtTheCentre(bool retrograde)
        {
            OrbitArrivalTurn.ShellInputs i = InclinedWindow(repinned: true, retrograde: retrograde);
            OrbitArrivalTurn.ShellResult r = OrbitArrivalTurn.SolveShell(i);
            Assert.True(r.Folded, r.PlaneReason);
            Assert.True(r.Turned && r.Reason == null);
            Assert.Equal(OrbitArrivalTurn.PlaneFoldTurnsArrival, r.PlaneReason);
            Assert.True(r.InboundDot < 0.0 && r.EndpointGapMeters < 1.0e3);

            // Both arcs go round the Sun the way the recorded flight did, the first in Kerbin's plane.
            double way = retrograde ? -1.0 : 1.0;
            Vector3d kerbinNormal = Vector3d.Cross(i.R1, i.LaunchVelocity).normalized;
            Vector3d n1 = Vector3d.Cross(i.R1, r.V1).normalized, n2 = Vector3d.Cross(r.HingePos, r.HingeVelOut).normalized;
            Assert.True(way * Vector3d.Dot(n1, kerbinNormal) > 1.0 - 1e-12);
            Assert.True(way * Vector3d.Dot(n2, kerbinNormal) > 0.9);

            // The same window under each choice of the one switch.
            i.Fold = TransferFoldPolicy.WhereArrivalWouldJump;
            Assert.True(OrbitArrivalTurn.SolveShell(i).Folded);
            i.Fold = TransferFoldPolicy.Never;
            OrbitArrivalTurn.ShellResult off = OrbitArrivalTurn.SolveShell(i);
            Assert.False(off.Folded || off.Turned);
            Assert.Equal(OrbitArrivalTurn.ReasonTiltRepin, off.Reason);
            Assert.Equal(OrbitArrivalTurn.PlaneFoldOff, off.PlaneReason);
        }

        [Fact]
        public void Fold_OfATurnedWindow_FollowsTheChosenPolicy()
        {
            OrbitArrivalTurn.ShellInputs i = InclinedWindow(repinned: false);
            OrbitArrivalTurn.ShellResult r = OrbitArrivalTurn.SolveShell(i);
            Assert.True(r.Folded, r.PlaneReason);
            Assert.Equal(OrbitArrivalTurn.PlaneFoldSmaller, r.PlaneReason);
            i.Fold = TransferFoldPolicy.WhereArrivalWouldJump;
            r = OrbitArrivalTurn.SolveShell(i);
            Assert.True(r.Turned && !r.Folded);
            Assert.Equal(OrbitArrivalTurn.PlaneArrivalTurns, r.PlaneReason);
        }

        [Fact]
        public void Fold_WithoutARecordedExit_LeavesTheDepartureCornerOut()
        {
            OrbitArrivalTurn.ShellInputs i = InclinedWindow(repinned: true);
            i.ExitVel = Vector3d.zero;
            OrbitArrivalTurn.ShellResult r = OrbitArrivalTurn.SolveShell(i);
            Assert.True(r.Folded, r.PlaneReason);
            Assert.True(double.IsNaN(r.DepartDeg));
            Assert.False(double.IsNaN(r.ArriveDeg));
        }

        [Fact]
        public void Fold_KeepsOneArc_WithItsReason()
        {
            OrbitArrivalTurn.ShellInputs flat = CoplanarWindow(new CountingSolver());
            flat.Fold = TransferFoldPolicy.WhereSmaller;
            Assert.Equal(OrbitArrivalTurn.PlaneCornersSmall, OrbitArrivalTurn.SolveShell(flat).PlaneReason);

            // A steep recorded entry: no fold of a flat leg has a corner, so it cannot be told from
            // one arc and is not stored as two.
            flat.EntryVel = new Vector3d(-900.0, 600.0, -150.0);
            OrbitArrivalTurn.ShellResult r = OrbitArrivalTurn.SolveShell(flat);
            Assert.True(r.Turned && !r.Folded);
            Assert.Equal(ReaimSegmentAssembler.FoldTooSmall, r.PlaneReason);

            // Moving outward at the entry: the fold fails the same gate one arc fails, and the
            // window keeps the one-arc answer and its reason.
            OrbitArrivalTurn.ShellInputs outward = InclinedWindow(repinned: true);
            outward.EntryPos = -1.0 * outward.EntryPos;
            r = OrbitArrivalTurn.SolveShell(outward);
            Assert.False(r.Turned || r.Folded);
            Assert.Equal(OrbitArrivalTurn.ReasonNotInbound, r.Reason);
            Assert.Equal("fold-not-inbound", r.PlaneReason);

            // No entry state, or no centre solution: nothing to fold.
            OrbitArrivalTurn.ShellInputs blind = InclinedWindow(repinned: true);
            blind.EntryVel = Vector3d.zero;
            Assert.Equal(OrbitArrivalTurn.PlaneNoEntryState, OrbitArrivalTurn.SolveShell(blind).PlaneReason);
            blind = InclinedWindow(repinned: true);
            blind.Solver = new CountingSolver { Fail = true };
            Assert.Equal(OrbitArrivalTurn.PlaneSolver, OrbitArrivalTurn.SolveShell(blind).PlaneReason);
        }

        // catches: a loop from Minmus to a station round Jool whose eleventh launch flew a flat arc to Jool's centre and never
        // came to the station: the one arc was steep, and the best fold too small to be told from it.
        [Fact]
        public void ASteepArc_IsTurned_WhereNoFoldIsLessSteep()
        {
            OrbitArrivalTurn.ShellInputs i = InclinedWindow(repinned: true);
            i.Fold = TransferFoldPolicy.Never;
            OrbitArrivalTurn.ShellResult steep = OrbitArrivalTurn.SolveShell(i);
            Assert.Equal(OrbitArrivalTurn.ReasonTiltRepin, steep.Reason);

            OrbitArrivalTurn.ShellResult r = OrbitArrivalTurn.KeptAsOneArc(steep, ReaimSegmentAssembler.FoldTooSmall);
            Assert.True(r.Turned && !r.Folded && r.Reason == null);
            Assert.Equal(ReaimSegmentAssembler.FoldTooSmall, r.PlaneReason);
            Assert.Equal(steep.PsiDeg, r.PsiDeg);

            // Any other refusal of the fold, or of the arc, stands.
            Assert.False(OrbitArrivalTurn.KeptAsOneArc(steep, OrbitArrivalTurn.PlaneNoFold).Turned);
            i.EntryPos = -1.0 * i.EntryPos;
            r = OrbitArrivalTurn.KeptAsOneArc(OrbitArrivalTurn.SolveShell(i), ReaimSegmentAssembler.FoldTooSmall);
            Assert.False(r.Turned);
            Assert.Equal(OrbitArrivalTurn.ReasonNotInbound, r.Reason);
        }

        [Fact]
        public void Fold_ArcInsideTheEntryRadius_IsJudgedOnTheArcDrawnThen()
        {
            OrbitArrivalTurn.ShellInputs i = InclinedWindow(repinned: true);
            OrbitArrivalTurn.ShellResult r = OrbitArrivalTurn.SolveShell(i);
            Assert.True(r.Folded, r.PlaneReason);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                r.HingePos.xzy, r.HingeVelOut.xzy, SunMu, r.FoldUT, out var second));
            double arrival = i.DepartureUT + i.TofSeconds;
            Func<double, Vector3d> real = i.TargetPositionAtUT;
            i.TargetPositionAtUT = t => t < arrival - 0.1 * i.TofSeconds ? second.GetPositionAtUT(t).xzy : real(t);
            r = OrbitArrivalTurn.SolveShell(i);
            Assert.False(r.Folded);
            Assert.Equal("fold-inside-entry-radius", r.PlaneReason);
        }

        // Two orbits a reader would merge are never this far apart at the fold.
        [Fact]
        public void SmallestStoredCorner_IsWiderThanTheMergeTolerance()
        {
            var a = Seg("Sun", 0, 100);
            var b = a;
            b.inclination += 0.0099; b.longitudeOfAscendingNode += 0.0099; b.argumentOfPeriapsis += 0.0099;
            Assert.Equal(ReaimSegmentAssembler.FoldTooSmall,
                ReaimSegmentAssembler.FoldRefusal(a, b, "Sun", 50.0, 0.0, 100.0));
            Assert.True(3 * 0.01 < OrbitArrivalTurn.MinFoldBendDeg);
        }

        // ------------------------------------------------------------ assembler + adapter

        [Fact]
        public void ReplaceHeliocentricLeg_PredictedTail_TurnedOnlyWithTheFlag()
        {
            var member = new List<OrbitSegment>
            {
                Seg("Kerbin", 0, 100),
                Seg("Sun", 100, 1000),
                Seg("Duna", 1000, 2000),
                Seg("Duna", 2000, 9000, predicted: true),
            };
            var transfer = Seg("Sun", 0, 0);

            List<OrbitSegment> without = ReaimSegmentAssembler.ReplaceHeliocentricLeg(
                member, transfer, "Sun", 100.0, 1000.0, double.NaN, double.NaN,
                targetBody: "Duna", arrivalRestitchRotationDeg: 20.0);
            List<OrbitSegment> with = ReaimSegmentAssembler.ReplaceHeliocentricLeg(
                member, transfer, "Sun", 100.0, 1000.0, double.NaN, double.NaN,
                targetBody: "Duna", arrivalRestitchRotationDeg: 20.0, includePredictedArrivalSegments: true);

            OrbitSegment PredictedOf(List<OrbitSegment> l) => l.Find(s => s.isPredicted);
            Assert.Equal(50.0, without.Find(s => s.bodyName == "Duna" && !s.isPredicted).longitudeOfAscendingNode, 9);
            Assert.Equal(30.0, PredictedOf(without).longitudeOfAscendingNode, 9); // default: untouched
            Assert.Equal(50.0, PredictedOf(with).longitudeOfAscendingNode, 9);    // flag: turned with the chain
            Assert.Equal(30.0, with.Find(s => s.bodyName == "Kerbin").longitudeOfAscendingNode, 9);
        }

        [Fact]
        public void ReaimedTrajectory_TurnsTerminalLanOnlyWhenTurned()
        {
            var rec = new Recording
            {
                RecordingId = "tm", TerminalOrbitBody = "Duna", TerminalOrbitLAN = 350.0,
                TerminalStateValue = TerminalState.Orbiting,
            };
            var segs = new List<OrbitSegment> { Seg("Duna", 1000, 2000) };
            Assert.Equal(350.0, ((IPlaybackTrajectory)new ReaimedTrajectory(rec, segs)).TerminalOrbitLAN, 9);
            Assert.Equal(10.0,
                ((IPlaybackTrajectory)new ReaimedTrajectory(rec, segs, null, 20.0, "Duna")).TerminalOrbitLAN, 9);
            Assert.Equal(350.0,
                ((IPlaybackTrajectory)new ReaimedTrajectory(rec, segs, null, 20.0, "Eve")).TerminalOrbitLAN, 9);
        }
    }
}
