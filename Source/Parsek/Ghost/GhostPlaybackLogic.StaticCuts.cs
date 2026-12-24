namespace Parsek
{
    // Loop cuts that are the same for every launch of a flat unit (a supply route's or looped mission's docked time,
    // docs/dev/plans/plan-route-instant-docks.md). A re-aimed unit's cuts are not these: only how long
    // it plays (PlayedSpanSeconds) applies to it.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// True when <paramref name="unit"/> is a flat unit (launches at
        /// <c>PhaseAnchorUT + n * CadenceSeconds</c>, no relaunch schedule, not re-aimed) that
        /// leaves out the same <see cref="LoopUnit.LoiterCuts"/> in every launch. A scheduled
        /// unit's clock reads cuts only from each launch's timing entry, never from the unit. Pure.
        /// </summary>
        internal static bool CarriesStaticCuts(in LoopUnit unit)
        {
            return unit.LoiterCuts != null && unit.LoiterCuts.Count > 0
                && !unit.Launches.IsListed
                && !unit.ReaimPlan.HasValue && !unit.ReaimSchedule.HasValue;
        }

        /// <summary>
        /// True when <paramref name="unit"/> leaves out a supply route's or looped mission's docked time, on either clock:
        /// a flat unit's static cuts or a relaunch schedule's
        /// (<see cref="MissionRelaunchSchedule.CarriesStayCuts"/>). Pure.
        /// </summary>
        internal static bool LeavesOutDockedTime(in LoopUnit unit)
        {
            return unit.Launches.IsListed ? unit.Launches.CarriesStayCuts : CarriesStaticCuts(unit);
        }

        /// <summary>
        /// How long one launch of <paramref name="unit"/> plays: its recorded span, less its
        /// cuts. Whoever asks "does the next launch start before this one ends" compares
        /// the cadence with THIS, not with the recorded span: a route repeating every 116 s over
        /// a 163 s recording with 47 s left out is one copy, not two, and a flight that leaves five
        /// turns round the Sun out flies more often than its recording lasts. A relaunch schedule's cuts are each
        /// launch's own, so such a unit reads its recorded span. Pure.
        /// </summary>
        internal static double PlayedSpanSeconds(in LoopUnit unit)
        {
            double span = unit.SpanEndUT - unit.SpanStartUT;
            if (unit.LoiterCuts == null || unit.LoiterCuts.Count == 0 || unit.Launches.IsListed)
                return span;
            // The span clock's own rule: cuts that leave nothing to play are ignored.
            double cut = TotalCutLength(unit.LoiterCuts);
            return cut > 0.0 && cut < span ? span - cut : span;
        }
    }
}
