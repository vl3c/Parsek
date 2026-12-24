using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Contracts;

namespace Parsek
{
    /// <summary>One pool's reservation at now, as a click reads it (committed-value rule plan 2.5).</summary>
    internal struct ClickPoolReserve
    {
        internal StockPool Pool;
        /// <summary>A committed purchase or strategy cost of this pool lies after now. Without
        /// one nothing about this pool is refused (V's ruling, plan 2.2).</summary>
        internal bool CostAhead;
        /// <summary>Funds and science: the reservation-aware target at now (the projected
        /// minimum, what the pool patch writes before its 0 floor). Reputation: the running
        /// value at now.</summary>
        internal double Target;
        /// <summary>Reputation: what the committed costs after now still need (funds and
        /// science carry theirs in <see cref="Target"/>). 0 for funds and science.</summary>
        internal double Need;
        /// <summary>The live stock pool, NaN when unknown.</summary>
        internal double Live;
        /// <summary>The target (reputation: <c>running - need</c>), read no higher than the
        /// live pool. Open contracts' fail penalties are not held here (owner ruling
        /// 2026-12-09): a contract that fails later is paid when it fails, under the floor
        /// and debt rule.</summary>
        internal double Spendable;
    }

    /// <summary>The click reservation at one UT (committed-value rule plan 2.5).</summary>
    internal sealed class ClickReservationSnapshot
    {
        internal double UT;
        internal ClickPoolReserve Funds;
        internal ClickPoolReserve Science;
        internal ClickPoolReserve Reputation;

        internal bool AnyCostAhead => Funds.CostAhead || Science.CostAhead || Reputation.CostAhead;

        internal ClickPoolReserve Get(StockPool pool)
        {
            switch (pool)
            {
                case StockPool.Science: return Science;
                case StockPool.Reputation: return Reputation;
                default: return Funds;
            }
        }

        /// <summary>No committed cost ahead in any pool: every click predicate allows.</summary>
        internal static ClickReservationSnapshot Inert(double ut)
        {
            return new ClickReservationSnapshot
            {
                UT = ut,
                Funds = new ClickPoolReserve { Pool = StockPool.Funds, Live = double.NaN },
                Science = new ClickPoolReserve { Pool = StockPool.Science, Live = double.NaN },
                Reputation = new ClickPoolReserve { Pool = StockPool.Reputation, Live = double.NaN },
            };
        }

        internal string Describe()
        {
            return "ut=" + UT.ToString("R", CultureInfo.InvariantCulture)
                + " " + ClickReservation.DescribePool(Funds)
                + " " + ClickReservation.DescribePool(Science)
                + " " + ClickReservation.DescribePool(Reputation);
        }
    }

    /// <summary>A purchase decision: refused, and the numbers the reason names.</summary>
    internal struct PurchaseRefusal
    {
        internal bool Refused;
        internal StockPool Pool;
        internal double Cost;
        /// <summary>What the click takes from the pool: the cost for funds and science; for
        /// reputation the cost through stock's curve at the live reputation.</summary>
        internal double Charged;
        internal double Spendable;
    }

    /// <summary>What a Mission Control Decline does to the pools (post-curve reputation).
    /// Decline is the one contract click the reservation reads: a stock Accept only pays an advance
    /// (a contract pack's accept fee is not refused, todo MOD-CONTRACT-FEE-SPENDS-RESERVED-FUNDS),
    /// and a Cancel's charge lands on the pool like a failure, floored into debt by the walk
    /// (owner ruling 2026-12-09, design 3.13 part 4).</summary>
    internal struct ContractClickEffect
    {
        internal double FundsDelta;
        internal double ReputationDelta;
    }

    /// <summary>A Mission Control decision: refused, and the pool short and by how much.</summary>
    internal struct ContractClickRefusal
    {
        internal bool Refused;
        internal StockPool Pool;
        internal double Shortfall;
    }

