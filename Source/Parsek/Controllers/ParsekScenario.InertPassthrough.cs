using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek
{
    // The inert game-mode passthrough, the pre-Parsek backup hold, the backup-folder hold and
    // the load-fault hold: keep the loaded node and write it back unchanged.
    public partial class ParsekScenario
    {
        private bool ShouldKeepBackupHold(ConfigNode loadedNode)
        {
            string saveFolder = HighLogic.SaveFolder;
            if (PreParsekBackup.IsHoldActiveFor(saveFolder))
            {
                // The held instance needs the main-menu hook too, or a main-menu round trip
                // would never reset initialLoadDone and the hold could never clear.
                RegisterMainMenuHook();
                string saveFolderBeforeDetect = lastSaveFolder;
                DetectSaveFolderChange();
                if (initialLoadDone)
                    return true;
                PreParsekBackup.ClearHold(HoldRetryReason(PreParsekBackup.HeldKind));
                // The cold path's own detect now sees no change; hand it the folder this one
                // saw, so the retry load classifies with its real cold reason.
                backupHoldRetrySaveFolderBefore = saveFolderBeforeDetect;
                backupHoldRetryDetected = true;
                // A backup folder whose sentinel is still there holds again just below.
            }
            return TryEnterBackupFolderHold(saveFolder, loadedNode);
        }

        /// <summary>The reason a load from the main menu clears a hold of <paramref name="kind"/>.</summary>
        internal static string HoldRetryReason(PreParsekBackup.HoldKind kind)
        {
            switch (kind)
            {
                case PreParsekBackup.HoldKind.LoadFault:
                    return "fresh load from the main menu: retrying the load";
                case PreParsekBackup.HoldKind.BackupFolder:
                    return "fresh load from the main menu: checking the backup folder again";
                default:
                    return "fresh load from the main menu: retrying the backup";
            }
        }

        /// <summary>
        /// Pure: whether this load looks for the pre-Parsek backup sentinel. Only a load that
        /// starts a save session (the first load, a load from the main menu, another save
        /// folder) does: a scene change or a quickload inside one save cannot turn its folder
        /// into a backup, and the check reads the disk.
        /// </summary>
        internal static bool ShouldCheckForBackupFolder(bool initialLoadDone, string saveFolder, string lastLoadedSaveFolder)
        {
            if (string.IsNullOrEmpty(saveFolder))
                return false;
            return !initialLoadDone || IsSaveFolderChange(saveFolder, lastLoadedSaveFolder);
        }

        /// <summary>What a load that starts a save session in a folder does about the backup sentinel.</summary>
        internal enum BackupFolderHoldDecision
        {
            /// <summary>No sentinel: not a backup folder.</summary>
            NotABackupFolder,
            /// <summary>Sentinel, and the save holds no Parsek data: the backup as taken, held inert.</summary>
            Hold,
            /// <summary>
            /// Sentinel, but the loaded save's own Parsek node already holds Parsek data: the
            /// player played Parsek in this folder (or copied a Parsek save into it), so the save
            /// is no longer the backup as taken and loads normally.
            /// </summary>
            LoadNormallySaveHasParsekData,
        }

        /// <summary>
        /// Pure: the backup-folder decision. The sentinel marks the folder, but the save's own
        /// node decides (<see cref="PreParsekBackup.IsPopulatedParsekScenarioNode"/>): a backup
        /// holds no Parsek data by construction, so a populated node means the save is a Parsek
        /// save, and switching Parsek off in it would freeze a live career.
        /// </summary>
        internal static BackupFolderHoldDecision DecideBackupFolderHold(bool sentinelPresent, bool saveNodePopulated)
        {
            if (!sentinelPresent)
                return BackupFolderHoldDecision.NotABackupFolder;
            return saveNodePopulated
                ? BackupFolderHoldDecision.LoadNormallySaveHasParsekData
                : BackupFolderHoldDecision.Hold;
        }

        /// <summary>Pure: the Info line of a backup folder whose save already holds Parsek data.</summary>
        internal static string FormatBackupFolderLoadsNormallyLogLine(string saveFolder)
        {
            return "Backup folder loads normally: save='" + (saveFolder ?? "") + "' has the pre-Parsek backup sentinel ("
                + PreParsekBackup.SentinelName + ") but its ParsekScenario node already holds Parsek data, "
                + "so it is no longer the backup as taken and Parsek runs in it";
        }

        /// <summary>
        /// Holds Parsek inert in a pre-Parsek backup folder (owner ruling 2026-12-18): the backup
        /// stays the save as it was before Parsek. Only while the loaded save holds no Parsek data
        /// (<see cref="DecideBackupFolderHold"/>). Shares the backup hold's mechanism (the gate,
        /// the verbatim node write-back, the main-menu clear), and a load from the main menu
        /// checks the sentinel again, so deleting it hands the folder to Parsek. Posts the one
        /// screen message of the load that armed it; scene changes and quickloads inside the
        /// held save keep the hold silently (<see cref="ShouldKeepBackupHold"/>).
        /// </summary>
        private bool TryEnterBackupFolderHold(string saveFolder, ConfigNode loadedNode)
        {
            if (!ShouldCheckForBackupFolder(initialLoadDone, saveFolder, lastSaveFolder))
                return false;
            string sourceSaveName;
            bool sentinelPresent = PreParsekBackup.IsCurrentSaveAPreParsekBackup(out sourceSaveName);
            BackupFolderHoldDecision decision = DecideBackupFolderHold(
                sentinelPresent, PreParsekBackup.IsPopulatedParsekScenarioNode(loadedNode));
            if (decision == BackupFolderHoldDecision.LoadNormallySaveHasParsekData)
            {
                ParsekLog.Info(PreParsekBackup.Tag, FormatBackupFolderLoadsNormallyLogLine(saveFolder));
                return false;
            }
            if (decision != BackupFolderHoldDecision.Hold)
                return false;
            RegisterMainMenuHook();
            DetectSaveFolderChange();
            PreParsekBackup.ArmHold(saveFolder, PreParsekBackup.BackupFolderHoldReason,
                PreParsekBackup.HoldKind.BackupFolder);
            if (!PreParsekBackup.IsHoldActiveFor(saveFolder))
                return false;
            // Later loads of this save in this session are not fresh: they stay held.
            initialLoadDone = true;
            backupHoldRetryDetected = false;
            backupHoldRetrySaveFolderBefore = null;
            // Posted once the scene settles (an OnLoad message can land under the loading screen).
            ParsekHarmony.QueueNoticeForSettledScene(
                PreParsekBackup.FormatBackupFolderScreenMessage(sourceSaveName));
            return true;
        }

        /// <summary>Arms the hold for <paramref name="saveFolder"/> from the failed cold load.</summary>
        private void EnterBackupHold(ConfigNode node, string saveFolder)
        {
            PreParsekBackup.ArmHold(saveFolder, "first-contact-backup-failed");
            // Later loads of this save in this session are not fresh: they stay held.
            initialLoadDone = true;
            StashInertGameModeNode(node, BackupHoldInertReason);
            // Posted once the scene settles (an OnLoad message can land under the loading screen).
            ParsekHarmony.QueueNoticeForSettledScene(PreParsekBackup.HoldScreenMessage);
        }

        /// <summary>The inert pass-through reason the load-fault hold stashes its node under.</summary>
        internal const string LoadFaultHoldInertReason = "load-fault hold";

        /// <summary>The inert pass-through reason of the held save's kind of hold.</summary>
        internal static string HeldSaveInertReason()
        {
            switch (PreParsekBackup.HeldKind)
            {
                case PreParsekBackup.HoldKind.LoadFault:
                    return LoadFaultHoldInertReason;
                case PreParsekBackup.HoldKind.BackupFolder:
                    return BackupFolderInertReason;
                default:
                    return BackupHoldInertReason;
            }
        }

        /// <summary>The inert pass-through reason a pre-Parsek backup folder stashes its node under.</summary>
        internal const string BackupFolderInertReason = "pre-Parsek backup folder";

        /// <summary>What a throw out of <see cref="OnLoad"/> means for the save.</summary>
        internal enum LoadFaultHoldDecision
        {
            /// <summary>
            /// A Cold load (or a load that would have been one) threw before every save-scoped
            /// store loaded: the stores are empty, half loaded or still another save's, so the
            /// save is held and its node written back as loaded.
            /// </summary>
            Hold,
            /// <summary>The Cold load threw after every store loaded (the reaper, the collector):
            /// the stores are this save's, so the next save writes them as usual.</summary>
            NoHoldStoresLoaded,
            /// <summary>Not a Cold load: memory's stores were never reset, so they stay authoritative.</summary>
            NoHoldNotCold,
        }

        /// <summary>
        /// Pure: whether a throw out of OnLoad holds the save (todo
        /// COLD-LOAD-FAULT-SAVES-EMPTY-CAREER). A classified load holds only when it is Cold and
        /// threw before its last store loaded; a load that threw before its classification
        /// holds when it would have been Cold (<paramref name="initialLoadDoneAtFault"/> false:
        /// the stores still hold the last save's state or nothing).
        /// </summary>
        internal static LoadFaultHoldDecision DecideLoadFaultHold(
            bool classified, EarlyLoadKind earlyLoadKind, bool initialLoadDoneAtFault,
            bool saveScopedStoresLoaded)
        {
            bool cold = classified ? earlyLoadKind == EarlyLoadKind.Cold : !initialLoadDoneAtFault;
            if (!cold)
                return LoadFaultHoldDecision.NoHoldNotCold;
            return saveScopedStoresLoaded
                ? LoadFaultHoldDecision.NoHoldStoresLoaded
                : LoadFaultHoldDecision.Hold;
        }

        /// <summary>
        /// Run from OnLoad's catch, before the rethrow: decides and logs what the throw means for
        /// the save and, for <see cref="LoadFaultHoldDecision.Hold"/>, arms the load-fault hold.
        /// Never throws (the original exception is the one OnLoad rethrows).
        /// </summary>
        private void HoldSaveAfterColdLoadFault(OnLoadContext ctx, Exception fault)
        {
            try
            {
                LoadFaultHoldDecision decision = DecideLoadFaultHold(
                    ctx.Classified, ctx.EarlyLoadKind, initialLoadDone, ctx.SaveScopedStoresLoaded);
                string where = "phase=" + (ctx.Phase ?? "?")
                    + " kind=" + (ctx.Classified ? ctx.EarlyLoadKind.ToString() : "unclassified")
                    + " fault=" + (fault != null ? fault.GetType().Name : "?");
                if (decision != LoadFaultHoldDecision.Hold)
                {
                    ParsekLog.Info("Scenario",
                        "OnLoad threw (" + where + "): no load-fault hold, "
                        + (decision == LoadFaultHoldDecision.NoHoldStoresLoaded
                            ? "every save-scoped store had loaded, so the next save writes them"
                            : "not a Cold load, so memory's stores stay authoritative"));
                    return;
                }
                ParsekLog.Warn("Scenario",
                    "OnLoad threw (" + where + ") before every save-scoped store loaded: holding the save, "
                    + "every later save writes back the Parsek node this load was handed, verbatim, "
                    + "until a load from the main menu loads it cleanly");
                if (EnterLoadFaultHold(ctx.ColdLoadNodeCopy ?? ctx.OriginalNode, HighLogic.SaveFolder, ctx.Phase))
                    ctx.Status = "exception-held";
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Scenario",
                    "Load-fault hold decision threw " + ex.GetType().Name + ": " + ex.Message
                    + "; the save is NOT held (the committed-tree guard still runs on save)");
            }
        }

        /// <summary>
        /// Arms the load-fault hold for <paramref name="saveFolder"/>: the gate keeps Parsek inert
        /// there, the node <paramref name="loadedNode"/> (the one the faulted load was handed) is
        /// what every later save writes back, and the event subscriptions the faulted load made
        /// are dropped, so a half-loaded store neither captures new play nor patches the game.
        /// False when no hold could be armed (no save folder).
        /// </summary>
        private bool EnterLoadFaultHold(ConfigNode loadedNode, string saveFolder, string phase)
        {
            PreParsekBackup.ArmHold(saveFolder, "cold-load-fault:" + (phase ?? "?"),
                PreParsekBackup.HoldKind.LoadFault);
            if (!PreParsekBackup.IsHoldActiveFor(saveFolder))
                return false; // no save folder: ArmHold said so; the committed-tree guard is the fallback
            // Later loads of this save in this session are not fresh: they stay held. A fault
            // before the "hooks" phase never ran DetectSaveFolderChange or the main-menu hook,
            // so both are settled here: the folder, so the next scene's load does not read a
            // folder change, and the hook, so a trip to the main menu still clears the hold.
            initialLoadDone = true;
            lastSaveFolder = saveFolder;
            RegisterMainMenuHook();
            ReleaseLoadEventSubscriptionsForHold();
            StashInertGameModeNode(loadedNode, LoadFaultHoldInertReason);
            // Posted once the scene settles (an OnLoad message can land under the loading screen).
            ParsekHarmony.QueueNoticeForSettledScene(PreParsekBackup.LoadFaultHoldScreenMessage);
            return true;
        }

        /// <summary>
        /// Drops the subscriptions a load makes before its branch runs (the game-state recorder,
        /// the vessel lifecycle events, the revert detector and the Re-Fly Revert button gate),
        /// as <see cref="OnDestroy"/> does, so a held save is left as the backup hold leaves one
        /// (it stops before they subscribe). The main-menu hook stays: it is what lets a load
        /// from the main menu clear the hold.
        /// </summary>
        private void ReleaseLoadEventSubscriptionsForHold()
        {
            stateRecorder?.Unsubscribe();
            stateRecorder = null;
            GameEvents.onVesselRecoveryProcessing.Remove(OnVesselRecoveryProcessing);
            GameEvents.onVesselRecoveryProcessingComplete.Remove(OnVesselRecoveryProcessingComplete);
            GameEvents.onVesselRecovered.Remove(OnVesselRecovered);
            GameEvents.OnVesselRecoveryRequested.Remove(OnVesselRecoveryRequested);
            GameEvents.onVesselTerminated.Remove(OnVesselTerminated);
            GameEvents.onVesselWillDestroy.Remove(OnVesselWillDestroyOutsideFlight);
            GameEvents.onVesselSwitching.Remove(OnVesselSwitching);
            GameEvents.OnDifficultySettingsDismiss.Remove(OnDifficultySettingsDismissed);
            GameEvents.onGameSceneSwitchRequested.Remove(OnGameSceneSwitchClearEscrow);
            RevertDetector.Unsubscribe();
            ReFlyRevertButtonGate.Unsubscribe();
        }

        /// <summary>Inert-game-mode OnLoad body (kept out of OnLoad so it is testable headless).</summary>
        internal void StashInertGameModeNode(ConfigNode node, string inertReason = "inert game mode")
        {
            inertGameModePassthroughNode = node != null ? node.CreateCopy() : null;
            inertPassthroughReason = inertReason;
            ParsekLog.Info("Scenario",
                "OnLoad: " + inertReason + " - Parsek node kept verbatim for save pass-through ("
                + (inertGameModePassthroughNode != null
                    ? inertGameModePassthroughNode.values.Count + " value(s), "
                      + inertGameModePassthroughNode.nodes.Count + " node(s)"
                    : "no node")
                + "); nothing loaded");
        }

        /// <summary>Where an instance's own last OnLoad put the game (<see cref="DecideOnSaveRoute"/>).</summary>
        internal enum TimelineAtLoad
        {
            /// <summary>No OnLoad ran on this instance.</summary>
            NotLoaded,
            /// <summary>The load ran Parsek: the game is on the timeline.</summary>
            OnTimeline,
            /// <summary>The load went inert off the timeline and stashed the marked node.</summary>
            OffTimeline,
            /// <summary>The load went inert for another reason (a mission game, a hold).</summary>
            OtherInert,
        }

        /// <summary>Which OnSave body runs (<see cref="DecideOnSaveRoute"/>).</summary>
        internal enum OnSaveRoute
        {
            /// <summary>The full on-timeline save from memory.</summary>
            Normal,
            /// <summary>The inert pass-through (<see cref="WriteInertGameModeNode"/>).</summary>
            InertPassthrough,
        }

        /// <summary>
        /// Pure: which OnSave body runs. The live gate decides, except that an instance whose own
        /// load went off the timeline stays on the pass-through even after the global off state
        /// was cleared under it (the main-menu transition clears it while the instance still
        /// lives): its memory holds the timeline, the game it saves is the test world.
        /// </summary>
        internal static OnSaveRoute DecideOnSaveRoute(bool gateInert, TimelineAtLoad timelineAtLoad)
        {
            if (gateInert || timelineAtLoad == TimelineAtLoad.OffTimeline)
                return OnSaveRoute.InertPassthrough;
            return OnSaveRoute.Normal;
        }

        /// <summary>What an inert OnSave writes (<see cref="DecideInertSaveWrite"/>).</summary>
        internal enum InertSaveWrite
        {
            /// <summary>The stashed node, verbatim.</summary>
            CopyStash,
            /// <summary>No stash in an inert game mode (mission / scenario): nothing to write back.</summary>
            NothingInertMode,
            /// <summary>No stash in an active game off the Parsek timeline: only the off-timeline marker.</summary>
            MarkerOnly,
            /// <summary>No stash in another held active game: nothing written, with a Warn.</summary>
            NothingWarn,
        }

        /// <summary>
        /// Pure: what an inert OnSave writes. An active game (career, sandbox, science) is inert
        /// only while a hold or the off-timeline mode keeps it so; its node then must never be
        /// written empty by accident, so a missing stash Warns, and off the timeline the marker
        /// keys are still written so the save stays marked (design-teleport-test-mode.md), except
        /// by an instance whose own load ran on the timeline: it never writes a marked node.
        /// </summary>
        internal static InertSaveWrite DecideInertSaveWrite(bool hasStash, bool activeGameMode, bool offTimeline,
            bool loadedOnTimeline)
        {
            if (hasStash)
                return InertSaveWrite.CopyStash;
            if (!activeGameMode)
                return InertSaveWrite.NothingInertMode;
            return offTimeline && !loadedOnTimeline ? InertSaveWrite.MarkerOnly : InertSaveWrite.NothingWarn;
        }

        /// <summary>Inert-game-mode OnSave body.</summary>
        internal void WriteInertGameModeNode(ConfigNode node)
        {
            if (inertGameModePassthroughNode == null)
            {
                string offFolder;
                bool offTimeline = ParsekGameModeGate.IsOffTimelineForCurrentSave(out offFolder);
                InertSaveWrite write = DecideInertSaveWrite(
                    false, ParsekGameModeGate.IsCurrentGameActiveMode, offTimeline,
                    timelineAtLoad == TimelineAtLoad.OnTimeline);
                if (write == InertSaveWrite.MarkerOnly)
                {
                    int markers = CopyInertPassthroughNode(
                        OffTimelineMode.BuildMarkerOnlyNode(
                            OffTimelineMode.ActiveReturnSave, OffTimelineMode.ActiveSinceUT,
                            OffTimelineMode.ActiveCause),
                        node);
                    ParsekLog.Warn("Scenario",
                        "OnSave: off the Parsek timeline with no loaded Parsek node kept - wrote the "
                        + "off-timeline marker only (" + markers.ToString(CultureInfo.InvariantCulture)
                        + " entries) save='" + (offFolder ?? "") + "'; no Parsek state saved");
                    return;
                }
                if (write == InertSaveWrite.NothingWarn)
                {
                    ParsekLog.Warn("Scenario",
                        "OnSave: " + (inertPassthroughReason ?? "inert") + " in an active game with no loaded "
                        + "Parsek node kept - wrote nothing (never an empty Parsek state)"
                        + (offTimeline ? "; this instance loaded on the timeline, so no off-timeline marker" : ""));
                    return;
                }
            }
            int copied = CopyInertPassthroughNode(inertGameModePassthroughNode, node);
            ParsekLog.Info("Scenario",
                "OnSave: " + inertPassthroughReason + " - wrote the loaded Parsek node back verbatim ("
                + copied.ToString(CultureInfo.InvariantCulture)
                + (copied == 1 ? " entry" : " entries") + "); no Parsek state saved");
        }

        /// <summary>
        /// Copies <paramref name="loaded"/> into
        /// <paramref name="target"/> verbatim, minus the stock <c>name</c> / <c>scene</c>
        /// values <c>ScenarioModule.Save</c> already wrote. Returns the number of values plus
        /// child nodes copied; 0 when nothing was loaded (then nothing is written, and there
        /// was nothing to erase).
        /// </summary>
        internal static int CopyInertPassthroughNode(ConfigNode loaded, ConfigNode target)
        {
            if (loaded == null || target == null)
                return 0;
            int copied = 0;
            for (int i = 0; i < loaded.values.Count; i++)
            {
                var v = loaded.values[i];
                if (v == null || v.name == "name" || v.name == "scene")
                    continue;
                target.AddValue(v.name, v.value);
                copied++;
            }
            for (int i = 0; i < loaded.nodes.Count; i++)
            {
                var child = loaded.nodes[i];
                if (child == null)
                    continue;
                target.AddNode(child.CreateCopy());
                copied++;
            }
            return copied;
        }
    }
}
