using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Income with no ledger channel is live-only (design 3.15 step 9, owner ruling
    /// 2026-10-26). An earning stock applied under a reason no Parsek channel converts (the
    /// Alt+F12 cheat menu, a Making History mission reward, a mod's own reason) is filed as an
    /// untagged row at its own UT naming that reason (<see cref="GameAction.IncomeReason"/>),
    /// instead of reaching the ledger later as a <see cref="GameActionType.StockPoolAdjustment"/>
    /// dated at the next update. It counts on the timeline it was earned on.
    ///
    /// <para>Positive evidence only. <c>TransactionReasons.None</c> is NOT income: it is the
    /// reason Parsek's own pool writes (<see cref="KspStatePatcher"/>) and other mods' pool
    /// corrections use, so it stays on the adjustment path. A reason that names any converted
    /// stock channel (contracts, vessels, strategies, science, structures, R&amp;D, crew,
    /// progression) is never income either, even from a mod: the ledger cannot tell a mod's
    /// payment under such a reason from stock's. A loss under a mod's or a mission's reason
    /// is not filed. Pool differences an older save brings stay adjustment rows (3.13).</para>
    ///
    /// <para>Cheats. Every change stock applies under <c>Cheating</c>, up or down,
    /// through the Add path (the Alt+F12 menu's buttons) or the Set path (the debug console's
    /// <c>/funds</c>, <c>/science</c>, <c>/reputation</c> and <c>/b4d455</c>, which run no
    /// currency query), is filed at the moment it happens from the currency's changed event,
    /// at the amount stock applied (<see cref="BuildCheatChangeRow"/>): a gain as the income
    /// row above, a loss as its spending counterpart. The currency query door files nothing
    /// for <c>Cheating</c>, so no change is filed twice, and the pool measurement then finds
    /// nothing left to adjust. A cheat row is one of these, the debug-menu contract completion
    /// with its strategy legs (<see cref="CheatLedgerScope"/>) or the debug-menu Create kerbal
    /// (<see cref="CheatKerbalCreation"/>).</para>
    ///
    /// <para>Kept on time travel (owner rulings 2026-12-11). Every live-only row, a cheat row
    /// and mission or mod income alike, is re-applied from the timeline after Parsek's own time
    /// travel (<see cref="ShouldDropOnLoad"/>): a Rewind to Launch, Warp to game start, Warp
    /// back, Re-Fly start or Discard Re-fly keeps it, and the recalculation applies it when the
    /// clock reaches it. A load of a save made before it (a quickload or the Load Game menu
    /// read the save's own ledger) does not have it, and a stock revert undoes one made during
    /// the reverted flight. Both judge by when the row was made, never by its UT: one an
    /// earlier rewind kept as committed future is in every save written since and in the
    /// revert target's rows, so it stays (the held set <see cref="ShouldDropOnLoad"/> reads).
    /// Mission and mod income is counted once (<see cref="DecideAbsorb"/>): a mod whose
    /// state rolled back with the load may pay the same reason again, and the walk credits the
    /// larger of what each timeline earned under that reason and currency, never the sum.</para>
    /// </summary>
    internal static partial class LiveOnlyIncome
    {
        internal const string Tag = "LiveOnlyIncome";

        /// <summary>Below this an earning is not filed (pool noise).</summary>
        internal const double MinAmount = 1e-3;

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // Every stock reason bit some Parsek capture channel converts. Cheating and Mission are
        // the two named reasons no channel converts.
        private const int ConvertedChannelBits =
            (int)(TransactionReasons.ContractAdvance | TransactionReasons.ContractReward
                | TransactionReasons.ContractPenalty | TransactionReasons.VesselRollout
                | TransactionReasons.VesselRecovery | TransactionReasons.VesselLoss
                | TransactionReasons.StrategyInput | TransactionReasons.StrategyOutput
                | TransactionReasons.StrategySetup | TransactionReasons.ScienceTransmission
                | TransactionReasons.StructureRepair | TransactionReasons.StructureCollapse
                | TransactionReasons.StructureConstruction | TransactionReasons.RnDTechResearch
                | TransactionReasons.RnDPartPurchase | TransactionReasons.CrewRecruited
                | TransactionReasons.ContractDecline | TransactionReasons.Progression);

        /// <summary>
        /// Pure: an earning under <paramref name="reason"/> has no ledger channel. True for
        /// <c>Cheating</c>, <c>Mission</c>, <c>Any</c> and any value whose bits name no
        /// converted channel (a mod's own reason); false for <c>None</c> and for any value
        /// with a converted channel's bit.
        /// </summary>
        internal static bool IsUnconvertedReason(TransactionReasons reason)
        {
            if (reason == TransactionReasons.None)
                return false;
            if (reason == TransactionReasons.Any)
                return true;
            return ((int)reason & ConvertedChannelBits) == 0;
        }

        /// <summary>
        /// Pure: the live-only rows for one stock currency query: one per currency the query
        /// pays a positive input of at least <see cref="MinAmount"/>, at the gross input (a
        /// strategy's diversion, if any, is its own conversion leg). Empty for a reason with a
        /// channel. Funds: <c>FundsEarning</c> / <c>Other</c>; reputation: a nominal
        /// <c>ReputationEarning</c> / <c>Other</c> (the walk runs stock's curve); science: an
        /// uncapped, subject-less <c>ScienceLabEarning</c>.
        /// </summary>
        internal static List<GameAction> BuildRows(TransactionReasons reason, StrategyConversionQuery query, double ut)
        {
            var rows = new List<GameAction>();
            if (!IsUnconvertedReason(reason))
                return rows;
            string reasonName = reason.ToString();
            if (query.InputFunds >= MinAmount)
                rows.Add(new GameAction
                {
                    UT = ut,
                    Type = GameActionType.FundsEarning,
                    FundsAwarded = (float)query.InputFunds,
                    FundsSource = FundsEarningSource.Other,
                    IncomeReason = reasonName
                });
            if (query.InputScience >= MinAmount)
                rows.Add(new GameAction
                {
                    UT = ut,
                    Type = GameActionType.ScienceLabEarning,
                    ScienceAwarded = (float)query.InputScience,
                    IncomeReason = reasonName
                });
            if (query.InputReputation >= MinAmount)
                rows.Add(new GameAction
                {
                    UT = ut,
                    Type = GameActionType.ReputationEarning,
                    NominalRep = (float)query.InputReputation,
                    RepSource = ReputationSource.Other,
                    IncomeReason = reasonName
                });
            return rows;
        }

        /// <summary>
        /// Called by the recorder's currency-modified door (after its replay stand-down):
        /// files the live-only rows of one query, if any. Logs one Verbose line for an
        /// unconverted reason that paid nothing positive.
        /// </summary>
        internal static void Capture(TransactionReasons reason, StrategyConversionQuery query, double ut)
        {
            if (!IsUnconvertedReason(reason))
                return;
            if (IsCheatReason(reason))
            {
                ParsekLog.VerboseRateLimited(Tag, "cheat-query",
                    "Cheating currency query: nothing filed here - the changed event files the amount stock applied");
                return;
            }
            List<GameAction> rows = BuildRows(reason, query, ut);
            if (rows.Count == 0)
            {
                ParsekLog.VerboseRateLimited(Tag, "no-income-" + reason,
                    $"Unconverted reason {reason} moved no positive amount - nothing filed " +
                    "(a loss stays on the pool adjustment path)");
                return;
            }
            LedgerOrchestrator.OnLiveOnlyIncome(ut, rows, reason.ToString());
        }

        /// <summary>The stock reason of a cheat (the Alt+F12 menu and the debug console).</summary>
        internal static readonly string CheatReason = TransactionReasons.Cheating.ToString();

        /// <summary>Pure: true for exactly stock's <c>Cheating</c> reason.</summary>
        internal static bool IsCheatReason(TransactionReasons reason)
        {
            return reason == TransactionReasons.Cheating;
        }

        /// <summary>
        /// Pure: the live-only row for one cheat change of <paramref name="pool"/> by
        /// <paramref name="delta"/> (new value minus old, as stock applied it), or null below
        /// <see cref="MinAmount"/> or for a non-finite delta. Gains: <c>FundsEarning</c> /
        /// <c>Other</c>, an uncapped subject-less <c>ScienceLabEarning</c>, a
        /// <c>ReputationEarning</c> / <c>LiveOnly</c>. Losses (positive magnitudes):
        /// <c>FundsSpending</c> / <c>LiveOnly</c>, a node-less <c>ScienceSpending</c>, a
        /// <c>ReputationPenalty</c> / <c>LiveOnly</c>. Reputation rows carry the post-curve
        /// amount and are applied as stored.
        /// </summary>
        internal static GameAction BuildCheatChangeRow(StockPool pool, double delta, double ut)
            => BuildChangeRow(pool, delta, ut, CheatReason);

        /// <summary>
        /// Pure: <see cref="BuildCheatChangeRow"/>'s row under any live-only
        /// <paramref name="reason"/> (<see cref="CaptureModQuery"/> and
        /// <see cref="CaptureModReputation"/> name a mod's).
        /// </summary>
        internal static GameAction BuildChangeRow(StockPool pool, double delta, double ut, string reason)
        {
            if (double.IsNaN(delta) || double.IsInfinity(delta) || Math.Abs(delta) < MinAmount)
                return null;
            float magnitude = (float)Math.Abs(delta);
            bool gain = delta > 0.0;
            var row = new GameAction { UT = ut, IncomeReason = reason };
            switch (pool)
            {
                case StockPool.Funds:
                    if (gain)
                    {
                        row.Type = GameActionType.FundsEarning;
                        row.FundsAwarded = magnitude;
                        row.FundsSource = FundsEarningSource.Other;
                    }
                    else
                    {
                        row.Type = GameActionType.FundsSpending;
                        row.FundsSpent = magnitude;
                        row.FundsSpendingSource = FundsSpendingSource.LiveOnly;
                    }
                    return row;
                case StockPool.Science:
                    if (gain)
                    {
                        row.Type = GameActionType.ScienceLabEarning;
                        row.ScienceAwarded = magnitude;
                    }
                    else
                    {
                        row.Type = GameActionType.ScienceSpending;
                        row.Cost = magnitude;
                    }
                    return row;
                case StockPool.Reputation:
                    if (gain)
                    {
                        row.Type = GameActionType.ReputationEarning;
                        row.NominalRep = magnitude;
                        row.RepSource = ReputationSource.LiveOnly;
                    }
                    else
                    {
                        row.Type = GameActionType.ReputationPenalty;
                        row.NominalPenalty = magnitude;
                        row.RepPenaltySource = ReputationPenaltySource.LiveOnly;
                    }
                    return row;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Called by the recorder's funds / science / reputation changed doors for a change
        /// under <c>Cheating</c> (after their replay stand-down): files its live-only row, if
        /// any. In a race save the flight being recorded is marked too; the save's mark is read
        /// from the row. Returns true when a row was filed.
        /// </summary>
        internal static bool CaptureCheatChange(StockPool pool, double delta, double ut)
        {
            GameAction row = BuildCheatChangeRow(pool, delta, ut);
            if (row == null)
            {
                ParsekLog.Verbose(Tag,
                    $"Cheat {pool} change {delta.ToString("R", IC)} below {MinAmount.ToString("R", IC)} - nothing filed");
                return false;
            }
            LedgerOrchestrator.OnLiveOnlyIncome(ut, new List<GameAction> { row }, CheatReason);
            FlightRecorder.NoteToolUseOnActiveRecording(ToolKind.CheatCurrency, ToolDetail(pool), ut);
            return true;
        }

        private static string ToolDetail(StockPool pool)
        {
            switch (pool)
            {
                case StockPool.Funds: return ToolUseDecision.FundsDetail;
                case StockPool.Science: return ToolUseDecision.ScienceDetail;
                default: return ToolUseDecision.ReputationDetail;
            }
        }

        /// <summary>
        /// Files what one currency query of a supported mod moved inside its
        /// <see cref="ModMoneyScope"/>, up or down, as live-only rows under
        /// <paramref name="reason"/>: mission or mod income, or a cost
        /// (<see cref="IsModCostRow"/>), at what stock moved, a strategy's share included
        /// (<see cref="NetOfStrategies"/>). Funds and science only: reputation is
        /// filed from its changed event (<see cref="CaptureModReputation"/>), because a mod may
        /// move it without a query. Returns how many rows it filed.
        /// </summary>
        internal static int CaptureModQuery(StrategyConversionQuery query, double ut, string reason)
        {
            var rows = new List<GameAction>();
            AddChangeRows(rows, StockPool.Funds, query.InputFunds, ut, reason, ModMoneyScope.CurrentPayers);
            AddChangeRows(rows, StockPool.Science, query.InputScience, ut, reason, ModMoneyScope.CurrentPayers);
            if (rows.Count > 0)
                LedgerOrchestrator.OnLiveOnlyIncome(ut, rows, reason);
            return rows.Count;
        }

        /// <summary>
        /// Pure: adds the rows of one change of <paramref name="pool"/>: one under
        /// <paramref name="reason"/>, or one for each of <paramref name="payers"/> the mod owed some of
        /// this currency, at its share of what stock moved. The shares add up to the change also when a
        /// strategy or stock's reputation curve made it another number than the mod asked for. A change
        /// none of them was owed goes to the first.
        /// </summary>
        internal static void AddChangeRows(
            List<GameAction> rows, StockPool pool, double delta, double ut, string reason,
            IList<ModMoneyScope.Payer> payers)
        {
            if (payers == null || payers.Count == 0)
            {
                GameAction only = BuildChangeRow(pool, delta, ut, reason);
                if (only != null) rows.Add(only);
                return;
            }
            double owed = 0.0;
            int last = 0;
            for (int i = 0; i < payers.Count; i++)
            {
                double share = OwedTo(payers[i], pool);
                if (!(share > 0.0)) continue;
                owed += share;
                last = i;
            }
            double left = delta;
            for (int i = 0; i <= last; i++)
            {
                double share = OwedTo(payers[i], pool);
                if (owed > 0.0 && !(share > 0.0)) continue;
                double part = i == last ? left : delta * (share / owed);
                left -= part;
                GameAction row = BuildChangeRow(pool, part, ut, ModMoneyScope.WithSubject(reason, payers[i].Subject));
                if (row == null) continue;
                row.PayerPartId = payers[i].PartId;
                row.EarnedUT = payers[i].EarnedUT;
                rows.Add(row);
            }
        }

        private static double OwedTo(ModMoneyScope.Payer payer, StockPool pool)
            => pool == StockPool.Funds ? payer.Funds : pool == StockPool.Science ? payer.Science : payer.Reputation;

        /// <summary>
        /// Pure: <paramref name="query"/> with a strategy's share in its inputs, as the pools move.
        /// A share filed as a conversion leg would follow no award and be paid again with every
        /// repeat of the mod's payment (Bureaucracy pays its budget under stock's contract reasons,
        /// which Outsourced R&amp;D turns into science); in the mod's own rows it is counted once
        /// with it. Reputation stays: its row is what stock applied.
        /// </summary>
        internal static StrategyConversionQuery NetOfStrategies(StrategyConversionQuery query)
        {
            query.InputFunds += query.DeltaFunds;
            query.InputScience += query.DeltaScience;
            query.DeltaFunds = 0.0;
            query.DeltaScience = 0.0;
            return query;
        }

        /// <summary>Pure: the amount a query of a mod moves, in its one input currency; the first
        /// that is not 0.</summary>
        internal static double QueryDelta(StrategyConversionQuery query)
        {
            if (query.InputFunds != 0.0) return query.InputFunds;
            if (query.InputScience != 0.0) return query.InputScience;
            return query.InputReputation;
        }

        /// <summary>
        /// Pure: <paramref name="query"/> with a funds cost cut to what the player had. Bureaucracy
        /// charges its month's debts whether or not the player can pay, and stock stops the total
        /// at 0: the part beyond it was never paid, so it is no cost of the timeline.
        /// <paramref name="fundsBeforeClamp"/> is stock's total with the whole cost off. Nothing is
        /// cut with stock's negative currency setting on.
        /// </summary>
        internal static StrategyConversionQuery CapFundsCost(
            StrategyConversionQuery query, double fundsBeforeClamp, bool allowNegativeCurrency)
        {
            if (allowNegativeCurrency || !(query.InputFunds < 0.0) || !(fundsBeforeClamp < 0.0))
                return query;
            double charged = query.InputFunds;
            query.InputFunds = Math.Min(0.0, charged - fundsBeforeClamp);
            ParsekLog.Info(Tag, $"Mod cost of {(-charged).ToString("R", IC)} funds is more than the player had: "
                + $"{(-query.InputFunds).ToString("R", IC)} was paid and is filed");
            return query;
        }

        /// <summary>
        /// Files one reputation change inside a supported mod's <see cref="ModMoneyScope"/>, up or
        /// down, at the amount stock applied: after stock's curve and with any strategy's share in
        /// it, so the row is never curved again. <c>Reputation.addReputation_discrete</c> runs no
        /// currency query (decompiled), so the changed event is the one place that sees every
        /// change. Returns true when a row was filed.
        /// </summary>
        internal static bool CaptureModReputation(double delta, double ut, string reason)
        {
            var rows = new List<GameAction>();
            AddChangeRows(rows, StockPool.Reputation, delta, ut, reason, ModMoneyScope.CurrentPayers);
            if (rows.Count > 0)
                LedgerOrchestrator.OnLiveOnlyIncome(ut, rows, reason);
            return rows.Count > 0;
        }

        /// <summary>Pure: reputation a supported mod took (a live-only loss that is not a cheat).
        /// Counted once like a cost, but nothing the player can spend, so nothing is kept back
        /// for it.</summary>
        internal static bool IsModReputationLoss(GameAction row)
        {
            return IsModIncomeRow(row) && row.Type == GameActionType.ReputationPenalty;
        }

        /// <summary>
        /// Pure: a funds or science cost a supported mod charged (a live-only loss that is not a
        /// cheat). The player chose it, so it is a cost row like a stock purchase: kept back
        /// from spending ahead of its date and never forgiven at 0.
        /// </summary>
        internal static bool IsModCostRow(GameAction row)
        {
            return IsModIncomeRow(row) && (row.Type == GameActionType.FundsSpending
                || (row.Type == GameActionType.ScienceSpending && string.IsNullOrEmpty(row.NodeId)));
        }

        /// <summary>
        /// Pure: Parsek's own time travel, which keeps the player's timeline (owner rulings
        /// 2026-12-11 and Q1, the split <see cref="DifficultySettingsCarry"/> uses): a Rewind to
        /// Launch, Warp to game start or Warp back (<see cref="LoadKind.PlainRewind"/>), a Re-Fly
        /// start and a Discard Re-fly. A stock revert and an unannounced backwards load restore
        /// the save exactly.
        /// </summary>
        internal static bool IsTimelineTravelLoad(LoadKind kind)
        {
            switch (kind)
            {
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Pure: a debug-menu cheat row (reason exactly <c>Cheating</c>): a currency change, a
        /// row of a debug-menu contract completion (the completion and its strategy legs, all
        /// stamped by <see cref="CheatLedgerScope"/> at one UT) or a Create kerbal hire. Reads
        /// the reason only, never the row type, so a completion and its legs are always judged
        /// together. Mission and mod income are not cheats.
        /// </summary>
        internal static bool IsCheatRow(GameAction row)
        {
            return row != null && string.Equals(row.IncomeReason, CheatReason, StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure: a live-only row that is not a cheat: income a Making History mission or a mod
        /// paid under a reason no ledger channel converts (<see cref="BuildRows"/>).
        /// </summary>
        internal static bool IsModIncomeRow(GameAction row)
        {
            return row != null && row.IsLiveOnlyIncome && !IsCheatRow(row);
        }

        /// <summary>
        /// Pure: the row a load of <paramref name="kind"/> to <paramref name="loadedUT"/> drops
        /// from the in-memory ledger. Only a live-only row captured after the loaded clock
        /// (<see cref="LedgerHeldWindow.CaptureMomentUT"/>, so a row dated at the ledger
        /// held-through UT is judged at the clock it was earned at) on a time-travel load
        /// (<see cref="StockShadowTakeBack.IsTimeTravelLoad"/>) is a candidate. A cheat row
        /// (<see cref="IsCheatRow"/>) and mission or mod income (<see cref="IsModIncomeRow"/>)
        /// are kept on Parsek's own time travel (<see cref="IsTimelineTravelLoad"/>, owner
        /// rulings 2026-12-11) and re-applied when the clock reaches them. On a stock revert or
        /// an unannounced backwards load such a row is judged by when it was made, never by its
        /// UT: one the loaded state already held (<paramref name="heldByLoadedState"/> names its
        /// id: the revert target's rows for a revert, the loaded save's own ledger for a
        /// backwards load) was made before that state was saved, an earlier rewind kept it as
        /// committed future, and it stays; one made after is dropped. With no held set (a save
        /// with no ledger node, a revert with no remembered target) the UT decides, as before.
        /// On those two kinds the debug-menu KerbalHire row of a kerbal the debug menu made
        /// (<see cref="CheatKerbalCreation"/>) is also kept when
        /// <paramref name="flownByCommittedRecording"/> names him: a committed flight carried
        /// him, so the row stays as the record of how he was made.
        /// </summary>
        internal static bool ShouldDropOnLoad(
            GameAction row, LoadKind kind, double loadedUT, Func<string, bool> flownByCommittedRecording,
            Func<string, bool> heldByLoadedState = null)
        {
            if (row == null || !row.IsLiveOnlyIncome || !(LedgerHeldWindow.CaptureMomentUT(row) > loadedUT))
                return false;
            if (!StockShadowTakeBack.IsTimeTravelLoad(kind))
                return false;
            if (IsKeptCheat(row, kind, heldByLoadedState) || IsKeptModIncome(row, kind, heldByLoadedState))
                return false;
            if (row.Type == GameActionType.KerbalHire && flownByCommittedRecording != null
                && !string.IsNullOrEmpty(row.KerbalName) && flownByCommittedRecording(row.KerbalName))
                return false;
            return true;
        }

        /// <summary>
        /// Pure: a cheat row a load of <paramref name="kind"/> keeps past the loaded UT: every
        /// one on Parsek's own time travel, and on any other time-travel load one the loaded
        /// state already held (<see cref="IsHeldByLoadedState"/>).
        /// </summary>
        internal static bool IsKeptCheat(GameAction row, LoadKind kind, Func<string, bool> heldByLoadedState)
        {
            if (!IsCheatRow(row))
                return false;
            return IsTimelineTravelLoad(kind) || IsHeldByLoadedState(row, heldByLoadedState);
        }

        /// <summary>
        /// Pure: mission or mod income (<see cref="IsModIncomeRow"/>) a load of
        /// <paramref name="kind"/> keeps past the loaded UT, by the cheat rule
        /// (<see cref="IsKeptCheat"/>, owner ruling 2026-12-11 "keep it, count it once"): every
        /// one on Parsek's own time travel, and on any other time-travel load one the loaded
        /// state already held. A repeat of its reason on the new timeline is absorbed by the
        /// walk (<see cref="DecideAbsorb"/>), so it is never paid twice.
        /// </summary>
        internal static bool IsKeptModIncome(GameAction row, LoadKind kind, Func<string, bool> heldByLoadedState)
        {
            if (!IsModIncomeRow(row))
                return false;
            return IsTimelineTravelLoad(kind) || IsHeldByLoadedState(row, heldByLoadedState);
        }

        /// <summary>Pure: <paramref name="heldByLoadedState"/> names the row's id (a row with
        /// no id, or no held set, is not held).</summary>
        internal static bool IsHeldByLoadedState(GameAction row, Func<string, bool> heldByLoadedState)
        {
            return heldByLoadedState != null && row != null && !string.IsNullOrEmpty(row.ActionId)
                && heldByLoadedState(row.ActionId);
        }

        /// <summary>
        /// After a load of <paramref name="kind"/>: removes every live-only row
        /// <see cref="ShouldDropOnLoad"/> drops from the ledger and from the stock pool
        /// reference's counted rows (so no update carries it back as a removed row's
        /// adjustment), and names the cheat rows it keeps past the loaded UT. Returns how many
        /// rows it dropped. A load that is not time travel, or an unknown loaded UT, drops
        /// nothing.
        /// </summary>
        internal static int DropAfterTimeTravelLoad(
            LoadKind kind, double loadedUT, Func<string, bool> heldByLoadedState = null)
            => DropAfterTimeTravelLoadCore(kind, loadedUT, heldByLoadedState);

        /// <summary>
        /// The Re-Fly start's second pass: <c>RewindInvoker.ConsumePostLoad</c> replaces the
        /// whole ledger with the pre-invoke reconciliation bundle AFTER OnLoad's in-session pass
        /// ran, and that capture still holds the income earned after the rewind point, so the
        /// rule runs again on the restored ledger (a cheat row and mission or mod income are kept
        /// again). The UT is the loaded quicksave's own clock
        /// (<paramref name="loadedSaveUT"/>, the in-session pass's UT), else
        /// <paramref name="fallbackUT"/> (the live clock just after the load, else the rewind
        /// point's UT), raised to the ledger held-through UT the load installed.
        /// </summary>
        internal static int DropAfterReFlyBundleRestore(double loadedSaveUT, double fallbackUT)
        {
            // The loaded world's UT: raised to the held-through UT the quicksave carried (one
            // written inside a Rewind-to-Launch lead window holds everything up to it).
            double ut = LedgerHeldWindow.ResolveLedgerNowUT(ResolveReFlyDropUT(loadedSaveUT, fallbackUT));
            ParsekLog.Verbose(Tag,
                $"Re-Fly bundle restore: re-applying the live-only income rule at ut={ut.ToString("R", IC)} " +
                $"(loadedSaveUT={loadedSaveUT.ToString("R", IC)} fallbackUT={fallbackUT.ToString("R", IC)})");
            return DropAfterTimeTravelLoadCore(LoadKind.ReFlyStart, ut, null);
        }

        /// <summary>Pure: the UT the Re-Fly bundle restore drops income after.</summary>
        internal static double ResolveReFlyDropUT(double loadedSaveUT, double fallbackUT)
        {
            if (!double.IsNaN(loadedSaveUT) && !double.IsInfinity(loadedSaveUT))
                return loadedSaveUT;
            return fallbackUT;
        }

        /// <summary>At most this many kept or dropped rows are named one by one.</summary>
        internal const int MaxNamedRows = 20;

        private static int DropAfterTimeTravelLoadCore(
            LoadKind kind, double loadedUT, Func<string, bool> heldByLoadedState)
        {
            if (!StockShadowTakeBack.IsTimeTravelLoad(kind))
                return 0;
            if (double.IsNaN(loadedUT) || double.IsInfinity(loadedUT))
            {
                ParsekLog.Warn(Tag,
                    $"Live-only income not dropped for load kind={kind}: the loaded UT is unknown " +
                    "(any income after it stays on the ledger)");
                return 0;
            }

            // The kerbals the last walk saw on a committed recording (KerbalAssignment rows of
            // the effective recordings); the in-memory ledger and recordings outlive the load.
            KerbalsModule kerbals = LedgerOrchestrator.Kerbals;
            int keptMadeKerbals = 0;
            var keptCheats = new List<GameAction>();
            var keptModIncome = new List<GameAction>();
            Func<string, bool> flown = name => kerbals != null && kerbals.IsNamedInAnyRecording(name);
            List<GameAction> removed = Ledger.RemoveWhere(row =>
            {
                bool drop = ShouldDropOnLoad(row, kind, loadedUT, flown, heldByLoadedState);
                if (!drop && row != null && row.IsLiveOnlyIncome
                    && LedgerHeldWindow.CaptureMomentUT(row) > loadedUT)
                {
                    if (IsKeptCheat(row, kind, heldByLoadedState))
                    {
                        keptCheats.Add(row);
                    }
                    else if (IsKeptModIncome(row, kind, heldByLoadedState))
                    {
                        keptModIncome.Add(row);
                    }
                    else if (row.Type == GameActionType.KerbalHire)
                    {
                        keptMadeKerbals++;
                        ParsekLog.Info(Tag,
                            $"Kept live-only {row.Type} for '{row.KerbalName}' id={row.ActionId ?? "(none)"} " +
                            $"ut={row.UT.ToString("R", IC)} after the loaded UT: a committed recording flew him, " +
                            "so the row stays and makes him again as made when the clock reaches it");
                    }
                }
                return drop;
            }, "live-only income");
            var dropped = new List<string>();
            for (int i = 0; i < removed.Count; i++)
            {
                GameAction row = removed[i];
                if (!string.IsNullOrEmpty(row.ActionId))
                    dropped.Add(row.ActionId);
                if (i < MaxNamedRows)
                    ParsekLog.Verbose(Tag,
                        $"Dropped live-only income {row.Type} id={row.ActionId ?? "(none)"} {FormatAmount(row)} " +
                        $"reason={row.IncomeReason} ut={row.UT.ToString("R", IC)} (after the loaded UT)");
            }
            int forgotten = StockPoolReference.ForgetCounted(dropped);
            if (keptCheats.Count > 0)
            {
                // The loaded save's pool reference counts no row past its own clock, so a kept
                // row is not forgotten: the walk steps it once when the clock reaches it.
                ParsekLog.Info(Tag,
                    $"Time-travel load kind={kind} loadedUT={loadedUT.ToString("R", IC)}: kept " +
                    $"{keptCheats.Count.ToString(IC)} cheat row(s) after it, re-applied when the clock reaches them: " +
                    FormatKeptRows(keptCheats));
            }
            if (keptModIncome.Count > 0)
            {
                ParsekLog.Info(Tag,
                    $"Time-travel load kind={kind} loadedUT={loadedUT.ToString("R", IC)}: kept " +
                    $"{keptModIncome.Count.ToString(IC)} mission or mod income row(s) after it, re-applied when the " +
                    "clock reaches them and counted once against a repeat of the same reason: " +
                    FormatKeptIncomeRows(keptModIncome));
            }
            if (removed.Count > 0 || keptMadeKerbals > 0)
                ParsekLog.Info(Tag,
                    $"Time-travel load kind={kind} loadedUT={loadedUT.ToString("R", IC)}: dropped " +
                    $"{removed.Count.ToString(IC)} live-only income row(s) earned after it " +
                    $"(reference rows forgotten={forgotten.ToString(IC)} " +
                    $"keptMadeKerbals={keptMadeKerbals.ToString(IC)})");
            else if (keptCheats.Count == 0 && keptModIncome.Count == 0)
                ParsekLog.Verbose(Tag,
                    $"Time-travel load kind={kind} loadedUT={loadedUT.ToString("R", IC)}: no live-only income after it");
            return removed.Count;
        }

        /// <summary>Pure: <c>Type@UT</c> of each row, the first <see cref="MaxNamedRows"/>,
        /// with the count of the rest.</summary>
        internal static string FormatKeptRows(IList<GameAction> rows)
        {
            if (rows == null || rows.Count == 0)
                return "(none)";
            var parts = new List<string>();
            for (int i = 0; i < rows.Count && i < MaxNamedRows; i++)
                parts.Add(rows[i].Type + "@" + rows[i].UT.ToString("R", IC));
            string text = string.Join(", ", parts.ToArray());
            if (rows.Count > MaxNamedRows)
                text += " (+" + (rows.Count - MaxNamedRows).ToString(IC) + " more)";
            return text;
        }

        /// <summary>Pure: <c>Type reason=R amount@UT id=I</c> of each row, the first
        /// <see cref="MaxNamedRows"/>, with the count of the rest.</summary>
        internal static string FormatKeptIncomeRows(IList<GameAction> rows)
        {
            if (rows == null || rows.Count == 0)
                return "(none)";
            var parts = new List<string>();
            for (int i = 0; i < rows.Count && i < MaxNamedRows; i++)
                parts.Add(rows[i].Type + " reason=" + (rows[i].IncomeReason ?? "(none)") + " "
                    + FormatAmount(rows[i]) + "@" + rows[i].UT.ToString("R", IC)
                    + " id=" + (rows[i].ActionId ?? "(none)"));
            string text = string.Join(", ", parts.ToArray());
            if (rows.Count > MaxNamedRows)
                text += " (+" + (rows.Count - MaxNamedRows).ToString(IC) + " more)";
            return text;
        }

        /// <summary>Pure: true for a live-only loss row (a spending or penalty type).</summary>
        internal static bool IsLoss(GameAction row)
        {
            if (row == null || !row.IsLiveOnlyIncome)
                return false;
            return row.Type == GameActionType.FundsSpending
                || row.Type == GameActionType.ScienceSpending
                || row.Type == GameActionType.ReputationPenalty;
        }

        /// <summary>Pure: the amount text of a live-only row, e.g. <c>funds=500</c>.</summary>
        internal static string FormatAmount(GameAction row)
        {
            if (row == null)
                return "";
            switch (row.Type)
            {
                case GameActionType.FundsEarning: return "funds=" + row.FundsAwarded.ToString("R", IC);
                case GameActionType.FundsSpending: return "funds=-" + row.FundsSpent.ToString("R", IC);
                case GameActionType.ScienceLabEarning: return "science=" + row.ScienceAwarded.ToString("R", IC);
                case GameActionType.ScienceSpending: return "science=-" + row.Cost.ToString("R", IC);
                case GameActionType.ReputationEarning:
                    return (row.RepSource == ReputationSource.LiveOnly ? "rep=" : "nominalRep=")
                        + row.NominalRep.ToString("R", IC);
                case GameActionType.ReputationPenalty: return "rep=-" + row.NominalPenalty.ToString("R", IC);
                case GameActionType.KerbalHire: return "kerbal=" + (row.KerbalName ?? "(none)");
                default: return row.Type.ToString();
            }
        }
    }
}
