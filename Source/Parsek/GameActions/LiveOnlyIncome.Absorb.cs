using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Count it once (owner ruling 2026-12-11, "keep it, count it once"; design 3.15 item 9).
    // Mission and mod income (IsModIncomeRow) is kept on Parsek's
    // own time travel, but a mod whose state rolled back with the load may pay the same thing
    // again on the new timeline (the player flies the same Making History mission again). The
    // ledger cannot tell one payment from another beyond its reason and currency, so it counts
    // them once: what the walk credits under one reason and one currency is the LARGER of what
    // each timeline earned, never the sum and never a debt.
    //
    // Timelines. Every TimelineBreak (a time-travel load that kept the
    // ledger) starts a new timeline. A row belongs to the timeline it was captured on (the
    // number of breaks captured before it) and to every later timeline whose break loaded a
    // state at or after the moment it was earned (LedgerHeldWindow.CaptureMomentUT):
    // a row earned before a break's loaded UT is history both sides share, one earned after it
    // is that timeline's abandoned future.
    //
    // The rule. Group the rows by reason and currency and walk them in walk order. Each
    // timeline keeps a running total of the rows that belong to it. A row credits the rise of
    // the largest total; the rest of its amount is absorbed. So at every UT the pool holds the
    // most any one timeline earned by then: a repeat on the new timeline credits only what it
    // earns beyond the kept row (new 1000 against kept 800 credits 200), a smaller repeat
    // credits nothing and the kept row stands, and a kept row the clock reaches after a repeat
    // already covered it credits only what it adds beyond that repeat (credit it once). A row
    // of another reason or currency, a cheat row, and every row of a career with no break are
    // untouched. A row walked once keeps its decision: only a row earlier in walk order changes
    // it, and a row captured after the last break is never dated before that break's UT.
    //
    // Take-back. Stock paid a row captured on the current timeline (or one earlier rows
    // the current timeline shares) in full, live. Its absorbed part is stock's duplicate
    // payment and is taken back by the next update like any other (design 3.15 step 5,
    // GameAction.TakeBackFunds); only rows of the take-back era are. A kept row
    // of an abandoned future was never paid on this timeline: the write applies its credited
    // part when the clock reaches it, and nothing is taken back for it.
    //
    // Costs. A mod's cost (IsModCostRow, filed only inside a ModMoneyScope) is counted once by
    // the same rule, in its own group: the walk charges the most any one timeline had paid by
    // then, and stock's repeat of a charge is given back (a negative take-back). A refund
    // (ModMoneyScope.IsRefundReason) is a group of its own by the same rule, so it is absorbed
    // only against a refund another timeline got, never against missing costs: ResearchBodies
    // refunds a plan it never charged for (a fly-by's free research). A refund that credits
    // anything starts its cost group again at 0 on every timeline. A cost that opens a plan (its
    // own timeline paid nothing since its last refund) starts the refunds again: the new plan has
    // a refund of its own. A later bill of a running plan does not.
    //
    // Pure over the rows, their capture order and the breaks, all saved with the ledger,
    // so a re-walk and a reload decide the same.
    internal static partial class LiveOnlyIncome
    {
        /// <summary>Pure: a mission or mod income gain the rule groups (a funds, science or
        /// reputation earning under a non-cheat unconverted reason), or a mod's cost.</summary>
        internal static bool IsAbsorbRow(GameAction row)
        {
            if (!IsModIncomeRow(row))
                return false;
            if (IsModCostRow(row))
                return true;
            switch (row.Type)
            {
                case GameActionType.FundsEarning:
                case GameActionType.ScienceLabEarning:
                case GameActionType.ReputationEarning:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Pure: the currency of an absorb row (<c>funds</c>, <c>science</c>,
        /// <c>reputation</c>), null for any other row type.</summary>
        internal static string CurrencyOf(GameAction row)
        {
            if (row == null)
                return null;
            switch (row.Type)
            {
                case GameActionType.FundsEarning:
                case GameActionType.FundsSpending: return "funds";
                case GameActionType.ScienceLabEarning:
                case GameActionType.ScienceSpending: return "science";
                case GameActionType.ReputationEarning: return "reputation";
                default: return null;
            }
        }

        /// <summary>Pure: the captured amount of an absorb row in its own units (reputation
        /// nominal, before stock's curve).</summary>
        internal static double CapturedAmount(GameAction row)
        {
            if (row == null)
                return 0.0;
            switch (row.Type)
            {
                case GameActionType.FundsEarning: return row.FundsAwarded;
                case GameActionType.ScienceLabEarning: return row.ScienceAwarded;
                case GameActionType.ReputationEarning: return row.NominalRep;
                case GameActionType.FundsSpending: return row.FundsSpent;
                case GameActionType.ScienceSpending: return row.Cost;
                default: return 0.0;
            }
        }

        /// <summary>Pure: the timeline a row captured at <paramref name="captureSequence"/> was
        /// captured on: the number of breaks recorded before it (0 when none).</summary>
        internal static int TimelineOf(long captureSequence, IList<TimelineBreak> breaks)
        {
            int timeline = 0;
            if (breaks == null)
                return 0;
            for (int i = 0; i < breaks.Count; i++)
            {
                if (breaks[i].CaptureHighWater < captureSequence)
                    timeline = i + 1;
            }
            return timeline;
        }

        /// <summary>
        /// Pure: a row captured on timeline <paramref name="own"/> and earned at
        /// <paramref name="momentUT"/> belongs to timeline <paramref name="timeline"/>: it is
        /// that timeline or a later one, and every break between them loaded a state at or
        /// after the moment it was earned.
        /// </summary>
        internal static bool IsOnTimeline(double momentUT, int own, int timeline, IList<TimelineBreak> breaks)
        {
            if (timeline < own)
                return false;
            for (int j = own; j < timeline; j++)
            {
                if (breaks == null || j >= breaks.Count || !(momentUT <= breaks[j].UT))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Pure: the decision for every absorb row of <paramref name="sorted"/> (walk order) that
        /// does not credit its whole amount. Empty with no break: one timeline, every row
        /// credited in full. <paramref name="eraStart"/> is the take-back era
        /// (<see cref="StockShadowTakeBack.EligibleFromCaptureSequence"/>).
        /// </summary>
        internal static List<LiveOnlyAbsorbDecision> DecideAbsorb(
            IList<GameAction> sorted, IList<TimelineBreak> breaks, long eraStart)
        {
            var decisions = new List<LiveOnlyAbsorbDecision>();
            if (sorted == null || breaks == null || breaks.Count == 0)
                return decisions;
            int current = breaks.Count;
            var totals = new Dictionary<string, double[]>(StringComparer.Ordinal);
            // Per plan, what each timeline paid since its own last refund.
            var running = new Dictionary<string, double[]>(StringComparer.Ordinal);
            for (int i = 0; i < sorted.Count; i++)
            {
                GameAction row = sorted[i];
                if (!IsAbsorbRow(row))
                    continue;
                double amount = CapturedAmount(row);
                if (!(amount > 0.0) || double.IsInfinity(amount))
                    continue;
                string costReason = null;
                bool isCost = IsModCostRow(row);
                bool isRefund = !isCost && ModMoneyScope.IsRefundReason(row.IncomeReason, out costReason);
                string plan = (costReason ?? row.IncomeReason) + "|" + CurrencyOf(row);
                string key = isCost ? "cost|" + plan : isRefund ? "refund|" + plan : plan;
                double[] sums;
                if (!totals.TryGetValue(key, out sums))
                {
                    sums = new double[current + 1];
                    totals[key] = sums;
                }
                int own = TimelineOf(row.CaptureSequence, breaks);
                double moment = LedgerHeldWindow.CaptureMomentUT(row);
                double before = MaxTotal(sums);
                double otherBefore = MaxTotalExcept(sums, own);
                double[] paid = null;
                if ((isCost || isRefund) && !running.TryGetValue(plan, out paid))
                {
                    paid = new double[current + 1];
                    running[plan] = paid;
                }
                bool opensPlan = isCost && paid[own] <= 0.0;
                for (int t = own; t <= current; t++)
                {
                    if (!IsOnTimeline(moment, own, t, breaks))
                        continue;
                    sums[t] += amount;
                    if (paid != null)
                        paid[t] = isRefund ? 0.0 : paid[t] + amount;
                }
                double credited = MaxTotal(sums) - before;
                if (credited > MinAmount && (isRefund || opensPlan))
                    totals.Remove((isRefund ? "cost|" : "refund|") + plan);
                if (credited < 0.0) credited = 0.0;
                if (credited > amount) credited = amount;
                double absorbed = amount - credited;
                if (!(absorbed > MinAmount))
                    continue;
                bool paidOnThisTimeline = IsOnTimeline(moment, own, current, breaks)
                    && !row.ParsekAuthored && StockShadowTakeBack.IsInEra(row.CaptureSequence, eraStart);
                decisions.Add(new LiveOnlyAbsorbDecision
                {
                    Row = row,
                    Amount = amount,
                    Credited = credited,
                    Absorbed = absorbed,
                    TakeBack = paidOnThisTimeline ? absorbed : 0.0,
                    Timeline = own,
                    OnCurrentTimeline = IsOnTimeline(moment, own, current, breaks),
                    OwnTimelineTotal = sums[own],
                    OtherTimelineTotal = otherBefore,
                });
            }
            return decisions;
        }

        private static double MaxTotal(double[] sums)
        {
            double max = 0.0;
            for (int i = 0; i < sums.Length; i++)
                if (sums[i] > max) max = sums[i];
            return max;
        }

        private static double MaxTotalExcept(double[] sums, int skip)
        {
            double max = 0.0;
            for (int i = 0; i < sums.Length; i++)
                if (i != skip && sums[i] > max) max = sums[i];
            return max;
        }

        /// <summary>
        /// Stamps the decisions on the rows before the module walk: the absorbed part
        /// (<see cref="GameAction.LiveOnlyAbsorbed"/>) the pool modules leave out, and the
        /// take-back part stock paid. Logs one Info per decision (rate-limited per row and
        /// decision; the projection and probe walks run under a suppressed log). Returns the
        /// decisions.
        /// </summary>
        internal static List<LiveOnlyAbsorbDecision> ApplyAbsorb(
            IList<GameAction> sorted, IList<TimelineBreak> breaks, long eraStart)
        {
            List<LiveOnlyAbsorbDecision> decisions = DecideAbsorb(sorted, breaks, eraStart);
            for (int i = 0; i < decisions.Count; i++)
            {
                LiveOnlyAbsorbDecision d = decisions[i];
                GameAction row = d.Row;
                row.LiveOnlyAbsorbed = (float)d.Absorbed;
                if (d.TakeBack > 0.0)
                {
                    switch (row.Type)
                    {
                        case GameActionType.FundsEarning: row.TakeBackFunds = (float)d.TakeBack; break;
                        case GameActionType.ScienceLabEarning: row.TakeBackScience = (float)d.TakeBack; break;
                        case GameActionType.ReputationEarning: row.TakeBackRep = (float)d.TakeBack; break;
                        // Stock charged a cost the timeline already paid: given back.
                        case GameActionType.FundsSpending: row.TakeBackFunds = -(float)d.TakeBack; break;
                        case GameActionType.ScienceSpending: row.TakeBackScience = -(float)d.TakeBack; break;
                    }
                    row.TakeBackWitness = "the " + row.IncomeReason + " " + CurrencyOf(row)
                        + (IsLoss(row) ? " cost another timeline paid (" : " income another timeline earned (")
                        + d.OtherTimelineTotal.ToString("R", IC)
                        + "; counted once)";
                }
                ParsekLog.InfoRateLimited(Tag,
                    "absorb-" + (row.ActionId ?? row.UT.ToString("R", IC)) + "-" + d.Credited.ToString("R", IC),
                    FormatAbsorbDecision(d));
            }
            return decisions;
        }

        /// <summary>Pure: the Info line of one decision.</summary>
        internal static string FormatAbsorbDecision(LiveOnlyAbsorbDecision d)
        {
            GameAction row = d.Row;
            return "Counted once: reason=" + (row?.IncomeReason ?? "(none)")
                + " currency=" + (CurrencyOf(row) ?? "?")
                + " row=" + (row?.ActionId ?? "(none)")
                + " ut=" + (row != null ? row.UT.ToString("R", IC) : "?")
                + " role=" + (d.OnCurrentTimeline ? "new" : "kept")
                + " timeline=" + d.Timeline.ToString(IC)
                + " amount=" + d.Amount.ToString("R", IC)
                + " ownTimelineTotal=" + d.OwnTimelineTotal.ToString("R", IC)
                + " otherTimelineTotal=" + d.OtherTimelineTotal.ToString("R", IC)
                + " credited=" + d.Credited.ToString("R", IC)
                + " absorbed=" + d.Absorbed.ToString("R", IC)
                + " takeBack=" + d.TakeBack.ToString("R", IC)
                + " (the larger of what each timeline earned under this reason and currency, never the sum)";
        }
    }
}
