using System.Collections.Generic;
using System.Globalization;
using KSP.UI.Screens;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin Unity applier for the two Tracking Station route verbs,
    /// <c>GoToTrackingStation</c> and <c>LeaveTrackingStation</c>. The contract and every
    /// decision are on <see cref="TestCommandTrackingStationRoute"/>; this file only samples
    /// live state, presses the stock control a player presses (the Tracking Station
    /// building's own <c>SpaceCenterBuilding.OnLeftClick</c>, or the <c>SpaceTracking.LeaveBtn</c>
    /// listener) and polls the settled scene. The persist and the scene load are stock's own
    /// (<c>TrackingStationBuilding.OnClicked</c> / <c>BtnOnClick_LeaveTrackingStation</c>), so
    /// Parsek sees the in-session scene change a player's click produces.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private TsRouteDirection tsRouteDirection;
        private TsRoutePhase tsRoutePhase;
        private int tsRoutePhaseStartFrame;
        private int tsRouteTsUpFrame = -1;
        private bool tsRouteIntroPressed;
        private bool tsRouteKscIntroPressed;

        private void GoToTrackingStationImpl(ParsedCommand cmd)
        {
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            TrackingStationBuilding building = scene == TestCommandScene.SpaceCenter
                ? Object.FindObjectOfType<TrackingStationBuilding>() : null;
            GameParameters.SpaceCenterParams sc = HighLogic.CurrentGame != null
                ? HighLogic.CurrentGame.Parameters.SpaceCenter : null;
            bool canGoIn = sc == null || sc.CanGoInTrackingStation;
            bool open = building != null && building.IsOpen();
            float damage = building != null ? building.GetStructureDamage() : 0f;
            bool mergeDialogPending = ParsekScenario.MergeDialogPending;

            string reason = TestCommandTrackingStationRoute.DecideEnterGate(
                scene, mergeDialogPending, building != null, open, canGoIn, damage);
            string detail = $"scene={HighLogic.LoadedScene} mergeDialogPending={Bool(mergeDialogPending)} "
                + $"building={Bool(building != null)} open={Bool(open)} allowed={Bool(canGoIn)} "
                + $"damage={damage.ToString("F0", CultureInfo.InvariantCulture)}";
            if (reason != null)
            {
                RejectTsRoute(TsRouteDirection.Enter, reason, detail);
                return;
            }

            ParsekLog.Info(Tag, $"gototrackingstation start {detail} ut="
                + Planetarium.GetUniversalTime().ToString("F1", CultureInfo.InvariantCulture));
            BeginTsRoute(TsRouteDirection.Enter);
            SetExecResult(PendingVerdict, null, null);
        }

        private void LeaveTrackingStationImpl(ParsedCommand cmd)
        {
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            SpaceTracking ts = scene == TestCommandScene.TrackingStation ? SpaceTracking.Instance : null;
            GameParameters.TrackingStationParams tsp = HighLogic.CurrentGame != null
                ? HighLogic.CurrentGame.Parameters.TrackingStation : null;
            bool canLeave = tsp == null || tsp.CanLeaveToSpaceCenter;
            bool missionBuilder = HighLogic.CurrentGame != null
                && HighLogic.CurrentGame.Mode == Game.Modes.MISSION_BUILDER;
            bool mergeDialogPending = ParsekScenario.MergeDialogPending;

            string reason = TestCommandTrackingStationRoute.DecideLeaveGate(
                scene, ts != null, mergeDialogPending, canLeave, missionBuilder);
            string detail = $"scene={HighLogic.LoadedScene} trackingStationUp={Bool(ts != null)} "
                + $"mergeDialogPending={Bool(mergeDialogPending)} canLeaveToSpaceCenter={Bool(canLeave)} "
                + $"missionBuilder={Bool(missionBuilder)}";
            if (reason != null)
            {
                RejectTsRoute(TsRouteDirection.Leave, reason, detail);
                return;
            }

            ParsekLog.Info(Tag, $"leavetrackingstation start {detail} ut="
                + Planetarium.GetUniversalTime().ToString("F1", CultureInfo.InvariantCulture));
            BeginTsRoute(TsRouteDirection.Leave);
            SetExecResult(PendingVerdict, null, null);
        }

        private void BeginTsRoute(TsRouteDirection direction)
        {
            tsRouteDirection = direction;
            tsRouteIntroPressed = false;
            tsRouteKscIntroPressed = false;
            tsRouteTsUpFrame = -1;
            SetTsRoutePhase(TsRoutePhase.AwaitingControl);
        }

        // The new-game Space Center intro (kscComplete = False) holds the tutorial window's
        // pointer lock over KSC_FACILITIES while the OS cursor rests on it. Its button's own
        // callback sets kscComplete, closes the window (dropping the lock) and saves
        // persistent, what the player's click does; a missing button lets the wait run out.
        private void PressKscIntro(string prefix)
        {
            DialogGUIButton introButton = FindNewGameIntroButton(out string introDetail);
            if (introButton == null || DialogGuiButtonOptionSelectedMethod == null)
            {
                ParsekLog.Warn(Tag, $"{prefix} dismiss ksc intro: no intro button ({introDetail}) "
                    + "- the tutorial window lock will run out the wait");
                return;
            }
            ParsekLog.Info(Tag, $"{prefix} dismiss ksc intro - stock new-game Space Center intro window holds lock "
                + $"{TestCommandEditorRoute.TutorialWindowLockId} over KSC_FACILITIES (pointer over the window); "
                + $"pressing its button '{introButton.OptionText}' ({introDetail})");
            DialogGuiButtonOptionSelectedMethod.Invoke(introButton, null);
        }

        private void TryCompleteTrackingStationRoute(double now)
        {
            TsRouteDirection dir = tsRouteDirection;
            string prefix = TestCommandTrackingStationRoute.LogPrefix(dir);
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds(TestCommandTrackingStationRoute.VerbFor(dir));
            bool expired = DeferralBudget.ShouldTimeout(completionStartedAt, now, budget);
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            bool gameLoaded = HighLogic.CurrentGame != null;
            SpaceTracking ts = scene == TestCommandScene.TrackingStation ? SpaceTracking.Instance : null;
            bool tsUp = ts != null;
            if (tsUp && tsRouteTsUpFrame < 0)
                tsRouteTsUpFrame = Time.frameCount;

            int framesInPhase = dir == TsRouteDirection.Enter && tsRoutePhase == TsRoutePhase.Transitioning
                ? (tsRouteTsUpFrame < 0 ? 0 : Time.frameCount - tsRouteTsUpFrame)
                : Time.frameCount - tsRoutePhaseStartFrame;
            bool controlUsable = dir == TsRouteDirection.Enter
                ? !InputLockManager.IsLocked(ControlTypes.KSC_FACILITIES)
                : tsUp && ts.LeaveBtn != null && ts.LeaveBtn.interactable;
            bool introLockHeld = tsUp
                && InputLockManager.lockStack.ContainsKey(TestCommandTrackingStationRoute.IntroLockId);

            if (!expired && TestCommandTrackingStationRoute.ShouldPressKscIntro(
                    dir, tsRoutePhase, scene, controlUsable,
                    TestCommandEditorRoute.LockHeldOnlyByTutorialWindow(
                        InputLockManager.lockStack, TestCommandTrackingStationRoute.KscFacilitiesLockBit),
                    tsRouteKscIntroPressed))
            {
                tsRouteKscIntroPressed = true;
                PressKscIntro(prefix);
                return;
            }

            TsRoutePollAction action = TestCommandTrackingStationRoute.DecidePoll(
                dir, tsRoutePhase, scene, gameLoaded, tsUp, framesInPhase, controlUsable,
                introLockHeld, tsRouteIntroPressed, expired);

            switch (action)
            {
                case TsRoutePollAction.NotYet:
                    return;

                case TsRoutePollAction.Press:
                {
                    int waited = Time.frameCount - tsRoutePhaseStartFrame;
                    ParsekLog.Info(Tag, TestCommandTrackingStationRoute.FormatDrivingLine(
                        dir, HighLogic.LoadedScene.ToString(), waited, Planetarium.GetUniversalTime()));
                    SetTsRoutePhase(TsRoutePhase.Transitioning);
                    if (dir == TsRouteDirection.Enter)
                    {
                        TrackingStationBuilding building = Object.FindObjectOfType<TrackingStationBuilding>();
                        if (building == null)
                        {
                            FinishTsRoute("REJECTED", TestCommandTrackingStationRoute.GoBuildingNotFoundReason,
                                "the building vanished before the click", elapsed);
                            return;
                        }
                        // The mouse click on the building: stock's damage check, then
                        // EnterBuilding -> TrackingStationBuilding.OnClicked, which saves
                        // persistent and loads TRACKSTATION.
                        building.OnLeftClick();
                    }
                    else
                    {
                        // Stock's BtnOnClick_LeaveTrackingStation: save persistent, load SPACECENTER.
                        ts.LeaveBtn.onClick.Invoke();
                    }
                    return;
                }

                case TsRoutePollAction.DismissIntro:
                {
                    if (tsRouteIntroPressed) return;
                    tsRouteIntroPressed = true;
                    DialogGUIButton introButton = FindNewGameIntroButton(out string introDetail);
                    if (introButton == null || DialogGuiButtonOptionSelectedMethod == null)
                    {
                        ParsekLog.Warn(Tag, $"{prefix} dismiss intro: no intro button ({introDetail}) "
                            + "- the lock will run out the wait");
                        return;
                    }
                    ParsekLog.Info(Tag, $"{prefix} dismiss intro - stock new-game Tracking Station intro "
                        + $"holds lock {TestCommandTrackingStationRoute.IntroLockId}; pressing its button "
                        + $"'{introButton.OptionText}' ({introDetail})");
                    // The page button's own callback: tsComplete = true, CloseTutorialWindow,
                    // SaveGame - what the player's click does.
                    DialogGuiButtonOptionSelectedMethod.Invoke(introButton, null);
                    return;
                }

                case TsRoutePollAction.IntroNotDismissed:
                    FinishTsRoute("ERROR", TestCommandTrackingStationRoute.IntroNotDismissedReason(dir),
                        $"lock={TestCommandTrackingStationRoute.IntroLockId} pressed={Bool(tsRouteIntroPressed)}",
                        elapsed);
                    return;

                case TsRoutePollAction.ControlLocked:
                {
                    string holders = TestCommandEditorRoute.FormatLockHolders(
                        InputLockManager.lockStack, TestCommandTrackingStationRoute.ControlLockBit(dir),
                        TestCommandEditorRoute.MaxLockHoldersListed);
                    FinishTsRoute("REJECTED", TestCommandTrackingStationRoute.ControlLockedReason(dir),
                        $"framesWaited={Int(framesInPhase)} kscIntroPressed={Bool(tsRouteKscIntroPressed)} "
                        + $"{holders} - stock ignores the control under "
                        + "these locks; nothing was pressed", elapsed);
                    return;
                }

                case TsRoutePollAction.Ok:
                {
                    string id = completionId; long seq = completionSeq; string verb = completionVerb;
                    string sceneName = HighLogic.LoadedScene.ToString();
                    bool introDismissed = tsRouteIntroPressed;
                    ClearTwoPhase();
                    ParsekLog.Info(Tag, TestCommandTrackingStationRoute.FormatCompleteLine(
                        dir, sceneName, introDismissed, elapsed));
                    EmitExecutedTerminal(id, seq, verb, "OK",
                        TestCommandTrackingStationRoute.BuildOkPayload(sceneName, introDismissed),
                        null, dequeueHead: true);
                    return;
                }

                case TsRoutePollAction.ReturnedToMenu:
                    FinishTsRoute("ERROR", TestCommandTrackingStationRoute.ReturnedToMenuReason(dir),
                        $"phase={tsRoutePhase}", elapsed);
                    return;

                case TsRoutePollAction.Timeout:
                    TestCommandDiagnostics.Timeout(completionId, completionVerb, elapsed,
                        TestCommandTrackingStationRoute.TimeoutReason(dir));
                    FinishTsRoute("ERROR", TestCommandTrackingStationRoute.TimeoutReason(dir),
                        $"phase={tsRoutePhase} scene={HighLogic.LoadedScene} tsUp={Bool(tsUp)} "
                        + $"controlUsable={Bool(controlUsable)} introLock={Bool(introLockHeld)}", elapsed);
                    return;
            }
        }

        private void FinishTsRoute(string verdict, string reason, string detail, double elapsed)
        {
            string prefix = TestCommandTrackingStationRoute.LogPrefix(tsRouteDirection);
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            ClearTwoPhase();
            string line = $"{prefix} {(verdict == "REJECTED" ? "rejected" : "error")} reason={reason} "
                + $"{detail} elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s";
            if (verdict == "REJECTED") ParsekLog.Warn(Tag, line);
            else ParsekLog.Error(Tag, line);
            EmitExecutedTerminal(id, seq, verb, verdict, null, reason, dequeueHead: true);
        }

        private void SetTsRoutePhase(TsRoutePhase phase)
        {
            if (tsRoutePhase != phase)
                ParsekLog.Verbose(Tag, $"{TestCommandTrackingStationRoute.LogPrefix(tsRouteDirection)} "
                    + $"phase {tsRoutePhase} -> {phase}");
            tsRoutePhase = phase;
            tsRoutePhaseStartFrame = Time.frameCount;
        }

        private void RejectTsRoute(TsRouteDirection direction, string reason, string detail)
        {
            ParsekLog.Warn(Tag, $"{TestCommandTrackingStationRoute.LogPrefix(direction)} rejected "
                + $"reason={reason} {detail}");
            SetExecResult("REJECTED", null, reason);
        }
    }
}
