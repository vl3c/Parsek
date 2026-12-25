using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens;
using Parsek.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin applier for <c>RenameVessel rec=</c>, the ghost rename; the contract is on
    /// <see cref="TestCommandRenameVessel"/>. It takes the player's own route through stock UI:
    /// focus the ghost, double-click the Vessel Info panel's header, wait for stock's rename
    /// dialog to build its controls, then click the type button, type the name and press the
    /// dialog's Accept button. It never calls the ghost accept or the store itself.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        // Stock members read by their decompiled names (KSP 1.12.5 Assembly-CSharp.dll).
        private const string KbAppsFieldName = "apps";                 // KnowledgeBase: List<KbApp>
        private const string KbAppVesselFieldName = "vessel";          // KbAppVessel: protected Vessel
        private const string VesselRenameDialogFieldName = "renameDialog"; // Vessel: private VesselRenameDialog
        private const string DialogNameInputFieldName = "nameField";   // VesselRenameDialog: TMP_InputField
        private const string DialogTypeGroupFieldName = "typeIconsGroup"; // VesselRenameDialog: ToggleGroup
        private const string DialogAcceptButtonFieldName = "buttonAccept"; // VesselRenameDialog: Button
        private const string DialogNameModifiedMethodName = "OnNameFieldModified"; // the name field's change handler

        /// <summary>The type buttons a player can click on stock's rename dialog for a ship
        /// (the refused kinds' buttons are hidden on a ghost's dialog).</summary>
        private static readonly string[] DialogShipTypeButtonFieldNames =
        {
            "toggleShip", "toggleLander", "toggleRover", "toggleStation", "toggleProbe", "toggleBase",
            "toggleAircraft", "toggleCommunicationsRelay",
        };

        // The ghost rename in progress. Only one can exist: the two-phase head holds the FIFO.
        private Vessel renameGhostVessel;
        private VesselRenameDialog renameGhostDialog;
        private Recording renameGhostRecording;
        private string renameGhostRecId;
        private string renameGhostName;
        private VesselType? renameGhostType;
        private string renameGhostScene;
        private bool renameGhostInTrackingStation;
        private string renameGhostSeedName;
        private VesselType renameGhostSeedType;
        private bool renameGhostTypeKnown;
        private VesselType renameGhostShipType;
        private int renameGhostOpenFrame;

        private void RenameGhostImpl(string name, string recId, VesselType? type)
        {
            ResetRenameGhostState();
            bool inFlight = HighLogic.LoadedSceneIsFlight;
            bool inTs = HighLogic.LoadedScene == GameScenes.TRACKSTATION;
            bool mapOpen = MapView.MapIsEnabled;
            Recording rec = null;
            Vessel ghost = null;
            if (GhostMapPresence.TryGetCommittedRecordingById(recId, out int index, out rec))
            {
                ghost = GhostMapPresence.FindGhostMapVesselByPid(GhostMapPresence.GetGhostVesselPidForRecording(index));
                // A further ship is named by its recorded flight.
                rec = rec.ShipRowOf ?? rec;
            }
            KbApp_VesselInfo app = FindVesselInfoApp();
            SpaceTracking tracking = inTs ? FindObjectOfType<SpaceTracking>() : null;
            bool focusRoute = inTs ? tracking != null : PlanetariumCamera.fetch != null;
            MethodBase accept = VesselRenameAcceptCapturePatch.ResolveTargetMethodForTesting();
            string reason = TestCommandRenameVessel.DecideGhostTarget(inFlight, mapOpen,
                ghost != null && ghost.mapObject != null, app != null && focusRoute, accept != null);
            if (reason != null)
            {
                RejectRenameVessel(reason, $"rec={recId} scene={HighLogic.LoadedScene} mapOpen={Bool(mapOpen)} "
                    + $"recordingFound={Bool(rec != null)} ghostFound={Bool(ghost != null)} "
                    + $"panelApp={Bool(app != null)} focusRoute={Bool(focusRoute)}");
                return;
            }

            // Focus the ghost as the player does. In the Tracking Station a row or icon click
            // reaches SpaceTracking.SetVessel, which Parsek's ghost block turns into a camera
            // focus with Fly / Recover / Delete locked; in the flight map the player focuses it.
            string scene = HighLogic.LoadedScene.ToString();
            if (inTs) tracking.SetVessel(ghost, true);
            else PlanetariumCamera.fetch.SetTarget(ghost.mapObject);

            Vessel panelVessel = ReadPanelVessel(app);
            bool panelShowsGhost = ReferenceEquals(panelVessel, ghost);
            bool nameFieldsLocked = !InputLockManager.IsUnlocked(ControlTypes.EDITOR_EDIT_NAME_FIELDS);
            VesselRenameDialog dialog = null;
            if (panelShowsGhost)
            {
                try
                {
                    // The header's double-click: KbAppVessel.OnPanelHeaderTap -> Vessel.RenameVessel.
                    app.OnPanelHeaderTap(new PointerEventData(EventSystem.current) { clickCount = 2 });
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, $"renamevessel ghost header tap threw rec={recId} {ex.GetType().Name}: {ex.Message}");
                }
                dialog = AccessTools.Field(typeof(Vessel), VesselRenameDialogFieldName)?.GetValue(ghost) as VesselRenameDialog;
            }
            reason = TestCommandRenameVessel.DecideGhostOpen(panelShowsGhost, dialog != null);
            if (reason != null)
            {
                // A throw inside RenameVessel after it set the lock would leave every input locked.
                ReleaseRenameDialogLock("open-failed");
                ParsekLog.Error(Tag, "renamevessel error reason=" + reason + $" rec={recId} pid={ghost.persistentId} "
                    + $"scene={scene} panelVessel='{(panelVessel != null ? panelVessel.vesselName : "(none)")}' "
                    + $"panelLive={Bool(app.appIsLive)} nameFieldsLocked={Bool(nameFieldsLocked)}");
                SetExecResult("ERROR", null, reason);
                return;
            }

            renameGhostVessel = ghost;
            renameGhostDialog = dialog;
            renameGhostRecording = rec;
            renameGhostRecId = recId;
            renameGhostName = name;
            renameGhostType = type;
            renameGhostScene = scene;
            renameGhostInTrackingStation = inTs;
            renameGhostSeedName = ReadDialogField<string>(dialog, VesselRenameDialogGhostSeedPatch.SeedFieldNames[0]);
            renameGhostSeedType = ReadDialogField<VesselType>(dialog, VesselRenameDialogGhostSeedPatch.SeedFieldNames[1]);
            bool allowType = ReadDialogField<bool>(dialog, VesselRenameDialogGhostSeedPatch.SeedFieldNames[2]);
            renameGhostTypeKnown = VesselNameStore.TryResolveRowShipType(rec, null, out renameGhostShipType);
            renameGhostOpenFrame = Time.frameCount;
            ParsekLog.Info(Tag, TestCommandRenameVessel.FormatGhostOpenedLine(recId, ghost.persistentId, scene,
                ghost.vesselName, app.appIsLive, renameGhostSeedName, renameGhostSeedType, allowType));
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteRenameGhost(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds(TestCommandRenameVessel.Verb);
            VesselRenameDialog dialog = renameGhostDialog;
            bool alive = dialog != null;
            TMP_InputField nameInput = alive ? ReadDialogField<TMP_InputField>(dialog, DialogNameInputFieldName) : null;
            bool started = nameInput != null
                && string.Equals(nameInput.text, renameGhostSeedName, StringComparison.Ordinal);
            int frames = Time.frameCount - renameGhostOpenFrame;
            TestCommandRenameVessel.GhostPressStep step = TestCommandRenameVessel.DecideGhostPress(
                alive, started, frames, elapsed, budget);
            switch (step)
            {
                case TestCommandRenameVessel.GhostPressStep.KeepWaiting:
                    ParsekLog.VerboseRateLimited("TestCommands", "renamevessel-ghost-wait",
                        $"renamevessel ghost waiting for the dialog rec={renameGhostRecId} frames={Int(frames)}");
                    return;
                case TestCommandRenameVessel.GhostPressStep.DialogLost:
                    FinishRenameGhostError(TestCommandRenameVessel.GhostDialogLostReason, "the dialog closed before the press");
                    return;
                case TestCommandRenameVessel.GhostPressStep.Timeout:
                    TestCommandDiagnostics.Timeout(completionId, completionVerb, elapsed, TestCommandRenameVessel.GhostTimeoutReason);
                    FinishRenameGhostError(TestCommandRenameVessel.GhostTimeoutReason,
                        $"the dialog never built its controls frames={Int(frames)}");
                    return;
            }

            if (!TestCommandRenameVessel.IsGhostSeedOk(renameGhostSeedName, renameGhostSeedType,
                    renameGhostRecording?.VesselName, renameGhostTypeKnown, renameGhostShipType,
                    GhostMapPresence.GhostVesselNamePrefix))
            {
                FinishRenameGhostError(TestCommandRenameVessel.GhostSeedMismatchReason,
                    $"seedName='{renameGhostSeedName}' seedType={renameGhostSeedType} "
                    + $"expectedName='{renameGhostRecording?.VesselName}' "
                    + $"expectedType={(renameGhostTypeKnown ? renameGhostShipType.ToString() : "unknown")}");
                return;
            }

            ToggleGroup typeGroup = ReadDialogField<ToggleGroup>(dialog, DialogTypeGroupFieldName);
            bool typeButtonsShown = typeGroup != null && typeGroup.gameObject.activeSelf;
            try
            {
                if (renameGhostType.HasValue)
                {
                    VesselType want = renameGhostType.Value;
                    TypeButton button = typeButtonsShown ? FindDialogTypeButton(dialog, want) : null;
                    if (button != null && button.gameObject.activeInHierarchy)
                        button.toggle.isOn = true; // the click: stock's OnToggle selects the type
                    VesselType selected = ReadDialogField<VesselType>(dialog, VesselRenameDialogGhostSeedPatch.SeedFieldNames[1]);
                    if (button == null || selected != want)
                    {
                        FinishRenameGhostError(TestCommandRenameVessel.GhostTypeUnavailableReason,
                            $"type={want} typeButtons={(typeButtonsShown ? "shown" : "hidden")} "
                            + $"buttonFound={Bool(button != null)} selected={selected}");
                        return;
                    }
                }

                // The typing: the field's change event runs stock's OnNameFieldModified.
                nameInput.text = renameGhostName;
                string typed = ReadDialogField<string>(dialog, VesselRenameDialogGhostSeedPatch.SeedFieldNames[0]);
                if (!string.Equals(typed, renameGhostName, StringComparison.Ordinal))
                {
                    ParsekLog.Verbose(Tag, "renamevessel ghost: the name field's change event did not reach the dialog; "
                        + "calling its change handler");
                    AccessTools.Method(typeof(VesselRenameDialog), DialogNameModifiedMethodName, new[] { typeof(string) })
                        ?.Invoke(dialog, new object[] { renameGhostName });
                }

                VesselNameGhostRename.ClearLastAccept();
                Button acceptButton = ReadDialogField<Button>(dialog, DialogAcceptButtonFieldName);
                ParsekLog.Info(Tag, $"renamevessel ghost press rec={renameGhostRecId} name='{renameGhostName}' "
                    + $"type={(renameGhostType.HasValue ? renameGhostType.Value.ToString() : TestCommandRenameVessel.NotApplicableToken)} "
                    + $"acceptButton={Bool(acceptButton != null)} interactable={Bool(acceptButton != null && acceptButton.interactable)}");
                if (acceptButton != null) acceptButton.onClick.Invoke(); // OnButtonAccept: onAccept, then Terminate
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                FinishRenameGhostError(TestCommandRenameVessel.AcceptThrewReason, $"{inner.GetType().Name}: {inner.Message}");
                return;
            }

            TestCommandRenameVessel.GhostRenameResult result = ReadGhostRenameResult(typeButtonsShown);
            string reason = TestCommandRenameVessel.DecideGhostResult(result.Outcome, result.LockHeld,
                result.FlyInteractable == true || result.RecoverInteractable == true || result.DeleteInteractable == true);
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            renameGhostDialog = null; // pressed: stock terminates it
            if (reason != null)
            {
                ReleaseRenameDialogLock(reason);
                ParsekLog.Error(Tag, TestCommandRenameVessel.FormatGhostResultLine("renamevessel error reason=" + reason, result));
                ClearTwoPhase();
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, reason, dequeueHead: true);
                return;
            }
            ParsekLog.Info(Tag, TestCommandRenameVessel.FormatGhostResultLine(TestCommandRenameVessel.GhostAppliedHead, result));
            ClearTwoPhase();
            EmitExecutedTerminal(id, seq, verb, "OK", TestCommandRenameVessel.BuildGhostOkPayload(result), null, dequeueHead: true);
        }

        private TestCommandRenameVessel.GhostRenameResult ReadGhostRenameResult(bool typeButtonsShown)
        {
            Vessel ghost = renameGhostVessel;
            VesselNameGhostRename.AcceptRecord accept = VesselNameGhostRename.LastAccept;
            bool acceptIsOurs = accept != null && ghost != null && accept.Pid == ghost.persistentId;
            var r = new TestCommandRenameVessel.GhostRenameResult
            {
                RecId = renameGhostRecId,
                Pid = ghost != null ? ghost.persistentId : 0u,
                Scene = renameGhostScene,
                SeedName = renameGhostSeedName,
                SeedType = renameGhostSeedType,
                TypeButtonsShown = typeButtonsShown,
                NewName = renameGhostName,
                RequestedType = renameGhostType,
                Outcome = acceptIsOurs ? accept.Outcome : "none",
                ProtoName = ghost != null ? ghost.vesselName : null,
                ProtoType = ghost != null ? ghost.vesselType : VesselType.Unknown,
                LockHeld = InputLockManager.GetControlLock(VesselNameGhostRename.RenameDialogLockId) != ControlTypes.None,
            };
            try
            {
                VesselIdentity.Resolution res = VesselNameStore.ResolveRowUniverse(renameGhostRecording, null);
                if (renameGhostRecording != null
                    && res.TryGetIdentity(renameGhostRecording.RecordingId, out VesselIdentity.Identity identity))
                    r.Decision = TestCommandRenameVessel.PickDecision(identity.Guids, VesselNameStore.FindByGuid);
            }
            catch (Exception ex)
            {
                // A report-only read; the rename itself already happened.
                ParsekLog.Warn(Tag, $"renamevessel ghost identity read threw: {ex.GetType().Name}: {ex.Message}");
            }
            if (renameGhostInTrackingStation)
            {
                SpaceTracking tracking = FindObjectOfType<SpaceTracking>();
                if (tracking != null)
                {
                    r.FlyInteractable = tracking.FlyButton != null && tracking.FlyButton.interactable;
                    r.RecoverInteractable = tracking.RecoverButton != null && tracking.RecoverButton.interactable;
                    r.DeleteInteractable = tracking.DeleteButton != null && tracking.DeleteButton.interactable;
                }
            }
            return r;
        }

        private void FinishRenameGhostError(string reason, string detail)
        {
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            ParsekLog.Error(Tag, "renamevessel error reason=" + reason + $" rec={renameGhostRecId ?? string.Empty} "
                + $"scene={renameGhostScene ?? string.Empty} {detail}");
            // ClearTwoPhase closes a dialog still open (ResetRenameGhostState), as Cancel does.
            ClearTwoPhase();
            EmitExecutedTerminal(id, seq, verb, "ERROR", null, reason, dequeueHead: true);
        }

        /// <summary>
        /// Forgets the ghost rename in progress; a dialog it left open is closed the way its
        /// Cancel button closes it (stock's <c>OnButtonDismiss</c>: the dismiss callback, whose one
        /// line removes the <c>vesselRenameDialog</c> lock, then <c>Terminate</c>).
        /// </summary>
        private void ResetRenameGhostState()
        {
            VesselRenameDialog dialog = renameGhostDialog;
            if (dialog != null)
            {
                try
                {
                    dialog.Terminate();
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, $"renamevessel ghost dialog close threw: {ex.GetType().Name}: {ex.Message}");
                }
                ReleaseRenameDialogLock("dialog-closed");
            }
            renameGhostVessel = null;
            renameGhostDialog = null;
            renameGhostRecording = null;
            renameGhostRecId = null;
            renameGhostName = null;
            renameGhostType = null;
            renameGhostScene = null;
            renameGhostInTrackingStation = false;
            renameGhostSeedName = null;
            renameGhostSeedType = VesselType.Unknown;
            renameGhostTypeKnown = false;
            renameGhostShipType = VesselType.Unknown;
            renameGhostOpenFrame = 0;
        }

        private void ReleaseRenameDialogLock(string why)
        {
            string lockId = VesselNameGhostRename.RenameDialogLockId;
            if (InputLockManager.GetControlLock(lockId) == ControlTypes.None) return;
            InputLockManager.RemoveControlLock(lockId);
            ParsekLog.Warn(Tag, $"renamevessel ghost released the '{lockId}' control lock reason={why}");
        }

        /// <summary>Stock's Vessel Info app (the KnowledgeBase app whose header renames the
        /// vessel it shows), or null when the scene has none.</summary>
        private static KbApp_VesselInfo FindVesselInfoApp()
        {
            KnowledgeBase kb = KnowledgeBase.Instance;
            if (kb == null) return null;
            if (!(AccessTools.Field(typeof(KnowledgeBase), KbAppsFieldName)?.GetValue(kb) is List<KbApp> apps)) return null;
            for (int i = 0; i < apps.Count; i++)
                if (apps[i] is KbApp_VesselInfo info && info != null)
                    return info;
            return null;
        }

        private static Vessel ReadPanelVessel(KbAppVessel app)
            => app != null ? AccessTools.Field(typeof(KbAppVessel), KbAppVesselFieldName)?.GetValue(app) as Vessel : null;

        private static T ReadDialogField<T>(VesselRenameDialog dialog, string fieldName)
        {
            object value = AccessTools.Field(typeof(VesselRenameDialog), fieldName)?.GetValue(dialog);
            return value is T t ? t : default;
        }

        private static TypeButton FindDialogTypeButton(VesselRenameDialog dialog, VesselType type)
        {
            for (int i = 0; i < DialogShipTypeButtonFieldNames.Length; i++)
            {
                TypeButton b = ReadDialogField<TypeButton>(dialog, DialogShipTypeButtonFieldNames[i]);
                if (b != null && b.toggle != null && b.type == type)
                    return b;
            }
            return null;
        }
    }
}
