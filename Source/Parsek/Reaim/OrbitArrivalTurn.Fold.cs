using System;
using System.Globalization;

namespace Parsek.Reaim
{
    /// <summary>Which windows may fold their Sun leg at a mid-course point.</summary>
    internal enum TransferFoldPolicy
    {
        /// <summary>One arc in every window.</summary>
        Never = 0,
        /// <summary>Only a window whose arrival one arc leaves at the planet's centre, so the ship
        /// would jump at the edge of its sphere of influence.</summary>
        WhereArrivalWouldJump = 1,
        /// <summary>Every window where the fold makes the largest corner of the leg smaller.</summary>
        WhereSmaller = 2,
    }

    /// <summary>
    /// The folded transfer of a turned window (docs/dev/plans/plan-reaim-transfer-plane.md, todo
    /// REAIM-TRANSFER-PLANE-KINK): <see cref="SolveShell"/> solves the window with one arc and then,
    /// where <see cref="ShellInputs.Fold"/> allows it, as two arcs folded at a mid-course point
    /// (<see cref="BrokenPlaneTransfer"/>), and keeps the one with the smaller largest corner. A
    /// window that keeps one arc returns that solve's own result unchanged, with
    /// <see cref="ShellResult.PlaneReason"/> naming why. Pure.
    /// </summary>
    internal static partial class OrbitArrivalTurn
    {
        /// <summary>THE SWITCH: what playback passes as <see cref="ShellInputs.Fold"/> for an
        /// arrival that stays in orbit (owner ruling 2026-12-22: a flight to a tilted planet may
        /// bend in mid-course where that makes the path smoother).</summary>
        internal const TransferFoldPolicy ShippedFoldPolicy = TransferFoldPolicy.WhereSmaller;

        /// <summary>The same for a landing, whose extra wait follows the folded leg's own psi.</summary>
        internal const TransferFoldPolicy ShippedLandingFoldPolicy = TransferFoldPolicy.WhereSmaller;

        /// <summary>A turned window whose every corner is at most this keeps one arc.</summary>
        internal const double KeepOneArcDeg = 5.0;

        /// <summary>The smallest mid-course corner that is stored as two segments. Two orbits every
        /// reader would merge (<see cref="TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay"/>)
        /// differ by at most 0.01 degree in each of three angles, so their planes and directions by
        /// at most 0.03 at the fold.</summary>
        internal const double MinFoldBendDeg = 0.05;

        // ---- why a window has one arc or two (ShellResult.PlaneReason) ----
        internal const string PlaneFoldOff = "fold-off";
        internal const string PlaneNoEntryState = "no-entry-state";
        internal const string PlaneSolver = "one-arc-solver";
        internal const string PlaneArrivalTurns = "arrival-turns";
        internal const string PlaneCornersSmall = "corners-small";
        internal const string PlaneNoFold = "no-fold";
        internal const string PlaneOneArcSmaller = "one-arc-smaller";
        internal const string PlaneFoldSmaller = "fold-smaller";
        internal const string PlaneFoldTurnsArrival = "fold-turns-arrival";

        /// <summary>A fold that one of the arrival gates refuses: <c>fold-</c> and that gate's own
        /// reason.</summary>
        internal static string FoldGateReason(string gateReason)
        {
            return "fold-" + gateReason;
        }

