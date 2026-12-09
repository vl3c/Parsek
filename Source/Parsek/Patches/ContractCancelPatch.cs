using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Backstop prefix on the non-virtual <c>Contracts.Contract.Cancel()</c>: refuses to
    /// cancel an Active contract the committed timeline completes, fails or cancels later
    /// (owner ruling D7, cases X1-X3 of
    /// docs/dev/research/stock-ui-reservation-overlays-2026-09-25.md section 7.3). It reads
    /// <see cref="StockUiReservationPredicates.CommittedContractResolutionAfter"/>, the SAME
    /// helper the Mission Control Active-row label and the greyed Cancel button read, so
    /// Cancel is refused exactly where the row is marked. Derived deadline expiry is not a
    /// committed row, so a contract the committed future leaves open stays cancellable (X4).
    /// <para>Callers of <c>Cancel()</c> in KSP 1.12.5 (whole-assembly IL scan for
    /// <c>call(virt) Contracts.Contract::Cancel()</c>): stock <c>MissionControl.OnClickCancel</c>
    /// (the player's Cancel button), <c>DebugToolbar.ContractsActive</c> and
    /// <c>ScreenContractExistingItem.OnRightButtonClicked</c> (the debug toolbar's per-contract
    /// cancel buttons), and <c>ContractSystem.RebuildContracts()</c>, which cancels every
    /// Active contract and then clears and regenerates the whole list (reached only from the
    /// debug toolbar's "regenerate" buttons, <c>DebugToolbar.ContractsTools</c> and
    /// <c>ScreenContractTools.OnRegenerateCurrentClicked</c>). The three direct callers are
    /// player actions and are refused. <c>RebuildContracts</c> is gated as a whole
    /// (<see cref="ContractSystemRebuildContractsScopePatch"/>): it drops every contract from
    /// the list right after the loop, so a refused Cancel there would not keep the contract,
    /// it would only lose it without its stock end state. Instead the whole regeneration is
    /// skipped while any Active contract has a committed resolution after now (its cancel
    /// row would make the walk zero that later committed result) or while their summed cancel
    /// penalties spend reserved funds or reputation; otherwise its Cancel() calls are let
    /// through and book ordinary cancel rows. Contract Configurator's
    /// <c>OnClickCancel</c> and kRPC's <c>Contract.Cancel</c> call it too and are refused
    /// the same way. Parsek itself never calls <c>Cancel()</c>: <c>KspStatePatcher.PatchContracts</c>
    /// writes contract state directly.</para>
    /// </summary>
    [HarmonyPatch]
    internal static class ContractCancelPatch
    {
        private const string Tag = "ContractCancelPatch";

        static MethodBase TargetMethod()
        {
            var method = ResolveTargetMethodForTesting();
            if (method == null)
                ParsekLog.Warn(Tag,
                    "Contracts.Contract.Cancel() not found - cancelling a contract the committed timeline resolves later will not be refused. " +
                    "Harmony will skip this patch (caught by ParsekHarmony try/catch).");
            return method;
        }

        internal static MethodBase ResolveTargetMethodForTesting()
        {
            return AccessTools.Method(typeof(Contracts.Contract), nameof(Contracts.Contract.Cancel), Type.EmptyTypes);
        }

        static bool Prefix(Contracts.Contract __instance)
        {
            if (ParsekGameModeGate.CheckInert("ContractCancelPatch.Prefix")) return true; // S9 game-mode gate
            if (__instance == null) return true;
            if (__instance.ContractState != Contracts.Contract.State.Active)
            {
                // Stock Cancel is a no-op for anything but an Active contract.
                ParsekLog.Verbose(Tag, "allowing cancel for guid=" + __instance.ContractGuid
                    + " - state=" + __instance.ContractState + " is not Active (stock no-op)");
                return true;
            }

            string key = __instance.ContractGuid.ToString();
            return ShouldAllowCancel(key, __instance.Title ?? key,
                ClickReservationGate.InputFor(__instance, ClickReservationGate.Current()));
        }

        /// <summary>
        /// The Cancel backstop decision: refused for a committed resolution after now, or
        /// when the click reservation refuses it (<see cref="MissionControlStockAnnotation.BlocksCancel"/>
        /// over the decision the greyed Cancel reads; a null <paramref name="reserve"/> checks
        /// the committed resolution only).
        /// </summary>
        internal static bool ShouldAllowCancel(string keyString, string title, ContractReserveInput reserve = null)
        {
            if (string.IsNullOrEmpty(keyString)) return true;

            if (GameStateRecorder.IsReplayingActions)
            {
                ParsekLog.Verbose(Tag, "bypass - replay in progress (guid=" + keyString + ")");
                return true;
            }

            if (ContractSystemRebuildContractsScopePatch.InRebuildContracts)
            {
                ParsekLog.Info(Tag, "bypass - ContractSystem.RebuildContracts is regenerating every contract (guid="
                    + keyString + ")");
                return true;
            }

            var index = CommittedFutureIndexCache.Current;
            double nowUT = CommittedFutureIndexCache.CurrentUT();
            var resolution = StockUiReservationPredicates.CommittedContractResolutionAfter(index, keyString, nowUT);
            if (resolution == null)
            {
                if (reserve != null)
                {
                    StockUiDecoration d = MissionControlStockAnnotation.Decide(index, nowUT, keyString,
                        Contracts.Contract.State.Active, ReservationExplanation.DefaultDateFormatter,
                        null, false, double.PositiveInfinity, reserve);
                    if (MissionControlStockAnnotation.BlocksCancel(d))
                    {
                        ParsekLog.Info(Tag,
                            "blocking cancel for guid=" + keyString + " - reserved for later costs " +
                            "nowUT=" + nowUT.ToString("F0", CultureInfo.InvariantCulture) + " " +
                            (reserve.Snapshot != null ? reserve.Snapshot.Describe() : ""));
                        CommittedActionDialog.ShowBlocked(
                            "Cannot cancel \"" + (string.IsNullOrEmpty(title) ? keyString : title) + "\"",
                            d.Why,
                            "");
                        return false;
                    }
                }
                ParsekLog.Verbose(Tag,
                    "allowing cancel for guid=" + keyString + " - no committed resolution after now " +
                    "(nowUT=" + nowUT.ToString("F0", CultureInfo.InvariantCulture) + ")");
                return true;
            }

            ParsekLog.Info(Tag,
                "blocking cancel for guid=" + keyString + " - committed " + resolution.Kind + " " +
                "ut=" + resolution.UT.ToString("F0", CultureInfo.InvariantCulture) + " " +
                "nowUT=" + nowUT.ToString("F0", CultureInfo.InvariantCulture) + " " +
                "recording=" + (resolution.RecordingId ?? "(ksc)"));

            var text = StockUiReservationPredicates.ExplainContractCancel(
                index, keyString, nowUT, ReservationExplanation.DefaultDateFormatter);
            CommittedActionDialog.ShowBlocked(
                "Cannot cancel \"" + (string.IsNullOrEmpty(title) ? keyString : title) + "\"",
                text.Body,
                "");
            return false;
        }
    }

    /// <summary>
    /// Gates stock <c>ContractSystem.RebuildContracts()</c> (the debug toolbar's "Regenerate"
    /// contracts button). Regenerate does nothing while any Active contract has a result the
    /// committed timeline already holds (a committed completion, failure or cancel after now,
    /// <see cref="StockUiReservationPredicates.CommittedContractResolutionAfter"/>, the predicate
    /// the Cancel backstop reads): its Cancel() of that contract would be booked as an explicit
    /// resolution and the walk would then zero the later committed result. It also does nothing
    /// when the cancel penalties of all its Active contracts together would spend what a
    /// committed cost ahead needs (<see cref="EvaluateRebuildReserve"/>, the Cancel button's
    /// click-reservation predicate over the summed effect): stock's <c>Cancel()</c> skips
    /// <c>CanBeCancelled()</c> and charges every contract, and inside the scope the per-contract
    /// backstop is bypassed, so the whole regeneration is judged once up front. Otherwise the
    /// regeneration runs and its scope is marked so <see cref="ContractCancelPatch"/> lets its
    /// internal <c>Cancel()</c> calls through (see that class for why). The finalizer clears
    /// the mark even when the method throws, and only when the prefix set it.
    /// </summary>
    [HarmonyPatch]
    internal static class ContractSystemRebuildContractsScopePatch
    {
        private const string Tag = "ContractCancelPatch";

        /// <summary>Nesting depth of <c>RebuildContracts</c> calls in progress.</summary>
        private static int depth;

        internal static bool InRebuildContracts => depth > 0;

        /// <summary>One Active contract the regeneration would cancel: its guid, title and
        /// stock money (what its <c>Cancel()</c> charges).</summary>
        internal struct ActiveContract
        {
            public string Key;
            public string Title;
            public ContractMoney Money;

            public ActiveContract(string key, string title)
                : this(key, title, default(ContractMoney))
            {
            }

            public ActiveContract(string key, string title, ContractMoney money)
            {
                Key = key;
                Title = title;
                Money = money;
            }
        }

        static MethodBase TargetMethod()
        {
            var method = ResolveTargetMethodForTesting();
            if (method == null)
                ParsekLog.Warn(Tag,
                    "Contracts.ContractSystem.RebuildContracts() not found - a debug-toolbar contract regeneration may have its " +
                    "Cancel() calls refused for committed contracts. Harmony will skip this patch.");
            return method;
        }

        internal static MethodBase ResolveTargetMethodForTesting()
        {
            return AccessTools.Method(typeof(Contracts.ContractSystem), "RebuildContracts", Type.EmptyTypes);
        }

        static bool Prefix(Contracts.ContractSystem __instance, out bool __state)
        {
            __state = false;
            if (!ParsekGameModeGate.CheckInert("ContractSystemRebuildContractsScopePatch.Prefix") // S9 game-mode gate
                && !ShouldAllowRebuildContracts(CollectActiveContracts(__instance)))
                return false;
            EnterScope();
            __state = true;
            ParsekLog.Verbose(Tag, "ContractSystem.RebuildContracts began - Cancel() refusals bypassed for its scope");
            return true;
        }

        static Exception Finalizer(Exception __exception, bool __state)
        {
            if (!__state)
                return __exception;
            ExitScope();
            ParsekLog.Verbose(Tag, "ContractSystem.RebuildContracts ended ("
                + (__exception == null ? "returned" : "threw") + ") - Cancel() refusals active again");
            return __exception;
        }

        /// <summary>The Active contracts of the live contract list (empty for none).</summary>
        private static List<ActiveContract> CollectActiveContracts(Contracts.ContractSystem system)
        {
            var result = new List<ActiveContract>();
            List<Contracts.Contract> contracts = system != null ? system.Contracts : null;
            if (contracts == null)
                return result;
            for (int i = 0; i < contracts.Count; i++)
            {
                Contracts.Contract c = contracts[i];
                if (c == null || c.ContractState != Contracts.Contract.State.Active)
                    continue;
                string key = c.ContractGuid.ToString();
                result.Add(new ActiveContract(key, c.Title ?? key, ClickReservationGate.MoneyOf(c)));
            }
            return result;
        }

        /// <summary>
        /// Pure: the Active contracts whose committed resolution comes after
        /// <paramref name="nowUT"/>, in list order, each with that resolution.
        /// </summary>
        internal static List<KeyValuePair<ActiveContract, CommittedFutureEntry>> FindRebuildBlockers(
            CommittedFutureIndex index, double nowUT, IList<ActiveContract> active)
        {
            var blockers = new List<KeyValuePair<ActiveContract, CommittedFutureEntry>>();
            if (index == null || active == null)
                return blockers;
            for (int i = 0; i < active.Count; i++)
            {
                if (string.IsNullOrEmpty(active[i].Key))
                    continue;
                CommittedFutureEntry resolution =
                    StockUiReservationPredicates.CommittedContractResolutionAfter(index, active[i].Key, nowUT);
                if (resolution != null)
                    blockers.Add(new KeyValuePair<ActiveContract, CommittedFutureEntry>(active[i], resolution));
            }
            return blockers;
        }

        /// <summary>
        /// The Regenerate decision: false (and the refused-action dialog, the Cancel backstop's)
        /// when any Active contract has a committed resolution after now, or when their summed
        /// cancel penalties spend what a committed cost ahead needs. Bypassed during action
        /// replay, like the Cancel backstop.
        /// </summary>
        internal static bool ShouldAllowRebuildContracts(IList<ActiveContract> active)
        {
            int activeCount = active != null ? active.Count : 0;
            if (GameStateRecorder.IsReplayingActions)
            {
                ParsekLog.Verbose(Tag, "RebuildContracts bypass - replay in progress (active="
                    + activeCount.ToString(CultureInfo.InvariantCulture) + ")");
                return true;
            }

            var index = CommittedFutureIndexCache.Current;
            double nowUT = CommittedFutureIndexCache.CurrentUT();
            var blockers = FindRebuildBlockers(index, nowUT, active);
            if (blockers.Count == 0)
                return ShouldAllowRebuildUnderReserve(active, activeCount, nowUT);

            var parts = new List<string>(blockers.Count);
            for (int i = 0; i < blockers.Count; i++)
            {
                CommittedFutureEntry r = blockers[i].Value;
                parts.Add(blockers[i].Key.Key + " '" + blockers[i].Key.Title + "' committed " + r.Kind +
                    " ut=" + r.UT.ToString("F0", CultureInfo.InvariantCulture) +
                    " recording=" + (r.RecordingId ?? "(ksc)"));
            }
            ParsekLog.Info(Tag, "blocking ContractSystem.RebuildContracts - " +
                blockers.Count.ToString(CultureInfo.InvariantCulture) + " of " +
                activeCount.ToString(CultureInfo.InvariantCulture) + " Active contract(s) have a committed " +
                "resolution after now (nowUT=" + nowUT.ToString("F0", CultureInfo.InvariantCulture) + "): [" +
                string.Join("; ", parts.ToArray()) + "]");

            ActiveContract first = blockers[0].Key;
            var text = StockUiReservationPredicates.ExplainContractCancel(
                index, first.Key, nowUT, ReservationExplanation.DefaultDateFormatter);
            string title = string.IsNullOrEmpty(first.Title) ? first.Key : first.Title;
            string reason = "\"" + title + "\": " + text.Body;
            if (blockers.Count > 1)
                reason += "\n(and " + (blockers.Count - 1).ToString(CultureInfo.InvariantCulture)
                    + " more Active contract(s) the committed timeline resolves later)";
            CommittedActionDialog.ShowBlocked("Cannot regenerate contracts", reason, "");
            return false;
        }

        /// <summary>
        /// The reservation half of the Regenerate decision, read once no Active contract has a
        /// committed resolution: refused (with the Cancel button's reservation reason) when
        /// <see cref="EvaluateRebuildReserve"/> refuses over the click-reservation snapshot at now.
        /// </summary>
        private static bool ShouldAllowRebuildUnderReserve(IList<ActiveContract> active, int activeCount, double nowUT)
        {
            ClickReservationSnapshot snapshot = ClickReservationGate.Current();
            ContractClickEffect summed;
            ContractClickRefusal refusal = EvaluateRebuildReserve(snapshot, active, nowUT,
                ClickReservationGate.RepLossDeclined(), out summed);
            string effect = "fundsDelta=" + summed.FundsDelta.ToString("R", CultureInfo.InvariantCulture)
                + " fundsReleased=" + (-summed.FundsAddedReserve).ToString("R", CultureInfo.InvariantCulture)
                + " repDelta=" + summed.ReputationDelta.ToString("R", CultureInfo.InvariantCulture)
                + " repReleased=" + (-summed.ReputationAddedReserve).ToString("R", CultureInfo.InvariantCulture);
            if (!refusal.Refused)
            {
                ParsekLog.Info(Tag, "allowing ContractSystem.RebuildContracts - no Active contract has a committed " +
                    "resolution after now (active=" + activeCount.ToString(CultureInfo.InvariantCulture) +
                    " nowUT=" + nowUT.ToString("F0", CultureInfo.InvariantCulture) + "); its cancels book ordinary rows" +
                    (snapshot != null && snapshot.AnyCostAhead
                        ? " and their summed penalties fit the reservation (" + effect + ")"
                        : ""));
                return true;
            }

            ParsekLog.Info(Tag, "blocking ContractSystem.RebuildContracts - the summed cancel penalties of " +
                activeCount.ToString(CultureInfo.InvariantCulture) + " Active contract(s) spend what committed " +
                "costs ahead need: pool=" + refusal.Pool + " shortfall=" +
                refusal.Shortfall.ToString("R", CultureInfo.InvariantCulture) + " " + effect +
                " nowUT=" + nowUT.ToString("F0", CultureInfo.InvariantCulture) + " " + snapshot.Describe());
            CommittedActionDialog.ShowBlocked("Cannot regenerate contracts",
                ClickReservationGate.ContractReason(refusal, ContractClick.Cancel, activeCount > 1), "");
            return false;
        }

        /// <summary>
        /// Pure: the click-reservation verdict on cancelling every one of <paramref name="active"/>
        /// at once. Each contract's effect is the Cancel button's
        /// (<see cref="ClickReservation.EffectOf"/>: stock's Lerp penalties, releasing its own
        /// counted fail-penalty reserve), summed, then judged by
        /// <see cref="ClickReservation.EvaluateContractClick"/> as one click. Reputation is
        /// curved at the snapshot's reputation for every contract, as the Cancel button reads
        /// it. Stock's <c>CanBeCancelled()</c> is not read: <c>RebuildContracts</c> calls
        /// <c>Cancel()</c>, which does not check it. Inert (never refused) without a committed
        /// cost ahead.
        /// </summary>
        internal static ContractClickRefusal EvaluateRebuildReserve(ClickReservationSnapshot snapshot,
            IList<ActiveContract> active, double nowUT, double repLossDeclined, out ContractClickEffect summed)
        {
            summed = new ContractClickEffect();
            if (snapshot == null || !snapshot.AnyCostAhead || active == null || active.Count == 0)
                return new ContractClickRefusal();
            double rep = ClickReservationGate.InputFor(default(ContractMoney), snapshot, repLossDeclined).CurrentReputation;
            for (int i = 0; i < active.Count; i++)
            {
                string key = active[i].Key;
                bool counted = !string.IsNullOrEmpty(key) && snapshot.CountedContractKeys.Contains(key);
                ContractClickEffect e = ClickReservation.EffectOf(ContractClick.Cancel, active[i].Money, nowUT,
                    repLossDeclined, rep, counted);
                summed.FundsDelta += e.FundsDelta;
                summed.FundsAddedReserve += e.FundsAddedReserve;
                summed.ReputationDelta += e.ReputationDelta;
                summed.ReputationAddedReserve += e.ReputationAddedReserve;
            }
            return ClickReservation.EvaluateContractClick(snapshot, summed);
        }

        internal static void EnterScope()
        {
            depth++;
        }

        internal static void ExitScope()
        {
            if (depth > 0) depth--;
        }

        internal static void ResetForTesting()
        {
            depth = 0;
        }
    }
}
