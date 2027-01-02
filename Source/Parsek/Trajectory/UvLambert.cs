using System;

namespace Parsek
{
    // Universal-variable (Bate-Mueller-White / Curtis "Orbital Mechanics for Engineering Students",
    // Algorithm 5.2) single-revolution Lambert solver: given two position vectors, a time of flight,
    // and the central gravitational parameter, find the velocity at each endpoint of the connecting
    // conic. Re-aim uses it to re-plan the heliocentric transfer to the target's CURRENT position each
    // window (docs/dev/plans/reaim-interplanetary-transfers.md, Phase 1); the Mission Profile's
    // measured orbit (MeasuredOrbit, design-mission-profile.md 4.8.1) solves the orbit through two
    // recorded positions of a coast with it. It sits in the Trajectory module (floor layer) so both
    // the Recording and the Reaim modules can call it without an upward edge.
    //
    // PURE: Vector3d (double) math only, no Unity scene state, no shared mutable state - fully
    // unit-testable against textbook solutions (Curtis Example 5.2). OUR code (not a port).
    // Single-revolution only: re-aim does not need multi-rev, and the measured orbit refuses a
    // swept angle of 180 degrees or more before it calls the solver.
    //
    // FAIL-CLOSED on non-convergence: the y<0 z-bump is the Curtis recipe for a PROGRADE transfer
    // < 180 deg (A>0); for a transfer > 180 deg (A<0) Newton can diverge, so the solver verifies the
    // time residual at the final z and returns false if it is not ~0 (never returns a plausible-looking
    // but wrong conic). Each caller handles a false its own way: ReaimTransferSynthesizer also
    // validates the conic's eccentricity and steps to the next window on any failure, so an
    // off-phase departure yields no transfer rather than a garbage one (plan review C-1 / M3);
    // MeasuredOrbit refuses the pair (`no-convergence`) and, when a point lies far enough from
    // both ends, checks the solve against two half-arc solves.
    //
    // BRACKETED FALLBACK (docs/dev/done/plans/plan-reaim-fixed-vinf-transfer-search.md, step 1). The
    // Newton iteration starts at z = 0; on a long-way arc (swept angle over 180 degrees, A<0, the
    // recorded Kerbin->Eeloo transfer sweeps 242) its first step can jump past z = (2 pi)^2 and
    // wander, and whether it comes back depends on the last bits of the inputs. A single-revolution
    // solution exists anyway: the time equation rises with z across (-inf, (2 pi)^2), so when Newton
    // fails (no convergence, a final z off the single-revolution range, or a failed residual check)
    // the same equation is solved by bisection inside that range, which cannot leave the branch, and
    // the same Lagrange coefficients and residual check give the answer. A solve Newton finishes on
    // the single-revolution branch returns before the fallback runs, bit for bit as before; a Newton
    // root at z >= (2 pi)^2 is a multi-revolution conic (its period is shorter than the flight), so
    // it counts as a failure and the single-revolution root replaces it. The fallback still fails
    // closed on degenerate geometry (the guards before Newton) and on a bracket it cannot close.
    internal static class UvLambert
    {
        internal const int MaxNewtonIterations = 60;
        // The bracketed fallback's constants sit in their own class so the literal set of
        // UvLambert stays the one SplitRuleV4.LambertCopy freezes (SplitRuleV4FactLayerPinTests).
        internal static class Fallback
        {
            // The single-revolution range of the universal variable: z < (2 pi)^2 (C(z) -> 0 there).
            internal const double SingleRevolutionZLimit = 4.0 * Math.PI * Math.PI;
            // The bracket's top: just under (2 pi)^2, where C(z) is still computed to a usable precision.
            internal const double BracketUpperZ = SingleRevolutionZLimit - 1e-4;
            // How far down the bracket's bottom may be pushed looking for a negative time residual
            // (sqrt(-z) = 200 keeps cosh finite); a time equation that is still positive there
            // fails closed.
            internal const double BracketLowestZ = -4.0e4;
            // Bisection steps: a bracket of about 40 closes to 1e-12 in about 45 halvings.
            internal const int MaxBracketIterations = 64;
        }

