using System;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // The path each window of a flight between planets flies (rule G7, docs/dev/route-and-loop-rules.md). Settled
    // last: the room the paths have is what the cuts, the waits and the early launches leave of the cadence.
    internal static partial class MissionLoopUnitBuilder
    {
        // A flight that is not tied to the turn of its launch planet leaves on any of this many instants a window.
        private const double WindowPathSteps = 360.0;

        /// <summary>Test-only: every window flies the even step and the recorded flight time.</summary>
        internal static bool FliesEvenStepsForTesting;

        /// <summary>Gives every window of <paramref name="launch"/> its own path, or says why it keeps the even
        /// step and the recorded flight time.</summary>
        private static void ChooseWindowPaths(in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (!launch.Reaim.HasValue || !launch.ReaimSchedule.HasValue || !launch.ReaimSchedule.Value.Valid)
                return;
            bool firstTurnsNow = false;
            string decline = DecideWindowPaths(request, launch, out WindowPathTerms terms);
            if (decline == null)
            {
                ReaimWindowPlanner.ReaimWindowSchedule schedule = launch.ReaimSchedule.Value;
                schedule.Paths = WindowPaths.For(terms);
                launch.ReaimSchedule = schedule;
                ReaimMissionPlan plan = launch.Reaim.Value;
                if (plan.LandingTurnEligible)
                    plan.LandingHold.WindowOffsetSeconds = schedule.Paths.ArrivalOffsetSeconds;
                if (plan.DepartureTurnNoRoomBeforeFirst)
                {
                    plan.DepartureTurnNoRoomBeforeFirst = !OrbitDepartureTurn.FirstCopyHasRoom(
                        launch.PhaseAnchorUT + schedule.Paths.DepartureOffsetSeconds(0), request.SpanEndUT,
                        request.Bodies.RotationPeriod(plan.LaunchBody));
                    firstTurnsNow = !plan.DepartureTurnNoRoomBeforeFirst;
                }
                launch.Reaim = plan;
            }
            if (!SuppressLogging)
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{request.Mission.Name}' " + (decline == null
                        ? "each window flies its own path near the recorded flight time: "
                            + launch.ReaimSchedule.Value.Paths.DescribeRoom() + ", first " + launch.ReaimSchedule.Value.Paths.Describe(0)
                            + (firstTurnsNow ? ", which leaves room before it: window 0 turns its departure too" : string.Empty)
                        : "every window flies the recorded flight time on the even step reason=" + decline));
        }

        /// <summary>Why no window of the unit gets a path of its own; null when they do. Pure.</summary>
        private static string DecideWindowPaths(in LaunchPlanRequest request, LaunchPlan launch, out WindowPathTerms terms)
        {
            terms = default(WindowPathTerms);
            ReaimMissionPlan plan = launch.Reaim.Value;
            ReaimWindowPlanner.ReaimWindowSchedule schedule = launch.ReaimSchedule.Value;
            IBodyInfo bodies = request.Bodies;
            if (request.Settings.FollowsEarlierRules)
                return DeclineEarlierRun;
            if (FliesEvenStepsForTesting)
                return "test";
            if (schedule.MoonLaunch != null)
                return "starts-at-a-moon";
            if (plan.KeptLeg != null || plan.FlightRows != null || plan.DepartedFromHeliocentricPark)
                return "stops-round-the-sun";
            if (launch.Descent.MemberIndices != null || plan.ArrivalRestitchEligible)
                return "lands-from-a-parking-orbit";
            if (launch.TransferMemberIndex < 0 || !OrbitArrivalTurn.IsSystemRoot(plan.CommonAncestor, bodies.ReferenceBodyName))
                return "not-between-planets";
            // A path is looked for the way round the Sun the planets go, in less than one lap.
            double mu = bodies.GravParameter(plan.CommonAncestor);
            if (plan.HeliocentricLeg.inclination > 90.0)
                return "flown-backwards";
            if (plan.HeliocentricLeg.eccentricity < 1.0 && !ReaimWindowPlanner.IsUnderOneRevolution(
                    plan.RecordedTransferTofSeconds, plan.HeliocentricLeg.semiMajorAxis, mu))
                return "over-one-lap";
            TourBody from = (bodies as ITourBodies)?.Find(plan.LaunchBody), to = (bodies as ITourBodies)?.Find(plan.TargetBody);
            if (from == null || to == null || !(mu > 0.0) || !(schedule.TofSeconds > 0.0))
                return "no-orbits";

            double synodic = schedule.SynodicPeriodSeconds, cadence = launch.CadenceSeconds;
            double day = Math.Abs(bodies.RotationPeriod(plan.LaunchBody));
            bool spins = day > 0.0 && !double.IsInfinity(day);
            double fine = synodic / WindowPathSteps;
            // Where nothing waits an early launch out, only a whole day keeps the launch place where it was.
            double step = !spins || launch.LaunchHold.Engaged || TurnsInPlace(plan) ? spins ? Math.Min(day, fine) : fine : day;
            double shift = WindowPaths.MaxShiftWindows * synodic, longer = WindowPaths.NearTime * schedule.TofSeconds;
            double spare = cadence - PlayedSeconds(request, launch) - LongestArrivalWait(plan, launch)
                - (spins && !TurnsInPlace(plan) ? day : 0.0);
            double part = Math.Min(1.0, spare / (2.0 * shift + longer));
            if (!(part > 0.0) || !(shift * part >= step))
                return "no-room";
            double earlier = launch.PhaseAnchorUT - (spins && !TurnsInPlace(plan) ? day : 0.0) - request.LaunchNotBeforeUT;
            terms = new WindowPathTerms
            {
                Launch = from, Target = to, RootMu = mu,
                LaunchRadius = bodies.Radius(plan.LaunchBody), TargetRadius = bodies.Radius(plan.TargetBody),
                RecordedDepartureUT = plan.RecordedDepartureUT, RecordedFlightSeconds = schedule.TofSeconds,
                FirstDepartureUT = schedule.FirstDepartureUT, CadenceSeconds = schedule.CadenceSeconds, SynodicSeconds = synodic,
                StepSeconds = step, MaxShiftSeconds = shift * part,
                // The longer way of a dear window may take what the others leave.
                MaxLaterSeconds = spare - 2.0 * shift * part,
                MayLeave = plan.MayLeaveTheSun, MayBend = ReaimPlaybackResolver.MayTurnArrival(plan),
                Side = ReaimPlaybackResolver.MayTurnArrival(plan) && plan.ArrivalLeg.bodyName == plan.TargetBody
                    ? ArrivalSide.Of(plan.ArrivalLeg, to.Mu, plan.RecordedArrivalUT) : default,
                FirstMaxEarlierSeconds = request.LaunchNotBeforeUT > request.ReferenceUT ? earlier : Math.Max(0.0, earlier),
            };
            return null;
        }

        private static double PlayedSeconds(in LaunchPlanRequest request, LaunchPlan launch)
        {
            double cut = GhostPlaybackLogic.TotalCutLength(launch.LoiterCuts);
            return cut > 0.0 && cut < request.Span ? request.Span - cut : request.Span;
        }

        // The longest any window waits at the target for what it is lined up with.
        private static double LongestArrivalWait(in ReaimMissionPlan plan, LaunchPlan launch)
        {
            if (!(launch.ArrivalHold.HoldSeconds > 0.0) || (plan.LandingTurnEligible && plan.LandingHold.EveryWindowTurns))
                return 0.0;
            double period = launch.ArrivalHold.AlignPeriodSeconds;
            if (!(period > 0.0))
                return launch.ArrivalHold.HoldSeconds;
            return launch.ArrivalHold.IsJointHold ? period * (1 + launch.ArrivalHold.JointMaxWholeHoldPeriods) : period;
        }
    }
}
