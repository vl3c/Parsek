using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek
{
    // Load steps OnLoad calls: the load classification facts, the save-folder change, the stock
    // pool reference, replay scope, held window, crew and group state, external files.
    public partial class ParsekScenario
    {
        private static void ReconcileReadableSidecarMirrorsOnLoadIfDisabled()
        {
            var settings = ParsekSettings.Current;
            if (settings != null && !settings.writeReadableSidecarMirrors)
                RecordingStore.ReconcileReadableSidecarMirrorsForKnownRecordings();
        }

        internal static HashSet<string> BuildValidRecordingIdsForKspLoad()
        {
            return RecordingStore.BuildKnownRecordingIds();
        }

        /// <summary>The classification inputs OnLoad logs, captured once in its prologue.</summary>
        internal readonly struct LoadClassificationFacts
        {
            internal readonly bool InitialLoadDone;
            internal readonly bool Rewinding;
            internal readonly bool ReFlyInvoke;
            internal readonly string DiscardReFlyTarget;
            internal readonly string Handoff;
            internal readonly string ColdReason;
            internal readonly bool SaveFileLoad;
            internal readonly bool RevertPending;
            internal readonly int IntentAgeFrames;
            internal readonly double IntentNodeUT;

            internal LoadClassificationFacts(
                bool initialLoadDone, bool rewinding, bool reFlyInvoke, string discardReFlyTarget,
                string handoff, string coldReason, bool saveFileLoad, bool revertPending,
                int intentAgeFrames, double intentNodeUT)
            {
                InitialLoadDone = initialLoadDone;
                Rewinding = rewinding;
                ReFlyInvoke = reFlyInvoke;
                DiscardReFlyTarget = discardReFlyTarget;
                Handoff = handoff;
                ColdReason = coldReason;
                SaveFileLoad = saveFileLoad;
                RevertPending = revertPending;
                IntentAgeFrames = intentAgeFrames;
                IntentNodeUT = intentNodeUT;
            }
        }

        /// <summary>The once-per-load <see cref="LoadReconcilePolicy"/> classification line.</summary>
        private static void LogLoadClassification(
            EarlyLoadKind early, LoadKind refined, LoadClassificationFacts facts)
        {
            LaunchSiteRecoverPrompt.NoteLoad(HighLogic.LoadedScene, refined, facts.ColdReason);
            ParsekLog.Info(LoadReconcilePolicy.LogTag,
                LoadReconcilePolicy.FormatClassificationLine(
                    early, refined, HighLogic.LoadedScene.ToString(),
                    facts.InitialLoadDone, facts.Rewinding, facts.ReFlyInvoke, facts.DiscardReFlyTarget,
                    facts.Handoff, facts.ColdReason, facts.SaveFileLoad, facts.RevertPending,
                    facts.IntentAgeFrames, facts.IntentNodeUT));
        }

        /// <summary>Pure: whether a load's save folder is not the one the last load read (the
        /// first load of a session included).</summary>
        internal static bool IsSaveFolderChange(string currentSaveFolder, string lastLoadedSaveFolder)
            => !string.Equals(currentSaveFolder, lastLoadedSaveFolder, StringComparison.Ordinal);

        /// <summary>
        /// Detects loading a different save game (not a revert) and resets session state
        /// if the save folder changed.
        /// </summary>
        private void DetectSaveFolderChange()
        {
            string currentSave = HighLogic.SaveFolder;
            scenarioSaveFolder = currentSave;
            if (IsSaveFolderChange(currentSave, lastSaveFolder))
            {
                initialLoadDone = false;
                committedTreeStateLoaded = false;
                lastSaveFolder = currentSave;
                // Genuine new-session boundary: re-arm the drawdown-guard clamp toast so a
                // persistent leak in a DIFFERENT save toasts once again. A plain scene
                // change within the same save does NOT reset these latches (plan §9).
                KspStatePatcher.ResetDrawdownGuardSessionLatches();
                InSessionStagedStateHandoff.Drop(InSessionStagedStateHandoff.DropSaveFolderChanged);
                int droppedStamps = SidecarVerifiedStamps.Clear();
                ParsekLog.Verbose("Scenario",
                    $"Save folder change dropped {droppedStamps} sidecar verified stamp(s)");
                ScenarioLog($"[Parsek Scenario] Save folder changed to '{currentSave}' — resetting session state");
            }
        }

        /// <summary>
        /// Installs the stock pool reference the loaded node carries when the policy cell
        /// says the save owns it (every load kind today); otherwise keeps memory's and logs
        /// why. See <see cref="StockPoolReference.LoadFrom"/>.
        /// </summary>
        private static void LoadStockPoolReference(ConfigNode node, EarlyLoadKind earlyLoadKind)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.DecideEarly(
                earlyLoadKind, LoadStateCategory.StockPoolReference);
            if (decision.Action == LoadReconcileAction.Save)
            {
                StockPoolReference.LoadFrom(node, earlyLoadKind.ToString());
                return;
            }
            ParsekLog.Info(StockPoolReference.Tag,
                $"Load ({earlyLoadKind}): stock pool reference kept from memory ({decision.Action}): " +
                $"funds={StockPoolReference.Describe(StockPoolReference.Funds)} " +
                $"science={StockPoolReference.Describe(StockPoolReference.Science)} " +
                $"reputation={StockPoolReference.Describe(StockPoolReference.Reputation)}");
        }

        /// <summary>
        /// Takes the position <see cref="LoadReconcilePolicy"/> holds on the replay-scope latch
        /// (<see cref="LoadStateCategory.PlaybackReplayScope"/>): a cold load installs the save's
        /// copy (the reset cleared memory's), a Re-Fly start adds the RP quicksave's copy, and
        /// every other load keeps memory's (a plain rewind adds its rewind save's copy in
        /// <c>RecordingStore.ExecuteRewindSaveLoad</c>, its OnLoad node being persistent.sfs).
        /// </summary>
        private static void LoadPlaybackReplayScope(ConfigNode node, EarlyLoadKind earlyLoadKind)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.DecideEarly(
                earlyLoadKind, LoadStateCategory.PlaybackReplayScope);
            if (decision.Action == LoadReconcileAction.Save)
            {
                PlaybackScopeTracker.InstallFromSave(node, "load " + earlyLoadKind);
                return;
            }
            if (earlyLoadKind == EarlyLoadKind.ReFlyStart)
            {
                PlaybackScopeTracker.UnionFromSave(node, "load " + earlyLoadKind);
                return;
            }
            ParsekLog.Verbose("PlaybackScope", string.Format(CultureInfo.InvariantCulture,
                "Load ({0}): replay scope kept from memory ({1}): inScope={2} seenBeforeActivation={3}",
                earlyLoadKind, decision.Action, PlaybackScopeTracker.InReplayScopeCount,
                PlaybackScopeTracker.SeenBeforeActivationCount));
        }

        /// <summary>
        /// Installs the ledger held-through UT the loaded node carries when the policy cell says
        /// the save owns it, resolved against the loaded save's own clock
        /// (<see cref="LedgerHeldWindow.InstallAfterLoad"/>); a plain rewind clears it here and
        /// <see cref="HandleRewindOnLoad"/> sets its own.
        /// </summary>
        private static void LoadLedgerHeldWindow(ConfigNode node, EarlyLoadKind earlyLoadKind)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.DecideEarly(
                earlyLoadKind, LoadStateCategory.LedgerHeldWindow);
            if (decision.Action == LoadReconcileAction.Save)
            {
                LedgerHeldWindow.InstallAfterLoad(
                    ReadLoadedFlightStateUTRaw(), LedgerHeldWindow.ReadSaved(node), "Load (" + earlyLoadKind + ")");
                return;
            }
            LedgerHeldWindow.Clear("load " + earlyLoadKind + " (" + decision.Action + ")");
        }

        /// <summary>
        /// Installs the rescue accept deferrals the loaded node carries when the policy cell says
        /// the save owns them (every load: a plain rewind's and a Discard Re-fly's persistent.sfs
        /// splice keeps the landed file's own list), else clears them
        /// (<see cref="LoadStateCategory.RescueAcceptDeferrals"/>).
        /// A non-empty list arms the drain on stock's <c>onContractsLoaded</c>, so the next Space
        /// Center or Tracking Station scene regenerates the stranded vessels.
        /// </summary>
        private static void LoadRescueAcceptDeferrals(ConfigNode node, EarlyLoadKind earlyLoadKind)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.DecideEarly(
                earlyLoadKind, LoadStateCategory.RescueAcceptDeferrals);
            if (decision.Action == LoadReconcileAction.Save)
                RescueAcceptDeferrals.Replace(RescueAcceptDeferrals.LoadFrom(node), "load " + earlyLoadKind);
            else
                RescueAcceptDeferrals.Clear("load " + earlyLoadKind + " (" + decision.Action + ")");
            if (RescueAcceptDeferrals.Count > 0)
                KspStatePatcher.EnsureRescueDeferralDrainSubscribed();
        }

        /// <summary>
        /// Installs the alarm ships the loaded node carries when the policy cell says the save
        /// owns them (every load: a plain rewind's and a Discard Re-fly's persistent.sfs splice
        /// keeps the landed file's own rows), else clears them
        /// (<see cref="LoadStateCategory.AlarmShips"/>).
        /// </summary>
        private static void LoadAlarmShips(ConfigNode node, EarlyLoadKind earlyLoadKind)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.DecideEarly(
                earlyLoadKind, LoadStateCategory.AlarmShips);
            AlarmShipLinks.Replace(
                decision.Action == LoadReconcileAction.Save ? AlarmShipLinks.LoadFrom(node) : null,
                "load " + earlyLoadKind);
        }

        /// <summary>
        /// Installs the damaged ships of the loaded world when the policy cell says the save owns
        /// them (every load), else clears them (<see cref="LoadStateCategory.DamagedShips"/>).
        /// </summary>
        private static void LoadDamagedShips(ConfigNode node, EarlyLoadKind earlyLoadKind)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.DecideEarly(
                earlyLoadKind, LoadStateCategory.DamagedShips);
            DamagedShips.Replace(
                decision.Action == LoadReconcileAction.Save ? DamagedShips.LoadFrom(node) : null,
                "load " + earlyLoadKind);
        }

        /// <summary>
        /// Hands the loop builder what the loaded save has of the ships on their way
        /// (<see cref="LoadStateCategory.LoopRuns"/>): the first build of each mission takes it up.
        /// </summary>
        private static void LoadLoopRuns(ConfigNode node, EarlyLoadKind earlyLoadKind)
        {
            LoadReconcileDecision decision = LoadReconcilePolicy.DecideEarly(
                earlyLoadKind, LoadStateCategory.LoopRuns);
            MissionLoopUnitBuilder.LoadRuns(decision.Action == LoadReconcileAction.Save ? node : null);
        }

        /// <summary>
        /// Loads crew replacement mappings, kerbal slots, and group hierarchy from the save node.
        /// Skipped during rewind since in-memory state is the source of truth.
        /// </summary>
        private static void LoadCrewAndGroupState(ConfigNode node, EarlyLoadKind earlyLoadKind)
        {
            if (RewindContext.IsRewinding)
                return;

            // A Re-Fly start and its discard keep who stands in for whom: the rewind point's save
            // is older than the stand-ins given since.
            List<KerbalsModule.KerbalSlot> keptSlots =
                LoadReconcilePolicy.DecideEarly(earlyLoadKind, LoadStateCategory.KerbalSlots).Action
                    == LoadReconcileAction.Memory
                    ? LedgerOrchestrator.Kerbals?.CaptureSlots() : null;
            CrewReservationManager.LoadCrewReplacements(node);
            LedgerOrchestrator.Initialize();
            var slotSummary = LedgerOrchestrator.Kerbals != null
                ? LedgerOrchestrator.Kerbals.LoadSlots(node)
                : default(KerbalSlotLoadSummary);
            KerbalLoadRepairDiagnostics.RecordSlotLoad(slotSummary);
            LedgerOrchestrator.Kerbals?.RestoreSlots(keptSlots);

            if (!ShouldLoadGroupHierarchyFromSave(initialLoadDone, RewindContext.IsRewinding))
            {
                ParsekLog.Verbose("Scenario",
                    "OnLoad: preserving in-memory group hierarchy for in-session load");
                return;
            }

            GroupHierarchyStore.LoadGroupHierarchy(node);
            GroupHierarchyStore.LoadHiddenGroups(node);
        }

        internal static bool ShouldLoadGroupHierarchyFromSave(bool initialLoadDone, bool isRewinding)
        {
            return !isRewinding && !initialLoadDone;
        }

        /// <summary>
        /// Loads the game state (events, baselines, milestones, ledger, pending science) from
        /// the save's GAME_STATE node, or from the external files for a save without one, and
        /// cleans up stale rewind temp files. Only called on initial load (not revert/scene
        /// change).
        /// </summary>
        private static void LoadExternalFiles(ConfigNode node)
        {
            ParsekLog.Verbose("Scenario", "OnLoad: initial load - loading game state");
            // The ledger is skipped during a rewind (the in-memory ledger is the source of truth).
            LoadGameStateFromNodeOrFiles(node);

            // Clean up the temp saves a crash leaves in the save root: parsek_rw_*.sfs (launch rewind),
            // Parsek_Rewind_*.sfs (Re-Fly staging) and Parsek_TempRP_*.sfs (rewind-point
            // authoring), with their .loadmeta.
            try
            {
                string savesDir = System.IO.Path.Combine(
                    KSPUtil.ApplicationRootPath ?? "", "saves", HighLogic.SaveFolder ?? "");
                SweepStaleParsekTempSaves(savesDir, RewindInvokeContext.Pending ? RewindInvokeContext.TempQuicksavePath : null);
            }
            catch (Exception ex)
            {
                ScenarioLog($"[Parsek Scenario] Failed to scan for stale rewind temp files: {ex.Message}");
            }

            // Move the lost switch link repair backups an older build wrote beside the saves (they
            // showed in stock's Load list) into Parsek/Backups/pre-switch-link-repair; by rename only.
            try
            {
                string savesDir = System.IO.Path.Combine(
                    KSPUtil.ApplicationRootPath ?? "", "saves", HighLogic.SaveFolder ?? "");
                LostSwitchLinkRepair.MoveOldBackupsIntoBackupFolder(savesDir);
            }
            catch (Exception ex)
            {
                ScenarioLog($"[Parsek Scenario] Failed to move the old switch link repair backups: {ex.Message}");
            }

            budgetDeductionApplied = false;
        }

        /// <summary>
        /// File-name prefixes of the temp saves Parsek writes into the save root, which a crash
        /// can leave behind: <c>parsek_rw_</c> (the launch rewind save on its way into, or a load copy out of,
        /// <c>Parsek/Saves/</c>), <c>Parsek_Rewind_</c> (the Re-Fly
        /// staging copy, <c>RewindInvoker.CopyQuicksaveToSaveRoot</c>, alive across the Re-Fly
        /// scene load) and <c>Parsek_TempRP_</c> (rewind-point authoring, between
        /// <c>GamePersistence.SaveGame</c> and the move into <c>Parsek/RewindPoints/</c>).
        /// Left over, they show in KSP's Load menu and the file collector reads them as saves
        /// that pin sidecar versions.
        /// </summary>
        internal const string StaleRewindTempSavePrefix = "parsek_rw_";
        internal const string StaleReFlyTempSavePrefix = "Parsek_Rewind_";
        internal const string StaleRewindPointTempSavePrefix = "Parsek_TempRP_";

        /// <summary>
        /// Pure: true for a <c>.sfs</c> or <c>.loadmeta</c> file name with one of
        /// the three stale temp-save prefixes (case-sensitive prefix, as the producers write
        /// it; the extension case-insensitive).
        /// </summary>
        internal static bool IsStaleParsekTempSaveFileName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
                return false;
            bool sfs = fileName.EndsWith(".sfs", StringComparison.OrdinalIgnoreCase);
            bool loadMeta = fileName.EndsWith(FileIOUtils.LoadMetaExtension, StringComparison.OrdinalIgnoreCase);
            if (!sfs && !loadMeta)
                return false;
            return fileName.StartsWith(StaleRewindTempSavePrefix, StringComparison.Ordinal)
                || fileName.StartsWith(StaleReFlyTempSavePrefix, StringComparison.Ordinal)
                || fileName.StartsWith(StaleRewindPointTempSavePrefix, StringComparison.Ordinal);
        }

        /// <summary>
        /// The cold-load sweep of the stale temp-save files (and their
        /// <c>.loadmeta</c>) in <paramref name="savesDir"/>, top level only. Runs only on a cold
        /// load (<c>LoadExternalFiles</c>), which never overlaps a live temp save: the Re-Fly
        /// start and the Discard Re-fly loads are in-session loads, and rewind-point authoring
        /// moves its temp within one call. As a belt, the file a pending Re-Fly invocation
        /// still needs (<paramref name="protectedPath"/>, <c>RewindInvokeContext.TempQuicksavePath</c>)
        /// and its <c>.loadmeta</c> are never deleted. Best-effort per file; logs one Verbose
        /// line per deleted file (a crash leaves a handful at most) and one Info summary when
        /// anything was found. Returns the number deleted.
        /// </summary>
        internal static int SweepStaleParsekTempSaves(string savesDir, string protectedPath)
        {
            if (string.IsNullOrEmpty(savesDir) || !System.IO.Directory.Exists(savesDir))
                return 0;

            string protectedFull = null;
            string protectedMeta = null;
            if (!string.IsNullOrEmpty(protectedPath))
            {
                protectedFull = System.IO.Path.GetFullPath(protectedPath);
                protectedMeta = System.IO.Path.ChangeExtension(protectedFull, FileIOUtils.LoadMetaExtension);
            }

            string[] files = System.IO.Directory.GetFiles(savesDir);
            int deleted = 0;
            int kept = 0;
            int failed = 0;
            for (int i = 0; i < files.Length; i++)
            {
                string name = System.IO.Path.GetFileName(files[i]);
                if (!IsStaleParsekTempSaveFileName(name))
                    continue;
                string full = System.IO.Path.GetFullPath(files[i]);
                if (protectedFull != null
                    && (string.Equals(full, protectedFull, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(full, protectedMeta, StringComparison.OrdinalIgnoreCase)))
                {
                    kept++;
                    continue;
                }
                try
                {
                    System.IO.File.Delete(files[i]);
                    deleted++;
                    ParsekLog.Verbose("Scenario", $"Deleted stale Parsek temp save '{name}'");
                }
                catch (Exception ex)
                {
                    failed++;
                    ParsekLog.Verbose("Scenario",
                        $"Could not delete stale Parsek temp save '{name}': {ex.GetType().Name}: {ex.Message}");
                }
            }
            if (deleted > 0 || kept > 0 || failed > 0)
                ParsekLog.Info("Scenario",
                    "Swept stale Parsek temp saves from the save root: deleted=" +
                    deleted.ToString(CultureInfo.InvariantCulture) +
                    " keptForPendingReFly=" + kept.ToString(CultureInfo.InvariantCulture) +
                    " failed=" + failed.ToString(CultureInfo.InvariantCulture));
            return deleted;
        }

        /// <summary>
        /// The stock difficulty dialog closed: the allow-negative switch's lock mark is taken
        /// off, and when the dialog applied its changes the live value is held to the career's
        /// lock (<see cref="CareerSettingsLock"/>; the greyed switch should leave it equal).
        /// </summary>
        private void OnDifficultySettingsDismissed(DifficultyOptionsMenu menu, bool applied)
        {
            ParsekLog.Verbose("CareerSettings", $"Difficulty dialog closed: applied={applied}");
            Patches.AllowNegativeCurrencyLockPatch.EndDialog("dismissed");
            if (!applied)
                return;
            CareerSettingsLock.EnsureAndEnforce(KspStatePatcher.ReadLiveAllowNegativeCurrency(), "difficulty-dialog");
        }

        /// <summary>
        /// The OnLoad <c>tree-mutable-state</c> reset (in-session branch: revert, scene
        /// change, quickload). Rolls back uncommitted continuation data and zeroes the
        /// spawn-tracking fields of every committed tree recording; the
        /// <c>tree-state-restore</c> loop that follows puts back what the saved
        /// <c>RECORDING_TREE</c> nodes say.
        ///
        /// <para>Terminal verdicts are deliberately left alone. A committed recording's
        /// <c>TerminalStateValue</c> is recorded content: real-vessel terminal events only
        /// stamp the pending tree (<c>UpdateRecordingsForTerminalEvent</c>), so nothing a
        /// spawned vessel does after commit can reach it, and a Destroyed / Recovered
        /// verdict is never spawnable anyway. Retracting it on reset erased genuine
        /// endings (overwhelmingly debris, whose <c>VesselSpawned</c> is only the
        /// crew-auto-unreserve marker) and made the trajectory's end read as a live,
        /// spawnable vessel. The rewind path
        /// (<c>RecordingStore.ResetRecordingPlaybackFields</c>) follows the same rule.</para>
        ///
        /// <para>The whole transient spawn set is cleared
        /// (<see cref="Recording.ClearTransientSpawnState"/>), the abandon family included, so
        /// the in-session load leaves a recording exactly as a cold load of the same save
        /// would; the restore loop then puts back the persisted spawn pid, death count,
        /// terminal-orbit refusal and spawned-debris-gone settle.</para>
        ///
        /// Returns the number of tree recordings reset.
        /// </summary>
        internal static int ResetTreeRecordingMutableStateForLoad(IReadOnlyList<Recording> recordings)
        {
            if (recordings == null) return 0;
            int reset = 0;
            int keptTerminal = 0;
            int clearedAbandons = 0;
            for (int i = 0; i < recordings.Count; i++)
            {
                var rec = recordings[i];
                if (rec == null || !rec.IsTreeRecording) continue;

                if (rec.SpawnAbandoned) clearedAbandons++;
                rec.ClearTransientSpawnState();
                TerminalOrbitSpawnSafety.Clear(rec);

                rec.LastAppliedResourceIndex = -1;
                reset++;
                if (rec.TerminalStateValue.HasValue) keptTerminal++;
            }
            ParsekLog.Verbose("Scenario",
                "OnLoad tree-mutable-state: reset spawn tracking on " +
                reset.ToString(CultureInfo.InvariantCulture) + " tree recording(s); " +
                keptTerminal.ToString(CultureInfo.InvariantCulture) +
                " recorded terminal verdict(s) kept; " +
                clearedAbandons.ToString(CultureInfo.InvariantCulture) +
                " transient spawn abandon(s) cleared");
            return reset;
        }
    }
}