        /// <summary>Which method produced a <see cref="Solve(double, Vector3d, Vector3d, double, bool, Vector3d, out Vector3d, out Vector3d, out SolveRoute)"/> answer.</summary>
        internal enum SolveRoute
        {
            /// <summary>No answer (the solve returned false).</summary>
            None,
            /// <summary>The Newton iteration converged on the single-revolution root.</summary>
            Newton,
            /// <summary>Newton failed; the bracketed fallback found the root.</summary>
            Bracketed,
        }
        // Below this |sin(transfer angle)| the transfer plane is undefined (~0 or ~180 deg): bail so
        // the caller skips the window rather than returning a garbage conic (plan review M3).
        internal const double MinSinTransferAngle = 1e-6;

        /// <summary>Stumpff C(z) = (1-cos(sqrt z))/z for z&gt;0, (cosh(sqrt -z)-1)/(-z) for z&lt;0, 1/2 at 0.</summary>
        internal static double StumpffC(double z)
        {
            if (z > 1e-9)
            {
                double s = Math.Sqrt(z);
                return (1.0 - Math.Cos(s)) / z;
            }
            if (z < -1e-9)
            {
                double s = Math.Sqrt(-z);
                return (Math.Cosh(s) - 1.0) / (-z);
            }
            return 0.5; // series limit at z -> 0
        }

        /// <summary>Stumpff S(z) = (sqrt z - sin(sqrt z))/(sqrt z)^3 for z&gt;0, (sinh-sqrt)/... for z&lt;0, 1/6 at 0.</summary>
        internal static double StumpffS(double z)
        {
            if (z > 1e-9)
            {
                double s = Math.Sqrt(z);
                return (s - Math.Sin(s)) / (s * s * s);
            }
            if (z < -1e-9)
            {
                double s = Math.Sqrt(-z);
                return (Math.Sinh(s) - s) / (s * s * s);
            }
            return 1.0 / 6.0; // series limit at z -> 0
        }

        /// <summary>
        /// Solves Lambert's problem. Returns true with <paramref name="v1"/>/<paramref name="v2"/> (the
        /// velocity at <paramref name="r1"/> and <paramref name="r2"/>) on success; false on a degenerate
        /// geometry (collinear endpoints / ~0 or ~180 deg transfer) or non-convergence - the caller then
        /// skips the window. <paramref name="prograde"/> selects the prograde (vs retrograde) transfer
        /// branch via the sign of the transfer angle from r1 x r2. Units must be consistent
        /// (mu m^3/s^2, positions m, tof s -&gt; velocities m/s; or km throughout). Pure.
        /// </summary>
        /// <remarks>
        /// Thin forwarder to the plane-normal overload with <c>planeNormal = Vector3d.zero</c>, so the
        /// handedness selector falls back to the historical <c>cross.z</c> branch (byte-identical to the
        /// pre-handedness-fix behaviour). Every legacy caller and the Curtis 5.2 textbook case route
        /// through here unchanged.
        /// </remarks>
        internal static bool Solve(
            double mu, Vector3d r1, Vector3d r2, double tof, bool prograde,
            out Vector3d v1, out Vector3d v2)
            => Solve(mu, r1, r2, tof, prograde, Vector3d.zero, out v1, out v2);

        /// <summary>
        /// Plane-normal overload of <see cref="Solve(double, Vector3d, Vector3d, double, bool, out Vector3d, out Vector3d)"/>.
        /// Identical contract, plus an optional <paramref name="planeNormal"/> that supplies a STABLE
        /// handedness axis for the prograde/retrograde branch. When a non-degenerate normal is supplied
        /// the branch rides <c>dot(r1 x r2, planeNormal)</c> (the projection of the transfer plane normal
        /// onto a fixed reference axis) instead of the noise-dominated <c>cross.z</c> component; near a
        /// ~180-degree transfer angle <c>cross.z</c> flips sign on rounding noise and selects the wrong
        /// (retrograde inc=180) branch, while the projection onto a well-defined normal stays stable.
        /// <paramref name="planeNormal"/> = <see cref="Vector3d.zero"/> (or NaN) => legacy <c>cross.z</c>
        /// behaviour, so this is a strict superset of the 7-arg solve. Pure.
        /// </summary>
        internal static bool Solve(
            double mu, Vector3d r1, Vector3d r2, double tof, bool prograde, Vector3d planeNormal,
            out Vector3d v1, out Vector3d v2)
            => Solve(mu, r1, r2, tof, prograde, planeNormal, out v1, out v2, out _);