        /// <summary>
        /// The window's leg: one arc (<see cref="SolveOneArc"/>), or folded where the policy allows
        /// it and it is better. Corners are up/down angles no turn about the pole removes: at the
        /// launch planet |latitude of the departure v-infinity - recorded exit latitude| (left out
        /// when the recorded exit is not given), at the target the same against the recorded entry,
        /// and the bend at the fold. A one-arc leg that does not turn the arrival counts as the
        /// largest corner there is. Pure.
        /// </summary>
        internal static ShellResult SolveShell(in ShellInputs i)
        {
            ShellResult one = SolveOneArc(i, out Vector3d v1Drawn, out Vector3d v2Drawn);
            one.MidDeg = 0.0;
            one.FoldUT = double.NaN;
            one.DepartDeg = LatitudeGap(v1Drawn - i.LaunchVelocity, i.ExitVel);
            one.ArriveDeg = LatitudeGap(v2Drawn - i.TargetVel, EntryVelAt(i, one.PsiDeg));

            one.PlaneReason = KeepOneArcReason(i.Fold, one);
            if (one.PlaneReason != null)
                return one;
            if (!TryFold(i, one, out ShellResult folded, out string refusal))
            {
                return KeptAsOneArc(one, refusal);
            }
            if (one.Turned && !(LargestCorner(folded) < LargestCorner(one)))
            {
                one.PlaneReason = PlaneOneArcSmaller;
                return one;
            }
            folded.PlaneReason = one.Turned ? PlaneFoldSmaller : PlaneFoldTurnsArrival;
            folded.OneArcReason = one.Reason;
            return folded;
        }

        /// <summary>
        /// The one line per window that says how many arcs its Sun leg has and why: legs, reason,
        /// the fold instant (live time at the window's departure) and the corners in mid-course, at
        /// the target and at the launch planet, in degrees. A window that never reached the solve
        /// (an arrival the turn does not cover, a park round the Sun, another flight time) has one
        /// arc, its arrival's reason and no numbers. Pure.
        /// </summary>
        internal static string FormatTransferPlaneLine(string memberId, long window, in ShellResult r, string arriveDecline)
        {
            var ic = CultureInfo.InvariantCulture;
            bool solved = !string.IsNullOrEmpty(r.PlaneReason);
            Func<double, string, string> f = (v, format) => (solved ? v : double.NaN).ToString(format, ic);
            return "transfer plane: member=" + memberId + " window=" + window.ToString(ic)
                + " legs=" + (r.Folded ? "two" : "one")
                + " reason=" + (solved ? r.PlaneReason : arriveDecline)
                + " foldUT=" + f(r.FoldUT, "F1") + " mid=" + f(r.MidDeg, "F2")
                + " arrive=" + f(r.ArriveDeg, "F2") + " depart=" + f(r.DepartDeg, "F2");
        }

        // Null when the fold is to be tried, else why the one-arc answer stands.
        private static string KeepOneArcReason(TransferFoldPolicy policy, in ShellResult one)
        {
            if (policy == TransferFoldPolicy.Never)
                return PlaneFoldOff;
            if (one.Reason == ReasonEntryState)
                return PlaneNoEntryState;
            if (one.Reason == ReasonSolver)
                return PlaneSolver;
            if (!one.Turned)
                return null;
            if (policy == TransferFoldPolicy.WhereArrivalWouldJump)
                return PlaneArrivalTurns;
            return LargestCorner(one) <= KeepOneArcDeg ? PlaneCornersSmall : null;
        }

        /// <summary>Test-only: such an arc jumps where it arrives, as an arc that cannot be turned for another reason
        /// does.</summary>
        internal static bool LeavesSteepArcsForTesting;

        /// <summary>True when no arc is less steep than the one refused as too steep: the best fold bends by next to
        /// nothing. Laid flat it would miss where the ship comes in, so it is turned after all. Pure.</summary>
        internal static bool IsTheLeastSteep(string oneArcReason, string foldRefusal)
            => oneArcReason == ReasonTiltRepin && foldRefusal == ReaimSegmentAssembler.FoldTooSmall && !LeavesSteepArcsForTesting;

        /// <summary>True when such an arc was refused before it was solved, because the straight line between the centres
        /// comes in steeper than <see cref="MaxVinfLatitudeDeg"/>. It is then solved with every gate of a turned way in
        /// (<see cref="OrbitDepartureTurn.Inputs.SteepArrival"/>). Pure.</summary>
        internal static bool IsTheLeastSteepUnsolved(string oneArcReason, string foldRefusal)
            => oneArcReason == ReasonVinfLatitude && foldRefusal == ReaimSegmentAssembler.FoldTooSmall && !LeavesSteepArcsForTesting;

