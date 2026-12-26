using System.Collections.Generic;
using System.Globalization;
using Xunit;

namespace Parsek.Tests
{
    // Phase 1 of re-aim: the universal-variable Lambert solver, validated against the canonical
    // textbook case (Curtis "Orbital Mechanics for Engineering Students", Example 5.2) plus round-trip
    // and degeneracy guards. Units are km / km^3 s^-2 / s here (the solver is unit-agnostic so long as
    // inputs are consistent). Each test states the regression it guards.
    public class UvLambertTests
    {
        private const double MuEarthKm = 398600.0; // km^3/s^2

        [Fact]
        public void Solve_CurtisExample5_2_MatchesTextbookVelocities()
        {
            // Curtis Example 5.2 (THE canonical Lambert test): r1=[5000,10000,2100],
            // r2=[-14600,2500,7000] km, tof=3600 s, prograde -> v1=[-5.9925,1.9254,3.2456],
            // v2=[-3.3125,-4.1966,-0.38529] km/s. Guards the core solve against a known answer.
            var r1 = new Vector3d(5000.0, 10000.0, 2100.0);
            var r2 = new Vector3d(-14600.0, 2500.0, 7000.0);
            bool ok = UvLambert.Solve(MuEarthKm, r1, r2, 3600.0, prograde: true,
                out Vector3d v1, out Vector3d v2);

            Assert.True(ok);
            Assert.Equal(-5.9925, v1.x, 2);
            Assert.Equal(1.9254, v1.y, 2);
            Assert.Equal(3.2456, v1.z, 2);
            Assert.Equal(-3.3125, v2.x, 2);
            Assert.Equal(-4.1966, v2.y, 2);
            Assert.Equal(-0.38529, v2.z, 2);

            // The plane-normal overload with planeNormal=Vector3d.zero must fall back to the historical
            // cross.z handedness path, so it returns the SAME Curtis velocities BYTE-FOR-BYTE as the 7-arg
            // forwarder (proves the zero/NaN-normal fallback is identical and no current caller regresses).
            bool okN = UvLambert.Solve(MuEarthKm, r1, r2, 3600.0, prograde: true, Vector3d.zero,
                out Vector3d nv1, out Vector3d nv2);
            Assert.True(okN);
            Assert.Equal(v1.x, nv1.x);
            Assert.Equal(v1.y, nv1.y);
            Assert.Equal(v1.z, nv1.z);
            Assert.Equal(v2.x, nv2.x);
            Assert.Equal(v2.y, nv2.y);
            Assert.Equal(v2.z, nv2.z);
        }

        // Arcs round the Sun between the orbits of Kerbin and Jool.
        // catches: a search that is out of steps before it has settled and passes for solved: up to 4 parts in ten million off
        // in speed, which puts a ship 100 km and more beside the planet it was aimed at.
        [Fact]
        public void Solve_AnswersOnlyWhereItsSearchHasSettled()
        {
            const double MuSun = 1.1723328e18;
            var rng = new System.Random(7);
            double worst = 0.0;
            for (int k = 0; k < 400000; k++)
            {
                double a = 13e9 * System.Math.Pow(8.0, rng.NextDouble()), b = 13e9 * System.Math.Pow(8.0, rng.NextDouble());
                double angle = 2.0 * System.Math.PI * rng.NextDouble(), tilt = 0.2 * (rng.NextDouble() - 0.5);
                var r1 = new Vector3d(a, 0.0, 0.0);
                var r2 = new Vector3d(b * System.Math.Cos(angle) * System.Math.Cos(tilt), b * System.Math.Sin(angle) * System.Math.Cos(tilt), b * System.Math.Sin(tilt));
                double half = System.Math.PI * System.Math.Sqrt(System.Math.Pow((a + b) / 2.0, 3) / MuSun);
                double tof = half * (0.15 + 2.2 * rng.NextDouble());
                if (!UvLambert.SolveFast(MuSun, r1, r2, tof, true, Vector3d.forward, out Vector3d fast, out _))
                    continue;
                Assert.True(UvLambert.Solve(MuSun, r1, r2, tof, true, Vector3d.forward, out Vector3d v, out _), "arc " + k + " has no answer");
                worst = System.Math.Max(worst, (fast - v).magnitude / fast.magnitude);
            }
            Assert.True(worst < 1e-8, "off by " + worst.ToString("E2", CultureInfo.InvariantCulture));
        }

        // Random arcs of every angle and both ways round, from far faster than an escape to almost a whole turn.
        // catches: SolveFast on another conic than Solve, or without an answer where that has one.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SolveFast_FindsTheConicSolveFinds(bool withNormal)
        {
            var rng = new System.Random(7);
            int solved = 0;
            for (int k = 0; k < 20000; k++)
            {
                double angle = 2.0 * System.Math.PI * rng.NextDouble(), size = System.Math.Pow(10.0, 1.6 * rng.NextDouble() - 0.8);
                var r1 = new Vector3d(10000.0, 0.0, 0.0);
                var r2 = new Vector3d(System.Math.Cos(angle), System.Math.Sin(angle), 0.4 * rng.NextDouble() - 0.2) * (10000.0 * size);
                double tof = System.Math.Sqrt(1e12 * System.Math.Pow(1.0 + size, 3.0) / MuEarthKm) * System.Math.Pow(10.0, 2.5 * rng.NextDouble() - 1.5);
                Vector3d normal = withNormal ? new Vector3d(0.05, -0.03, 1.0) : Vector3d.zero;
                if (!UvLambert.Solve(MuEarthKm, r1, r2, tof, k % 4 != 0, normal, out Vector3d v1, out Vector3d v2))
                    continue;
                solved++;
                Assert.True(UvLambert.SolveFast(MuEarthKm, r1, r2, tof, k % 4 != 0, normal, out Vector3d f1, out Vector3d f2), "arc " + k + " has no fast answer");
                double off = System.Math.Max((f1 - v1).magnitude / v1.magnitude, (f2 - v2).magnitude / v2.magnitude);
                Assert.True(off < 1e-8, "arc " + k + " is off by " + off.ToString("E2", CultureInfo.InvariantCulture));
            }
            Assert.True(solved > 15000, "solved " + solved);
        }

