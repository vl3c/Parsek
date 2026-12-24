using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A stock revert removes only the rows the reverted flight wrote (owner ruling O2,
    /// 2026-10-21; game-actions design 3.13). A revert goes back to a state stock captured at a
    /// flight entry and never crosses a cold load into another save, so the rows the reverted
    /// flight wrote are exactly the rows added since that entry: Parsek remembers the ledger's
    /// row ids at the same entries, and the revert prune skips a remembered row. The committed
    /// future a rewind left behind (KSC purchases, credits kept from a discard, all untagged and
    /// later than the launch) is remembered, so it stays.
    /// <para>The two buttons have different targets, so there are two remembered sets.
    /// Revert-to-Launch goes back to <c>FlightDriver.PostInitState</c>, rebuilt at every flight
    /// start (a revert and an F9 included): the launch set is taken at every flight-scene OnLoad
    /// that is not a revert. Revert-to-editor goes back to <c>FlightDriver.PreLaunchState</c>,
    /// which stock rebuilds only at a fresh launch from the editor and still offers after a resume
    /// of the same vessel on the pad (an F9, a Fly from the Tracking Station; decompiled
    /// <c>FlightDriver.Start</c>): the prelaunch set is taken only at a fresh launch and, like
    /// stock's <c>PreLaunchState</c>, survives later loads. Stock's <c>FlightStateCache.Load()</c>
    /// runs the scenario OnLoad before <c>ShipConstruction.AssembleForLaunch</c> and
    /// <c>OnVesselRollout</c>, so a fresh launch's rollout row is in neither set and
    /// Revert-to-editor refunds it, after a resume too. [ERS-exempt]: the remembered sets are
    /// the raw row ids the raw-row revert prune compares against.</para>
    /// </summary>
    public partial class ParsekScenario
    {
        // The ledger row ids at the last non-revert flight-scene OnLoad (Revert-to-Launch).
        private static HashSet<string> flightEntryLedgerActionIds;

        // The ledger row ids at the last fresh launch (Revert-to-editor). Kept across loads,
        // as stock keeps PreLaunchState.
        private static HashSet<string> prelaunchEntryLedgerActionIds;

        // Set by this OnLoad's fresh-launch decision, consumed by its tail.
        private static bool freshLaunchEntryPending;

        internal static IReadOnlyCollection<string> FlightEntryLedgerActionIdsForTesting =>
            flightEntryLedgerActionIds;

        internal static IReadOnlyCollection<string> PrelaunchEntryLedgerActionIdsForTesting =>
            prelaunchEntryLedgerActionIds;

        internal static void SetFlightEntryLedgerActionIdsForTesting(HashSet<string> ids)
        {
            flightEntryLedgerActionIds = ids;
        }

        internal static void SetPrelaunchEntryLedgerActionIdsForTesting(HashSet<string> ids)
        {
            prelaunchEntryLedgerActionIds = ids;
        }

        internal static void SetFreshLaunchEntryPendingForTesting(bool pending)
        {
            freshLaunchEntryPending = pending;
        }

        /// <summary>
        /// Builds the set of row ids <see cref="Ledger.Actions"/> holds right now. Pure over
        /// the list it reads.
        /// </summary>
        internal static HashSet<string> CollectLedgerActionIds(IReadOnlyList<GameAction> actions)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (actions == null)
                return ids;
            for (int i = 0; i < actions.Count; i++)
            {
                string id = actions[i]?.ActionId;
                if (!string.IsNullOrEmpty(id))
                    ids.Add(id);
            }
            return ids;
        }

        /// <summary>
        /// Remembers the ledger's rows at a flight entry: the Revert-to-Launch target of the
        /// flight that starts here, and at a fresh launch (<see cref="freshLaunchEntryPending"/>,
        /// set by this OnLoad's fresh-launch decision) the Revert-to-editor target too. Called at
        /// the tail of every flight-scene OnLoad that is not a revert (a revert keeps the entries
        /// it went back to).
        /// </summary>
        internal static void RememberFlightEntryLedgerRows(string reason)
        {
            bool freshLaunch = freshLaunchEntryPending;
            freshLaunchEntryPending = false;
            flightEntryLedgerActionIds = CollectLedgerActionIds(Ledger.Actions);
            if (freshLaunch)
                prelaunchEntryLedgerActionIds = new HashSet<string>(flightEntryLedgerActionIds, StringComparer.Ordinal);
            // The unrecorded departures follow the same targets (todo REWIND-RESTORED-WORLD-PHASE-3
            // part B): a revert drops only the ones the reverted flight noted.
            UnrecordedDepartures.RememberFlightEntry(freshLaunch, reason);
            ParsekLog.Verbose("Scenario",
                "Flight entry: remembered " +
                flightEntryLedgerActionIds.Count.ToString(CultureInfo.InvariantCulture) +
                " ledger row(s) as the revert target's rows (reason=" + (reason ?? "unspecified") +
                ", freshLaunch=" + freshLaunch + ")");
        }

        /// <summary>
        /// The revert prune: removes the untagged rows after the launch boundary that the
        /// reverted flight wrote, keeping every row its revert target already held (O2):
        /// the prelaunch set for Revert-to-editor, the launch set for Revert-to-Launch. With no
        /// remembered target (never in normal play) it falls back to removing every untagged
        /// row after the boundary, with a Warn.
        /// </summary>
        internal static int PruneRevertedFlightLedgerRows(
            double cutoffUT, bool inclusive, RevertKind revertKind)
        {
            HashSet<string> keep = RevertTargetLedgerActionIds(revertKind);
            if (keep == null)
            {
                ParsekLog.Warn("Scenario",
                    "Revert (" + revertKind + "): no revert-target ledger rows remembered; pruning every untagged row " +
                    (inclusive ? "at/after" : "after") + " UT " +
                    cutoffUT.ToString("R", CultureInfo.InvariantCulture));
            }
            var prunedRows = new List<GameAction>();
            int pruned = Ledger.PruneOrphanActionsAfterUT(cutoffUT, inclusive, keep, prunedRows);
            // The reverted rollout's capture goes with its row: a revert to the editor restores
            // the launch UT, so the next rollout lands in the same reconcile window and would
            // otherwise be summed with it (KSC-ROLLOUT-RECONCILE-COUNTS-REVERTED-ROLLOUT).
            GameStateStore.RemoveRolloutEventsOfPrunedRows(prunedRows, "revert-" + revertKind);
            return pruned;
        }

        /// <summary>The remembered rows of a revert's target: the prelaunch set for
        /// Revert-to-editor, the launch set otherwise (null when none is remembered).</summary>
        internal static HashSet<string> RevertTargetLedgerActionIds(RevertKind revertKind)
        {
            return revertKind == RevertKind.Prelaunch
                ? prelaunchEntryLedgerActionIds
                : flightEntryLedgerActionIds;
        }

        /// <summary>
        /// The ledger rows the state an in-session load goes back to already held, for the
        /// live-only pass's judgement (<see cref="LiveOnlyIncome.ShouldDropOnLoad"/>): a cheat
        /// row or a mission or mod income row is judged by when it was made, never by its UT. A stock revert's target
        /// holds the remembered rows of its flight entry (the set the revert prune keeps, O2);
        /// a backwards in-session load's save holds its own <c>GAME_STATE/LEDGER</c> rows.
        /// Null (the UT decides) for every other kind, for a revert with no remembered target
        /// and for a save with no ledger node.
        /// </summary>
        internal static Func<string, bool> ResolveRowsHeldByLoadedState(
            LoadKind kind, RevertKind revertKind, ConfigNode scenarioNode)
        {
            HashSet<string> held = null;
            string source = "none";
            if (kind == LoadKind.StockRevert)
            {
                held = RevertTargetLedgerActionIds(revertKind);
                source = "revert-target-" + revertKind;
            }
            else if (kind == LoadKind.QuickloadFlight)
            {
                held = CollectSavedLedgerActionIds(scenarioNode);
                source = "loaded-save-ledger";
            }
            else
            {
                return null;
            }
            ParsekLog.Verbose("Scenario",
                "Live-only pass: rows held by the loaded state kind=" + kind + " source=" + source + " count="
                + (held != null ? held.Count.ToString(CultureInfo.InvariantCulture) : "unknown (the UT decides)"));
            if (held == null)
                return null;
            return id => held.Contains(id);
        }

        /// <summary>Pure: a save's own <c>GAME_STATE/LEDGER</c> node, or null when it has none
        /// (a save an older build wrote).</summary>
        internal static ConfigNode SavedLedgerNode(ConfigNode scenarioNode)
        {
            return scenarioNode?.GetNode(GameStateNodeName)?.GetNode(LedgerNodeName);
        }

        /// <summary>
        /// Pure over the node: the row ids a save's own <c>GAME_STATE/LEDGER</c> holds, or null
        /// when the save has no ledger node (one an older build wrote).
        /// </summary>
        internal static HashSet<string> CollectSavedLedgerActionIds(ConfigNode scenarioNode)
        {
            ConfigNode ledger = SavedLedgerNode(scenarioNode);
            if (ledger == null)
                return null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            ConfigNode[] rows = ledger.GetNodes("GAME_ACTION");
            for (int i = 0; i < rows.Length; i++)
            {
                string id = rows[i]?.GetValue("actionId");
                if (!string.IsNullOrEmpty(id))
                    ids.Add(id);
            }
            return ids;
        }

        /// <summary>
        /// Pure: a load that takes the player back before a loss drops the loss. True for a
        /// <see cref="GameActionType.VesselEnded"/> row the loaded state did not hold
        /// (<paramref name="heldByLoadedState"/>; null when that is unknown, and the row's date
        /// decides), on a stock revert and on a backwards flight load, which both keep the ledger
        /// in memory. Every cold load reads the save's own ledger, and Parsek's own time travel (a
        /// rewind, a Re-Fly) keeps the timeline, this row with it.
        /// </summary>
        internal static bool IsVesselEndUndoneByLoad(
            GameAction row, LoadKind kind, double loadedUT, Func<string, bool> heldByLoadedState)
        {
            if (row == null || row.Type != GameActionType.VesselEnded)
                return false;
            if (kind != LoadKind.StockRevert && kind != LoadKind.QuickloadFlight)
                return false;
            return heldByLoadedState != null ? !heldByLoadedState(row.ActionId) : row.UT > loadedUT;
        }

        /// <summary>
        /// Takes back the <see cref="GameActionType.VesselEnded"/> rows an in-session load undid
        /// (<see cref="IsVesselEndUndoneByLoad"/>). The revert prune cannot: it removes rows with no
        /// recording id, and this row names its owner.
        /// <paramref name="resolveHeld"/> reads what the loaded state held, and is asked only when
        /// the ledger has such a row, so a save without one gets no pass and no log line.
        /// </summary>
        /// <returns>Rows dropped.</returns>
        internal static int ReconcileVesselEndsAtLoad(
            LoadKind kind, double loadedUT, Func<Func<string, bool>> resolveHeld)
        {
            if (kind != LoadKind.StockRevert && kind != LoadKind.QuickloadFlight)
                return 0;
            Func<string, bool> held = null;
            bool asked = false;
            List<GameAction> dropped = Ledger.RemoveWhere(row =>
            {
                if (row.Type != GameActionType.VesselEnded)
                    return false;
                if (!asked)
                {
                    asked = true;
                    held = resolveHeld();
                }
                return IsVesselEndUndoneByLoad(row, kind, loadedUT, held);
            }, "vessel-end-undone-by-load");
            var ic = CultureInfo.InvariantCulture;
            for (int i = 0; i < dropped.Count; i++)
                ParsekLog.Info(FactCapture.Tag, "Vessel end taken back: vessel='" + (dropped[i].EndedVesselName ?? "(null)")
                    + "' recordingId=" + (dropped[i].RecordingId ?? "(none)") + " ut=" + dropped[i].UT.ToString("F1", ic)
                    + " load=" + kind + " loadedUT=" + loadedUT.ToString("F1", ic));
            return dropped.Count;
        }
    }
}
