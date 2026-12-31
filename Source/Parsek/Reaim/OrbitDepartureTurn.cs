using System;
using System.Globalization;

namespace Parsek.Reaim
{
    /// <summary>
    /// PURE maths of the departure turn of a looped re-aimed interplanetary mission (plan
    /// docs/dev/plans/plan-reaim-departure-restitch.md, todo REAIM-SOI-EDGE-DEPARTURE-JUMP), the
    /// launch-side mirror of <see cref="OrbitArrivalTurn"/>. The live half that feeds it stock orbits
    /// is <c>ReaimPlaybackResolver.SolveDepartureTurn</c>.
    ///
    /// <para>Each window's leg is solved between two points instead of two body centres:
    /// <c>r1 = rLaunch(dep) + R(psiD) * rExit</c>, the recorded SOI-exit point turned about the
    /// launch body's spin axis, and <c>r2</c>, either the target's centre or the turned entry point
    /// <c>rTarget(arr) + R(psiA) * rEntry</c>. psiD turns the recorded exit velocity's bearing onto
    /// the window's departure v-infinity, psiA is the arrival turn's own angle. Both are read from
    /// ONE solve per pass, a FIXED number of passes, and the leg is drawn with the angles that
    /// built its endpoints, so both position gaps are zero by construction.</para>
    ///
    /// <para>Frame and signs as <see cref="OrbitArrivalTurn"/>: .xzy-unswizzled vectors, pole on
    /// +Y, a LAN advance of +D on a launch-bodied segment is
    /// <see cref="OrbitArrivalTurn.RotateAboutPole"/> by +D. Launch-side conics turn by +psiD; the
    /// launch body must therefore stand psiD further round when the body-fixed ascent replays
    /// (<see cref="TurnedLaunchAdvanceSeconds"/>).</para>
    /// </summary>
    internal static partial class OrbitDepartureTurn
    {
        internal const int Passes = 3;

        /// <summary>The largest bend at the exit of a flight whose launch time fixes where it leaves (owner,
        /// 2026-12-24: "at most 90 degrees", G3 line 5 of docs/dev/route-and-loop-rules.md).</summary>
        internal const double MaxFixedExitCornerDegrees = 90.0;

        internal const string ReasonExitState = "exit-state";
        internal const string ReasonVinfLatitude = DepartureGates.ReasonVinfLatitude;
        internal const string ReasonSolver = "departure-solver";
        internal const string ReasonNotOutbound = DepartureGates.ReasonNotOutbound;
        internal const string ReasonInsideExitRadius = DepartureGates.ReasonInsideExitRadius;
        internal const string ReasonEndpoint = "departure-endpoint";