        // Two orbits round the Sun in one plane, joined where that costs least: almost half a lap apart.
        // catches: an arc that ends kilometres beside where it was aimed.
        [Theory]
        [InlineData(1e-2)]
        [InlineData(1e-3)]
        [InlineData(-1e-4)]
        [InlineData(1e-5)]
        public void SolveFast_NearHalfALap_EndsWhereItWasAimed(double shortOfHalf)
        {
            const double MuSun = 1.1723328e18;
            var r1 = new Vector3d(16.2616e9, 0.0, 0.0);
            Vector3d r2 = new Vector3d(System.Math.Cos(System.Math.PI - shortOfHalf), System.Math.Sin(System.Math.PI - shortOfHalf), 0.0) * 11.2616e9;
            double tof = System.Math.PI * System.Math.Sqrt(System.Math.Pow(13.7616e9, 3.0) / MuSun);
            Assert.True(UvLambert.SolveFast(MuSun, r1, r2, tof, true, Vector3d.forward, out Vector3d v1, out _));
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(r1, v1, MuSun, 0.0, out BallisticExtrapolator.TwoBodyOrbit orbit));
            orbit.GetStateAtUT(tof, out Vector3d end, out _);
            Assert.True((end - r2).magnitude < 20.0, "misses by " + (end - r2).magnitude.ToString("F1", CultureInfo.InvariantCulture) + " m");
        }

        // catches: a fast solve that answers where there is no arc.
        [Fact]
        public void SolveFast_OfNoArc_ReturnsFalse()
        {
            var r = new Vector3d(7000.0, 0.0, 0.0);
            var other = new Vector3d(0.0, 8000.0, 1000.0);
            Assert.False(UvLambert.SolveFast(MuEarthKm, r, 2.0 * r, 2000.0, true, Vector3d.zero, out _, out _));
            Assert.False(UvLambert.SolveFast(MuEarthKm, r, other, 0.0, true, Vector3d.zero, out _, out _));
            Assert.False(UvLambert.SolveFast(MuEarthKm, r, other, double.NaN, true, Vector3d.zero, out _, out _));
            Assert.False(UvLambert.SolveFast(MuEarthKm, Vector3d.zero, other, 2000.0, true, Vector3d.zero, out _, out _));
        }

        [Fact]
        public void Solve_SolvedVelocity_PropagatesBackToTarget()
        {
            // Round-trip: integrate r1 + v1 forward by tof under two-body gravity (RK4) and confirm it
            // lands on r2. Guards that the solved departure velocity actually reaches the target.
            var r1 = new Vector3d(7000.0, 0.0, 0.0);
            var r2 = new Vector3d(0.0, 8000.0, 1000.0);
            double tof = 2000.0;
            bool ok = UvLambert.Solve(MuEarthKm, r1, r2, tof, prograde: true,
                out Vector3d v1, out _);
            Assert.True(ok);

            Vector3d endPos = PropagateTwoBody(r1, v1, MuEarthKm, tof);
            double missKm = (endPos - r2).magnitude;
            Assert.True(missKm < 1.0, $"propagated miss {missKm} km should be < 1 km");
        }

        [Fact]
        public void Solve_PrModeVsRetrograde_DifferConsistently()
        {
            // Prograde and retrograde are distinct valid solutions; both should solve and differ.
            var r1 = new Vector3d(7000.0, 0.0, 0.0);
            var r2 = new Vector3d(0.0, 7000.0, 0.0);
            bool p = UvLambert.Solve(MuEarthKm, r1, r2, 1800.0, true, out Vector3d vp, out _);
            bool r = UvLambert.Solve(MuEarthKm, r1, r2, 1800.0, false, out Vector3d vr, out _);
            Assert.True(p);
            Assert.True(r);
            Assert.True((vp - vr).magnitude > 0.1);

            // Same via the plane-normal overload (normal = +z, the natural reference for this xy-plane
            // geometry): prograde and retrograde must both solve, differ, and each round-trip onto r2.
            var normal = new Vector3d(0.0, 0.0, 1.0);
            bool pn = UvLambert.Solve(MuEarthKm, r1, r2, 1800.0, true, normal, out Vector3d vpn, out _);
            bool rn = UvLambert.Solve(MuEarthKm, r1, r2, 1800.0, false, normal, out Vector3d vrn, out _);
            Assert.True(pn);
            Assert.True(rn);
            Assert.True((vpn - vrn).magnitude > 0.1);
            Assert.True((PropagateTwoBody(r1, vpn, MuEarthKm, 1800.0) - r2).magnitude < 0.01 * r2.magnitude);
            Assert.True((PropagateTwoBody(r1, vrn, MuEarthKm, 1800.0) - r2).magnitude < 0.01 * r2.magnitude);
        }

