using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.Reaim
{
    // The live half of a flight aimed from its burn round the Sun (KeptFirstLeg, plan
    // docs/dev/plans/plan-reaim-two-arc-trips.md section 4): the Sun orbits before the burn are flown on
    // from the live launch planet, turned with its direction of travel, and only the arc after the burn is
    // solved, by the same shell solve an orbit arrival uses. BuildWindowSegments hands every window of such
    // a unit to BuildKeptLegWindow and nothing else.
    internal sealed partial class ReaimPlaybackResolver
    {
        /// <summary>One launch's first leg on stock conics.</summary>
        internal struct KeptLegFlight
        {
            /// <summary>One conic per <see cref="KeptFirstLeg.Orbits"/> entry, live time.</summary>
            public Orbit[] Orbits;
            /// <summary>The ship at the burn, just before it (Sun-relative, .xzy).</summary>
            public Vector3d BurnPos, BurnVel;
            public double PsiDeg;
            /// <summary>The recorded burn's own bend.</summary>
            public double RecordedBurnTurnDeg;
            /// <summary>The recorded burn: where, and the speed before and after it.</summary>
            public Vector3d RecordedPos, RecordedBefore, RecordedAfter;
        }

        // The window's segments, or null with the reason on its line: the recorded ones are drawn then, bit
        // for bit. The plan's RecordedDepartureUT is the burn, so the window's departure is the live burn.
        private static List<OrbitSegment> BuildKeptLegWindow(
            string memberId, IReadOnlyList<OrbitSegment> memberSegments, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, long window,
            CelestialBody launchBody, CelestialBody targetBody,
            out double orbitArrivalTurnDeg, out double departureTurnDeg, out Quaternion thrustTurn,
            out double arrivesLaterSeconds)
        {
            arrivesLaterSeconds = 0.0;
            thrustTurn = Quaternion.identity;
            orbitArrivalTurnDeg = 0.0;
            departureTurnDeg = 0.0;
            double burnUT = schedule.DepartureUTForWindow(window);
            double burnTurn = double.NaN, burnDv = double.NaN, thrustTurnDeg = double.NaN;
            LiveShell shell = default(LiveShell);
            string detail = null;
            List<OrbitSegment> assembled = null;
            var flight = new KeptLegFlight { PsiDeg = double.NaN };
            double arrivalTurnDeg = double.NaN, cornerDeg = double.NaN;
            LandingAim.Window landing = default(LandingAim.Window);
            bool aimed = false;
            string notAimed = null;

            string reason = OrbitDepartureTurn.DeclineWindowBeforeSolve(plan, window);
            if (reason == null && !TryFlyKeptLeg(plan, launchBody, burnUT, out flight, out detail))
                reason = KeptFirstLeg.ReasonKeptState;
            if (reason == null)
            {
                reason = SolveFromBurn(memberSegments, plan, schedule.TofSeconds, launchBody, targetBody, burnUT, flight, out shell);
                detail = shell.Detail;
                arrivalTurnDeg = shell.Shell.PsiDeg;
                if (reason == null && ShouldSolveLandingTurn(plan))
                {
                    landing = DecideLandingWindow(plan, window, null, targetBody, true, shell);
                    // As between planets: a window that cannot arrive later waits at the edge for its station, without a jump.
                    bool waitsForTheStation = plan.ArrivalStationPid != 0u;
                    if (waitsForTheStation && landing.TurnsTheWayIn)
                        landing = default(LandingAim.Window);
                    string notLater = null;
                    double ownTurnDeg = arrivalTurnDeg;
                    LiveShell ownShell = shell;
                    if (landing.ArrivesLater)
                    {
                        aimed = TryArriveLaterFromBurn(memberSegments, plan, window, schedule.TofSeconds, launchBody,
                            targetBody, burnUT, flight, ref shell, ref landing, ref arrivalTurnDeg,
                            out arrivesLaterSeconds, out cornerDeg, out notLater);
                        if (!aimed && waitsForTheStation)
                            landing = default(LandingAim.Window);
                        else if (!aimed)
                            landing.TurnTheWayIn(plan.LandingHold, window);
                    }
                    if (landing.TurnsTheWayIn)
                    {
                        arrivalTurnDeg = landing.PsiDeg;
                        aimed = TryAimFromBurn(memberSegments, plan, window, schedule.TofSeconds, launchBody, targetBody,
                            burnUT, flight, landing.PsiDeg, ref shell, out cornerDeg, out notAimed);
                    }
                    notAimed = notLater ?? notAimed;
                    if (NeedsAnotherWayToTheMoon(plan, window, landing, aimed, arrivalTurnDeg))
                    {
                        // As between planets: the path kept may not be one that arrives later.
                        if (arrivesLaterSeconds > 0.0 && plan.PassedMoons == null)
                            (shell, cornerDeg) = (ownShell, double.NaN);
                        bool took = MeetTheMoonFromBurn(memberSegments, plan, window, schedule.TofSeconds, launchBody, targetBody,
                            burnUT, flight, ownTurnDeg, ref shell, ref landing, ref arrivalTurnDeg, ref arrivesLaterSeconds, ref cornerDeg);
                        aimed = took ? arrivesLaterSeconds > 0.0 && !landing.TurnsTheWayIn : aimed;
                    }
                    if (NeedsATurnToWaitDocked(plan, arrivalTurnDeg))
                        arrivalTurnDeg = NextToNoTurnDeg;
                }
                if (shell.Shell.Turned)
                {
                    burnTurn = KeptFirstLeg.BendDegrees(flight.BurnVel, shell.Shell.V1);
                    burnDv = (shell.Shell.V1 - flight.BurnVel).magnitude;
                    thrustTurn = KeptFirstLeg.ThrustTurn(flight.RecordedPos, flight.RecordedBefore, flight.RecordedAfter,
                        flight.BurnPos, flight.BurnVel, shell.Shell.V1);
                    thrustTurnDeg = TrajectoryMath.ComputeQuaternionAngleDegrees(Quaternion.identity, thrustTurn);
                }
            }
            if (reason == null && !plan.KeptLeg.EndsWithoutABurn && KeptFirstLeg.BendsTooFar(burnTurn, flight.RecordedBurnTurnDeg))
                reason = KeptFirstLeg.ReasonBurnTurn;
            if (reason == null)
            {
                assembled = AssembleKeptLeg(memberSegments, plan, window, burnUT, flight, shell, arrivalTurnDeg);
                if (assembled == null || assembled.Count == 0)
                    reason = KeptFirstLeg.ReasonAssemble;
            }

            if (detail != null)
                ParsekLog.Verbose("ReaimPlayback",
                    $"member={memberId} window={window.ToString(CultureInfo.InvariantCulture)} solved from the burn: {detail}");
            ParsekLog.Info("Reaim", OrbitArrivalTurn.FormatTransferPlaneLine(memberId, window, shell.Shell, reason));
            ParsekLog.Info("Reaim", KeptFirstLeg.FormatLaunchLine(
                memberId, window, reason, flight.PsiDeg, burnUT, burnTurn, burnDv, thrustTurnDeg));
            if (reason != null)
            {
                // The recorded launch is drawn, with nothing of the refused one left on it.
                thrustTurn = Quaternion.identity;
                arrivesLaterSeconds = 0.0;
                return null;
            }
            if (ShouldSolveLandingTurn(plan))
                LogLandingWindow(memberId, window, plan, landing, aimed, true, arrivalTurnDeg, cornerDeg, shell, notAimed);
            orbitArrivalTurnDeg = arrivalTurnDeg;
            departureTurnDeg = flight.PsiDeg;
            return assembled;
        }

        /// <summary>
        /// How many of a kept first leg unit's first <paramref name="launches"/> launches keep the recorded
        /// look, for the loop's build line. Solves them unseen and stores nothing, so what is drawn does not
        /// depend on it. -1 while the planets are not loaded.
        /// </summary>
        internal static int CountRefusedKeptLaunches(
            IReadOnlyList<OrbitSegment> memberSegments, in ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, int launches)
        {
            CelestialBody launchBody = FindBody(plan.LaunchBody), targetBody = FindBody(plan.TargetBody);
            if (launchBody == null || targetBody == null)
                return -1;
            int refused = 0;
            using (ParsekLog.SuppressScope())
                for (long w = 0; w < launches; w++)
                    if (BuildKeptLegWindow(null, memberSegments, plan, schedule, w, launchBody, targetBody, out _, out _, out _, out _) == null)
                        refused++;
            return refused;
        }

        /// <summary>
        /// Flies the recorded first leg on from the live launch planet: the planet's own state at the live
        /// exit plus the recorded exit state turned by psi, then every recorded burn inside the leg with its
        /// recorded strength, turned the same way. All states are read in one pass of the moving Planetarium
        /// frame, which cancels out of psi. False (with why) when a state cannot be read.
        /// </summary>
        internal static bool TryFlyKeptLeg(
            in ReaimMissionPlan plan, CelestialBody launchBody, double liveBurnUT, out KeptLegFlight flight, out string detail)
        {
            flight = new KeptLegFlight { PsiDeg = double.NaN };
            KeptFirstLeg leg = plan.KeptLeg;
            CelestialBody sun = launchBody.referenceBody;
            if (sun == null || launchBody.orbit == null)
            {
                detail = "no common parent";
                return false;
            }
            if (!TryRecordedState(plan.ParkingOrbit, plan.LaunchBody, launchBody, leg.ExitUT,
                    out Vector3d exitPos, out Vector3d exitVel, out detail))
                return false;
            double toLive = liveBurnUT - leg.BurnUT;
            // Whole turns are left out of the stay, so this launch passes the edge that much nearer to its burn.
            double exitUT = leg.ExitUT + toLive + leg.LeftOutAfter(leg.ExitUT);
            Vector3d planetPos = launchBody.orbit.getRelativePositionAtUT(exitUT).xzy;
            Vector3d planetVel = launchBody.orbit.getOrbitalVelocityAtUT(exitUT).xzy;
            if (!TryKeptLegTurn(
                    planetVel, launchBody.orbit.getOrbitalVelocityAtUT(leg.ExitUT).xzy, out double psi))
            {
                detail = "no heading at the exit";
                return false;
            }
            Vector3d pos = planetPos + OrbitArrivalTurn.RotateAboutPole(exitPos, psi);
            Vector3d vel = planetVel + OrbitArrivalTurn.RotateAboutPole(exitVel, psi);
            var orbits = new Orbit[leg.Orbits.Count];
            for (int i = 0; i < orbits.Length; i++)
            {
                double at = leg.Orbits[i].startUT;
                if (i > 0)
                {
                    if (!TryRecordedBurn(leg.Orbits[i - 1], leg.Orbits[i], plan.CommonAncestor, sun, at,
                            out _, out Vector3d kickBefore, out Vector3d kickAfter, out detail))
                        return false;
                    vel += OrbitArrivalTurn.RotateAboutPole(kickAfter - kickBefore, psi);
                }
                orbits[i] = StockConic(pos, vel, sun, at + toLive + leg.LeftOutAfter(at));
                double until = leg.Orbits[i].endUT + toLive + leg.LeftOutAfter(leg.Orbits[i].endUT);
                pos = orbits[i].getRelativePositionAtUT(until).xzy;
                vel = orbits[i].getOrbitalVelocityAtUT(until).xzy;
            }
            if (!TryRecordedBurn(leg.Orbits[orbits.Length - 1], plan.HeliocentricLeg, plan.CommonAncestor, sun,
                    leg.BurnUT, out Vector3d recordedPos, out Vector3d before, out Vector3d after, out detail))
                return false;
            if (double.IsNaN(pos.x + pos.y + pos.z + vel.x + vel.y + vel.z))
            {
                detail = "not a number";
                return false;
            }
            flight.Orbits = orbits;
            flight.BurnPos = pos;
            flight.BurnVel = vel;
            flight.PsiDeg = psi;
            flight.RecordedBurnTurnDeg = KeptFirstLeg.BendDegrees(before, after);
            flight.RecordedPos = recordedPos;
            flight.RecordedBefore = before;
            flight.RecordedAfter = after;
            return true;
        }

        /// <summary>
        /// How far a launch's first leg turns about the pole: the launch planet's direction of travel at the
        /// live exit minus that at the recorded one, so the ship leaves the planet's edge with the recorded
        /// speed and heading relative to the planet's own. False when either has no direction. Pure.
        /// </summary>
        internal static bool TryKeptLegTurn(Vector3d liveVelocity, Vector3d recordedVelocity, out double psiDeg)
        {
            psiDeg = 0.0;
            if (!OrbitArrivalTurn.TryBearing(liveVelocity, out double live, out _)
                || !OrbitArrivalTurn.TryBearing(recordedVelocity, out double recorded, out _))
                return false;
            psiDeg = OrbitArrivalTurn.Wrap180(live - recorded);
            return true;
        }

        // The recorded place and velocities either side of a burn taken at one instant.
        private static bool TryRecordedBurn(OrbitSegment from, OrbitSegment to, string sunName, CelestialBody sun,
            double ut, out Vector3d pos, out Vector3d before, out Vector3d after, out string detail)
        {
            after = Vector3d.zero;
            return TryRecordedState(from, sunName, sun, ut, out pos, out before, out detail)
                && TryRecordedState(to, sunName, sun, ut, out _, out after, out detail);
        }

        // The arc from the burn to the target's sphere edge, with the recorded arrival turned to meet it; to
        // the target's centre when the arrival may not turn, the step of one sphere any such flight has.
        private static string SolveFromBurn(
            IReadOnlyList<OrbitSegment> memberSegments, in ReaimMissionPlan plan, double tofSeconds,
            CelestialBody launchBody, CelestialBody targetBody, double burnUT, in KeptLegFlight flight, out LiveShell shell,
            double? fixedPsiDeg = null)
        {
            shell = default(LiveShell);
            if (!TryRecordedState(plan.ArrivalLeg, plan.TargetBody, targetBody, plan.RecordedArrivalUT,
                    out Vector3d entryPos, out Vector3d entryVel, out string detail))
            {
                shell.Detail = detail;
                return OrbitArrivalTurn.ReasonEntryState;
            }
            bool prograde = RecordedLegGoesWith(launchBody.orbit.inclination, launchBody.orbit.LAN,
                memberSegments, plan.CommonAncestor, plan.RecordedDepartureUT, plan.RecordedArrivalUT);
            return SolveShellLive(launchBody, targetBody, burnUT, tofSeconds, prograde, entryPos, entryVel,
                Vector3d.zero, false, FoldPolicyOf(plan), out shell, (flight.BurnPos, flight.BurnVel),
                toCentre: !MayTurnArrival(plan), fixedPsiDeg: fixedPsiDeg,
                arrivalAxis: ArrivalAxisInSpace(plan, targetBody), latestFoldSeconds: plan.RecordedArrivalUT - plan.KeptLeg.BurnUT, mayLeave: plan.MayLeaveTheSun);
        }

        // The window's list in recorded time: the launch side turned by psi, the first leg, the solved arc
        // (or two), the arrival turned to meet it, or as recorded when it may not turn.
        private static List<OrbitSegment> AssembleKeptLeg(
            IReadOnlyList<OrbitSegment> memberSegments, in ReaimMissionPlan plan, long window, double liveBurnUT,
            in KeptLegFlight flight, in LiveShell shell, double arrivalTurnDeg)
        {
            double shift = plan.KeptLeg.BurnUT - liveBurnUT;
            var kept = new List<OrbitSegment>(flight.Orbits.Length);
            for (int i = 0; i < flight.Orbits.Length; i++)
                AddKeptOrbit(kept, plan.KeptLeg, i,
                    ReaimOrbitSegmentConverter.ToSegment(flight.Orbits[i], plan.CommonAncestor), flight.Orbits[i].period, shift);
            OrbitSegment? secondArc = SecondArcSegment(shell, plan.CommonAncestor, shift);
            if (secondArc.HasValue)
                secondArc = AsRecorded(secondArc.Value, plan.HeliocentricLeg);
            return AssembleWindowArrival(
                memberSegments,
                AsRecorded(ReaimSegmentAssembler.ShiftInTime(
                    ReaimOrbitSegmentConverter.ToSegment(shell.First, plan.CommonAncestor), shift), plan.HeliocentricLeg),
                plan, window, double.NaN, double.NaN, 0.0, 0.0, false, MayTurnArrival(plan), arrivalTurnDeg, 0.0, flight.PsiDeg,
                secondArc, shell.Shell.FoldUT + shift,
                keptFirstLeg: kept);
        }

        // One orbit of the first leg in recorded time. The loop clock jumps over its whole turns, and those are
        // turns of the RECORDED orbit: a launch from a planet on a stretched orbit leaves with another speed, so its
        // own orbit takes another time round. The part before the cut and the part after it are then the same path
        // read on two clocks. Where the two agree (a planet on a round orbit) it stays one piece. They meet where the
        // cut starts, the last instant flown before it: the map puts the next piece on when the ship passes that end.
        private static void AddKeptOrbit(
            List<OrbitSegment> kept, KeptFirstLeg leg, int index, OrbitSegment live, double livePeriod, double shift)
        {
            OrbitSegment recorded = leg.Orbits[index];
            double after = leg.LeftOutAfter(recorded.endUT), cut = leg.LeftOutAfter(recorded.startUT) - after;
            OrbitSegment last = AsRecorded(ReaimSegmentAssembler.ShiftInTime(live, shift - after), recorded);
            last.startUT = recorded.startUT;
            last.endUT = recorded.endUT;
            if (cut > 0.0 && Math.Abs(cut - Math.Round(cut / livePeriod) * livePeriod) > SameClockSeconds)
            {
                OrbitSegment first = AsRecorded(ReaimSegmentAssembler.ShiftInTime(live, shift - after - cut), recorded);
                first.startUT = recorded.startUT;
                first.endUT = last.startUT = leg.CutOf(index).StartUT;
                // Readers that join pieces of one orbit tell the two clocks apart by this.
                last.aimedClockSeconds = after - shift;
                first.aimedClockSeconds = after + cut - shift;
                kept.Add(first);
            }
            kept.Add(last);
        }

        // A thousandth of a second is ten metres of a ship's way round the Sun.
        private const double SameClockSeconds = 1e-3;

        // The attitude is stored against the path, so it stays right on a turned or solved orbit.
        private static OrbitSegment AsRecorded(OrbitSegment drawn, in OrbitSegment recorded)
        {
            drawn.orbitalFrameRotation = recorded.orbitalFrameRotation;
            drawn.angularVelocity = recorded.angularVelocity;
            return drawn;
        }
    }
}