        /// <summary>The one-arc answer of a window whose fold is refused, turned where there is none less steep
        /// (<see cref="IsTheLeastSteep"/>). The tilt is the last thing one arc is asked (<see cref="SolveOneArc"/>), so
        /// everything else fits. Pure.</summary>
        internal static ShellResult KeptAsOneArc(ShellResult one, string refusal)
        {
            one.PlaneReason = refusal;
            if (IsTheLeastSteep(one.Reason, refusal))
            {
                one.Turned = true;
                one.Reason = one.Detail = null;
            }
            return one;
        }

        // NaN (no recorded state to compare with) is left out of the largest corner.
        internal static double LargestCorner(in ShellResult r)
        {
            return LargestCorner(r.MidDeg, r.ArriveDeg, r.DepartDeg);
        }

        internal static double LargestCorner(double midDeg, double arriveDeg, double departDeg)
        {
            double worst = midDeg;
            if (arriveDeg > worst) worst = arriveDeg;
            if (departDeg > worst) worst = departDeg;
            return worst;
        }

        // The recorded arrival's velocity after its turn, for its latitude alone: a turn about the pole keeps that, so
        // it is left out there.
        private static Vector3d EntryVelAt(in ShellInputs i, double psiDeg)
            => i.ArrivalAxis == Vector3d.zero || double.IsNaN(psiDeg)
                ? i.EntryVel : RotateAbout(i.ArrivalAxis, i.EntryVel, psiDeg);

        internal static double LatitudeGap(Vector3d vinf, Vector3d recorded)
        {
            return TryBearing(vinf, out _, out double a) && TryBearing(recorded, out _, out double b)
                ? Math.Abs(a - b)
                : double.NaN;
        }