        [Fact]
        public void Solve_OffPhaseAndLongTransfers_NeverReturnSilentGarbage()
        {
            // Guards review C-1: the solver must FAIL CLOSED on non-convergence, never return true with
            // a conic that does not actually reach the target. Sweep many transfer geometries -
            // including >180-degree (long-way, A<0) and long time-of-flight, the cases where Newton +
            // the y<0 z-bump diverge - and assert the CONTRACT: every success round-trips onto r2.
            // (Before the fix these returned a plausible bound ellipse that missed r2 by hundreds of
            // percent.) Earth->Mars-scale heliocentric geometry.
            const double muSun = 1.327e20;
            var r1 = new Vector3d(1.496e11, 0.0, 0.0);
            int checkedSuccesses = 0;
            double[] anglesDeg = { 30, 75, 120, 170, 190, 230, 260, 290, 330 };
            double[] tofDays = { 90, 150, 220, 300, 400, 600 };
            foreach (double aDeg in anglesDeg)
            {
                double a = aDeg * System.Math.PI / 180.0;
                var r2 = new Vector3d(2.279e11 * System.Math.Cos(a), 2.279e11 * System.Math.Sin(a), 0.0);
                foreach (double d in tofDays)
                {
                    double tof = d * 86400.0;
                    if (!UvLambert.Solve(muSun, r1, r2, tof, prograde: true, out Vector3d v1, out _))
                        continue; // fail-closed cases are fine (the scheduler skips them)
                    // If it claims success, the solved departure velocity MUST reach r2.
                    Vector3d end = PropagateTwoBody(r1, v1, muSun, tof);
                    double miss = (end - r2).magnitude;
                    Assert.True(miss < 0.01 * r2.magnitude,
                        $"angle={aDeg}deg tof={d}d: success must reach r2, miss={miss:E2} of {r2.magnitude:E2}");
                    checkedSuccesses++;

                    // The plane-normal overload must hold the SAME fail-closed-correctness contract: with
                    // the ecliptic normal (+z, the plane these heliocentric endpoints lie in) supplied as
                    // the handedness axis, every claimed success still round-trips onto r2 within 1%.
                    if (UvLambert.Solve(muSun, r1, r2, tof, prograde: true, new Vector3d(0.0, 0.0, 1.0),
                            out Vector3d v1n, out _))
                    {
                        double missN = (PropagateTwoBody(r1, v1n, muSun, tof) - r2).magnitude;
                        Assert.True(missN < 0.01 * r2.magnitude,
                            $"angle={aDeg}deg tof={d}d (plane-normal): success must reach r2, miss={missN:E2} of {r2.magnitude:E2}");
                    }
                }
            }
            // Sanity: at least the near-Hohmann geometries solved (so the test actually exercised the
            // success path, not just trivially passing because everything returned false).
            Assert.True(checkedSuccesses > 0, "expected at least one valid transfer in the sweep");
        }

        [Fact]
        public void Solve_CollinearEndpoints_ReturnsFalse()
        {
            // ~180-degree transfer (r2 antiparallel to r1): plane undefined -> bail (caller skips).
            var r1 = new Vector3d(7000.0, 0.0, 0.0);
            var r2 = new Vector3d(-8000.0, 0.0, 0.0);
            Assert.False(UvLambert.Solve(MuEarthKm, r1, r2, 3600.0, true, out _, out _));
            // ~0-degree transfer (same direction).
            var r2b = new Vector3d(8000.0, 0.0, 0.0);
            Assert.False(UvLambert.Solve(MuEarthKm, r1, r2b, 3600.0, true, out _, out _));

            // Supplying a plane normal does NOT rescue an EXACTLY collinear pair: the MinSinTransferAngle
            // guard is untouched, so |sin(dnu)| ~ 0 still fails closed regardless of the handedness axis
            // (the normal only resolves the branch sign for NEAR-180 geometries that are not collinear).
            var normal = new Vector3d(0.0, 0.0, 1.0);
            Assert.False(UvLambert.Solve(MuEarthKm, r1, r2, 3600.0, true, normal, out _, out _));
            Assert.False(UvLambert.Solve(MuEarthKm, r1, r2b, 3600.0, true, normal, out _, out _));
        }

