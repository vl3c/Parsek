using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    // The departure turn's live half (plan docs/dev/plans/plan-reaim-departure-restitch.md, step P5):
    // reads the bodies' states and the recorded escape and arrival off stock orbits, runs the pure
    // OrbitDepartureTurn.Solve and builds the stock conic. BuildWindowSegments calls it after the
    // window's own (centre and arrival) solves, which it replaces only when it turns.
    internal sealed partial class ReaimPlaybackResolver
    {
        /// <summary>What <see cref="SolveDepartureTurn"/> hands the window build on a turned window.</summary>
        internal struct DepartureTurnSolution
        {
            /// <summary>The Sun leg between the turned SOI exit and the arrival point, up to the fold
            /// when <see cref="Second"/> is set.</summary>
            public Orbit Transfer;
            /// <summary>The second arc of a folded leg, from <c>Solve.FoldUT</c> on; else null.</summary>
            public Orbit Second;
            /// <summary>The pure solve's own answer.</summary>
            public OrbitDepartureTurn.Result Solve;
            /// <summary>The turn of the launch-side orbits (psiD).</summary>
            public double DepartPsiDeg;
            /// <summary>The arrival turn that built this leg's end; 0 when the arrival is not turned.</summary>
            public double ArrivePsiDeg;
            /// <summary>The bend left at the SOI edge.</summary>
            public double ResidualDeg;
            public double BendMetersPerSecond;
        }

        // The window build's departure step: on a turned window replaces the leg (both arcs of a folded
        // one), its arrival turn, that turn's reason and its SOI entry by the joint solve's and returns
        // the engaged line (logged once the window's segments are assembled); on any other window
        // changes nothing, logs the reason and returns null.
        internal static string ApplyDepartureTurn(
            string memberId, long windowIndex, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, CelestialBody launchBody, CelestialBody targetBody,
            double departureUT, double tofSeconds, bool prograde, int usedCandidateIndex,
            bool centreTiltRepinned, ref string arriveDecline, ref LiveShell shell,
            ref Orbit transferOrbit, ref double arrivalTurnDeg, ref double soiEntryUT, ref double departureTurnDeg,
            double? arriveFixedPsiDeg = null)
        {
            if (!OrbitDepartureTurn.IsSwitchOn)
                return null;
            var ic = CultureInfo.InvariantCulture;
            // Why one arc does not turn this window's arrival: the fold may be all that turned it above.
            string oneArcDecline = shell.Shell.Folded ? shell.Shell.OneArcReason : arriveDecline;
            MoonLaunchTiming moon = plan.MoonTurnEligible ? schedule.MoonLaunch : null;
            if (moon?.Turns != null)
            {
                // The turn and the launch time of a moon launch are one decision, already taken.
                MoonWindowTurn settled = moon.Turns.For(windowIndex);
                if (settled.Decline != null)
                {
                    shell.DepartureDecline = settled.Decline;
                    if (moon.Ground != null)
                        departureTurnDeg = settled.TurnDegrees;
                    ParsekLog.Info("Reaim",
                        $"departure turn declined: member={memberId} window={windowIndex.ToString(ic)} " +
                        $"reason={settled.Decline} ({settled.Detail ?? "<none>"}) - " +
                        (moon.Ground != null ? $"leaves {moon.StartsAt} on its best day, with a jump at the edge"
                            : $"leaves {moon.StartsAt} on a whole orbit " + (moon.LaunchMoon != null ? "of it " : "") + "this window"));
                    return null;
                }
            }
            // Leaving a moon with a tilted orbit, everything up to the exit has turned with the moon already,
            // about its orbit: the solve is asked for what is left to turn about the planet's pole, which the
            // settled launch time has brought to nothing. From the ground of a turning moon the launch days
            // come in steps, so what is left stays, as a bend at the exit.
            // Ships aimed on the way leave the whole turn to the solve.
            bool exitFixed = plan.MoonExitAim == null && (moon?.Turns != null ? moon.ExitIsFixed(moon.Turns.For(windowIndex)) : plan.MoonTurnFixed);
            LaunchTurnAxis axis = plan.MoonTurnEligible ? plan.MoonTurnAxis : null;
            double withTheMoon = moon?.Turns != null ? moon.Turns.For(windowIndex).TurnDegrees : plan.MoonStandsDegrees;
            if (axis != null || exitFixed)
                plan.ParkingOrbit = ReaimSegmentAssembler.TurnLaunchConic(plan.ParkingOrbit, withTheMoon, axis);
            string decline = TrySolveDepartureTurn(
                windowIndex, plan, launchBody, targetBody, departureUT, tofSeconds, prograde,
                usedCandidateIndex, centreTiltRepinned, oneArcDecline == null, exitFixed, arriveFixedPsiDeg,
                out DepartureTurnSolution turn, out string detail);
            bool unsolved = OrbitArrivalTurn.IsTheLeastSteepUnsolved(oneArcDecline, turn.Solve.PlaneReason);
            if ((unsolved || OrbitArrivalTurn.IsTheLeastSteep(oneArcDecline, turn.Solve.PlaneReason))
                && TrySolveDepartureTurn(windowIndex, plan, launchBody, targetBody, departureUT, tofSeconds, prograde,
                    usedCandidateIndex, centreTiltRepinned, true, exitFixed, arriveFixedPsiDeg,
                    out DepartureTurnSolution steep, out string steepDetail, unsolved) == null)
            {
                turn = steep;
                detail = steepDetail;
                decline = null;
            }
            shell.DepartureDecline = decline;
            if (decline != null)
            {
                // An ineligible unit's reason is on its build line.
                if (plan.DepartureTurnEligible || plan.MoonTurnEligible)
                    ParsekLog.Info("Reaim",
                        $"departure turn declined: member={memberId} window={windowIndex.ToString(ic)} " +
                        $"reason={decline} ({detail ?? "<none>"}) - today's departure look this window");
                // The clock launches it at the hour its ground turned to, whatever became of the way round the Sun.
                if (moon?.Ground != null)
                    departureTurnDeg = withTheMoon;
                return null;
            }
            transferOrbit = turn.Transfer;
            departureTurnDeg = exitFixed ? withTheMoon : axis == null ? turn.DepartPsiDeg
                : moon?.Turns != null ? withTheMoon
                // About an axis that points down, what is left to turn about the pole goes the other way.
                : withTheMoon + (axis.Normal.z < 0.0 ? -turn.DepartPsiDeg : turn.DepartPsiDeg);
            bool arrivalTurned = turn.Solve.ArrivalTurned;
            arriveDecline = arrivalTurned ? null : oneArcDecline;
            arrivalTurnDeg = turn.ArrivePsiDeg;
            soiEntryUT = arrivalTurned
                ? departureUT + tofSeconds
                : ReaimTransferSynthesizer.FirstSampleInTargetSoi(
                    transferOrbit, targetBody, departureUT, departureUT + tofSeconds);
            shell.First = turn.Transfer;
            shell.Second = turn.Second;
            shell.BendMetersPerSecond = turn.BendMetersPerSecond;
            if (turn.Solve.PlaneReason != null)
            {
                // What is drawn, for the window's transfer plane line and the second arc's bounds.
                shell.Shell.Folded = turn.Solve.Folded;
                shell.Shell.FoldUT = turn.Solve.FoldUT;
                shell.Shell.PlaneReason = turn.Solve.PlaneReason;
                shell.Shell.MidDeg = turn.Solve.MidDeg;
                shell.Shell.ArriveDeg = turn.Solve.ArriveDeg;
                shell.Shell.DepartDeg = turn.Solve.DepartDeg;
            }
            ParsekLog.Verbose("ReaimPlayback",
                $"member={memberId} window={windowIndex.ToString(ic)} departure turn solved: {detail}" +
                (arrivalTurned ? $" arrivePsi={arrivalTurnDeg.ToString("F3", ic)}deg" : ""));
            if (plan.MoonTurnEligible)
                return FormatMoonTurnEngaged(memberId, windowIndex, departureTurnDeg, turn.ResidualDeg,
                    moon?.StartsAt, moon?.OffBestSeconds(windowIndex) ?? 0.0, moon?.Ground?.Planet, moon != null && moon.LeavesAStationAtThePlanet);
            return FormatDepartureTurnEngaged(memberId, windowIndex, turn.DepartPsiDeg, turn.ResidualDeg,
                DepartureTurnAdvanceSeconds(
                    plan, schedule, windowIndex, turn.DepartPsiDeg, launchBody.rotationPeriod));
        }

        // One window's departure turn from the plan's stored legs. Null when it turns, else the first
        // failing reason: the unit's own (null detail, already logged at the build), then the window's.
        private static string TrySolveDepartureTurn(
            long windowIndex, ReaimMissionPlan plan, CelestialBody launchBody, CelestialBody targetBody,
            double departureUT, double tofSeconds, bool prograde, int usedCandidateIndex,
            bool centreTiltRepinned, bool oneArcTurnsArrival, bool exitFixed, double? arriveFixedPsiDeg,
            out DepartureTurnSolution solution, out string detail, bool steepArrival = false)
        {
            solution = default(DepartureTurnSolution);
            detail = null;
            string before = OrbitDepartureTurn.DeclineWindowBeforeSolve(plan, windowIndex);
            if (before != null)
                return before;
            if (usedCandidateIndex != 0)
            {
                detail = "candidate=" + usedCandidateIndex.ToString(CultureInfo.InvariantCulture);
                return OrbitArrivalTurn.ReasonTofCandidate;
            }
            if (!TryRecordedState(plan.ParkingOrbit, plan.LaunchBody, launchBody, plan.RecordedSoiExitUT,
                    out Vector3d exitPos, out Vector3d exitVel, out detail))
                return OrbitDepartureTurn.ReasonExitState;
            Vector3d entryPos = Vector3d.zero, entryVel = Vector3d.zero;
            bool arrivalMayTurn = plan.OrbitArrivalTurnEligible || ShouldSolveLandingTurn(plan);
            if (arrivalMayTurn && !TryRecordedState(plan.ArrivalLeg, plan.TargetBody, targetBody,
                    plan.RecordedArrivalUT, out entryPos, out entryVel, out detail))
            {
                if (oneArcTurnsArrival)
                    return OrbitArrivalTurn.ReasonEntryState;
                arrivalMayTurn = false;
            }
            return SolveDepartureTurn(launchBody, targetBody, departureUT, tofSeconds, prograde,
                exitPos, exitVel, exitFixed, oneArcTurnsArrival, entryPos, entryVel, centreTiltRepinned,
                arrivalMayTurn, FoldPolicyOf(plan), out solution, out detail, arriveFixedPsiDeg,
                ArrivalAxisInSpace(plan, targetBody), LatestFoldSeconds(plan), plan.MayLeaveTheSun, steepArrival);
        }

        // A recorded leg's body-relative state at one instant, in the synthesizer's .xzy frame.
        private static bool TryRecordedState(OrbitSegment leg, string bodyName, CelestialBody body, double ut,
            out Vector3d pos, out Vector3d vel, out string detail)
        {
            pos = vel = Vector3d.zero;
            detail = null;
            if (!string.Equals(leg.bodyName, bodyName, StringComparison.Ordinal))
            {
                detail = "leg body '" + leg.bodyName + "'";
                return false;
            }
            try
            {
                var orbit = new Orbit(
                    leg.inclination, leg.eccentricity, leg.semiMajorAxis, leg.longitudeOfAscendingNode,
                    leg.argumentOfPeriapsis, leg.meanAnomalyAtEpoch, leg.epoch, body);
                pos = orbit.getRelativePositionAtUT(ut).xzy;
                vel = orbit.getOrbitalVelocityAtUT(ut).xzy;
                return true;
            }
            catch (Exception ex)
            {
                detail = "recorded state threw " + ex.GetType().Name;
                return false;
            }
        }

        /// <summary>
        /// The live half of the departure turn, shared by the window build and its in-game cell
        /// (<c>OrbitDepartureTurnInGameTest</c>): reads the bodies in ONE synchronous pass in the
        /// synthesizer's .xzy frame, runs <see cref="OrbitDepartureTurn.SolveJoint"/> and builds the
        /// stock conic, or both of a folded leg, which must end where the solve says; a fold the stock
        /// conics do not confirm is solved again as one arc. <paramref name="exitPos"/> /
        /// <paramref name="exitVel"/> are the recorded escape's launch-planet-relative state at its SOI
        /// exit (turned already with <paramref name="exitFixed"/>), <paramref name="entryPos"/> / <paramref name="entryVel"/> the recorded arrival's
        /// target-relative state at its SOI entry (read only with <paramref name="turnArrival"/>, which
        /// says today's own one-arc solve turned this window's arrival, or with
        /// <paramref name="arrivalMayTurn"/>, which says the unit's arrival may turn, so the leg may fold
        /// where <paramref name="fold"/> allows). An arrival that turned on a re-pinned
        /// window already kept the solver's plane, so only an unturned one is re-pinned again. Null on
        /// a turned window, else the first failing reason.
        /// </summary>
        internal static string SolveDepartureTurn(
            CelestialBody launchBody, CelestialBody targetBody, double departureUT, double tofSeconds,
            bool prograde, Vector3d exitPos, Vector3d exitVel, bool exitFixed,
            bool turnArrival, Vector3d entryPos, Vector3d entryVel, bool centreTiltRepinned,
            bool arrivalMayTurn, TransferFoldPolicy fold,
            out DepartureTurnSolution solution, out string detail, double? arriveFixedPsiDeg = null,
            Vector3d arrivalAxis = default(Vector3d), double? latestFoldSeconds = null, bool mayLeave = false,
            bool steepArrival = false)
        {
            var ic = CultureInfo.InvariantCulture;
            solution = default(DepartureTurnSolution);
            detail = null;
            CelestialBody parent = launchBody != null ? launchBody.referenceBody : null;
            if (parent == null || targetBody == null || targetBody.orbit == null)
            {
                detail = "no common parent";
                return OrbitDepartureTurn.ReasonExitState;
            }
            try
            {
                double arrivalUT = departureUT + tofSeconds;
                Orbit launchOrbit = launchBody.orbit;
                Orbit targetOrbit = targetBody.orbit;
                var inputs = new OrbitDepartureTurn.Inputs
                {
                    Mu = parent.gravParameter,
                    LaunchPos = launchOrbit.getRelativePositionAtUT(departureUT).xzy,
                    LaunchVel = launchOrbit.getOrbitalVelocityAtUT(departureUT).xzy,
                    DepartureUT = departureUT,
                    TofSeconds = tofSeconds,
                    Prograde = prograde,
                    TargetPos = targetOrbit.getRelativePositionAtUT(arrivalUT).xzy,
                    TargetVel = targetOrbit.getOrbitalVelocityAtUT(arrivalUT).xzy,
                    TargetSoi = targetBody.sphereOfInfluence,
                    ExitPos = exitPos,
                    ExitVel = exitVel,
                    ExitFixed = exitFixed,
                    TurnArrival = turnArrival,
                    SteepArrival = steepArrival,
                    EntryPos = entryPos,
                    EntryVel = entryVel,
                    ArrivalAxis = arrivalAxis,
                    CentreTiltRepinned = centreTiltRepinned && !turnArrival,
                    LaunchPositionAtUT = t => launchOrbit.getRelativePositionAtUT(t).xzy,
                    TargetPositionAtUT = t => targetOrbit.getRelativePositionAtUT(t).xzy,
                    Solver = ReaimTransferSynthesizer.TransferSolver,
                    ArrivalMayTurn = arrivalMayTurn,
                    ArriveFixedPsiDeg = arriveFixedPsiDeg,
                    Fold = fold,
                    LatestFoldSeconds = latestFoldSeconds,
                    MayLeave = mayLeave,
                };
                OrbitDepartureTurn.Result r = OrbitDepartureTurn.SolveJoint(inputs);
                Orbit orbit = null, second = null;
                if (r.Folded)
                {
                    string refusal = BuildFold(r.R1, r.V1, r.HingePos, r.HingeVelOut, r.R2, parent, departureUT,
                        r.FoldUT, arrivalUT, targetBody.sphereOfInfluence, out orbit, out second);
                    if (refusal != null)
                    {
                        orbit = second = null;
                        inputs.Fold = TransferFoldPolicy.Never;
                        r = OrbitDepartureTurn.SolveJoint(inputs);
                        r.PlaneReason = refusal;
                    }
                }
                solution.Solve = r;
                if (!r.Turned)
                {
                    detail = r.Detail;
                    return r.Reason;
                }
                if (orbit == null)
                    orbit = StockConic(r.R1, r.V1, parent, departureUT);
                double departGap = (orbit.getRelativePositionAtUT(departureUT).xzy - r.R1).magnitude;
                double arriveGap = ((second ?? orbit).getRelativePositionAtUT(arrivalUT).xzy - r.EndPos).magnitude;
                detail =
                    $"departStep={r.DepartStepDeg.ToString("F5", ic)}deg departGap={departGap.ToString("F1", ic)}m " +
                    $"arriveGap={arriveGap.ToString("F1", ic)}m endMissSoi={r.EndMissSoi.ToString("F4", ic)} " +
                    $"vinfLat={r.CentreVinfLatitudeDeg.ToString("F2", ic)}deg today={r.TodayMismatchDeg.ToString("F2", ic)}deg " +
                    $"left={r.ResidualDeg.ToString("F2", ic)}deg minExitRatio={r.MinExitRadiusRatio.ToString("F4", ic)} " +
                    $"legSma={orbit.semiMajorAxis.ToString("R", ic)} legEcc={orbit.eccentricity.ToString("F4", ic)}";
                if (!OrbitArrivalTurn.EndpointWithinTolerance(departGap, launchBody.sphereOfInfluence)
                    || !OrbitArrivalTurn.EndpointWithinTolerance(arriveGap, targetBody.sphereOfInfluence))
                    return OrbitDepartureTurn.ReasonEndpoint;
                solution.Transfer = orbit;
                solution.Second = second;
                solution.DepartPsiDeg = r.DepartPsiDeg;
                solution.ArrivePsiDeg = r.ArrivalTurned ? r.ArrivePsiDeg : 0.0;
                solution.ResidualDeg = r.ResidualDeg;
                solution.BendMetersPerSecond = OrbitDepartureTurn.BendMetersPerSecond(inputs, r);
                return null;
            }
            catch (Exception ex)
            {
                detail = "departure solve threw " + ex.GetType().Name;
                return OrbitDepartureTurn.ReasonExitState;
            }
        }

        /// <summary>The line a turned window prints once, at its build. <paramref name="advanceSeconds"/>
        /// is how much earlier than its nominal start the copy launches. The three proving lanes
        /// (V10, V12A, V3R) match this text. Pure.</summary>
        internal static string FormatDepartureTurnEngaged(
            string memberId, long window, double departPsiDeg, double residualDeg, double advanceSeconds)
        {
            var ic = CultureInfo.InvariantCulture;
            return $"departure turn engaged member={memberId} window={window.ToString(ic)} " +
                $"psiD={departPsiDeg.ToString("F3", ic)} left={residualDeg.ToString("F2", ic)} " +
                $"advance={advanceSeconds.ToString("F1", ic)}";
        }

        /// <summary>The launch advance of window <paramref name="window"/> once it turns by
        /// <paramref name="departPsiDeg"/>: the clock's own formula
        /// (<c>GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds</c> makes the same two calls) over the launch
        /// displacement the unit's build stamped on the plan. For the log. Pure.</summary>
        internal static double DepartureTurnAdvanceSeconds(
            ReaimMissionPlan plan, ReaimWindowPlanner.ReaimWindowSchedule schedule, long window,
            double departPsiDeg, double launchDaySeconds)
        {
            double raw = double.IsNaN(plan.DepartureTurnLaunchOffsetSeconds)
                ? 0.0
                : OrbitDepartureTurn.UnturnedLaunchAdvanceSeconds(
                    plan.DepartureTurnLaunchOffsetSeconds + (schedule.Paths?.DepartureOffsetSeconds(window) ?? 0.0),
                    0.0, window, schedule.CadenceSeconds, launchDaySeconds);
            return plan.DepartureTurnInPlace ? raw
                : OrbitDepartureTurn.TurnedLaunchAdvanceSeconds(raw, departPsiDeg, launchDaySeconds);
        }
    }
}