        /// <summary>
        /// The plane-normal solve, also reporting which method produced the answer
        /// (<paramref name="route"/>): the Newton iteration, or the bracketed fallback after Newton
        /// failed. Same contract and same answers as the 8-argument overload. Pure.
        /// </summary>
        internal static bool Solve(
            double mu, Vector3d r1, Vector3d r2, double tof, bool prograde, Vector3d planeNormal,
            out Vector3d v1, out Vector3d v2, out SolveRoute route)
        {
            v1 = Vector3d.zero;
            v2 = Vector3d.zero;
            route = SolveRoute.None;
            if (!TryArc(mu, r1, r2, tof, prograde, planeNormal, out double r1m, out double r2m, out double A))
                return false;

            double sqrtMu = Math.Sqrt(mu);
            if (TrySolveNewton(mu, sqrtMu, r1, r2, r1m, r2m, A, tof, out v1, out v2))
            {
                route = SolveRoute.Newton;
                return true;
            }
            if (TrySolveBracketed(mu, sqrtMu, r1, r2, r1m, r2m, A, tof, out v1, out v2))
            {
                route = SolveRoute.Bracketed;
                return true;
            }
            v1 = Vector3d.zero;
            v2 = Vector3d.zero;
            return false;
        }

        // The arc's fixed numbers: both distances and A, which carries the angle flown and the way round. False where the
        // input is no arc at all or its plane is undefined.
        private static bool TryArc(
            double mu, Vector3d r1, Vector3d r2, double tof, bool prograde, Vector3d planeNormal,
            out double r1m, out double r2m, out double A)
        {
            r1m = r2m = A = 0.0;
            if (double.IsNaN(mu) || double.IsInfinity(mu) || mu <= 0.0
                || double.IsNaN(tof) || double.IsInfinity(tof) || tof <= 0.0)
                return false;

            r1m = r1.magnitude;
            r2m = r2.magnitude;
            if (r1m <= 0.0 || r2m <= 0.0)
                return false;

            double cosdnu = Vector3d.Dot(r1, r2) / (r1m * r2m);
            if (cosdnu > 1.0) cosdnu = 1.0;
            if (cosdnu < -1.0) cosdnu = -1.0;

            // Transfer angle (0..2pi). The prograde/retrograde branch handedness comes from
            // dot(r1 x r2, planeNormal) when a stable plane normal is supplied (the projection of the
            // transfer-plane normal onto a fixed reference axis), falling back to cross.z otherwise. Near
            // a ~180-degree transfer angle cross.z is noise-dominated and flips sign on rounding, picking
            // the wrong (retrograde inc=180) branch; projecting onto a well-defined normal keeps the
            // branch stable. With planeNormal = Vector3d.zero/NaN this is identical to the historical
            // cross.z path (the 7-arg forwarder and Curtis 5.2 are byte-identical).
            Vector3d cross = Vector3d.Cross(r1, r2);
            double handed = (planeNormal.sqrMagnitude > 0.0 && !double.IsNaN(planeNormal.sqrMagnitude))
                ? Vector3d.Dot(cross, planeNormal)
                : cross.z;
            double baseAngle = Math.Acos(cosdnu);
            double dnu = prograde
                ? (handed >= 0.0 ? baseAngle : (2.0 * Math.PI - baseAngle))
                : (handed < 0.0 ? baseAngle : (2.0 * Math.PI - baseAngle));

            double sindnu = Math.Sin(dnu);
            if (Math.Abs(sindnu) < MinSinTransferAngle)
                return false; // ~0/~180 deg: transfer plane undefined (caller steps to next window)

            // A = sign(sin dnu) * sqrt(r1*r2*(1+cos dnu)) (equivalent to Curtis A = sin*sqrt(r1 r2/(1-cos))).
            A = (sindnu > 0.0 ? 1.0 : -1.0) * Math.Sqrt(r1m * r2m * (1.0 + cosdnu));
            return A != 0.0;
        }

