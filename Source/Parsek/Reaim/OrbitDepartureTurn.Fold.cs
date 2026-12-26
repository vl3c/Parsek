using System;

namespace Parsek.Reaim
{
    internal static partial class OrbitDepartureTurn
    {
        /// <summary>Two arcs turn this window's departure, which one arc leaves unturned.</summary>
        internal const string PlaneFoldTurnsDeparture = "fold-turns-departure";

        /// <summary>
        /// The window with both of its ends turned and, where that is better, its Sun leg folded in
        /// mid-course (step T5 of docs/dev/plans/plan-reaim-transfer-plane.md): <see cref="Solve"/>'s
        /// one arc first, then <see cref="OrbitArrivalTurn"/>'s folded solve from the turned SOI exit
        /// to the turned SOI entry. The fold is drawn when it turns an end one arc leaves unturned, or
        /// when its largest corner is smaller and one arc's is over
        /// <see cref="OrbitArrivalTurn.KeepOneArcDeg"/>. Anything else returns the one-arc answer
        /// unchanged with <see cref="Result.PlaneReason"/> naming why: a window that cannot fold never
        /// loses its departure turn. Pure.
        /// </summary>
        internal static Result SolveJoint(in Inputs i)
        {
            Result one = Solve(i);
            one.FoldUT = double.NaN;
            one.DepartDeg = one.Turned ? OrbitArrivalTurn.LatitudeGap(one.V1 - i.LaunchVel, i.ExitVel) : double.NaN;
            one.ArriveDeg = one.Turned && one.ArrivalTurned
                ? OrbitArrivalTurn.LatitudeGap(one.V2 - i.TargetVel, i.ArrivalAxis == Vector3d.zero ? i.EntryVel
                    : OrbitArrivalTurn.RotateAbout(i.ArrivalAxis, i.EntryVel, one.ArrivePsiDeg))
                : double.NaN;
            if (!i.ArrivalMayTurn || one.Reason == ReasonExitState || i.Solver == null)
                return one;
            bool bothTurn = one.Turned && one.ArrivalTurned;
            double oneCorner = OrbitArrivalTurn.LargestCorner(0.0, one.ArriveDeg, one.DepartDeg);
            if (i.Fold == TransferFoldPolicy.Never)
                one.PlaneReason = OrbitArrivalTurn.PlaneFoldOff;
            else if (one.ArrivalTurned && i.Fold == TransferFoldPolicy.WhereArrivalWouldJump)
                one.PlaneReason = OrbitArrivalTurn.PlaneArrivalTurns;
            else if (bothTurn && oneCorner <= OrbitArrivalTurn.KeepOneArcDeg)
                one.PlaneReason = OrbitArrivalTurn.PlaneCornersSmall;
            if (one.PlaneReason != null)
                return one;

            var shell = new OrbitArrivalTurn.ShellInputs
            {
                Mu = i.Mu, R1 = i.LaunchPos, LaunchVelocity = i.LaunchVel, DepartureUT = i.DepartureUT,
                TofSeconds = i.TofSeconds, Prograde = i.Prograde, TargetPos = i.TargetPos, TargetVel = i.TargetVel,
                EntryPos = i.EntryPos, EntryVel = i.EntryVel, ArrivalAxis = i.ArrivalAxis, TargetPositionAtUT = i.TargetPositionAtUT,
                Solver = i.Solver, ExitVel = i.ExitVel, Fold = i.Fold, LatestFoldSeconds = i.LatestFoldSeconds, MayLeave = i.MayLeave,
                TurnDeparture = true, ExitFixed = i.ExitFixed, FixedPsiDeg = i.ArriveFixedPsiDeg, ExitPos = i.ExitPos, LaunchPositionAtUT = i.LaunchPositionAtUT,
            };
            if (!OrbitArrivalTurn.TryFold(shell, default(OrbitArrivalTurn.ShellResult),
                    out OrbitArrivalTurn.ShellResult f, out string refusal))
            {
                one.PlaneReason = refusal;
                return one;
            }
            if (bothTurn && !(OrbitArrivalTurn.LargestCorner(f.MidDeg, f.ArriveDeg, f.DepartDeg) < oneCorner))
            {
                one.PlaneReason = OrbitArrivalTurn.PlaneOneArcSmaller;
                return one;
            }

            Result r = one;
            r.Turned = r.ArrivalTurned = r.Folded = true;
            r.Reason = r.Detail = null;
            r.PlaneReason = bothTurn ? OrbitArrivalTurn.PlaneFoldSmaller
                : one.Turned ? OrbitArrivalTurn.PlaneFoldTurnsArrival : PlaneFoldTurnsDeparture;
            r.DepartPsiDeg = f.DepartPsiDeg;
            r.ArrivePsiDeg = f.PsiDeg;
            r.DepartStepDeg = f.DepartStepDeg;
            r.ArriveStepDeg = f.LastStepDeg;
            r.R1 = f.StartPos;
            r.V1 = f.V1;
            r.R2 = r.EndPos = f.R2;
            r.V2 = f.V2;
            r.ResidualDeg = AngleDeg(OrbitArrivalTurn.RotateAboutPole(i.ExitVel, f.DepartPsiDeg), f.V1 - i.LaunchVel);
            r.MinExitRadiusRatio = f.MinExitRadiusRatio;
            r.EndMissSoi = (f.R2 - i.TargetPos).magnitude / i.TargetSoi;
            r.FoldUT = f.FoldUT;
            r.HingePos = f.HingePos;
            r.HingeVelOut = f.HingeVelOut;
            r.MidDeg = f.MidDeg;
            r.ArriveDeg = f.ArriveDeg;
            r.DepartDeg = f.DepartDeg;
            return r;
        }

        /// <summary>How much the ship of a turned window changes course where the drawn pieces meet: at the edge it
        /// leaves by, at the fold, and at the edge it comes in by, m/s. Pure.</summary>
        internal static double BendMetersPerSecond(in Inputs i, in Result r)
        {
            Vector3d leaves = r.V1 - i.LaunchVel - OrbitArrivalTurn.RotateAboutPole(i.ExitVel, r.DepartPsiDeg);
            Vector3d comesIn = r.V2 - i.TargetVel
                - OrbitArrivalTurn.RotateAboutPole(i.EntryVel, r.ArrivalTurned ? r.ArrivePsiDeg : 0.0);
            double fold = r.Folded ? 2.0 * r.HingeVelOut.magnitude * Math.Sin(r.MidDeg * Math.PI / 360.0) : 0.0;
            return leaves.magnitude + fold + comesIn.magnitude;
        }
    }
}