        // The folded solve: the hinge once on the centre points, then the usual shell passes with
        // its direction held (it cannot hop between passes), then the arrival gates of one arc and,
        // where the departure turns too, its gates. The tilt rule does not apply: its subject, one
        // steep plane, is what the fold removes. f starts as a copy of one.
        internal static bool TryFold(in ShellInputs i, in ShellResult one, out ShellResult f, out string refusal)
        {
            f = one;
            double latestFold = i.LatestFoldSeconds ?? double.PositiveInfinity;
            Vector3d sweepNormal = Vector3d.Cross(i.R1, i.LaunchVelocity) * (i.Prograde ? 1.0 : -1.0);
            // About a tilted axis the way in stands higher or lower with each turn.
            double entryLatitude = 0.0;
            if (!TryBearing(i.ArrivalAxis, i.EntryVel, out double entryVelBearing, out _)
                || !TryBearing(EntryVelAt(i, i.FixedPsiDeg ?? one.PsiDeg), out _, out entryLatitude)
                || !BrokenPlaneTransfer.TryChooseHinge(i.Solver, i.Mu, i.R1, i.TargetPos, i.TofSeconds,
                    sweepNormal, i.TargetVel, entryLatitude, out BrokenPlaneTransfer.Choice hinge, latestFold, i.MayLeave)
                || !TryBearing(i.ArrivalAxis, hinge.Legs.V2 - i.TargetVel, out double centreBearing, out double centreLat))
            {
                refusal = PlaneNoFold;
                return false;
            }
            if (!i.ToCentre && !i.FixedPsiDeg.HasValue && Math.Abs(centreLat) > MaxVinfLatitudeDeg)
            {
                refusal = FoldGateReason(ReasonVinfLatitude);
                return false;
            }

            double exitBearing = 0.0, psiD = 0.0, psiDBuilt = 0.0;
            if (i.TurnDeparture)
            {
                if (!TryBearing(i.ExitVel, out exitBearing, out _)
                    || !TryBearing(hinge.Legs.V1 - i.LaunchVelocity, out double departBearing, out double departLat)
                    || Math.Abs(departLat) > DepartureGates.MaxVinfLatitudeDeg)
                {
                    refusal = FoldGateReason(DepartureGates.ReasonVinfLatitude);
                    return false;
                }
                psiD = i.ExitFixed ? 0.0 : Wrap180(departBearing - exitBearing);
            }

            double psi = ArrivalPsi(i, centreBearing, entryVelBearing), psiBuilt = psi;
            f.CentreVinfLatitudeDeg = centreLat;
            f.FirstPsiDeg = psi;
            Vector3d r1 = i.R1, r2 = i.TargetPos;
            BrokenPlaneTransfer.Legs legs = hinge.Legs;
            for (int pass = 0; pass < ShellPasses; pass++)
            {
                psiBuilt = psi;
                r2 = i.ToCentre ? i.TargetPos : i.TargetPos + RotateAbout(i.ArrivalAxis, i.EntryPos, psiBuilt);
                psiDBuilt = psiD;
                if (i.TurnDeparture)
                    r1 = i.R1 + RotateAboutPole(i.ExitPos, psiDBuilt);
                if (!BrokenPlaneTransfer.TrySolve(i.Solver, i.Mu, r1, r2, i.TofSeconds, sweepNormal,
                        hinge.HingeDir, out legs, i.MayLeave)
                    || !TryBearing(i.ArrivalAxis, legs.V2 - i.TargetVel, out double b, out _))
                {
                    refusal = FoldGateReason(ReasonSolver);
                    return false;
                }
                psi = ArrivalPsi(i, b, entryVelBearing);
                f.LastStepDeg = Math.Abs(Wrap180(psi - psiBuilt));
                if (!i.TurnDeparture)
                    continue;
                if (!TryBearing(legs.V1 - i.LaunchVelocity, out double d, out _))
                {
                    refusal = FoldGateReason(DepartureGates.ReasonVinfLatitude);
                    return false;
                }
                psiD = i.ExitFixed ? 0.0 : Wrap180(d - exitBearing);
            }
            if (!(legs.HingeSeconds < latestFold))
            {
                refusal = ReaimSegmentAssembler.FoldOutsideLeg;
                return false;
            }
            if (legs.BendDeg < MinFoldBendDeg)
            {
                refusal = ReaimSegmentAssembler.FoldTooSmall;
                return false;
            }
            double foldUT = i.DepartureUT + legs.HingeSeconds;
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreate(r1.xzy, legs.V1.xzy, i.Mu, i.DepartureUT, out var first)
                || !BallisticExtrapolator.TwoBodyOrbit.TryCreate(legs.HingePos.xzy, legs.HingeVelOut.xzy, i.Mu, foldUT, out var second)
                || ReaimTransferSynthesizer.GoesAgainst(sweepNormal, r1, legs.V1)
                || ReaimTransferSynthesizer.GoesAgainst(sweepNormal, legs.HingePos, legs.HingeVelOut))
            {
                refusal = FoldGateReason(ReasonSolver);
                return false;
            }

            f.PsiDeg = psiBuilt;
            f.R2 = r2;
            f.StartPos = r1;
            f.DepartPsiDeg = psiDBuilt;
            f.DepartStepDeg = Math.Abs(Wrap180(psiD - psiDBuilt));
            f.V1 = legs.V1;
            f.V2 = legs.V2;
            f.IncDeg = second.Inclination * 180.0 / Math.PI;
            f.Tilt = ReaimTransferSynthesizer.TiltDisposition.Noop;
            f.RepinPlaneAngleDeg = double.NaN;
            f.EndpointGapMeters = (second.GetPositionAtUT(i.DepartureUT + i.TofSeconds).xzy - r2).magnitude;
            f.InboundDot = InboundAt(i, psiBuilt, legs.V2);
            if (!i.ToCentre && !(f.InboundDot < 0.0))
            {
                refusal = FoldGateReason(ReasonNotInbound);
                return false;
            }
            f.MinEntryRadiusRatio = MinEntryRatio(i, first, second, foldUT);
            if (!i.ToCentre && f.MinEntryRadiusRatio < 1.0 - InsideRadiusMargin)
            {
                refusal = FoldGateReason(ReasonInsideEntryRadius);
                return false;
            }
            f.MinExitRadiusRatio = double.NaN;
            if (i.TurnDeparture)
            {
                if (!(Vector3d.Dot(r1 - i.R1, legs.V1 - i.LaunchVelocity) > 0.0))
                {
                    refusal = FoldGateReason(DepartureGates.ReasonNotOutbound);
                    return false;
                }
                f.MinExitRadiusRatio = DepartureGates.MinExitRatio(first, second, foldUT,
                    i.DepartureUT, i.TofSeconds, i.LaunchPositionAtUT, i.ExitPos.magnitude);
                if (f.MinExitRadiusRatio < 1.0 - DepartureGates.OutsideRadiusMargin)
                {
                    refusal = FoldGateReason(DepartureGates.ReasonInsideExitRadius);
                    return false;
                }
            }

