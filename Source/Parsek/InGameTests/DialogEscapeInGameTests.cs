using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// What a Parsek dialog leaves behind when the player backs out of it (lane ESC-1). Stock
    /// closes a <see cref="PopupDialog"/> on the Esc key without running any button: it calls
    /// the popup's <c>OnDismiss</c> and then <c>Dismiss</c>, so everything a dialog took (an
    /// input lock, a paused game, KSP's vessel id tables on a blocked scene exit) has to be
    /// given back from there. A real key cannot be injected without taking the game window's
    /// focus, so <see cref="PressEscOn"/> does exactly those two calls on the live popup.
    /// </summary>
    public sealed class DialogEscapeInGameTests
    {
        private const string LogTag = "TestRunner";
        private const int MaxWaitFrames = 120;
        private const string PauseMenuPopupName = "GamePaused";

        [InGameTest(Category = "EscClose", Scene = GameScenes.FLIGHT,
            Description = "Esc on the Revert during Re-Fly dialog gives the controls back and leaves the flight running")]
        public IEnumerator EscOnTheReFlyRevertDialog_GivesTheControlsBack()
        {
            return BackOutOfTheReFlyRevertDialog(viaEsc: true);
        }

        [InGameTest(Category = "EscClose", Scene = GameScenes.FLIGHT,
            Description = "Continue Flying on the Revert during Re-Fly dialog unpauses the flight")]
        public IEnumerator ContinueFlyingOnTheReFlyRevertDialog_UnpausesTheFlight()
        {
            return BackOutOfTheReFlyRevertDialog(viaEsc: false);
        }

        private static IEnumerator BackOutOfTheReFlyRevertDialog(bool viaEsc)
        {
            ParsekScenario scenario = ParsekScenario.Instance;
            if (scenario == null || !PauseMenu.exists || ParsekGameModeGate.CheckInert("DialogEscapeInGameTests"))
            {
                InGameAssert.Skip("needs the FLIGHT scene with a pause menu and a live ParsekScenario");
                yield break;
            }
            if (scenario.ActiveReFlySessionMarker != null || PauseMenu.isOpen || FlightDriver.Pause)
            {
                InGameAssert.Skip("needs a running flight with no Re-Fly session");
                yield break;
            }
            // Without the prefix the call below would really revert the flight.
            AssertPrefixed(AccessTools.Method(typeof(FlightDriver), "RevertToLaunch"), nameof(RevertToLaunchInterceptor));

            string how = viaEsc ? "esc" : "continue";
            try
            {
                // The state stock's Revert to Launch button leaves: the game paused, the pause
                // menu open, its popup dismissed, and the revert itself refused by Parsek.
                PauseMenu.Display();
                yield return WaitPopup(PauseMenuPopupName);
                PopupDialog menu = FindPopup(PauseMenuPopupName);
                InGameAssert.IsNotNull(menu, "stock's pause menu popup did not open");
                menu.Dismiss();
                scenario.ActiveReFlySessionMarker = SyntheticMarker();
                try
                {
                    InGameAssert.IsTrue(RevertInterceptor.ShouldBlock(out _),
                        "Parsek would let the stock revert run");
                    FlightDriver.RevertToLaunch();
                }
                finally
                {
                    // The dialog's handlers hold their own reference to the marker.
                    scenario.ActiveReFlySessionMarker = null;
                    Parsek.Rendering.RenderSessionState.Clear("ingame-test-teardown");
                }
                yield return WaitPopup(ReFlyRevertDialog.DialogName);
                PopupDialog dialog = FindPopup(ReFlyRevertDialog.DialogName);
                InGameAssert.IsNotNull(dialog, "the Revert during Re-Fly dialog did not open");
                InGameAssert.IsTrue(LockHeld(ReFlyRevertDialog.DialogLockId),
                    "the dialog holds no input lock while it stands");

                if (viaEsc)
                    PressEscOn(dialog);
                else
                    PressButton(dialog, ReFlyRevertDialog.ContinueButtonText);
                for (int i = 0; i < 3; i++) yield return null;

                bool lockHeld = LockHeld(ReFlyRevertDialog.DialogLockId);
                Log(string.Format(CultureInfo.InvariantCulture,
                    "revert dialog closed via={0}: lockHeld={1} dialogVisible={2} pauseMenuOpen={3} paused={4}",
                    how, lockHeld, ReFlyRevertDialog.DialogVisible, PauseMenu.isOpen, FlightDriver.Pause));
                InGameAssert.IsFalse(lockHeld,
                    "every control stays locked after the Revert during Re-Fly dialog closed");
                InGameAssert.IsFalse(ReFlyRevertDialog.DialogVisible, "the dialog still counts as open");
                InGameAssert.IsFalse(PauseMenu.isOpen || FlightDriver.Pause,
                    "the flight stays paused behind a pause menu nobody can see");
                Log("PASS revert dialog via=" + how + ": controls back, flight running");
            }
            finally
            {
                PopupDialog.DismissPopup(ReFlyRevertDialog.DialogName);
                PopupDialog.DismissPopup(PauseMenuPopupName);
                ReFlyRevertDialog.ClearLock();
                ReFlyRevertDialog.ResetForTesting();
                if (PauseMenu.isOpen) PauseMenu.Close();
            }
        }

        [InGameTest(Category = "EscClose", Scene = GameScenes.FLIGHT,
            Description = "Esc on the Seal Unfinished Flight confirmation gives the controls back and seals nothing")]
        public IEnumerator EscOnTheSealDialog_GivesTheControlsBack()
        {
            var rec = new Recording
            {
                RecordingId = "ingame-seal-esc-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                VesselName = "Seal Esc Probe",
                TerminalStateValue = TerminalState.Orbiting,
            };
            try
            {
                UnfinishedFlightSealHandler.ShowConfirmation(rec, ParsekTimeFormat.PrintGameDate);
                yield return WaitPopup(UnfinishedFlightSealHandler.DialogName);
                PopupDialog dialog = FindPopup(UnfinishedFlightSealHandler.DialogName);
                InGameAssert.IsNotNull(dialog, "the Seal confirmation did not open");
                InGameAssert.IsTrue(LockHeld(UnfinishedFlightSealHandler.DialogLockId),
                    "the dialog holds no input lock while it stands");

                PressEscOn(dialog);
                for (int i = 0; i < 3; i++) yield return null;

                bool lockHeld = LockHeld(UnfinishedFlightSealHandler.DialogLockId);
                Log("seal dialog closed via=esc: lockHeld=" + lockHeld);
                InGameAssert.IsFalse(lockHeld, "every control stays locked after the Seal confirmation closed");
                Log("PASS seal dialog via=esc: controls back");
            }
            finally
            {
                PopupDialog.DismissPopup(UnfinishedFlightSealHandler.DialogName);
                UnfinishedFlightSealHandler.ClearLock();
            }
        }

        [InGameTest(Category = "EscClose", Scene = GameScenes.FLIGHT,
            Description = "Esc on the merge dialog of a blocked scene exit leaves KSP able to find the vessel and its parts by id")]
        public IEnumerator EscOnTheSceneExitMergeDialog_KeepsTheVesselIdTables()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            ParsekFlight flight = ParsekFlight.Instance;
            if (active == null || active.parts == null || active.parts.Count == 0 || flight == null
                || ParsekGameModeGate.CheckInert("DialogEscapeInGameTests"))
            {
                InGameAssert.Skip("needs an active vessel in the FLIGHT scene of a game Parsek runs in");
                yield break;
            }
            if (PendingTreeSlot.HasPendingTree || flight.HasActiveTree || ParsekSettings.Current == null)
            {
                InGameAssert.Skip("needs no recording in progress and no pending recording");
                yield break;
            }
            AssertPrefixed(AccessTools.Method(typeof(HighLogic), "LoadScene", new[] { typeof(GameScenes) }),
                nameof(HighLogic_LoadScene_Patch));

            uint vesselId = active.persistentId;
            uint partId = active.parts[0].persistentId;
            RecordingTree tree = SyntheticFinishedTree(active);
            bool originalAutoMerge = ParsekSettings.Current.autoMerge;
            bool originalPending = ParsekScenario.MergeDialogPending;
            try
            {
                InGameAssert.IsTrue(FlightGlobals.FindVessel(vesselId, out _)
                    && FlightGlobals.FindLoadedPart(partId, out _),
                    "KSP cannot find the active vessel or its root part by id before the test");
                ParsekSettings.Current.autoMerge = false;
                PendingTreeSlot.StashPendingTree(tree, PendingTreeState.Finalized);
                // Unblocked, the call below would really leave the flight.
                InGameAssert.AreEqual(SceneExitInterceptor.DialogVariant.RegularMerge,
                    SceneExitInterceptor.ShouldShowPendingTreeDialogBeforeSceneChangeLive(GameScenes.SPACECENTER),
                    "a finished recording with auto-merge off should ask before the scene change");

                // Stock's pause menu exit: the id tables are cleared, the game is saved (left
                // out here), then the scene load, which Parsek holds back for its question.
                AccessTools.Method(typeof(FlightGlobals), "ClearpersistentIdDictionaries").Invoke(null, null);
                HighLogic.LoadScene(GameScenes.SPACECENTER);
                yield return WaitPopup(MergeDialog.DialogName);
                PopupDialog dialog = FindPopup(MergeDialog.DialogName);
                InGameAssert.IsNotNull(dialog, "the merge dialog did not open");

                PressEscOn(dialog);
                for (int i = 0; i < 3; i++) yield return null;

                InGameAssert.AreEqual(GameScenes.FLIGHT, HighLogic.LoadedScene, "the scene changed");
                bool vesselFound = FlightGlobals.FindVessel(vesselId, out Vessel foundVessel);
                bool partFound = FlightGlobals.FindLoadedPart(partId, out Part foundPart);
                Log(string.Format(CultureInfo.InvariantCulture,
                    "merge dialog closed via=esc: vesselFound={0} partFound={1} vesselIds={2} loadedPartIds={3} unloadedPartIds={4}",
                    vesselFound, partFound, FlightGlobals.PersistentVesselIds.Count,
                    FlightGlobals.PersistentLoadedPartIds.Count, FlightGlobals.PersistentUnloadedPartIds.Count));
                InGameAssert.IsTrue(vesselFound && ReferenceEquals(foundVessel, active),
                    "KSP can no longer find the active vessel by id");
                InGameAssert.IsTrue(partFound && ReferenceEquals(foundPart, active.parts[0]),
                    "KSP can no longer find the active vessel's root part by id");
                Log("PASS merge dialog via=esc: vessel and parts still found by id");
            }
            finally
            {
                MergeDialog.DismissAndClearPendingFlag("in-game Esc on the merge dialog cleanup");
                if (PendingTreeSlot.HasPendingTree && ReferenceEquals(PendingTreeSlot.PendingTree, tree))
                    TreeDiscardService.DiscardPendingTree();
                ParsekScenario.MergeDialogPending = originalPending;
                ParsekSettings.Current.autoMerge = originalAutoMerge;
                RestoreIdRowsIfMissing(active);
            }
        }

        /// <summary>Stock's own two calls when Esc closes a popup (<c>PopupDialog.Update</c>).</summary>
        internal static void PressEscOn(PopupDialog popup)
        {
            popup.OnDismiss?.Invoke();
            popup.Dismiss();
        }

        private static void PressButton(PopupDialog popup, string text)
        {
            var dialog = AccessTools.Field(typeof(PopupDialog), "dialogToDisplay").GetValue(popup) as MultiOptionDialog;
            InGameAssert.IsNotNull(dialog, "the popup carries no dialog");
            var options = AccessTools.Field(typeof(MultiOptionDialog), "Options").GetValue(dialog) as DialogGUIBase[];
            foreach (DialogGUIBase option in options ?? new DialogGUIBase[0])
            {
                var button = option as DialogGUIButton;
                if (button == null || button.OptionText != text) continue;
                AccessTools.Method(typeof(DialogGUIButton), "OptionSelected").Invoke(button, null);
                return;
            }
            InGameAssert.IsTrue(false, "the dialog has no '" + text + "' button");
        }

        internal static PopupDialog FindPopup(string dialogName)
        {
            foreach (PopupDialog popup in UnityEngine.Object.FindObjectsOfType<PopupDialog>())
            {
                var dialog = AccessTools.Field(typeof(PopupDialog), "dialogToDisplay").GetValue(popup) as MultiOptionDialog;
                if (dialog != null
                    && AccessTools.Field(typeof(MultiOptionDialog), "name").GetValue(dialog) as string == dialogName)
                    return popup;
            }
            return null;
        }

        private static IEnumerator WaitPopup(string dialogName)
        {
            for (int i = 0; i < MaxWaitFrames && FindPopup(dialogName) == null; i++)
                yield return null;
        }

        private static bool LockHeld(string lockId) => InputLockManager.lockStack.ContainsKey(lockId);

        private static void AssertPrefixed(System.Reflection.MethodBase target, string patchClass)
        {
            InGameAssert.IsNotNull(target, "stock target for " + patchClass + " not found");
            HarmonyLib.Patches info = Harmony.GetPatchInfo(target);
            bool found = false;
            if (info != null)
            {
                foreach (Patch p in info.Prefixes)
                    found |= p.PatchMethod?.DeclaringType?.Name == patchClass;
            }
            InGameAssert.IsTrue(found, patchClass + " is not attached to " + target.Name);
        }

        // The cell empties live tables, so on a build that does not refill them it puts the
        // active vessel's own rows back for the rest of the batch.
        private static void RestoreIdRowsIfMissing(Vessel vessel)
        {
            if (vessel == null || FlightGlobals.FindVessel(vessel.persistentId, out _)) return;
            FlightGlobals.PersistentVesselIds.Add(vessel.persistentId, vessel);
            foreach (Part part in vessel.parts)
                FlightGlobals.PersistentLoadedPartIds.Add(part.persistentId, part);
        }

        private static ReFlySessionMarker SyntheticMarker()
        {
            string tag = Guid.NewGuid().ToString("N").Substring(0, 8);
            return new ReFlySessionMarker
            {
                SessionId = "sess_dialog_esc_" + tag,
                TreeId = "tree_dialog_esc_" + tag,
                ActiveReFlyRecordingId = "rec_dialog_esc_provisional",
                OriginChildRecordingId = "rec_dialog_esc_origin",
                RewindPointId = "rp_dialog_esc_" + tag,
                InvokedUT = 0.0,
                InvokedRealTime = DateTime.UtcNow.ToString("o"),
            };
        }

        private static RecordingTree SyntheticFinishedTree(Vessel active)
        {
            string tag = Guid.NewGuid().ToString("N").Substring(0, 8);
            double ut = Planetarium.GetUniversalTime();
            string body = active.mainBody != null ? active.mainBody.bodyName : "Kerbin";
            var rec = new Recording
            {
                RecordingId = "ingame-exit-esc-rec-" + tag,
                VesselName = "Exit Esc Probe",
                TreeId = "ingame-exit-esc-tree-" + tag,
                VesselPersistentId = 900000u,
                TerminalStateValue = TerminalState.Landed,
                MaxDistanceFromLaunch = 100.0,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = ut, bodyName = body, latitude = active.latitude,
                        longitude = active.longitude, altitude = 10.0 },
                    new TrajectoryPoint { ut = ut + 5.0, bodyName = body, latitude = active.latitude,
                        longitude = active.longitude, altitude = 12.0 },
                },
            };
            var tree = new RecordingTree
            {
                Id = rec.TreeId,
                TreeName = "Exit Esc Probe",
                RootRecordingId = rec.RecordingId,
                ActiveRecordingId = rec.RecordingId,
            };
            tree.Recordings[rec.RecordingId] = rec;
            return tree;
        }

        private static void Log(string message)
            => ParsekLog.Info(LogTag, "DialogEscape_InGame: " + message);
    }
}
