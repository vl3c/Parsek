using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;

namespace Parsek
{
    // Which part flown over the target's ground the re-timed wait lines up with (todo
    // REAIM-AIRLESS-CAPTURE-SETS-LANDING-CLOCK). The rotation constraint names the first. Over a body with no
    // air a low capture burn is recorded as Approach and comes first, so the planet stood right for the burn
    // and, from the cut of the parking orbit on, off by the cut's rotation for the landing.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// <paramref name="first"/>, the destination loiter re-timed for the first part over the target's
        /// ground, or the same parking orbit re-timed for the ground part after its cut, when the first part lies
        /// before that cut and everything before it can be turned back onto its orbit by the time cut
        /// (<see cref="GhostPlaybackLogic.DecideArrivalCutShift"/>). <paramref name="first"/> comes back
        /// unchanged for every other unit; one Info line says which where the first part lies before the cut.
        /// Pure apart from the log.
        /// </summary>
        private static DestinationLoiterTrim.DestinationLoiterTrimResult ServeTheLanding(
            string missionName, in DestinationLoiterTrim.DestinationLoiterTrimResult first,
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            ConstraintExtraction extraction, ReaimMissionPlan plan,
            IReadOnlyList<ReaimLoiterCompressor.LoiterRun> loiterRuns,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> launchSideCuts,
            double phaseAnchorUT, double spanStartUT, double span, TransitedBodyRotationMode mode, IBodyInfo bodyInfo,
            double effectiveCadence, double launchHoldPeriodSeconds, bool parkingTriggerTimesArrival,
            bool roomToWaitAtTarget, bool turnsPastMoons, in LaunchPlanRequest request)
        {
            if (!first.Applied || !first.HasDestinationCut || first.ServedUT >= first.DestinationCut.EndUT)
                return first;
            double cutStartUT = first.DestinationCut.StartUT;
            double landingUT = FirstGroundPartFrom(
                committed, memberWindows, plan.TargetBody, first.DestinationCut.EndUT);
            var landing = DestinationLoiterTrim.DestinationLoiterTrimResult.None;
            string keep = "no-ground-part-after-cut";
            if (!double.IsNaN(landingUT))
            {
                landing = TrySolveDestinationLoiterTrim(
                    extraction, plan, loiterRuns.Where(r => r.StartUT <= cutStartUT && r.EndUT > cutStartUT).ToList(), launchSideCuts,
                    phaseAnchorUT, spanStartUT, span, mode, bodyInfo, turnsPastMoons, request, landingUT);
                var cuts = new List<GhostPlaybackLogic.LoopCut>(launchSideCuts);
                if (landing.HasDestinationCut)
                    cuts.Add(landing.DestinationCut);
                keep = !landing.Applied ? "no-solution"
                    : !LandingFits(span - GhostPlaybackLogic.TotalCutLength(cuts),
                        landing.AlignPeriodSeconds, launchHoldPeriodSeconds, effectiveCadence, roomToWaitAtTarget) ? "no-room"
                    : null;
                if (keep == null && cuts.Exists(c => c.StartUT >= plan.RecordedArrivalUT))
                    GhostPlaybackLogic.DecideArrivalCutShift(cuts, plan.RecordedArrivalUT, plan.TargetBody,
                        parkingTriggerTimesArrival, true, committed, memberIndices, bodyInfo.ReferenceBodyName,
                        out double _, out keep, landingUT);
            }
            if (!SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{missionName}' destination loiter re-timed for the " +
                    (keep == null ? $"landing at={landingUT.ToString("F0", ic)}, not the part "
                        : "first part ") +
                    $"over the ground of {plan.TargetBody} before its cut at={first.ServedUT.ToString("F0", ic)}" +
                    (keep == null ? "" : $" reason={keep}: today's look"));
            }
            return keep == null ? landing : first;
        }

        // The start of the first part over the ground of body that a member flies from fromUT on, inside its
        // window; NaN when there is none.
        private static double FirstGroundPartFrom(
            IReadOnlyList<Recording> committed,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows, string body, double fromUT)
        {
            double first = double.PositiveInfinity;
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> member in memberWindows)
            {
                List<TrackSection> sections = member.Key >= 0 && member.Key < committed.Count
                    ? committed[member.Key]?.TrackSections : null;
                for (int s = 0; sections != null && s < sections.Count; s++)
                    if (sections[s].startUT >= Math.Max(fromUT, member.Value.StartUT)
                        && sections[s].startUT < Math.Min(first, member.Value.EndUT)
                        && GhostPlaybackLogic.IsSurfaceCoupledEnvironment(sections[s].environment)
                        && string.Equals(GhostPlaybackLogic.SectionBody(sections[s]), body, StringComparison.Ordinal))
                        first = sections[s].startUT;
            }
            return double.IsPositiveInfinity(first) ? double.NaN : first;
        }
    }
}