    /// <summary>
    /// The click predicates of the committed-value rule (plan section 2.5, design 3.13 rule
    /// 3). Pure: every greyed control and every backstop reads one of these over one
    /// <see cref="ClickReservationSnapshot"/> (the pairing rule). With no committed cost
    /// ahead in a pool, nothing about that pool is refused (V's ruling, plan 2.2), so a
    /// career that never rewinds stays stock. Only committed costs are reserved: open
    /// contracts' fail penalties are not held (owner ruling 2026-12-09).
    /// </summary>
    internal static class ClickReservation
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const double Epsilon = 1e-6;

        /// <summary>
        /// One pool's reserve. Funds and science: <c>spendable = min(max(target, 0), live)</c>;
        /// reputation: <c>spendable = min(running, live) - need</c>.
        /// </summary>
        internal static ClickPoolReserve Compose(StockPool pool, bool costAhead, double target, double need,
            double live)
        {
            double baseValue = pool == StockPool.Reputation ? target : Math.Max(target, 0.0);
            if (double.IsNaN(baseValue)) baseValue = 0.0;
            if (!double.IsNaN(live) && live < baseValue) baseValue = live;
            double needUsed = pool == StockPool.Reputation && need > 0.0 ? need : 0.0;
            return new ClickPoolReserve
            {
                Pool = pool,
                CostAhead = costAhead,
                Target = target,
                Need = needUsed,
                Live = live,
                Spendable = baseValue - needUsed,
            };
        }

        /// <summary>The post-curve size of a nominal reputation loss at <paramref name="currentRep"/> (positive).</summary>
        internal static double CurvedLoss(double nominal, double currentRep)
        {
            if (!(nominal > 0.0)) return 0.0;
            float rep = double.IsNaN(currentRep) ? 0f : (float)currentRep;
            var r = ReputationModule.ApplyReputationCurve(-(float)nominal, rep);
            return -r.actualDelta;
        }

        /// <summary>
        /// The purchase predicate: refused when a cost of the pool lies ahead, stock itself
        /// would allow (<c>live &gt;= cost</c>, raw, as stock's own checks compare; a plain
        /// shortage stays stock's), and what the click takes from the pool is above what is
        /// spendable. For reputation that is the cost through stock's curve at the live
        /// reputation (<see cref="ChargedBy"/>): stock charges it through
        /// <c>Reputation.AddReputation</c>, and the need it is compared with is post-curve.
        /// </summary>
        internal static PurchaseRefusal EvaluatePurchase(ClickReservationSnapshot snapshot, StockPool pool, double cost)
        {
            var result = new PurchaseRefusal { Pool = pool, Cost = cost, Charged = cost };
            if (snapshot == null || !(cost > 0.0)) return result;
            ClickPoolReserve r = snapshot.Get(pool);
            result.Spendable = r.Spendable;
            if (!r.CostAhead) return result;
            if (!double.IsNaN(r.Live) && r.Live < cost) return result;
            result.Charged = ChargedBy(r, cost);
            result.Refused = result.Charged > r.Spendable + Epsilon;
            return result;
        }

        /// <summary>
        /// What a purchase of <paramref name="cost"/> takes from the pool: the cost itself for
        /// funds and science; for reputation the post-curve loss at the live reputation (the
        /// running value when the live one is unknown).
        /// </summary>
        internal static double ChargedBy(ClickPoolReserve r, double cost)
        {
            if (!(cost > 0.0)) return 0.0;
            if (r.Pool != StockPool.Reputation) return cost;
            // The curve steps once per unit of loss; a cost beyond the whole reputation span
            // (stock clamps the pool to +-1000) is refused either way, so it is read raw.
            if (cost > 2.0 * ReputationModule.RepRange) return cost;
            double at = !double.IsNaN(r.Live) ? r.Live : r.Target;
            if (double.IsNaN(at) || double.IsInfinity(at)) at = 0.0;
            return CurvedLoss(cost, at);
        }

