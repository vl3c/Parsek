using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Docked time left out of a loop: a supply route's (Mission.DockedStayCuts) or a looped
    // mission's own (MissionStayCuts), docs/dev/plans/plan-route-instant-docks.md.
    internal static partial class MissionLoopUnitBuilder
    {
        internal const string StayCutRefusalScheduled = "scheduled-unit";
        internal const string StayCutRefusalReaimed = "re-aimed-unit";
        internal const string StayCutRefusalInvalid = "invalid-cuts";
        internal const string StayCutRefusalLadder = "station-ladder";
        internal const string StayCutRefusalTimedLater = "timed-event-after-cut";
        internal const string StayCutRefusalNoWindow = "no-launch-window";
        internal const string StayCutRefusalOverlap = "overlapping-copies";

        // A route hands its cuts over; every other mission's are planned here, where every scene's
        // units and the Missions window's come from, so all of them play the same run. The Missions
        // window builds each frame: the plan is kept on the mission until what the loop draws
        // changes. A build without bodies (no lengths on the ground) plans none. Null when there are none.
        private static IReadOnlyList<GhostPlaybackLogic.LoopCut> ResolveStayCuts(
            Mission mission, RecordingTree tree, IReadOnlyList<Recording> committed, List<int> memberIndices,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            double spanStartUT, double spanEndUT, IBodyInfo bodyInfo, out int leadCuts)
        {
            leadCuts = mission.DockedStayLeadCuts;
            if (mission.IsRouteOwned || mission.DockedStayCuts != null || bodyInfo == null)
                return mission.DockedStayCuts;
            leadCuts = 0;
            if (!HasDock(tree))
                return null;
            var drawn = new List<MissionStayCutPlan.DrawnRecording>(memberIndices.Count);
            for (int i = 0; i < memberIndices.Count; i++)
            {
                GhostPlaybackLogic.LoopUnit.MemberWindow w = memberWindows[memberIndices[i]];
                drawn.Add(new MissionStayCutPlan.DrawnRecording
                {
                    Recording = committed[memberIndices[i]], StartUT = w.StartUT, EndUT = w.EndUT
                });
            }
            // Dropped stages and the like ride on a member's clock: they would jump too. One linked
            // to a recording the loop leaves out is not drawn.
            List<Recording> riders = CollectLoopRiders(committed, memberIndices, tree.Id);
            for (int i = 0; i < riders.Count; i++)
            {
                if (riders[i].LoopSyncParentIdx < 0 || memberWindows.ContainsKey(riders[i].LoopSyncParentIdx))
                    drawn.Add(new MissionStayCutPlan.DrawnRecording
                    {
                        Recording = riders[i], StartUT = riders[i].StartUT, EndUT = riders[i].EndUT
                    });
            }
            MissionStayCutPlan plan = mission.StayCutPlan;
            if (plan == null || !plan.Matches(tree.BranchPoints, drawn))
                mission.StayCutPlan = plan =
                    MissionStayCuts.Plan(
                        tree.Recordings, tree.BranchPoints, drawn, spanStartUT, spanEndUT, bodyInfo.Radius);
            if (!plan.Logged && !SuppressLogging)
            {
                plan.Logged = true;
                if (plan.Cuts.Count + plan.Kept.Count > 0)
                    ParsekLog.Info("Mission",
                        MissionStayCuts.FormatLogLine(mission.Name, spanStartUT, spanEndUT, plan));
            }
            if (plan.Cuts.Count == 0)
                return null;
            var cuts = new List<GhostPlaybackLogic.LoopCut>(plan.Cuts.Count);
            for (int i = 0; i < plan.Cuts.Count; i++)
                cuts.Add(new GhostPlaybackLogic.LoopCut
                {
                    StartUT = plan.Cuts[i].StartUT, LengthSeconds = plan.Cuts[i].LengthSeconds
                });
            leadCuts = plan.LeadCuts;
            return cuts;
        }

        private static bool HasDock(RecordingTree tree)
        {
            for (int i = 0; tree.BranchPoints != null && i < tree.BranchPoints.Count; i++)
            {
                if (tree.BranchPoints[i] != null && tree.BranchPoints[i].Type == BranchPointType.Dock)
                    return true;
            }
            return false;
        }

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

        // The stay cuts for the relaunch schedule about to be built; null without any or
        // when the schedule cannot take them (ApplyStayCuts then logs why).
        private static MissionRelaunchSchedule.StayCuts ResolveScheduleStayCuts(
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, int leadCuts, in ConstraintExtraction extraction, double spanStartUT, double spanEndUT)
        {
            if (cuts == null || cuts.Count == 0
                || RefuseScheduledStayCuts(cuts, leadCuts, false,
                    MissionRelaunchSchedule.StayCuts.LastTimedEventUT(extraction.Constraints, extraction.UT0),
                    spanStartUT, spanEndUT) != null)
                return null;
            return new MissionRelaunchSchedule.StayCuts(cuts, leadCuts, spanEndUT - spanStartUT);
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

        // Puts the stay cuts on a flat unit and lets it repeat as fast as the cut run
        // allows; a unit that cannot take them keeps its recorded length and cadence untouched, and a
        // schedule that has them needs nothing more. Docked time left out before the flight starts
        // the run later by it: the first launch is the first one at or after the loop's own floor
        // that is a launch window plus that time.
        // The overlap cadence follows the span one: a self-overlapping unit's copies are placed
        // member by member and read no cuts, so a cut unit never overlaps itself.
        // A player's mission whose interval is shorter than even the cut run launches the next copy
        // before the last one ends; it keeps that number and the recorded run.
        private static void ApplyStayCuts(
            Mission mission, IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, int leadCuts,
            double autoLoopIntervalSeconds, bool reaimed, double spanStartUT, double spanEndUT,
            MissionRelaunchSchedule relaunchSchedule, bool phaseLocked, double phasePeriod,
            ref IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts, ref double phaseAnchorUT,
            ref double effectiveCadence, ref double effectiveOverlapCadence)
        {
            if (cuts == null || cuts.Count == 0)
                return;
            var ic = CultureInfo.InvariantCulture;
            double played = spanEndUT - spanStartUT - GhostPlaybackLogic.TotalCutLength(cuts);
            string refusal = RefuseRouteStayCuts(
                cuts, leadCuts, relaunchSchedule, reaimed, phaseLocked, spanStartUT, spanEndUT);
            if (refusal == null && relaunchSchedule == null && !mission.IsRouteOwned
                && CopiesOverlap(mission, autoLoopIntervalSeconds, phaseLocked ? phasePeriod : double.NaN, played))
                refusal = StayCutRefusalOverlap;
            double lead = MissionRelaunchSchedule.StayCuts.LeadOf(cuts, leadCuts);
            if (refusal == null && relaunchSchedule == null)
            {
                loiterCuts = cuts;
                if (lead > 0.0)
                    phaseAnchorUT = MissionPeriodicity.NextWindow(
                        phaseAnchorUT + lead, phasePeriod, FirstLaunchFloorUT(mission, spanEndUT));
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

        // The launch-to-launch period step 6 reads (the global interval for Auto) against the cut run.
        private static bool CopiesOverlap(
            Mission mission, double autoLoopIntervalSeconds, double phasePeriod, double played)
        {
            double period = Math.Max(LoopTiming.MinCycleDuration,
                mission.LoopTimeUnit == LoopTimeUnit.Auto ? autoLoopIntervalSeconds : mission.LoopIntervalSeconds);
            if (!double.IsNaN(phasePeriod))
                period = QuantizeCadenceToMultipleOfP(period, phasePeriod);
            // The quantizer forgives a 1e-9 shortfall; so does this. False for a NaN period: overlap.
            return !(period >= played * (1.0 - 1e-9));
        }

        // No launch before the loop was started, nor before the recorded run has ended.
        private static double FirstLaunchFloorUT(Mission mission, double spanEndUT)
            => double.IsNaN(mission.LoopAnchorUT) ? spanEndUT : Math.Max(mission.LoopAnchorUT, spanEndUT);

        // The signature token of a route's stay cuts; nothing for a mission without any, so every
        // other signature stays byte-identical. A player's mission needs none: its cuts follow from
        // the tree, the selection and the bodies the signature holds already.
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