        internal struct Inputs
        {
            public double Mu;
            /// <summary>Launch body centre state at departure (parent-relative).</summary>
            public Vector3d LaunchPos;
            public Vector3d LaunchVel;
            public double DepartureUT;
            public double TofSeconds;
            public bool Prograde;
            /// <summary>Target centre state at the arrival.</summary>
            public Vector3d TargetPos;
            public Vector3d TargetVel;
            /// <summary>The target's SOI radius, for the endpoint gate.</summary>
            public double TargetSoi;
            /// <summary>The recorded escape's launch-body-relative state at the recorded SOI exit.</summary>
            public Vector3d ExitPos;
            public Vector3d ExitVel;
            /// <summary>The exit state is handed over where the ship really leaves (its launch time fixes the
            /// turn), so psiD stays 0 and only the bend at the exit answers the window.</summary>
            public bool ExitFixed;
            /// <summary>Turn the arrival too (the unit's arrival turn is eligible).</summary>
            public bool TurnArrival;
            /// <summary>One arc was refused this arrival before it was solved, for coming in steeper than
            /// <see cref="OrbitArrivalTurn.MaxVinfLatitudeDeg"/>: the leg has yet to pass the gates of a turned way
            /// in, and must keep a usable bearing.</summary>
            public bool SteepArrival;
            public Vector3d EntryPos;
            public Vector3d EntryVel;
            /// <summary><see cref="OrbitArrivalTurn.ShellInputs.ArrivalAxis"/>.</summary>
            public Vector3d ArrivalAxis;
            /// <summary>The centre synthesis drew this window re-pinned to the target's orbit plane.
            /// The drawn leg is then re-pinned through r1 the same way, and the arrival is not
            /// turned (today's arrival look on such a window).</summary>
            public bool CentreTiltRepinned;
            /// <summary>The unit's arrival turn is eligible, whether or not one arc turns this
            /// window's arrival (<see cref="TurnArrival"/>): <see cref="SolveJoint"/> may fold the leg,
            /// which turns it. Needs the entry state.</summary>
            public bool ArrivalMayTurn;
            /// <summary><see cref="OrbitArrivalTurn.ShellInputs.FixedPsiDeg"/>.</summary>
            public double? ArriveFixedPsiDeg;
            /// <summary>Which windows <see cref="SolveJoint"/> may fold (default: none).</summary>
            public TransferFoldPolicy Fold;
            /// <summary><see cref="OrbitArrivalTurn.ShellInputs.LatestFoldSeconds"/>.</summary>
            public double? LatestFoldSeconds;
            /// <summary><see cref="OrbitArrivalTurn.ShellInputs.MayLeave"/>.</summary>
            public bool MayLeave;
            /// <summary>Launch body centre position at any UT, for the outside-radius gate.</summary>
            public Func<double, Vector3d> LaunchPositionAtUT;
            /// <summary>The same for the target, for the folded leg's entry-radius gate.</summary>
            public Func<double, Vector3d> TargetPositionAtUT;
            public ITransferSolver Solver;
        }

        internal struct Result
        {
            public bool Turned;
            public string Reason;
            public string Detail;
            /// <summary>The turns (degrees, (-180, 180]) that BUILT the drawn endpoints.</summary>
            public double DepartPsiDeg;
            public double ArrivePsiDeg;
            /// <summary>How far one more pass would move each angle (diagnostic).</summary>
            public double DepartStepDeg;
            public double ArriveStepDeg;
            public Vector3d R1, V1, R2, V2;
            /// <summary>Where the drawn leg ends (parent-relative): R2, except on a re-pinned leg.</summary>
            public Vector3d EndPos;
            public double CentreVinfLatitudeDeg;
            /// <summary>Angle between the recorded (unturned) exit velocity and the centre
            /// solution's departure v-infinity: today's mismatch.</summary>
            public double TodayMismatchDeg;
            /// <summary>The same angle after the turn, against the drawn leg.</summary>
            public double ResidualDeg;
            public double MinExitRadiusRatio;
            /// <summary>The arrival is turned by <see cref="ArrivePsiDeg"/> too.</summary>
            public bool ArrivalTurned;
            /// <summary><see cref="SolveJoint"/>'s: the leg is two arcs, the first from R1 with V1, the
            /// second from <see cref="HingePos"/> at <see cref="FoldUT"/> with <see cref="HingeVelOut"/>;
            /// why it has one arc or two (null when the arrival cannot turn at all, so nothing was
            /// decided); and its up/down corners as
            /// <see cref="OrbitArrivalTurn.ShellResult"/> measures them.</summary>
            public bool Folded;
            public double FoldUT;
            public Vector3d HingePos, HingeVelOut;
            public string PlaneReason;
            public double MidDeg, ArriveDeg, DepartDeg;
            /// <summary>Distance from the drawn leg's end to the target's centre, over its SOI
            /// radius (1 on a turned arrival, 0 on a centre one, between on a re-pinned leg).</summary>
            public double EndMissSoi;
        }

        internal static double AngleDeg(Vector3d a, Vector3d b)
        {
            double am = a.magnitude, bm = b.magnitude;
            if (!(am > 0.0) || !(bm > 0.0))
                return double.NaN;
            double c = Vector3d.Dot(a, b) / (am * bm);
            return Math.Acos(Math.Max(-1.0, Math.Min(1.0, c))) * 180.0 / Math.PI;
        }

        private static Result Decline(Result r, string reason, string detail)
        {
            r.Turned = false;
            r.Reason = reason;
            r.Detail = detail;
            return r;
        }

