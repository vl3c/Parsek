using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// Who wrote a ledger row, as the drawdown guard's stock reference
    /// (<see cref="StockPoolReference"/>) needs to know it.
    /// <list type="bullet">
    /// <item><see cref="StockApplied"/>: stock applied the row's effect to the live pool
    /// itself (a row converted from a stock game-state event, the rollout row, recovery rows,
    /// the rows an ordinary Discard keeps). The reference steps it into its expected pool.</item>
    /// <item><see cref="ParsekAuthored"/>: Parsek authored the row without a stock
    /// application (a load migration's rows, a broken-ledger recovery, the reconciliation
    /// bundle's restore). Never stepped: it reaches the pool through an authoritative write.</item>
    /// </list>
    /// </summary>
    internal enum LedgerRowWriter
    {
        StockApplied,
        ParsekAuthored,
    }

    /// <summary>
    /// In-memory ledger of all game actions, with file persistence.
    /// Single source of truth for recalculation — loaded from a dedicated
    /// sidecar file under saves/&lt;save&gt;/Parsek/GameState/ledger.pgld.
    /// </summary>
    internal static class Ledger
    {
        internal const int CurrentLedgerVersion = 0;
        private const string RootNodeName = "LEDGER";
        private const string ActionNodeName = "GAME_ACTION";
        private const string VersionKey = "version";
        private const string SchemaGenerationKey = "recordingSchemaGeneration";

        private static List<GameAction> actions = new List<GameAction>();

        // Rows this build cannot read (an unknown type id a newer build wrote, a row whose
        // parse threw), kept as verbatim node copies and written back on every save. They are
        // never deserialized, so no recalculation, reconcile or UI reads them. Replaced by
        // every load and ResetForTesting; Clear() keeps them, like the progress seed.
        private static List<ConfigNode> unreadableActionNodes = new List<ConfigNode>();

        /// <summary>How many rows the last load kept verbatim because this build cannot read them.</summary>
        internal static int UnreadableActionCount => unreadableActionNodes.Count;

        // A LEDGER node this build cannot read as a whole (a version a newer build wrote, an
        // Upgradable one whose steps failed, a node whose parse threw, or rows under a missing or
        // unparseable version), held as a verbatim copy. While it is held the in-memory ledger is
        // empty, every save writes the held node back unchanged (the save's GAME_STATE node and
        // ledger.pgld alike), and LedgerOrchestrator does not patch KSP state from the empty walk.
        // Replaced by every load; ClearForFailedLoad and ResetForTesting drop it.
        private static ConfigNode heldUnreadableLedgerNode;

        /// <summary>
        /// True while the loaded ledger is held verbatim because this build cannot read it
        /// (see <see cref="heldUnreadableLedgerNode"/>). The recalculation reads it to skip every KSP
        /// state patch for the session, so stock funds, science and reputation keep the save's values.
        /// </summary>
        internal static bool IsHeldUnreadable => heldUnreadableLedgerNode != null;

        /// <summary>
        /// Test seam: when set, the load calls it right after the rows replaced the in-memory
        /// ledger, so a test can throw partway through a load. Production leaves it null.
        /// </summary>
        internal static Action<ConfigNode> LoadFaultAfterRowsForTesting;

        /// <summary>Read-only view of all actions in the ledger.</summary>
        internal static IReadOnlyList<GameAction> Actions => actions;

        // Save-level fact persisted beside the actions. Replaced by LoadFromFile and
        // ResetForTesting only: Clear() keeps it, because its callers restore a captured
        // action list of the SAME save (rewind bundle restore), not a different career.
        private static PreLedgerProgressSeed progressSeed = PreLedgerProgressSeed.NotCaptured;

        /// <summary>
        /// Stock progress the career earned before the ledger began (see
        /// <see cref="PreLedgerProgressSeed"/>). <see cref="PreLedgerProgressSeed.NotCaptured"/>
        /// until the first safe capture for this save.
        /// </summary>
        internal static PreLedgerProgressSeed ProgressSeed => progressSeed;

        /// <summary>
        /// Installs the captured pre-ledger progress seed. Captured once per save: a second
        /// capture is refused so a later live tree (which already reflects ledger patches)
        /// can never replace the record of what predates the ledger. Returns true when
        /// installed.
        /// </summary>
        internal static bool TrySetProgressSeed(PreLedgerProgressSeed seed)
        {
            if (seed == null || !seed.Captured)
            {
                ParsekLog.Warn("Ledger", "TrySetProgressSeed: refusing a null or not-captured seed");
                return false;
            }

            if (progressSeed.Captured)
            {
                ParsekLog.Verbose("Ledger",
                    $"TrySetProgressSeed: seed already captured ({progressSeed.FormatSummary()}), " +
                    $"ignoring new seed ({seed.FormatSummary()})");
                return false;
            }

            progressSeed = seed;
            return true;
        }

        // Save-level fact persisted beside the actions, with the same lifetime as the
        // progress seed: replaced by a load and by ResetForTesting, kept by Clear().
        private static PreLedgerContractAdoption contractAdoption = PreLedgerContractAdoption.NotCaptured;

        /// <summary>
        /// Whether the contracts Active at install have been adopted for this save (see
        /// <see cref="PreLedgerContractAdoption"/>).
        /// </summary>
        internal static PreLedgerContractAdoption ContractAdoption => contractAdoption;

        /// <summary>
        /// Records that the install-time contract adoption ran. Once per save: a second
        /// marker is refused. Returns true when installed.
        /// </summary>
        internal static bool TrySetContractAdoption(PreLedgerContractAdoption marker)
        {
            if (marker == null || !marker.Captured)
            {
                ParsekLog.Warn("Ledger", "TrySetContractAdoption: refusing a null or not-captured marker");
                return false;
            }
            if (contractAdoption.Captured)
            {
                ParsekLog.Verbose("Ledger",
                    $"TrySetContractAdoption: already captured ({contractAdoption.FormatSummary()}), " +
                    $"ignoring ({marker.FormatSummary()})");
                return false;
            }
            contractAdoption = marker;
            return true;
        }

        // Save-level facts persisted beside the actions, with the same lifetime as the
        // progress seed: replaced by a load and by ResetForTesting, kept by Clear().
        private static List<GapTakeoverRecord> gapTakeovers = new List<GapTakeoverRecord>();

        /// <summary>
        /// The save's uninstall gaps, oldest first (see <see cref="GapTakeoverRecord"/>).
        /// </summary>
        internal static IReadOnlyList<GapTakeoverRecord> GapTakeovers => gapTakeovers;

        /// <summary>The open gap takeover (some category not yet captured), or null.</summary>
        internal static GapTakeoverRecord OpenGapTakeover => UninstallGapTakeover.FindOpen(gapTakeovers);

        /// <summary>
        /// The save's latest reinstall moment (NaN when Parsek never saw a gap): every way back
        /// in time refuses a target before it (owner ruling 7,
        /// <see cref="UninstallGapTakeover.IsBeforeReinstall"/>).
        /// </summary>
        internal static double LatestReinstallUT => UninstallGapTakeover.LatestResumeUT(gapTakeovers);

        /// <summary>
        /// Arms a new gap takeover. A takeover still open from an earlier gap is closed first:
        /// what it did not take over yet is in the save the new gap's takeover reads.
        /// </summary>
        internal static void AddGapTakeover(GapTakeoverRecord record)
        {
            if (record == null)
                return;
            for (int i = 0; i < gapTakeovers.Count; i++)
            {
                GapTakeoverRecord older = gapTakeovers[i];
                if (older != null && !older.Captured)
                {
                    ParsekLog.Info(UninstallGapTakeover.Tag,
                        $"Closing the earlier open takeover {older.Id} (open=[{older.DescribeOpenCategories()}]): " +
                        $"gap {record.Id} takes over from the save it reads");
                    older.CloseRemaining();
                }
            }
            gapTakeovers.Add(record);
            BumpStateVersion();
        }

        // Save-level fact persisted beside the actions, with the same lifetime as progressSeed.
        private static PreLedgerSubjectSeed subjectSeed = PreLedgerSubjectSeed.NotCaptured;

        /// <summary>
        /// Per-subject science R&amp;D held before the ledger began (see
        /// <see cref="PreLedgerSubjectSeed"/>). <see cref="PreLedgerSubjectSeed.NotCaptured"/>
        /// until the first safe capture for this save.
        /// </summary>
        internal static PreLedgerSubjectSeed SubjectSeed => subjectSeed;

        /// <summary>
        /// Installs the captured pre-ledger subject seed. Captured once per save: a second
        /// capture is refused, because a later live R&amp;D already holds what the per-subject
        /// patch wrote. Returns true when installed.
        /// </summary>
        internal static bool TrySetSubjectSeed(PreLedgerSubjectSeed seed)
        {
            if (seed == null || !seed.Captured)
            {
                ParsekLog.Warn("Ledger", "TrySetSubjectSeed: refusing a null or not-captured seed");
                return false;
            }

            if (subjectSeed.Captured)
            {
                ParsekLog.Verbose("Ledger",
                    $"TrySetSubjectSeed: seed already captured ({subjectSeed.FormatSummary()}), " +
                    $"ignoring new seed ({seed.FormatSummary()})");
                return false;
            }

            subjectSeed = seed;
            return true;
        }

        // Phase 2 (Rewind-to-Staging): state-version counter consumed by
        // <see cref="EffectiveState"/> to invalidate the ELS cache. Bumped
        // whenever <see cref="actions"/> mutates.
        internal static int StateVersion;

        /// <summary>
        /// Bumps <see cref="StateVersion"/>. Called whenever <see cref="actions"/>
        /// is mutated so the <see cref="EffectiveState"/> ELS cache knows to
        /// rebuild.
        /// </summary>
        internal static void BumpStateVersion()
        {
            unchecked { StateVersion++; }
        }

        /// <summary>
        /// Appends a single action to the in-memory ledger, stamping who wrote it
        /// (<see cref="LedgerRowWriter"/>): the drawdown guard's stock reference steps only
        /// rows stock itself applied. Every production call names its writer; the source
        /// gate <c>LedgerRowWriterClassificationTests</c> pins each call site's choice.
        /// </summary>
        internal static void AddAction(GameAction action, LedgerRowWriter writer)
        {
            if (action == null)
            {
                ParsekLog.Warn("Ledger", "AddAction called with null action, skipping");
                return;
            }

            action.ParsekAuthored = writer == LedgerRowWriter.ParsekAuthored;
            // A row written directly is captured now; a converted row keeps its event's value.
            CaptureSequence.StampIfMissing(action);
            actions.Add(action);
            BumpStateVersion();
            ParsekLog.Verbose("Ledger",
                $"Added action: type={action.Type}, ut={action.UT.ToString("R", CultureInfo.InvariantCulture)}, " +
                $"recordingId={action.RecordingId ?? "(none)"}, writer={writer}, " +
                $"cseq={action.CaptureSequence.ToString(CultureInfo.InvariantCulture)}, total={actions.Count}");
        }

        /// <summary>
        /// xUnit seam: <see cref="AddAction(GameAction, LedgerRowWriter)"/> as a stock-applied
        /// row (the shape every ledger row had before the writer existed). Production code
        /// must name its writer; <c>LedgerRowWriterClassificationTests</c> fails the suite on
        /// any call of this overload under <c>Source/Parsek</c>.
        /// </summary>
        internal static void AddAction(GameAction action)
        {
            AddAction(action, LedgerRowWriter.StockApplied);
        }

        /// <summary>Batch-appends multiple actions to the in-memory ledger, stamping the writer.</summary>
        internal static void AddActions(IEnumerable<GameAction> newActions, LedgerRowWriter writer)
        {
            if (newActions == null)
            {
                ParsekLog.Warn("Ledger", "AddActions called with null collection, skipping");
                return;
            }

            int before = actions.Count;
            bool parsekAuthored = writer == LedgerRowWriter.ParsekAuthored;
            var batch = new List<GameAction>(newActions);
            CaptureSequence.StampBatchIfMissing(batch);
            foreach (var action in batch)
            {
                if (action != null)
                {
                    action.ParsekAuthored = parsekAuthored;
                    actions.Add(action);
                }
            }
            int added = actions.Count - before;
            if (added > 0)
                BumpStateVersion();
            ParsekLog.Verbose("Ledger", $"AddActions batch: added={added}, writer={writer}, total={actions.Count}");
        }

        /// <summary>
        /// xUnit seam: <see cref="AddActions(IEnumerable{GameAction}, LedgerRowWriter)"/> as
        /// stock-applied rows. Refused under <c>Source/Parsek</c> by the source gate.
        /// </summary>
        internal static void AddActions(IEnumerable<GameAction> newActions)
        {
            AddActions(newActions, LedgerRowWriter.StockApplied);
        }

        /// <summary>
        /// Re-installs rows that were already in the ledger (the reconciliation bundle's
        /// restore after a failed rewind load). Not a writer: each row keeps the
        /// <see cref="GameAction.ParsekAuthored"/> stamp it got when it was first added, so a
        /// restore never turns a stock-applied row into a Parsek-authored one (the bundle
        /// holds the very row objects, and the flag is saved with them).
        /// </summary>
        internal static void RestoreActions(IEnumerable<GameAction> restoredActions)
        {
            if (restoredActions == null)
            {
                ParsekLog.Warn("Ledger", "RestoreActions called with null collection, skipping");
                return;
            }

            int before = actions.Count;
            int parsekAuthored = 0;
            foreach (var action in restoredActions)
            {
                if (action == null)
                    continue;
                if (action.ParsekAuthored)
                    parsekAuthored++;
                actions.Add(action);
            }
            int added = actions.Count - before;
            if (added > 0)
                BumpStateVersion();
            ParsekLog.Verbose("Ledger",
                $"RestoreActions batch: restored={added}, parsekAuthored={parsekAuthored}, total={actions.Count}");
        }

        /// <summary>
        /// Replaces all actions of the given type for a specific recording with the supplied set.
        /// Non-matching actions keep their existing relative order.
        /// </summary>
        internal static void ReplaceActionsForRecording(
            GameActionType type, string recordingId, IEnumerable<GameAction> replacementActions)
        {
            if (string.IsNullOrEmpty(recordingId))
            {
                ParsekLog.Warn("Ledger", "ReplaceActionsForRecording called with null/empty recordingId");
                return;
            }

            var replacements = replacementActions != null
                ? replacementActions.Where(a => a != null).ToList()
                : new List<GameAction>();

            var updated = new List<GameAction>(actions.Count + replacements.Count);
            bool inserted = false;
            int removed = 0;

            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action.Type == type && string.Equals(action.RecordingId, recordingId, StringComparison.Ordinal))
                {
                    if (!inserted)
                    {
                        updated.AddRange(replacements);
                        inserted = true;
                    }

                    removed++;
                    continue;
                }

                updated.Add(action);
            }

            if (!inserted && replacements.Count > 0)
                updated.AddRange(replacements);

            actions = updated;
            if (removed > 0 || replacements.Count > 0)
                BumpStateVersion();
            ParsekLog.Verbose("Ledger",
                $"ReplaceActionsForRecording: type={type}, recordingId='{recordingId}', " +
                $"removed={removed}, inserted={replacements.Count}, total={actions.Count}");
        }

        /// <summary>
        /// Removes every action tagged to one of <paramref name="recordingIds"/>, whatever its
        /// type; a seed row is never removed. The Re-Fly discard paths (Esc-menu Discard Re-fly,
        /// the merge-dialog Discard, the rewind end, Retry and the load-time zombie sweep) call
        /// it so an abandoned attempt leaves the ledger exactly as it was before the invocation
        /// (rewind design section 2.12 Rule 3): the attempt was never committed, so its rows go
        /// the way a pending-tree discard's uncommitted recordings go. Bumps
        /// <see cref="StateVersion"/> when anything went and logs one summary line. Returns the
        /// number removed; a null or empty set is a no-op.
        /// </summary>
        internal static int RemoveActionsForRecordings(ICollection<string> recordingIds, string callSite)
        {
            string site = string.IsNullOrEmpty(callSite) ? "<none>" : callSite;
            if (recordingIds == null || recordingIds.Count == 0)
            {
                ParsekLog.Verbose("Ledger",
                    $"RemoveActionsForRecordings: nothing to remove recordingIds=0 callSite={site} total={actions.Count}");
                return 0;
            }

            int removed = 0;
            for (int i = actions.Count - 1; i >= 0; i--)
            {
                var action = actions[i];
                if (action == null || string.IsNullOrEmpty(action.RecordingId))
                    continue;
                if (!recordingIds.Contains(action.RecordingId))
                    continue;
                if (RecalculationEngine.IsSeedType(action.Type))
                    continue;
                actions.RemoveAt(i);
                removed++;
            }

            if (removed > 0)
            {
                BumpStateVersion();
                ParsekLog.Info("Ledger",
                    $"RemoveActionsForRecordings: removed={removed} recordingIds={recordingIds.Count} " +
                    $"callSite={site} total={actions.Count}");
            }
            else
            {
                ParsekLog.Verbose("Ledger",
                    $"RemoveActionsForRecordings: nothing to remove recordingIds={recordingIds.Count} " +
                    $"callSite={site} total={actions.Count}");
            }

            return removed;
        }

        /// <summary>
        /// Removes orphan ledger actions that were generated live during a now-discarded
        /// flight session: those with a null/empty <see cref="GameAction.RecordingId"/> whose UT
        /// is past <paramref name="cutoffUT"/>. Returns the number removed. When
        /// <paramref name="inclusive"/> is false the boundary is exclusive (UT &gt; cutoff); when
        /// true it is inclusive (UT &gt;= cutoff).
        ///
        /// <para>Used by the revert path. Stock KSP discards the reverted flight and zeroes the
        /// currency it earned, but actions earned on the launch pad BEFORE auto-record starts
        /// (PRELAUNCH-window science transmissions, milestone rewards, the vessel rollout spend)
        /// carry no recording id, so the pending-tree unstash that filters recording-tied actions
        /// never touches them and the next full recalc re-applies them, overriding the stock
        /// revert. A cutoff-only recalc walk would merely defer the re-credit until the clock
        /// passes the orphan's UT again; removal is the correct semantics for "this flight never
        /// happened".</para>
        ///
        /// <para><b>Boundary:</b> <paramref name="cutoffUT"/> is the launch UT. Revert-to-Launch
        /// keeps the vessel on the pad, so it passes <paramref name="inclusive"/>=false to keep
        /// the at-launch rollout spend (and any pre-launch KSC action that shares the launch UT
        /// because UT is frozen in the editor). Revert-to-editor (VAB/SPH) un-builds the vessel,
        /// so it passes <paramref name="inclusive"/>=true to also drop the at-launch rollout
        /// (KSP refunds it). In-flight orphans always have UT strictly greater than the launch UT
        /// because the clock advances once in flight, so both modes drop them.</para>
        ///
        /// <para>An untagged row at/after the launch UT is not always the discarded session's:
        /// after a rewind the ledger also holds committed future rows (KSC purchases, credits a
        /// discard kept) later than the launch. <paramref name="keepActionIds"/> names the rows
        /// the ledger held when the reverted flight started (owner ruling O2,
        /// <c>ParsekScenario.PruneRevertedFlightLedgerRows</c>); they are kept, so the prune
        /// removes only what the flight wrote. Null keeps the pre-O2 rule. Seed actions (<see cref="GameActionType.FundsInitial"/>
        /// / <see cref="GameActionType.ScienceInitial"/> / <see cref="GameActionType.ReputationInitial"/>)
        /// are excluded explicitly: they define the session baseline and must survive regardless of UT.</para>
        /// </summary>
        internal static int PruneOrphanActionsAfterUT(
            double cutoffUT, bool inclusive = false, ICollection<string> keepActionIds = null,
            List<GameAction> removedActions = null)
        {
            int removed = 0;
            int keptFromFlightEntry = 0;
            for (int i = actions.Count - 1; i >= 0; i--)
            {
                var action = actions[i];
                if (action == null)
                    continue;
                if (!string.IsNullOrEmpty(action.RecordingId))
                    continue;
                if (RecalculationEngine.IsSeedType(action.Type))
                    continue;
                // Keep everything before the launch boundary. Exclusive keeps the boundary UT
                // itself (rollout retained on Revert-to-Launch); inclusive drops it (rollout
                // refunded on Revert-to-editor).
                bool keep = inclusive ? action.UT < cutoffUT : action.UT <= cutoffUT;
                if (keep)
                    continue;
                // O2 (owner ruling 2026-10-21): a row the ledger already held when the reverted
                // flight started is not the flight's; a rewind leaves committed future rows
                // later than the launch, and the revert keeps them.
                if (keepActionIds != null && !string.IsNullOrEmpty(action.ActionId)
                    && keepActionIds.Contains(action.ActionId))
                {
                    keptFromFlightEntry++;
                    continue;
                }

                actions.RemoveAt(i);
                removed++;
                removedActions?.Add(action);
            }

            string boundary = inclusive ? "at/after" : "after";
            string keptPart = keepActionIds != null
                ? $", keptFromFlightEntry={keptFromFlightEntry}"
                : ", flightEntryRows=none";
            if (removed > 0)
            {
                BumpStateVersion();
                ParsekLog.Info("Ledger",
                    $"PruneOrphanActionsAfterUT: removed {removed} untagged action(s) {boundary} UT " +
                    $"{cutoffUT.ToString("R", CultureInfo.InvariantCulture)}{keptPart}, total={actions.Count}");
            }
            else
            {
                ParsekLog.Verbose("Ledger",
                    $"PruneOrphanActionsAfterUT: no untagged actions {boundary} UT " +
                    $"{cutoffUT.ToString("R", CultureInfo.InvariantCulture)}{keptPart} (total={actions.Count})");
            }

            return removed;
        }

        /// <summary>
        /// Returns the UT of the most recent untagged (no recording id) vessel rollout spend
        /// (<see cref="GameActionType.FundsSpending"/> with <see cref="FundsSpendingSource.VesselBuild"/>),
        /// or <c>double.NaN</c> when none exists. This is the pad/runway placement UT of the
        /// current uncommitted flight, used by the editor-revert prune as the launch boundary.
        ///
        /// <para>Reliable because the rollout spend is recorded exactly once when the vessel is
        /// placed (KSP's <c>VesselRollout</c> transaction), unlike the vessel's own
        /// <c>launchTime</c>/<c>missionTime</c> which KSP keeps resetting to "now" while the
        /// vessel sits in PRELAUNCH. Committed flights' rollouts carry a recording id and are
        /// excluded, so the untagged set is the in-progress flight(s); the max UT is the current
        /// launch. Returns NaN for free / science-mode vessels that have no rollout spend.</para>
        /// </summary>
        internal static double GetLatestUntaggedVesselBuildUT()
        {
            double latest = double.NaN;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null)
                    continue;
                if (!string.IsNullOrEmpty(a.RecordingId))
                    continue;
                if (a.Type != GameActionType.FundsSpending)
                    continue;
                if (a.FundsSpendingSource != FundsSpendingSource.VesselBuild)
                    continue;
                if (double.IsNaN(latest) || a.UT > latest)
                    latest = a.UT;
            }
            return latest;
        }

        /// <summary>
        /// Remaps every action tagged with <paramref name="oldRecordingId"/> to
        /// <paramref name="newRecordingId"/>. Called by the recording optimizer's merge
        /// pass for EVERY absorbed recording (not only an absorbed tree root): the
        /// absorbed recording leaves the committed list, so any row still tagged with its
        /// id (a KerbalAssignment an optimizer split moved onto the later segment, a
        /// science or funds row earned in that segment) would be orphaned on the next
        /// <see cref="Reconcile"/> after the absorbed recording is removed from the
        /// valid-recording set, and its ActionId lost.
        ///
        /// <para>Remaps every matching action regardless of type or source: any action tagged with the old id has, by
        /// definition, a claim on the same career effect as the absorbed recording;
        /// rewriting the tag to the successor is the correct behaviour for all of
        /// them. Returns the number of actions remapped. Null/empty inputs are a
        /// no-op.</para>
        /// </summary>
        internal static int RetagActionsForRecordingRewrite(string oldRecordingId, string newRecordingId)
        {
            if (string.IsNullOrEmpty(oldRecordingId) || string.IsNullOrEmpty(newRecordingId))
                return 0;
            if (string.Equals(oldRecordingId, newRecordingId, StringComparison.Ordinal))
                return 0;

            int remapped = 0;
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action == null) continue;
                if (!string.Equals(action.RecordingId, oldRecordingId, StringComparison.Ordinal))
                    continue;

                action.RecordingId = newRecordingId;
                remapped++;
            }
            remapped += RetagLostRecordingId(oldRecordingId, newRecordingId, double.NegativeInfinity, null);

            if (remapped > 0)
            {
                BumpStateVersion();
                ParsekLog.Verbose("Ledger",
                    $"RetagActionsForRecordingRewrite: oldRecordingId='{oldRecordingId}', " +
                    $"newRecordingId='{newRecordingId}', remapped={remapped}, total={actions.Count}");
            }

            return remapped;
        }

        /// <summary>
        /// Optimizer-split ledger retag (OPTIMIZER-SPLIT-LEAVES-KERBAL-ROWS-ON-THE-FIRST-SEGMENT):
        /// moves every action tagged with <paramref name="firstRecordingId"/> whose
        /// attribution UT is <c>&gt;= splitUT</c> onto <paramref name="secondRecordingId"/>,
        /// keeping its <see cref="GameAction.ActionId"/>. The predicate IS
        /// <c>RecordingTreeSplitter.ShouldRetagLedgerActionToTip</c> (the Re-Fly split's
        /// step 2.9), so both splits attribute a row to the same side of a cut and the
        /// tombstone guard's mirror (<c>TombstoneAttributionHelper.IsPreRewindAttributedAction</c>)
        /// holds for either. A KerbalAssignment encoding a death is screened by its
        /// EndUT and follows the terminal (and the crew end states
        /// <c>RecordingOptimizer.MoveCrewEndStatesToSecondHalf</c> moves) to the second
        /// half, and its KerbalDeath reputation penalty moves with it wherever the cut
        /// falls (DEATH-REP-PENALTY-CAN-LAND-ACROSS-A-SPLIT-CUT); an Aboard / Unknown row
        /// is screened by its EndUT as well and follows the end-of-flight fate to the
        /// second half (REFLY-MERGED-DEATH-PERMANENT-VIA-SUPERSEDED-CO-ROW); a Recovered
        /// row stays with its boarding UT on the first. Left in place,
        /// the rows stayed on the first segment, where a later re-fly of the second
        /// segment cannot reach them (outside its closure). Row CONTENT is left to the
        /// next load's <c>MigrateKerbalAssignments</c>, which re-derives it under the same
        /// ids. <paramref name="deathLossesFollowCrew"/> is the row side of
        /// <see cref="GameStateStore.RetagEventsForSplitSecondHalf"/>'s: an earlier death's
        /// penalty moves with its captured event, or a later commit would file it twice.
        /// Returns the number of rows moved; <paramref name="deathIntervalsByEndUT"/>
        /// counts the moved rows whose own UT is before the cut.
        /// </summary>
        internal static int RetagActionsForSplitSecondHalf(
            string firstRecordingId, string secondRecordingId, double splitUT,
            out int deathIntervalsByEndUT, bool deathLossesFollowCrew = false)
        {
            deathIntervalsByEndUT = 0;
            if (string.IsNullOrEmpty(firstRecordingId) || string.IsNullOrEmpty(secondRecordingId))
                return 0;
            if (string.Equals(firstRecordingId, secondRecordingId, StringComparison.Ordinal))
                return 0;
            if (double.IsNaN(splitUT) || double.IsInfinity(splitUT))
                return 0;

            // Decide every row against the unmutated ledger first: a KerbalDeath
            // penalty is keyed by its paired death, which must still carry the first
            // half's id when the penalty is read.
            int deathPenaltiesByDeath;
            var toSecond = RecordingTreeSplitter.SelectLedgerActionsForSecondHalf(
                actions, firstRecordingId, splitUT,
                out deathIntervalsByEndUT, out deathPenaltiesByDeath, deathLossesFollowCrew);
            int retagged = 0;
            for (int i = 0; i < toSecond.Count; i++)
            {
                toSecond[i].RecordingId = secondRecordingId;
                retagged++;
            }
            retagged += RetagLostRecordingId(firstRecordingId, secondRecordingId, splitUT, null);

            if (retagged > 0)
                BumpStateVersion();
            ParsekLog.Verbose("Ledger",
                $"RetagActionsForSplitSecondHalf: first='{firstRecordingId}' second='{secondRecordingId}' " +
                $"splitUT={splitUT.ToString("R", CultureInfo.InvariantCulture)} " +
                $"retagged={retagged.ToString(CultureInfo.InvariantCulture)} " +
                $"deathIntervalsByEndUT={deathIntervalsByEndUT.ToString(CultureInfo.InvariantCulture)} " +
                $"deathPenaltiesByDeath={deathPenaltiesByDeath.ToString(CultureInfo.InvariantCulture)} " +
                $"total={actions.Count.ToString(CultureInfo.InvariantCulture)}");
            return retagged;
        }

        /// <summary>
        /// Moves <see cref="GameAction.LostRecordingId"/> of every loss and damage at or after
        /// <paramref name="fromUT"/> with the lost ship's recording, on the same merges and splits
        /// as the owner tag: the piece that holds the ending is the one whose ship was hit.
        /// <paramref name="onMoved"/> sees each row (the Re-Fly split's rollback list). Returns
        /// the number moved; the caller bumps the state version.
        /// </summary>
        internal static int RetagLostRecordingId(
            string oldRecordingId, string newRecordingId, double fromUT, Action<GameAction> onMoved)
        {
            int moved = 0;
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (!(RecoveredRecordingEvidence.IsVesselDestroyedRow(action, oldRecordingId)
                        || RecoveredRecordingEvidence.IsVesselDamagedRow(action, oldRecordingId))
                    || !(action.UT >= fromUT))
                    continue;
                action.LostRecordingId = newRecordingId;
                onMoved?.Invoke(action);
                moved++;
            }
            return moved;
        }

        /// <summary>
        /// Clears <see cref="GameAction.RecordingId"/> on every action tagged to one of
        /// <paramref name="recordingIds"/>, KEEPING the rows. Returns the number cleared.
        /// Null / empty input is a no-op. Called by the conclude path
        /// (<c>SupersedeCommit.ConcludeRetiredProvisional</c>); the Re-Fly discard paths remove
        /// the attempt's rows instead (<see cref="RemoveActionsForRecordings"/>).
        /// <para>
        /// This is the retire-time tag re-home. It exists because
        /// <see cref="GameAction.RecordingId"/> is NOT cosmetic: it is the tombstone
        /// scoping key at merge (<c>TombstoneAttributionHelper.InSupersedeScope</c> is a
        /// bare subtree-id containment test with no UT guard of its own — the write-set's
        /// pre-rewind screen is a separate term,
        /// <c>TombstoneAttributionHelper.IsPreRewindAttributedAction</c>, and it protects
        /// only rows earned BEFORE the rewind point — and FundsEarning /
        /// ScienceEarning are tombstone-eligible). A row left tagged to a recording that
        /// has been retired or discarded is therefore worse than untidy — the id can be
        /// swept into a supersede subtree and the real payout tombstoned away. Clearing
        /// the tag preserves the career effect while dropping the dead attribution, the
        /// same SHAPE
        /// <see cref="PreserveIrreversibleLiveGameplayOnDiscard"/> produces (recordingId
        /// cleared, row kept).
        /// </para>
        /// <para>
        /// An untagged row stays out of <see cref="PruneOrphanActionsAfterUT"/>'s reach for
        /// every flight that starts after it: the revert prune keeps the rows the reverted
        /// flight's entry already held (owner ruling O2). The same holds for the discard
        /// re-home and the failed-load keep (O3) that also clear tags.
        /// </para>
        /// </summary>
        internal static int ClearRecordingTagForRecordings(ICollection<string> recordingIds)
        {
            if (recordingIds == null || recordingIds.Count == 0)
                return 0;

            int cleared = 0;
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action == null) continue;
                if (string.IsNullOrEmpty(action.RecordingId)) continue;
                if (!recordingIds.Contains(action.RecordingId)) continue;

                action.RecordingId = null;
                action.NoteFlightGone();
                cleared++;
            }

            if (cleared > 0)
            {
                BumpStateVersion();
                ParsekLog.Info("Ledger",
                    $"ClearRecordingTagForRecordings: cleared={cleared} " +
                    $"recordingIds={recordingIds.Count} total={actions.Count} " +
                    "— rows KEPT, attribution dropped so a retired id cannot scope a tombstone");
            }

            return cleared;
        }

        /// <summary>
        /// Single-id convenience wrapper over
        /// <see cref="ClearRecordingTagForRecordings"/>.
        /// </summary>
        internal static int ClearRecordingTagForRecording(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return 0;
            return ClearRecordingTagForRecordings(
                new[] { recordingId });
        }

        /// <summary>
        /// Removes every row <paramref name="predicate"/> matches and returns them, in ledger
        /// order. Bumps the state version once when anything was removed. Used by the live-only
        /// income drop (design 3.15 step 9).
        /// </summary>
        internal static List<GameAction> RemoveWhere(Func<GameAction, bool> predicate, string context)
        {
            var removed = new List<GameAction>();
            if (predicate == null)
                return removed;
            for (int i = 0; i < actions.Count; i++)
            {
                if (actions[i] != null && predicate(actions[i]))
                    removed.Add(actions[i]);
            }
            if (removed.Count == 0)
                return removed;
            var gone = new HashSet<GameAction>(removed);
            actions.RemoveAll(a => a != null && gone.Contains(a));
            BumpStateVersion();
            ParsekLog.Verbose("Ledger",
                $"RemoveWhere ({context ?? "?"}): removed {removed.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"row(s), total={actions.Count.ToString(CultureInfo.InvariantCulture)}");
            return removed;
        }

        /// <summary>
        /// Removes the action at the given index. Used by maintenance passes that
        /// already iterated <see cref="Actions"/> to identify rows to drop (see
        /// <see cref="LedgerRolloutAdoption.RepairDuplicateRolloutActions"/>).
        /// Out-of-range indices are a silent no-op so callers do not have to gate
        /// their own removeAt callback. Bumps <see cref="StateVersion"/> when a
        /// row is actually removed so ELS consumers rebuild their cache.
        /// </summary>
        internal static void RemoveActionAt(int index)
        {
            if (index < 0 || index >= actions.Count) return;
            actions.RemoveAt(index);
            BumpStateVersion();
        }

        /// <summary>
        /// Repairs the loaded ledger by collapsing near-duplicate
        /// VesselRollout actions that point at the same logical rollout
        /// (same PID-or-vessel+site, same cost, UT within
        /// <see cref="LedgerRolloutAdoption.RolloutDuplicateWindowSeconds"/>).
        /// Already-corrupt saves written before the
        /// <c>OnVesselRolloutSpending</c> dedup gate landed contain pairs of
        /// rollout actions that represent the same charge — see the production
        /// repro at <c>logs/2026-05-01_2208_investigate/parsek/GameState/ledger.pgld</c>
        /// where two rollout rows for pid 3442693372 (vessel 'R1', cost 8320.001)
        /// landed ~40 ms apart because the player reverted mid-flight and
        /// re-launched. Returns the number of rows removed; emits a single INFO
        /// log line per dedup. Idempotent — running it on a healthy ledger is
        /// a no-op.
        ///
        /// <para>Also handles the adopted+unadopted scenario flagged in the
        /// follow-up to PR #711: a recording adopts the original launch's
        /// rollout (clearing its DedupKey), the player reverts and relaunches,
        /// and a fresh unadopted row lands beside it. The adopted row carries
        /// no DedupKey so its rollout context must be sourced from the
        /// associated recording — that lookup is delegated to
        /// <see cref="RecordingStore.FindRecordingById"/> via the resolver
        /// below. The adopted row always wins the cluster.</para>
        /// </summary>
        internal static int RepairDuplicateRolloutActions()
        {
            int removed = LedgerRolloutAdoption.RepairDuplicateRolloutActions(
                actions,
                RemoveActionAt,
                ResolveAdoptedRolloutContext);

            if (removed > 0)
            {
                ParsekLog.Info("Ledger",
                    $"RepairDuplicateRolloutActions: collapsed {removed} duplicate " +
                    $"VesselRollout action(s); ledger total now {actions.Count}");
            }

            return removed;
        }

        /// <summary>
        /// Resolver wired into <see cref="LedgerRolloutAdoption.RepairDuplicateRolloutActions"/>
        /// for adopted rollout rows — adopted rows have no DedupKey so the
        /// rollout-adoption context (PID/vessel/site) must come from the
        /// recording the row was adopted into. Returns a default-zero
        /// context when no recording can be found, which the repair pass
        /// treats as "cannot match" and skips the row.
        /// </summary>
        private static LedgerRolloutAdoption.RolloutAdoptionContext ResolveAdoptedRolloutContext(string recordingId)
        {
            var rec = RecordingStore.FindRecordingById(recordingId);
            if (rec == null)
                return default(LedgerRolloutAdoption.RolloutAdoptionContext);
            return LedgerRolloutAdoption.CreateRolloutAdoptionContext(rec);
        }

        /// <summary>Clears all actions from the in-memory ledger.</summary>
        internal static void Clear()
        {
            int count = actions.Count;
            actions.Clear();
            if (count > 0)
                BumpStateVersion();
            ParsekLog.Verbose("Ledger", $"Cleared ledger: removed={count}");
        }

        // ================================================================
        // File I/O
        // ================================================================

        /// <summary>
        /// Builds the <c>LEDGER</c> node the ledger file and the save's <c>GAME_STATE</c> node
        /// both carry: version, recording schema generation, every action and the pre-ledger
        /// progress seed.
        /// </summary>
        internal static ConfigNode BuildSaveNode()
        {
            if (heldUnreadableLedgerNode != null)
            {
                int sessionRows = 0;
                for (int i = 0; i < actions.Count; i++)
                {
                    if (actions[i] != null && !RecalculationEngine.IsSeedType(actions[i].Type))
                        sessionRows++;
                }
                if (sessionRows > 0)
                    ParsekLog.WarnRateLimited("Ledger", "held-ledger-drops-session-rows",
                        $"Ledger is held unreadable; {sessionRows.ToString(CultureInfo.InvariantCulture)} " +
                        "row(s) made this session are not saved (the held ledger is written back unchanged)");
                return heldUnreadableLedgerNode.CreateCopy();
            }

            var root = new ConfigNode(RootNodeName);
            root.AddValue(VersionKey, CurrentLedgerVersion.ToString(CultureInfo.InvariantCulture));
            root.AddValue(SchemaGenerationKey,
                RecordingStore.CurrentRecordingSchemaGeneration.ToString(CultureInfo.InvariantCulture));

            for (int i = 0; i < actions.Count; i++)
            {
                actions[i].SerializeInto(root);
            }
            // Rows this build could not read go back out untouched, so a save made by a
            // newer build loses nothing when an older one re-saves it.
            for (int i = 0; i < unreadableActionNodes.Count; i++)
                root.AddNode(unreadableActionNodes[i].CreateCopy());

            // Additive child node: a build that predates it reads only GAME_ACTION
            // nodes, so the ledger version does not change.
            progressSeed.SerializeInto(root);
            contractAdoption.SerializeInto(root);
            subjectSeed.SerializeInto(root);
            for (int i = 0; i < gapTakeovers.Count; i++)
                gapTakeovers[i].SerializeInto(root);
            // Additive keys (design 3.15 step 5): the take-back era and the timeline breaks.
            StockShadowTakeBack.SaveInto(root);
            // Additive keys: when the allow-negative-currency setting changed.
            CareerSettingsLock.SaveInto(root);
            return root;
        }

        /// <summary>
        /// Serializes all in-memory actions to a ConfigNode file using safe-write (.tmp + rename).
        /// Returns true on success.
        /// </summary>
        internal static bool SaveToFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                ParsekLog.Warn("Ledger", "SaveToFile called with null/empty path");
                return false;
            }

            try
            {
                return WriteSaveNode(BuildSaveNode(), path);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Ledger", $"Failed to save ledger to '{path}': {ex.Message}");
                return false;
            }
        }

        /// <summary>Writes a built <c>LEDGER</c> node to the ledger file (the mirror).</summary>
        internal static bool WriteSaveNode(ConfigNode root, string path)
        {
            if (root == null || string.IsNullOrEmpty(path))
            {
                ParsekLog.Warn("Ledger", "WriteSaveNode called with a null node or an empty path");
                return false;
            }

            try
            {
                SafeWriteConfigNode(root, path);

                ParsekLog.Verbose("Ledger",
                    $"Saved ledger to '{path}': version={CurrentLedgerVersion}, actions={actions.Count}");
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Ledger", $"Failed to save ledger to '{path}': {ex.Message}");
                return false;
            }
        }

        internal static void ClearForFailedLoad()
        {
            ClearLoadedState("failed-load");
        }

        /// <summary>
        /// Starts the ledger empty for a save with no Parsek data (the cold load's fresh start,
        /// <c>ParsekScenario.ColdGameStateSource.FreshStart</c>): the same clear as a failed
        /// load, every save-level fact included (the progress seed, the contract adoption
        /// marker, the subject seed), so each is captured again from the loaded save, but
        /// logged as a fresh start.
        /// </summary>
        internal static void ClearForFreshStart()
        {
            ClearLoadedState("fresh-start");
            ParsekLog.Verbose("Ledger",
                "Ledger cleared for a fresh start (the save has no Parsek data): no rows; the progress seed, " +
                "the contract adoption marker and the subject seed are captured again from this save");
        }

        // Every save-scoped ledger fact a load replaces; sourceLabel names why in the
        // dependents' log lines.
        private static void ClearLoadedState(string sourceLabel)
        {
            actions.Clear();
            unreadableActionNodes = new List<ConfigNode>();
            heldUnreadableLedgerNode = null;
            progressSeed = PreLedgerProgressSeed.NotCaptured;
            contractAdoption = PreLedgerContractAdoption.NotCaptured;
            subjectSeed = PreLedgerSubjectSeed.NotCaptured;
            gapTakeovers = new List<GapTakeoverRecord>();
            StockShadowTakeBack.LoadFrom(null, sourceLabel);
            CareerSettingsLock.LoadFrom(null, sourceLabel);
            BumpStateVersion();
        }

        /// <summary>
        /// Deserializes all actions from a ConfigNode file, replacing the in-memory list.
        /// Returns true on success. On failure, the in-memory list is cleared.
        /// </summary>
        internal static bool LoadFromFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                ParsekLog.Warn("Ledger", "LoadFromFile called with null/empty path");
                ClearForFailedLoad();
                return false;
            }

            // A crash between SaveToFile's temp write and its swap leaves '<path>.tmp' beside
            // the previous ledger; the load reads the previous ledger, so the residue goes.
            FileIOUtils.SweepStaleSafeWriteTemp(path, "Ledger");

            if (!File.Exists(path))
            {
                ParsekLog.Verbose("Ledger", $"Ledger file not found at '{path}', starting with empty ledger");
                ClearForFailedLoad();
                return true;
            }

            ConfigNode loaded;
            try
            {
                // ConfigNode.Load returns a node containing the file contents directly.
                // The root node name from Save becomes the loaded node's name.
                loaded = ConfigNode.Load(path);
            }
            catch (Exception ex)
            {
                // Nothing was read, so there is no node to hold.
                ParsekLog.Warn("Ledger", $"Failed to load ledger from '{path}': {ex.Message}");
                ClearForFailedLoad();
                return false;
            }
            if (loaded == null)
            {
                ParsekLog.Warn("Ledger", $"ConfigNode.Load returned null for '{path}', corrupt file?");
                ClearForFailedLoad();
                return false;
            }

            return LoadFromNodeOrHold(loaded, "Ledger file '" + path + "'", path);
        }

        /// <summary>
        /// Replaces the in-memory ledger with a save's <c>GAME_STATE/LEDGER</c> node, with the
        /// same version gate as <see cref="LoadFromFile"/>: a pre-1.0 version starts with an
        /// empty ledger, a node this build cannot read is held verbatim
        /// (<see cref="IsHeldUnreadable"/>). Returns true when the rows loaded.
        /// </summary>
        internal static bool LoadFromNode(ConfigNode ledgerNode)
        {
            if (ledgerNode == null)
            {
                ParsekLog.Warn("Ledger", "LoadFromNode called with a null node");
                ClearForFailedLoad();
                return false;
            }

            return LoadFromNodeOrHold(ledgerNode, "Ledger node in the save's GAME_STATE", "GAME_STATE/LEDGER");
        }

        /// <summary>
        /// Runs the load; a node whose read throws partway is held verbatim like a newer one
        /// (never cleared), so the next save writes the save's rows back instead of an empty
        /// ledger.
        /// </summary>
        private static bool LoadFromNodeOrHold(ConfigNode loaded, string sourceDescription, string sourceLabel)
        {
            try
            {
                return LoadFromNodeCore(loaded, sourceDescription, sourceLabel);
            }
            catch (Exception ex)
            {
                HoldUnreadableLedger(loaded,
                    $"{sourceDescription} could not be read ({ex.GetType().Name}: {ex.Message})");
                return false;
            }
        }

        private static bool LoadFromNodeCore(ConfigNode loaded, string sourceDescription, string sourceLabel)
        {
            // A hold belongs to the load that set it: every load decides afresh, so a readable
            // ledger loaded after a held one (another save, same process) is never shadowed by it.
            heldUnreadableLedgerNode = null;
            string versionStr = loaded.GetValue(VersionKey);
            string schemaGenerationStr = loaded.GetValue(SchemaGenerationKey);
            int schemaGeneration = 0;
            bool generationCurrent = schemaGenerationStr != null
                && int.TryParse(schemaGenerationStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out schemaGeneration)
                && schemaGeneration == RecordingStore.CurrentRecordingSchemaGeneration;

            int? storedVersion = SaveFormat.ParseStored(versionStr);
            SaveFormatClass versionClass = SaveFormat.Ledger.Classify(storedVersion);
            string currentLabel = SaveFormat.Ledger.Current.ToString(CultureInfo.InvariantCulture);
            switch (versionClass)
            {
                case SaveFormatClass.Missing:
                case SaveFormatClass.PreBaseline:
                    // Every ledger writer, alpha builds included, stamps a version (the 1.0
                    // baseline kept the alpha number, 0), so rows under a missing or unparseable
                    // version are a damaged node, not an alpha ledger: held, never wiped. An
                    // explicit pre-baseline number, or a missing version with no rows, is
                    // pre-1.0 data and starts fresh (design-save-format-policy.md 3).
                    if (versionClass == SaveFormatClass.Missing && loaded.HasNode(ActionNodeName))
                    {
                        HoldUnreadableLedger(loaded,
                            $"{sourceDescription} has rows but a missing or unreadable version='{versionStr ?? "(missing)"}' " +
                            $"(current={currentLabel})");
                        return false;
                    }
                    // Pre-1.0 ledger: best effort is a fresh ledger.
                    ParsekLog.Info("Ledger",
                        $"{sourceDescription} has a pre-1.0 version='{versionStr ?? "(missing)"}' " +
                        $"(current={currentLabel}); starting with empty ledger");
                    ClearForFailedLoad();
                    return false;
                case SaveFormatClass.Newer:
                    HoldUnreadableLedger(loaded,
                        $"{sourceDescription} was written by a newer Parsek: version={versionStr} > current={currentLabel}");
                    return false;
                case SaveFormatClass.Upgradable:
                    // The steps rewrite a copy; a failed upgrade holds the node as loaded.
                    ConfigNode upgraded = loaded.CreateCopy();
                    if (!SaveFormat.TryUpgradeNode(SaveFormat.Ledger, storedVersion.Value, upgraded, sourceLabel,
                            out string upgradeFailure))
                    {
                        HoldUnreadableLedger(loaded,
                            $"{sourceDescription} version={versionStr} could not be upgraded to {currentLabel} ({upgradeFailure})");
                        return false;
                    }
                    loaded = upgraded;
                    break;
            }
            int version = SaveFormat.Ledger.Current;

            // The ledger's format is its version. A row carries no recording schema, so a ledger
            // stamped with another recording schema generation loads (owner ruling 2026-10-21,
            // GC3-LEDGER-GENERATION-GATE-DROPS-ROWS); rows of recordings that did not load are kept
            // by the reconcile when their trees are held inert (InertRecordingTrees).
            if (!generationCurrent)
                ParsekLog.Info("Ledger",
                    $"{sourceDescription} carries recording schema generation '{schemaGenerationStr ?? "(missing)"}' " +
                    $"(current={RecordingStore.CurrentRecordingSchemaGeneration.ToString(CultureInfo.InvariantCulture)}); " +
                    "ledger version matches, loaded anyway");

            // Deserialize actions
            var newActions = new List<GameAction>();
            var newUnreadable = new List<ConfigNode>();
            ConfigNode[] actionNodes = loaded.GetNodes(ActionNodeName);
            int parseErrors = 0;
            int unreadableRows = 0;
            int reservedTypeRows = 0;

            for (int i = 0; i < actionNodes.Length; i++)
            {
                try
                {
                    string unreadableReason = GameAction.ClassifyUnreadableActionNode(actionNodes[i], out _);
                    if (unreadableReason == GameAction.ReservedTypeReason)
                    {
                        // A reserved supply-route id: no build writes one, so the row is kept
                        // verbatim like any unreadable row; one summary line counts them.
                        reservedTypeRows++;
                        newUnreadable.Add(actionNodes[i].CreateCopy());
                        continue;
                    }
                    if (unreadableReason != null)
                    {
                        unreadableRows++;
                        newUnreadable.Add(actionNodes[i].CreateCopy());
                        ParsekLog.Warn("Ledger",
                            $"Kept unreadable action at index {i.ToString(CultureInfo.InvariantCulture)} verbatim: " +
                            $"reason={unreadableReason} type='{actionNodes[i].GetValue("type") ?? "(missing)"}' " +
                            $"ut='{actionNodes[i].GetValue("ut") ?? "(missing)"}'; not recalculated, written back on save");
                        continue;
                    }
                    var action = GameAction.DeserializeFrom(actionNodes[i]);
                    newActions.Add(action);
                }
                catch (Exception ex)
                {
                    parseErrors++;
                    newUnreadable.Add(actionNodes[i].CreateCopy());
                    ParsekLog.Warn("Ledger",
                        $"Failed to deserialize action at index {i}: {ex.Message}; kept verbatim, written back on save");
                }
            }

            actions = newActions;
            unreadableActionNodes = newUnreadable;
            LoadFaultAfterRowsForTesting?.Invoke(loaded);
            progressSeed = PreLedgerProgressSeed.LoadFrom(loaded, out int seedMalformed);
            contractAdoption = PreLedgerContractAdoption.LoadFrom(loaded, out int adoptionMalformed);
            if (adoptionMalformed > 0)
                ParsekLog.Warn("Ledger",
                    $"Contract adoption marker in '{sourceLabel}' had " +
                    $"{adoptionMalformed.ToString(CultureInfo.InvariantCulture)} unreadable value(s); " +
                    $"marker={contractAdoption.FormatSummary()}");
            subjectSeed = PreLedgerSubjectSeed.LoadFrom(loaded, out int subjectSeedMalformed);
            gapTakeovers = GapTakeoverRecord.LoadFrom(loaded, out int gapMalformed);
            if (gapMalformed > 0)
                ParsekLog.Warn("Ledger",
                    $"Uninstall gap takeovers in '{sourceLabel}': " +
                    $"{gapMalformed.ToString(CultureInfo.InvariantCulture)} unreadable record(s) dropped; " +
                    $"kept={gapTakeovers.Count.ToString(CultureInfo.InvariantCulture)}");
            StockShadowTakeBack.LoadFrom(loaded, sourceLabel);
            CareerSettingsLock.LoadFrom(loaded, sourceLabel);
            BumpStateVersion();
            ParsekLog.Verbose("Ledger",
                $"Loaded ledger from '{sourceLabel}': version={version}, actions={actions.Count}, " +
                $"parseErrors={parseErrors} unreadableRows={unreadableRows} keptVerbatim={unreadableActionNodes.Count}");
            if (reservedTypeRows > 0)
            {
                ParsekLog.Info("Ledger",
                    $"Kept {reservedTypeRows.ToString(CultureInfo.InvariantCulture)} row(s) of reserved " +
                    $"supply-route types verbatim from '{sourceLabel}'; not recalculated, written back on save");
            }
            if (seedMalformed > 0)
            {
                ParsekLog.Warn("Ledger",
                    $"Pre-ledger progress seed in '{sourceLabel}' had " +
                    $"{seedMalformed.ToString(CultureInfo.InvariantCulture)} unreadable entries (dropped); " +
                    $"seed={progressSeed.FormatSummary()}");
            }
            else
            {
                ParsekLog.Verbose("Ledger",
                    $"Loaded pre-ledger progress seed: {progressSeed.FormatSummary()}");
            }
            if (subjectSeedMalformed > 0)
            {
                ParsekLog.Warn("Ledger",
                    $"Pre-ledger subject seed in '{sourceLabel}' had " +
                    $"{subjectSeedMalformed.ToString(CultureInfo.InvariantCulture)} unreadable entries (dropped); " +
                    $"seed={subjectSeed.FormatSummary()}");
            }
            else
            {
                ParsekLog.Verbose("Ledger",
                    $"Loaded pre-ledger subject seed: {subjectSeed.FormatSummary()}");
            }
            return true;
        }

        /// <summary>
        /// Holds a ledger node this build cannot read: the in-memory ledger is emptied and the node
        /// (as loaded, a fresh copy) is what every later save writes back. One Warn.
        /// </summary>
        private static void HoldUnreadableLedger(ConfigNode loaded, string why)
        {
            ClearForFailedLoad();
            heldUnreadableLedgerNode = loaded.CreateCopy();
            ParsekLog.Warn("Ledger",
                $"{why}; held verbatim ({loaded.GetNodes(ActionNodeName).Length.ToString(CultureInfo.InvariantCulture)} row(s)), " +
                "nothing loaded from it, written back unchanged on save; KSP funds, science and reputation " +
                "are not patched from the ledger this session");
        }

        // ================================================================
        // Reconciliation
        // ================================================================

        /// <summary>
        /// Prunes the in-memory ledger against the current save state:
        /// - Earning and spending actions tagged with a RecordingId NOT in validRecordingIds
        ///   are removed (null-tagged earnings/spendings are career-level and survive the
        ///   recording-set check — e.g. milestones achieved at recovery or KSC-side
        ///   purchases).
        /// - Spending actions and contract lifecycle rows whose UT is strictly after maxUT
        ///   are removed unless <paramref name="preserveFutureTimelineActions"/> is true.
        ///   Current-UT load/replay paths preserve future committed rows and let the
        ///   recalculation cutoff filter their live effects until the game clock catches up.
        /// Earnings and spendings are classified by <see cref="RecalculationEngine.IsEarningType"/>
        /// and <see cref="RecalculationEngine.IsSpendingType"/>.
        /// FundsInitial actions are always kept.
        /// </summary>
        internal static void Reconcile(
            HashSet<string> validRecordingIds,
            double maxUT,
            bool preserveFutureTimelineActions = false)
        {
            if (validRecordingIds == null)
            {
                ParsekLog.Warn("Ledger", "Reconcile called with null validRecordingIds, skipping");
                return;
            }

            int before = actions.Count;
            int prunedEarnings = 0;
            int prunedSpendings = 0;
            int prunedSpendingsByRecordingId = 0;
            int prunedContractLifecycle = 0;
            int prunedOther = 0;
            int kept = 0;

            var surviving = new List<GameAction>(actions.Count);

            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];

                // Seed actions are always kept — they're immutable initial balances, not earnings or spendings
                if (action.Type == GameActionType.FundsInitial ||
                    action.Type == GameActionType.ScienceInitial ||
                    action.Type == GameActionType.ReputationInitial)
                {
                    surviving.Add(action);
                    kept++;
                    continue;
                }

                // Contract lifecycle rows consume slots and/or resolve accepted
                // contracts. Keep them as a timeline-consistent group before the
                // generic earning/spending branches so a future accept cannot be
                // pruned while its future completion survives as an earning.
                if (IsContractLifecycleType(action.Type))
                {
                    if (!preserveFutureTimelineActions && action.UT > maxUT)
                    {
                        IncrementContractLifecyclePrunedCounter(action.Type,
                            ref prunedEarnings,
                            ref prunedSpendings,
                            ref prunedOther);
                        prunedContractLifecycle++;
                        ParsekLog.Verbose("Ledger",
                            $"Pruned contract lifecycle: type={action.Type}, " +
                            $"contractId='{action.ContractId ?? "(null)"}', " +
                            $"UT={action.UT.ToString("R", CultureInfo.InvariantCulture)} > " +
                            $"maxUT={maxUT.ToString("R", CultureInfo.InvariantCulture)}, " +
                            $"recordingId='{action.RecordingId ?? "(null)"}'");
                    }
                    else if (action.RecordingId != null && !validRecordingIds.Contains(action.RecordingId))
                    {
                        IncrementContractLifecyclePrunedCounter(action.Type,
                            ref prunedEarnings,
                            ref prunedSpendingsByRecordingId,
                            ref prunedOther);
                        prunedContractLifecycle++;
                        ParsekLog.Verbose("Ledger",
                            $"Pruned contract lifecycle: type={action.Type}, " +
                            $"contractId='{action.ContractId ?? "(null)"}', " +
                            $"recordingId='{action.RecordingId}' not in validRecordingIds, " +
                            $"UT={action.UT.ToString("R", CultureInfo.InvariantCulture)}");
                    }
                    else
                    {
                        surviving.Add(action);
                        kept++;
                    }
                    continue;
                }

                // Earning actions: classified by type, validated by recordingId.
                // Null recordingId is valid for KSC spending actions (milestones achieved
                // outside any recording, e.g. FirstCrewToSurvive at recovery).
                if (RecalculationEngine.IsEarningType(action.Type))
                {
                    if (action.RecordingId == null || validRecordingIds.Contains(action.RecordingId))
                    {
                        surviving.Add(action);
                        kept++;
                    }
                    else
                    {
                        prunedEarnings++;
                        ParsekLog.Verbose("Ledger",
                            $"Pruned earning: type={action.Type}, " +
                            $"recordingId='{action.RecordingId}' not in validRecordingIds, " +
                            $"UT={action.UT.ToString("R", CultureInfo.InvariantCulture)}");
                    }
                    continue;
                }

                // Spending actions: classified by type, pruned by UT and by recordingId.
                // Null recordingId is valid for KSC-scope career spendings (part purchases,
                // tech unlocks, facility upgrades, kerbal hires, contract accept/fail/cancel)
                // and always survives the recordingId check — they're KSC-scope career
                // spendings that outlive any individual recording.
                if (RecalculationEngine.IsSpendingType(action.Type))
                {
                    if (!preserveFutureTimelineActions && action.UT > maxUT)
                    {
                        prunedSpendings++;
                        ParsekLog.Verbose("Ledger",
                            $"Pruned spending: type={action.Type}, " +
                            $"UT={action.UT.ToString("R", CultureInfo.InvariantCulture)} > " +
                            $"maxUT={maxUT.ToString("R", CultureInfo.InvariantCulture)}, " +
                            $"recordingId='{action.RecordingId ?? "(null)"}'");
                    }
                    else if (action.RecordingId != null && !validRecordingIds.Contains(action.RecordingId))
                    {
                        prunedSpendingsByRecordingId++;
                        ParsekLog.Verbose("Ledger",
                            $"Pruned spending: type={action.Type}, " +
                            $"recordingId='{action.RecordingId}' not in validRecordingIds, " +
                            $"UT={action.UT.ToString("R", CultureInfo.InvariantCulture)}");
                    }
                    else
                    {
                        surviving.Add(action);
                        kept++;
                    }
                    continue;
                }

                // Other action types (e.g. KerbalAssignment, etc.)
                // that are neither earning nor spending: keep if recordingId is valid
                // or if they have no recordingId and UT is within range
                if (action.RecordingId != null)
                {
                    if (validRecordingIds.Contains(action.RecordingId))
                    {
                        surviving.Add(action);
                        kept++;
                    }
                    else
                    {
                        prunedOther++;
                        ParsekLog.Verbose("Ledger",
                            $"Pruned other: type={action.Type}, " +
                            $"recordingId='{action.RecordingId}' not in validRecordingIds, " +
                            $"UT={action.UT.ToString("R", CultureInfo.InvariantCulture)}");
                    }
                }
                else if (preserveFutureTimelineActions || action.UT <= maxUT)
                {
                    surviving.Add(action);
                    kept++;
                }
                else
                {
                    prunedOther++;
                    ParsekLog.Verbose("Ledger",
                        $"Pruned other: type={action.Type}, " +
                        $"recordingId=(null), " +
                        $"UT={action.UT.ToString("R", CultureInfo.InvariantCulture)} > " +
                        $"maxUT={maxUT.ToString("R", CultureInfo.InvariantCulture)}");
                }
            }

            actions = surviving;
            if (before != actions.Count)
                BumpStateVersion();

            ParsekLog.Info("Ledger",
                $"Reconcile complete: before={before}, kept={kept}, " +
                $"prunedEarnings={prunedEarnings}, prunedSpendings={prunedSpendings}, " +
                $"prunedSpendingsByRecordingId={prunedSpendingsByRecordingId}, " +
                $"prunedContractLifecycle={prunedContractLifecycle}, " +
                $"prunedOther={prunedOther}, " +
                $"maxUT={maxUT.ToString("R", CultureInfo.InvariantCulture)}, " +
                $"preserveFutureTimelineActions={preserveFutureTimelineActions}, " +
                $"validRecordingIds={validRecordingIds.Count}");
        }

        private static bool IsContractLifecycleType(GameActionType type)
        {
            return type == GameActionType.ContractAccept
                || type == GameActionType.ContractComplete
                || type == GameActionType.ContractParameterComplete
                || type == GameActionType.ContractFail
                || type == GameActionType.ContractCancel;
        }

        private static void IncrementContractLifecyclePrunedCounter(
            GameActionType type,
            ref int prunedEarnings,
            ref int prunedSpendings,
            ref int prunedOther)
        {
            if (type == GameActionType.ContractComplete
                || type == GameActionType.ContractParameterComplete)
                prunedEarnings++;
            else if (type == GameActionType.ContractFail
                || type == GameActionType.ContractCancel)
                prunedSpendings++;
            else
                prunedOther++;
        }

        // ================================================================
        // Path resolution
        // ================================================================

        /// <summary>
        /// Resolves the full filesystem path to the ledger file for the current save.
        /// Returns null if the KSP context is not available.
        /// </summary>
        internal static string GetLedgerPath()
        {
            string dir = RecordingPaths.EnsureGameStateDirectory();
            if (dir == null)
            {
                ParsekLog.Warn("Ledger", "GetLedgerPath: could not resolve game state directory");
                return null;
            }

            return RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildLedgerRelativePath());
        }

        // ================================================================
        // Seeding
        // ================================================================

        private static string FormatParsekStartSuffix(double parsekStartUT)
        {
            return double.IsNaN(parsekStartUT)
                ? ""
                : ", parsekStartUT=" + parsekStartUT.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>A finite, non-negative seed start UT, else NaN (none recorded).</summary>
        internal static double SanitizeParsekStartUT(double ut)
        {
            return double.IsNaN(ut) || double.IsInfinity(ut) || ut < 0.0 ? double.NaN : ut;
        }

        /// <summary>
        /// Creates a FundsInitial action if none exists in the current ledger.
        /// Called once when Parsek first initializes on a career save.
        /// The seed is immutable — subsequent calls are no-ops.
        /// </summary>
        /// <param name="parsekStartUT">The game UT of this first read (<see cref="GameAction.ParsekStartUT"/>);
        /// NaN records none.</param>
        internal static void SeedInitialFunds(double initialFunds, double parsekStartUT = double.NaN)
        {
            // Check if a FundsInitial action already exists
            for (int i = 0; i < actions.Count; i++)
            {
                if (actions[i].Type == GameActionType.FundsInitial)
                {
                    // A CONFIRMED zero (read off a loaded Funding with no funds history) is
                    // a real career start, not a stale seed: repairing it from a later
                    // pool would fold every earning since into UT0.
                    if (actions[i].InitialFundsConfirmedZero)
                    {
                        ParsekLog.Verbose("Ledger",
                            $"SeedInitialFunds: FundsInitial is a confirmed zero, ignoring new seed " +
                            $"amount={initialFunds.ToString("R", CultureInfo.InvariantCulture)}");
                        return;
                    }

                    // Update a stale 0-value seed: during a previous load, the seed may
                    // have been created with 0 before KSP populated Funding.Instance.
                    if (actions[i].InitialFunds == 0.0 && initialFunds != 0.0)
                    {
                        actions[i].InitialFunds = initialFunds;
                        // MUST bump: this repair path MUTATES a row's value, and the
                        // FundsInitial seed is the base of every running funds balance
                        // the reconstruction computes. Readers cache derived values
                        // against StateVersion - EffectiveState.ComputeELS,
                        // SupersedeCommit's world-action safety cache, and
                        // ParsekKSC.GetNextKscLedgerActionUTAfter's scan - so a repair
                        // that does not bump leaves them serving answers built on the 0
                        // seed this call just replaced. Same stale-cache class as the
                        // truncate mutator below.
                        BumpStateVersion();
                        ParsekLog.Info("Ledger",
                            $"SeedInitialFunds: updated stale 0-value seed to {initialFunds.ToString("R", CultureInfo.InvariantCulture)}, " +
                            $"stateVersion={StateVersion.ToString(CultureInfo.InvariantCulture)}");
                        return;
                    }

                    ParsekLog.Verbose("Ledger",
                        $"SeedInitialFunds: FundsInitial already exists (amount={actions[i].InitialFunds.ToString("R", CultureInfo.InvariantCulture)}), " +
                        $"ignoring new seed amount={initialFunds.ToString("R", CultureInfo.InvariantCulture)}");
                    return;
                }
            }

            var seed = new GameAction
            {
                UT = 0.0,
                Type = GameActionType.FundsInitial,
                InitialFunds = initialFunds,
                ParsekStartUT = SanitizeParsekStartUT(parsekStartUT)
            };

            actions.Add(seed);
            BumpStateVersion();
            ParsekLog.Info("Ledger",
                $"Seeded initial funds: amount={initialFunds.ToString("R", CultureInfo.InvariantCulture)}, total={actions.Count}" +
                FormatParsekStartSuffix(seed.ParsekStartUT));
        }

        /// <summary>
        /// Seeds (or confirms an existing legacy 0-value) FundsInitial as a CONFIRMED zero:
        /// the caller read 0 off a Funding singleton whose OnLoad has run and found no funds
        /// history in the ledger (KSP-SETTINGS-AUDIT S4, a StartingFunds = 0 career). A
        /// non-zero seed is left untouched.
        /// </summary>
        internal static void SeedConfirmedZeroFunds(double parsekStartUT = double.NaN)
        {
            for (int i = 0; i < actions.Count; i++)
            {
                var existing = actions[i];
                if (existing.Type != GameActionType.FundsInitial)
                    continue;

                if (existing.InitialFunds != 0.0 || existing.InitialFundsConfirmedZero)
                {
                    ParsekLog.Verbose("Ledger",
                        $"SeedConfirmedZeroFunds: FundsInitial already settled " +
                        $"(amount={existing.InitialFunds.ToString("R", CultureInfo.InvariantCulture)}, " +
                        $"confirmedZero={existing.InitialFundsConfirmedZero}) - no change");
                    return;
                }

                existing.InitialFundsConfirmedZero = true;
                BumpStateVersion();
                ParsekLog.Info("Ledger",
                    "SeedConfirmedZeroFunds: confirmed the existing 0-value FundsInitial " +
                    "(Funding loaded at 0, no funds history)");
                return;
            }

            actions.Add(new GameAction
            {
                UT = 0.0,
                Type = GameActionType.FundsInitial,
                InitialFunds = 0.0,
                InitialFundsConfirmedZero = true,
                ParsekStartUT = SanitizeParsekStartUT(parsekStartUT)
            });
            BumpStateVersion();
            ParsekLog.Info("Ledger",
                $"Seeded initial funds: amount=0 confirmedZero=True (Funding loaded at 0, no funds history), " +
                $"total={actions.Count}" + FormatParsekStartSuffix(SanitizeParsekStartUT(parsekStartUT)));
        }

        /// <summary>
        /// Creates a ScienceInitial action if none exists in the current ledger.
        /// Called once when Parsek first initializes on a save with existing science.
        /// The seed is immutable — subsequent calls are no-ops, including when
        /// the existing seed is zero. Issue #557 / PR #499 intentionally
        /// bypassed stale-zero upgrades at the <c>LedgerOrchestrator</c> layer
        /// because a legitimate zero career baseline must not be overwritten
        /// by a later live balance (that would inject future science into
        /// UT0 during rewind). The stale-zero upgrade branch that used to
        /// live here was removed after PR #499 so a future caller cannot
        /// reintroduce the regression. A second call with any value logs a
        /// WARN and returns without mutation.
        /// </summary>
        internal static void SeedInitialScience(double initialScience, double parsekStartUT = double.NaN)
        {
            for (int i = 0; i < actions.Count; i++)
            {
                if (actions[i].Type == GameActionType.ScienceInitial)
                {
                    ParsekLog.Warn("Ledger",
                        $"SeedInitialScience: ScienceInitial already exists (amount={actions[i].InitialScience.ToString("R", CultureInfo.InvariantCulture)}), " +
                        $"refusing to upgrade to amount={initialScience.ToString("R", CultureInfo.InvariantCulture)} " +
                        "(#557 / PR #499: baseline is authoritative once seeded)");
                    return;
                }
            }

            var seed = new GameAction
            {
                UT = 0.0,
                Type = GameActionType.ScienceInitial,
                InitialScience = initialScience,
                ParsekStartUT = SanitizeParsekStartUT(parsekStartUT)
            };

            actions.Add(seed);
            BumpStateVersion();
            ParsekLog.Info("Ledger",
                $"Seeded initial science: amount={initialScience.ToString("R", CultureInfo.InvariantCulture)}, total={actions.Count}" +
                FormatParsekStartSuffix(seed.ParsekStartUT));
        }

        /// <summary>
        /// Creates a ReputationInitial action if none exists in the current ledger.
        /// Called once when Parsek first initializes on a save with existing reputation.
        /// The seed is immutable — subsequent calls are no-ops, including when
        /// the existing seed is near-zero. Issue #557 / PR #499 intentionally
        /// bypassed stale-zero upgrades at the <c>LedgerOrchestrator</c> layer
        /// because a legitimate zero career baseline must not be overwritten
        /// by a later live balance (that would inject future reputation into
        /// UT0 during rewind). The near-zero upgrade branch that used to
        /// live here was removed after PR #499 so a future caller cannot
        /// reintroduce the regression. A second call with any value logs a
        /// WARN and returns without mutation.
        /// </summary>
        /// <param name="pendingRecordingIds">For a seed read off the live pool: the
        /// recordings uncommitted at that moment (see
        /// <see cref="GameAction.SeedPendingRecordingIds"/>); null or empty records none.</param>
        /// <param name="captureUT">The game UT of that read; used only with
        /// <paramref name="pendingRecordingIds"/>.</param>
        /// <param name="parsekStartUT">The game UT of this first read (<see cref="GameAction.ParsekStartUT"/>);
        /// NaN records none.</param>
        internal static void SeedInitialReputation(
            double initialReputation,
            IList<string> pendingRecordingIds = null,
            double captureUT = double.NaN,
            double parsekStartUT = double.NaN)
        {
            for (int i = 0; i < actions.Count; i++)
            {
                if (actions[i].Type == GameActionType.ReputationInitial)
                {
                    ParsekLog.Warn("Ledger",
                        $"SeedInitialReputation: ReputationInitial already exists (amount={actions[i].InitialReputation.ToString("R", CultureInfo.InvariantCulture)}), " +
                        $"refusing to upgrade to amount={initialReputation.ToString("R", CultureInfo.InvariantCulture)} " +
                        "(#557 / PR #499: baseline is authoritative once seeded)");
                    return;
                }
            }

            var seed = new GameAction
            {
                UT = 0.0,
                Type = GameActionType.ReputationInitial,
                InitialReputation = initialReputation,
                ParsekStartUT = SanitizeParsekStartUT(parsekStartUT)
            };
            bool recordsPending = pendingRecordingIds != null && pendingRecordingIds.Count > 0
                && !double.IsNaN(captureUT) && !double.IsInfinity(captureUT);
            if (recordsPending)
            {
                seed.SeedPendingRecordingIds = new List<string>(pendingRecordingIds);
                seed.SeedCaptureUT = captureUT;
            }

            actions.Add(seed);
            BumpStateVersion();
            ParsekLog.Info("Ledger",
                $"Seeded initial reputation: amount={initialReputation.ToString("R", CultureInfo.InvariantCulture)}, total={actions.Count}" +
                (recordsPending
                    ? $", uncommittedRecordings={seed.SeedPendingRecordingIds.Count.ToString(CultureInfo.InvariantCulture)} " +
                      $"captureUT={captureUT.ToString("R", CultureInfo.InvariantCulture)}"
                    : "") +
                FormatParsekStartSuffix(seed.ParsekStartUT));
        }

        /// <summary>
        /// An optimizer split gave part of a recording a new id and moved its captured
        /// events there (<c>CommittedListOptimizer.RetagLedgerActionsAfterOptimizationSplit</c>).
        /// When the original was uncommitted at the live-pool reputation seed's read
        /// (<see cref="GameAction.SeedPendingRecordingIds"/>), the second half is the same
        /// recorded flight, so it joins the list: otherwise its awards from before the read
        /// would be applied a second time. Returns true when the list changed.
        /// </summary>
        internal static bool AddSeedPendingRecordingForSplit(string originalId, string secondId)
        {
            if (string.IsNullOrEmpty(originalId) || string.IsNullOrEmpty(secondId))
                return false;
            for (int i = 0; i < actions.Count; i++)
            {
                var seed = actions[i];
                if (seed == null || seed.Type != GameActionType.ReputationInitial) continue;
                var pending = seed.SeedPendingRecordingIds;
                if (pending == null || !pending.Contains(originalId) || pending.Contains(secondId))
                    return false;
                pending.Add(secondId);
                BumpStateVersion();
                ParsekLog.Info("Ledger",
                    $"Reputation seed: optimizer split second half '{secondId}' of '{originalId}' " +
                    $"joins the recordings uncommitted at the seed's read " +
                    $"(now {pending.Count.ToString(CultureInfo.InvariantCulture)})");
                return true;
            }
            return false;
        }

        // ================================================================
        // Testing support
        // ================================================================

        /// <summary>Clears all state for test isolation.</summary>
        internal static void ResetForTesting()
        {
            actions = new List<GameAction>();
            unreadableActionNodes = new List<ConfigNode>();
            heldUnreadableLedgerNode = null;
            progressSeed = PreLedgerProgressSeed.NotCaptured;
            contractAdoption = PreLedgerContractAdoption.NotCaptured;
            subjectSeed = PreLedgerSubjectSeed.NotCaptured;
            gapTakeovers = new List<GapTakeoverRecord>();
            LoadFaultAfterRowsForTesting = null;
            BumpStateVersion();
            CaptureSequence.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            CareerSettingsLock.ResetForTesting();
            // Test isolation: route events and the retired route cargo stash lived in the
            // ledger before route events left it, so every test that resets the ledger also
            // starts with an empty route event log and stash.
            Logistics.RouteEventLog.ResetForTesting();
            Logistics.RetiredRouteCargoStore.ResetForTesting();
        }

        /// <summary>
        /// Test-only: truncates the actions list down to the given count,
        /// removing any actions appended after that point. Used by in-game
        /// tests that exercise a live KSP capture path whose side-effect
        /// writes to the ledger (e.g. <c>RuntimeTests.StrategyLifecycle</c>
        /// where <c>OnStrategyActivated</c> forwards into
        /// <c>LedgerOrchestrator.OnKscSpending</c> during KSC-scope capture).
        /// Silent no-op if <paramref name="newCount"/> is at or past the
        /// current count.
        /// </summary>
        internal static void TruncateActionsForTesting(int newCount)
        {
            if (newCount < 0) newCount = 0;
            if (newCount >= actions.Count) return;
            int removed = actions.Count - newCount;
            actions.RemoveRange(newCount, removed);
            // MUST bump, exactly like every other mutator on this list.
            // EffectiveState.ComputeELS caches its result against StateVersion, so a
            // truncation that does not bump leaves the ELS cache serving rows that are
            // no longer in the ledger - and the next reader sees them as real.
            //
            // Measured on the L3 reading run 2026-08-18_2136: the in-game
            // ExchangerStrategy_OneShot_CapturesBothLegs cell took a pre-exchange ELS
            // tally straight after the preceding cell's teardown truncation, got that
            // cell's already-removed rows in its baseline, and computed a row DELTA of
            // convDebitRows=-1 sciCreditRows=-1 fundsRows=0. The exchanger door had in
            // fact written its FundsEarning row correctly; the stale cache subtracted a
            // phantom one, and a correct door read as a missing capture.
            BumpStateVersion();
            ParsekLog.Verbose("Ledger",
                $"TruncateActionsForTesting: removed={removed}, newCount={actions.Count}, " +
                $"stateVersion={StateVersion}");
        }

        // ================================================================
        private static void SafeWriteConfigNode(ConfigNode node, string path)
        {
            FileIOUtils.SafeWriteConfigNode(node, path, "Ledger");
        }
    }
}