        [Fact]
        public void Solve_AntipodalNear180_PlaneNormalSelectsPrograde_LegacyCrossZFlips()
        {
            // THE core regression for the near-180 handedness fix. Geometry: the launch plane is tilted so
            // its normal n = +y (NOT the working-frame z axis), with in-plane axes u=+x and w=(0,0,-1).
            // r1 lies along +u; r2 is near-antipodal IN THE PLANE (transfer angle ~178 deg, the near-180
            // regime where the branch sign is fragile) PLUS a tiny OUT-OF-PLANE perturbation along n.
            //
            // In this frame cross.z (the legacy handedness quantity) is small (~5.6e4) and FLIPS sign with
            // the out-of-plane perturbation, so the legacy path selects the WRONG long-way (>180 deg)
            // branch; dot(r1 x r2, n) is large (~1.95e6) and stable, so the plane-normal path selects the
            // correct prograde short-way branch. (Branch arithmetic verified offline: legacy picks 182 deg,
            // dot(c,n) picks 178 deg.)
            const double R = 7000.0, R2 = 8000.0;
            var u = new Vector3d(1.0, 0.0, 0.0);
            var w = new Vector3d(0.0, 0.0, -1.0);
            var n = new Vector3d(0.0, 1.0, 0.0); // launch-plane normal = u x w; well-defined reference axis
            double alpha = 2.0 * System.Math.PI / 180.0; // 2 deg from antiparallel -> ~178 deg transfer
            var r1 = R * u;
            var r2InPlane = (-R2 * System.Math.Cos(alpha)) * u + (R2 * System.Math.Sin(alpha)) * w;
            // The out-of-plane perturbation sign that flips legacy cross.z to the WRONG branch (offline-verified).
            var r2 = r2InPlane + (-1e-3 * R2) * n;
            double tof = 2600.0; // s: a near-Hohmann short-way transfer between |r1|=7000 and |r2|=8000 km

            // (a) The plane-normal solve must succeed.
            bool ok = UvLambert.Solve(MuEarthKm, r1, r2, tof, prograde: true, n, out Vector3d v1, out _);
            Assert.True(ok, "plane-normal solve must converge on the near-180 prograde geometry");

            // (b) The result must be PROGRADE relative to the supplied normal (the prograde branch, NOT the
            // retrograde inc=180 long-way branch): the orbit angular momentum r1 x v1 points along +n.
            double hDotN = Vector3d.Dot(Vector3d.Cross(r1, v1), n);
            Assert.True(hDotN > 0.0,
                $"transfer must be prograde wrt the supplied normal (dot(r1 x v1, n)={hDotN} must be > 0)");

            // (b') and the solved departure velocity must actually round-trip onto r2 (fail-closed-correctness).
            Vector3d end = PropagateTwoBody(r1, v1, MuEarthKm, tof);
            double miss = (end - r2).magnitude;
            Assert.True(miss < 0.01 * r2.magnitude,
                $"prograde solution must reach r2 (miss={miss} km of {r2.magnitude} km)");

            // (c) Control: the LEGACY cross.z path (planeNormal = Vector3d.zero) on the SAME noise-perturbed
            // geometry returns the WRONG (retrograde) handedness or declines - documenting that the normal
            // input is what fixes the branch. It must NOT silently return the same correct prograde solution.
            bool okLegacy = UvLambert.Solve(MuEarthKm, r1, r2, tof, prograde: true, Vector3d.zero,
                out Vector3d v1Legacy, out _);
            if (okLegacy)
            {
                double hDotNLegacy = Vector3d.Dot(Vector3d.Cross(r1, v1Legacy), n);
                Assert.True(hDotNLegacy < 0.0,
                    $"legacy cross.z path must pick the WRONG (retrograde) branch here (dot(r1 x v1, n)={hDotNLegacy} should be < 0)");
            }
            // (okLegacy == false, i.e. the legacy path declines on this geometry, is also an acceptable
            // "the normal is what fixes it" outcome.)
        }

        [Fact]
        public void Solve_NearAntiparallel_ProducesAmplifiedPlaneTilt()
        {
            // Bug A reproduction (plan section 5.1 #1), PURE - no KSP scene. A Kerbin->Duna Hohmann sweeps
            // ~180 deg, so r1/r2 are near-antiparallel and the solved transfer plane (plane(r1,r2), since
            // UvLambert returns v1 in span(r1,r2)) carries an AMPLIFIED projection of the target's small
            // out-of-ecliptic z-offset as a multi-degree tilt - even with NO numerical error. r1 along +x at
            // Kerbin's ~13.6 Gm heliocentric radius; r2 near-antiparallel (theta ~179 deg) at Duna's ~20.7 Gm
            // radius carrying Duna's real ~21.7 Mm z-offset (its 0.06 deg inclination * |r2| at worst phase).
            // The clean plane(r1,r2) inclination should land in the multi-degree range (~3-4 deg), NOT Duna's
            // real 0.06 deg - proving the bug headless. The launch-plane normal is +z (ecliptic).
            const double muSun = 1.1723328e18; // Kerbol gravitational parameter (m^3/s^2)
            const double rKerbin = 13.6e9;      // ~Kerbin heliocentric radius (m)
            const double rDuna = 20.7e9;        // ~Duna heliocentric radius (m)
            double thetaDeg = 179.0;
            double theta = thetaDeg * System.Math.PI / 180.0;
            var r1 = new Vector3d(rKerbin, 0.0, 0.0);
            // r2 in the xy plane at angle theta, PLUS Duna's real out-of-ecliptic z-offset.
            double dunaIncRad = 0.06 * System.Math.PI / 180.0;
            double zOffset = rDuna * System.Math.Sin(dunaIncRad); // ~21.7 Mm
            var r2 = new Vector3d(rDuna * System.Math.Cos(theta), rDuna * System.Math.Sin(theta), zOffset);
            var planeNormal = new Vector3d(0.0, 0.0, 1.0);

            // Hohmann-ish tof for this geometry (half-period of the transfer ellipse a=(r1+r2)/2).
            double a = 0.5 * (rKerbin + rDuna);
            double tof = System.Math.PI * System.Math.Sqrt(a * a * a / muSun);

            bool ok = UvLambert.Solve(muSun, r1, r2, tof, prograde: true, planeNormal, out Vector3d v1, out _);
            Assert.True(ok, "the near-antiparallel solve should converge (it is the bug, not a decline)");

            // The conic's angular momentum h = r1 x v1; its inclination is acos(|h.z|/|h|).
            Vector3d h = Vector3d.Cross(r1, v1);
            double hm = h.magnitude;
            Assert.True(hm > 0.0, "angular momentum must be non-degenerate");
            double cosInc = System.Math.Abs(h.z) / hm;
            if (cosInc > 1.0) cosInc = 1.0;
            double incDeg = System.Math.Acos(cosInc) * 180.0 / System.Math.PI;

            // The spurious tilt is multi-degree (>> Duna's real 0.06 deg) - the amplification IS the bug.
            Assert.True(incDeg > 1.0,
                $"near-antiparallel transfer plane tilt should be multi-degree (the bug), got inc={incDeg} deg (Duna real ~0.06 deg)");
            Assert.True(incDeg < 90.0, $"and still prograde (inc={incDeg} deg < 90)");
        }

