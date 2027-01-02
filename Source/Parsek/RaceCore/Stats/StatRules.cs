using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// The rules of the entries that the shared rows of a player answer by themselves. Each reads <see cref="OwnFacts"/> and nothing
    /// else, and no other rule.
    /// </summary>
    internal static class StatRules
    {
        internal static StatValue? Launches(OwnFacts facts)
        {
            return StatValue.Total(facts.Recordings.Count(rec => RaceTimeline.IsLaunch(rec) && facts.Counts(rec.Id, rec.StartUT)));
        }

        internal static StatValue? FlagsPlanted(OwnFacts facts)
        {
            return StatValue.Total(facts.Flags.Count(flag => facts.Counts(flag.RecordingId, flag.UT)));
        }

        internal static StatValue? AnomaliesFound(OwnFacts facts)
        {
            return StatValue.Total(FirstFinds(facts).Count);
        }

        /// <summary>The date is that of the last one found, which made the number.</summary>
        internal static StatValue? MostAnomalies(OwnFacts facts)
        {
            List<StandingMilestone> finds = FirstFinds(facts);
            if (finds.Count == 0)
                return null;
            StandingMilestone last = finds[finds.Count - 1];
            return StatValue.Of(finds.Count, last.UT, last.RecordingId);
        }

        internal static StatValue? RoutesSetUp(OwnFacts facts) => StatValue.Total(facts.Routes);

        /// <summary>When each anomaly was found first by a flight that counts, in order of the dates.</summary>
        internal static List<StandingMilestone> FirstFinds(OwnFacts facts)
        {
            return facts.Milestones.Where(m => LadderAchievements.IsAnomaly(m.MilestoneId) && facts.Counts(m.RecordingId, m.UT))
                .GroupBy(m => m.MilestoneId, StringComparer.Ordinal)
                .Select(found => found.OrderBy(m => m.UT).ThenBy(m => m.RecordingId, StringComparer.Ordinal).First())
                .OrderBy(m => m.UT).ThenBy(m => m.RecordingId, StringComparer.Ordinal).ToList();
        }
    }
}