        /// <summary>
        /// The same answer as <see cref="Solve(double, Vector3d, Vector3d, double, bool, Vector3d, out Vector3d, out Vector3d)"/>
        /// to about a part in 1e8, not to the bit, in a fraction of the time: for a search that solves thousands of arcs.
        /// Newton on the logarithm of the flight time, which is close to straight in z, kept inside the single-revolution
        /// range from the first step, so no solve wanders and starts over. Pure.
        /// </summary>
        internal static bool SolveFast(
            double mu, Vector3d r1, Vector3d r2, double tof, bool prograde, Vector3d planeNormal,
            out Vector3d v1, out Vector3d v2)
        {
            v1 = Vector3d.zero;
            v2 = Vector3d.zero;
            if (!TryArc(mu, r1, r2, tof, prograde, planeNormal, out double r1m, out double r2m, out double A))
                return false;
            // Near half a lap 1 + cos cancels to nothing, and the arc ends kilometres beside r2 round the Sun: the cross product
            // keeps what is left of it. Two orbits in one plane are joined there at their cheapest.
            const double NearHalfALap = 0.01; // 1 + cos of the angle flown
            double half = r1m * r2m - Vector3d.Dot(r1, r2);
            if (half > (2.0 - NearHalfALap) * r1m * r2m)
                A = Math.Sign(A) * Vector3d.Cross(r1, r2).magnitude / Math.Sqrt(half);
            double sqrtMu = Math.Sqrt(mu), wanted = sqrtMu * tof;
            double z = 0.0, lo = double.NegativeInfinity, hi = Fallback.BracketUpperZ, down = 1.0;
            for (int i = 0; i < Fallback.MaxBracketIterations; i++)
            {
                double time = TimeAndSlope(z, r1m, r2m, A, out double slope);
                if (double.IsNaN(time))
                    return false;
                if (time < wanted) lo = z;
                else hi = z;
                // No time at all this far down (y below zero): the root is above.
                double next = time > 0.0 ? z - time * Math.Log(time / wanted) / slope : double.NaN;
                if (Math.Abs(next - z) <= 1e-8 * Math.Max(1.0, Math.Abs(z)))
                    return TryLagrangeAtZ(next, mu, sqrtMu, r1, r2, r1m, r2m, A, tof, out v1, out v2);
                if (!(next > lo && next < hi))
                {
                    next = double.IsNegativeInfinity(lo) ? z - down : 0.5 * (lo + hi);
                    down *= 2.0;
                }
                if (next < Fallback.BracketLowestZ)
                    return false;
                z = next;
            }
            return false;
        }

        // The flight time at z times the root of mu, and how fast it rises with z; zero where y is not above zero.
        internal static double TimeAndSlope(double z, double r1m, double r2m, double A, out double slope)
        {
            double C, S, inner; // inner = (C - 3 S / (2 C)) / (2 z), whose terms cancel round z = 0
            if (Math.Abs(z) < 1e-2)
            {
                C = 0.5 - z * (1.0 / 24.0 - z * (1.0 / 720.0 - z * (1.0 / 40320.0 - z / 3628800.0)));
                S = 1.0 / 6.0 - z * (1.0 / 120.0 - z * (1.0 / 5040.0 - z * (1.0 / 362880.0 - z / 39916800.0)));
                // (2 C C - 3 S) / z, term by term.
                inner = -(7.0 / 120.0 - z * (19.0 / 3360.0 - z * (11.0 / 40320.0 - z * 169.0 / 19958400.0))) / (4.0 * C);
            }
            else
            {
                double s = Math.Sqrt(Math.Abs(z));
                C = z > 0.0 ? (1.0 - Math.Cos(s)) / z : (1.0 - Math.Cosh(s)) / z;
                S = z > 0.0 ? (s - Math.Sin(s)) / (s * z) : (s - Math.Sinh(s)) / (s * z);
                inner = (C - 1.5 * S / C) / (2.0 * z);
            }
            slope = 0.0;
            double y = r1m + r2m + A * (z * S - 1.0) / Math.Sqrt(C);
            if (y <= 0.0)
                return 0.0;
            double x = Math.Sqrt(y / C), cube = x * x * x, sqrtY = Math.Sqrt(y);
            slope = cube * (inner + 0.75 * S * S / C) + A / 8.0 * (3.0 * S / C * sqrtY + A / x);
            return cube * S + A * sqrtY;
        }

