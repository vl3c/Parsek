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
    // number of breaks captured before it) and to every later timeline whose loaded state was
    // saved on it at or after the moment it was earned (LedgerHeldWindow.CaptureMomentUT), and
    // to those made from that one the same way (TimelineBreak.IsOnTimeline): a row earned
    // before the loaded UT is history both sides share, one earned after it is that timeline's
    // abandoned future. A rewind to a save older than an earlier rewind goes back to the
    // timeline that save was made on, and leaves out what was earned in between.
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
    // Costs. A mod's cost (IsModCostRow, and reputation it takes, IsModReputationLoss; filed only
    // inside a ModMoneyScope) is counted once by the same rule, in its own group: the walk charges the most any one timeline had paid by
    // then, and stock's repeat of a charge is given back (a negative take-back). A refund
    // (ModMoneyScope.IsRefundReason) is a group of its own by the same rule, so it is absorbed
    // only against a refund another timeline got, never against missing costs: ResearchBodies
    // refunds a plan it never charged for (a fly-by's free research). A refund that credits
    // anything starts its cost group again at 0 on every timeline. A cost that opens a plan (its
    // own timeline paid nothing since its last refund) starts the refunds again: the new plan has
    // a refund of its own. A later bill of a running plan does not.
    //
    // Refunds. A Recovery row of debris no recording covers (GameAction.RecoveredPartId: launch
    // clamps, other debris stock cleans up at the Space Center) follows the same rule, one group
    // for each piece of debris: a Re-Fly or a rewind to before the clean-up brings the debris
    // back and stock pays it again.
    //
    // Labs. The payouts of one science lab (GameAction.LabPartId) follow the same rule, one group
    // for each lab: a load to before a payout gives the lab its data back and stock pays it again.
    // A payout a saved flight holds is different in one way: that flight is part of every timeline
    // from its own on, whatever UT a rewind went back to, because the lab comes back as it left it.
    // So it counts there for all of them (TimelinesHoldingPayout), as does a payout made before it on the same timeline,
    // which the lab comes back without. A saved flight that ended with the lab aboard counts also
    // when the lab paid nothing in it (SavedLabFlight). Only a payout with no saved flight behind it
    // (nothing recorded, or a flight the player threw away) is some timeline's abandoned future.
    //
    // Ships. A mod's payment for what a ship earned (GameAction.PayerPartId) follows the labs' rule:
    // a saved flight that ended with the part holds the payment on every timeline from its own on,
    // because the ship comes back as that flight left it and what it earns afterwards is new. A mod
    // that keeps what it owes a ship beside the ship (MKS, by vessel id) has it twice then: once in
    // the held payment and once in its own save, which went back. So a payment says by when it was
    // earned (GameAction.EarnedUT), and what a timeline is paid that was earned by the time of a
    // payment it holds from another timeline is part of that payment, whichever of the two comes
    // first and also when both are held (ForTheSameEarnings). Two payments of one timeline, or one
    // paid before the rewind date and one after it, are never the same money.
    //
    // Pure over the rows, their capture order and the breaks, all saved with the ledger,
    // so a re-walk and a reload decide the same.
    internal static partial class LiveOnlyIncome
    {
        /// <summary>Pure: a mission or mod income gain the rule groups (a funds, science or
        /// reputation earning under a non-cheat unconverted reason), a mod's cost or
        /// reputation loss, the refund of debris no recording covers, or a lab's payout.</summary>
        internal static bool IsAbsorbRow(GameAction row)
        {
            if (IsUncoveredDebrisRefund(row) || IsLabPayout(row))
                return true;
            if (!IsModIncomeRow(row))
                return false;
            if (IsModCostRow(row) || IsModReputationLoss(row))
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

        private static bool IsUncoveredDebrisRefund(GameAction row)
        {
            return row != null && row.RecoveredPartId != 0u
                && row.Type == GameActionType.FundsEarning && row.FundsSource == FundsEarningSource.Recovery;
        }

        /// <summary>Pure: the timelines on which a saved flight brings the lab, or the ship a mod paid
        /// for, back with this payout already taken out (null for none): the flight it was made in, or
        /// a later one of the same lab on that timeline, known by a payout it made or, from
        /// <paramref name="flightsOfLab"/>, by the part in the ship it left. A flight with no ledger row
        /// to date it counts as later: earned science is never taken away on a guess.</summary>
        private static bool[] TimelinesHoldingPayout(
            GameAction row, IList<GameAction> sorted, IList<TimelineBreak> breaks,
            Func<uint, List<SavedLabFlight>> flightsOfLab)
        {
            uint part = PayingPartOf(row);
            if (part == 0u)
                return null;
            bool[] holding = null;
            int own = TimelineBreak.TimelineOf(row.CaptureSequence, breaks);
            if (!string.IsNullOrEmpty(row.RecordingId))
                return AddHolding(holding, own, double.PositiveInfinity, breaks);
            double moment = LedgerHeldWindow.CaptureMomentUT(row);
            for (int i = 0; i < sorted.Count; i++)
            {
                GameAction flight = sorted[i];
                if (PayingPartOf(flight) != part
                    || string.IsNullOrEmpty(flight.RecordingId) || flight.UT < row.UT)
                    continue;
                int flown = TimelineBreak.TimelineOf(flight.CaptureSequence, breaks);
                if (flown >= own && TimelineBreak.IsOnTimeline(moment, own, flown, breaks))
                    holding = AddHolding(holding, flown, double.PositiveInfinity, breaks);
            }
            List<SavedLabFlight> flights = flightsOfLab?.Invoke(part);
            for (int i = 0; flights != null && i < flights.Count; i++)
            {
                if (flights[i].EndUT < row.UT)
                    continue;
                long filed = long.MaxValue;
                for (int k = 0; k < sorted.Count; k++)
                    if (sorted[k] != null && sorted[k].CaptureSequence > 0
                        && string.Equals(sorted[k].RecordingId, flights[i].RecordingId, StringComparison.Ordinal))
                        filed = Math.Min(filed, sorted[k].CaptureSequence);
                int flown = filed == long.MaxValue ? own : TimelineBreak.TimelineOf(filed, breaks);
                if (flown >= own && TimelineBreak.IsOnTimeline(moment, own, flown, breaks))
                    holding = AddHolding(holding, flown, flights[i].EndUT, breaks);
            }
            return holding;
        }

        /// <summary>Marks the timelines where a flight flown on <paramref name="flown"/> gave its ship
        /// back at <paramref name="endUT"/>: those with that end in their past, and those that a rewind
        /// to before that end leads to. A rewind to a later date, on a timeline from before the flight,
        /// has the ship as that save has it.</summary>
        private static bool[] AddHolding(bool[] holding, int flown, double endUT, IList<TimelineBreak> breaks)
        {
            holding = holding ?? new bool[breaks.Count + 1];
            for (int t = flown; t <= breaks.Count; t++)
            {
                int back = t;
                while (back > flown && !(breaks[back - 1].UT < endUT))
                    back = TimelineBreak.ParentOf(breaks, back - 1);
                holding[t] |= back >= flown;
            }
            return holding;
        }

        /// <summary>A committed flight that ended with the lab, or the part a mod paid for, aboard: its
        /// ship comes back with it as the flight left it.</summary>
        internal struct SavedLabFlight
        {
            internal string RecordingId;
            internal double EndUT;
        }

        /// <summary>The flights of <paramref name="recordings"/> whose ship at their end has the
        /// part. Parsek gives the parts of a ship it puts back new ids, so each is read as the part it
        /// first was. Pure.</summary>
        internal static List<SavedLabFlight> FlightsThatLeftLab(IReadOnlyList<Recording> recordings, uint labPartId)
        {
            var flights = new List<SavedLabFlight>();
            for (int i = 0; recordings != null && i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                ConfigNode[] parts = rec?.VesselSnapshot?.GetNodes("PART");
                for (int p = 0; parts != null && p < parts.Length; p++)
                {
                    if (!uint.TryParse(parts[p].GetValue("uid"), NumberStyles.None, IC, out uint uid)
                        || SpawnIdentityMap.OriginalPartUid(uid) != labPartId)
                        continue;
                    flights.Add(new SavedLabFlight { RecordingId = rec.RecordingId, EndUT = rec.EndUT });
                    break;
                }
            }
            return flights;
        }

        /// <summary>Pure: the part whose lab or ship an income row pays for, 0 for none.</summary>
        private static uint PayingPartOf(GameAction row)
        {
            if (IsLabPayout(row))
                return row.LabPartId;
            return IsModIncomeRow(row) && !IsLoss(row) ? row.PayerPartId : 0u;
        }

        // One payment as one timeline counts it (header comment, "Ships").
        private sealed class CountedPayment
        {
            internal GameAction Row;
            internal int Own;
            internal bool[] HeldOn;
            internal double Moment;
            // What it added to the timeline's total, and which later payments were found to be part of it.
            internal double Net;
            internal List<KeyValuePair<CountedPayment, double>> Matched;
        }

        /// <summary>Whether two payments can be for the same earnings. Not when the later of their
        /// timelines has the earlier one in its past, nor when the later one was earned after a saved
        /// flight brought the ship back with the earlier one paid. A debt older than the later
        /// timeline's rewind was earned on the timeline that save was made on, so what counts is
        /// whether the flight was there then.</summary>
        private static bool ForTheSameEarnings(CountedPayment a, CountedPayment b, IList<TimelineBreak> breaks)
        {
            if (a.Own == b.Own)
                return false;
            CountedPayment early = a.Own < b.Own ? a : b, late = a.Own < b.Own ? b : a;
            if (TimelineBreak.IsOnTimeline(early.Moment, early.Own, late.Own, breaks))
                return false;
            int earnedOn = late.Own;
            while (earnedOn > 0 && late.Row.EarnedUT <= breaks[earnedOn - 1].UT)
                earnedOn = TimelineBreak.ParentOf(breaks, earnedOn - 1);
            return early.HeldOn == null || !early.HeldOn[earnedOn] || late.Row.EarnedUT <= early.Row.UT;
        }

        /// <summary>What a payment adds to a timeline beside <paramref name="there"/>, the payments the
        /// timeline counts already: the part none of them was for.</summary>
        private static double AddBeside(List<CountedPayment> there, CountedPayment payment, double amount, IList<TimelineBreak> breaks)
        {
            for (int i = 0; i < there.Count && amount > 0.0; i++)
            {
                CountedPayment other = there[i];
                if (!ForTheSameEarnings(other, payment, breaks))
                    continue;
                // The part of it that another payment was found to be, this one is not also.
                double free = other.Net;
                for (int m = 0; m < other.Matched.Count; m++)
                    if (!ForTheSameEarnings(other.Matched[m].Key, payment, breaks))
                        free -= other.Matched[m].Value;
                double shared = Math.Min(amount, free);
                if (!(shared > 0.0))
                    continue;
                other.Matched.Add(new KeyValuePair<CountedPayment, double>(payment, shared));
                amount -= shared;
            }
            payment.Net = amount;
            payment.Matched = new List<KeyValuePair<CountedPayment, double>>();
            there.Add(payment);
            return amount;
        }

        private static bool IsLabPayout(GameAction row)
            => row != null && row.LabPartId != 0u && row.Type == GameActionType.ScienceLabEarning;

        /// <summary>Pure: what an absorb row is counted once under: its reason, the piece of
        /// debris it refunds, or the lab that paid it.</summary>
        internal static string CountOnceName(GameAction row)
        {
            if (IsLabPayout(row))
                return "payout of lab " + row.LabPartId.ToString(IC);
            return IsUncoveredDebrisRefund(row)
                ? "refund of debris " + row.RecoveredPartId.ToString(IC)
                : row?.IncomeReason;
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
                case GameActionType.ReputationEarning:
                case GameActionType.ReputationPenalty: return "reputation";
                default: return null;
            }
        }

        /// <summary>Pure: the captured amount of an absorb row in its own units (reputation
        /// from a query is nominal, before stock's curve; a mod's is what stock applied).</summary>
        internal static double CapturedAmount(GameAction row)
        {
            if (row == null)
                return 0.0;
            switch (row.Type)
            {
                case GameActionType.FundsEarning: return row.FundsAwarded;
                case GameActionType.ScienceLabEarning: return row.ScienceAwarded;
                case GameActionType.ReputationEarning: return row.NominalRep;
                case GameActionType.ReputationPenalty: return row.NominalPenalty;
                case GameActionType.FundsSpending: return row.FundsSpent;
                case GameActionType.ScienceSpending: return row.Cost;
                default: return 0.0;
            }
        }

        /// <summary>
        /// Pure: the decision for every absorb row of <paramref name="sorted"/> (walk order) that
        /// does not credit its whole amount. Empty with no break: one timeline, every row
        /// credited in full. <paramref name="eraStart"/> is the take-back era
        /// (<see cref="StockShadowTakeBack.EligibleFromCaptureSequence"/>).
        /// <paramref name="flightsOfLab"/>: <see cref="FlightsThatLeftLab"/>, asked at most once per part.
        /// </summary>
        internal static List<LiveOnlyAbsorbDecision> DecideAbsorb(
            IList<GameAction> sorted, IList<TimelineBreak> breaks, long eraStart,
            Func<uint, List<SavedLabFlight>> flightsOfLab = null)
        {
            var decisions = new List<LiveOnlyAbsorbDecision>();
            if (sorted == null || breaks == null || breaks.Count == 0)
                return decisions;
            int current = breaks.Count;
            Dictionary<uint, List<SavedLabFlight>> asked = null;
            Func<uint, List<SavedLabFlight>> flightsOnce = flightsOfLab == null ? flightsOfLab : lab =>
            {
                asked = asked ?? new Dictionary<uint, List<SavedLabFlight>>();
                if (!asked.TryGetValue(lab, out List<SavedLabFlight> flights))
                    asked[lab] = flights = flightsOfLab(lab);
                return flights;
            };
            var totals = new Dictionary<string, double[]>(StringComparer.Ordinal);
            // Per plan, what each timeline paid since its own last refund.
            var running = new Dictionary<string, double[]>(StringComparer.Ordinal);
            // Per ship and currency, the payments each timeline counts.
            var counted = new Dictionary<string, List<CountedPayment>[]>(StringComparer.Ordinal);
            for (int i = 0; i < sorted.Count; i++)
            {
                GameAction row = sorted[i];
                if (!IsAbsorbRow(row))
                    continue;
                double amount = CapturedAmount(row);
                if (!(amount > 0.0) || double.IsInfinity(amount))
                    continue;
                string costReason = null;
                bool isCost = IsModCostRow(row) || IsModReputationLoss(row);
                bool isRefund = !isCost && ModMoneyScope.IsRefundReason(row.IncomeReason, out costReason);
                string plan = (costReason ?? CountOnceName(row)) + "|" + CurrencyOf(row);
                string key = isCost ? "cost|" + plan : isRefund ? "refund|" + plan : plan;
                double[] sums;
                if (!totals.TryGetValue(key, out sums))
                {
                    sums = new double[current + 1];
                    totals[key] = sums;
                }
                int own = TimelineBreak.TimelineOf(row.CaptureSequence, breaks);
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
                bool[] heldOn = TimelinesHoldingPayout(row, sorted, breaks, flightsOnce);
                for (int t = own; t <= current; t++)
                {
                    if ((heldOn == null || !heldOn[t]) && !TimelineBreak.IsOnTimeline(moment, own, t, breaks))
                        continue;
                    double adds = amount;
                    if (!isCost && !isRefund && row.PayerPartId != 0u && !double.IsNaN(row.EarnedUT))
                    {
                        if (!counted.TryGetValue(key, out List<CountedPayment>[] payments))
                            counted[key] = payments = new List<CountedPayment>[current + 1];
                        adds = AddBeside(payments[t] = payments[t] ?? new List<CountedPayment>(),
                            new CountedPayment { Row = row, Own = own, Moment = moment, HeldOn = heldOn }, amount, breaks);
                    }
                    sums[t] += adds;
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
                bool paidOnThisTimeline = TimelineBreak.IsOnTimeline(moment, own, current, breaks)
                    && !row.ParsekAuthored && StockShadowTakeBack.IsInEra(row.CaptureSequence, eraStart);
                decisions.Add(new LiveOnlyAbsorbDecision
                {
                    Row = row,
                    Amount = amount,
                    Credited = credited,
                    Absorbed = absorbed,
                    TakeBack = paidOnThisTimeline ? absorbed : 0.0,
                    Timeline = own,
                    OnCurrentTimeline = TimelineBreak.IsOnTimeline(moment, own, current, breaks),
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
            List<LiveOnlyAbsorbDecision> decisions = DecideAbsorb(sorted, breaks, eraStart,
                lab => FlightsThatLeftLab(EffectiveState.ComputeERS(), lab));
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
                        case GameActionType.ReputationPenalty: row.TakeBackRep = -(float)d.TakeBack; break;
                    }
                    row.TakeBackWitness = "the " + CountOnceName(row) + " " + CurrencyOf(row)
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
            return "Counted once: reason=" + (CountOnceName(row) ?? "(none)")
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
