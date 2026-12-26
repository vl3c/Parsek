using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // The builder half of a looped flight to another planet that starts on the ground of one
    // (GroundLaunch, todo REAIM-SOI-EDGE-DEPARTURE-JUMP). Its windows run on the clock of a moon launch
    // (MoonLaunchTiming), with that ground in the place of the moon.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The schedule of a flight whose launches are timed to the ground they start on, or null (and nothing
        /// changed) for every flight that does not start on ground or whose launch cannot turn: such a one launches on
        /// whole days of its planet. <paramref name="cuts"/> are the laps the unit leaves out. Pure apart from the log.
        /// The hour moves a launch by up to a day, so it needs that much more room between two of them. A flight
        /// without it would skip windows, and stays on whole days where those skip fewer.
        /// </summary>
        private static ReaimWindowPlanner.ReaimWindowSchedule? ResolveGroundLaunch(
            in LaunchPlanRequest request, ReaimMissionPlan plan, int transferMemberIndex,
            ReaimWindowPlanner.ReaimWindowSchedule even, List<GhostPlaybackLogic.LoopCut> cuts,
            List<GhostPlaybackLogic.LoopCut> launchSideCuts, bool keepFirstLeg, string moonRefusal, bool roomToWaitAtTarget, LaunchPlan launch,
            double playedSpanSeconds)
        {
            if (request.Settings.FollowsEarlierRules || GroundLaunch.OffForTesting || launch.KeepsWholeDays)
                return null;
            DecideDepartureTurn(
                request, request.Extraction, plan, transferMemberIndex, even,
                out OrbitDepartureTurn.EligibilityInputs inputs, out _);
            bool longDay = OrbitDepartureTurn.IsLongDay(inputs);
            // A path with its big burn round the Sun turns up to it with the planet's place there, and a long day's hour
            // points the ground elsewhere: the flight is not aimed (its loop=refused line says launch-launch-day).
            if (inputs.LaunchOrbitOnly || !(Math.Abs(inputs.LaunchDaySeconds) > 0.0) || (plan.KeptLeg != null && longDay))
                return null;
            inputs.LaunchTimeTurns = true;
            string decline = OrbitDepartureTurn.DecideEligibility(inputs, out string detail);
            var sched = default(ReaimWindowPlanner.ReaimWindowSchedule);
            if (decline == null)
            {
                IBodyInfo bodies = request.Bodies;
                LaunchPlan first = launch.Copy();
                bool cut = cuts.Count > 0 && GhostPlaybackLogic.TotalCutLength(cuts) < request.Span;
                double cutBeforeDeparture = cut
                    ? plan.RecordedDepartureUT - GhostPlaybackLogic.CompressSpanUT(plan.RecordedDepartureUT, cuts) : 0.0;
                first.PhaseAnchorUT = even.PhaseAnchorUT + cutBeforeDeparture;
                first.LoiterCuts = cut ? cuts : null;
                sched = MoonLaunchPlanner.Plan(
                    null, Math.Abs(inputs.LaunchDaySeconds),
                    bodies.OrbitPeriod(plan.LaunchBody), bodies.OrbitPeriod(plan.TargetBody),
                    plan.RecordedDepartureUT, plan.RecordedTransferTofSeconds, cutBeforeDeparture, cutBeforeDeparture,
                    request.SpanStartUT, request.SpanEndUT, request.ReferenceUT, moonExitUT: request.SpanStartUT,
                    launchNotBeforeUT: request.ReferenceUT,
                    waitAtTargetSeconds: WaitToKeepRoomFor(
                        request, plan, launchSideCuts, first, even.CadenceSeconds, roomToWaitAtTarget, out _),
                    ground: new GroundLaunch(plan.LaunchBody, inputs.LaunchDaySeconds, longDay),
                    stayCutSeconds: plan.KeptLeg?.LeftOutSeconds ?? 0.0, playedSpanSeconds: playedSpanSeconds);
                if (!sched.Valid)
                    decline = MoonLaunchPlanner.DeclineSchedule + sched.Reason;
                else if (!sched.MoonLaunch.Ground.LongDay
                    && FliesMoreWindowsOnWholeDays(request, playedSpanSeconds, sched, keepFirstLeg, moonRefusal, roomToWaitAtTarget, launch))
                    decline = "no-room";
                else
                {
                    LaterPieceSet pieces = LaunchPiecesOf(request.Committed, inputs, sched, plan);
                    decline = pieces.Decline;
                    detail = pieces.DeclinedPieceId;
                }
            }
            if (!SuppressLogging)
                ParsekLog.Info("Reaim", $"MissionLoopUnit: mission='{request.Mission.Name}' ground launch {plan.LaunchBody}->{plan.TargetBody} "
                    + (decline == null ? "TIMED to its ground: " + sched.MoonLaunch.Describe()
                        : $"keeps whole days: reason={decline}" + (detail != null ? $" at={detail}" : string.Empty)));
            return decline == null ? sched : (ReaimWindowPlanner.ReaimWindowSchedule?)null;
        }

        // Asked only of a flight that the day costs a window; the unit is then worked out unseen on whole days.
        private static bool FliesMoreWindowsOnWholeDays(
            in LaunchPlanRequest request, double playedSpanSeconds, in ReaimWindowPlanner.ReaimWindowSchedule byTheHour,
            bool keepFirstLeg, string moonRefusal, bool roomToWaitAtTarget, LaunchPlan launch)
        {
            double window = byTheHour.SynodicPeriodSeconds, span = playedSpanSeconds > 0.0 ? playedSpanSeconds : request.Span;
            if (byTheHour.CadenceSeconds <= (Math.Max(1.0, Math.Ceiling(span / window - 1e-9)) + 0.5) * window)
                return false;
            LaunchPlan trial = launch.Copy();
            trial.KeepsWholeDays = true;
            using (ParsekLog.SuppressScope())
                ApplyReaim(request, keepFirstLeg, moonRefusal, roomToWaitAtTarget, trial);
            return trial.Reaim.HasValue && trial.CadenceSeconds < byTheHour.CadenceSeconds - 0.5 * window;
        }

        /// <summary>
        /// Lets the windows of such a flight turn (<see cref="EngageMoonTurn"/>), on <paramref name="plan"/> with the
        /// recordings that turn with the ship. A unit that may not launches on whole days of its planet, with today's
        /// look at the edge; one Info line says why. Pure apart from the log.
        /// </summary>
        private static void StampGroundTurn(
            in LaunchPlanRequest request, OrbitDepartureTurn.EligibilityInputs inputs,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, ref ReaimMissionPlan plan)
        {
            inputs.LaunchTimeTurns = true;
            string decline = OrbitDepartureTurn.DecideEligibility(inputs, out string detail);
            if (decline == null)
            {
                plan.LaunchPieces = LaunchPiecesOf(request.Committed, inputs, schedule, plan);
                decline = plan.LaunchPieces.Decline;
                detail = plan.LaunchPieces.DeclinedPieceId;
            }
            plan.MoonTurnEligible = decline == null;
            // The one or the other turns the launch side: these launches wait for nothing before the exit.
            plan.DepartureTurnEligible = false;
            plan.DepartureTurnDecline = OrbitDepartureTurn.ReasonLaunchTimeTurns;
            if (decline != null && !SuppressLogging)
                ParsekLog.Info("Reaim", $"MissionLoopUnit: mission='{request.Mission.Name}' ground launch turn not eligible reason={decline}"
                    + (detail != null ? $" at={detail}" : string.Empty)
                    + $": leaves {plan.LaunchBody} on whole days of it");
        }

        // The later recordings of the launch side that turn with the transfer member.
        private static LaterPieceSet LaunchPiecesOf(
            IReadOnlyList<Recording> committed, in OrbitDepartureTurn.EligibilityInputs inputs,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, ReaimMissionPlan plan)
            => OrbitDepartureTurn.IdentifyLaunchPieces(inputs, committed,
                r => ReaimMemberKey.Compute(r.RecordingId, r.OrbitSegments, plan, schedule).Eligible,
                id => plan.LaterPieces != null && Array.IndexOf(plan.LaterPieces.TurnedIds, id) >= 0);
    }
}