        // The Curtis 5.2 Newton iteration from z = 0, unchanged; false on any failure (the caller then
        // tries the bracketed fallback). A final z at or past (2 pi)^2 is a root off the
        // single-revolution branch and counts as a failure.
        private static bool TrySolveNewton(
            double mu, double sqrtMu, Vector3d r1, Vector3d r2, double r1m, double r2m, double A, double tof,
            out Vector3d v1, out Vector3d v2)
        {
            v1 = Vector3d.zero;
            v2 = Vector3d.zero;
            double z = 0.0;
            bool settled = false;

            // Newton on F(z) = (y/C)^1.5 * S + A*sqrt(y) - sqrt(mu)*tof, with a y<0 z-bump (Curtis 5.2).
            for (int iter = 0; iter < MaxNewtonIterations; iter++)
            {
                double C = StumpffC(z);
                double S = StumpffS(z);
                double y = r1m + r2m + A * (z * S - 1.0) / Math.Sqrt(C);

                // y must stay positive; for A>0 a too-low z drives it negative -> bump z up.
                int bump = 0;
                while (y < 0.0 && bump < MaxNewtonIterations)
                {
                    z += 0.1;
                    C = StumpffC(z);
                    S = StumpffS(z);
                    y = r1m + r2m + A * (z * S - 1.0) / Math.Sqrt(C);
                    bump++;
                }
                if (y < 0.0 || double.IsNaN(y))
                    return false;

                double sqrtY = Math.Sqrt(y);
                double x = Math.Sqrt(y / C);
                double F = x * x * x * S + A * sqrtY - sqrtMu * tof;

                double dFdz;
                if (Math.Abs(z) > 1e-9)
                {
                    dFdz = Math.Pow(y / C, 1.5)
                            * ((1.0 / (2.0 * z)) * (C - 3.0 * S / (2.0 * C)) + 3.0 * S * S / (4.0 * C))
                         + (A / 8.0) * (3.0 * (S / C) * sqrtY + A * Math.Sqrt(C / y));
                }
                else
                {
                    double y0 = r1m + r2m - A * Math.Sqrt(2.0);
                    if (y0 <= 0.0)
                        return false;
                    dFdz = (Math.Sqrt(2.0) / 40.0) * Math.Pow(y0, 1.5)
                         + (A / 8.0) * (Math.Sqrt(y0) + A * Math.Sqrt(1.0 / (2.0 * y0)));
                }

                if (dFdz == 0.0 || double.IsNaN(dFdz))
                    return false;

                double zNext = z - F / dFdz;
                if (double.IsNaN(zNext) || double.IsInfinity(zNext))
                    return false;
                if (Math.Abs(zNext - z) <= 1e-8 * Math.Max(1.0, Math.Abs(z)))
                {
                    z = zNext;
                    settled = true;
                    break;
                }
                z = zNext;
            }
            // Out of steps it may still be some way off, and the arc then ends beside its target: the residual check allows
            // a part in a million of the flight time.
            if (!settled)
                return false;

            if (!(z < Fallback.SingleRevolutionZLimit))
                return false; // a root off the single-revolution branch (or NaN): not this solver's answer

            return TryLagrangeAtZ(z, mu, sqrtMu, r1, r2, r1m, r2m, A, tof, out v1, out v2);
        }

