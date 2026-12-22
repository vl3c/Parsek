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
        /// <summary>Test-only: answers <see cref="FindBody"/> (null in production), so the real
        /// window build runs over stock <c>Orbit</c> and <c>CelestialBody</c> objects with no
        /// FlightGlobals.</summary>
        internal static Func<string, CelestialBody> BodyLookupForTesting;

        /// <summary>What <see cref="SolveDepartureTurn"/> hands the window build on a turned window.</summary>
        internal struct DepartureTurnSolution
        {
            /// <summary>The Sun leg between the turned SOI exit and the arrival point.</summary>
            public Orbit Transfer;
            /// <summary>The turn of the launch-side orbits (psiD).</summary>
            public double DepartPsiDeg;
            /// <summary>The arrival turn that built this leg's end; 0 when the arrival is not turned.</summary>
            public double ArrivePsiDeg;
            /// <summary>The bend left at the SOI edge.</summary>
            public double ResidualDeg;
        }

        // The window build's departure step: on a turned window replaces the leg, its arrival turn and
        // its SOI entry by the joint solve's and returns the engaged line (logged once the window's
        // segments are assembled); on any other window changes nothing, logs the reason and returns null.
        private static string ApplyDepartureTurn(
            string memberId, long windowIndex, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, CelestialBody launchBody, CelestialBody targetBody,
            double departureUT, double tofSeconds, bool prograde, int usedCandidateIndex,
            bool centreTiltRepinned, bool arrivalTurned,
            ref Orbit transferOrbit, ref double arrivalTurnDeg, ref double soiEntryUT, ref double departureTurnDeg)
        {
            if (!OrbitDepartureTurn.IsSwitchOn)
                return null;
            var ic = CultureInfo.InvariantCulture;
            string decline = TrySolveDepartureTurn(
                windowIndex, plan, launchBody, targetBody, departureUT, tofSeconds, prograde,
                usedCandidateIndex, centreTiltRepinned, arrivalTurned,
                out DepartureTurnSolution turn, out string detail);
            if (decline != null)
            {
                // An ineligible unit's reason is on its build line.
                if (plan.DepartureTurnEligible)
                    ParsekLog.Info("Reaim",
                        $"departure turn declined: member={memberId} window={windowIndex.ToString(ic)} " +
                        $"reason={decline} ({detail ?? "<none>"}) - today's departure look this window");
                return null;
            }
            transferOrbit = turn.Transfer;
            departureTurnDeg = turn.DepartPsiDeg;
            if (arrivalTurned)
                arrivalTurnDeg = turn.ArrivePsiDeg;
            else
                soiEntryUT = ReaimTransferSynthesizer.FirstSampleInTargetSoi(
                    transferOrbit, targetBody, departureUT, departureUT + tofSeconds);
            ParsekLog.Verbose("ReaimPlayback",
                $"member={memberId} window={windowIndex.ToString(ic)} departure turn solved: {detail}" +
                (arrivalTurned ? $" arrivePsi={arrivalTurnDeg.ToString("F3", ic)}deg" : ""));
            return FormatDepartureTurnEngaged(memberId, windowIndex, turn.DepartPsiDeg, turn.ResidualDeg,
                DepartureTurnAdvanceSeconds(
                    plan, schedule, windowIndex, turn.DepartPsiDeg, launchBody.rotationPeriod));
        }

        // One window's departure turn from the plan's stored legs. Null when it turns, else the first
        // failing reason: the unit's own (null detail, already logged at the build), then the window's.
        private static string TrySolveDepartureTurn(
            long windowIndex, ReaimMissionPlan plan, CelestialBody launchBody, CelestialBody targetBody,
            double departureUT, double tofSeconds, bool prograde, int usedCandidateIndex,
            bool centreTiltRepinned, bool arrivalTurned,
            out DepartureTurnSolution solution, out string detail)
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
            if (arrivalTurned && !TryRecordedState(plan.ArrivalLeg, plan.TargetBody, targetBody,
                    plan.RecordedArrivalUT, out entryPos, out entryVel, out detail))
                return OrbitArrivalTurn.ReasonEntryState;
            return SolveDepartureTurn(launchBody, targetBody, departureUT, tofSeconds, prograde,
                exitPos, exitVel, arrivalTurned, entryPos, entryVel, centreTiltRepinned,
                out solution, out detail);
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
        /// synthesizer's .xzy frame, runs <see cref="OrbitDepartureTurn.Solve"/> and builds the stock
        /// conic, which must end where the solve says. <paramref name="exitPos"/> /
        /// <paramref name="exitVel"/> are the recorded escape's launch-planet-relative state at its SOI
        /// exit, <paramref name="entryPos"/> / <paramref name="entryVel"/> the recorded arrival's
        /// target-relative state at its SOI entry (read only with <paramref name="turnArrival"/>, which
        /// says today's own solve turned this window's arrival). An arrival that turned on a re-pinned
        /// window already kept the solver's plane, so only an unturned one is re-pinned again. Null on
        /// a turned window, else the first failing reason.
        /// </summary>
        internal static string SolveDepartureTurn(
            CelestialBody launchBody, CelestialBody targetBody, double departureUT, double tofSeconds,
            bool prograde, Vector3d exitPos, Vector3d exitVel,
            bool turnArrival, Vector3d entryPos, Vector3d entryVel, bool centreTiltRepinned,
            out DepartureTurnSolution solution, out string detail)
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
                OrbitDepartureTurn.Result r = OrbitDepartureTurn.Solve(new OrbitDepartureTurn.Inputs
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
                    TurnArrival = turnArrival,
                    EntryPos = entryPos,
                    EntryVel = entryVel,
                    CentreTiltRepinned = centreTiltRepinned && !turnArrival,
                    LaunchPositionAtUT = t => launchOrbit.getRelativePositionAtUT(t).xzy,
                    Solver = ReaimTransferSynthesizer.TransferSolver,
                });
                if (!r.Turned)
                {
                    detail = r.Detail;
                    return r.Reason;
                }
                var orbit = new Orbit();
                orbit.UpdateFromStateVectors(r.R1.xzy, r.V1.xzy, parent, departureUT);
                double departGap = (orbit.getRelativePositionAtUT(departureUT).xzy - r.R1).magnitude;
                double arriveGap = (orbit.getRelativePositionAtUT(arrivalUT).xzy - r.EndPos).magnitude;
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
                solution.DepartPsiDeg = r.DepartPsiDeg;
                solution.ArrivePsiDeg = turnArrival ? r.ArrivePsiDeg : 0.0;
                solution.ResidualDeg = r.ResidualDeg;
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
                    plan.DepartureTurnLaunchOffsetSeconds, 0.0, window, schedule.CadenceSeconds, launchDaySeconds);
            return OrbitDepartureTurn.TurnedLaunchAdvanceSeconds(raw, departPsiDeg, launchDaySeconds);
        }
    }
}
