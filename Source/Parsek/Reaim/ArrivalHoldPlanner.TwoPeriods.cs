using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    internal static partial class ArrivalHoldPlanner
    {
        /// <summary>The hold that waits for one moon alone, by its round of <paramref name="lapSeconds"/>: that of a
        /// flight to a moon of a moon whose ships are aimed at the two of them, in the place of the one that waits
        /// for both, or of a flight down to a moon that turns by itself. <paramref name="arrivalShiftSeconds"/>: how much later than recorded the first launch
        /// arrives. None on numbers that make no wait. Pure.</summary>
        internal static ArrivalHoldResult HoldForOneMoon(
            double recordedArrivalUT, double arrivalShiftSeconds, double lapSeconds)
        {
            ArrivalHoldResult hold = ArrivalHoldResult.None;
            double wait = WholePeriodWhenAligned(GhostPlaybackLogic.ComputeArrivalAlignHoldSeconds(
                recordedArrivalUT, recordedArrivalUT + arrivalShiftSeconds, lapSeconds), lapSeconds);
            if (!(wait > 0.0) || double.IsInfinity(wait))
                return hold;
            hold.HoldSeconds = wait;
            hold.HoldAtUT = recordedArrivalUT;
            hold.AlignPeriodSeconds = lapSeconds;
            hold.Applied = true;
            hold.IsConfigHold = true;
            hold.ConfigMoonCount = 1;
            return hold;
        }

        /// <summary>
        /// The moon hold for a set whose configuration never comes back often enough for one fixed wait, but
        /// which is only TWO periods (a moon of a moon and the moon it goes round; two moons): each launch
        /// waits for the tighter one exactly, then whole periods of it until the other is within its
        /// tolerance. It is the per-launch search the landing and station pair uses, so nothing adds up from
        /// one launch to the next. False when the set is not two periods or no launch-independent budget
        /// covers them; the caller keeps its own refusal. Pure.
        /// </summary>
        internal static bool TryComputeTwoPeriodMoonHold(
            IReadOnlyList<PhaseConstraint> participants, double[] tolerances, int anchorIdx, int maxWholePeriods,
            double recordedArrivalUT, double liveEntryUT, int moonCount, out ArrivalHoldResult hold)
        {
            hold = ArrivalHoldResult.None;
            double first = participants[anchorIdx].PeriodSeconds;
            double second = double.NaN, tolerance = double.PositiveInfinity;
            for (int i = 0; i < participants.Count; i++)
            {
                double period = participants[i].PeriodSeconds;
                if (IsSamePeriod(period, first))
                    continue;
                if (!double.IsNaN(second) && !IsSamePeriod(period, second))
                    return false;
                second = period;
                tolerance = System.Math.Min(tolerance, tolerances[i]);
            }
            // One period of the budget is the wait for the first moon itself.
            int budget = System.Math.Min(maxWholePeriods - 1, DestinationArrivalSolver.MaxJointHoldWholePeriods);
            if (double.IsNaN(second) || budget <= 0)
                return false;
            // Some whole number of its periods always brings the other within half a period: take that where the
            // sphere is wider still, so the ship is drawn into it no further off than it must be.
            double nearest = System.Math.Min(tolerance, 0.5 * first);
            DestinationArrivalSolver.JointHoldLatticePlan lattice =
                DestinationArrivalSolver.PlanJointHoldLattice(first, second, nearest, budget);
            if (lattice.Feasible)
                tolerance = nearest;
            else
                lattice = DestinationArrivalSolver.PlanJointHoldLattice(first, second, tolerance, budget);
            if (!lattice.Feasible)
                return false;

            double w0 = WholePeriodWhenAligned(
                GhostPlaybackLogic.ComputeArrivalAlignHoldSeconds(recordedArrivalUT, liveEntryUT, first), first);
            if (!(w0 > 0.0) || double.IsInfinity(w0))
                return false;
            hold.HoldSeconds = w0;
            hold.HoldAtUT = recordedArrivalUT;
            hold.AlignPeriodSeconds = first;
            hold.Applied = true;
            hold.IsJointHold = true;
            hold.JointSecondaryPeriodSeconds = second;
            hold.JointSecondaryToleranceSeconds = tolerance;
            hold.JointMaxWholeHoldPeriods = budget;
            hold.ConfigMoonCount = moonCount;
            if (!MissionPeriodicity.SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Verbose("ReaimArrival",
                    "two-period moon hold engage participants=" + DescribeParticipants(participants) +
                    " exact=" + (participants[anchorIdx].BodyName ?? "?") + " P=" + first.ToString("R", ic) +
                    "s other P=" + second.ToString("R", ic) + "s tol=" + tolerance.ToString("F1", ic) +
                    "s worstRun=" + lattice.WorstMissRun.ToString(ic) + " budget=" + budget.ToString(ic));
            }
            return true;
        }

        private static bool IsSamePeriod(double a, double b)
            => System.Math.Abs(a - b) <= DestinationArrivalSolver.PeriodEqualityRelTolerance * System.Math.Max(1.0, b);
    }
}