        // Final state from a solved z (Lagrange coefficients), with the residual check. Shared by the
        // Newton iteration and the bracketed fallback, so both answers pass the same gate.
        private static bool TryLagrangeAtZ(
            double z, double mu, double sqrtMu, Vector3d r1, Vector3d r2, double r1m, double r2m, double A,
            double tof, out Vector3d v1, out Vector3d v2)
        {
            v1 = Vector3d.zero;
            v2 = Vector3d.zero;

            // Final state from the converged z (Lagrange coefficients).
            double Cf = StumpffC(z);
            double Sf = StumpffS(z);
            if (Cf <= 1e-12)
                return false; // z ran into the C(z)->0 singularity (~ (2pi)^2): diverged
            double yf = r1m + r2m + A * (z * Sf - 1.0) / Math.Sqrt(Cf);
            if (yf <= 0.0 || double.IsNaN(yf))
                return false;

            // FAIL CLOSED on non-convergence (review C-1). The y<0 bump above only ever RAISES z,
            // which is the Curtis recipe for a prograde transfer < 180 deg (A>0); for a transfer
            // > 180 deg (A<0) Newton can diverge (z runs away) yet still land on a plausible-looking
            // bound ellipse that IsSaneTransferConic would accept and that misses the target by
            // hundreds of percent. The iteration count alone does not prove convergence, so verify the
            // time residual: F(z) = (y/C)^1.5 * S + A*sqrt(y) - sqrt(mu)*tof must be ~0 relative to the
            // sqrt(mu)*tof scale. Converged solutions sit at ~1e-13 relative; diverged ones at >> 1.
            double xf = Math.Sqrt(yf / Cf);
            double residual = xf * xf * xf * Sf + A * Math.Sqrt(yf) - sqrtMu * tof;
            double residualScale = Math.Abs(sqrtMu * tof);
            if (double.IsNaN(residual) || Math.Abs(residual) > 1e-6 * Math.Max(1.0, residualScale))
                return false;

            double f = 1.0 - yf / r1m;
            double g = A * Math.Sqrt(yf / mu);
            double gdot = 1.0 - yf / r2m;
            if (Math.Abs(g) < 1e-12 || double.IsNaN(g))
                return false;

            v1 = (r2 - f * r1) / g;
            v2 = (gdot * r2 - r1) / g;
            return !(double.IsNaN(v1.x) || double.IsNaN(v2.x));
        }

        // The time equation's residual at z: F(z) = (y/C)^1.5 * S + A*sqrt(y) - sqrt(mu)*tof. Where
        // y(z) <= 0 (a too-low z on an arc under 180 degrees) the point is below the usable range and
        // reads as negative infinity, so a bisection moves z up out of it. NaN on a non-finite value.
        private static double TimeResidual(double z, double r1m, double r2m, double A, double sqrtMuTof)
        {
            double C = StumpffC(z);
            if (!(C > 0.0))
                return double.NaN;
            double S = StumpffS(z);
            double y = r1m + r2m + A * (z * S - 1.0) / Math.Sqrt(C);
            if (double.IsNaN(y))
                return double.NaN;
            if (y <= 0.0)
                return double.NegativeInfinity;
            double x = Math.Sqrt(y / C);
            return x * x * x * S + A * Math.Sqrt(y) - sqrtMuTof;
        }

        // The fallback: bisection on the time equation inside the single-revolution range. F rises
        // with z there, so a bracket [lo, hi] with F(lo) < 0 < F(hi) holds the one root, and every
        // step stays on the branch. The bottom starts at 0 and is pushed down (doubling) until the
        // residual is negative; the top is just under (2 pi)^2. Fails closed when no bracket forms or
        // a residual is not finite.
        private static bool TrySolveBracketed(
            double mu, double sqrtMu, Vector3d r1, Vector3d r2, double r1m, double r2m, double A, double tof,
            out Vector3d v1, out Vector3d v2)
        {
            v1 = Vector3d.zero;
            v2 = Vector3d.zero;
            double sqrtMuTof = sqrtMu * tof;

            double hi = Fallback.BracketUpperZ;
            double fHi = TimeResidual(hi, r1m, r2m, A, sqrtMuTof);
            if (!(fHi > 0.0))
                return false; // NaN, or the wanted time is longer than the branch reaches here

            double lo = 0.0;
            double fLo = TimeResidual(lo, r1m, r2m, A, sqrtMuTof);
            double step = 1.0;
            while (!(fLo < 0.0))
            {
                if (double.IsNaN(fLo))
                    return false;
                lo = -step;
                if (lo < Fallback.BracketLowestZ)
                    return false; // the wanted time is shorter than this arc's fastest conic here
                fLo = TimeResidual(lo, r1m, r2m, A, sqrtMuTof);
                step *= 2.0;
            }

            for (int i = 0; i < Fallback.MaxBracketIterations; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (hi - lo <= 1e-12 * Math.Max(1.0, Math.Abs(mid)))
                    break;
                double fMid = TimeResidual(mid, r1m, r2m, A, sqrtMuTof);
                if (double.IsNaN(fMid))
                    return false;
                if (fMid < 0.0)
                    lo = mid;
                else
                    hi = mid;
            }

            return TryLagrangeAtZ(0.5 * (lo + hi), mu, sqrtMu, r1, r2, r1m, r2m, A, tof, out v1, out v2);
        }
    }
}
