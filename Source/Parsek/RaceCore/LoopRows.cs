using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// The loop rows of a player's next standing (design 7.7), from those of the newest one and what flies now. A row
    /// says since when a loop flies and, once it does no more, until when: the game itself keeps neither. A loop
    /// that is off, changed or deleted gets the date of the first share that finds it so, and its row stays, so the
    /// others go on seeing at an old date what flew then. Nothing depends on the date while nothing changes, but for the
    /// launches of a listed loop, which are filled up when they run low (<see cref="LoopLaunches"/>). Pure.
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
            {
                CutAt(rows, now.NowUT);
                for (int i = rows.Count - 1; i >= 0; i--)
                {
                    // Told ahead, and it did not leave.
                    if (rows[i].UntilUT.HasValue || !now.AtHome.TryGetValue(rows[i].TreeId, out LoopDepartures home))
                        continue;
                    rows[i] = home.Without(rows[i], now.NowUT);
                    if (rows[i] == null)
                        rows.RemoveAt(i);
                }
            }
            Func<string, bool> stays = tree => waiting.Contains(tree) || now.NotRead.Contains(tree);
            if (now?.Planned != null)
            {
                var plans = new Dictionary<string, StandingLoop>(StringComparer.Ordinal);
                foreach (StandingLoop plan in now.Planned)
                {
                    if (IsShared(plan, treeOf))
                        plans[plan.Key] = plan;
                }
                for (int i = 0; i < rows.Count; i++)
                {
                    StandingLoop row = rows[i], plan;
                    if (row.UntilUT.HasValue || stays(row.TreeId) || (row.IsListed && now.NothingLeft.Contains(row.Key)))
                        continue;
                    StandingLoop next = plans.TryGetValue(row.Key, out plan) ? GoOn(row, plan, now.NowUT) : null;
                    if (next != null)
                        plans.Remove(row.Key);
                    rows[i] = next ?? With(row, row.FromUT, now.NowUT);
                }
                rows.RemoveAll(NeverFlew);
                foreach (StandingLoop plan in plans.Values)
                {
                    if (stays(plan.TreeId))
                        continue;
                    double from = plan.FirstLaunchUT;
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
            DropMost(rows, now?.NowUT);
            return rows;
        }

        /// <summary>The open row <paramref name="row"/> when <paramref name="plan"/> is the same loop, with more launches where
        /// it needs them; null when it is another one.</summary>
        internal static StandingLoop GoOn(StandingLoop row, StandingLoop plan, double nowUT)
        {
            return row.IsListed || plan.IsListed ? LoopLaunches.GoOn(row, plan, nowUT) : IsSame(row, plan) ? row : null;
        }

        /// <summary>
        /// After a rewind the end of a loop lies ahead of the clock, and it will not come to pass as it did. An open
        /// row that begins later is the plan's to judge: a loop can be turned on before its first launch.
        /// </summary>
        private static void CutAt(List<StandingLoop> rows, double nowUT)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].UntilUT > nowUT)
                    rows[i] = With(rows[i], rows[i].FromUT, nowUT);
            }
            rows.RemoveAll(NeverFlew);
        }

        private static bool NeverFlew(StandingLoop row)
        {
            return row.UntilUT <= Math.Max(row.FromUT, row.FirstLaunchUT);
        }

        /// <summary>Where there are more rows than a reader takes, first the launches go that have left, then those furthest
        /// ahead, then the oldest ended loops. As many stay ahead as a row has just before it is filled up: it is left alone until
        /// the next one has left.</summary>
        private static void DropMost(List<StandingLoop> rows, double? nowUT)
        {
            int count = rows.Sum(StandingCodec.LoopRows), dropped = 0;
            for (int i = 0; count > StandingCodec.MaxLoopRows && nowUT.HasValue && i < rows.Count; i++)
            {
                count -= StandingCodec.LoopRows(rows[i]);
                // The newest may be under way.
                rows[i] = LoopLaunches.KeepPast(rows[i], nowUT.Value, 1);
                count += StandingCodec.LoopRows(rows[i]);
            }
            for (int i = 0; count > StandingCodec.MaxLoopRows && nowUT.HasValue && i < rows.Count; i++)
            {
                count -= StandingCodec.LoopRows(rows[i]);
                rows[i] = LoopLaunches.KeepAhead(rows[i], nowUT.Value, LoopLaunches.FewAhead + 1);
                count += StandingCodec.LoopRows(rows[i]);
            }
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
            return row.RecordingIds().All(id => treeOf.TryGetValue(id, out string tree) && tree == row.TreeId);
        }

        // A launch after the end will not fly.
        private static StandingLoop With(StandingLoop row, double fromUT, double? untilUT)
        {
            StandingLoop copy = LoopLaunches.CopyWithout(row, l => l.UT >= untilUT && row.Launches[0].UT < untilUT);
            copy.FromUT = fromUT;
            copy.UntilUT = untilUT;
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
