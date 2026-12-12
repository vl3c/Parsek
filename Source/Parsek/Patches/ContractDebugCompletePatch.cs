using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Marks the debug menu's contract Complete buttons (Alt+F12 cheats): the per-contract
    /// button of <c>ScreenContractExistingItem.OnLeftButtonClicked</c> (it calls
    /// <c>Contract.Complete()</c> on an Active contract, <c>Accept()</c> on an Offered one)
    /// and the legacy <c>DebugToolbar.ContractsActive</c> list ("Com" calls
    /// <c>Complete()</c>, "Can" calls <c>Cancel()</c>). These are the only callers of
    /// <c>Complete()</c> that are a cheat; FinePrint parameters and Contract Configurator
    /// complete contracts through the same method as part of ordinary play, so
    /// <see cref="ContractDebugCompletePatch"/> acts only while this scope is open. The
    /// finalizer closes the scope even when the method throws, and only when the prefix
    /// opened it.
    /// </summary>
    [HarmonyPatch]
    internal static class ContractDebugCompleteCallerScopePatch
    {
        private const string Tag = "ContractDebugComplete";

        /// <summary>Nesting depth of debug-menu contract handlers in progress.</summary>
        private static int depth;

        internal static bool InDebugMenuContractAction => depth > 0;

        static IEnumerable<MethodBase> TargetMethods()
        {
            var targets = ResolveTargetMethodsForTesting();
            if (targets.Count < 2)
                ParsekLog.Warn(Tag,
                    "Debug-menu contract handlers resolved " + targets.Count.ToString(CultureInfo.InvariantCulture) +
                    "/2 - a contract the debug menu completes from a missing handler is booked as an ordinary " +
                    "completion, not a cheat row.");
            return targets;
        }

        internal static List<MethodBase> ResolveTargetMethodsForTesting()
        {
            var targets = new List<MethodBase>();
            MethodBase item = AccessTools.Method(
                typeof(KSP.UI.Screens.DebugToolbar.Screens.Contract.ScreenContractExistingItem),
                "OnLeftButtonClicked", Type.EmptyTypes);
            if (item != null) targets.Add(item);
            MethodBase legacy = AccessTools.Method(typeof(global::DebugToolbar), "ContractsActive", Type.EmptyTypes);
            if (legacy != null) targets.Add(legacy);
            return targets;
        }

        static void Prefix(MethodBase __originalMethod, out bool __state)
        {
            __state = false;
            if (ParsekGameModeGate.CheckInert("ContractDebugCompleteCallerScopePatch.Prefix")) return; // S9 game-mode gate
            EnterScope();
            __state = true;
        }

        static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state) ExitScope();
            return __exception;
        }

        internal static void EnterScope() { depth++; }

        internal static void ExitScope()
        {
            if (depth > 0) depth--;
        }

        internal static void ResetForTesting() { depth = 0; }
    }

    /// <summary>
    /// Prefix / finalizer on <c>Contracts.Contract.Complete()</c> for a completion the debug
    /// menu makes (<see cref="ContractDebugCompleteCallerScopePatch"/>). Owner rulings
    /// 2026-12-07 and 2026-12-11: a cheat is filed as its own live-only rows, re-applied after
    /// Parsek's own time travel and undone by loading a save made before it or by a stock revert
    /// of the flight it was made in. So:
    /// <list type="bullet">
    /// <item>A contract the committed timeline completes, fails or cancels later is not
    /// completed (the same predicate and wording as the Cancel backstop,
    /// <see cref="StockUiReservationPredicates.CommittedContractResolutionAfter"/>): its
    /// completion now would be an outcome the walk books before the committed one.</item>
    /// <item>Otherwise the completion runs inside <see cref="CheatLedgerScope"/>: the
    /// contract's <c>ContractComplete</c> row (with its funds, science and reputation) and
    /// any strategy leg its reward drives are filed untagged and live-only under
    /// <c>Cheating</c>, and filed under no flight (the recorder's clock-cause scope opens with
    /// it, as for a contract a ground station completes). A Rewind, Warp back, Re-Fly start or
    /// Discard Re-fly to before the click keeps them as committed future: the loaded save's
    /// Active contract stays Active until the clock reaches the click and is then filed
    /// Completed, once, and a second debug completion before that moment is refused by the
    /// first item. Loading a save made before the click or reverting the flight it was made
    /// in drops them; a revert target or a save that already held them keeps them.</item>
    /// </list>
    /// Stock order (KSP 1.12.5, decompiled): <c>Complete()</c> checks Active, stamps
    /// <c>dateFinished</c> and calls <c>SetState(Completed)</c>, which pays
    /// <c>AwardCompletion</c> and then fires <c>onCompleted</c>, whose recorder handler files
    /// the row; all of it inside this call.
    /// </summary>
    [HarmonyPatch]
    internal static class ContractDebugCompletePatch
    {
        private const string Tag = "ContractDebugComplete";

        static MethodBase TargetMethod()
        {
            var method = ResolveTargetMethodForTesting();
            if (method == null)
                ParsekLog.Warn(Tag,
                    "Contracts.Contract.Complete() not found - a contract the debug menu completes is booked as an " +
                    "ordinary completion. Harmony will skip this patch (caught by ParsekHarmony try/catch).");
            return method;
        }

        internal static MethodBase ResolveTargetMethodForTesting()
        {
            return AccessTools.Method(typeof(Contracts.Contract), nameof(Contracts.Contract.Complete), Type.EmptyTypes);
        }

        static bool Prefix(Contracts.Contract __instance, out bool __state)
        {
            __state = false;
            if (!ContractDebugCompleteCallerScopePatch.InDebugMenuContractAction) return true;
            if (__instance == null || __instance.ContractState != Contracts.Contract.State.Active)
                return true; // stock Complete() is a no-op for anything but an Active contract
            if (ParsekGameModeGate.CheckInert("ContractDebugCompletePatch.Prefix")) return true; // S9 game-mode gate

            string key = __instance.ContractGuid.ToString();
            string title = __instance.Title ?? key;
            if (!ShouldAllowDebugCompletion(key, title))
                return false;

            string scope = DescribeScope(title);
            CheatLedgerScope.Enter(scope);
            GameStateRecorder.EnterClockCauseScope(scope);
            __state = true;
            return true;
        }

        static Exception Finalizer(Exception __exception, Contracts.Contract __instance, bool __state)
        {
            if (__state)
            {
                string scope = DescribeScope(__instance != null ? __instance.Title : null);
                GameStateRecorder.ExitClockCauseScope(scope);
                CheatLedgerScope.Exit(scope);
            }
            return __exception;
        }

        internal static string DescribeScope(string title)
        {
            return "debug-menu completion of contract '" + (title ?? "?") + "'";
        }

        /// <summary>
        /// Pure: a debug-menu completion is allowed unless the committed timeline resolves the
        /// contract after now (<paramref name="committedResolution"/> non-null).
        /// </summary>
        internal static bool DecideDebugCompletion(CommittedFutureEntry committedResolution)
        {
            return committedResolution == null;
        }

        /// <summary>
        /// The debug completion backstop: refused (Info line and the blocked-action dialog)
        /// when a committed completion, failure or cancel of the contract comes after now.
        /// </summary>
        internal static bool ShouldAllowDebugCompletion(string keyString, string title)
        {
            if (string.IsNullOrEmpty(keyString)) return true;
            if (GameStateRecorder.IsReplayingActions)
            {
                ParsekLog.Verbose(Tag, "bypass - replay in progress (guid=" + keyString + ")");
                return true;
            }

            var index = CommittedFutureIndexCache.Current;
            double nowUT = CommittedFutureIndexCache.CurrentUT();
            var resolution = StockUiReservationPredicates.CommittedContractResolutionAfter(index, keyString, nowUT);
            if (DecideDebugCompletion(resolution))
            {
                ParsekLog.Info(Tag,
                    "allowing debug-menu completion of guid=" + keyString + " '" + title + "' - no committed " +
                    "resolution after now (nowUT=" + nowUT.ToString("F0", CultureInfo.InvariantCulture) + "); " +
                    "its rewards are a cheat, filed live-only: re-applied after a rewind to before it, " +
                    "undone by loading a save made before it or reverting its flight");
                return true;
            }

            ParsekLog.Info(Tag,
                "blocking debug-menu completion of guid=" + keyString + " '" + title + "' - committed " +
                resolution.Kind + " ut=" + resolution.UT.ToString("F0", CultureInfo.InvariantCulture) + " " +
                "nowUT=" + nowUT.ToString("F0", CultureInfo.InvariantCulture) + " " +
                "recording=" + (resolution.RecordingId ?? "(ksc)"));
            var text = StockUiReservationPredicates.ExplainContractCancel(
                index, keyString, nowUT, ReservationExplanation.DefaultDateFormatter);
            CommittedActionDialog.ShowBlocked(
                "Cannot complete \"" + (string.IsNullOrEmpty(title) ? keyString : title) + "\"",
                text.Body,
                "");
            return false;
        }
    }
}
