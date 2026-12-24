using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The live half of <see cref="LandingAim"/>: a looped direct landing whose window turns its way in to
    /// the landing place, so nothing waits at the edge of the target's sphere. The path round the Sun is
    /// asked to end where the turned way in begins; a window it cannot reach from outside keeps the path
    /// solved to meet its own arrival, which ends on the edge, and the way in begins elsewhere on it.
    /// </summary>
    internal sealed partial class ReaimPlaybackResolver
    {
        /// <summary>A path to the turned way in that is too steep (<see cref="LandingAim.IsTooSteep"/>).</summary>
        private const string ReasonSteep = "steeper-path";

        // launchBody null: the path starts from a burn round the Sun.
        private static LandingAim.Window DecideLandingWindow(in ReaimMissionPlan plan, long window,
            CelestialBody launchBody, CelestialBody targetBody, bool met, in LiveShell shell)
            => LandingAim.DecideWindow(plan.LandingHold, window, met, shell.Shell.PsiDeg, shell.Inputs,
                t => targetBody.orbit.getOrbitalVelocityAtUT(t).xzy, EndAt(launchBody), EndAt(targetBody));

        private static LandingAim.End EndAt(CelestialBody body)
            => body == null ? default(LandingAim.End) : new LandingAim.End { Mu = body.gravParameter, Radius = body.Radius };

        // The window solved to the turned way in, launch side included. True: every ref is replaced and the
        // solve's lines are written. False: nothing is touched and why says what refused it.
        private static bool TryAimAtTurnedEntry(
            string memberId, long windowIndex, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, CelestialBody launchBody, CelestialBody targetBody,
            double departureUT, double tofSeconds, bool prograde, int usedCandidateIndex,
            bool hasDepartureOverride, bool centreTiltRepinned, double psiDeg,
            ref string arriveDecline, ref LiveShell shell, ref Orbit transferOrbit, ref double arrivalTurnDeg,
            ref double soiEntryUT, ref double departureTurnDeg, out string engagedLine, out double cornerDeg, out string why)
        {
            engagedLine = null;
            cornerDeg = double.NaN;
            why = TrySolveOrbitArrivalShell(memberId, windowIndex, plan, launchBody, targetBody, departureUT,
                tofSeconds, prograde, usedCandidateIndex, hasDepartureOverride, centreTiltRepinned,
                out LiveShell aimed, psiDeg);
            if (why != null)
                return false;
            cornerDeg = CornerAt(aimed, psiDeg);

            string decline = null;
            Orbit transfer = aimed.First;
            double chainDeg = psiDeg, entryUT = departureUT + tofSeconds, launchDeg = departureTurnDeg;
            var lines = new List<ParsekLog.CapturedLine>();
            string engaged;
            using (ParsekLog.CaptureScope(lines))
                engaged = ApplyDepartureTurn(memberId, windowIndex, plan, schedule, launchBody, targetBody,
                    departureUT, tofSeconds, prograde, usedCandidateIndex, centreTiltRepinned, ref decline,
                    ref aimed, ref transfer, ref chainDeg, ref entryUT, ref launchDeg, psiDeg);
            // A departure this window would turn otherwise is not given up for the arrival.
            if (aimed.DepartureDecline != null && OrbitDepartureTurn.IsSwitchOn
                && OrbitDepartureTurn.DeclineWindowBeforeSolve(plan, windowIndex) == null)
                why = "departure-" + aimed.DepartureDecline;
            else if (decline != null)
                why = decline;
            else if (LandingAim.IsTooSteep(OrbitArrivalTurn.LargestCorner(aimed.Shell),
                         arriveDecline == null, OrbitArrivalTurn.LargestCorner(shell.Shell)))
                why = ReasonSteep;
            if (why != null)
                return false;

            ParsekLog.Replay(lines);
            arriveDecline = null;
            shell = aimed;
            transferOrbit = transfer;
            arrivalTurnDeg = psiDeg;
            soiEntryUT = entryUT;
            departureTurnDeg = launchDeg;
            engagedLine = engaged;
            return true;
        }

        // The same for a flight aimed from its burn round the Sun, which has no launch side to solve.
        private static bool TryAimFromBurn(
            IReadOnlyList<OrbitSegment> memberSegments, in ReaimMissionPlan plan, double tofSeconds,
            CelestialBody launchBody, CelestialBody targetBody, double burnUT, in KeptLegFlight flight,
            double psiDeg, ref LiveShell shell, out double cornerDeg, out string why)
        {
            cornerDeg = double.NaN;
            why = SolveFromBurn(memberSegments, plan, tofSeconds, launchBody, targetBody, burnUT, flight,
                out LiveShell aimed, psiDeg);
            if (why == null && LandingAim.IsTooSteep(
                    OrbitArrivalTurn.LargestCorner(aimed.Shell), true, OrbitArrivalTurn.LargestCorner(shell.Shell)))
                why = ReasonSteep;
            if (why == null && KeptFirstLeg.BendsTooFar(
                    KeptFirstLeg.BendDegrees(flight.BurnVel, aimed.Shell.V1), flight.RecordedBurnTurnDeg))
                why = KeptFirstLeg.ReasonBurnTurn;
            if (why != null)
                return false;
            cornerDeg = CornerAt(aimed, psiDeg);
            shell = aimed;
            return true;
        }

        // A window that got no new path round the Sun, on a unit that leaves its launches no room to wait
        // (LandingTurnHold.Terms.EveryWindowTurns): the recorded segments with the way in turned to its ground.
        // Null for every other unit, whose clock waits such a window out.
        private static List<OrbitSegment> TurnOnlyTheWayIn(string memberId, IReadOnlyList<OrbitSegment> memberSegments,
            in ReaimMissionPlan plan, long window, ref double arrivalTurnDeg)
        {
            if (!plan.LandingHold.EveryWindowTurns || !ShouldSolveLandingTurn(plan) || memberSegments == null)
                return null;
            double psi = plan.LandingHold.GroundTurn(window);
            List<OrbitSegment> turned = ReaimSegmentAssembler.TurnArrivalChain(
                memberSegments, plan.TargetBody, plan.RecordedArrivalUT, psi);
            if (turned == null)
                return null;
            arrivalTurnDeg = psi;
            ParsekLog.Info("Reaim", LandingAim.FormatLine(memberId, window, LandingWay.KeepsRecordedPath, psi,
                plan.LandingHold.HoldSeconds(window, psi), double.NaN, double.NaN, "no-path"));
            return turned;
        }

        private static double CornerAt(in LiveShell shell, double psiDeg)
            => LandingAim.CornerDegrees(shell.Inputs.EntryVel, psiDeg, shell.Shell.V2 - shell.Inputs.TargetVel);

        private static void LogLandingWindow(string memberId, long window, in ReaimMissionPlan plan,
            in LandingAim.Window landing, bool aimed, bool met, double turnDeg, double cornerDeg, in LiveShell shell, string why)
        {
            if (!plan.LandingHold.Usable)
                return;
            LandingWay way = !landing.TurnsTheWayIn ? LandingWay.WaitAtEdge
                : aimed ? LandingWay.AimedAtTurnedEntry
                : met ? LandingWay.JumpsAtEdge : LandingWay.JumpsFromCentre;
            ParsekLog.Info("Reaim", LandingAim.FormatLine(memberId, window, way, turnDeg,
                plan.LandingHold.HoldSeconds(window, turnDeg), landing.AimCost,
                double.IsNaN(cornerDeg) ? CornerAt(shell, turnDeg) : cornerDeg, why));
        }
    }
}
