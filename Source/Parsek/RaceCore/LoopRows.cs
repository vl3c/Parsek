using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// The loop rows of a player's next standing (design 7.7), from those of the newest one and what flies now. A row
    /// says since when a loop flies and, once it does no more, until when: the game itself keeps neither. A loop
    /// that is off, changed or deleted gets the date of the first share that finds it so, and its row stays, so the
    /// others go on seeing at an old date what flew then. Nothing depends on the date while nothing changes. Pure.
    /// </summary>
    internal static class LoopRows
    {
        /// <summary>Two plans of one loop, made in two scenes, may differ by a rounding.</summary>
        internal const double SameSeconds = 1e-3;
        /// <summary>Of the step, whose error grows with every launch.</summary>
        internal const double SameStepSeconds = 1e-6;

        /// <param name="before">The newest standing's; null for none.</param>
        /// <param name="now">What flies; null when nothing is known, and then every row stays.</param>
        /// <param name="treeOf">The mission of every recording the next standing has.</param>
        /// <param name="waiting">Missions that are shared as they were: their rows stay too.</param>
        internal static List<StandingLoop> Next(List<StandingLoop> before, PublicLoops now, Dictionary<string, string> treeOf,
            ICollection<string> waiting)
        {
            var rows = new List<StandingLoop>();
            foreach (StandingLoop row in before ?? new List<StandingLoop>())
            {
                // What it shows is gone, taken back or flown again.
                if (IsShared(row, treeOf))
                    rows.Add(With(row, row.FromUT, row.UntilUT));
            }
            if (now != null)
                CutAt(rows, now.NowUT);
            if (now?.Planned != null)
            {
                var plans = new Dictionary<string, StandingLoop>(StringComparer.Ordinal);
                foreach (StandingLoop plan in now.Planned)
                {
                    if (IsShared(plan, treeOf))
                        plans[plan.TreeId] = plan;
                }
                foreach (StandingLoop row in rows)
                {
                    StandingLoop plan;
                    if (row.UntilUT.HasValue || waiting.Contains(row.TreeId))
                        continue;
                    if (plans.TryGetValue(row.TreeId, out plan) && IsSame(row, plan))
                        plans.Remove(row.TreeId);
                    else
                        row.UntilUT = now.NowUT;
                }
                rows.RemoveAll(NeverFlew);
                foreach (StandingLoop plan in plans.Values)
                {
                    if (waiting.Contains(plan.TreeId))
                        continue;
                    double from = plan.FirstUT;
                    foreach (StandingLoop row in rows)
                    {
                        // It had ended after this launch, and what may have flown since is not known: it flies from now on.
                        if (row.TreeId == plan.TreeId && row.UntilUT > from)
                            from = now.NowUT;
                    }
                    rows.Add(With(plan, from, null));
                }
            }
            rows.Sort(StandingLoop.Compare);
            DropMost(rows);
            return rows;
        }

        /// <summary>
        /// After a rewind the end of a loop lies ahead of the clock, and it will not come to pass as it did. An open
        /// row that begins later is the plan's to judge: a loop can be turned on before its first launch.
        /// </summary>
        private static void CutAt(List<StandingLoop> rows, double nowUT)
        {
            foreach (StandingLoop row in rows)
            {
                if (row.UntilUT > nowUT)
                    row.UntilUT = nowUT;
            }
            rows.RemoveAll(NeverFlew);
        }

        private static bool NeverFlew(StandingLoop row)
        {
            return row.UntilUT <= Math.Max(row.FromUT, row.FirstUT);
        }

        /// <summary>The oldest ended loops go first when there are more rows than a reader takes.</summary>
        private static void DropMost(List<StandingLoop> rows)
        {
            int count = rows.Sum(StandingCodec.LoopRows), dropped = 0;
            while (count > StandingCodec.MaxLoopRows)
            {
                StandingLoop oldest = rows[0];
                foreach (StandingLoop row in rows)
                {
                    if ((row.UntilUT ?? double.PositiveInfinity) < (oldest.UntilUT ?? double.PositiveInfinity))
                        oldest = row;
                }
                rows.Remove(oldest);
                count -= StandingCodec.LoopRows(oldest);
                dropped++;
            }
            if (dropped > 0)
                ParsekLog.VerboseOnChange("RaceSync", "loop-rows-full", dropped.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "loops: more rows than a standing takes, dropped=" + dropped.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        private static bool IsShared(StandingLoop row, Dictionary<string, string> treeOf)
        {
            return row.Ships.All(s => treeOf.TryGetValue(s.RecordingId, out string tree) && tree == row.TreeId);
        }

        private static StandingLoop With(StandingLoop row, double fromUT, double? untilUT)
        {
            var copy = new StandingLoop
            {
                TreeId = row.TreeId, FirstUT = row.FirstUT, EverySeconds = row.EverySeconds, StartUT = row.StartUT, FromUT = fromUT, UntilUT = untilUT,
            };
            copy.Ships.AddRange(row.Ships);
            return copy;
        }

        private static bool IsSame(StandingLoop row, StandingLoop plan)
        {
            if (!IsClose(row.FirstUT, plan.FirstUT) || !IsClose(row.StartUT, plan.StartUT) || row.Ships.Count != plan.Ships.Count
                || Math.Abs(row.EverySeconds - plan.EverySeconds) > SameStepSeconds)
                return false;
            for (int i = 0; i < row.Ships.Count; i++)
            {
                StandingLoopShip a = row.Ships[i], b = plan.Ships[i];
                if (a.RecordingId != b.RecordingId || !IsClose(a.StartUT, b.StartUT) || !IsClose(a.EndUT, b.EndUT) || !IsClose(a.DrawnUntilUT, b.DrawnUntilUT))
                    return false;
            }
            return true;
        }

        private static bool IsClose(double a, double b)
        {
            return Math.Abs(a - b) <= SameSeconds;
        }
    }
}