        // One leg r1 -> r2 with the synthesizer's sanity and direction guards. On a re-pinned
        // window the solver's plane is replaced by the target's orbit plane through r1, as the
        // centre synthesis does.
        private static bool SolveLeg(in Inputs i, Vector3d r1, Vector3d r2, out Vector3d v1, out Vector3d v2,
            out BallisticExtrapolator.TwoBodyOrbit conic, out string detail)
        {
            conic = default(BallisticExtrapolator.TwoBodyOrbit);
            Vector3d normal = Vector3d.Cross(i.LaunchPos, i.LaunchVel);
            if (!i.Solver.Solve(i.Mu, r1, r2, i.TofSeconds, i.Prograde, normal, out v1, out v2))
            {
                detail = "lambert";
                return false;
            }
            if (i.CentreTiltRepinned)
            {
                Vector3d nTarget = ReaimTransferSynthesizer.ComputeIntendedPlaneNormal(i.TargetPos, i.TargetVel);
                if (nTarget == Vector3d.zero
                    || !ReaimTransferSynthesizer.ConstrainTransferPlane(r1, v1, nTarget, out Vector3d v1Flat,
                        ReaimTransferSynthesizer.AlongTarget(i.Prograde, normal, nTarget)))
                {
                    detail = "repin";
                    return false;
                }
                v1 = v1Flat;
            }
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreate(r1.xzy, v1.xzy, i.Mu, i.DepartureUT, out conic)
                || !ReaimTransferSynthesizer.IsSaneTransferConic(conic.Eccentricity, conic.SemiMajorAxis, i.MayLeave))
            {
                detail = "sane";
                return false;
            }
            if (ReaimTransferSynthesizer.GoesAgainst(normal, r1, v1) != !i.Prograde)
            {
                detail = "direction";
                return false;
            }
            detail = null;
            return true;
        }

