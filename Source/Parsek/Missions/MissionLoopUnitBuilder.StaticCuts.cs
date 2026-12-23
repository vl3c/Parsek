using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A supply route's docked time left out of its loop (Mission.DockedStayCuts,
    // docs/dev/plans/plan-route-instant-docks.md).
    internal static partial class MissionLoopUnitBuilder
    {
        internal const string StayCutRefusalScheduled = "scheduled-unit";
        internal const string StayCutRefusalReaimed = "re-aimed-unit";
        internal const string StayCutRefusalInvalid = "invalid-cuts";
        internal const string StayCutRefusalLadder = "station-ladder";
        internal const string StayCutRefusalTimedLater = "timed-event-after-cut";
        internal const string StayCutRefusalNoWindow = "no-launch-window";

        /// <summary>
        /// Why a route's stay cuts cannot go on this unit, or null when they can. A flat unit takes
        /// them (<see cref="GhostPlaybackLogic.LoopUnit.LoiterCuts"/>); a scheduled one has them when
        /// its schedule was built with them (<see cref="RefuseScheduledStayCuts"/>), never on the
        /// unit, whose cuts its clock ignores; a station ladder waits at orbiting stations and a
        /// re-aimed unit plays its arrival off a trigger that knows nothing of a later cut. A cut
        /// before the flight (<paramref name="leadCuts"/>) moves the start, so a flat unit needs a
        /// launch window to move. Pure.
        /// </summary>
        internal static string RefuseRouteStayCuts(
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, int leadCuts, MissionRelaunchSchedule schedule,
            bool reaimed, bool phaseLocked, double spanStartUT, double spanEndUT)
        {
            if (schedule != null)
            {
                if (schedule.CarriesStayCuts)
                    return null;
                return RefuseScheduledStayCuts(
                    cuts, leadCuts, schedule.IsStationLadder, schedule.LastTimedEventUT, spanStartUT, spanEndUT)
                    ?? StayCutRefusalScheduled;
            }
            if (reaimed)
                return StayCutRefusalReaimed;
            return RefuseInvalidCuts(cuts, spanStartUT, spanEndUT)
                ?? (leadCuts > 0 && !phaseLocked ? StayCutRefusalNoWindow : null);
        }

        /// <summary>
        /// Why a relaunch schedule cannot leave these cuts out of every launch, or null when it can.
        /// A cut after the flight must lie after everything the schedule times
        /// (<paramref name="lastTimedEventUT"/>): it moves whatever comes after it. Asked before the
        /// schedule is built with them, and by <c>RouteStaySwitch</c> of the unit that runs without
        /// them, which may not be built dry. Pure.
        /// </summary>
        internal static string RefuseScheduledStayCuts(
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, int leadCuts, bool ladder, double lastTimedEventUT,
            double spanStartUT, double spanEndUT)
        {
            if (ladder)
                return StayCutRefusalLadder;
            string invalid = RefuseInvalidCuts(cuts, spanStartUT, spanEndUT);
            if (invalid != null)
                return invalid;
            // False for a NaN, so an unknown event refuses.
            return leadCuts >= cuts.Count || lastTimedEventUT <= cuts[leadCuts].StartUT
                ? null : StayCutRefusalTimedLater;
        }

        // The mission's stay cuts for the relaunch schedule about to be built; null without any or
        // when the schedule cannot take them (ApplyRouteStayCuts then logs why).
        private static MissionRelaunchSchedule.StayCuts ResolveScheduleStayCuts(
            Mission mission, in ConstraintExtraction extraction, double spanStartUT, double spanEndUT)
        {
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts = mission.DockedStayCuts;
            if (cuts == null || cuts.Count == 0
                || RefuseScheduledStayCuts(cuts, mission.DockedStayLeadCuts, false,
                    MissionRelaunchSchedule.StayCuts.LastTimedEventUT(extraction.Constraints, extraction.UT0),
                    spanStartUT, spanEndUT) != null)
                return null;
            return new MissionRelaunchSchedule.StayCuts(cuts, mission.DockedStayLeadCuts, spanEndUT - spanStartUT);
        }

        private static double PlayedSpan(MissionRelaunchSchedule.StayCuts stayCuts, double span)
            => stayCuts == null ? span : stayCuts.PlayedSeconds;

        // The relaunch throttle: the asked period, never under the played run. `cadence` is that for
        // the recorded run.
        private static double ScheduleSpacing(Mission mission, MissionRelaunchSchedule.StayCuts stayCuts, double cadence)
            => stayCuts == null ? cadence : RequestedCadence(mission, stayCuts.PlayedSeconds);

        private static double RequestedCadence(Mission mission, double played)
        {
            double requested = mission.LoopTimeUnit == LoopTimeUnit.Auto ? played : mission.LoopIntervalSeconds;
            return Math.Max(Math.Max(requested, played), LoopTiming.MinCycleDuration);
        }

        // The cuts must be sorted, apart, inside the span and leave something to play: the span
        // clock walks them in order.
        private static string RefuseInvalidCuts(
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, double spanStartUT, double spanEndUT)
        {
            double from = spanStartUT;
            for (int i = 0; i < cuts.Count; i++)
            {
                // Each test is false for a NaN, so an unknown number refuses.
                if (!(cuts[i].LengthSeconds > 0.0) || !(cuts[i].StartUT >= from) || !(cuts[i].EndUT <= spanEndUT))
                    return StayCutRefusalInvalid;
                from = cuts[i].EndUT;
            }
            return GhostPlaybackLogic.TotalCutLength(cuts) < spanEndUT - spanStartUT ? null : StayCutRefusalInvalid;
        }

        // Puts the mission's stay cuts on a flat unit and lets it repeat as fast as the cut run
        // allows; a unit that cannot take them keeps its recorded length and cadence untouched, and a
        // schedule that has them needs nothing more. Docked time left out before the flight starts
        // the run later by it: the first launch is the first one at or after the loop's own floor
        // that is a launch window plus that time.
        // The overlap cadence follows the span one: a self-overlapping unit's copies are placed
        // member by member and read no cuts, so a cut unit never overlaps itself.
        private static void ApplyRouteStayCuts(
            Mission mission, bool reaimed, double spanStartUT, double spanEndUT,
            MissionRelaunchSchedule relaunchSchedule, bool phaseLocked, double phasePeriod,
            ref IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts, ref double phaseAnchorUT,
            ref double effectiveCadence, ref double effectiveOverlapCadence)
        {
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts = mission.DockedStayCuts;
            if (cuts == null || cuts.Count == 0)
                return;
            var ic = CultureInfo.InvariantCulture;
            string refusal = RefuseRouteStayCuts(
                cuts, mission.DockedStayLeadCuts, relaunchSchedule, reaimed, phaseLocked, spanStartUT, spanEndUT);
            double lead = MissionRelaunchSchedule.StayCuts.LeadOf(cuts, mission.DockedStayLeadCuts);
            if (refusal == null && relaunchSchedule == null)
            {
                loiterCuts = cuts;
                if (lead > 0.0)
                    phaseAnchorUT = MissionPeriodicity.NextWindow(
                        phaseAnchorUT + lead, phasePeriod, FirstLaunchFloorUT(mission, spanEndUT));
                double played = spanEndUT - spanStartUT - GhostPlaybackLogic.TotalCutLength(cuts);
                double cadence = RequestedCadence(mission, played);
                if (phaseLocked)
                    // The quantizer forgives a 1e-9 shortfall; the played run must not.
                    cadence = Math.Max(QuantizeCadenceToMultipleOfP(cadence, phasePeriod), played);
                effectiveCadence = cadence;
                effectiveOverlapCadence = cadence;
            }
            if (SuppressLogging)
                return;
            ParsekLog.InfoRateLimited("Mission", "route-stay-cuts-" + (mission.Id ?? "") + "-" + (refusal ?? "taken"),
                $"MissionLoopUnit: mission='{mission.Name}' stay cuts {(refusal == null ? "taken" : "refused: " + refusal)} " +
                $"cuts={cuts.Count.ToString(ic)} cut={GhostPlaybackLogic.TotalCutLength(cuts).ToString("F2", ic)}s " +
                (lead > 0.0 ? $"startsLater={lead.ToString("F2", ic)}s firstLaunch={phaseAnchorUT.ToString("F2", ic)} " : "") +
                $"span={(spanEndUT - spanStartUT).ToString("F2", ic)}s cadence={effectiveCadence.ToString("F2", ic)}s", 60.0);
        }

        // No launch before the loop was started, nor before the recorded run has ended.
        private static double FirstLaunchFloorUT(Mission mission, double spanEndUT)
            => double.IsNaN(mission.LoopAnchorUT) ? spanEndUT : Math.Max(mission.LoopAnchorUT, spanEndUT);

        // The signature token of a mission's stay cuts; nothing for a mission without any, so
        // every other signature stays byte-identical.
        private static void AppendRouteStayCuts(System.Text.StringBuilder sb, Mission mission)
        {
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts = mission.DockedStayCuts;
            if (cuts == null || cuts.Count == 0)
                return;
            var ic = CultureInfo.InvariantCulture;
            sb.Append("SC:");
            for (int i = 0; i < cuts.Count; i++)
            {
                sb.Append(cuts[i].StartUT.ToString("R", ic)).Append('+')
                    .Append(cuts[i].LengthSeconds.ToString("R", ic)).Append(',');
            }
            sb.Append('|');
            if (mission.DockedStayLeadCuts > 0)
                sb.Append("SL:").Append(mission.DockedStayLeadCuts.ToString(ic)).Append('|');
        }
    }
}