            f.Turned = true;
            f.Reason = null;
            f.Detail = null;
            f.Folded = true;
            f.FoldUT = foldUT;
            f.HingePos = legs.HingePos;
            f.HingeVelOut = legs.HingeVelOut;
            f.MidDeg = legs.BendDeg;
            f.DepartDeg = LatitudeGap(legs.V1 - i.LaunchVelocity, i.ExitVel);
            f.ArriveDeg = LatitudeGap(legs.V2 - i.TargetVel, EntryVelAt(i, psiBuilt));
            refusal = null;
            return true;
        }

        /// <summary>Null when a solved leg reaches the point of the edge where an arrival turned by
        /// <paramref name="psiDeg"/> begins from outside: it comes in there, and stays outside the recorded
        /// entry radius before it. Else <see cref="ReasonNotInbound"/> or
        /// <see cref="ReasonInsideEntryRadius"/>. For one arc. Pure.</summary>
        internal static string EntryRefusal(in ShellInputs i, double psiDeg, Vector3d v2,
            in BallisticExtrapolator.TwoBodyOrbit conic)
        {
            if (!(InboundAt(i, psiDeg, v2) < 0.0))
                return ReasonNotInbound;
            return MinEntryRatio(i, conic, conic, double.NaN) < 1.0 - InsideRadiusMargin
                ? ReasonInsideEntryRadius : null;
        }

        // dot(turned entry direction, arrival v-infinity direction); below 0 = inbound.
        private static double InboundAt(in ShellInputs i, double psiDeg, Vector3d v2)
        {
            Vector3d vinf = v2 - i.TargetVel;
            double vinfMag = vinf.magnitude;
            return vinfMag > 0.0
                ? Vector3d.Dot(RotateAbout(i.ArrivalAxis, i.EntryPos, psiDeg) / i.EntryPos.magnitude, vinf / vinfMag)
                : double.NaN;
        }

        // Closest sampled approach of the last fifth of the leg over |rEntry|; the arc drawn at the
        // sample's own time is the one measured (both the same conic for one arc).
        private static double MinEntryRatio(in ShellInputs i, in BallisticExtrapolator.TwoBodyOrbit first,
            in BallisticExtrapolator.TwoBodyOrbit second, double foldUT)
        {
            double minRatio = double.PositiveInfinity;
            if (i.TargetPositionAtUT == null)
                return minRatio;
            double entryRadius = i.EntryPos.magnitude;
            double span = InsideRadiusSampleFraction * i.TofSeconds;
            double t0 = i.DepartureUT + i.TofSeconds - span;
            for (int k = 0; k < InsideRadiusSamples; k++)
            {
                double t = t0 + span * k / InsideRadiusSamples;
                double d = ((t < foldUT ? first : second).GetPositionAtUT(t).xzy - i.TargetPositionAtUT(t)).magnitude;
                double ratio = d / entryRadius;
                if (ratio < minRatio)
                    minRatio = ratio;
            }
            return minRatio;
        }
    }
}