        // ============ E2: the solver on the REAL Eve cycle-0 endpoints (plan section 3, E2) ============
        //
        // WHY THESE CELLS EXIST. The 2026-08-11 V8-eve-player-loop measurement showed all 27 tof
        // candidates reaching the tilt gate with a finite inclination, which means the Lambert solve
        // CONVERGED on every one of them - there is no solver defect behind the Eve decline, and the fix
        // (retain the un-corrected conic instead of killing the candidate) rests on the conic in hand
        // being a real, prograde, target-reaching transfer. That premise is now a permanent guard rather
        // than an inference from the logs. Geometry comes from EveCycleZeroGeometry (stock constants,
        // KSP-world Y-up frame); the handedness axis is built exactly as
        // ReaimTransferSynthesizer.cs:359-361 builds it (r1 x v_launch at the departure anchor).
        //
        // These are also the cells that pin hypothesis H1's MECHANISM: v1 comes back in span(r1, r2)
        // (UvLambert.cs:218), so the conic's plane IS plane(r1, r2) by construction - the double-digit
        // tilt the gate rejects is the geometry, not solver error.
        //
        // BRANCH NOTE (two different "transfer angles" live here; do not conflate them). Step 0 is the
        // RECORDED tof - the direct departure path's band center (ReaimPlaybackResolver.cs:456-458 ->
        // ReaimTofSearch.BuildCandidateTofs) - where the UNSIGNED geometric angle between r1 and r2 is
        // 174.9920 deg, just short of antiparallel. The solver nevertheless sweeps the LONG way there
        // (dnu = 185.0080 = 360 - 174.9920): dot(r1 x r2, launchPlaneNormal) is negative at this
        // geometry, so the short arc would run retrograde and the prograde branch must take the long one.
        // Both statements describe the same conic. The mix varies across the band - the longest-tof edge
        // is long-way as well (dnu 200.4958) while the shortest-tof edge is short-way (dnu 168.9306) -
        // and all three come back PROGRADE with respect to the supplied normal, which is what (b) asserts
        // and what keeps the synth's direction guard from being the thing that declines these candidates.

        [Fact]
        public void Solve_EveCycleZeroEndpoints_ConvergeProgradeAndReachR2()
        {
            EveCycleZeroGeometry.StateAt(EveCycleZeroGeometry.Kerbin, EveCycleZeroGeometry.DepartureUT,
                out Vector3d r1, out Vector3d vLaunch);
            Vector3d planeNormal = EveCycleZeroGeometry.LaunchPlaneNormal(r1, vLaunch);

            foreach (var probe in EveCycleZeroBandProbes())
            {
                double tof = probe.Value;
                EveCycleZeroGeometry.StateAt(EveCycleZeroGeometry.Eve,
                    EveCycleZeroGeometry.DepartureUT + tof, out Vector3d r2, out _);

                // (a) The solve must converge - every candidate reached the tilt gate in game.
                bool ok = UvLambert.Solve(EveCycleZeroGeometry.SunMu, r1, r2, tof, prograde: true,
                    planeNormal, out Vector3d v1, out _);
                Assert.True(ok, $"{probe.Key}: the Eve cycle-0 Lambert solve must converge (tof={F0(tof)})");

                // (b) PROGRADE with respect to the supplied handedness axis: the conic travels the same
                // way the launch body does, so the synth's direction guard passes and the tilt gate - not
                // IsRetrogradeTransfer - is what declines the candidate today.
                double hDotN = Vector3d.Dot(Vector3d.Cross(r1, v1), planeNormal);
                Assert.True(hDotN > 0.0,
                    $"{probe.Key}: the solved conic must be prograde wrt the launch-plane normal (dot={E3(hDotN)})");

                // (c) FAIL-CLOSED CORRECTNESS: the solved departure velocity actually reaches Eve's
                // arrival position. This is the property Design A leans on - the un-corrected conic in
                // hand passes through Eve's center at arrival, so the downstream proximity check has
                // something real to accept.
                Vector3d end = PropagateTwoBody(r1, v1, EveCycleZeroGeometry.SunMu, tof);
                double miss = (end - r2).magnitude;
                Assert.True(miss < 1e-6 * r2.magnitude,
                    $"{probe.Key}: the solved conic must reach r2 (miss={E3(miss)} m of |r2|={E3(r2.magnitude)} m)");
            }
        }

        [Fact]
        public void Solve_EveCycleZeroEndpoints_V1LiesInThePlaneOfR1AndR2()
        {
            // H1's mechanism, pinned: v1 = (r2 - f*r1)/g lies in span(r1, r2), so the transfer plane is
            // plane(r1, r2) exactly - which is why the near-180 geometry amplifies Eve's out-of-plane
            // offset into the double-digit inclination the 2.6-deg bound rejects, and why no "better
            // plane construction" exists for a single conic (plan section 2, Design B/H4).
            EveCycleZeroGeometry.StateAt(EveCycleZeroGeometry.Kerbin, EveCycleZeroGeometry.DepartureUT,
                out Vector3d r1, out Vector3d vLaunch);
            Vector3d planeNormal = EveCycleZeroGeometry.LaunchPlaneNormal(r1, vLaunch);

            foreach (var probe in EveCycleZeroBandProbes())
            {
                double tof = probe.Value;
                EveCycleZeroGeometry.StateAt(EveCycleZeroGeometry.Eve,
                    EveCycleZeroGeometry.DepartureUT + tof, out Vector3d r2, out _);
                Assert.True(UvLambert.Solve(EveCycleZeroGeometry.SunMu, r1, r2, tof, prograde: true,
                    planeNormal, out Vector3d v1, out _), probe.Key);

                Vector3d endpointNormal = EveCycleZeroGeometry.PlaneNormalOfEndpoints(r1, r2).normalized;
                double outOfPlane = System.Math.Abs(Vector3d.Dot(v1.normalized, endpointNormal));
                Assert.True(outOfPlane < 1e-6,
                    $"{probe.Key}: v1 must lie in span(r1,r2) (|dot(v1-hat, n-hat)|={E3(outOfPlane)})");

                // And therefore the conic's inclination equals plane(r1,r2)'s - the quantity E1 asserts
                // exceeds the 2.6-deg bound for every candidate.
                double conicInc = EveCycleZeroGeometry.InclinationOfNormalDegrees(Vector3d.Cross(r1, v1));
                double endpointInc = EveCycleZeroGeometry.InclinationOfNormalDegrees(
                    EveCycleZeroGeometry.PlaneNormalOfEndpoints(r1, r2));
                Assert.Equal(endpointInc, conicInc, 6);
            }
        }

