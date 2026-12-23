using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// A standing lists every once-ever milestone, so that a race under a later ladder needs no new
    /// share. This picks the ones a ladder scores.
    /// </summary>
    internal static class LadderFilter
    {
        /// <summary>
        /// Per row of the ladder the times it was reached, earliest first. The order of
        /// <paramref name="milestones"/>, which another PC wrote, does not show in it.
        /// </summary>
        internal static List<StandingMilestone>[] Apply(IEnumerable<StandingMilestone> milestones, RaceLadder ladder)
        {
            var rows = new List<StandingMilestone>[ladder.Rows.Count];
            for (int row = 0; row < rows.Length; row++)
                rows[row] = new List<StandingMilestone>();
            foreach (StandingMilestone milestone in milestones)
            {
                int row;
                if (ladder.TryGetRow(milestone.MilestoneId, out row))
                    rows[row].Add(milestone);
            }
            foreach (List<StandingMilestone> row in rows)
                row.Sort(Earliest);
            return rows;
        }

        private static int Earliest(StandingMilestone a, StandingMilestone b)
        {
            int order = a.UT.CompareTo(b.UT);
            if (order == 0)
                order = string.CompareOrdinal(a.RecordingId, b.RecordingId);
            return order != 0 ? order : string.CompareOrdinal(a.MilestoneId, b.MilestoneId);
        }
    }
}
