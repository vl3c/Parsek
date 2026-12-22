using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>Which way a Tracking Station route verb drives.</summary>
    internal enum TsRouteDirection
    {
        /// <summary><c>GoToTrackingStation</c>: Space Center -> Tracking Station.</summary>
        Enter,
        /// <summary><c>LeaveTrackingStation</c>: Tracking Station -> Space Center.</summary>
        Leave,
    }

    /// <summary>Where a Tracking Station route verb stands between polls.</summary>
    internal enum TsRoutePhase
    {
        /// <summary>Gated, nothing pressed yet: waiting for the stock control to be usable
        /// (the KSC facilities unlocked, or the Leave button interactable).</summary>
        AwaitingControl,
        /// <summary>The stock control was pressed; waiting for the destination scene.</summary>
        Transitioning,
    }

    /// <summary>What one completion poll of a Tracking Station route verb does.</summary>
    internal enum TsRoutePollAction
    {
        NotYet,
        /// <summary>Press the stock control (the building click, or Leave).</summary>
        Press,
        /// <summary>Press the new-game Tracking Station intro's own button.</summary>
        DismissIntro,
        /// <summary>The intro lock outlived the wait: terminal ERROR.</summary>
        IntroNotDismissed,
        /// <summary>The control stayed locked for the whole wait: late REJECTED (nothing
        /// was pressed).</summary>
        ControlLocked,
        Ok,
        ReturnedToMenu,
        Timeout,
    }

    /// <summary>
    /// Pure half of the two automation-only seam verbs that move between the Space Center
    /// and the Tracking Station the way a player does, inside one session: the in-session
    /// scene change (<c>LoadReconcilePolicy</c> classifies its load <c>InSessionOther</c>),
    /// which <c>LoadGame scene=trackstation</c> cannot reach because that is a cold save
    /// load.
    ///
    /// <para><c>GoToTrackingStation</c> (no args), issued at the Space Center, is the
    /// building click. Stock order (decompiled KSP 1.12.5):
    /// <c>SpaceCenterBuilding.OnMouseDown / OnMouseUp</c> do nothing while a control lock
    /// covers <c>KSC_FACILITIES</c>; otherwise <c>OnLeftClick</c> (structural damage under
    /// 70%, else the repair context menu) -> <c>EnterBuilding</c> (a game scene) ->
    /// <c>TrackingStationBuilding.OnClicked</c>, which returns in a non-resumable scenario
    /// (<c>IsOpen</c> false), pops the "FacilityLocked" dialog when
    /// <c>Parameters.SpaceCenter.CanGoInTrackingStation</c> is false, and otherwise runs
    /// <c>GamePersistence.SaveGame("persistent", ...)</c> then
    /// <c>HighLogic.LoadScene(GameScenes.TRACKSTATION)</c>. The seam waits out a
    /// <c>KSC_FACILITIES</c> lock for <see cref="ControlWaitFrames"/> (stock ignores a click
    /// under it; a lock that outlives the wait is a late REJECTED naming its holders), then
    /// calls <c>OnLeftClick</c>. OK once the Tracking Station has drawn
    /// <see cref="TrackingStationSettleFrames"/> frames; a new-game Tracking Station intro
    /// (<c>intro_TS</c> lock) is closed through its own button first, as a player must.</para>
    ///
    /// <para><c>LeaveTrackingStation</c> (no args), issued in the Tracking Station, is the
    /// Leave button: <c>SpaceTracking.LeaveBtn</c> -> <c>BtnOnClick_LeaveTrackingStation</c>,
    /// which saves <c>persistent</c> and loads SPACECENTER when
    /// <c>Parameters.TrackingStation.CanLeaveToSpaceCenter</c> (a mission-builder game starts
    /// the mission editor instead; a game that may only leave to the main menu loads
    /// MAINMENU). Stock greys Leave while a lock covers <c>TRACKINGSTATION_UI</c>; the seam
    /// waits for it to be interactable (closing the intro on the way) and refuses late,
    /// naming the locks, when it never is. OK once the Space Center settled with a game.</para>
    ///
    /// <para>Neither passes Parsek's scene-exit prefix (<c>SceneExitInterceptor</c> acts only
    /// when the loaded scene is FLIGHT), so there is no wedge gate; a Parsek merge dialog up
    /// at dispatch refuses instead (<c>ParsekScenario.MergeDialogPending</c>): the player's
    /// click would land under its input lock. TWO-PHASE, RequiresGameLoaded, 120 s each
    /// (the ExitToSpaceCenter class: a scene change that re-reads no save). The vocabularies
    /// are mirrored by <c>hlib.TSROUTE_*</c> (TrackingStationRouteSourceSyncTests).</para>
    /// </summary>
    internal static class TestCommandTrackingStationRoute
    {
        internal const string GoVerb = "GoToTrackingStation";
        internal const string LeaveVerb = "LeaveTrackingStation";

        // ---- GoToTrackingStation REJECTED (nothing clicked) ----
        internal const string GoWrongSceneReason = "gototrackingstation-wrong-scene";
        internal const string GoMergeDialogPendingReason = "gototrackingstation-merge-dialog-pending";
        internal const string GoBuildingNotFoundReason = "gototrackingstation-building-not-found";
        internal const string GoFacilityClosedReason = "gototrackingstation-facility-closed";
        internal const string GoFacilitiesLockedReason = "gototrackingstation-facilities-locked";

        // ---- LeaveTrackingStation REJECTED (nothing pressed) ----
        internal const string LeaveWrongSceneReason = "leavetrackingstation-wrong-scene";
        internal const string LeaveMergeDialogPendingReason = "leavetrackingstation-merge-dialog-pending";
        internal const string LeaveNotAllowedReason = "leavetrackingstation-not-allowed";
        internal const string LeaveLockedReason = "leavetrackingstation-leave-locked";

        // ---- ERROR (the control was pressed, or the intro could not be closed) ----
        internal const string GoReturnedToMenuReason = "gototrackingstation-returned-to-menu";
        internal const string GoTimeoutReason = "gototrackingstation-timeout";
        internal const string GoIntroNotDismissedReason = "gototrackingstation-intro-not-dismissed";
        internal const string LeaveReturnedToMenuReason = "leavetrackingstation-returned-to-menu";
        internal const string LeaveTimeoutReason = "leavetrackingstation-timeout";
        internal const string LeaveIntroNotDismissedReason = "leavetrackingstation-intro-not-dismissed";

        /// <summary>The REJECTED vocabulary of both verbs, each verb's in gate order.
        /// <c>hlib.TSROUTE_REFUSAL_REASONS</c> mirrors it.</summary>
        internal static readonly string[] Reasons =
        {
            "gototrackingstation-wrong-scene",
            "gototrackingstation-merge-dialog-pending",
            "gototrackingstation-building-not-found",
            "gototrackingstation-facility-closed",
            "gototrackingstation-facilities-locked",
            "leavetrackingstation-wrong-scene",
            "leavetrackingstation-merge-dialog-pending",
            "leavetrackingstation-not-allowed",
            "leavetrackingstation-leave-locked",
        };

        /// <summary>The ERROR vocabulary of both verbs. <c>hlib.TSROUTE_POST_ACT_REASONS</c>
        /// mirrors it.</summary>
        internal static readonly string[] ErrorReasons =
        {
            "gototrackingstation-returned-to-menu",
            "gototrackingstation-timeout",
            "gototrackingstation-intro-not-dismissed",
            "leavetrackingstation-returned-to-menu",
            "leavetrackingstation-timeout",
            "leavetrackingstation-intro-not-dismissed",
        };

        /// <summary>Stock's building click opens the repair menu, not the building, at or
        /// above this structural damage (<c>SpaceCenterBuilding.OnLeftClick</c>).</summary>
        internal const float BuildingDamageThreshold = 70f;

        /// <summary>Frames a fresh Tracking Station is left to build its vessel list, map
        /// and buttons before the verb answers (TrackingStationRecover's settle).</summary>
        internal const int TrackingStationSettleFrames = 15;

        /// <summary>Frames past the settle the verb waits for the intro lock to clear after
        /// pressing the intro's button.</summary>
        internal const int IntroWaitFrames = 60;

        /// <summary>Frames the verb waits for its stock control to be usable before it
        /// refuses: a lock covering <c>KSC_FACILITIES</c> (Enter) or a greyed Leave button
        /// (Leave). Stock holds such locks for short stretches the seam cannot see coming.</summary>
        internal const int ControlWaitFrames = 120;

        /// <summary><c>ControlTypes.KSC_FACILITIES</c> (decompiled KSP 1.12.5).</summary>
        internal const ulong KscFacilitiesLockBit = 0x800000000000UL;

        /// <summary><c>ControlTypes.TRACKINGSTATION_UI</c> (decompiled KSP 1.12.5): the locks
        /// that grey Leave.</summary>
        internal const ulong TrackingStationUiLockBit = TestCommandTrackingStationRecover.TrackingStationUiLockBit;

        /// <summary>The lock bit naming the holders of a direction's control-locked refusal.</summary>
        internal static ulong ControlLockBit(TsRouteDirection direction)
            => direction == TsRouteDirection.Enter ? KscFacilitiesLockBit : TrackingStationUiLockBit;

        /// <summary>
        /// Whether this Enter poll presses the new-game Space Center intro's own button. On a
        /// save whose <c>ScenarioNewGameIntro</c> carries <c>kscComplete = False</c> stock opens
        /// the intro's welcome window on every Space Center entry (decompiled KSP 1.12.5:
        /// <c>KSCtutorialSetup</c>), and its <c>DialogMouseEnterControlLock</c>
        /// (<c>TutorialScenarioWindow</c>, <c>ControlTypes.TUTORIALWINDOW</c>, which covers
        /// <c>KSC_FACILITIES</c>) holds while the OS cursor rests over the window, so the
        /// building click is ignored for as long as the cursor stays there (RLH-5,
        /// 2026-12-11_2214: <c>lockHolders=TutorialScenarioWindow</c> after the full wait). A
        /// player moves the cursor first; the seam presses the intro's button instead (its
        /// callback sets <c>kscComplete</c>, closes the window, which drops the lock, and saves
        /// <c>persistent</c>), once, only while waiting on a locked control whose ONLY holder
        /// is that window lock. Any other holder runs the wait out exactly as before.
        /// </summary>
        internal static bool ShouldPressKscIntro(
            TsRouteDirection direction, TsRoutePhase phase, TestCommandScene scene,
            bool controlUsable, bool lockHeldOnlyByTutorialWindow, bool alreadyPressed)
            => direction == TsRouteDirection.Enter
                && phase == TsRoutePhase.AwaitingControl
                && scene == TestCommandScene.SpaceCenter
                && !controlUsable
                && lockHeldOnlyByTutorialWindow
                && !alreadyPressed;

        /// <summary>The control lock stock's new-game intro (<c>ScenarioNewGameIntro</c>) sets
        /// over the Tracking Station on a save's first visit (TrackingStationRecover's
        /// <c>IntroLockId</c>, the same lock).</summary>
        internal const string IntroLockId = TestCommandTrackingStationRecover.IntroLockId;

        internal static string VerbFor(TsRouteDirection direction)
            => direction == TsRouteDirection.Enter ? GoVerb : LeaveVerb;

        /// <summary>The lowercase log prefix of a direction's lines.</summary>
        internal static string LogPrefix(TsRouteDirection direction)
            => direction == TsRouteDirection.Enter ? "gototrackingstation" : "leavetrackingstation";

        /// <summary>
        /// The <c>GoToTrackingStation</c> gate, decided at dispatch before any side effect:
        /// the Space Center, no Parsek merge dialog up, and a Tracking Station building whose
        /// click would open the building (open in this game mode, allowed by the game
        /// parameters, damaged under the repair-menu threshold). Returns null to proceed.
        /// </summary>
        internal static string DecideEnterGate(
            TestCommandScene scene, bool mergeDialogPending, bool buildingFound,
            bool buildingOpen, bool canGoInTrackingStation, float damage)
        {
            if (scene != TestCommandScene.SpaceCenter) return GoWrongSceneReason;
            if (mergeDialogPending) return GoMergeDialogPendingReason;
            if (!buildingFound) return GoBuildingNotFoundReason;
            if (!buildingOpen || !canGoInTrackingStation || damage >= BuildingDamageThreshold)
                return GoFacilityClosedReason;
            return null;
        }

        /// <summary>
        /// The <c>LeaveTrackingStation</c> gate, decided at dispatch: the Tracking Station
        /// with its <c>SpaceTracking</c> up, no Parsek merge dialog, and a game whose Leave
        /// loads the Space Center (<c>CanLeaveToSpaceCenter</c>, not a mission-builder game).
        /// Returns null to proceed.
        /// </summary>
        internal static string DecideLeaveGate(
            TestCommandScene scene, bool trackingStationUp, bool mergeDialogPending,
            bool canLeaveToSpaceCenter, bool missionBuilderGame)
        {
            if (scene != TestCommandScene.TrackingStation || !trackingStationUp)
                return LeaveWrongSceneReason;
            if (mergeDialogPending) return LeaveMergeDialogPendingReason;
            if (!canLeaveToSpaceCenter || missionBuilderGame) return LeaveNotAllowedReason;
            return null;
        }

        /// <summary>
        /// One completion poll. A MAINMENU scene is the fast failure and the budget the
        /// catch-all in every phase. <paramref name="controlUsable"/> is the stock control's
        /// own state (Enter: no lock covers <c>KSC_FACILITIES</c>; Leave: <c>LeaveBtn</c>
        /// interactable). <paramref name="framesInPhase"/> counts from the phase start
        /// (Enter / Transitioning: from the first frame the Tracking Station was up).
        /// </summary>
        internal static TsRoutePollAction DecidePoll(
            TsRouteDirection direction, TsRoutePhase phase, TestCommandScene scene,
            bool gameLoaded, bool trackingStationUp, int framesInPhase, bool controlUsable,
            bool introLockHeld, bool introPressed, bool expired)
        {
            if (scene == TestCommandScene.MainMenu)
                return TsRoutePollAction.ReturnedToMenu;
            if (expired)
                return TsRoutePollAction.Timeout;

            bool inTs = scene == TestCommandScene.TrackingStation && gameLoaded && trackingStationUp;
            if (direction == TsRouteDirection.Enter)
            {
                if (phase == TsRoutePhase.AwaitingControl)
                {
                    if (scene != TestCommandScene.SpaceCenter) return TsRoutePollAction.NotYet;
                    if (controlUsable) return TsRoutePollAction.Press;
                    return framesInPhase >= ControlWaitFrames
                        ? TsRoutePollAction.ControlLocked
                        : TsRoutePollAction.NotYet;
                }
                if (!inTs || framesInPhase < TrackingStationSettleFrames)
                    return TsRoutePollAction.NotYet;
                if (introLockHeld)
                {
                    if (framesInPhase >= TrackingStationSettleFrames + IntroWaitFrames)
                        return TsRoutePollAction.IntroNotDismissed;
                    return introPressed ? TsRoutePollAction.NotYet : TsRoutePollAction.DismissIntro;
                }
                return TsRoutePollAction.Ok;
            }

            if (phase == TsRoutePhase.AwaitingControl)
            {
                if (!inTs) return TsRoutePollAction.NotYet;
                if (introLockHeld)
                {
                    if (!introPressed) return TsRoutePollAction.DismissIntro;
                    return framesInPhase >= ControlWaitFrames
                        ? TsRoutePollAction.IntroNotDismissed
                        : TsRoutePollAction.NotYet;
                }
                if (controlUsable) return TsRoutePollAction.Press;
                return framesInPhase >= ControlWaitFrames
                    ? TsRoutePollAction.ControlLocked
                    : TsRoutePollAction.NotYet;
            }
            return scene == TestCommandScene.SpaceCenter && gameLoaded
                ? TsRoutePollAction.Ok
                : TsRoutePollAction.NotYet;
        }

        /// <summary>The late REJECTED reason when the control stayed locked.</summary>
        internal static string ControlLockedReason(TsRouteDirection direction)
            => direction == TsRouteDirection.Enter ? GoFacilitiesLockedReason : LeaveLockedReason;

        internal static string ReturnedToMenuReason(TsRouteDirection direction)
            => direction == TsRouteDirection.Enter ? GoReturnedToMenuReason : LeaveReturnedToMenuReason;

        internal static string TimeoutReason(TsRouteDirection direction)
            => direction == TsRouteDirection.Enter ? GoTimeoutReason : LeaveTimeoutReason;

        internal static string IntroNotDismissedReason(TsRouteDirection direction)
            => direction == TsRouteDirection.Enter ? GoIntroNotDismissedReason : LeaveIntroNotDismissedReason;

        /// <summary>The destination scene token a direction reaches.</summary>
        internal static string DestinationToken(TsRouteDirection direction)
            => direction == TsRouteDirection.Enter ? "TRACKSTATION" : "SPACECENTER";

        /// <summary>The stock method whose body persists and changes scene.</summary>
        internal static string PersistByToken(TsRouteDirection direction)
            => direction == TsRouteDirection.Enter
                ? "TrackingStationBuilding.OnClicked"
                : "SpaceTracking.BtnOnClick_LeaveTrackingStation";

        /// <summary>The grep-stable line written right before the stock control is pressed:
        /// <c>&lt;verb&gt; driving scene change dest=&lt;SCENE&gt; persistBy=&lt;stock method&gt;
        /// from=&lt;scene&gt; waitedFrames=&lt;n&gt; ut=&lt;ut&gt;</c>.</summary>
        internal static string FormatDrivingLine(
            TsRouteDirection direction, string fromScene, int waitedFrames, double ut)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return LogPrefix(direction) + " driving scene change dest=" + DestinationToken(direction)
                + " persistBy=" + PersistByToken(direction)
                + " from=" + (string.IsNullOrEmpty(fromScene) ? "-" : fromScene)
                + " waitedFrames=" + waitedFrames.ToString(ic)
                + " ut=" + ut.ToString("F1", ic);
        }

        /// <summary>The grep-stable completion line.</summary>
        internal static string FormatCompleteLine(
            TsRouteDirection direction, string sceneName, bool introDismissed, double elapsedSeconds)
        {
            return LogPrefix(direction) + " complete scene=" + (string.IsNullOrEmpty(sceneName) ? "-" : sceneName)
                + " introDismissed=" + (introDismissed ? "true" : "false")
                + " elapsed=" + elapsedSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s";
        }

        /// <summary>The OK payload: <c>scene= introDismissed=</c>.</summary>
        internal static List<KeyValuePair<string, string>> BuildOkPayload(string sceneName, bool introDismissed)
            => new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("scene", sceneName ?? string.Empty),
                new KeyValuePair<string, string>("introDismissed", introDismissed ? "true" : "false"),
            };
    }
}