        // The three band probes the plan names: step 0 (the geometric center) and both band edges (the
        // longest and shortest candidate the product's own band law produces for this window).
        private static IEnumerable<KeyValuePair<string, double>> EveCycleZeroBandProbes()
        {
            IReadOnlyList<double> tofs = EveCycleZeroGeometry.CandidateTofs();
            double longest = tofs[0], shortest = tofs[0];
            foreach (double t in tofs)
            {
                if (t > longest) longest = t;
                if (t < shortest) shortest = t;
            }
            yield return new KeyValuePair<string, double>("step0", tofs[0]);
            yield return new KeyValuePair<string, double>("band-edge-long", longest);
            yield return new KeyValuePair<string, double>("band-edge-short", shortest);
        }

        [Fact]
        public void Solve_DegenerateInputs_ReturnFalse()
        {
            var r1 = new Vector3d(7000.0, 0.0, 0.0);
            var r2 = new Vector3d(0.0, 8000.0, 0.0);
            Assert.False(UvLambert.Solve(0.0, r1, r2, 3600.0, true, out _, out _));        // mu<=0
            Assert.False(UvLambert.Solve(MuEarthKm, r1, r2, 0.0, true, out _, out _));      // tof<=0
            Assert.False(UvLambert.Solve(MuEarthKm, Vector3d.zero, r2, 3600.0, true, out _, out _)); // |r1|=0
            Assert.False(UvLambert.Solve(double.NaN, r1, r2, 3600.0, true, out _, out _));  // NaN mu
        }

        // ----- The bracketed fallback (docs/dev/done/plans/plan-reaim-fixed-vinf-transfer-search.md, step 1). -----
        //
        // SplitRuleV4.LambertCopy is the frozen 2026-12-05 copy of this solver, code-identical to the
        // Newton-only solve the fallback was added behind, so it is the "before" these cells compare to.

        private const double MuSunKsp = 1.1723328e18; // Kerbol, m^3/s^2

        [Fact]
        public void Solve_CurtisExample5_2_IsBitIdenticalToThePreFallbackSolve_AndTakesNewton()
        {
            var r1 = new Vector3d(5000.0, 10000.0, 2100.0);
            var r2 = new Vector3d(-14600.0, 2500.0, 7000.0);
            Assert.True(SplitRuleV4.LambertCopy.Solve(MuEarthKm, r1, r2, 3600.0, true, Vector3d.zero,
                out Vector3d before1, out Vector3d before2));
            Assert.True(UvLambert.Solve(MuEarthKm, r1, r2, 3600.0, true, Vector3d.zero,
                out Vector3d v1, out Vector3d v2, out UvLambert.SolveRoute route));
            Assert.Equal(UvLambert.SolveRoute.Newton, route);
            AssertBitEqual(before1, v1);
            AssertBitEqual(before2, v2);
        }

