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

        /// <summary>
        /// Why a route's stay cuts cannot go on this unit, or null when they can. Only a flat unit
        /// takes them: a scheduled unit's clock ignores a unit's cuts (it reads each launch's
        /// timing entry), and a re-aimed one plays its arrival off a trigger that knows nothing of
        /// a later cut. The cuts must be sorted, apart, inside the span and leave something to
        /// play: the span clock walks them in order. Pure.
        /// </summary>
        internal static string RefuseRouteStayCuts(
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, bool scheduled, bool reaimed,
            double spanStartUT, double spanEndUT)
        {
            if (scheduled)
                return StayCutRefusalScheduled;
            if (reaimed)
                return StayCutRefusalReaimed;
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
        // allows; a unit that cannot take them keeps its recorded length and cadence untouched.
        // The overlap cadence follows the span one: a self-overlapping unit's copies are placed
        // member by member and read no cuts, so a cut unit never overlaps itself.
        private static void ApplyRouteStayCuts(
            Mission mission, bool reaimed, double spanStartUT, double spanEndUT,
            MissionRelaunchSchedule relaunchSchedule, bool phaseLocked, double phasePeriod,
            ref IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts,
            ref double effectiveCadence, ref double effectiveOverlapCadence)
        {
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts = mission.DockedStayCuts;
            if (cuts == null || cuts.Count == 0)
                return;
            var ic = CultureInfo.InvariantCulture;
            string refusal = RefuseRouteStayCuts(cuts, relaunchSchedule != null, reaimed, spanStartUT, spanEndUT);
            if (refusal == null)
            {
                loiterCuts = cuts;
                double played = spanEndUT - spanStartUT - GhostPlaybackLogic.TotalCutLength(cuts);
                double requested = mission.LoopTimeUnit == LoopTimeUnit.Auto ? played : mission.LoopIntervalSeconds;
                double cadence = Math.Max(Math.Max(requested, played), LoopTiming.MinCycleDuration);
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
                $"span={(spanEndUT - spanStartUT).ToString("F2", ic)}s cadence={effectiveCadence.ToString("F2", ic)}s", 60.0);
        }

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
        }
    }
}
