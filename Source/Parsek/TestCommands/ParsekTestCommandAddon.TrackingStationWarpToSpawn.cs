using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin Unity applier for the two-phase <c>TrackingStationWarpToSpawn</c> verb; the
    /// contract and every decision are on <see cref="TestCommandTrackingStationWarpToSpawn"/>.
    ///
    /// <para><b>THE PLAYER'S OWN ROUTE.</b> The ghost's icon click is stock's own handler
    /// (<c>SpaceTracking.onVesselIconClick</c>, which Parsek's ghost patches turn into the
    /// popup), and the press is the popup button's own <c>DialogGUIButton.OptionSelected</c>
    /// behind its own enabled condition. The seam never calls the jump, the spawn or the
    /// selection.</para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private static readonly MethodInfo SpaceTrackingIconClickMethod =
            AccessTools.Method(typeof(SpaceTracking), "onVesselIconClick");

        private string tsWarpRecId;
        private uint tsWarpGhostPid;
        private double tsWarpPromisedUT;
        private double tsWarpLandedUT;
        private TsWarpPhase tsWarpPhase;
        private int tsWarpPhaseStartFrame;

        private void TrackingStationWarpToSpawnImpl(ParsedCommand cmd)
        {
            string recId = ArgOrNull(cmd, TestCommandTrackingStationWarpToSpawn.RecKey);
            string argReason = TestCommandTrackingStationWarpToSpawn.ParseRec(recId);
            if (argReason != null)
            {
                RejectTsWarp(argReason, $"rec={recId ?? string.Empty}");
                return;
            }

            SpaceTracking ts = SpaceTracking.Instance;
            bool recFound = GhostMapPresence.TryGetCommittedRecordingById(recId, out int index, out Recording rec);
            uint ghostPid = recFound ? GhostMapPresence.GetGhostVesselPidForRecording(index) : 0u;
            Vessel ghost = GhostMapPresence.FindGhostMapVesselByPid(ghostPid);
            string gate = TestCommandTrackingStationWarpToSpawn.DecideGate(
                MapScene(HighLogic.LoadedScene), ts != null, recFound, ghost != null,
                SpaceTrackingIconClickMethod != null);
            if (gate != null)
            {
                RejectTsWarp(gate, $"rec={recId} scene={HighLogic.LoadedScene} found={Bool(recFound)} "
                    + $"ghostPid={ghostPid} spawnedPid={(rec != null ? rec.SpawnedVesselPersistentId : 0u)}");
                return;
            }

            tsWarpRecId = recId;
            tsWarpGhostPid = ghostPid;
            tsWarpPromisedUT = double.NaN;
            tsWarpLandedUT = double.NaN;
            SetTsWarpPhase(TsWarpPhase.Opening);
            ParsekLog.Info(Tag, $"tswarp click icon rec={recId} ghostPid={ghostPid} vessel={ghost.vesselName}");
            SpaceTrackingIconClickMethod.Invoke(ts, new object[] { ghost });
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteTrackingStationWarpToSpawn(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds(TestCommandTrackingStationWarpToSpawn.Verb);
            bool expired = DeferralBudget.ShouldTimeout(completionStartedAt, now, budget);
            SpaceTracking ts = MapScene(HighLogic.LoadedScene) == TestCommandScene.TrackingStation
                ? SpaceTracking.Instance : null;
            GhostMapPresence.TryGetCommittedRecordingById(tsWarpRecId, out _, out Recording rec);

            bool popupOpen = false;
            DialogGUIButton button = null;
            bool enabled = false;
            Vessel ship = null;
            bool selected = false;
            if (tsWarpPhase == TsWarpPhase.Opening)
            {
                ParsekTrackingStation host = FindObjectOfType<ParsekTrackingStation>();
                popupOpen = host != null && host.IsGhostPopupOpenForGhost(tsWarpGhostPid);
                List<DialogGUIButton> buttons = popupOpen
                    ? GetDialogButtons(FindPopupByName(ParsekTrackingStation.GhostPopupDialogName))
                    : null;
                // The popup's one button is Warp to Spawn.
                if (buttons != null && buttons.Count == 1 && DialogGuiButtonOptionSelectedMethod != null)
                {
                    button = buttons[0];
                    enabled = button.OptionInteractableCondition == null || button.OptionInteractableCondition();
                }
            }
            else
            {
                uint spawnedPid = rec != null ? rec.SpawnedVesselPersistentId : 0u;
                ship = spawnedPid != 0u ? FindRealVesselByPid(spawnedPid) : null;
                selected = ship != null && ts != null && ReferenceEquals(ts.SelectedVessel, ship);
            }

            int framesInPhase = Time.frameCount - tsWarpPhaseStartFrame;
            TsWarpPollAction action = TestCommandTrackingStationWarpToSpawn.DecidePoll(
                tsWarpPhase, ts != null, framesInPhase, popupOpen, button != null, enabled,
                ship != null, selected, expired);
            switch (action)
            {
                case TsWarpPollAction.NotYet:
                    return;

                case TsWarpPollAction.PopupNotOpened:
                    FinishTsWarp("ERROR", null, TestCommandTrackingStationWarpToSpawn.PopupNotOpenedReason,
                        $"popupOpen={Bool(popupOpen)} button={Bool(button != null)}", elapsed);
                    return;

                case TsWarpPollAction.ButtonGreyed:
                    FinishTsWarp("REJECTED", null, TestCommandTrackingStationWarpToSpawn.ButtonGreyedReason,
                        $"label='{ButtonLabel(button)}'", elapsed);
                    // A click away from the popup: it closes on the next tick.
                    GhostTrackingStationSelection.ClearSelectedGhost("seam tswarp button greyed");
                    return;

                case TsWarpPollAction.Press:
                    tsWarpPromisedUT = rec != null ? rec.EndUT : double.NaN;
                    ParsekLog.Info(Tag, TestCommandTrackingStationWarpToSpawn.FormatPressedLine(
                        tsWarpRecId, tsWarpGhostPid, ButtonLabel(button),
                        Planetarium.GetUniversalTime(), tsWarpPromisedUT));
                    DialogGuiButtonOptionSelectedMethod.Invoke(button, null);
                    tsWarpLandedUT = Planetarium.GetUniversalTime();
                    SetTsWarpPhase(TsWarpPhase.Pressed);
                    return;

                case TsWarpPollAction.NotSpawned:
                case TsWarpPollAction.NotSelected:
                    FinishTsWarp("ERROR", null,
                        action == TsWarpPollAction.NotSpawned
                            ? TestCommandTrackingStationWarpToSpawn.NotSpawnedReason
                            : TestCommandTrackingStationWarpToSpawn.NotSelectedReason,
                        $"spawnedPid={(rec != null ? rec.SpawnedVesselPersistentId : 0u)} ship={Bool(ship != null)} "
                        + $"selected={(ts.SelectedVessel != null ? ts.SelectedVessel.persistentId : 0u)}", elapsed);
                    return;

                case TsWarpPollAction.Ok:
                    FinishTsWarp("OK", TestCommandTrackingStationWarpToSpawn.BuildOkPayload(
                        tsWarpRecId, tsWarpGhostPid, tsWarpPromisedUT, tsWarpLandedUT, ship.persistentId,
                        ship.vesselName, ts.FlyButton != null && ts.FlyButton.interactable), null, null, elapsed);
                    return;

                case TsWarpPollAction.LeftTrackingStation:
                    FinishTsWarp("ERROR", null, TestCommandTrackingStationWarpToSpawn.LeftTrackingStationReason,
                        $"phase={tsWarpPhase} scene={HighLogic.LoadedScene}", elapsed);
                    return;

                case TsWarpPollAction.Timeout:
                    TestCommandDiagnostics.Timeout(completionId, completionVerb, elapsed,
                        TestCommandTrackingStationWarpToSpawn.TimeoutReason);
                    FinishTsWarp("ERROR", null, TestCommandTrackingStationWarpToSpawn.TimeoutReason,
                        $"phase={tsWarpPhase} ship={Bool(ship != null)} selected={Bool(selected)}", elapsed);
                    return;
            }
        }

        private static string ButtonLabel(DialogGUIButton button)
            => button.GetString != null ? button.GetString() : button.OptionText;

        private void SetTsWarpPhase(TsWarpPhase phase)
        {
            tsWarpPhase = phase;
            tsWarpPhaseStartFrame = Time.frameCount;
        }

        private void FinishTsWarp(string verdict, List<KeyValuePair<string, string>> payload,
            string reason, string detail, double elapsed)
        {
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            string recId = tsWarpRecId;
            uint ghostPid = tsWarpGhostPid;
            ClearTwoPhase();
            if (verdict == "OK")
            {
                ParsekLog.Info(Tag, TestCommandTrackingStationWarpToSpawn.FormatCompleteLine(payload));
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }
            string line = $"tswarp {(verdict == "REJECTED" ? "rejected" : "error")} reason={reason} rec={recId} "
                + $"ghostPid={ghostPid} {detail} "
                + $"elapsed={elapsed.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}s";
            if (verdict == "REJECTED") ParsekLog.Warn(Tag, line);
            else ParsekLog.Error(Tag, line);
            EmitExecutedTerminal(id, seq, verb, verdict, null, reason, dequeueHead: true);
        }

        private void RejectTsWarp(string reason, string detail)
        {
            ParsekLog.Warn(Tag, $"tswarp rejected reason={reason} {detail}");
            SetExecResult("REJECTED", null, reason);
        }
    }
}