        [Fact]
        public void Solve_WhereNewtonConverged_IsBitIdenticalToThePreFallbackSolve()
        {
            // Every solve the Newton-only solver finished on the single-revolution branch returns before
            // the fallback runs, unchanged to the bit: short and long arcs, both handedness branches, with
            // and without a plane normal. Otherwise the fallback only turns a former false into a true.
            const double muSun = 1.327e20;
            var r1 = new Vector3d(1.496e11, 0.0, 0.0);
            int compared = 0, rescued = 0, offBranch = 0;
            for (int aDeg = 10; aDeg < 360; aDeg += 20)
            {
                double a = aDeg * System.Math.PI / 180.0;
                var r2 = new Vector3d(2.279e11 * System.Math.Cos(a), 2.279e11 * System.Math.Sin(a), 3.0e9);
                foreach (double days in new[] { 60.0, 150.0, 260.0, 400.0, 700.0 })
                {
                    double tof = days * 86400.0;
                    foreach (bool prograde in new[] { true, false })
                    {
                        foreach (Vector3d n in new[] { Vector3d.zero, new Vector3d(0.0, 0.0, 1.0) })
                        {
                            bool before = SplitRuleV4.LambertCopy.Solve(muSun, r1, r2, tof, prograde, n,
                                out Vector3d b1, out Vector3d b2);
                            bool now = UvLambert.Solve(muSun, r1, r2, tof, prograde, n,
                                out Vector3d v1, out Vector3d v2, out UvLambert.SolveRoute route);
                            if (before)
                            {
                                Assert.True(now, $"angle={aDeg} tof={days}d prograde={prograde}: was solved, now refused");
                                if (route != UvLambert.SolveRoute.Newton)
                                {
                                    // The one deliberate difference: the Newton-only solve finished on a
                                    // root past z = (2 pi)^2, a conic that goes once round its focus before
                                    // reaching r2 (its period is shorter than the flight). That is off the
                                    // single-revolution branch this solver promises, so it now counts as a
                                    // Newton failure and the fallback returns the single-revolution conic.
                                    Assert.Equal(UvLambert.SolveRoute.Bracketed, route);
                                    double aBefore = 1.0 / (2.0 / r1.magnitude - b1.sqrMagnitude / muSun);
                                    double periodBefore = 2.0 * System.Math.PI * System.Math.Sqrt(aBefore * aBefore * aBefore / muSun);
                                    Assert.True(aBefore > 0.0 && periodBefore < tof,
                                        $"angle={aDeg} tof={days}d prograde={prograde}: a Newton answer left for the fallback must be multi-revolution");
                                    Assert.True((PropagateTwoBody(r1, v1, muSun, tof) - r2).magnitude < 1e-3 * r2.magnitude);
                                    offBranch++;
                                    continue;
                                }
                                Assert.Equal(UvLambert.SolveRoute.Newton, route);
                                AssertBitEqual(b1, v1);
                                AssertBitEqual(b2, v2);
                                compared++;
                            }
                            else if (now)
                            {
                                Assert.Equal(UvLambert.SolveRoute.Bracketed, route);
                                rescued++;
                            }
                        }
                    }
                }
            }
            Assert.True(compared >= 100, "compared " + compared.ToString(CultureInfo.InvariantCulture));
            // Measured under mono: 12 of the sweep's Newton answers were multi-revolution, all at 700 days.
            Assert.True(offBranch <= 16, "off-branch Newton answers " + offBranch.ToString(CultureInfo.InvariantCulture));
            Assert.True(rescued >= 1, "the sweep must include arcs the fallback rescues; rescued " + rescued.ToString(CultureInfo.InvariantCulture));
        }

        [Fact]
        public void Solve_LongWayArcs190To350Degrees_SolveAndRoundTripByPropagation()
        {
            // The arcs Newton from z = 0 can lose: swept angles over 180 degrees (A<0). Each has a
            // single-revolution solution for any time above its minimum, and every one must now solve and
            // reach r2 when propagated, whichever route produced it.
            const double muSun = 1.327e20;
            var r1 = new Vector3d(1.496e11, 0.0, 0.0);
            int solved = 0, bracketed = 0;
            for (int aDeg = 190; aDeg <= 350; aDeg += 20)
            {
                double a = aDeg * System.Math.PI / 180.0;
                var r2 = new Vector3d(2.279e11 * System.Math.Cos(a), 2.279e11 * System.Math.Sin(a), 2.0e9);
                foreach (double days in new[] { 300.0, 450.0, 600.0, 800.0 })
                {
                    double tof = days * 86400.0;
                    Assert.True(UvLambert.Solve(muSun, r1, r2, tof, true, new Vector3d(0.0, 0.0, 1.0),
                            out Vector3d v1, out _, out UvLambert.SolveRoute route),
                        $"angle={aDeg}deg tof={days}d: a single-revolution solution exists and must be found");
                    double miss = (PropagateTwoBody(r1, v1, muSun, tof) - r2).magnitude;
                    Assert.True(miss < 1e-3 * r2.magnitude,
                        $"angle={aDeg}deg tof={days}d route={route}: miss={E3(miss)} of {E3(r2.magnitude)}");
                    solved++;
                    if (route == UvLambert.SolveRoute.Bracketed) bracketed++;
                }
            }
            Assert.Equal(36, solved);
            Assert.True(bracketed >= 1, "no long-way arc needed the fallback; the cell no longer exercises it");
        }

        // Lane V12A's Eeloo window (departure 54007648.196326263, recorded tof 41843983.835473977), the
        // Sun-relative endpoints in the synthesizer's working frame (pole on +Y) from the stock elements,
        // as ReaimEccentricWindowMeasurementTests builds them. The arc sweeps 242 degrees.
        private static readonly Vector3d EelooLaneR1 = new Vector3d(-9176990411.1322937, 0.0, 10036857176.561996);
        private static readonly Vector3d EelooLaneR2 = new Vector3d(72984459610.217621, -4731674163.5913849, 18663487307.12151);
        private static readonly Vector3d EelooLaneNormal = new Vector3d(0.0, -126267726703497.72, 0.0);
        private const double EelooLaneTof = 41843983.835473977;

        [Fact]
        public void Solve_EelooLaneWindow_NewtonAloneMostlyFails_TheSolveAlwaysReturnsTheGamesConic()
        {
            // On this window Newton's first step leaves the single-revolution range and whether it ever
            // comes back depends on the last bits of the inputs (the game converged, the headless model
            // does not). Measured on a family of the window's own inputs, nudged by parts in 1e12 of the
            // tof: Newton finishes a small minority (8 of 101 under mono); the solve with its fallback
            // finishes all of them, on the conic V12A's tilt and geometry lines printed (sma
            // 47537901349.02877, ecc 0.7529, inc 4.0725).
            int total = 0, newton = 0;
            for (int i = -50; i <= 50; i++)
            {
                double tof = EelooLaneTof * (1.0 + i * 1e-12);
                Assert.True(UvLambert.Solve(MuSunKsp, EelooLaneR1, EelooLaneR2, tof, true, EelooLaneNormal,
                        out Vector3d v1, out _, out UvLambert.SolveRoute route),
                    "nudge " + i.ToString(CultureInfo.InvariantCulture) + ": the solve must not fail");
                total++;
                if (route == UvLambert.SolveRoute.Newton) newton++;

                Elements(EelooLaneR1, v1, MuSunKsp, out double sma, out double ecc, out double incDeg);
                Assert.InRange(sma / 47537901349.02877, 0.99999, 1.00001);
                Assert.InRange(ecc, 0.75285, 0.75295);
                Assert.InRange(incDeg, 4.0724, 4.0726);
            }
            Assert.True(newton * 2 < total,
                $"Newton alone finished {newton} of {total}: the window no longer exercises the fallback");
        }