        /// <summary>
        /// Solves one window with both ends on their SOI shells. Pure and deterministic: the centre
        /// solution gives the first psiD (and psiA), then <see cref="Passes"/> solves each build
        /// both endpoints from the previous solve's v-infinities. Gates, in order: recorded exit
        /// state, centre v-infinity latitude, solver, outbound at r1, the arc outside the recorded
        /// exit radius after the seam, the leg's end in the target's SOI.
        /// </summary>
        internal static Result Solve(in Inputs i)
        {
            var r = new Result
            {
                DepartPsiDeg = double.NaN, ArrivePsiDeg = double.NaN,
                DepartStepDeg = double.NaN, ArriveStepDeg = double.NaN,
                CentreVinfLatitudeDeg = double.NaN, TodayMismatchDeg = double.NaN,
                ResidualDeg = double.NaN, MinExitRadiusRatio = double.NaN, EndMissSoi = double.NaN,
            };
            double exitRadius = i.ExitPos.magnitude;
            if (i.Solver == null || !(i.TofSeconds > 0.0) || !(i.Mu > 0.0))
                return Decline(r, ReasonSolver, "inputs");
            if (!OrbitArrivalTurn.TryBearing(i.ExitVel, out double exitBearing, out _)
                || !(exitRadius > 0.0) || double.IsInfinity(exitRadius)
                || !(Vector3d.Dot(i.ExitPos, i.ExitVel) > 0.0))
                return Decline(r, ReasonExitState, "recorded exit degenerate or not outbound");

            bool turnArrival = r.ArrivalTurned = i.TurnArrival && !i.CentreTiltRepinned;
            double entryBearing = 0.0;
            if (turnArrival && !OrbitArrivalTurn.TryBearing(i.ArrivalAxis, i.EntryVel, out entryBearing, out _))
                return Decline(r, ReasonSolver, "entry bearing");

            if (!SolveLeg(i, i.LaunchPos, i.TargetPos, out Vector3d v1, out Vector3d v2, out _, out string d0))
                return Decline(r, ReasonSolver, "centre " + d0);
            Vector3d vInf = v1 - i.LaunchVel;
            r.TodayMismatchDeg = AngleDeg(i.ExitVel, vInf);
            if (!OrbitArrivalTurn.TryBearing(vInf, out double bearing, out double lat)
                || Math.Abs(lat) > DepartureGates.MaxVinfLatitudeDeg)
                return Decline(r, ReasonVinfLatitude, "lat=" + lat.ToString("F1", CultureInfo.InvariantCulture));
            r.CentreVinfLatitudeDeg = lat;
            double psiD = i.ExitFixed ? 0.0 : OrbitArrivalTurn.Wrap180(bearing - exitBearing);
            double psiA = 0.0;
            if (turnArrival)
            {
                if (!OrbitArrivalTurn.TryBearing(i.ArrivalAxis, v2 - i.TargetVel, out double arriveBearing, out _))
                    return Decline(r, ReasonSolver, "arrival bearing");
                psiA = i.ArriveFixedPsiDeg ?? OrbitArrivalTurn.Wrap180(arriveBearing - entryBearing);
            }

            BallisticExtrapolator.TwoBodyOrbit conic = default(BallisticExtrapolator.TwoBodyOrbit);
            for (int pass = 0; pass < Passes; pass++)
            {
                r.DepartPsiDeg = psiD;
                r.ArrivePsiDeg = psiA;
                r.R1 = i.LaunchPos + OrbitArrivalTurn.RotateAboutPole(i.ExitPos, psiD);
                r.R2 = turnArrival
                    ? i.TargetPos + OrbitArrivalTurn.RotateAbout(i.ArrivalAxis, i.EntryPos, psiA)
                    : i.TargetPos;
                if (!SolveLeg(i, r.R1, r.R2, out v1, out v2, out conic, out string dp))
                    return Decline(r, ReasonSolver, "pass " + pass.ToString(CultureInfo.InvariantCulture) + " " + dp);
                vInf = v1 - i.LaunchVel;
                if (!OrbitArrivalTurn.TryBearing(vInf, out bearing, out _))
                    return Decline(r, ReasonVinfLatitude, "polar");
                psiD = i.ExitFixed ? 0.0 : OrbitArrivalTurn.Wrap180(bearing - exitBearing);
                if (turnArrival)
                {
                    if (!OrbitArrivalTurn.TryBearing(i.ArrivalAxis, v2 - i.TargetVel, out double ab, out _))
                        return Decline(r, ReasonSolver, "arrival bearing");
                    psiA = i.ArriveFixedPsiDeg ?? OrbitArrivalTurn.Wrap180(ab - entryBearing);
                }
            }
            r.V1 = v1;
            r.V2 = v2;
            r.DepartStepDeg = Math.Abs(OrbitArrivalTurn.Wrap180(psiD - r.DepartPsiDeg));
            r.ArriveStepDeg = turnArrival ? Math.Abs(OrbitArrivalTurn.Wrap180(psiA - r.ArrivePsiDeg)) : 0.0;
            r.ResidualDeg = AngleDeg(OrbitArrivalTurn.RotateAboutPole(i.ExitVel, r.DepartPsiDeg), vInf);

            double outbound = Vector3d.Dot(r.R1 - i.LaunchPos, vInf);
            if (!(outbound > 0.0) || (i.ExitFixed && !(r.ResidualDeg <= MaxFixedExitCornerDegrees)))
                return Decline(r, ReasonNotOutbound, "residual=" + r.ResidualDeg.ToString("F1", CultureInfo.InvariantCulture));
            double minRatio = DepartureGates.MinExitRatio(conic, conic, double.NaN, i.DepartureUT, i.TofSeconds,
                i.LaunchPositionAtUT, exitRadius, i.Mu, i.LaunchPos, i.LaunchVel);
            r.MinExitRadiusRatio = minRatio;
            if (minRatio < 1.0 - DepartureGates.OutsideRadiusMargin)
                return Decline(r, ReasonInsideExitRadius, "minRatio=" + minRatio.ToString("F4", CultureInfo.InvariantCulture));
            r.EndPos = conic.GetPositionAtUT(i.DepartureUT + i.TofSeconds).xzy;
            double endMiss = (r.EndPos - i.TargetPos).magnitude;
            double shell = Math.Max(i.TargetSoi, turnArrival ? i.EntryPos.magnitude : 0.0);
            r.EndMissSoi = endMiss / i.TargetSoi;
            if (!(endMiss <= shell * (1.0 + OrbitArrivalTurn.EndpointToleranceSoiFraction)))
                return Decline(r, ReasonEndpoint, "endMissSoi=" + r.EndMissSoi.ToString("F4", CultureInfo.InvariantCulture));
            if (turnArrival && i.SteepArrival
                && !(OrbitArrivalTurn.TryBearing(i.ArrivalAxis, v2 - i.TargetVel, out _, out double steepness)
                    && Math.Abs(steepness) <= DepartureGates.MaxVinfLatitudeDeg))
                return Decline(r, OrbitArrivalTurn.ReasonVinfLatitude, "steeper than "
                    + DepartureGates.MaxVinfLatitudeDeg.ToString("F0", CultureInfo.InvariantCulture));
            // A turn that meets the leg's own bearing comes in by construction; a given one may not.
            if (turnArrival && (i.ArriveFixedPsiDeg.HasValue || i.SteepArrival))
            {
                string refusal = OrbitArrivalTurn.EntryRefusal(new OrbitArrivalTurn.ShellInputs
                {
                    EntryPos = i.EntryPos, ArrivalAxis = i.ArrivalAxis, Mu = i.Mu, TargetPos = i.TargetPos, TargetVel = i.TargetVel, DepartureUT = i.DepartureUT,
                    TofSeconds = i.TofSeconds, TargetPositionAtUT = i.TargetPositionAtUT,
                }, r.ArrivePsiDeg, v2, conic);
                if (refusal != null)
                    return Decline(r, refusal, "arrivePsi=" + r.ArrivePsiDeg.ToString("F3", CultureInfo.InvariantCulture));
            }
            r.Turned = true;
            return r;
        }

