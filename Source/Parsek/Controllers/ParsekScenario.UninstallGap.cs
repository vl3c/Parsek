using System.Globalization;

namespace Parsek
{
    public partial class ParsekScenario
    {
        /// <summary>
        /// The Cold flow's uninstall gap check (design-uninstall-gap-takeover.md section 1): reads
        /// the PARSEK node's <c>savedAtUT</c> against the loaded save's clock and, when the save
        /// was played on without Parsek, arms the takeover in the ledger at once. The takeover
        /// itself runs from the ledger walks (<c>LedgerOrchestrator.EnsureUninstallGapTakeover</c>).
        /// An open takeover the save already carries (saved before every category ran) needs no
        /// arming: it is in the ledger this load installed.
        /// </summary>
        private static void OnLoadPhaseUninstallGapDetect(ParsekScenario scenario, OnLoadContext ctx)
        {
            ConfigNode node = ctx.Node;
            bool freshStart = DecideColdGameStateSource(node) == ColdGameStateSource.FreshStart;
            UninstallGapDetector.Decision decision = UninstallGapDetector.Decide(
                LoadKind.Cold,
                inert: false,
                freshStart: freshStart,
                ledgerHeldUnreadable: Ledger.IsHeldUnreadable,
                stampText: node != null ? node.GetValue(UninstallGapDetector.SavedAtUTKey) : null,
                saveUT: ReadLoadedFlightStateUTRaw());

            GapTakeoverRecord armed = UninstallGapDetector.Arm(decision, CurrencyScenarioReadiness.CurrentMode());
            if (armed != null)
                Ledger.AddGapTakeover(armed);
            ctx.UninstallGapArmed = armed;
            string line = UninstallGapDetector.FormatDecision(decision, armed?.Id);
            if (decision.IsGap)
                ParsekLog.Info(UninstallGapTakeover.Tag, line);
            else
                ParsekLog.Verbose(UninstallGapTakeover.Tag, line);

            // R2: a Re-Fly session the save was in when Parsek was removed ends here. Its attempt is
            // a zombie the load-time sweep discards; the pools are measured, never written down,
            // while the takeover holds them (KspStatePatcher.MeasureStockPool), and a merge journal
            // still drives forward through its finisher.
            if (armed != null && scenario.ActiveReFlySessionMarker != null)
            {
                ParsekLog.Info(UninstallGapTakeover.Tag,
                    "Closing the Re-Fly session the gap save carried (session="
                    + (scenario.ActiveReFlySessionMarker.SessionId ?? "<no-id>") + " rp="
                    + (scenario.ActiveReFlySessionMarker.RewindPointId ?? "<no-rp>") + ") for takeover " + armed.Id
                    + ": the load-time sweep discards its attempt, no pool is written down");
                scenario.ClearActiveReFlySessionMarker("uninstall-gap");
            }
            if (armed != null && scenario.ActiveMergeJournal != null)
                ParsekLog.Info(UninstallGapTakeover.Tag,
                    "The gap save carries a merge journal (phase=" + scenario.ActiveMergeJournal.Phase
                    + "): its finisher drives it forward; takeover " + armed.Id + " keeps the pools measured");

            GapTakeoverRecord open = Ledger.OpenGapTakeover;
            if (open != null && armed == null)
                ParsekLog.Info(UninstallGapTakeover.Tag,
                    "Resuming the open takeover the save carries: " + open.FormatSummary());
        }

        /// <summary>
        /// Pure: whether a cold load must commit the active tree it restored instead of resuming
        /// it (risk R3): the tree was recording when Parsek last saved, before the gap, so
        /// nothing the game did in the gap or after the reinstall may be recorded into it.
        /// </summary>
        internal static bool ShouldCommitRestoredActiveTreeForUninstallGap(bool gapArmed, bool activeTreeRestored)
        {
            return gapArmed && activeTreeRestored;
        }

        /// <summary>
        /// R3: the active tree a gap save carried is not resumed. Its restore is not scheduled,
        /// the quickload-resume context is cleared, and the tree stays in the pending slot for
        /// the Cold flow's commit (<see cref="AutoCommitPendingTreeOutsideFlight"/>, ghost-only,
        /// in every scene).
        /// </summary>
        private void HoldRestoredActiveTreeForUninstallGapCommit(OnLoadContext ctx)
        {
            ScheduleActiveTreeRestoreOnFlightReady = ActiveTreeRestoreMode.None;
            ClearPendingQuickloadResumeContext();
            ParsekLog.Info(UninstallGapTakeover.Tag,
                string.Format(CultureInfo.InvariantCulture,
                    "Active tree '{0}' was recording before the gap ({1}): not resumed, committed " +
                    "ghost-only with no end spawn (pendingState={2})",
                    PendingTreeSlot.PendingTree?.TreeName ?? "(none)",
                    ctx.UninstallGapArmed?.Id ?? "(none)",
                    PendingTreeSlot.PendingTreeStateValue));
        }
    }
}