        [Fact]
        public void Solve_CollinearAndBadInput_StillFailClosedWithNoRoute()
        {
            var r1 = new Vector3d(7000.0, 0.0, 0.0);
            var normal = new Vector3d(0.0, 0.0, 1.0);
            Assert.False(UvLambert.Solve(MuEarthKm, r1, new Vector3d(-8000.0, 0.0, 0.0), 3600.0, true, normal,
                out _, out _, out UvLambert.SolveRoute r180));
            Assert.Equal(UvLambert.SolveRoute.None, r180);
            Assert.False(UvLambert.Solve(MuEarthKm, r1, new Vector3d(8000.0, 0.0, 0.0), 3600.0, true, normal,
                out _, out _, out UvLambert.SolveRoute r0));
            Assert.Equal(UvLambert.SolveRoute.None, r0);
            var r2 = new Vector3d(0.0, 8000.0, 0.0);
            Assert.False(UvLambert.Solve(MuEarthKm, r1, r2, -1.0, true, normal, out _, out _, out _));
            Assert.False(UvLambert.Solve(MuEarthKm, r1, r2, double.NaN, true, normal, out _, out _, out _));
            Assert.False(UvLambert.Solve(-1.0, r1, r2, 3600.0, true, normal, out _, out _, out _));
            Assert.False(UvLambert.Solve(MuEarthKm, Vector3d.zero, r2, 3600.0, true, normal, out _, out _, out _));
        }

        private static void AssertBitEqual(Vector3d expected, Vector3d actual)
        {
            Assert.Equal(System.BitConverter.DoubleToInt64Bits(expected.x), System.BitConverter.DoubleToInt64Bits(actual.x));
            Assert.Equal(System.BitConverter.DoubleToInt64Bits(expected.y), System.BitConverter.DoubleToInt64Bits(actual.y));
            Assert.Equal(System.BitConverter.DoubleToInt64Bits(expected.z), System.BitConverter.DoubleToInt64Bits(actual.z));
        }

        // Two-body elements from a state, pole on +Y (the synthesizer's working frame).
        private static void Elements(Vector3d r, Vector3d v, double mu, out double sma, out double ecc, out double incDeg)
        {
            double rm = r.magnitude, v2 = v.sqrMagnitude;
            sma = 1.0 / (2.0 / rm - v2 / mu);
            Vector3d e = ((v2 - mu / rm) * r - Vector3d.Dot(r, v) * v) / mu;
            ecc = e.magnitude;
            Vector3d h = Vector3d.Cross(r, v);
            incDeg = System.Math.Acos(System.Math.Abs(h.y) / h.magnitude) * 180.0 / System.Math.PI;
        }

        [Theory]
        [InlineData(0.0, 0.5)]
        [InlineData(1.5, 0.44054)]  // C(1.5) = (1-cos(sqrt 1.5))/1.5
        [InlineData(-1.5, 0.56571)] // hyperbolic branch: (cosh(sqrt 1.5)-1)/1.5
        public void StumpffC_AtKnownPoints(double z, double expectedC)
        {
            Assert.Equal(expectedC, UvLambert.StumpffC(z), 4);
        }

        [Fact]
        public void Stumpff_SeriesLimitsAtZero()
        {
            Assert.Equal(0.5, UvLambert.StumpffC(0.0), 9);
            Assert.Equal(1.0 / 6.0, UvLambert.StumpffS(0.0), 9);
            // Continuity across z=0 (tiny positive/negative match the limit).
            Assert.Equal(0.5, UvLambert.StumpffC(1e-12), 6);
            Assert.Equal(0.5, UvLambert.StumpffC(-1e-12), 6);
        }

        // InvariantCulture formatting for assertion messages (house rule: a comma-locale must not
        // reshape a failure message into something a log grep cannot match).
        private static string F0(double value) => value.ToString("F0", CultureInfo.InvariantCulture);
        private static string E3(double value) => value.ToString("E3", CultureInfo.InvariantCulture);

        // Simple RK4 two-body propagator for the round-trip test (test-only, not production).
        private static Vector3d PropagateTwoBody(Vector3d r0, Vector3d v0, double mu, double tof)
        {
            Vector3d r = r0, v = v0;
            int steps = 20000;
            double dt = tof / steps;
            for (int i = 0; i < steps; i++)
            {
                Vector3d k1r = v, k1v = Accel(r, mu);
                Vector3d k2r = v + 0.5 * dt * k1v, k2v = Accel(r + 0.5 * dt * k1r, mu);
                Vector3d k3r = v + 0.5 * dt * k2v, k3v = Accel(r + 0.5 * dt * k2r, mu);
                Vector3d k4r = v + dt * k3v, k4v = Accel(r + dt * k3r, mu);
                r += (dt / 6.0) * (k1r + 2.0 * k2r + 2.0 * k3r + k4r);
                v += (dt / 6.0) * (k1v + 2.0 * k2v + 2.0 * k3v + k4v);
            }
            return r;
        }

        private static Vector3d Accel(Vector3d r, double mu)
        {
            double m = r.magnitude;
            return (-mu / (m * m * m)) * r;
        }
    }
}
