using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The pure per-category selections of an uninstall gap takeover
    /// (docs/dev/design-uninstall-gap-takeover.md section 2): what stock holds at the reinstall
    /// against what the ledger holds at <see cref="GapTakeoverRecord.ResumeUT"/>, as rows dated
    /// at the reinstall that pay nothing (the pools' change is the pool adjustment row), except
    /// subject science. Every row carries <see cref="GameAction.TakeoverId"/>.
    ///
    /// <para>"What the ledger holds at ResumeUT" reads the effective ledger's rows at or before
    /// ResumeUT; "named by the ledger" reads every row in any state. A committed row dated after
    /// the last Parsek save (inside the gap or after the reinstall) that names what stock gained
    /// in the gap is a result the gap repeated (owner ruling 8, 2026-12-18): the timeline's
    /// version counts. The gap's copy is not taken over, a reward stock paid for it is removed
    /// where Parsek can tell its amount (<see cref="DuplicateReward"/>,
    /// <see cref="BuildDuplicateRemovalRows"/>), and a cost stock charged for it stays spent.</para>
    ///
    /// <para>Owner ruling 9 (2026-12-18) narrows that for a tech node, a facility level, a
    /// contract ending and a strategy change the timeline makes AFTER the reinstall: the gap's
    /// state is kept now. Its row is filed at ResumeUT as it would be without the duplicate,
    /// and the timeline's later row costs nothing and changes nothing, through the walk's own
    /// once-per-identity rules (the purchase state rule for tech and facilities, the contract
    /// module's first-outcome rule, <see cref="StrategiesModule.MarkTakeoverRepeats"/> for
    /// strategies). Such a result is counted in <see cref="SelectStats.KeptNowIds"/>.</para>
    /// </summary>
    internal static partial class UninstallGapTakeover
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Stock's finished contract states that file a takeover row.</summary>
        internal enum FinishedState
        {
            Completed,
            Failed,
            DeadlineExpired,
            Cancelled,
        }

        /// <summary>One entry of stock's <c>ContractsFinished</c> list.</summary>
        internal struct FinishedContract
        {
            public string Guid;
            public FinishedState State;
            /// <summary>Stock's <c>DateFinished</c>; 0 or NaN when unknown.</summary>
            public double DateFinished;
            /// <summary>What stock paid at the completion (<c>FundsCompletion</c> and so on).</summary>
            public double FundsCompletion;
            public double ScienceCompletion;
            public double ReputationCompletion;
        }

        /// <summary>
        /// One contract stock holds accepted at the reinstall (Active, or finished Completed,
        /// Failed, DeadlineExpired or Cancelled): what its accept paid and which of its
        /// parameters stock holds Complete (todo GAP-DUP-CONTRACT-ADVANCE).
        /// </summary>
        internal struct AcceptedContract
        {
            public string Guid;
            /// <summary>Stock's <c>DateAccepted</c>; 0 or NaN when unknown.</summary>
            public double DateAccepted;
            /// <summary>Stock's <c>FundsAdvance</c>: stock's accept pays it and never zeroes it.</summary>
            public double FundsAdvance;
            /// <summary>
            /// The ids of the parameters stock holds Complete, in the form the parameter reward
            /// capture writes (<c>ContractParameterRewardCapturePatch.ResolveParameterId</c>).
            /// Stock zeroes a parameter's rewards when it pays them, so only the ids are read.
            /// </summary>
            public List<string> CompletedParameterIds;
        }

        /// <summary>
        /// One reward stock paid in the gap for a result a committed row dated after the last
        /// Parsek save also pays (owner ruling 8): the gap's copy is removed at the reinstall.
        /// Reputation is nominal (before stock's curve).
        /// </summary>
        internal struct DuplicateReward
        {
            public string Category;
            public string Identity;
            public double Funds;
            public double Science;
            public double Reputation;
        }

        /// <summary>Counters of one category's selection, for its summary line.</summary>
        internal struct SelectStats
        {
            public int Observed;
            public int Filed;
            public int Duplicates;
            public int Skipped;
            /// <summary>
            /// Owner ruling 9: the duplicates whose gap state is kept now (filed at ResumeUT
            /// while a committed row dated after the reinstall also has them); null when none.
            /// </summary>
            public List<string> KeptNowIds;

            /// <summary>The number of <see cref="KeptNowIds"/>.</summary>
            public int KeptNow => KeptNowIds != null ? KeptNowIds.Count : 0;

            internal void AddKeptNow(string id)
            {
                if (KeptNowIds == null)
                    KeptNowIds = new List<string>();
                KeptNowIds.Add(id ?? "(none)");
            }
        }

        private static GameAction Stamp(GameAction row, GapTakeoverRecord gap)
        {
            row.UT = gap.ResumeUT;
            row.RecordingId = null;
            row.TakeoverId = gap.Id;
            return row;
        }

        /// <summary>
        /// Pure: a committed row dated after the last Parsek save (inside the gap or after the
        /// reinstall), not one of a takeover's own rows: a result such a row has that the gap
        /// also reached is a duplicate (owner ruling 8).
        /// </summary>
        internal static bool IsLaterCommittedRow(GapTakeoverRecord gap, GameAction a)
        {
            return a != null && gap != null && a.TakeoverId == null && a.UT > gap.LastParsekSaveUT;
        }

        /// <summary>Pure: a later committed row (<see cref="IsLaterCommittedRow"/>) dated after the reinstall.</summary>
        private static bool IsAfterResume(GapTakeoverRecord gap, GameAction a)
        {
            return IsLaterCommittedRow(gap, a) && a.UT > gap.ResumeUT;
        }

        private static bool HasRowAfterResume(GapTakeoverRecord gap, IReadOnlyList<GameAction> effectiveActions,
            Func<GameAction, bool> match)
        {
            if (effectiveActions == null)
                return false;
            for (int i = 0; i < effectiveActions.Count; i++)
                if (IsAfterResume(gap, effectiveActions[i]) && match(effectiveActions[i]))
                    return true;
            return false;
        }

        // ================================================================
        // Contracts
        // ================================================================

        /// <summary>
        /// Pure: the contracts the ledger holds Active at ResumeUT (accepted at or before it, no
        /// complete / fail / cancel row at or before it, deadline not already passed by the last
        /// Parsek save), mapped to their accept row.
        /// </summary>
        internal static Dictionary<string, GameAction> LedgerActiveContractsAtResume(
            IReadOnlyList<GameAction> effectiveActions, GapTakeoverRecord gap)
        {
            var active = new Dictionary<string, GameAction>(StringComparer.Ordinal);
            if (effectiveActions == null || gap == null)
                return active;
            var ordered = new List<GameAction>();
            for (int i = 0; i < effectiveActions.Count; i++)
            {
                GameAction a = effectiveActions[i];
                if (a != null && !string.IsNullOrEmpty(a.ContractId) && a.UT <= gap.ResumeUT)
                    ordered.Add(a);
            }
            ordered.Sort((x, y) => x.UT.CompareTo(y.UT));
            for (int i = 0; i < ordered.Count; i++)
            {
                GameAction a = ordered[i];
                switch (a.Type)
                {
                    case GameActionType.ContractAccept:
                        active[a.ContractId] = a;
                        break;
                    case GameActionType.ContractComplete:
                    case GameActionType.ContractFail:
                    case GameActionType.ContractCancel:
                        active.Remove(a.ContractId);
                        break;
                }
            }
            var expiredBeforeGap = new List<string>();
            foreach (var kv in active)
            {
                GameAction accept = kv.Value;
                if (!double.IsNaN(accept.DeadlineUT) && accept.DeadlineUT > accept.UT
                    && accept.DeadlineUT <= gap.LastParsekSaveUT)
                    expiredBeforeGap.Add(kv.Key);
            }
            for (int i = 0; i < expiredBeforeGap.Count; i++)
                active.Remove(expiredBeforeGap[i]);
            return active;
        }

        /// <summary>
        /// Pure: the ledger-Active contracts at ResumeUT that stock no longer holds Active. One
        /// that stock filed finished gets the matching outcome row (Completed -> complete,
        /// Failed / DeadlineExpired -> fail, Cancelled -> cancel), every reward and penalty 0;
        /// one in neither stock list gets a cancel row (stock dropped it) unless its contract
        /// type is no longer registered (<paramref name="isTypeRegistered"/>: a removed mod,
        /// today's skip keeps it). One the committed timeline ends after the reinstall (a
        /// complete, fail or cancel row dated after it) is a duplicate whose gap state is kept
        /// now (owner ruling 9): its outcome is filed as above, and the timeline's later
        /// ending changes nothing (the contract module counts a contract's first outcome only).
        /// </summary>
        internal static List<GameAction> SelectContractOutcomes(
            GapTakeoverRecord gap,
            IReadOnlyList<GameAction> effectiveActions,
            IReadOnlyCollection<string> stockCurrentIds,
            IReadOnlyList<FinishedContract> stockFinished,
            Func<string, bool> isTypeRegistered,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null)
                return rows;
            Dictionary<string, GameAction> active = LedgerActiveContractsAtResume(effectiveActions, gap);
            var current = new HashSet<string>(StringComparer.Ordinal);
            if (stockCurrentIds != null)
                foreach (string id in stockCurrentIds)
                    if (!string.IsNullOrEmpty(id))
                        current.Add(id);
            var finished = new Dictionary<string, FinishedState>(StringComparer.Ordinal);
            if (stockFinished != null)
                for (int i = 0; i < stockFinished.Count; i++)
                    if (!string.IsNullOrEmpty(stockFinished[i].Guid))
                        finished[stockFinished[i].Guid] = stockFinished[i].State;

            var endedLater = new HashSet<string>(StringComparer.Ordinal);
            if (effectiveActions != null)
                for (int i = 0; i < effectiveActions.Count; i++)
                {
                    GameAction a = effectiveActions[i];
                    if (IsAfterResume(gap, a) && !string.IsNullOrEmpty(a.ContractId) && IsContractEnding(a.Type))
                        endedLater.Add(a.ContractId);
                }

            var ids = new List<string>(active.Keys);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                GameAction accept = active[id];
                stats.Observed++;
                FinishedState state;
                // Owner ruling 9: the committed timeline ends it later too; the gap's ending is
                // kept now and the timeline's later one changes nothing.
                bool keptNow = !current.Contains(id) && endedLater.Contains(id);
                if (keptNow)
                    stats.Duplicates++;
                if (finished.TryGetValue(id, out state))
                {
                    rows.Add(Stamp(BuildOutcomeRow(accept, state), gap));
                    stats.Filed++;
                    if (keptNow)
                        stats.AddKeptNow(id);
                }
                else if (current.Contains(id))
                {
                    // Still in stock's list (Active): nothing ended in the gap.
                }
                else if (isTypeRegistered != null && !isTypeRegistered(accept.ContractType))
                {
                    stats.Skipped++;
                }
                else
                {
                    rows.Add(Stamp(new GameAction
                    {
                        Type = GameActionType.ContractCancel,
                        ContractId = id,
                        ContractTitle = accept.ContractTitle,
                    }, gap));
                    stats.Filed++;
                    if (keptNow)
                        stats.AddKeptNow(id);
                }
            }
            return rows;
        }

        private static bool IsContractEnding(GameActionType type)
        {
            return type == GameActionType.ContractComplete || type == GameActionType.ContractFail
                || type == GameActionType.ContractCancel;
        }

        /// <summary>
        /// Pure (owner ruling 8): the completion rewards stock paid in the gap for a contract
        /// the committed timeline ends after the last Parsek save (a complete, fail or cancel
        /// row dated after it, inside the gap or after the reinstall). Stock's own amounts
        /// (<see cref="FinishedContract.FundsCompletion"/> and so on) are the gap copy's reward;
        /// the timeline's ending pays (or charges) its own. Only a contract stock holds
        /// Completed, finished after the last Parsek save when stock knows the date. A penalty
        /// stock charged for a gap failure is a cost and stays spent.
        ///
        /// <para>Owner ruling 9: a contract the ledger holds Active at ResumeUT gets the gap's
        /// completion filed there (<see cref="SelectContractOutcomes"/>), so the gap's reward is
        /// the earliest and stays paid, and the timeline's later completion pays nothing (the
        /// contract module's duplicate completion rule). Its reward is not removed. The removal
        /// stays for a contract the timeline ends inside the gap, or accepts after the
        /// reinstall (no gap outcome is filed for either).</para>
        /// </summary>
        internal static List<DuplicateReward> SelectContractDuplicateRewards(
            GapTakeoverRecord gap,
            IReadOnlyList<GameAction> effectiveActions,
            IReadOnlyList<FinishedContract> stockFinished)
        {
            var result = new List<DuplicateReward>();
            if (gap == null || effectiveActions == null || stockFinished == null)
                return result;
            Dictionary<string, GameAction> keptNow = LedgerActiveContractsAtResume(effectiveActions, gap);
            var endedLater = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < effectiveActions.Count; i++)
            {
                GameAction a = effectiveActions[i];
                if (IsLaterCommittedRow(gap, a) && !string.IsNullOrEmpty(a.ContractId) && IsContractEnding(a.Type))
                    endedLater.Add(a.ContractId);
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var sorted = new List<FinishedContract>(stockFinished);
            sorted.Sort((x, y) => string.CompareOrdinal(x.Guid, y.Guid));
            for (int i = 0; i < sorted.Count; i++)
            {
                FinishedContract c = sorted[i];
                if (string.IsNullOrEmpty(c.Guid) || c.State != FinishedState.Completed
                    || !endedLater.Contains(c.Guid) || keptNow.ContainsKey(c.Guid) || !seen.Add(c.Guid))
                    continue;
                if (!double.IsNaN(c.DateFinished) && c.DateFinished > 0.0 && c.DateFinished <= gap.LastParsekSaveUT)
                    continue;
                if (c.FundsCompletion == 0.0 && c.ScienceCompletion == 0.0 && c.ReputationCompletion == 0.0)
                    continue;
                result.Add(new DuplicateReward
                {
                    Category = GapTakeoverRecord.Contracts,
                    Identity = c.Guid,
                    Funds = c.FundsCompletion,
                    Science = c.ScienceCompletion,
                    Reputation = c.ReputationCompletion,
                });
            }
            return result;
        }

        /// <summary>
        /// Pure (owner ruling 8, todo GAP-DUP-CONTRACT-ADVANCE): the advance and the parameter
        /// rewards stock paid in the gap for a contract whose accept or parameter a committed
        /// row dated after the last Parsek save also pays.
        /// <list type="bullet">
        /// <item>Advance: stock accepted the contract in the gap (its <c>DateAccepted</c> is after
        /// the last Parsek save, or unknown) and a later committed
        /// <see cref="GameActionType.ContractAccept"/> row of it pays an advance. Stock's own
        /// <c>FundsAdvance</c> is removed (what stock paid).</item>
        /// <item>Parameter: stock holds the parameter Complete and a later committed
        /// <see cref="GameActionType.ContractParameterComplete"/> row of it pays a reward. Stock
        /// zeroes a parameter's rewards when it pays them, so the committed row's amounts are
        /// removed (the same contract parameter's reward). Not when the takeover files the
        /// contract's gap outcome at ResumeUT (owner ruling 9: the ledger holds it Active there
        /// and stock no longer holds it current) and the row is dated after ResumeUT: the walk
        /// counts no parameter after the contract's first outcome, so that row pays
        /// nothing. Nor when an effective row at or before the last Parsek save already
        /// credits the parameter (stock paid it before the gap), or any outcome row of the
        /// contract is dated before the committed row (the walk does not pay it).</item>
        /// </list>
        /// </summary>
        internal static List<DuplicateReward> SelectContractAcceptDuplicateRewards(
            GapTakeoverRecord gap,
            IReadOnlyList<GameAction> effectiveActions,
            IReadOnlyList<AcceptedContract> stockAccepted,
            IReadOnlyCollection<string> stockCurrentIds)
        {
            var result = new List<DuplicateReward>();
            if (gap == null || effectiveActions == null || stockAccepted == null)
                return result;
            ContractRowFacts facts = CollectContractRowFacts(gap, effectiveActions);
            if (facts.LaterAccepts.Count == 0 && facts.LaterParameters.Count == 0)
                return result;
            HashSet<string> outcomeAtResume = ContractsWithOutcomeAtResume(gap, effectiveActions, stockCurrentIds);

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var sorted = new List<AcceptedContract>(stockAccepted);
            sorted.Sort((x, y) => string.CompareOrdinal(x.Guid, y.Guid));
            for (int i = 0; i < sorted.Count; i++)
            {
                AcceptedContract c = sorted[i];
                if (string.IsNullOrEmpty(c.Guid) || !seen.Add(c.Guid))
                    continue;
                AddAdvanceRemoval(gap, c, facts, result);
                AddParameterRemovals(gap, c, facts, outcomeAtResume.Contains(c.Guid), result);
            }
            return result;
        }

        /// <summary>What the effective ledger says about contract rows, for the gap accept removal.</summary>
        private sealed class ContractRowFacts
        {
            /// <summary>Contracts a later committed accept row with a nonzero advance names.</summary>
            public readonly HashSet<string> LaterAccepts = new HashSet<string>(StringComparer.Ordinal);
            /// <summary>The earliest later committed rewarded parameter row per (contract, parameter).</summary>
            public readonly Dictionary<string, GameAction> LaterParameters =
                new Dictionary<string, GameAction>(StringComparer.Ordinal);
            /// <summary>(contract, parameter) a row at or before the last Parsek save credits.</summary>
            public readonly HashSet<string> CreditedBefore = new HashSet<string>(StringComparer.Ordinal);
            /// <summary>The earliest outcome (complete, fail, cancel) row's UT per contract.</summary>
            public readonly Dictionary<string, double> FirstOutcomeUT =
                new Dictionary<string, double>(StringComparer.Ordinal);
        }

        private static ContractRowFacts CollectContractRowFacts(
            GapTakeoverRecord gap, IReadOnlyList<GameAction> effectiveActions)
        {
            var facts = new ContractRowFacts();
            for (int i = 0; i < effectiveActions.Count; i++)
            {
                GameAction a = effectiveActions[i];
                if (a == null || string.IsNullOrEmpty(a.ContractId))
                    continue;
                if (a.Type == GameActionType.ContractComplete || a.Type == GameActionType.ContractFail
                    || a.Type == GameActionType.ContractCancel)
                {
                    double ut;
                    if (!facts.FirstOutcomeUT.TryGetValue(a.ContractId, out ut) || a.UT < ut)
                        facts.FirstOutcomeUT[a.ContractId] = a.UT;
                }
                else if (a.Type == GameActionType.ContractParameterComplete
                    && !string.IsNullOrEmpty(a.ContractParameterId))
                {
                    NoteParameterRow(gap, a, facts);
                }
                else if (a.Type == GameActionType.ContractAccept && a.AdvanceFunds != 0f
                    && IsLaterCommittedRow(gap, a))
                {
                    facts.LaterAccepts.Add(a.ContractId);
                }
            }
            return facts;
        }

        private static void NoteParameterRow(GapTakeoverRecord gap, GameAction a, ContractRowFacts facts)
        {
            string key = ParameterKey(a.ContractId, a.ContractParameterId);
            if (a.UT <= gap.LastParsekSaveUT)
            {
                facts.CreditedBefore.Add(key);
                return;
            }
            if (!IsLaterCommittedRow(gap, a)
                || (a.FundsReward == 0f && a.ScienceReward == 0f && a.RepReward == 0f))
                return;
            GameAction earlier;
            if (!facts.LaterParameters.TryGetValue(key, out earlier) || a.UT < earlier.UT)
                facts.LaterParameters[key] = a;
        }

        /// <summary>
        /// Contracts the ledger holds Active at ResumeUT that stock no longer holds current:
        /// the takeover files their gap outcome at ResumeUT (owner ruling 9).
        /// </summary>
        private static HashSet<string> ContractsWithOutcomeAtResume(
            GapTakeoverRecord gap, IReadOnlyList<GameAction> effectiveActions,
            IReadOnlyCollection<string> stockCurrentIds)
        {
            var current = new HashSet<string>(StringComparer.Ordinal);
            if (stockCurrentIds != null)
                foreach (string id in stockCurrentIds)
                    if (!string.IsNullOrEmpty(id))
                        current.Add(id);
            var outcomeAtResume = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in LedgerActiveContractsAtResume(effectiveActions, gap).Keys)
                if (!current.Contains(id))
                    outcomeAtResume.Add(id);
            return outcomeAtResume;
        }

        private static void AddAdvanceRemoval(
            GapTakeoverRecord gap, AcceptedContract c, ContractRowFacts facts, List<DuplicateReward> into)
        {
            bool acceptedInGap = double.IsNaN(c.DateAccepted) || c.DateAccepted <= 0.0
                || c.DateAccepted > gap.LastParsekSaveUT;
            if (!acceptedInGap || !facts.LaterAccepts.Contains(c.Guid) || c.FundsAdvance == 0.0
                || double.IsNaN(c.FundsAdvance) || double.IsInfinity(c.FundsAdvance))
                return;
            into.Add(new DuplicateReward
            {
                Category = GapTakeoverRecord.Contracts,
                Identity = c.Guid + "/advance",
                Funds = c.FundsAdvance,
            });
        }

        private static void AddParameterRemovals(
            GapTakeoverRecord gap, AcceptedContract c, ContractRowFacts facts, bool outcomeAtResume,
            List<DuplicateReward> into)
        {
            if (c.CompletedParameterIds == null)
                return;
            var paramIds = new List<string>(c.CompletedParameterIds);
            paramIds.Sort(StringComparer.Ordinal);
            var seenParams = new HashSet<string>(StringComparer.Ordinal);
            double outcomeUT;
            bool hasOutcome = facts.FirstOutcomeUT.TryGetValue(c.Guid, out outcomeUT);
            for (int p = 0; p < paramIds.Count; p++)
            {
                string pid = paramIds[p];
                if (string.IsNullOrEmpty(pid) || !seenParams.Add(pid))
                    continue;
                string key = ParameterKey(c.Guid, pid);
                GameAction row;
                if (!facts.LaterParameters.TryGetValue(key, out row) || facts.CreditedBefore.Contains(key))
                    continue;
                // The walk pays no parameter row after the contract's first outcome: the one
                // the takeover files at ResumeUT (ruling 9) or any outcome row before it.
                if ((outcomeAtResume && row.UT > gap.ResumeUT) || (hasOutcome && row.UT > outcomeUT))
                    continue;
                into.Add(new DuplicateReward
                {
                    Category = GapTakeoverRecord.Contracts,
                    Identity = c.Guid + "/" + pid,
                    Funds = row.FundsReward,
                    Science = row.ScienceReward,
                    Reputation = row.RepReward,
                });
            }
        }

        private static string ParameterKey(string contractId, string parameterId)
        {
            return contractId + "\n" + parameterId;
        }

        private static GameAction BuildOutcomeRow(GameAction accept, FinishedState state)
        {
            var row = new GameAction { ContractId = accept.ContractId, ContractTitle = accept.ContractTitle };
            switch (state)
            {
                case FinishedState.Completed: row.Type = GameActionType.ContractComplete; break;
                case FinishedState.Cancelled: row.Type = GameActionType.ContractCancel; break;
                default: row.Type = GameActionType.ContractFail; break;
            }
            return row;
        }

        /// <summary>
        /// Pure: Q2 duplicates among the contracts stock holds Active at the reinstall: a
        /// contract a ledger row dated inside the gap names (the adoption files nothing for it).
        /// </summary>
        internal static int CountContractDuplicates(
            GapTakeoverRecord gap, IReadOnlyList<GameAction> ledgerActions, IReadOnlyCollection<string> stockActiveIds)
        {
            if (gap == null || ledgerActions == null || stockActiveIds == null || stockActiveIds.Count == 0)
                return 0;
            var live = new HashSet<string>(stockActiveIds, StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ledgerActions.Count; i++)
            {
                GameAction a = ledgerActions[i];
                if (IsLaterCommittedRow(gap, a) && a.ContractId != null && live.Contains(a.ContractId))
                    seen.Add(a.ContractId);
            }
            return seen.Count;
        }

        // ================================================================
        // Tech
        // ================================================================

        /// <summary>
        /// Pure: one <see cref="GameActionType.ScienceSpending"/> row, cost 0, per node stock
        /// holds researched that the ledger's target set at ResumeUT lacks (the tech patch's
        /// target plus every effective research row at or before ResumeUT, walked or not). A node a committed
        /// row dated after the last Parsek save researches is a duplicate (owner ruling 8); one
        /// an effective row researches after the reinstall is kept researched now (owner ruling
        /// 9): its row is filed, and the timeline's later research is a purchase the walk
        /// already owns (<see cref="PurchaseStateRule"/>, the takeover row is captured after
        /// it), so it charges nothing.
        /// </summary>
        internal static List<GameAction> SelectTech(
            GapTakeoverRecord gap,
            IReadOnlyCollection<string> stockResearched,
            IReadOnlyCollection<string> ledgerTargetAtResume,
            IReadOnlyList<GameAction> ledgerActions,
            out SelectStats stats,
            IReadOnlyList<GameAction> effectiveActions = null)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null || stockResearched == null)
                return rows;
            var target = ledgerTargetAtResume != null
                ? new HashSet<string>(ledgerTargetAtResume, StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            // Every effective research row at or before ResumeUT is the ledger's, whether or not
            // a walk has marked it affordable: the takeover runs at the top of the walk, so on a
            // cold load no row has been walked yet and the patch's target set (which skips a row
            // not marked affordable) lacks every node the ledger researched.
            if (effectiveActions != null)
                for (int i = 0; i < effectiveActions.Count; i++)
                {
                    GameAction a = effectiveActions[i];
                    if (a != null && a.Type == GameActionType.ScienceSpending
                        && !string.IsNullOrEmpty(a.NodeId) && a.UT <= gap.ResumeUT)
                        target.Add(a.NodeId);
                }
            var gapNamed = new HashSet<string>(StringComparer.Ordinal);
            if (ledgerActions != null)
                for (int i = 0; i < ledgerActions.Count; i++)
                {
                    GameAction a = ledgerActions[i];
                    if (IsLaterCommittedRow(gap, a) && a.Type == GameActionType.ScienceSpending
                        && !string.IsNullOrEmpty(a.NodeId))
                        gapNamed.Add(a.NodeId);
                }
            var ids = new List<string>(stockResearched);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                if (string.IsNullOrEmpty(id))
                    continue;
                stats.Observed++;
                if (gapNamed.Contains(id))
                    stats.Duplicates++;
                if (target.Contains(id))
                    continue;
                rows.Add(Stamp(new GameAction { Type = GameActionType.ScienceSpending, NodeId = id, Cost = 0f }, gap));
                stats.Filed++;
                if (HasRowAfterResume(gap, effectiveActions, a => a.Type == GameActionType.ScienceSpending
                        && string.Equals(a.NodeId, id, StringComparison.Ordinal)))
                    stats.AddKeptNow(id);
            }
            return rows;
        }

        // ================================================================
        // Facilities
        // ================================================================

        /// <summary>
        /// Pure: the ledger level (1..3) of a facility at ResumeUT: its latest upgrade row at or
        /// before it, else <paramref name="defaultLevel"/> (its install level, else 1).
        /// </summary>
        internal static int LedgerFacilityLevelAtResume(
            string facilityId, GapTakeoverRecord gap, IReadOnlyList<GameAction> effectiveActions,
            Func<string, int> defaultLevel)
        {
            double bestUT = double.NegativeInfinity;
            int level = -1;
            if (effectiveActions != null && gap != null)
                for (int i = 0; i < effectiveActions.Count; i++)
                {
                    GameAction a = effectiveActions[i];
                    if (a == null || a.Type != GameActionType.FacilityUpgrade
                        || !string.Equals(a.FacilityId, facilityId, StringComparison.Ordinal)
                        || a.UT > gap.ResumeUT || a.UT < bestUT)
                        continue;
                    bestUT = a.UT;
                    level = a.ToLevel;
                }
            if (level >= 1)
                return level;
            return defaultLevel != null ? defaultLevel(facilityId) : 1;
        }

        /// <summary>
        /// Pure: one <see cref="GameActionType.FacilityUpgrade"/> row, cost 0, per facility
        /// stock holds above the ledger's level at ResumeUT (<paramref name="stockLedgerLevels"/>
        /// in ledger levels 1..3). A facility stock holds below it is reported in
        /// <paramref name="belowWalk"/> (stock has no downgrade to take over). One an effective
        /// row also upgrades after the reinstall is kept at the gap's level now (owner ruling 9):
        /// its row is filed, and the timeline's later upgrade to that level or below is a
        /// purchase the walk already owns (<see cref="PurchaseStateRule"/>), so it charges
        /// nothing and changes no level.
        /// </summary>
        internal static List<GameAction> SelectFacilities(
            GapTakeoverRecord gap,
            IReadOnlyDictionary<string, int> stockLedgerLevels,
            IReadOnlyList<GameAction> effectiveActions,
            IReadOnlyList<GameAction> ledgerActions,
            Func<string, int> defaultLevel,
            List<string> belowWalk,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null || stockLedgerLevels == null)
                return rows;
            var ids = new List<string>(stockLedgerLevels.Keys);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                if (string.IsNullOrEmpty(id))
                    continue;
                stats.Observed++;
                int live = stockLedgerLevels[id];
                int walk = LedgerFacilityLevelAtResume(id, gap, effectiveActions, defaultLevel);
                if (HasGapRow(gap, ledgerActions, a => a.Type == GameActionType.FacilityUpgrade
                        && string.Equals(a.FacilityId, id, StringComparison.Ordinal)))
                    stats.Duplicates++;
                if (live > walk)
                {
                    rows.Add(Stamp(new GameAction
                    {
                        Type = GameActionType.FacilityUpgrade,
                        FacilityId = id,
                        ToLevel = live,
                        FacilityCost = 0f,
                    }, gap));
                    stats.Filed++;
                    if (HasRowAfterResume(gap, effectiveActions,
                            a => a.Type == GameActionType.FacilityUpgrade
                                && string.Equals(a.FacilityId, id, StringComparison.Ordinal)
                                && a.ToLevel > walk && a.ToLevel <= live))
                        stats.AddKeptNow(id);
                }
                else if (live < walk)
                {
                    stats.Skipped++;
                    belowWalk?.Add(string.Format(IC, "{0} live={1} ledger={2}", id, live, walk));
                }
            }
            return rows;
        }

        /// <summary>
        /// Pure: <paramref name="lastRowsAtResume"/> (per building, the ledger's last destruction
        /// or repair row at or before ResumeUT, <c>FacilityStatePatcher.LastBuildingRows</c>) less
        /// the buildings whose last one is dated after the last Parsek save. A
        /// committed row inside the gap is left out: the timeline's version counts there (owner
        /// ruling 8) and the building patch applies it.
        /// </summary>
        internal static Dictionary<string, GameAction> LedgerBuildingRowsAtResume(
            GapTakeoverRecord gap, IReadOnlyDictionary<string, GameAction> lastRowsAtResume)
        {
            var result = new Dictionary<string, GameAction>(StringComparer.Ordinal);
            if (gap == null || lastRowsAtResume == null)
                return result;
            foreach (var kvp in lastRowsAtResume)
                if (!IsLaterCommittedRow(gap, kvp.Value))
                    result[kvp.Key] = kvp.Value;
            return result;
        }

        /// <summary>
        /// Pure: one row per building whose stock state (<paramref name="stockDestroyed"/>)
        /// contradicts its last ledger row (<paramref name="ledgerRows"/>,
        /// <see cref="LedgerBuildingRowsAtResume"/>): a <see cref="GameActionType.FacilityRepair"/>
        /// at cost 0 for one repaired in the gap (its price is in the funds pool's gap change),
        /// a <see cref="GameActionType.FacilityDestruction"/> for one destroyed in it. Without
        /// the row the building patch would knock the first down again and repair the second
        /// for free. A building with no ledger row is never patched and needs none. Adds to
        /// <paramref name="stats"/>.
        /// </summary>
        internal static List<GameAction> SelectBuildings(
            GapTakeoverRecord gap,
            IReadOnlyDictionary<string, bool> stockDestroyed,
            IReadOnlyDictionary<string, GameAction> ledgerRows,
            IReadOnlyList<GameAction> effectiveActions,
            ref SelectStats stats)
        {
            var rows = new List<GameAction>();
            if (gap == null || stockDestroyed == null || ledgerRows == null)
                return rows;
            var ids = new List<string>(ledgerRows.Keys);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                bool destroyed;
                if (!stockDestroyed.TryGetValue(id, out destroyed))
                {
                    // Stock no longer has the building (another facility level's model): the
                    // patch finds none either.
                    stats.Skipped++;
                    continue;
                }
                stats.Observed++;
                if (destroyed == (ledgerRows[id].Type == GameActionType.FacilityDestruction))
                    continue;
                GameActionType type = destroyed
                    ? GameActionType.FacilityDestruction : GameActionType.FacilityRepair;
                rows.Add(Stamp(new GameAction { Type = type, FacilityId = id, FacilityCost = 0f }, gap));
                stats.Filed++;
                if (HasRowAfterResume(gap, effectiveActions,
                        a => a.Type == type && string.Equals(a.FacilityId, id, StringComparison.Ordinal)))
                {
                    stats.Duplicates++;
                    stats.AddKeptNow(id);
                }
            }
            return rows;
        }

        private static bool HasGapRow(GapTakeoverRecord gap, IReadOnlyList<GameAction> ledgerActions,
            Func<GameAction, bool> match)
        {
            if (ledgerActions == null)
                return false;
            for (int i = 0; i < ledgerActions.Count; i++)
                if (IsLaterCommittedRow(gap, ledgerActions[i]) && match(ledgerActions[i]))
                    return true;
            return false;
        }

        // ================================================================
        // Milestones
        // ================================================================

        /// <summary>
        /// Pure: one <see cref="GameActionType.MilestoneAchievement"/> row, rewards 0, per
        /// one-shot progress node complete in stock that neither the save's progress seed nor
        /// any ledger row or captured event knows (<paramref name="captureNowOneShots"/> are the
        /// one-shots of <c>PreLedgerProgressSeed.Capture</c> over the live tree now, which already
        /// leaves out every node a row or event names; <paramref name="seededOneShots"/> those
        /// of the save's captured seed). A complete node (<paramref name="liveCompleteIds"/>) a
        /// row dated inside the gap names is a Q2 duplicate.
        /// </summary>
        internal static List<GameAction> SelectMilestones(
            GapTakeoverRecord gap,
            IEnumerable<string> captureNowOneShots,
            IEnumerable<string> seededOneShots,
            IEnumerable<string> liveCompleteIds,
            IReadOnlyList<GameAction> ledgerActions,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null || captureNowOneShots == null)
                return rows;
            var ids = new List<string>(captureNowOneShots);
            ids.Sort(StringComparer.Ordinal);
            var seeded = seededOneShots != null
                ? new HashSet<string>(seededOneShots, StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                if (string.IsNullOrEmpty(ids[i]))
                    continue;
                stats.Observed++;
                if (seeded.Contains(ids[i]))
                    continue;
                rows.Add(Stamp(new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = ids[i] }, gap));
                stats.Filed++;
            }
            if (liveCompleteIds != null && ledgerActions != null)
            {
                var complete = new HashSet<string>(StringComparer.Ordinal);
                foreach (string id in liveCompleteIds)
                    if (!string.IsNullOrEmpty(id))
                        complete.Add(id);
                var dup = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < ledgerActions.Count; i++)
                {
                    GameAction a = ledgerActions[i];
                    if (IsLaterCommittedRow(gap, a) && a.Type == GameActionType.MilestoneAchievement
                        && a.MilestoneId != null && complete.Contains(a.MilestoneId))
                        dup.Add(a.MilestoneId);
                }
                stats.Duplicates = dup.Count;
            }
            return rows;
        }

        // ================================================================
        // Subject science
        // ================================================================

        /// <summary>
        /// Pure: one <see cref="GameActionType.ScienceEarning"/> row per subject whose live
        /// science exceeds what the save's subject seed and every ledger row and pending capture
        /// already hold for it by more than <see cref="PreLedgerSubjectSeed.MinSeedScience"/>
        /// (<paramref name="captureNow"/> is <see cref="PreLedgerSubjectSeed.Capture"/> now). It
        /// carries that amount: the pool reference steps it as stock-applied, so the science
        /// pool is not paid twice (the pool change shrinks by the same amount).
        /// </summary>
        internal static List<GameAction> SelectSubjects(
            GapTakeoverRecord gap,
            PreLedgerSubjectSeed captureNow,
            PreLedgerSubjectSeed existingSeed,
            IReadOnlyList<GameAction> ledgerActions,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null || captureNow == null)
                return rows;
            var ids = new List<string>(captureNow.Subjects.Keys);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                stats.Observed++;
                PreLedgerSubjectSeed.Entry now = captureNow.Subjects[id];
                double seeded = 0.0;
                PreLedgerSubjectSeed.Entry old;
                if (existingSeed != null && existingSeed.Subjects.TryGetValue(id, out old))
                    seeded = old.Science;
                double gain = now.Science - seeded;
                if (HasGapRow(gap, ledgerActions, a => a.Type == GameActionType.ScienceEarning
                        && string.Equals(a.SubjectId, id, StringComparison.Ordinal)))
                    stats.Duplicates++;
                if (gain < PreLedgerSubjectSeed.MinSeedScience)
                    continue;
                rows.Add(Stamp(new GameAction
                {
                    Type = GameActionType.ScienceEarning,
                    SubjectId = id,
                    ScienceAwarded = (float)gain,
                    SubjectMaxValue = (float)now.Cap,
                    ScienceGainMultiplier = 1f,
                }, gap));
                stats.Filed++;
            }
            return rows;
        }

        // ================================================================
        // Strategies
        // ================================================================

        /// <summary>One stock strategy at the reinstall.</summary>
        internal struct LiveStrategy
        {
            public string Id;
            public bool IsActive;
            public float Factor;
            public StrategyResource Source;
            public StrategyResource Target;
        }

        /// <summary>
        /// Pure: the strategies the ledger manages (any row of any state names them) whose state
        /// at ResumeUT (the latest activate / deactivate row at or before it) differs from stock's:
        /// stock-active -> an activate row with stock's commitment and no setup cost;
        /// ledger-active, stock-inactive -> a deactivate row. Unmanaged strategies stay stock's.
        /// A change an effective row also makes after the reinstall is kept now (owner ruling
        /// 9): its row is filed, and the timeline's later activation charges nothing and keeps
        /// the takeover's (<see cref="StrategiesModule.MarkTakeoverRepeats"/>); its later
        /// deactivation finds the strategy already inactive.
        /// </summary>
        internal static List<GameAction> SelectStrategies(
            GapTakeoverRecord gap,
            IReadOnlyList<LiveStrategy> stock,
            IReadOnlyList<GameAction> effectiveActions,
            IReadOnlyList<GameAction> ledgerActions,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null || stock == null)
                return rows;
            var managed = new HashSet<string>(StringComparer.Ordinal);
            if (ledgerActions != null)
                for (int i = 0; i < ledgerActions.Count; i++)
                {
                    GameAction a = ledgerActions[i];
                    if (a != null && !string.IsNullOrEmpty(a.StrategyId)
                        && (a.Type == GameActionType.StrategyActivate || a.Type == GameActionType.StrategyDeactivate))
                        managed.Add(a.StrategyId);
                }
            var latestUT = new Dictionary<string, double>(StringComparer.Ordinal);
            var activeAtResume = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (effectiveActions != null)
                for (int i = 0; i < effectiveActions.Count; i++)
                {
                    GameAction a = effectiveActions[i];
                    if (a == null || string.IsNullOrEmpty(a.StrategyId) || a.UT > gap.ResumeUT)
                        continue;
                    if (a.Type != GameActionType.StrategyActivate && a.Type != GameActionType.StrategyDeactivate)
                        continue;
                    double prev;
                    if (latestUT.TryGetValue(a.StrategyId, out prev) && prev > a.UT)
                        continue;
                    latestUT[a.StrategyId] = a.UT;
                    activeAtResume[a.StrategyId] = a.Type == GameActionType.StrategyActivate;
                }
            var sorted = new List<LiveStrategy>(stock);
            sorted.Sort((x, y) => string.CompareOrdinal(x.Id, y.Id));
            for (int i = 0; i < sorted.Count; i++)
            {
                LiveStrategy s = sorted[i];
                if (string.IsNullOrEmpty(s.Id))
                    continue;
                stats.Observed++;
                if (!managed.Contains(s.Id))
                    continue;
                if (HasGapRow(gap, ledgerActions, a => string.Equals(a.StrategyId, s.Id, StringComparison.Ordinal)
                        && (a.Type == GameActionType.StrategyActivate || a.Type == GameActionType.StrategyDeactivate)))
                    stats.Duplicates++;
                bool ledgerOn;
                activeAtResume.TryGetValue(s.Id, out ledgerOn);
                GameActionType repeat = s.IsActive ? GameActionType.StrategyActivate : GameActionType.StrategyDeactivate;
                if (s.IsActive != ledgerOn && HasRowAfterResume(gap, effectiveActions,
                        a => a.Type == repeat && string.Equals(a.StrategyId, s.Id, StringComparison.Ordinal)))
                    stats.AddKeptNow(s.Id);
                if (s.IsActive && !ledgerOn)
                {
                    rows.Add(Stamp(new GameAction
                    {
                        Type = GameActionType.StrategyActivate,
                        StrategyId = s.Id,
                        SourceResource = s.Source,
                        TargetResource = s.Target,
                        Commitment = s.Factor,
                    }, gap));
                    stats.Filed++;
                }
                else if (!s.IsActive && ledgerOn)
                {
                    rows.Add(Stamp(new GameAction { Type = GameActionType.StrategyDeactivate, StrategyId = s.Id }, gap));
                    stats.Filed++;
                }
            }
            return rows;
        }

        // ================================================================
        // Kerbals
        // ================================================================

        /// <summary>One Crew-type kerbal of stock's roster at the reinstall.</summary>
        internal struct LiveKerbal
        {
            public string Name;
            public string Trait;
            public string Gender;
            public int Level;
            public float Courage;
            public float Stupidity;
            public bool Veteran;
            public bool Badass;
            public bool AvailableOrAssigned;
            /// <summary>Stock holds him Dead or Missing.</summary>
            public bool DeadOrMissing;
        }

        /// <summary>
        /// Pure: one <see cref="GameActionType.KerbalHire"/> row, hire cost 0, carrying his
        /// stats, per Available or Assigned crew kerbal that no ledger row of any state, no
        /// baseline taken before the gap and no other known name holds (hired in the gap). A
        /// kerbal a row dated inside the gap names is a Q2 duplicate.
        /// </summary>
        internal static List<GameAction> SelectKerbals(
            GapTakeoverRecord gap,
            IReadOnlyList<LiveKerbal> roster,
            IReadOnlyList<GameAction> ledgerActions,
            IEnumerable<string> otherKnownNames,
            out SelectStats stats)
        {
            stats = default(SelectStats);
            var rows = new List<GameAction>();
            if (gap == null || roster == null)
                return rows;
            var known = new HashSet<string>(StringComparer.Ordinal);
            var gapNamed = new HashSet<string>(StringComparer.Ordinal);
            if (ledgerActions != null)
                for (int i = 0; i < ledgerActions.Count; i++)
                {
                    GameAction a = ledgerActions[i];
                    if (a == null)
                        continue;
                    if (!string.IsNullOrEmpty(a.KerbalName))
                    {
                        known.Add(a.KerbalName);
                        if (IsLaterCommittedRow(gap, a))
                            gapNamed.Add(a.KerbalName);
                    }
                    if (!string.IsNullOrEmpty(a.ReplacesKerbal))
                        known.Add(a.ReplacesKerbal);
                }
            if (otherKnownNames != null)
                foreach (string n in otherKnownNames)
                    if (!string.IsNullOrEmpty(n))
                        known.Add(n);
            var sorted = new List<LiveKerbal>(roster);
            sorted.Sort((x, y) => string.CompareOrdinal(x.Name, y.Name));
            for (int i = 0; i < sorted.Count; i++)
            {
                LiveKerbal k = sorted[i];
                if (string.IsNullOrEmpty(k.Name) || !k.AvailableOrAssigned)
                    continue;
                stats.Observed++;
                if (gapNamed.Contains(k.Name))
                    stats.Duplicates++;
                if (known.Contains(k.Name))
                    continue;
                rows.Add(Stamp(new GameAction
                {
                    Type = GameActionType.KerbalHire,
                    KerbalName = k.Name,
                    KerbalRole = k.Trait,
                    HireCost = 0f,
                    KerbalGender = string.IsNullOrEmpty(k.Gender) ? "Male" : k.Gender,
                    KerbalLevel = k.Level,
                    Courage = k.Courage,
                    Stupidity = k.Stupidity,
                    KerbalVeteran = k.Veteran,
                    KerbalBadass = k.Badass,
                }, gap));
                stats.Filed++;
            }
            return rows;
        }

        // ================================================================
        // Duplicates (owner ruling 8): the timeline's version counts
        // ================================================================

        /// <summary>
        /// Pure: the reward stock paid in the gap for each one-shot milestone the committed
        /// timeline first credits after the last Parsek save: complete in stock now
        /// (<paramref name="liveCompleteIds"/>), not in the save's progress seed, no effective
        /// row crediting it at or before the last Parsek save, and an effective
        /// <see cref="GameActionType.MilestoneAchievement"/> row dated after it (the earliest
        /// one pays, so its credited amounts are the duplicate).
        /// </summary>
        internal static List<DuplicateReward> SelectMilestoneDuplicateRewards(
            GapTakeoverRecord gap,
            IReadOnlyList<GameAction> effectiveActions,
            IEnumerable<string> liveCompleteIds,
            IEnumerable<string> seededOneShots)
        {
            var result = new List<DuplicateReward>();
            if (gap == null || effectiveActions == null || liveCompleteIds == null)
                return result;
            var complete = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in liveCompleteIds)
                if (!string.IsNullOrEmpty(id))
                    complete.Add(id);
            var seeded = seededOneShots != null
                ? new HashSet<string>(seededOneShots, StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            var before = new HashSet<string>(StringComparer.Ordinal);
            var earliestLater = new Dictionary<string, GameAction>(StringComparer.Ordinal);
            for (int i = 0; i < effectiveActions.Count; i++)
            {
                GameAction a = effectiveActions[i];
                if (a == null || a.Type != GameActionType.MilestoneAchievement || string.IsNullOrEmpty(a.MilestoneId))
                    continue;
                if (a.UT <= gap.LastParsekSaveUT)
                {
                    before.Add(a.MilestoneId);
                    continue;
                }
                if (!IsLaterCommittedRow(gap, a))
                    continue;
                GameAction prev;
                if (!earliestLater.TryGetValue(a.MilestoneId, out prev) || a.UT < prev.UT)
                    earliestLater[a.MilestoneId] = a;
            }
            var ids = new List<string>(earliestLater.Keys);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                if (!complete.Contains(id) || seeded.Contains(id) || before.Contains(id))
                    continue;
                GameAction row = earliestLater[id];
                double f = row.CreditedMilestoneFunds, sc = row.CreditedMilestoneScience, r = row.CreditedMilestoneRep;
                if (f == 0.0 && sc == 0.0 && r == 0.0)
                    continue;
                result.Add(new DuplicateReward
                {
                    Category = GapTakeoverRecord.Milestones, Identity = id, Funds = f, Science = sc, Reputation = r,
                });
            }
            return result;
        }

        /// <summary>
        /// Pure: the science stock credited in the gap to each subject that committed rows
        /// dated after the last Parsek save also credit: the smaller of the gap's gain
        /// (<paramref name="captureBeforeGap"/>, the live subjects less every row at or before
        /// the last Parsek save, less the save's subject seed) and those rows' science. The rest
        /// of the gap's gain is the subject takeover row (<see cref="SelectSubjects"/>).
        /// </summary>
        internal static List<DuplicateReward> SelectSubjectDuplicateRewards(
            GapTakeoverRecord gap,
            PreLedgerSubjectSeed captureBeforeGap,
            PreLedgerSubjectSeed existingSeed,
            IReadOnlyList<GameAction> effectiveActions)
        {
            var result = new List<DuplicateReward>();
            if (gap == null || captureBeforeGap == null || effectiveActions == null)
                return result;
            var later = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < effectiveActions.Count; i++)
            {
                GameAction a = effectiveActions[i];
                if (!IsLaterCommittedRow(gap, a) || a.Type != GameActionType.ScienceEarning
                    || string.IsNullOrEmpty(a.SubjectId) || !(a.ScienceAwarded > 0f))
                    continue;
                double sum;
                later.TryGetValue(a.SubjectId, out sum);
                later[a.SubjectId] = sum + a.ScienceAwarded;
            }
            var ids = new List<string>(later.Keys);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                PreLedgerSubjectSeed.Entry now;
                if (!captureBeforeGap.Subjects.TryGetValue(id, out now))
                    continue;
                double seeded = 0.0;
                PreLedgerSubjectSeed.Entry old;
                if (existingSeed != null && existingSeed.Subjects.TryGetValue(id, out old))
                    seeded = old.Science;
                double gain = now.Science - seeded;
                double dup = Math.Min(gain, later[id]);
                if (dup < PreLedgerSubjectSeed.MinSeedScience)
                    continue;
                result.Add(new DuplicateReward { Category = GapTakeoverRecord.Subjects, Identity = id, Science = dup });
            }
            return result;
        }

        /// <summary>
        /// Pure: the adjustment rows that remove the gap copies' rewards at the reinstall, one
        /// <see cref="GameActionType.StockPoolAdjustment"/> per pool, negative, stamped with the
        /// takeover. Written Parsek-authored, the stock pool reference never steps them as a
        /// stock payment: they reach the pool through the write. The nominal reputation sum goes
        /// through <paramref name="reputationCurve"/> (nominal to what stock applied; null:
        /// nominal), the caller's reading of stock's curve at the live reputation.
        /// </summary>
        internal static List<GameAction> BuildDuplicateRemovalRows(
            GapTakeoverRecord gap, IReadOnlyList<DuplicateReward> rewards, Func<double, double> reputationCurve)
        {
            var rows = new List<GameAction>();
            if (gap == null || rewards == null || rewards.Count == 0)
                return rows;
            double funds = 0.0, science = 0.0, rep = 0.0;
            for (int i = 0; i < rewards.Count; i++)
            {
                funds += rewards[i].Funds;
                science += rewards[i].Science;
                rep += rewards[i].Reputation;
            }
            if (rep != 0.0 && reputationCurve != null)
                rep = reputationCurve(rep);
            AddRemoval(rows, gap, StockPool.Funds, funds);
            AddRemoval(rows, gap, StockPool.Science, science);
            AddRemoval(rows, gap, StockPool.Reputation, rep);
            return rows;
        }

        private static void AddRemoval(List<GameAction> rows, GapTakeoverRecord gap, StockPool pool, double amount)
        {
            if (Math.Abs(amount) < 1e-6 || double.IsNaN(amount) || double.IsInfinity(amount))
                return;
            rows.Add(Stamp(new GameAction
            {
                Type = GameActionType.StockPoolAdjustment,
                AdjustmentPool = pool,
                AdjustmentAmount = -amount,
            }, gap));
        }

        /// <summary>Formats the duplicate rewards of one category for its log line (bounded by the caller).</summary>
        internal static string FormatDuplicateReward(DuplicateReward r)
        {
            var parts = new List<string>(3);
            if (r.Funds != 0.0) parts.Add("funds=" + r.Funds.ToString("R", IC));
            if (r.Science != 0.0) parts.Add("science=" + r.Science.ToString("R", IC));
            if (r.Reputation != 0.0) parts.Add("rep=" + r.Reputation.ToString("R", IC));
            return (r.Identity ?? "(none)") + "(" + string.Join(" ", parts.ToArray()) + ")";
        }

        /// <summary>
        /// Pure (owner ruling 8): the crew kerbals stock holds Dead or Missing at the reinstall
        /// that a committed flight dated after the last Parsek save uses (an effective
        /// <see cref="GameActionType.KerbalAssignment"/> row of a recording, dated after it):
        /// he died in the gap, so he stays dead from the gap on and that flight only replays
        /// (its end spawn is refused, <see cref="IsKerbalDeadInGap"/>).
        /// </summary>
        internal static List<string> SelectKerbalsDeadInGap(
            GapTakeoverRecord gap, IReadOnlyList<LiveKerbal> roster, IReadOnlyList<GameAction> effectiveActions)
        {
            var result = new List<string>();
            if (gap == null || roster == null || effectiveActions == null)
                return result;
            var usedLater = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < effectiveActions.Count; i++)
            {
                GameAction a = effectiveActions[i];
                if (IsLaterCommittedRow(gap, a) && a.Type == GameActionType.KerbalAssignment
                    && !string.IsNullOrEmpty(a.KerbalName) && !string.IsNullOrEmpty(a.RecordingId))
                    usedLater.Add(a.KerbalName);
            }
            for (int i = 0; i < roster.Count; i++)
            {
                LiveKerbal k = roster[i];
                if (!string.IsNullOrEmpty(k.Name) && k.DeadOrMissing && usedLater.Contains(k.Name)
                    && !result.Contains(k.Name))
                    result.Add(k.Name);
            }
            result.Sort(StringComparer.Ordinal);
            return result;
        }

        /// <summary>Formats one category's summary counters.</summary>
        internal static string FormatStats(SelectStats s)
        {
            return string.Format(IC, "observed={0} filed={1} duplicates={2} skipped={3}",
                s.Observed, s.Filed, s.Duplicates, s.Skipped);
        }
    }
}