        /// <summary>A purchase over several pools (a strategy's setup): the first pool that refuses.</summary>
        internal static PurchaseRefusal EvaluatePurchase(ClickReservationSnapshot snapshot,
            double fundsCost, double scienceCost, double reputationCost)
        {
            PurchaseRefusal funds = EvaluatePurchase(snapshot, StockPool.Funds, fundsCost);
            if (funds.Refused) return funds;
            PurchaseRefusal science = EvaluatePurchase(snapshot, StockPool.Science, scienceCost);
            if (science.Refused) return science;
            return EvaluatePurchase(snapshot, StockPool.Reputation, reputationCost);
        }

        /// <summary>
        /// What a Mission Control Decline charges at the click (stock 1.12.5, decompiled
        /// <c>Contracts.Contract</c>): <c>RepLossDeclined</c>, post-curve at
        /// <paramref name="currentRep"/>.
        /// </summary>
        internal static ContractClickEffect DeclineEffect(double repLossDeclined, double currentRep)
        {
            return new ContractClickEffect { ReputationDelta = -CurvedLoss(repLossDeclined, currentRep) };
        }

        /// <summary>
        /// The Mission Control predicate (ruling L1.3): refused when, in a pool with a cost
        /// ahead, <c>spendable + delta &lt; min(0, spendable)</c>, so a click that improves an
        /// already short pool is never refused. Funds first, then reputation (stock contracts
        /// carry no science).
        /// </summary>
        internal static ContractClickRefusal EvaluateContractClick(ClickReservationSnapshot snapshot, ContractClickEffect effect)
        {
            var result = new ContractClickRefusal();
            if (snapshot == null) return result;
            double shortfall;
            if (PoolRefuses(snapshot.Funds, effect.FundsDelta, out shortfall))
                return new ContractClickRefusal { Refused = true, Pool = StockPool.Funds, Shortfall = shortfall };
            if (PoolRefuses(snapshot.Reputation, effect.ReputationDelta, out shortfall))
                return new ContractClickRefusal { Refused = true, Pool = StockPool.Reputation, Shortfall = shortfall };
            return result;
        }

        internal static bool PoolRefuses(ClickPoolReserve r, double delta, out double shortfall)
        {
            shortfall = 0.0;
            if (!r.CostAhead) return false;
            double after = r.Spendable + delta;
            double limit = Math.Min(0.0, r.Spendable);
            if (!(after < limit - Epsilon)) return false;
            shortfall = limit - after;
            return true;
        }

        /// <summary>The unit word of a pool in a reason sentence.</summary>
        internal static string UnitOf(StockPool pool)
        {
            switch (pool)
            {
                case StockPool.Science: return "science";
                case StockPool.Reputation: return "reputation";
                default: return "funds";
            }
        }