        /// <summary>
        /// Window <paramref name="window"/>'s launch advance with no turn, the clock's per-loop pad
        /// alignment: the replay's displacement from the recorded launch, mod the launch body's day, in
        /// [0, day). 0 for a body with no usable day or a NaN input.
        /// </summary>
        internal static double UnturnedLaunchAdvanceSeconds(
            double phaseAnchorUT, double spanStartUT, long window, double cadence,
            double launchBodyRotationPeriodSeconds)
        {
            double day = Math.Abs(launchBodyRotationPeriodSeconds);
            if (double.IsNaN(day) || double.IsInfinity(day) || day <= 0.0
                || double.IsNaN(phaseAnchorUT) || double.IsNaN(spanStartUT))
                return 0.0;
            double offset = (phaseAnchorUT - spanStartUT) + window * cadence;
            double d = offset % day;
            return (d + day) % day;
        }

        /// <summary>
        /// The seconds the launch moves EARLIER than its nominal instant, repaid at the SOI exit:
        /// <c>(rawAdvance - psiD / 360 * T) mod T</c> in [0, T), T the launch body's day
        /// (|rotation period|, a retrograde body turning the other way). <paramref
        /// name="rawAdvanceSeconds"/> is today's advance (0 on a pad-aligned unit). Returns it
        /// bit-equal for a zero turn or a degenerate day, so a declined window keeps its clock.
        /// </summary>
        internal static double TurnedLaunchAdvanceSeconds(
            double rawAdvanceSeconds, double departPsiDeg, double launchBodyRotationPeriodSeconds)
        {
            double day = Math.Abs(launchBodyRotationPeriodSeconds);
            if (departPsiDeg == 0.0 || double.IsNaN(departPsiDeg) || double.IsInfinity(departPsiDeg)
                || !(day > 0.0) || double.IsInfinity(day))
                return rawAdvanceSeconds;
            double late = departPsiDeg / 360.0 * launchBodyRotationPeriodSeconds;
            double inner = (rawAdvanceSeconds - late) % day;
            return (inner + day) % day;
        }
    }
}
