using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // A direct landing on a slowly turning target (LandingAim): every launch turns its way in to the ground,
    // so none needs the room for a whole target day that a landing waiting at the edge reserves.
    internal static partial class MissionLoopUnitBuilder
    {
        // What a window's turned way in has to cancel: the unit's own clock terms, as the span clock reads
        // them from the unit.
        private static LandingTurnHold.Terms LandingHoldTerms(
            in ArrivalHoldPlanner.ArrivalHoldResult hold, double cadenceSeconds, MoonLaunchTiming moonLaunch,
            bool atAMoon, in ClockOfTheTurn clock,
            double firstArrivalShiftSeconds, in SpeedLimits limits)
            => new LandingTurnHold.Terms
            {
                FirstHoldSeconds = hold.HoldSeconds,
                CadenceSeconds = cadenceSeconds,
                TargetDaySeconds = hold.AlignPeriodSeconds,
                IsMoonOrbit = atAMoon,
                WaitsInOrbit = clock.WaitsInOrbit,
                GroundDaySeconds = clock.Place.PeriodSeconds,
                GroundKeepsItsDirection = clock.Place.KeepsItsDirection,
                GroundAheadSeconds = clock.Place.AheadSeconds,
                GroundDegreesOf = clock.Place.DegreesOf,
                ClockDegreesOf = clock.DegreesOf,
                PathDegreesOf = clock.PathDegreesOf,
                WaitSecondsOf = clock.WaitSecondsOf,
                LandsEverySeconds = clock.LandsEverySeconds,
                FirstArrivalShiftSeconds = firstArrivalShiftSeconds,
                Limits = limits,
                WindowOffsetSeconds = moonLaunch == null ? (Func<long, double>)null : moonLaunch.DepartureOffsetSeconds,
            };

        // Whether a hold at the target fits the cadence: room for the longest wait, or, where every launch
        // turns its way in to the ground and none waits, for the flight alone. Every room question about a
        // landing's hold goes through here, so a cadence that kept no room is never asked for it.
        private static bool LandingFits(
            double compressedSpanSeconds, double alignPeriodSeconds, double launchHoldPeriodSeconds,
            double cadenceSeconds, bool roomToWaitAtTarget)
            => WholeAlignPeriodFits(
                compressedSpanSeconds, roomToWaitAtTarget ? alignPeriodSeconds : LandingTurnHold.HoldSnapSeconds,
                launchHoldPeriodSeconds, cadenceSeconds);

        // The clock's answer for a landing turn: the turn the window was drawn with. Where every launch turns
        // its way in, or its moon turns by itself, a window whose build failed still answers a turn that has
        // the landing place there: its ghost shows a step where the way down starts, and lands on its spot.
        private static Func<long, double> LandingTurnAnswer(
            LandingTurnHold.Terms hold, Func<long, ReaimPlaybackResolver.WindowDecision> decisionOf)
            => window =>
            {
                ReaimPlaybackResolver.WindowDecision d = decisionOf(window);
                double turned = d.Reaimed || !hold.TurnsWithoutAPath ? d.OrbitArrivalTurnDeg : hold.TurnWithoutAPath(window);
                return hold.ClockDegrees(window, turned);
            };

        /// <summary>
        /// True when every launch of the unit turns its way in to its landing place
        /// (<see cref="LandingTurnHold.Terms.EveryWindowTurns"/>), so its launches need no room to wait at the
        /// target and fly every transfer window. Whether the landing may turn is only known once the holds
        /// and the arrival are settled, so the unit is first worked out unseen without that room, on a copy of
        /// <paramref name="launch"/>. Asked only of a unit that touches the ground of a
        /// slowly turning body, and never of a run that finishes on the earlier rules, whose landings wait.
        /// Changes nothing itself.
        /// </summary>
        private static bool LandsWithoutWaiting(
            in LaunchPlanRequest request, bool keepFirstLeg, string moonRefusal, LaunchPlan launch)
        {
            if (request.Settings.FollowsEarlierRules || request.ForceFaithful || request.Extraction.Constraints == null || !request.Extraction.Constraints.Exists(c =>
                    c.Kind == ConstraintKind.Rotation && c.PeriodSeconds > LandingTurnHold.SlowTargetDaySeconds))
                return false;
            LaunchPlan trial = launch.Copy();
            using (ParsekLog.SuppressScope())
                ApplyReaim(request, keepFirstLeg, moonRefusal, false, trial);
            return trial.Reaim.HasValue && trial.Reaim.Value.LandingHold.EveryWindowTurns;
        }
    }
}
