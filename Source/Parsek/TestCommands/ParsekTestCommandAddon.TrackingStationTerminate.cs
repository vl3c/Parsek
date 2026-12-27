using System;
using System.Collections.Generic;
using System.Globalization;
using KSP.UI.Screens;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin Unity applier for the two-phase <c>TrackingStationTerminate</c> verb; the
    /// contract and every decision are on <see cref="TestCommandTrackingStationTerminate"/>.
    ///
    /// <para><b>STOCK CONTROLS, IN A PLAYER'S ORDER.</b> <c>SpaceTracking.SetVessel(v, true)</c>
    /// (what a list-row click calls), the <c>DeleteButton</c>'s own <c>onClick</c>, and the
    /// confirm button's own <c>DialogGUIButton.OptionSelected</c> (its callback is stock's
    /// <c>OnVesselDeleteConfirm</c>, so Parsek's <c>GhostTrackingDeletePatch</c> prefix runs
    /// exactly as for a click). A Delete that Parsek greyed for a claimed vessel is read off
    /// the button itself. The seam fires no event; it LISTENS to <c>onVesselTerminated</c>.</para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private uint tsTerminatePid;
        private Guid tsTerminateGuid;
        private string tsTerminateName;
        private TsTerminatePhase tsTerminatePhase;
        private int tsTerminatePhaseStartFrame;
        private bool tsTerminateObserved;
        private double tsTerminateUT;
        private readonly List<ProtoCrewMember> tsTerminateCrew = new List<ProtoCrewMember>();
        private bool tsTerminateListenerAdded;

        private void TrackingStationTerminateImpl(ParsedCommand cmd)
        {
            string pidArg = ArgOrNull(cmd, TestCommandTrackingStationTerminate.PidKey);
            string argReason = TestCommandTrackingStationTerminate.ParsePid(pidArg, out uint pid);
            if (argReason != null)
            {
                RejectTsTerminate(argReason, $"pid={pidArg ?? string.Empty}");
                return;
            }

            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            bool tsUp = scene == TestCommandScene.TrackingStation && SpaceTracking.Instance != null;
            bool isGhost = GhostMapPresence.IsGhostMapVessel(pid);
            Vessel target = FindRealVesselByPid(pid);
            bool owned = target != null && target.DiscoveryInfo != null
                && target.DiscoveryInfo.Level == DiscoveryLevels.Owned;
            string gate = TestCommandTrackingStationTerminate.DecideGate(
                scene, tsUp, isGhost, target != null, owned);
            if (gate != null)
            {
                string detail = $"pid={pid.ToString(CultureInfo.InvariantCulture)} scene={HighLogic.LoadedScene} "
                    + $"ghost={Bool(isGhost)} found={Bool(target != null)} owned={Bool(owned)}";
                if (target != null)
                    detail += $" vessel={target.vesselName} situation={target.situation}";
                RejectTsTerminate(gate, detail);
                return;
            }

            tsTerminatePid = pid;
            tsTerminateGuid = target.id;
            tsTerminateName = target.vesselName;
            tsTerminateObserved = false;
            tsTerminateUT = double.NaN;
            tsTerminateCrew.Clear();
            tsTerminateCrew.AddRange(target.GetVesselCrew());
            SetTsTerminatePhase(TsTerminatePhase.Selecting);
            AddTsTerminateListener();
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteTrackingStationTerminate(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds(TestCommandTrackingStationTerminate.Verb);
            bool expired = DeferralBudget.ShouldTimeout(completionStartedAt, now, budget);
            SpaceTracking ts = MapScene(HighLogic.LoadedScene) == TestCommandScene.TrackingStation
                ? SpaceTracking.Instance : null;
            int framesInPhase = Time.frameCount - tsTerminatePhaseStartFrame;
            Vessel selected = ts != null ? ts.SelectedVessel : null;
            bool vesselSelected = selected != null && selected.id == tsTerminateGuid;
            bool deleteInteractable = ts != null && ts.DeleteButton != null && ts.DeleteButton.interactable;
            PopupDialog confirm = tsTerminatePhase == TsTerminatePhase.Confirming
                ? FindPopupByName(TestCommandTrackingStationTerminate.ConfirmDialogName) : null;
            Vessel live = FindRealVesselByPid(tsTerminatePid);
            bool present = live != null && live.id == tsTerminateGuid;

            TsTerminatePollAction action = TestCommandTrackingStationTerminate.DecidePoll(
                tsTerminatePhase, ts != null, framesInPhase, vesselSelected, deleteInteractable,
                confirm != null, present, expired);

            CultureInfo ic = CultureInfo.InvariantCulture;
            switch (action)
            {
                case TsTerminatePollAction.NotYet:
                    return;

                case TsTerminatePollAction.SelectVessel:
                    // Stock drops a second SetVessel in one frame, so the read-back is the
                    // next poll's; a vessel not listed yet is retried the same way.
                    if (present) ts.SetVessel(live, true);
                    return;

                case TsTerminatePollAction.SelectFailed:
                    FinishTsTerminate("ERROR", null, TestCommandTrackingStationTerminate.SelectFailedReason,
                        $"present={Bool(present)} selected="
                        + (selected != null ? selected.persistentId.ToString(ic) : "none"), elapsed);
                    return;

                case TsTerminatePollAction.ButtonLocked:
                    FinishTsTerminate("REJECTED", null, TestCommandTrackingStationTerminate.ButtonLockedReason,
                        $"vessel={selected.vesselName} situation={selected.situation} "
                        + $"recoverable={Bool(selected.IsRecoverable)} "
                        + $"canAbort={Bool(HighLogic.CurrentGame.Parameters.TrackingStation.CanAbortVessel)}",
                        elapsed);
                    return;

                case TsTerminatePollAction.PressDelete:
                    ParsekLog.Info(Tag, TestCommandTrackingStationTerminate.FormatPressedLine(
                        tsTerminatePid, tsTerminateName, selected.situation.ToString(),
                        tsTerminateCrew.Count, Planetarium.GetUniversalTime()));
                    // Stock's BtnOnClick_DeleteSelectedVessel: lockUI + the confirm popup.
                    ts.DeleteButton.onClick.Invoke();
                    SetTsTerminatePhase(TsTerminatePhase.Confirming);
                    return;

                case TsTerminatePollAction.ConfirmNotFound:
                    FinishTsTerminate("ERROR", null, TestCommandTrackingStationTerminate.ConfirmNotFoundReason,
                        "dialog=" + TestCommandTrackingStationTerminate.ConfirmDialogName, elapsed);
                    return;

                case TsTerminatePollAction.AnswerConfirm:
                {
                    DialogGUIButton button = FindDialogButtonByCallback(
                        confirm, TestCommandTrackingStationTerminate.ConfirmCallbackMethodName);
                    if (button == null || DialogGuiButtonOptionSelectedMethod == null)
                    {
                        FinishTsTerminate("ERROR", null, TestCommandTrackingStationTerminate.ConfirmNotFoundReason,
                            "button=" + TestCommandTrackingStationTerminate.ConfirmCallbackMethodName, elapsed);
                        return;
                    }
                    // The button's own callback: OnVesselDeleteConfirm (onVesselTerminated fires
                    // synchronously inside it) and then the popup's dismiss.
                    DialogGuiButtonOptionSelectedMethod.Invoke(button, null);
                    if (!tsTerminateObserved)
                    {
                        FinishTsTerminate("ERROR", null, TestCommandTrackingStationTerminate.NotTerminatedReason,
                            "the confirm fired no onVesselTerminated for the vessel", elapsed);
                        return;
                    }
                    SetTsTerminatePhase(TsTerminatePhase.Terminated);
                    return;
                }

                case TsTerminatePollAction.NotRemoved:
                    FinishTsTerminate("ERROR", null, TestCommandTrackingStationTerminate.NotRemovedReason,
                        $"still in FlightGlobals.Vessels {Int(framesInPhase)} frames after the confirm", elapsed);
                    return;

                case TsTerminatePollAction.Ok:
                    FinishTsTerminate("OK", TestCommandTrackingStationTerminate.BuildOkPayload(
                        tsTerminatePid, tsTerminateName, tsTerminateCrew.Count, tsTerminateUT),
                        null, null, elapsed);
                    return;

                case TsTerminatePollAction.LeftTrackingStation:
                    FinishTsTerminate("ERROR", null, TestCommandTrackingStationTerminate.LeftTrackingStationReason,
                        $"phase={tsTerminatePhase} scene={HighLogic.LoadedScene}", elapsed);
                    return;

                case TsTerminatePollAction.Timeout:
                    TestCommandDiagnostics.Timeout(completionId, completionVerb, elapsed,
                        TestCommandTrackingStationTerminate.TimeoutReason);
                    FinishTsTerminate("ERROR", null, TestCommandTrackingStationTerminate.TimeoutReason,
                        $"phase={tsTerminatePhase} observed={Bool(tsTerminateObserved)} present={Bool(present)}",
                        elapsed);
                    return;
            }
        }

        private void FinishTsTerminate(string verdict, List<KeyValuePair<string, string>> payload,
            string reason, string detail, double elapsed)
        {
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            uint pid = tsTerminatePid;
            string vesselName = tsTerminateName;
            double ut = tsTerminateUT;
            var crew = new List<string>();
            for (int i = 0; i < tsTerminateCrew.Count; i++)
            {
                ProtoCrewMember pcm = tsTerminateCrew[i];
                crew.Add(TestCommandTrackingStationTerminate.FormatCrewStatus(
                    pcm.name, pcm.rosterStatus.ToString(), pcm.UTaR));
            }
            ClearTwoPhase();
            if (verdict == "OK")
            {
                ParsekLog.Info(Tag, TestCommandTrackingStationTerminate.FormatCompleteLine(
                    pid, vesselName, ut, string.Join(",", crew.ToArray()), elapsed));
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }
            CultureInfo ic = CultureInfo.InvariantCulture;
            string line = $"tsterminate {(verdict == "REJECTED" ? "rejected" : "error")} reason={reason} "
                + $"pid={pid.ToString(ic)} {detail} elapsed={elapsed.ToString("F1", ic)}s";
            if (verdict == "REJECTED") ParsekLog.Warn(Tag, line);
            else ParsekLog.Error(Tag, line);
            EmitExecutedTerminal(id, seq, verb, verdict, null, reason, dequeueHead: true);
        }

        private void SetTsTerminatePhase(TsTerminatePhase phase)
        {
            tsTerminatePhase = phase;
            tsTerminatePhaseStartFrame = Time.frameCount;
        }

        private void AddTsTerminateListener()
        {
            if (tsTerminateListenerAdded) return;
            GameEvents.onVesselTerminated.Add(OnTsTerminateObserved);
            tsTerminateListenerAdded = true;
        }

        // Idempotent; also called from ClearTwoPhase so a timeout or a completion throw never
        // leaves the listener attached.
        private void RemoveTsTerminateListener()
        {
            tsTerminateCrew.Clear();
            if (!tsTerminateListenerAdded) return;
            GameEvents.onVesselTerminated.Remove(OnTsTerminateObserved);
            tsTerminateListenerAdded = false;
        }

        private void OnTsTerminateObserved(ProtoVessel pv)
        {
            if (pv == null || pv.vesselID != tsTerminateGuid) return;
            tsTerminateObserved = true;
            tsTerminateUT = Planetarium.GetUniversalTime();
            ParsekLog.Info(Tag, "tsterminate observed onVesselTerminated pid="
                + pv.persistentId.ToString(CultureInfo.InvariantCulture) + " vessel=" + pv.vesselName);
        }

        private void RejectTsTerminate(string reason, string detail)
        {
            ParsekLog.Warn(Tag, $"tsterminate rejected reason={reason} {detail}");
            SetExecResult("REJECTED", null, reason);
        }
    }
}