        /// <summary>An amount in a pool's own format: funds whole, science and reputation to one decimal.</summary>
        internal static string FormatAmount(StockPool pool, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) value = 0.0;
            return pool == StockPool.Funds ? value.ToString("N0", IC) : value.ToString("F1", IC);
        }

        internal static string DescribePool(ClickPoolReserve r)
        {
            return r.Pool + "(ahead=" + (r.CostAhead ? "1" : "0")
                + " target=" + r.Target.ToString("R", IC)
                + " need=" + r.Need.ToString("R", IC)
                + " live=" + r.Live.ToString("R", IC)
                + " spendable=" + r.Spendable.ToString("R", IC) + ")";
        }
    }

    /// <summary>
    /// The live side of the click predicates: builds the <see cref="ClickReservationSnapshot"/>
    /// at now from the effective ledger (one cached probe per ledger state and row interval)
    /// and the live pools, and owns the shared reason text. Every
    /// mark and every backstop goes through here, so both read the same snapshot. Inert (no
    /// probe, no live read) while no committed cost row lies after now.
    /// </summary>
    internal static class ClickReservationGate
    {
        private const string Tag = "ClickReserve";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Test seam: the live value of a pool (NaN for unknown).</summary>
        internal static Func<StockPool, double> LivePoolProviderForTesting;

        /// <summary>Test seam: stock's <c>RepLossDeclined</c>.</summary>
        internal static Func<double> RepLossDeclinedProviderForTesting;

        private static readonly object syncRoot = new object();
        private static object cachedEls;
        private static int cachedLedgerVersion = int.MinValue;
        private static double cachedFromUT = double.NaN;
        private static double cachedUntilUT = double.NaN;
        private static RecalculationEngine.ClickReservationProbe cachedProbe;

        /// <summary>How many probes ran (tests pin the cache and the inert fast path).</summary>
        internal static int ProbeCount { get; private set; }

        /// <summary>The snapshot at the committed-future clock's now.</summary>
        internal static ClickReservationSnapshot Current()
        {
            double now;
            try
            {
                now = CommittedFutureIndexCache.CurrentUT();
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "click-reserve-clock-failed",
                    "Click reservation clock read failed (" + ex.GetType().Name + ": " + ex.Message
                    + ") - failing open: no click is refused for the reservation");
                return ClickReservationSnapshot.Inert(double.NaN);
            }
            return SnapshotAt(now);
        }

        /// <summary>
        /// The snapshot at <paramref name="now"/>. Runs inside stock click prefixes
        /// (<c>Contract.Decline</c>, the purchase and hire buttons), the
        /// launch test and the funds tooltip, so it fails OPEN: any exception logs one
        /// rate-limited Warn and returns the inert snapshot, which refuses nothing. A Parsek
        /// bug never breaks a stock click.
        /// </summary>
        internal static ClickReservationSnapshot SnapshotAt(double now)
        {
            try
            {
                return SnapshotAtCore(now);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "click-reserve-snapshot-failed",
                    "Click reservation snapshot failed at ut=" + now.ToString("R", IC) + " ("
                    + ex.GetType().Name + ": " + ex.Message + ") - failing open: no click is refused for the reservation");
                return ClickReservationSnapshot.Inert(now);
            }
        }

        /// <summary>Test seam: throws inside the snapshot (the fail-open path).</summary>
        internal static Action SnapshotFaultForTesting;

        private static ClickReservationSnapshot SnapshotAtCore(double now)
        {
            var fault = SnapshotFaultForTesting;
            if (fault != null) fault();
            IReadOnlyList<GameAction> els = EffectiveState.ComputeELS();
            if (!HasCostRowAfter(els, now))
                return ClickReservationSnapshot.Inert(now);

            RecalculationEngine.ClickReservationProbe probe = ProbeAt(els, now);
            RecalculationEngine.ClickPoolAhead fundsAhead, scienceAhead, repAhead;
            probe.TryGetPool(StockPool.Funds, out fundsAhead);
            probe.TryGetPool(StockPool.Science, out scienceAhead);
            probe.TryGetPool(StockPool.Reputation, out repAhead);
            if (!fundsAhead.CostAhead && !scienceAhead.CostAhead && !repAhead.CostAhead)
                return ClickReservationSnapshot.Inert(now);

            var funds = probe.Find<FundsModule>();
            var science = probe.Find<ScienceModule>();
            var rep = probe.Find<ReputationModule>();
            double fundsTarget = funds != null ? funds.GetProjectionMinBalance() : double.PositiveInfinity;
            double scienceTarget = science != null ? science.GetProjectionMinBalance() : double.PositiveInfinity;
            double repTarget = rep != null ? rep.GetRunningRep() : double.PositiveInfinity;

            double liveFunds = ReadLive(StockPool.Funds);
            double liveScience = ReadLive(StockPool.Science);
            double liveRep = ReadLive(StockPool.Reputation);

            var snapshot = new ClickReservationSnapshot
            {
                UT = now,
                Funds = ClickReservation.Compose(StockPool.Funds, fundsAhead.CostAhead, fundsTarget, fundsAhead.Need,
                    liveFunds),
                Science = ClickReservation.Compose(StockPool.Science, scienceAhead.CostAhead, scienceTarget,
                    scienceAhead.Need, liveScience),
                Reputation = ClickReservation.Compose(StockPool.Reputation, repAhead.CostAhead, repTarget, repAhead.Need,
                    liveRep),
            };
            ParsekLog.VerboseOnChange(Tag, "click-reserve-snapshot", snapshot.Describe(),
                "Click reservation (a committed cost lies ahead): " + snapshot.Describe());
            return snapshot;
        }

        /// <summary>True when some committed cost-type row of any pool lies after <paramref name="now"/>.</summary>
        internal static bool HasCostRowAfter(IReadOnlyList<GameAction> els, double now)
        {
            if (els == null) return false;
            for (int i = 0; i < els.Count; i++)
            {
                var a = els[i];
                if (a != null && a.UT > now && ReservedFloorPlan.IsAnyPoolCostRow(a))
                    return true;
            }
            return false;
        }

        private static RecalculationEngine.ClickReservationProbe ProbeAt(IReadOnlyList<GameAction> els, double now)
        {
            int ledgerVersion = Ledger.StateVersion;
            lock (syncRoot)
            {
                if (cachedProbe != null && ReferenceEquals(cachedEls, els) && cachedLedgerVersion == ledgerVersion
                    && now >= cachedFromUT && now < cachedUntilUT)
                    return cachedProbe;
            }

            var list = new List<GameAction>(els);
            var probe = RecalculationEngine.ProbeClickReservationAtCutoff(LedgerOrchestrator.Modules, list, now);
            // The probe holds until the clock reaches the next row after now.
            double until = double.PositiveInfinity;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].UT > now && list[i].UT < until)
                    until = list[i].UT;
            lock (syncRoot)
            {
                cachedProbe = probe;
                cachedEls = els;
                cachedLedgerVersion = ledgerVersion;
                cachedFromUT = now;
                cachedUntilUT = until;
                ProbeCount++;
            }
            var parts = new List<string>(probe.Pools.Count);
            for (int i = 0; i < probe.Pools.Count; i++)
                parts.Add(probe.Pools[i].Pool + "(ahead=" + probe.Pools[i].CostRowsAhead.ToString(IC)
                    + " need=" + probe.Pools[i].Need.ToString("R", IC) + ")");
            string state = string.Join(" ", parts.ToArray());
            ParsekLog.VerboseOnChange(Tag, "click-reserve-probe", state,
                "Click reservation probe at ut=" + now.ToString("R", IC) + " rows=" + list.Count.ToString(IC)
                + " validUntil=" + until.ToString("R", IC) + ": " + state);
            return probe;
        }

        /// <summary>Drops the cached probe (the next snapshot re-probes).</summary>
        internal static void Invalidate()
        {
            lock (syncRoot)
            {
                cachedProbe = null;
                cachedEls = null;
            }
        }

        // ------------------------------------------------------------ decisions

        /// <summary>
        /// The purchase decision at now, logged: the one call behind every purchase mark
        /// and backstop. <paramref name="what"/> names the purchase in the log.
        /// </summary>
        internal static PurchaseRefusal EvaluatePurchaseNow(StockPool pool, double cost, string what)
        {
            if (GameStateRecorder.IsReplayingActions) return new PurchaseRefusal { Pool = pool, Cost = cost };
            var snapshot = Current();
            var r = ClickReservation.EvaluatePurchase(snapshot, pool, cost);
            LogPurchase(r, snapshot, what);
            return r;
        }

        /// <summary>A strategy's setup over its three costs, at now, logged.</summary>
        internal static PurchaseRefusal EvaluatePurchaseNow(double funds, double science, double reputation, string what)
        {
            if (GameStateRecorder.IsReplayingActions) return new PurchaseRefusal { Pool = StockPool.Funds };
            var snapshot = Current();
            var r = ClickReservation.EvaluatePurchase(snapshot, funds, science, reputation);
            LogPurchase(r, snapshot, what);
            return r;
        }

        private static void LogPurchase(PurchaseRefusal r, ClickReservationSnapshot snapshot, string what)
        {
            if (!snapshot.AnyCostAhead) return;
            string line = (what ?? "purchase") + " pool=" + r.Pool + " cost=" + r.Cost.ToString("R", IC)
                + " charged=" + r.Charged.ToString("R", IC)
                + " spendable=" + r.Spendable.ToString("R", IC) + " refused=" + (r.Refused ? "true" : "false");
            if (r.Refused)
                ParsekLog.InfoRateLimited(Tag, "purchase-refused|" + (what ?? ""),
                    "Purchase refused, reserved for later costs: " + line + " " + snapshot.Describe());
            else
                ParsekLog.VerboseRateLimited(Tag, "purchase-allowed|" + (what ?? ""),
                    "Purchase allowed under the click reservation: " + line);
        }

        /// <summary>
        /// The purchase backstop: refuses (true) and shows the refused-click dialog when
        /// <see cref="EvaluatePurchaseNow(StockPool, double, string)"/> refuses, the same
        /// decision the greyed control reads (<see cref="LayerPurchase"/>).
        /// </summary>
        internal static bool TryRefusePurchase(StockPool pool, double cost, string what, string dialogTitle)
        {
            PurchaseRefusal r = EvaluatePurchaseNow(pool, cost, what);
            if (!r.Refused) return false;
            ShowRefused(r, dialogTitle);
            return true;
        }

        /// <summary>The refused-click dialog of a purchase: the shared sentence and its numbers.</summary>
        internal static void ShowRefused(PurchaseRefusal r, string dialogTitle)
        {
            CommittedActionDialog.ShowBlocked(dialogTitle ?? "Cannot buy",
                ReservationExplanation.ClickReserve().Body,
                ReservationExplanation.ClickReservePurchaseDetail(r.Pool, ChargedOf(r), r.Spendable));
        }

        /// <summary>
        /// The purchase mark: a decoration no committed row blocks becomes a
        /// <see cref="StockUiDecorationKind.ContractReserve"/> block (marked by the greyed
        /// control's reason) when the click reservation refuses the purchase. A decoration a
        /// committed row already blocks keeps its own reason.
        /// </summary>
        internal static StockUiDecoration LayerPurchase(StockUiDecoration d, StockPool pool, double cost, string what)
        {
            if (d.Blocked) return d;
            PurchaseRefusal r = EvaluatePurchaseNow(pool, cost, what);
            return LayerPurchase(d, r);
        }

        /// <summary>Pure form of <see cref="LayerPurchase(StockUiDecoration, StockPool, double, string)"/>.</summary>
        internal static StockUiDecoration LayerPurchase(StockUiDecoration d, PurchaseRefusal r)
        {
            if (d.Blocked || !r.Refused) return d;
            d.Kind = StockUiDecorationKind.ContractReserve;
            d.Marked = true;
            d.Blocked = true;
            d.Why = PurchaseReason(r);
            d.Title = ReservationExplanation.ClickReserve().Title;
            d.UT = double.NaN;
            // The refusal wins over an allowed-earlier note (owner ruling 2026-12-06).
            d.Note = null;
            return d;
        }

        /// <summary>The reason for a refused purchase: the shared sentence and its numbers.</summary>
        internal static string PurchaseReason(PurchaseRefusal r)
        {
            return ReservationExplanation.ClickReserve().Body + " "
                + ReservationExplanation.ClickReservePurchaseDetail(r.Pool, ChargedOf(r), r.Spendable);
        }

        /// <summary>The amount a refusal names: what the click would take (post-curve for
        /// reputation), the cost when a caller built the refusal without it.</summary>
        internal static double ChargedOf(PurchaseRefusal r)
        {
            return r.Charged > 0.0 ? r.Charged : r.Cost;
        }

        /// <summary>
        /// The reason for a refused Decline: the Decline sentence and the shortfall.
        /// </summary>
        internal static string DeclineReason(ContractClickRefusal r)
        {
            return ReservationExplanation.ContractDeclineReserve(r.Pool) + " "
                + ReservationExplanation.ClickReserveShortDetail(r.Pool, r.Shortfall);
        }

        /// <summary>The click-reservation input of one live contract's Mission Control
        /// decision, or null when no committed cost lies ahead (nothing to refuse).</summary>
        internal static ContractReserveInput InputFor(Contract contract, ClickReservationSnapshot snapshot)
        {
            if (contract == null || snapshot == null || !snapshot.AnyCostAhead) return null;
            ContractReserveInput input = InputFor(snapshot, RepLossDeclined());
            input.StockAllowsDecline = StockAllowsDecline(contract);
            return input;
        }

        /// <summary>
        /// Stock's own verdict on Decline, the one Mission Control click the reservation reads
        /// (KSP 1.12.5, decompiled <c>Contract</c>): <c>CanBeDeclined()</c>. An unreadable
        /// verdict counts as allowed, so the reservation still applies.
        /// </summary>
        private static bool StockAllowsDecline(Contract contract)
        {
            try { return contract.CanBeDeclined(); }
            catch (Exception) { return true; }
        }

        /// <summary>Pure form of <see cref="InputFor(Contract, ClickReservationSnapshot)"/>.</summary>
        internal static ContractReserveInput InputFor(ClickReservationSnapshot snapshot, double repLossDeclined)
        {
            if (snapshot == null) return null;
            double rep = double.IsNaN(snapshot.Reputation.Live) ? snapshot.Reputation.Target : snapshot.Reputation.Live;
            return new ContractReserveInput
            {
                Snapshot = snapshot,
                RepLossDeclined = repLossDeclined,
                CurrentReputation = double.IsNaN(rep) || double.IsInfinity(rep) ? 0.0 : rep,
            };
        }

        /// <summary>The live <c>RepLossDeclined</c> (stock career parameter).</summary>
        internal static double RepLossDeclined()
        {
            var seam = RepLossDeclinedProviderForTesting;
            if (seam != null) return seam();
            try { return ReadRepLossDeclinedCore(); }
            catch (Exception) { return 0.0; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadRepLossDeclinedCore()
        {
            var game = HighLogic.CurrentGame;
            if (game == null || game.Parameters == null || game.Parameters.Career == null) return 0.0;
            return game.Parameters.Career.RepLossDeclined;
        }

        private static double ReadLive(StockPool pool)
        {
            var seam = LivePoolProviderForTesting;
            if (seam != null) return seam(pool);
            try { return ReadLiveCore(pool); }
            catch (Exception) { return double.NaN; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadLiveCore(StockPool pool)
        {
            switch (pool)
            {
                case StockPool.Science:
                    return ResearchAndDevelopment.Instance != null ? ResearchAndDevelopment.Instance.Science : double.NaN;
                case StockPool.Reputation:
                    return Reputation.Instance != null ? Reputation.Instance.reputation : double.NaN;
                default:
                    return Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
            }
        }

        internal static void ResetForTesting()
        {
            LivePoolProviderForTesting = null;
            RepLossDeclinedProviderForTesting = null;
            SnapshotFaultForTesting = null;
            Invalidate();
            lock (syncRoot)
            {
                cachedLedgerVersion = int.MinValue;
                cachedFromUT = double.NaN;
                cachedUntilUT = double.NaN;
                ProbeCount = 0;
            }
        }
    }
}
