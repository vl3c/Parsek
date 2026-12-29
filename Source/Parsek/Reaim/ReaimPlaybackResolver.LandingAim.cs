using System.Collections.Generic;
using System.Linq;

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
            => plan.LandingHold.WaitSecondsOf != null && plan.PassedMoons == null ? new LandingAim.Window { Limits = plan.LandingHold.Limits }
                : plan.LandingHold.WaitsInOrbit
                ? new LandingAim.Window
                {
                    // The wait comes after the way in, so that one is turned to nothing but its own path. One without
                    // a path to the edge jumps there.
                    TurnsTheWayIn = !met, PsiDeg = NextToNoTurnDeg, AimCost = double.NaN, Limits = plan.LandingHold.Limits,
                    WaitSeconds = plan.LandingHold.HoldSeconds(window, met ? shell.Shell.PsiDeg : NextToNoTurnDeg),
                }
                : LandingAim.DecideWindow(plan.LandingHold, window, met, shell.Shell.PsiDeg, shell.Inputs,
                t => targetBody.orbit.getOrbitalVelocityAtUT(t).xzy, EndAt(launchBody), EndAt(targetBody));

        private static TripCost.End EndAt(CelestialBody body)
            => body == null ? default(TripCost.End) : new TripCost.End { Mu = body.gravParameter, Radius = body.Radius };

        // The window solved to the turned way in, launch side included (no psiDeg: to the way in turned to meet
        // the path). True: every ref is replaced and the solve's lines are written. False: nothing is touched
        // and why says what refused it.
        private static bool TryAimAtTurnedEntry(
            string memberId, long windowIndex, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, CelestialBody launchBody, CelestialBody targetBody,
            double departureUT, double tofSeconds, bool prograde, int usedCandidateIndex,
            bool hasDepartureOverride, bool centreTiltRepinned, double? psiDeg,
            ref string arriveDecline, ref LiveShell shell, ref Orbit transferOrbit, ref double arrivalTurnDeg,
            ref double soiEntryUT, ref double departureTurnDeg, out string engagedLine, out double cornerDeg, out string why)
        {
            engagedLine = null;
            cornerDeg = double.NaN;
            if (IsOutOfReachOfItsMoon(plan, windowIndex, psiDeg, out why))
                return false;
            why = TrySolveOrbitArrivalShell(memberId, windowIndex, plan, launchBody, targetBody, departureUT,
                tofSeconds, prograde, usedCandidateIndex, hasDepartureOverride, centreTiltRepinned,
                out LiveShell aimed, psiDeg);
            if (why != null)
                return false;

            string decline = null;
            Orbit transfer = aimed.First;
            double chainDeg = psiDeg ?? aimed.Shell.PsiDeg, entryUT = departureUT + tofSeconds, launchDeg = departureTurnDeg;
            var lines = new List<ParsekLog.CapturedLine>();
            string engaged;
            using (ParsekLog.CaptureScope(lines))
                engaged = ApplyDepartureTurn(memberId, windowIndex, plan, schedule, launchBody, targetBody,
                    departureUT, tofSeconds, prograde, usedCandidateIndex, centreTiltRepinned, ref decline,
                    ref aimed, ref transfer, ref chainDeg, ref entryUT, ref launchDeg, psiDeg);
            // A departure this window would turn otherwise is not given up for the arrival. One that stays on a
            // whole orbit of its moon turns with neither path.
            if (aimed.DepartureDecline != null && OrbitDepartureTurn.IsSwitchOn
                && OrbitDepartureTurn.DeclineWindowBeforeSolve(plan, windowIndex) == null
                && schedule.MoonLaunch?.Turns?.For(windowIndex).Decline == null)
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
            arrivalTurnDeg = psiDeg ?? chainDeg;
            cornerDeg = CornerAt(aimed, arrivalTurnDeg);
            soiEntryUT = entryUT;
            departureTurnDeg = launchDeg;
            engagedLine = engaged;
            return true;
        }

        // The window solved to arrive when its landing place has come round: later than the loop clock's
        // arrival by that clock's own hold of the window, so the landing keeps its time. The hold follows the
        // turn of the way in, and the turn hardly follows the hold (a degree or so in a target day), so the
        // path is solved once to find the turn and once more for the hold that goes with it. All or nothing,
        // as TryAimAtTurnedEntry.
        private static bool TryArriveLater(
            string memberId, long windowIndex, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, CelestialBody launchBody, CelestialBody targetBody,
            double departureUT, double tofSeconds, bool prograde, int usedCandidateIndex,
            bool hasDepartureOverride, bool centreTiltRepinned,
            ref string arriveDecline, ref LiveShell shell, ref Orbit transferOrbit, ref double arrivalTurnDeg,
            ref double soiEntryUT, ref double departureTurnDeg, ref string engagedLine, ref LandingAim.Window landing,
            out double laterSeconds, out double cornerDeg, out string why)
        {
            laterSeconds = 0.0;
            cornerDeg = double.NaN;
            string decline = arriveDecline, line = null;
            LiveShell found = shell;
            Orbit transfer = transferOrbit;
            double turn = arrivalTurnDeg, entryUT = soiEntryUT, launchTurn = departureTurnDeg;
            if (arriveDecline != null)
            {
                why = arriveDecline;
                return false;
            }
            double later = plan.LandingHold.HoldSeconds(windowIndex, arrivalTurnDeg);
            using (ParsekLog.CaptureScope(new List<ParsekLog.CapturedLine>()))
                if (!TryAimAtTurnedEntry(memberId, windowIndex, plan, schedule, launchBody, targetBody, departureUT,
                        tofSeconds + later, prograde, usedCandidateIndex, hasDepartureOverride, centreTiltRepinned,
                        null, ref decline, ref found, ref transfer, ref turn, ref entryUT, ref launchTurn,
                        out _, out _, out why))
                    return false;
            if (LeavesTheSun(found, out why) || !landing.TrySettle(plan.LandingHold.HoldSeconds(windowIndex, turn), shell.Inputs,
                    t => targetBody.orbit.getOrbitalVelocityAtUT(t).xzy, EndAt(launchBody), EndAt(targetBody), out why))
                return false;
            if (!TryAimAtTurnedEntry(memberId, windowIndex, plan, schedule, launchBody, targetBody, departureUT,
                    tofSeconds + landing.WaitSeconds, prograde, usedCandidateIndex, hasDepartureOverride,
                    centreTiltRepinned, turn, ref arriveDecline, ref shell, ref transferOrbit, ref arrivalTurnDeg,
                    ref soiEntryUT, ref departureTurnDeg, out line, out cornerDeg, out why))
                return false;
            engagedLine = line;
            laterSeconds = landing.WaitSeconds;
            return true;
        }

        private static bool LeavesTheSun(in LiveShell solved, out string why)
        {
            why = (solved.Second ?? solved.First).eccentricity < 1.0 ? null : LandingAim.ReasonOpenPath;
            return why != null;
        }

        // The same for a flight aimed from its burn round the Sun.
        private static bool TryArriveLaterFromBurn(
            IReadOnlyList<OrbitSegment> memberSegments, in ReaimMissionPlan plan, long window, double tofSeconds,
            CelestialBody launchBody, CelestialBody targetBody, double burnUT, in KeptLegFlight flight,
            ref LiveShell shell, ref LandingAim.Window landing, ref double arrivalTurnDeg,
            out double laterSeconds, out double cornerDeg, out string why)
        {
            laterSeconds = 0.0;
            cornerDeg = double.NaN;
            LiveShell found = shell;
            if (!TryAimFromBurn(memberSegments, plan, window, tofSeconds + landing.WaitSeconds, launchBody, targetBody, burnUT,
                    flight, null, ref found, out _, out why))
                return false;
            double turn = found.Shell.PsiDeg;
            if (LeavesTheSun(found, out why)
                || !landing.TrySettle(plan.LandingHold.HoldSeconds(window, turn), shell.Inputs,
                    t => targetBody.orbit.getOrbitalVelocityAtUT(t).xzy, EndAt(null), EndAt(targetBody), out why)
                || !TryAimFromBurn(memberSegments, plan, window, tofSeconds + landing.WaitSeconds, launchBody, targetBody,
                    burnUT, flight, turn, ref shell, out cornerDeg, out why))
                return false;
            arrivalTurnDeg = turn;
            laterSeconds = landing.WaitSeconds;
            return true;
        }

        // The same as TryAimAtTurnedEntry for a flight aimed from its burn round the Sun, which has no launch side to solve.
        private static bool TryAimFromBurn(
            IReadOnlyList<OrbitSegment> memberSegments, in ReaimMissionPlan plan, long window, double tofSeconds,
            CelestialBody launchBody, CelestialBody targetBody, double burnUT, in KeptLegFlight flight,
            double? psiDeg, ref LiveShell shell, out double cornerDeg, out string why)
        {
            cornerDeg = double.NaN;
            if (IsOutOfReachOfItsMoon(plan, window, psiDeg, out why))
                return false;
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
            cornerDeg = CornerAt(aimed, psiDeg ?? aimed.Shell.PsiDeg);
            shell = aimed;
            return true;
        }

        // A window that got no new path round the Sun, on a unit whose clock does not wait for the landing place
        // (LandingTurnHold.Terms.TurnsWithoutAPath): the recorded segments with the way in turned to its ground.
        // Null for every other unit, whose clock waits such a window out.
        private static List<OrbitSegment> TurnOnlyTheWayIn(string memberId, IReadOnlyList<OrbitSegment> memberSegments,
            in ReaimMissionPlan plan, long window, ref double arrivalTurnDeg)
        {
            bool waitsInOrbit = plan.LandingHold.WaitsInOrbit || plan.WaitsDockedAtItsStation;
            if (!(plan.LandingHold.TurnsWithoutAPath || waitsInOrbit) || !ShouldSolveLandingTurn(plan) || memberSegments == null)
                return null;
            double psi = waitsInOrbit ? NextToNoTurnDeg : plan.LandingHold.TurnWithoutAPath(window);
            if (plan.LandingHold.GroundTurnsByItself)
                psi = TurnsThatMeetTheMoon(plan, window, 0.0, MoonReach.CheapBurn).Concat(TurnsThatMeetTheMoon(plan, window, 0.0, MoonReach.AnyBurn))
                    .DefaultIfEmpty(psi).First();
            List<OrbitSegment> turned = ReaimSegmentAssembler.TurnArrivalChain(
                memberSegments, plan.ArrivalBodiesAt(window, psi), plan.RecordedArrivalUT, psi);
            if (turned == null)
                return null;
            arrivalTurnDeg = psi;
            ParsekLog.Info("Reaim", LandingAim.FormatLine(memberId, window, LandingWay.KeepsRecordedPath, psi,
                plan.LandingHold.HoldSeconds(window, psi), double.NaN, double.NaN, "no-path"));
            return turned;
        }

        private static double CornerAt(in LiveShell shell, double psiDeg)
            => LandingAim.CornerDegrees(shell.Inputs.EntryVel, psiDeg, shell.Shell.V2 - shell.Inputs.TargetVel,
                shell.Inputs.ArrivalAxis);

        private static void LogLandingWindow(string memberId, long window, in ReaimMissionPlan plan,
            in LandingAim.Window landing, bool aimed, bool met, double turnDeg, double cornerDeg, in LiveShell shell, string why)
        {
            if (!plan.LandingHold.Usable)
                return;
            LandingWay way = !landing.TurnsTheWayIn ? plan.LandingHold.WaitsInOrbit ? LandingWay.WaitsInOrbit : aimed ? LandingWay.ArrivesLater : LandingWay.WaitAtEdge
                : aimed ? LandingWay.AimedAtTurnedEntry
                : met ? LandingWay.JumpsAtEdge : LandingWay.JumpsFromCentre;
            // Of several moons the way in jumps at the edge on a path that arrives later too.
            double later = way == LandingWay.ArrivesLater || plan.LandingHold.WaitSecondsOf != null ? landing.WaitSeconds : 0.0;
            ParsekLog.Info("Reaim", LandingAim.FormatLine(memberId, window, way, turnDeg,
                later > 0.0 || way == LandingWay.ArrivesLater ? 0.0 : plan.LandingHold.HoldSeconds(window, turnDeg), landing.AimCost,
                double.IsNaN(cornerDeg) ? CornerAt(shell, turnDeg) : cornerDeg, why, later));
        }
    }
}
