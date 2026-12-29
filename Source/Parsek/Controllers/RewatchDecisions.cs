using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>The Mission Rewatch session states (docs/dev/design-mission-rewatch.md section 4).</summary>
    internal enum RewatchState
    {
        Idle,
        Preparing,
        Rewinding,
        Entering,
        Watching,
        Ending,
        Restoring,
        Returning,
    }

    /// <summary>The live facts the entry gate reads (design 5.1). Plain values so the gate is pure.</summary>
    internal struct RewatchEntryInputs
    {
        internal bool SceneIsSpaceCenter;
        internal bool SessionActive;
        internal bool HasRoot;
        /// <summary>The root's ghost is never drawn (<c>LaunchSiteOnlyGhost</c>, owner ruling
        /// 2026-10-25), so a visit would show an empty pad.</summary>
        internal bool RootNeverLeftLaunchSite;
        internal bool CanRewind;
        internal string CanRewindReason;
        internal bool ReFlyMarkerLive;
        internal bool MergeJournalUnfinished;
        internal bool PendingTree;
        internal bool MarkerPresent;
        /// <summary>Free bytes on the volume, or -1 when unknown (the check is then skipped).</summary>
        internal long FreeDiskBytes;
        internal long FolderBytes;
    }

    /// <summary>What the Entering watchdog does (design 4).</summary>
    internal enum RewatchEnteringCheck
    {
        Wait,
        AbortTimeout,
        AbortScene,
    }

    /// <summary>What a leave asked for in the visit does now (design 6.1, 6.2).</summary>
    internal enum RewatchLeaveStep
    {
        /// <summary>Not in the visit's flight: nothing to leave.</summary>
        Ignore,
        /// <summary>
        /// The flight start's first save (stock <c>FlightDriver.PostInit</c>) has not run yet:
        /// putting the folder back now would be overwritten by it, so the leave runs at flight ready.
        /// </summary>
        Defer,
        /// <summary>The last restore failed a moment ago: wait before trying again.</summary>
        CoolDown,
        /// <summary>The restore failed too often in this process: the next start puts the save back.</summary>
        GiveUp,
        /// <summary>Put the folder back and return.</summary>
        Restore,
    }

    /// <summary>What an end request (a far-watch end, a pause-menu exit, the seam) does now (design 4, 6.1).</summary>
    internal enum RewatchEndRequestStep
    {
        /// <summary>Not in the visit's flight, or the mission's end while already counting down.</summary>
        Ignore,
        /// <summary>Watching -> Ending: time warp to 1x, the countdown, then the leave.</summary>
        StartCountdown,
        /// <summary>Leave from the session's next Update (the restore message, then the restore).</summary>
        LeaveNow,
    }

    /// <summary>One Update of the Ending countdown (design 4).</summary>
    internal enum RewatchEndingStep
    {
        /// <summary>The game is paused (the pause menu): the count waits.</summary>
        Paused,
        /// <summary>Time warp is on: set it to 1x; the countdown waits.</summary>
        DropWarp,
        /// <summary>Rate index 0 but the rate is still above 1x (stock's change in progress): wait.</summary>
        WaitWarp,
        /// <summary>A new number to show.</summary>
        Show,
        /// <summary>The number on screen is still the right one.</summary>
        Hold,
        /// <summary>The countdown ran out: leave.</summary>
        Leave,
    }

    /// <summary>What the scene-load gate does with a <c>HighLogic.LoadScene</c> (design 6.1).</summary>
    internal enum RewatchSceneLoadVerdict
    {
        Allow,
        /// <summary>A load in the visit that is not the rewatch's own: refused, and the visit leaves instead.</summary>
        RefuseAndLeave,
        /// <summary>The save could not be put back: no scene may load the folder.</summary>
        Refuse,
        /// <summary>A load during the rewind wait that is not the rewind's own: refused, and the rewatch aborts (restore, cold return).</summary>
        RefuseAndAbort,
        /// <summary>
        /// Stock's flight start gave up before its first save (FlightDriver.Start's fallback
        /// LoadScene): the folder is put back now and this load becomes the cold return.
        /// </summary>
        AllowAsAbortReturn,
        /// <summary>A restore failed: the main menu (which loads no save) is let through and the session holds.</summary>
        AllowMainMenuAndHold,
        /// <summary>The save is put back: a load that is not the return's own is refused, nothing else changes.</summary>
        RefuseWhileReturning,
    }

    /// <summary>What the Rewinding wait does at the rewound Space Center (design 5.3).</summary>
    internal enum RewatchRewindStep
    {
        Wait,
        Enter,
        AbortScene,
        AbortTimeout,
    }

    /// <summary>What the game's quit does with a running rewatch (design 6.1 Quit).</summary>
    internal enum RewatchQuitStep
    {
        /// <summary>No rewatch.</summary>
        Nothing,
        /// <summary>Put the save back now; no return load.</summary>
        Restore,
        /// <summary>The seam's abandon: keep the return point for the next start's recovery.</summary>
        KeepForRecovery,
        /// <summary>Returning: the folder was put back already.</summary>
        AlreadyRestored,
        /// <summary>Preparing: the copy is not complete (its marker reads Copying).</summary>
        NoCopy,
    }

    /// <summary>
    /// The pure Mission Rewatch decisions (design 4, 5.1, 5.3, 5.4, 6.1). No Unity or KSP calls;
    /// <see cref="RewatchSession"/> and the seam feed them plain values.
    /// </summary>
    /// <summary>What a tick does with a pressed start (5.2, 11.19).</summary>
    internal enum RewatchPendingStartStep
    {
        /// <summary>The gate refuses (or a session runs): drop the press, show nothing.</summary>
        Refuse,
        /// <summary>The gate passes: put up the preparing message, start later.</summary>
        ShowMessage,
        /// <summary>The message is up but its frame may not have rendered yet.</summary>
        Wait,
        /// <summary>Run the start (the entry save, the copy, the rewind).</summary>
        Start,
    }

    internal static partial class RewatchDecisions
    {
        internal const string Tag = "Rewatch";

        /// <summary>
        /// The countdown (owner ruling 2026-12-01 10:29Z): the flight starts this many seconds
        /// before the root recording's start, with its ghost drawn standing at its first point.
        /// </summary>
        internal const double CountdownSeconds = 10.0;
        internal const double EnteringTimeoutSeconds = 60.0;
        /// <summary>
        /// Frames the visit's flight must also have run before the Entering timeout: stock writes
        /// the flight's first save by frame count (<c>FlightDriver.framesBeforeInitialSave</c>,
        /// 15), so a long stall right after the load can pass 60 s before that save.
        /// </summary>
        internal const int EnteringTimeoutMinFrames = 60;
        /// <summary>The Entering bound when the visit's flight never loads, counted from Entering's start.</summary>
        internal const double EnteringOuterTimeoutSeconds = 300.0;
        /// <summary>
        /// Seconds the return's load may stay unseen by the scene-load gate before it is asked
        /// for again: longer than a mod's camera transition, which repeats the load itself.
        /// </summary>
        internal const double ReturnLoadRetrySeconds = 10.0;
        /// <summary>The Rewinding bound, counted from the rewound Space Center's own load.</summary>
        internal const double RewindTimeoutSeconds = 120.0;
        /// <summary>The Rewinding bound when the rewound scene never loads, counted from the rewind's start.</summary>
        internal const double RewindOuterTimeoutSeconds = 300.0;
        /// <summary>Frames the rewound Space Center runs before the flight start is requested.</summary>
        internal const int RewoundSceneSettleFrames = 10;
        internal const long DiskHeadroomBytes = 200L * 1024L * 1024L;
        /// <summary>Restore attempts one leave makes before it gives up for now (6.2).</summary>
        internal const int RestoreAttemptsPerLeave = 3;
        /// <summary>Real seconds a leave waits after a failed restore before it tries again.</summary>
        internal const double RestoreRetryCooldownSeconds = 5.0;
        /// <summary>Failed leaves in one visit after which no more are tried in this process.</summary>
        internal const int MaxFailedLeaves = 5;

        /// <summary>
        /// The Ending countdown (owner request 2026-12-01 17:06Z): real seconds counted at 1x
        /// between the mission's end (or a confirmed pause-menu exit) and the leave.
        /// </summary>
        internal const int EndCountdownSeconds = 5;
        /// <summary>
        /// The quiet time before the end countdown (design 11.21, playtest 2026-12-02 ~21:30Z):
        /// real seconds the clock runs at 1x before the countdown's start, so the renderers
        /// (Scatterer, EVE, Deferred) settle after the warp. A warp above 1x is dropped to 1x,
        /// silently, so that about this much time is left (<see cref="RewatchEndApproach.EventWarpCap"/>).
        /// </summary>
        internal const double EndSettleRealSeconds = 3.0;
        /// <summary>
        /// Real seconds each warp rung holds on a rewatch slowdown, the Profile's jump and the end
        /// approach alike, after the eased step into it (owner card 2026-12-03 14:06Z, "1 s per
        /// step, jumps and end"; <see cref="WarpLadder.SteppedRateIndex"/>).
        /// </summary>
        internal const double WarpStepSettleRealSeconds = 1.0;
        /// <summary>
        /// Real seconds each step of a rewatch slowdown eases over: stock's own lerp between warp
        /// rates (decompiled `TimeWarp.FixedUpdate`: <c>Mathf.Lerp(last_rate, tgt_rate, Time.time
        /// - LerpStartTime)</c>, so 1 s), the change stock makes for its altitude and SOI limits
        /// and its own warp-to.
        /// </summary>
        internal const double WarpStepEaseRealSeconds = 1.0;
        /// <summary>A rate at or under this (index 0) is 1x.</summary>
        internal const float OneXRate = 1.001f;

        internal const string TokenWrongScene = "wrong-scene";
        internal const string TokenSessionActive = "rewatch-active";
        internal const string TokenNoRoot = "no-root";
        internal const string TokenNeverLaunched = "never-launched";
        internal const string TokenNoLaunchSave = "no-launch-save";
        internal const string TokenReFly = "refly-active";
        internal const string TokenMergeUnfinished = "merge-unfinished";
        internal const string TokenPendingTree = "pending-tree";
        internal const string TokenPreviousPending = "previous-rewatch-pending";
        internal const string TokenDiskSpace = "disk-space";

        internal const string HoverWrongScene = "Rewatch works from the Space Center";
        internal const string HoverSessionActive = "A rewatch is already running";
        internal const string HoverNoRoot = "Nothing of this mission was recorded";
        internal const string HoverNeverLaunched = "This flight never left the launch site";
        internal const string HoverReFly = "Finish the Re-Fly first";
        internal const string HoverMergeUnfinished = "A merge is still being finished";
        internal const string HoverPendingTree = "Merge or discard your last flight first";
        internal const string HoverPreviousPending = "A previous rewatch is still being undone";
        internal const string HoverDiskSpace = "Not enough free disk space to rewatch";
        internal const string HoverNoLaunchSaveFallback = "This mission has no launch save";

        /// <summary>
        /// The entry gate (5.1), in order: scene, a running session, the mission root, a root that
        /// never left the launch site, the Re-Fly marker, an unfinished merge journal, a pending tree, Rewind-to-Launch's own
        /// gate on the root's rewind owner (its reason text reused as the hover), a leftover
        /// marker, then disk space.
        /// </summary>
        internal static RewatchEntryVerdict EvaluateEntry(RewatchEntryInputs i)
        {
            if (!i.SceneIsSpaceCenter)
                return RewatchEntryVerdict.Refuse(TokenWrongScene, HoverWrongScene);
            if (i.SessionActive)
                return RewatchEntryVerdict.Refuse(TokenSessionActive, HoverSessionActive);
            if (!i.HasRoot)
                return RewatchEntryVerdict.Refuse(TokenNoRoot, HoverNoRoot);
            if (i.RootNeverLeftLaunchSite)
                return RewatchEntryVerdict.Refuse(TokenNeverLaunched, HoverNeverLaunched);
            if (i.ReFlyMarkerLive)
                return RewatchEntryVerdict.Refuse(TokenReFly, HoverReFly);
            if (i.MergeJournalUnfinished)
                return RewatchEntryVerdict.Refuse(TokenMergeUnfinished, HoverMergeUnfinished);
            if (i.PendingTree)
                return RewatchEntryVerdict.Refuse(TokenPendingTree, HoverPendingTree);
            if (!i.CanRewind)
                return RewatchEntryVerdict.Refuse(TokenNoLaunchSave,
                    string.IsNullOrEmpty(i.CanRewindReason) ? HoverNoLaunchSaveFallback : i.CanRewindReason);
            if (i.MarkerPresent)
                return RewatchEntryVerdict.Refuse(TokenPreviousPending, HoverPreviousPending);
            if (!HasDiskSpace(i.FreeDiskBytes, i.FolderBytes))
                return RewatchEntryVerdict.Refuse(TokenDiskSpace, HoverDiskSpace);
            return default(RewatchEntryVerdict);
        }

        /// <summary>Free space must be at least twice the folder plus 200 MB; unknown free space passes.</summary>
        internal static bool HasDiskSpace(long freeBytes, long folderBytes)
        {
            if (freeBytes < 0)
                return true;
            long need = Math.Max(0L, folderBytes) * 2L + DiskHeadroomBytes;
            return freeBytes >= need;
        }

        /// <summary>
        /// The session's legal moves (design 4): the forward path, and from every state from
        /// Preparing to Ending a leave or abort to Restoring (Preparing fails back to Idle).
        /// </summary>
        internal static bool IsLegalTransition(RewatchState from, RewatchState to)
        {
            switch (from)
            {
                case RewatchState.Idle:
                    return to == RewatchState.Preparing;
                case RewatchState.Preparing:
                    return to == RewatchState.Rewinding || to == RewatchState.Idle;
                case RewatchState.Rewinding:
                    return to == RewatchState.Entering || to == RewatchState.Restoring;
                case RewatchState.Entering:
                    return to == RewatchState.Watching || to == RewatchState.Restoring;
                case RewatchState.Watching:
                    return to == RewatchState.Ending || to == RewatchState.Restoring;
                case RewatchState.Ending:
                    return to == RewatchState.Restoring;
                case RewatchState.Restoring:
                    // Back to the visit's state when the restore failed (the folder is never loaded).
                    return to == RewatchState.Returning || to == RewatchState.Idle
                        || to == RewatchState.Entering || to == RewatchState.Watching || to == RewatchState.Ending;
                case RewatchState.Returning:
                    return to == RewatchState.Idle;
                default:
                    return false;
            }
        }

        /// <summary>True from Preparing to Returning: a rewatch owns the game.</summary>
        internal static bool IsActive(RewatchState s)
        {
            return s != RewatchState.Idle;
        }

        /// <summary>True while the visit is in its flight (Entering, Watching, Ending).</summary>
        internal static bool IsInVisitFlight(RewatchState s)
        {
            return s == RewatchState.Entering || s == RewatchState.Watching || s == RewatchState.Ending;
        }

        /// <summary>
        /// The Rewinding wait at the rewound Space Center (5.3): enter once the rewind's own
        /// deferred work is done (the rewind flag, the UT adjustment, the resource patch) and
        /// the scene ran <see cref="RewoundSceneSettleFrames"/> frames; a scene other than the
        /// Space Center, or the timeout, aborts. The timeout is <see cref="RewindTimeoutSeconds"/>
        /// of real time from the rewound scene's own load (its OnLoad), so the loading screen
        /// never counts; a scene that never loads is bounded by
        /// <see cref="RewindOuterTimeoutSeconds"/> from the rewind's start.
        /// </summary>
        internal static RewatchRewindStep DecideRewind(bool sceneLoaded, bool sceneIsSpaceCenter, bool rewinding,
            bool utAdjustmentPending, bool resourceAdjustmentInProgress, int framesInScene,
            double secondsSinceSceneLoad, double secondsSinceRewindStart)
        {
            if (sceneLoaded && !sceneIsSpaceCenter)
                return RewatchRewindStep.AbortScene;
            if (!sceneLoaded)
                return secondsSinceRewindStart >= RewindOuterTimeoutSeconds
                    ? RewatchRewindStep.AbortTimeout : RewatchRewindStep.Wait;
            if (secondsSinceSceneLoad >= RewindTimeoutSeconds)
                return RewatchRewindStep.AbortTimeout;
            if (rewinding || utAdjustmentPending || resourceAdjustmentInProgress)
                return RewatchRewindStep.Wait;
            return framesInScene >= RewoundSceneSettleFrames ? RewatchRewindStep.Enter : RewatchRewindStep.Wait;
        }

        /// <summary>
        /// The Entering watchdog (4): a scene other than FLIGHT loaded after the flight start was
        /// requested, or the drone was not adopted within <see cref="EnteringTimeoutSeconds"/>
        /// of real time counted from the flight's own load (its OnLoad), so the loading screen
        /// never counts, and at least <see cref="EnteringTimeoutMinFrames"/> frames after it; a
        /// flight that never loads is bounded by
        /// <see cref="EnteringOuterTimeoutSeconds"/> from Entering's start. Either timeout means
        /// the flight start's first save is long past or never coming, so its abort restores
        /// at once (it overrides a deferred leave).
        /// </summary>
        internal static RewatchEnteringCheck DecideEntering(bool otherSceneLoaded, bool flightLoaded,
            double secondsSinceFlightLoad, int framesSinceFlightLoad, double secondsSinceEnteringStart,
            double outerBoundSeconds = EnteringOuterTimeoutSeconds)
        {
            if (otherSceneLoaded)
                return RewatchEnteringCheck.AbortScene;
            if (!flightLoaded)
                return secondsSinceEnteringStart >= outerBoundSeconds
                    ? RewatchEnteringCheck.AbortTimeout : RewatchEnteringCheck.Wait;
            if (secondsSinceFlightLoad >= EnteringTimeoutSeconds && framesSinceFlightLoad >= EnteringTimeoutMinFrames)
                return RewatchEnteringCheck.AbortTimeout;
            return RewatchEnteringCheck.Wait;
        }

        /// <summary>
        /// A leave (6.1): only in the visit's flight; deferred while a flight start's first save
        /// is still to come (stock <c>FlightDriver.PostInit</c> saves "persistent" a few frames
        /// after the flight loads, then fires flight ready, so a restore before that is written
        /// over by the rewound game); refused for a while after a failed restore, and for the
        /// rest of the process after <see cref="MaxFailedLeaves"/> of them.
        /// </summary>
        internal static RewatchLeaveStep DecideLeave(RewatchState state, bool flightInitialSavePending,
            int failedLeaves, double secondsSinceLastFailure)
        {
            if (!IsInVisitFlight(state))
                return RewatchLeaveStep.Ignore;
            if (flightInitialSavePending)
                return RewatchLeaveStep.Defer;
            if (failedLeaves >= MaxFailedLeaves)
                return RewatchLeaveStep.GiveUp;
            if (failedLeaves > 0 && secondsSinceLastFailure < RestoreRetryCooldownSeconds)
                return RewatchLeaveStep.CoolDown;
            return RewatchLeaveStep.Restore;
        }

        /// <summary>
        /// The scene-load gate (6.1). The rewatch's own loads pass (the rewind's Space Center
        /// load and the flight start by a one-shot token, the cold return because it runs in
        /// Returning, where only its own destination (<paramref name="returnsOwnDestination"/>) and
        /// the main menu, which loads no save, pass: a held FLIGHT load repeated there would start
        /// the rewound game over the restored save). During the rewind wait any other load aborts the rewatch (no flight, so no
        /// flight first save, can be pending there). In Entering, stock's flight start giving up
        /// before it started its first save (<paramref name="flightStartGaveUp"/>) becomes the
        /// abort's cold return. Any other load in the visit becomes the leave. After a failed
        /// restore (<paramref name="mainMenuOpen"/>) the main menu, which loads no save, is let
        /// through so the game can be quit, and the session holds; in the hold (Restoring)
        /// nothing else loads. Idle and Preparing let every load through.
        /// </summary>
        internal static RewatchSceneLoadVerdict DecideSceneLoad(RewatchState state, bool ownLoad,
            bool destinationIsMainMenu, bool mainMenuOpen, bool flightStartGaveUp, bool returnsOwnDestination)
        {
            if (ownLoad)
                return RewatchSceneLoadVerdict.Allow;
            switch (state)
            {
                case RewatchState.Rewinding:
                    return RewatchSceneLoadVerdict.RefuseAndAbort;
                case RewatchState.Entering:
                case RewatchState.Watching:
                case RewatchState.Ending:
                    if (state == RewatchState.Entering && flightStartGaveUp)
                        return RewatchSceneLoadVerdict.AllowAsAbortReturn;
                    if (destinationIsMainMenu && mainMenuOpen)
                        return RewatchSceneLoadVerdict.AllowMainMenuAndHold;
                    return RewatchSceneLoadVerdict.RefuseAndLeave;
                case RewatchState.Restoring:
                    return destinationIsMainMenu && mainMenuOpen
                        ? RewatchSceneLoadVerdict.Allow : RewatchSceneLoadVerdict.Refuse;
                case RewatchState.Returning:
                    return destinationIsMainMenu || returnsOwnDestination
                        ? RewatchSceneLoadVerdict.Allow : RewatchSceneLoadVerdict.RefuseWhileReturning;
                default:
                    return RewatchSceneLoadVerdict.Allow;
            }
        }

        /// <summary>The return's load (6.3) was asked for and the gate has not seen it for a while.</summary>
        internal static bool ShouldAskReturnLoadAgain(bool returnLoadPending, double secondsSinceAsked)
        {
            return returnLoadPending && secondsSinceAsked >= ReturnLoadRetrySeconds;
        }

        /// <summary>
        /// The main menu is open as a way out once the save could not be put back: the session
        /// holds after a failed restore, or a leave in the visit failed (the game must be quit
        /// for the next start to put the save back).
        /// </summary>
        internal static bool IsMainMenuExitOpen(RewatchState state, bool restoreHeld, int failedLeaves)
        {
            if (state == RewatchState.Restoring)
                return restoreHeld;
            return IsInVisitFlight(state) && failedLeaves > 0;
        }

        /// <summary>
        /// The flight start's OnLoad re-sets the drone identity (5.3): only while Entering, only
        /// in FLIGHT, and only with a drone built.
        /// </summary>
        internal static bool ShouldReapplyDroneIdentity(RewatchState state, bool sceneIsFlight, uint dronePid)
        {
            return state == RewatchState.Entering && sceneIsFlight && dronePid != 0;
        }

        /// <summary>
        /// The return to the Space Center (6.3) asks for the load right after a physics step,
        /// before the frame's Updates, when the game runs: stock's scene request nulls
        /// <c>FlightGlobals.currentMainBody</c> and the load lands before the next frame, so
        /// only the Updates after the request see the null. Terrain mods that reload a body
        /// only when they see the main body change (Parallax, from its own Update) miss it when
        /// the request comes from an Update that runs after theirs, and leave the KSC ground
        /// unloaded. A paused game runs no physics step, so it loads at once.
        /// </summary>
        internal static bool ShouldDeferReturnLoadToPhysicsStep(bool sceneIsFlight, bool hostAlive, float timeScale)
        {
            return sceneIsFlight && hostAlive && timeScale > 0f;
        }

        /// <summary>The countdown UT (owner ruling 2026-12-01): the root's start minus 10 s, never below 0.</summary>
        internal static double CountdownUT(double rootStartUT)
        {
            if (double.IsNaN(rootStartUT) || double.IsInfinity(rootStartUT))
                return double.NaN;
            return Math.Max(0.0, rootStartUT - CountdownSeconds);
        }

        /// <summary>
        /// The playback UT the drone reads before the root's first point (the pre-start hold):
        /// clamped up to the root's start while the clock is before it.
        /// </summary>
        internal static double ClampToMemberStart(bool hold, double playbackUT, double memberStartUT)
        {
            if (!hold || double.IsNaN(memberStartUT) || double.IsNaN(playbackUT))
                return playbackUT;
            return playbackUT < memberStartUT ? memberStartUT : playbackUT;
        }

        /// <summary>
        /// The rewatch leave reason of a far-watch end (5.4): the player's keys, the seam's stop,
        /// the followed vessel's flight ending (its ghost exits, is gone, or became the end
        /// spawn's real vessel: the mission's end), and every other end an abort.
        /// </summary>
        internal static RewatchLeaveReason LeaveReasonForFarWatchEnd(FarWatchEndReason reason)
        {
            switch (reason)
            {
                case FarWatchEndReason.PlayerStop: return RewatchLeaveReason.PlayerStop;
                case FarWatchEndReason.SeamStop: return RewatchLeaveReason.Seam;
                case FarWatchEndReason.WatchExit:
                case FarWatchEndReason.GhostGone:
                case FarWatchEndReason.GhostSpawned:
                case FarWatchEndReason.EndSpawnSwitch:
                    return RewatchLeaveReason.MissionEnded;
                default: return RewatchLeaveReason.Aborted;
            }
        }

        /// <summary>
        /// Pure (5.2, 11.19): a pressed start's tick. The first tick reads the gate; a pass puts
        /// up the preparing message, and the start runs once <paramref name="queueTicks"/> ticks
        /// have passed since it (so the message's frame renders before the copy holds the game).
        /// </summary>
        internal static RewatchPendingStartStep DecidePendingStart(bool messageShown, int ticksSinceShown,
            int queueTicks, bool idle, bool gateAllowed)
        {
            if (!messageShown)
                return idle && gateAllowed ? RewatchPendingStartStep.ShowMessage : RewatchPendingStartStep.Refuse;
            return ticksSinceShown >= queueTicks ? RewatchPendingStartStep.Start : RewatchPendingStartStep.Wait;
        }

        /// <summary>
        /// An end request (design 4, 6.1; owner requests 2026-12-01 17:06Z / 17:11Z): in
        /// Watching the mission's end and a confirmed pause-menu exit start the Ending countdown
        /// and every other reason (the seam's stop, an abort, a scene load) leaves at once; in
        /// Ending a second pause-menu exit leaves at once (skips the rest), the mission's end
        /// again is ignored, any other reason leaves; in Entering (before the adoption) every
        /// request leaves (the leave itself defers until the flight's first save). [ and ] never
        /// ask to leave (owner ruling 2026-12-09 22:50Z: they step through the mission's vessels).
        /// </summary>
        internal static RewatchEndRequestStep DecideEndRequest(RewatchState state, RewatchLeaveReason reason)
        {
            if (!IsInVisitFlight(state))
                return RewatchEndRequestStep.Ignore;
            bool countdownReason = IsCountdownReason(reason);
            switch (state)
            {
                case RewatchState.Watching:
                    return countdownReason ? RewatchEndRequestStep.StartCountdown : RewatchEndRequestStep.LeaveNow;
                case RewatchState.Ending:
                    return reason == RewatchLeaveReason.MissionEnded
                        ? RewatchEndRequestStep.Ignore : RewatchEndRequestStep.LeaveNow;
                default:
                    return RewatchEndRequestStep.LeaveNow;
            }
        }

        /// <summary>
        /// The reasons that count down in Watching (design 4, 6.1): the mission's end and a
        /// pause-menu exit (step 3: the pause menu's Space Center, Tracking Station and Main Menu,
        /// a second press skips the count); PlayerStop and MissionButton count down too, though no
        /// player control raises them in a rewatch any more.
        /// </summary>
        internal static bool IsCountdownReason(RewatchLeaveReason reason)
        {
            return reason == RewatchLeaveReason.MissionEnded || reason == RewatchLeaveReason.PlayerStop
                || reason == RewatchLeaveReason.MissionButton || reason == RewatchLeaveReason.PauseMenuExit;
        }

        /// <summary>
        /// The player cannot raise time warp (stock's warp keys and warp buttons, through stock's
        /// own TIMEWARP control lock): only during the end countdown (owner, 2026-12-03: "block
        /// raising warp in the 5 second countdown at the end of rewatch").
        /// </summary>
        internal static bool EndingBlocksWarpRaise(RewatchState state)
            => state == RewatchState.Ending;

        /// <summary>Time warp is at 1x: rate index 0 and the rate itself back at 1x (no change under way).</summary>
        internal static bool IsWarpAt1x(int rateIndex, float rate)
        {
            return rateIndex <= 0 && !(rate > OneXRate);
        }

        /// <summary>
        /// One Update of the Ending countdown (design 4): a paused game holds the count; warp
        /// first goes to 1x and the count
        /// waits for it; then <see cref="EndCountdownSeconds"/> numbers, one per real second
        /// counted at 1x (<paramref name="countedSeconds"/>), each shown once
        /// (<paramref name="lastShown"/> is the number on screen, 0 for none); then the leave.
        /// </summary>
        internal static RewatchEndingStep DecideEndingTick(bool paused, int rateIndex, float rate, double countedSeconds,
            int lastShown, out int number)
        {
            number = 0;
            if (paused)
                return RewatchEndingStep.Paused;
            if (rateIndex > 0)
                return RewatchEndingStep.DropWarp;
            if (!IsWarpAt1x(rateIndex, rate))
                return RewatchEndingStep.WaitWarp;
            if (double.IsNaN(countedSeconds) || countedSeconds < 0.0)
                countedSeconds = 0.0;
            if (countedSeconds >= EndCountdownSeconds)
                return RewatchEndingStep.Leave;
            number = EndCountdownSeconds - (int)Math.Floor(countedSeconds);
            return number == lastShown ? RewatchEndingStep.Hold : RewatchEndingStep.Show;
        }

        /// <summary>
        /// The countdown's on-screen text (one message, replaced each second), naming where the
        /// leave goes (the main menu after a pause-menu Main Menu).
        /// </summary>
        internal static string EndCountdownText(int number, bool toMainMenu = false)
        {
            return "Rewatch ending: back to the " + (toMainMenu ? "main menu" : "Space Center") + " in "
                + number.ToString(CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------ step 3

        /// <summary>
        /// The game's quit (design 6.1 Quit): every state from the rewind to the leave puts the
        /// save back before the game closes; Preparing has no complete copy yet, Returning was
        /// put back already, and the seam's abandon keeps the return point on purpose.
        /// </summary>
        internal static RewatchQuitStep DecideQuit(RewatchState state, bool abandonArmed)
        {
            switch (state)
            {
                case RewatchState.Idle:
                    return RewatchQuitStep.Nothing;
                case RewatchState.Preparing:
                    return RewatchQuitStep.NoCopy;
                case RewatchState.Returning:
                    return RewatchQuitStep.AlreadyRestored;
                default:
                    return abandonArmed ? RewatchQuitStep.KeepForRecovery : RewatchQuitStep.Restore;
            }
        }

        /// <summary>
        /// A save written in this state is the visit's rewound world (design 6.4), from the
        /// rewind until the save folder is back: neither the entry save (Preparing) nor anything
        /// after the put-back (Returning).
        /// </summary>
        internal static bool IsRewoundWorld(RewatchState state)
        {
            return DecideQuit(state, false) == RewatchQuitStep.Restore;
        }

        /// <summary>
        /// The save folder is put back and the return's load has not read it yet (design 6.3):
        /// the game in memory is still the rewound one, so a save now would write it over the
        /// career, and the return would then load it and delete the return point.
        /// </summary>
        internal static bool RefusesSaves(RewatchState state)
        {
            return state == RewatchState.Returning;
        }

        /// <summary>
        /// The Watching box in a rewatch (design 2, step 3): shown only while Watching with no
        /// leave under way. The entry (Entering: the curtain is up), the end countdown (Ending:
        /// its message says what happens next, and the box would sit under it) and the leave
        /// (Restoring, Returning, a queued restore) hide it.
        /// </summary>
        internal static RewatchOverlayMode DecideOverlay(RewatchState state, bool leaveUnderWay)
        {
            if (!IsActive(state))
                return RewatchOverlayMode.None;
            if (state == RewatchState.Watching && !leaveUnderWay)
                return RewatchOverlayMode.Show;
            return RewatchOverlayMode.Hidden;
        }

        /// <summary>The hint line under the rewatch title.</summary>
        internal const string OverlayHintText = "[ ] vessel  |  V camera  |  F forward  |  Esc leave";

        /// <summary>
        /// The hint line of the Watching box in a rewatch (design 11.21): while the end approach
        /// holds the warp at 1x (the settle before the countdown) it says why and how long,
        /// <c>warp held: mission ends in N s  |  Esc leave</c> (whole seconds, rounded up);
        /// otherwise <see cref="OverlayHintText"/>.
        /// </summary>
        internal static string OverlayHint(bool warpHeld, double secondsToEnd)
        {
            if (!warpHeld || double.IsNaN(secondsToEnd) || double.IsInfinity(secondsToEnd))
                return OverlayHintText;
            double s = Math.Ceiling(Math.Max(0.0, secondsToEnd));
            if (s > 99999.0)
                s = 99999.0;
            return "warp held: mission ends in " + ((long)s).ToString(CultureInfo.InvariantCulture) + " s  |  Esc leave";
        }

        /// <summary>
        /// The mission clock from the root's launch: <c>T-0:10</c> on the pad, <c>T+1:23</c>,
        /// <c>T+1:02:03</c>, <c>T+3d 1:02:03</c>, <c>T+2y 371d 1:02:03</c>, in the units of the
        /// game's calendar (the Profile's Time column splits them the same way). Whole seconds;
        /// the last second before the launch reads T-0:01, the launch T+0:00.
        /// </summary>
        internal static string FormatMissionClock(double elapsedSeconds)
            => FormatMissionClock(elapsedSeconds, ParsekTimeFormat.Calendar);

        /// <summary>The same clock on a given calendar. Pure.</summary>
        internal static string FormatMissionClock(double elapsedSeconds, GameCalendar calendar)
        {
            if (double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds))
                return "T+?";
            bool before = elapsedSeconds < 0.0;
            double mag = before ? Math.Ceiling(-elapsedSeconds) : Math.Floor(elapsedSeconds);
            if (mag > 1e15)
                mag = 1e15;
            long s = (long)mag;
            if (s == 0)
                before = false;
            string prefix = ElapsedCalendar.Prefix(s, calendar, out long h, out long m, out long sec);
            var ic = CultureInfo.InvariantCulture;
            string body;
            if (prefix.Length > 0)
                body = prefix + h.ToString(ic) + ":" + m.ToString("00", ic) + ":" + sec.ToString("00", ic);
            else if (h > 0)
                body = h.ToString(ic) + ":" + m.ToString("00", ic) + ":" + sec.ToString("00", ic);
            else
                body = m.ToString(ic) + ":" + sec.ToString("00", ic);
            return (before ? "T-" : "T+") + body;
        }

        /// <summary>
        /// The rewatch title (design 2): <c>Rewatching: &lt;mission&gt;, &lt;vessel&gt;, T+&lt;time&gt;</c>
        /// on one line when it fits <paramref name="availableWidth"/>, else the mission on the
        /// first line and the vessel with the clock on the second, else (a long vessel name or a
        /// clock of years) the vessel and the clock on a line each, so the clock is never wrapped
        /// out of its line. An empty mission or vessel name is left out with its comma.
        /// <paramref name="measure"/> is the label style's width
        /// (GUIStyle.CalcSize at draw time; a fake in tests).
        /// </summary>
        internal static string[] BuildOverlayTitleLines(string missionName, string vesselName, string clock,
            Func<string, float> measure, float availableWidth)
        {
            string head = "Rewatching: " + (missionName ?? "");
            string tail = string.IsNullOrEmpty(vesselName) ? (clock ?? "") : vesselName + ", " + (clock ?? "");
            string oneLine = string.IsNullOrEmpty(missionName)
                ? "Rewatching: " + tail
                : head + ", " + tail;
            if (string.IsNullOrEmpty(missionName) || measure == null || measure(oneLine) <= availableWidth)
                return new[] { oneLine };
            if (!string.IsNullOrEmpty(vesselName) && !string.IsNullOrEmpty(clock) && measure(tail) > availableWidth)
                return new[] { head, vesselName, clock };
            return new[] { head, tail };
        }

        /// <summary>The message on screen from the Rewatch press until the copy is made and the rewind loads (5.2).</summary>
        internal const string PreparingText = "Preparing the rewatch...";

        /// <summary>The message on screen while the save is put back (every leave, any reason).</summary>
        internal const string RestoringText = "Restoring your save...";

        /// <summary>
        /// No real vessel is spawned in the rewatch flight once the mission ended (Ending) or a
        /// leave is under way (a restore queued, Restoring, Returning): the folder is put back
        /// from the copy, and nothing may write the rewound game after that.
        /// </summary>
        internal static bool BlocksRealSpawns(RewatchState state, bool restoreQueued)
        {
            if (state == RewatchState.Ending || state == RewatchState.Restoring || state == RewatchState.Returning)
                return true;
            return restoreQueued && IsInVisitFlight(state);
        }

        /// <summary>
        /// No real vessel can be touched in the visit (owner rulings 2026-12-10 D1, item 8, item
        /// 9B; design 15): no part menu, no crew hatch, on any real vessel, the mission's own,
        /// another mission's or the launch save's, near or far. True in the states whose scene is
        /// the visit's flight (Entering, Watching, Ending). Restoring and Returning are left out:
        /// the restore puts the folder back in the frame it starts and the cold load follows, and a
        /// held Restoring (a failed restore) outlives the flight into the main menu, where a part
        /// menu lock would only get in the way.
        /// </summary>
        internal static bool BlocksVesselInteraction(RewatchState state)
        {
            return IsInVisitFlight(state);
        }

        /// <summary>The rate key of a refused part or hatch click: one line per part and surface.</summary>
        internal static string InteractionRefusedRateKey(string surface, uint partPersistentId)
        {
            return "interaction-refused-" + (surface ?? "?") + "-" + partPersistentId.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The log line of a refused part or hatch click (silent for the player, owner ruling D5).</summary>
        internal static string FormatInteractionRefused(string surface, uint partPersistentId, string partName,
            uint vesselPersistentId, string vesselName)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Interaction refused surface={0} part={1} pid={2} vessel=\"{3}\" vesselPid={4}: "
                + "real vessels cannot be touched in a rewatch",
                surface ?? "?", string.IsNullOrEmpty(partName) ? "(unknown)" : partName, partPersistentId,
                vesselName ?? "(none)", vesselPersistentId);
        }

        /// <summary>The parked drone's altitude above the body radius: 50 km over the atmosphere, 30 km over an airless body.</summary>
        internal static double ParkingAltitudeMeters(bool hasAtmosphere, double atmosphereDepth)
        {
            if (hasAtmosphere && !double.IsNaN(atmosphereDepth) && atmosphereDepth > 0.0)
                return atmosphereDepth + 50000.0;
            return 30000.0;
        }

        internal static string FormatUT(double ut)
        {
            return ut.ToString("F1", CultureInfo.InvariantCulture);
        }
    }
}
