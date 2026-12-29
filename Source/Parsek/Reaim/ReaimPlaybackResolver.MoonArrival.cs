using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.Reaim
{
    // The windows of a flight that ends at a moon a turn alone does not lead to (IMoonAim): each is
    // drawn with the ships' last coast aimed at that moon again, and a window whose own turn leaves the moon
    // out of the ships' reach takes the nearest turn that does not. On a moon that turns by itself a landing
    // takes the nearest turn that has the landing place under it as well.
    internal sealed partial class ReaimPlaybackResolver
    {
        // The turns tried on such a window, either side of its own, and how finely the first one in reach is
        // looked for.
        private const double MoonTurnStepDeg = 10.0, MoonReachStepDeg = 1.0;
        // With no turn at all the moon is back in its recorded place. A window turned by exactly nothing
        // reads as one that is not turned, whose burns at the target have no place in flight.
        internal const double NextToNoTurnDeg = 0.01;
        // A path that comes in up to this far to the side of the way in turns the corner at the planet's edge unseen.
        private const double HiddenCornerDeg = 90.0;
        // Where nothing else leads to a station round the moon the ship passes that moon's edge with a corner of up to 150
        // degrees, as a share of its speed there: it is drawn across the moon's space, and past the moon itself.
        private static readonly double SharpestMoonEdgeStep = 2.0 * Math.Sin(75.0 * Math.PI / 180.0);
        private const string ReasonOutOfReach = "moon-out-of-reach";

        // The station such a window is timed to is in its recorded place, but its moon is not: it waits docked for that
        // one as every other window does, which a window that reads as not turned would not.
        private static bool NeedsATurnToWaitDocked(in ReaimMissionPlan plan, double turnDeg)
            => plan.WaitsDockedAtItsStation && turnDeg == 0.0;

        /// <summary>What a window may ask of its ships to have its moon in reach, the least first.</summary>
        private enum MoonReach
        {
            /// <summary>A burn a ship may make.</summary>
            CheapBurn,
            /// <summary>One no ship makes otherwise.</summary>
            AnyBurn,
            /// <summary>A corner at the moon's edge that is over the limit too.</summary>
            SharpCorner,
        }

        private static readonly MoonReach[] MoonReaches = { MoonReach.CheapBurn, MoonReach.AnyBurn, MoonReach.SharpCorner };

        // Only a turn that was asked for is refused; the one a window comes to by itself is not known yet. A landing past
        // the moon has its landing place under it first.
        private static bool IsOutOfReachOfItsMoon(in ReaimMissionPlan plan, long window, double? psiDeg, out string why)
        {
            why = psiDeg.HasValue && plan.PassedMoons == null && !MeetsItsMoon(plan, window, psiDeg.Value, MoonReach.SharpCorner) ? ReasonOutOfReach : null;
            return why != null;
        }

        private static bool MeetsItsMoon(
            in ReaimMissionPlan plan, long window, double psiDeg, MoonReach reach = MoonReach.CheapBurn)
        {
            IMoonWindowAim aim = plan.MoonAimIn(window);
            return aim == null || (reach == MoonReach.CheapBurn ? aim.Meets(psiDeg)
                : aim.Reaches(psiDeg) || (reach == MoonReach.SharpCorner && aim.SharpestEdgeStep(psiDeg) <= SharpestMoonEdgeStep));
        }

        private static IPlaybackTrajectory AimedAtItsMoon(
            in ReaimMissionPlan plan, long window, IPlaybackTrajectory recorded, double psiDeg)
            => plan.MoonAimIn(window)?.TrajectoryOf(recorded, psiDeg) ?? recorded;

        // The same for the orbits of the flight's own recording, already turned.
        private static List<OrbitSegment> AimedAtItsMoon(
            string memberId, List<OrbitSegment> built, in ReaimMissionPlan plan, long window, double psiDeg)
        {
            IMoonWindowAim aim = plan.MoonAimIn(window);
            if (aim == null || built == null || psiDeg == 0.0)
                return built;
            ParsekLog.Info("Reaim", "last coast aimed: member=" + memberId + " window="
                + window.ToString(CultureInfo.InvariantCulture) + " " + aim.Describe(psiDeg));
            return aim.PutInto(built, memberId, psiDeg);
        }

        // The turns that leave the moon in reach, and have its ground in place, the nearest to the window's own
        // first.
        private static List<double> TurnsThatMeetTheMoon(ReaimMissionPlan plan, long window, double ownPsiDeg, MoonReach reach)
        {
            // The soonest, as long as the path can come round to it; the others by how nearly it does.
            IReadOnlyList<double> only = plan.MoonAimIn(window)?.OnlyTurns;
            if (only != null)
                return only.OrderBy(psi => Away(psi) <= HiddenCornerDeg ? 0.0 : Away(psi)).ToList();
            List<double> turns;
            if (plan.LandingHold.GroundTurnsByItself)
            {
                turns = plan.LandingHold.TurnsOntoItsGround(window);
                turns.RemoveAll(psi => !MeetsItsMoon(plan, window, psi, reach));
                if (reach == MoonReach.SharpCorner)
                {
                    // Those within the limit have been tried. The bluntest corner of the others.
                    turns.RemoveAll(psi => MeetsItsMoon(plan, window, psi, MoonReach.AnyBurn));
                    return turns.OrderBy(psi => Math.Round(plan.MoonAimIn(window)?.SharpestEdgeStep(psi) ?? 0.0, 6)).ToList();
                }
            }
            else
            {
                turns = new List<double> { NextToNoTurnDeg };
                AddSide(1.0);
                AddSide(-1.0);
            }
            turns.Sort((a, b) =>
            {
                double fromA = OrbitArrivalTurn.Wrap180(a - ownPsiDeg), fromB = OrbitArrivalTurn.Wrap180(b - ownPsiDeg);
                int nearer = Away(fromA).CompareTo(Away(fromB));
                return nearer != 0 ? nearer : fromB.CompareTo(fromA);
            });
            return turns;

            // Each step has a turn on either side, just as far away. Their last bits must not choose: a launch settled on
            // the one turn (MoonLaunchTurns) would be built with the other.
            double Away(double from) => Math.Round(Math.Abs(from), 6);

            // The first one in reach on this side, then every step on from it.
            void AddSide(double side)
            {
                double away = MoonReachStepDeg;
                while (away <= 180.0)
                {
                    double psi = OrbitArrivalTurn.Wrap180(ownPsiDeg + side * away);
                    bool meets = MeetsItsMoon(plan, window, psi, reach);
                    if (meets)
                        turns.Add(psi);
                    away += meets ? MoonTurnStepDeg : MoonReachStepDeg;
                }
            }
        }

        // One path to the way in turned by psi (null: to where the path leads by itself), arriving later by so much.
        // True: it is the window's.
        private delegate bool FlyTo(double? psiDeg, double laterSeconds);

        // The window's own answer leaves the moon out of reach, or turns the way in to where its path does not
        // lead: that would jump at the edge, where another turn can have both. Where the ground turns by itself the
        // window's own turn has the landing place under it only by chance. To a moon of a moon it may also leave a wait:
        // no one turn has both moons in place at any instant. One that waits in an orbit, or docked at a station, takes
        // what turn it has: the wait makes up for it. But for one whose station no turn follows.
        private static bool NeedsAnotherWayToTheMoon(
            in ReaimMissionPlan plan, long window, in LandingAim.Window landing, bool aimed, double turnDeg)
            // A landing past a moon has its own answer already; only one whose moon goes round on a clock of its own looks
            // for a better one.
            => plan.PassedMoons != null ? plan.LandingHold.LandsEverySeconds > 0.0
                : plan.LandingHold.GroundTurnsByItself
                || plan.WaitsDockedAtItsStation && plan.MoonAimIn(window)?.OnlyTurns != null && !MeetsItsMoon(plan, window, turnDeg)
                || plan.MoonAim != null && !plan.LandingHold.WaitsInOrbit && !plan.WaitsDockedAtItsStation && (!MeetsItsMoon(plan, window, turnDeg)
                    || (landing.TurnsTheWayIn && (!aimed || plan.LandingHold.HoldSeconds(window, turnDeg) > 0.0)));

        /// <summary>
        /// Settles a window whose own turn leaves the moon out of reach or its landing place somewhere else:
        /// the nearest turn that does not, on a path that arrives when the moon stands there, for no more than
        /// any aimed arrival may cost; else the nearest one on a path of the window's own length, which waits
        /// for the moon at the edge; else, at a station round the moon, the one with the bluntest corner at the moon's edge
        /// (<see cref="SharpestMoonEdgeStep"/>); else the nearest one on the path the window has, which jumps to its
        /// way in there: next to no turn, or where the ground turns by itself one that has it in place. A window
        /// for several moons has its few turns only, and jumps to one of those (rules file, section 7). The wait
        /// of the clock follows the turn every time (<see cref="LandingTurnHold.Terms"/>).
        /// <para>A landing that passes the moon keeps the answer it has where it finds no better one
        /// (<see cref="MeetThePassedMoon"/>): false then, and nothing is touched.</para>
        /// </summary>
        private static bool MeetTheMoon(
            in ReaimMissionPlan plan, long window, bool met, double ownPsiDeg, OrbitArrivalTurn.ShellInputs inputs,
            TripCost.End launch, CelestialBody targetBody, FlyTo fly,
            ref LandingAim.Window landing, ref double arrivalTurnDeg, ref double laterSeconds)
        {
            if (plan.PassedMoons != null)
                return MeetThePassedMoon(plan, window, met ? ownPsiDeg : 0.0, CostOfArriving, fly, ref landing, ref arrivalTurnDeg, ref laterSeconds);
            landing.TurnsTheWayIn = false;
            laterSeconds = 0.0;
            if (plan.LeavesOutTheMoonWay != null)
            {
                plan.LeavesOutTheMoonWay.Asked = true;
                arrivalTurnDeg = NextToNoTurnDeg;
                return true;
            }
            bool groundTurns = plan.LandingHold.GroundTurnsByItself;
            IReadOnlyList<double> only = plan.MoonAimIn(window)?.OnlyTurns;
            double nearest = double.NaN;
            foreach (MoonReach reach in MoonReaches)
            {
                // Only a station round the moon asks for a corner there; elsewhere every turn in reach was tried.
                if (reach == MoonReach.SharpCorner && !groundTurns)
                    break;
                List<double> turns = TurnsThatMeetTheMoon(plan, window, met ? ownPsiDeg : 0.0, reach);
                if (double.IsNaN(nearest) && turns.Count > 0)
                    nearest = turns[0];
                foreach (double psi in turns)
                {
                    double later = plan.LandingHold.HoldSeconds(window, psi);
                    double cost = CostOfArriving(later);
                    if (!(cost <= LandingAim.MostExtra(plan.LandingHold)) || !fly(psi, later))
                        continue;
                    landing = new LandingAim.Window { PsiDeg = psi, WaitSeconds = later, AimCost = cost, Limits = plan.LandingHold.Limits };
                    arrivalTurnDeg = psi;
                    laterSeconds = later;
                    return true;
                }
                // Of several moons only these few turns lead to all, whatever side the path comes in from. Where it
                // cannot come round to any of them it keeps its own way to the edge, and the way in is turned there.
                for (int i = 0; only != null && i < only.Count; i++)
                {
                    double later = plan.LandingHold.HoldSeconds(window, only[i]);
                    double cost = CostOfArriving(later);
                    if (!(cost <= LandingAim.MostExtra(plan.LandingHold)) || !fly(null, later))
                        continue;
                    landing = new LandingAim.Window { TurnsTheWayIn = true, PsiDeg = only[i], WaitSeconds = later, AimCost = cost, Limits = plan.LandingHold.Limits };
                    arrivalTurnDeg = only[i];
                    laterSeconds = later;
                    return true;
                }
                if (!groundTurns && met && MeetsItsMoon(plan, window, ownPsiDeg))
                {
                    arrivalTurnDeg = ownPsiDeg;
                    return true;
                }
                foreach (double psi in turns)
                    if (fly(psi, 0.0))
                    {
                        arrivalTurnDeg = psi;
                        return true;
                    }
                // What they ask of the ships is settled already.
                if (only != null)
                    break;
            }
            if (only?.Count > 0)
            {
                landing.TurnsTheWayIn = true;
                arrivalTurnDeg = landing.PsiDeg = only[0];
                return true;
            }
            // None in reach at all: a high station comes by seldom. It is still there at the dock, and the jump grows.
            arrivalTurnDeg = !groundTurns ? NextToNoTurnDeg
                : double.IsNaN(nearest) ? plan.LandingHold.TurnWithoutAPath(window) : nearest;
            if (only != null)
                ParsekLog.InfoRateLimited("Reaim", "moons-out-of-reach-" + plan.TargetBody,
                    "no arrival leads to every moon of " + plan.TargetBody + ": window="
                    + window.ToString(CultureInfo.InvariantCulture) + " flies the recorded way in");
            return true;

            double CostOfArriving(double later) => LandingAim.ExtraCostOfArrivingLater(inputs,
                t => targetBody.orbit.getOrbitalVelocityAtUT(t).xzy, later, launch, EndAt(targetBody));
        }

        /// <summary>
        /// Settles a window of a landing past a moon with a lap of its own (<see cref="PassedMoonClock"/>): the soonest turn
        /// that has both the moon and the landing place there, on a path that arrives then for no more than any aimed
        /// arrival may cost; else the same turn with a jump at the edge. False when there is none: the window lands on its
        /// place without the moon, and never waits at the edge for it.
        /// </summary>
        private static bool MeetThePassedMoon(
            in ReaimMissionPlan plan, long window, double ownPsiDeg, Func<double, double> costOfArriving, FlyTo fly,
            ref LandingAim.Window landing, ref double arrivalTurnDeg, ref double laterSeconds)
        {
            if (plan.LeavesOutTheMoonWay != null)
            {
                plan.LeavesOutTheMoonWay.Asked = true;
                return false;
            }
            IMoonWindowAim aim = plan.MoonAimIn(window);
            LandingTurnHold.Terms hold = plan.LandingHold;
            IReadOnlyList<double> both = aim?.OnlyTurns ?? Array.Empty<double>();
            // The path comes round to a turn near its own; every other one costs a solve that ends in a jump anyway.
            List<double> near = both.Where(psi => Math.Abs(OrbitArrivalTurn.Wrap180(psi - ownPsiDeg)) <= HiddenCornerDeg).ToList();
            foreach (MoonReach reach in new[] { MoonReach.CheapBurn, MoonReach.AnyBurn })
                if (Take(near, reach, false, ref landing, ref arrivalTurnDeg, ref laterSeconds)
                    || Take(both, reach, true, ref landing, ref arrivalTurnDeg, ref laterSeconds))
                    return true;
            if (landing.TurnsTheWayIn)
                landing.WaitSeconds = 0.0;
            ParsekLog.Info("Reaim", "passed moon not met: target=" + plan.TargetBody + " moon=" + plan.PassedMoons[0]
                + " window=" + window.ToString(CultureInfo.InvariantCulture) + " turnsWithBoth="
                + both.Count.ToString(CultureInfo.InvariantCulture) + " - turned for the landing place alone");
            return false;

            bool Take(IReadOnlyList<double> turns, MoonReach reach, bool jumps, ref LandingAim.Window l, ref double turnDeg, ref double laterBy)
            {
                foreach (double psi in turns)
                {
                    double later = hold.HoldSeconds(window, psi);
                    double cost = (reach == MoonReach.CheapBurn ? aim.Meets(psi) : aim.Reaches(psi)) ? costOfArriving(later) : double.PositiveInfinity;
                    if (!(cost <= LandingAim.MostExtra(hold)) || !fly(jumps ? (double?)null : psi, later))
                        continue;
                    l = new LandingAim.Window { TurnsTheWayIn = jumps, PsiDeg = psi, WaitSeconds = later, AimCost = cost, Limits = hold.Limits };
                    turnDeg = psi;
                    laterBy = later;
                    return true;
                }
                return false;
            }
        }

        private static bool Refused(long window, double? psiDeg, double later, string why)
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Verbose("Reaim", "way to the moon refused: window=" + window.ToString(ic) + " psi="
                + (psiDeg.HasValue ? psiDeg.Value.ToString("F3", ic) : "own") + " later=" + later.ToString("F1", ic) + " reason=" + why);
            return false;
        }

        private static bool MeetTheMoon(
            string memberId, long windowIndex, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, CelestialBody launchBody, CelestialBody targetBody,
            double departureUT, double tofSeconds, bool prograde, int usedCandidateIndex,
            bool hasDepartureOverride, bool centreTiltRepinned, double ownPsiDeg,
            ref string arriveDecline, ref LiveShell shell, ref Orbit transferOrbit, ref double arrivalTurnDeg,
            ref double soiEntryUT, ref double departureTurnDeg, ref string engagedLine, ref LandingAim.Window landing,
            ref double laterSeconds, ref double cornerDeg)
        {
            string decline = arriveDecline, line = engagedLine;
            LiveShell flown = shell;
            Orbit transfer = transferOrbit;
            double turn = arrivalTurnDeg, entryUT = soiEntryUT, launchTurn = departureTurnDeg, corner = cornerDeg;
            bool took = MeetTheMoon(plan, windowIndex, arriveDecline == null, ownPsiDeg, shell.Inputs, EndAt(launchBody),
                targetBody, Fly, ref landing, ref arrivalTurnDeg, ref laterSeconds);
            arriveDecline = decline;
            engagedLine = line;
            shell = flown;
            transferOrbit = transfer;
            soiEntryUT = entryUT;
            departureTurnDeg = launchTurn;
            cornerDeg = corner;
            return took;

            bool Fly(double? psi, double later)
            {
                string d = decline;
                LiveShell f = flown;
                Orbit t = transfer;
                double way = turn, edge = entryUT, start = launchTurn;
                if (!TryAimAtTurnedEntry(memberId, windowIndex, plan, schedule, launchBody, targetBody, departureUT,
                        tofSeconds + later, prograde, usedCandidateIndex, hasDepartureOverride, centreTiltRepinned, psi,
                        ref d, ref f, ref t, ref way, ref edge, ref start,
                        out string aimedLine, out double aimedCorner, out string why)
                    || (later > 0.0 && LeavesTheSun(f, out why)))
                    return Refused(windowIndex, psi, later, why);
                decline = d;
                flown = f;
                transfer = t;
                turn = way;
                entryUT = edge;
                launchTurn = start;
                line = aimedLine;
                corner = aimedCorner;
                return true;
            }
        }

        // The same for a flight aimed from its burn round the Sun.
        private static bool MeetTheMoonFromBurn(
            IReadOnlyList<OrbitSegment> memberSegments, ReaimMissionPlan plan, long window, double tofSeconds,
            CelestialBody launchBody, CelestialBody targetBody, double burnUT, KeptLegFlight flight, double ownPsiDeg,
            ref LiveShell shell, ref LandingAim.Window landing, ref double arrivalTurnDeg,
            ref double laterSeconds, ref double cornerDeg)
        {
            LiveShell flown = shell;
            double corner = cornerDeg;
            bool took = MeetTheMoon(plan, window, true, ownPsiDeg, shell.Inputs, EndAt(null), targetBody,
                Fly, ref landing, ref arrivalTurnDeg, ref laterSeconds);
            shell = flown;
            cornerDeg = corner;
            return took;

            bool Fly(double? psi, double later)
            {
                LiveShell f = flown;
                if (!TryAimFromBurn(memberSegments, plan, window, tofSeconds + later, launchBody, targetBody, burnUT, flight, psi,
                        ref f, out double aimedCorner, out string why)
                    || (later > 0.0 && LeavesTheSun(f, out why)))
                    return Refused(window, psi, later, why);
                flown = f;
                corner = aimedCorner;
                return true;
            }
        }
    }
}
