using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The Mission Rewatch session (docs/dev/design-mission-rewatch.md sections 4 to 6): from the
    /// Space Center, save the return point, run Rewind-to-Launch unchanged, start a flight on a
    /// camera drone that the far watch adopts with no ship, and leave by putting the save folder
    /// back and loading it cold into the Space Center. A static that survives the two loads of
    /// the visit (lifetime <c>load-transition</c>); never written into any save. Every state
    /// change logs one <c>[Rewatch]</c> line. The pure decisions live in
    /// <see cref="RewatchDecisions"/>, the return point in <see cref="RewatchReturnPoint"/>.
    /// </summary>
    // [ERS-exempt] The rewatched root is resolved by recording id in the raw committed list,
    // the index space the playback engine and the far watch key on (the FarWatch rationale).
    internal static partial class RewatchSession
    {
        private const string Tag = RewatchDecisions.Tag;
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        private static RewatchState state = RewatchState.Idle;
        private static string missionTreeId;
        private static string rootRecordingId;
        private static string saveFolder;
        private static string pointDir;
        // The visit's start, the marker's own: the stamp of every save the visit writes (6.4).
        private static long visitStartedUtcTicks;
        private static double rootStartUT = double.NaN;
        private static double countdownUT = double.NaN;
        private static uint dronePid;
        private static Guid droneGuid = Guid.Empty;
        private static float stateEnteredReal;
        // The Rewinding watchdog counts from the rewound scene's own load (its OnLoad), never the loading screen.
        private static bool rewindSceneLoaded;
        private static float rewindSceneLoadedReal;
        private static bool rewindSceneIsSpaceCenter;
        private static int framesInScene;
        private static bool otherSceneLoadedWhileEntering;
        // The Entering watchdog counts from the flight's own load (its OnLoad), never the loading screen.
        private static bool enteringFlightLoaded;
        private static float enteringFlightLoadedReal;
        // Session ticks (one per frame) since that load: stock's first flight save goes by frame count.
        private static int framesSinceFlightLoad;
        private static bool enteringWatchdogFired;
        // A flight start was asked for (ours, or a load that slipped into the visit) and its
        // first save (stock FlightDriver.PostInit: SaveGame "persistent", then onFlightReady) has
        // not run yet. No restore may run before it: the save would write the rewound game over it.
        private static bool flightInitialSavePending;
        // A leave that came while that save was still to come; run at flight ready.
        private static bool deferredLeave;
        private static RewatchLeaveReason deferredLeaveReason = RewatchLeaveReason.Aborted;
        // The rewatch's own next scene load (the flight start), let through the scene-load gate once.
        private static string ownSceneLoadExpected;
        // Failed restores of this visit: the folder is never loaded after one.
        private static int failedLeaves;
        private static float lastRestoreFailureReal;
        private static bool restoreHeld;
        private static float heldMessageReal;
        private static float cooldownMessageForFailureReal = -1f;
        // A load refused during the rewind wait: the abort runs from the next Update.
        private static string pendingAbortReason;
        private static RewatchLeaveReason lastLeaveReason = RewatchLeaveReason.Aborted;
        private static bool hasLastReturn;
        private static int lastRestored;
        private static int lastDeleted;
        private static bool lastVerified;
        private static bool lastReturnColdLoaded;

        // The Ending countdown (design 4): the leave reason it ends with, the real seconds
        // counted at 1x, the number on screen, and whether its leave was issued.
        private static RewatchLeaveReason endingReason = RewatchLeaveReason.MissionEnded;
        private static double endingCountedSeconds;
        private static float endingLastReal;
        private static bool endingCounting;
        private static int endingShown;
        private static bool endingLeaveIssued;
        private static int endingWarpDrops;
        // Stock's TIMEWARP control lock is held while Ending (RewatchDecisions.EndingBlocksWarpRaise).
        private static bool endingWarpLockSet;
        /// <summary>The visit runs a countdown or a wait at 1x and blocks the warp raise: an automated warp waits too.</summary>
        internal static bool BlocksWarpRaise => endingWarpLockSet;
        internal const string EndingWarpLockId = "ParsekRewatchEndingWarp";
        // The visit's one on-screen message (the countdown, then the restore message), replaced in place.
        private static ScreenMessage visitMessage;
        // A leave's restore waits behind its on-screen message until a frame has rendered (6.1).
        private static bool restoreQueued;
        private static bool restoreQueuedIsAbort;
        private static string restoreQueuedAbortWhy;
        private static RewatchLeaveReason restoreQueuedReason = RewatchLeaveReason.Aborted;
        private static int restoreQueuedTick;
        private static int tickCount;
        // The return point a verified restore left for the cold return's load to delete (6.2).
        private static string pendingDiscardDir;
        // Where the leave goes after the restore (6.1): the main menu after a pause-menu Main
        // Menu, else the Space Center at the time Rewatch was pressed.
        private static bool returnToMainMenu;
        // The mission's display name, read once at the adoption for the overlay (design 2).
        private static string missionDisplayName;
        // The seam's abandon quits on purpose without the quit's restore (the two-boot recovery).
        private static bool abandonQuitArmed;

        /// <summary>Ticks a queued restore waits: the message's frame has rendered by the second.</summary>
        internal const int RestoreQueueTicks = 2;
        /// <summary>Ticks a pressed start waits behind the preparing message (5.2, 11.19), as the restore does.</summary>
        internal const int StartQueueTicks = 2;

        // The entry gate's disk facts: reading the save folder is too slow for one frame of the button.
        private static readonly RewatchDiskFacts diskFacts = new RewatchDiskFacts(RewatchReturnPoint.SaveDirFor);

        /// <summary>Test seam: the real-time clock (null = Unity's).</summary>
        internal static Func<float> RealtimeForTesting;
        /// <summary>Test seam: one restore attempt (null = the return point's own restore).</summary>
        internal static Func<RewatchReturnPoint.RestoreOutcome> RestoreForTesting;
        /// <summary>Test seam: the cold return's arm and Space Center load (null = the game's).</summary>
        internal static Action ColdReturnForTesting;
        /// <summary>Test seam: the cold return's arm alone, for stock's own load (null = the game's).</summary>
        internal static Action ColdReturnArmOnlyForTesting;
        /// <summary>Test seam: stock's flight start gave up before its first save (null = read the game).</summary>
        internal static Func<bool> FlightStartGaveUpForTesting;
        /// <summary>Test seam: the time warp rate index (null = the game's).</summary>
        internal static Func<int> WarpRateIndexForTesting;
        /// <summary>Test seam: the time warp rate (null = the game's).</summary>
        internal static Func<float> WarpRateForTesting;
        /// <summary>Test seam: set time warp to 1x (null = the game's).</summary>
        internal static Action WarpTo1xForTesting;
        /// <summary>Test seam: set (true) or remove (false) the Ending's warp lock (null = stock's InputLockManager).</summary>
        internal static Action<bool> EndingWarpLockForTesting;
        /// <summary>Test seam: the game is paused (null = the game's).</summary>
        internal static Func<bool> PausedForTesting;
        /// <summary>Test seam: the main-menu return's load (null = the game's).</summary>
        internal static Action MainMenuReturnForTesting;
        /// <summary>Test seam: the game clock the overlay reads (null = the game's).</summary>
        internal static Func<double> UniversalTimeForTesting;
        /// <summary>Test seam: the entry gate a pressed start reads first (null = the game's).</summary>
        internal static Func<string, RewatchEntryVerdict> EntryVerdictForTesting;
        /// <summary>Test seam: the start a pressed start runs (null = TryStart).</summary>
        internal static Func<string, bool> StartForTesting;

        // The far watch and the Missions window reach the session through RewatchHooks.
        static RewatchSession()
        {
            InstallHooks();
        }

        internal static void InstallHooks()
        {
            RewatchHooks.Install(RequestEnd, RequestEnd, RequestStart,
                treeId => EvaluateEntryForTree(treeId, out Recording _, isStart: false), IsWatchingMission,
                AllowSceneLoad, () => IsActive,
                () => RewatchDecisions.IsMainMenuExitOpen(state, restoreHeld, failedLeaves),
                () => RewatchDecisions.BlocksRealSpawns(state, restoreQueued),
                () => IsInVisitFlight && !string.IsNullOrEmpty(missionTreeId) ? missionTreeId : null,
                GhostRecordingIndexForPid, RecordingTreeIdAt, WatchedBodyName);
            RewatchHooks.InstallFinish(() => IsInVisitFlight, RequestPauseMenuExit, OnApplicationQuit,
                ReadOverlayFacts);
            RewatchHooks.InstallPutBackGate(AllowMenuLoad,
                () => RewatchDecisions.IsRewoundWorld(state) ? visitStartedUtcTicks : 0L,
                () => RewatchDecisions.RefusesSaves(state));
            RewatchHooks.InstallInteraction(() => RewatchDecisions.BlocksVesselInteraction(state));
            InstallJumpHooks();
            RewatchHooks.InstallNextShip(MemberLineEndUT, HoldsRealSpawnOf);
            RewatchHooks.InstallReturnPoint(folder => RewatchReturnPoint.WillBePutBack(
                RewatchReturnPoint.ReturnPointsRoot(), folder, RewatchReturnPoint.SaveDirFor(folder)));
        }

        // The mission-only rule's reads (design 12), for the map patches through RewatchHooks.
        private static int GhostRecordingIndexForPid(uint pid)
        {
            if (!GhostMapPresence.IsGhostOrDroneVessel(pid) || pid == CameraDroneIdentity.DronePid)
                return RewatchHooks.NotAGhostMapVessel;
            return GhostMapPresence.FindRecordingIndexByVesselPid(pid);
        }

        private static string RecordingTreeIdAt(int index)
        {
            var committed = RecordingStore.CommittedRecordings;
            Recording rec = index >= 0 && index < committed.Count ? committed[index] : null;
            return rec != null ? rec.TreeId : null;
        }

        // The crash rule's linked-old-tip read (design 14) over the raw committed list, the
        // index space the explosion's own read (GhostPlaybackEngine) keys on.
        private static bool IsLinkedOldTipInCommitted(Recording rec)
        {
            return LinkedOldTip.Is(rec, RecordingStore.CommittedRecordings);
        }

        private static string WatchedBodyName()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            CelestialBody body = flight != null && flight.FarWatch != null ? flight.FarWatch.RewatchDroneBody : null;
            return body != null ? body.bodyName : null;
        }

        internal static RewatchState State => state;
        internal static bool IsActive => RewatchDecisions.IsActive(state);
        internal static bool IsInVisitFlight => RewatchDecisions.IsInVisitFlight(state);
        internal static string MissionTreeId => missionTreeId;
        internal static string RootRecordingId => rootRecordingId;
        internal static uint DronePid => dronePid;
        internal static double RootStartUT => rootStartUT;
        internal static bool HasLastReturn => hasLastReturn;
        internal static int LastRestored => lastRestored;
        internal static int LastDeleted => lastDeleted;
        internal static bool LastVerified => lastVerified;
        internal static bool LastReturnColdLoaded => lastReturnColdLoaded;
        internal static RewatchLeaveReason LastLeaveReason => lastLeaveReason;
        internal static bool ReturnToMainMenu => returnToMainMenu;

        // A Rewatch press, run from a later Update (never inside the button's GUI draw).
        private static string pendingStartTreeId;
        // The tick the preparing message went up for the pending start (-1: not yet shown);
        // the start waits StartQueueTicks behind it, so the message's frame renders first.
        private static int startQueuedTick = -1;
        // Every TryStart run, refused or not (the seam's start reads it to know its press ran).
        private static int startAttempts;

        internal static int StartAttempts => startAttempts;

        /// <summary>The scene is the Space Center (the only scene that offers Rewatch).</summary>
        internal static bool IsSpaceCenterScene()
        {
            return ReadLoadedSceneCore() == GameScenes.SPACECENTER;
        }

        // A leave asked for outside the session's Update (a far-watch or GUI callback, the
        // scene-load gate), run from the next Update.
        private static bool pendingLeave;
        private static RewatchLeaveReason pendingLeaveReason;

        /// <summary>
        /// An end request (the far watch's end, a pause-menu exit; design 4, 6.1): the
        /// mission's end and the player's exits in Watching start the Ending countdown (a state
        /// change only); everything else leaves from the next <see cref="Tick"/>. Never runs a
        /// leave or a restore itself, so a far-watch or playback-policy callback that asks for
        /// the end is never unwound by the restore and the scene load.
        /// </summary>
        internal static void RequestEnd(RewatchLeaveReason reason)
        {
            if (restoreQueued || pendingLeave)
            {
                ParsekLog.VerboseRateLimited(Tag, "end-request-already-leaving",
                    "End request reason=" + reason + " state=" + state + ": a leave is already under way", 2.0);
                return;
            }
            // The end of the whole mission (design 14): while a next-ship countdown or its
            // hand-over runs, the old ship's end is not the mission's; any other request (the
            // pause menu's exits) wins over the countdown.
            if (state == RewatchState.Watching && NextShipPhase != RewatchNextShipPhase.None)
            {
                if (reason == RewatchLeaveReason.MissionEnded)
                {
                    ParsekLog.VerboseRateLimited(Tag, "end-request-next-ship",
                        "End request reason=MissionEnded ignored: the next-ship " + NextShipPhase
                        + " runs (target=" + (NextShipTargetId ?? "(none)") + ")", 2.0);
                    return;
                }
                DropNextShip("end-request-" + reason, true);
            }
            else if (state == RewatchState.Watching && reason == RewatchLeaveReason.MissionEnded
                && (HoldEndForJumpFollow() || HoldEndForLostWatch() || TryNextShipOnFarWatchEnd()))
                return;
            RewatchEndRequestStep step = RewatchDecisions.DecideEndRequest(state, reason);
            switch (step)
            {
                case RewatchEndRequestStep.Ignore:
                    ParsekLog.VerboseRateLimited(Tag, "end-request-ignored-" + reason + "-" + state,
                        "End request ignored reason=" + reason + " state=" + state, 2.0);
                    return;
                case RewatchEndRequestStep.StartCountdown:
                    BeginEnding(reason);
                    return;
                default:
                    ParsekLog.Info(Tag, "End request reason=" + reason + " state=" + state
                        + (state == RewatchState.Ending ? ": the countdown is skipped, leaving" : ": leaving")
                        + " from the next update");
                    pendingLeave = true;
                    pendingLeaveReason = reason;
                    return;
            }
        }

        /// <summary>
        /// A pause-menu exit in the visit (design 6.1, step 3): Space Center and Tracking
        /// Station come back to the Space Center at the time Rewatch was pressed, Main Menu (and
        /// a scenario's Quit) to the main menu, both after the restore. In Watching it starts
        /// the countdown, in Ending it skips the rest (the only player exit, owner ruling
        /// 2026-12-09 22:50Z: [ and ] step through the mission's vessels instead). The
        /// destination is taken only by a request the session acts on.
        /// </summary>
        internal static void RequestPauseMenuExit(bool toMainMenu)
        {
            string dest = toMainMenu ? "MAINMENU" : "SPACECENTER";
            bool leaving = restoreQueued || pendingLeave;
            RewatchEndRequestStep step = leaving ? RewatchEndRequestStep.Ignore
                : RewatchDecisions.DecideEndRequest(state, RewatchLeaveReason.PauseMenuExit);
            if (step != RewatchEndRequestStep.Ignore)
                returnToMainMenu = toMainMenu;
            ParsekLog.Info(Tag, "Pause menu exit dest=" + dest + " state=" + state + " step=" + step
                + (leaving ? " (a leave is already under way)" : "") + "; return after the restore to "
                + (ReturnToMainMenu ? "the main menu" : "the Space Center"));
            RequestEnd(RewatchLeaveReason.PauseMenuExit);
        }

        /// <summary>A Rewatch press: the start runs from the next <see cref="Tick"/>.</summary>
        internal static void RequestStart(string treeId)
        {
            pendingStartTreeId = treeId;
            ParsekLog.Verbose(Tag, "start requested mission=" + (treeId ?? "(none)"));
        }

        /// <summary>The rewatched mission's tree is <paramref name="treeId"/> and the visit is in its flight.</summary>
        internal static bool IsWatchingMission(string treeId)
        {
            return IsInVisitFlight && !string.IsNullOrEmpty(treeId)
                && string.Equals(treeId, missionTreeId, StringComparison.Ordinal);
        }

        /// <summary>
        /// The scene-load gate, from the <c>HighLogic.LoadScene</c> prefix through
        /// <see cref="RewatchHooks.AllowSceneLoad"/> (6.1): every scene change goes through that
        /// one call. A load in the visit that is not the rewatch's own (the Timeline's Warp to
        /// time, a pause-menu exit, any other caller) would load the rewound save and leave the
        /// session running, so it is refused and the visit leaves instead, from the next Update;
        /// while the save could not be put back nothing loads. With no session a save a crashed
        /// rewatch left waits for its put-back (<see cref="RewatchPutBackGate"/>). False refuses the load.
        /// </summary>
        internal static bool AllowSceneLoad(string destination)
        {
            if (state == RewatchState.Idle && RewatchPutBackGate.WaitingCount > 0
                && !RewatchPutBackGate.AllowSceneLoad(destination, ReadSaveFolderCore()))
                return false;
            bool own = ownSceneLoadExpected != null
                && string.Equals(ownSceneLoadExpected, destination, StringComparison.Ordinal);
            if (own)
            {
                ownSceneLoadExpected = null;
                ReassertHeldFlightStart();
            }
            bool mainMenu = string.Equals(destination, GameScenes.MAINMENU.ToString(), StringComparison.Ordinal);
            bool menuOpen = RewatchDecisions.IsMainMenuExitOpen(state, restoreHeld, failedLeaves);
            // Stock's flight start falls back to the Space Center only.
            bool gaveUp = !own && state == RewatchState.Entering
                && string.Equals(destination, GameScenes.SPACECENTER.ToString(), StringComparison.Ordinal)
                && FlightStartGaveUp();
            bool returns = !returnToMainMenu
                && string.Equals(destination, GameScenes.SPACECENTER.ToString(), StringComparison.Ordinal);
            RewatchSceneLoadVerdict verdict = RewatchDecisions.DecideSceneLoad(state, own, mainMenu, menuOpen, gaveUp,
                returns);
            string dest = destination ?? "(none)";
            switch (verdict)
            {
                case RewatchSceneLoadVerdict.RefuseAndLeave:
                    ParsekLog.InfoRateLimited(Tag, "scene-load-refused-" + destination,
                        "Scene load refused dest=" + dest + " state=" + state
                        + ": the rewatch leaves instead (the save is put back first)", 2.0);
                    pendingLeave = true;
                    pendingLeaveReason = RewatchLeaveReason.SceneChange;
                    return false;
                case RewatchSceneLoadVerdict.RefuseAndAbort:
                    ParsekLog.InfoRateLimited(Tag, "scene-load-refused-" + destination,
                        "Scene load refused dest=" + dest + " state=" + state
                        + ": the rewatch is aborted instead (the save is put back first)", 2.0);
                    pendingAbortReason = "scene-request:" + dest;
                    return false;
                case RewatchSceneLoadVerdict.AllowAsAbortReturn:
                    return AbortIntoStocksOwnLoad(dest);
                case RewatchSceneLoadVerdict.AllowMainMenuAndHold:
                    ParsekLog.Warn(Tag, "Scene load allowed dest=" + dest + " state=" + state
                        + " after a failed restore: holding, no save may load until the game restarts");
                    SetState(RewatchState.Restoring, "main-menu-after-failed-restore");
                    restoreHeld = true;
                    pendingLeave = false;
                    deferredLeave = false;
                    return true;
                case RewatchSceneLoadVerdict.Refuse:
                    ParsekLog.InfoRateLimited(Tag, "scene-load-held-" + destination,
                        "Scene load refused dest=" + dest + " state=" + state
                        + ": the save could not be put back, so nothing may load it", 2.0);
                    if (restoreHeld)
                        HeldLoadRefusedMessage();
                    return false;
                case RewatchSceneLoadVerdict.RefuseWhileReturning:
                    ParsekLog.InfoRateLimited(Tag, "scene-load-refused-returning-" + destination,
                        "Scene load refused dest=" + dest + " state=" + state
                        + ": the save is put back and only the return's own scene loads it", 2.0);
                    return false;
                default:
                    if (own)
                        ParsekLog.Verbose(Tag, "Scene load allowed dest=" + dest + " (the rewatch's own)");
                    else if (state == RewatchState.Restoring)
                        ParsekLog.Info(Tag, "Scene load allowed dest=" + dest
                            + " while holding (the main menu loads no save; the game can be quit there)");
                    else if (state == RewatchState.Returning)
                        NoteReturnLoadPassed(dest);
                    return true;
            }
        }

        /// <summary>
        /// Stock's flight start gave up before its first save and asks for a scene: put the
        /// folder back now and let that load be the cold return. A failed restore refuses it
        /// and holds (the folder is never loaded).
        /// </summary>
        private static bool AbortIntoStocksOwnLoad(string dest)
        {
            ParsekLog.Warn(Tag, "Aborted phase=Entering reason=flight-start-gave-up dest=" + dest
                + ": stock's flight start returned before its first save; its load becomes the cold return");
            lastLeaveReason = RewatchLeaveReason.Aborted;
            flightInitialSavePending = false;
            deferredLeave = false;
            pendingLeave = false;
            SetState(RewatchState.Restoring, "abort:flight-start-gave-up");
            ShowVisitMessage(RewatchDecisions.RestoringText, 30f);
            if (!RestoreFolder(true))
            {
                HoldAfterFailedRestore("flight-start-gave-up");
                return false;
            }
            SetState(RewatchState.Returning, "restored");
            ArmColdReturnOnly();
            return true;
        }

        // ------------------------------------------------------------------ entry (5.1)

        /// <summary>
        /// The entry gate for a mission's tree (5.1), read live: the button's enabled state and
        /// hover, and the start's refusal. <paramref name="isStart"/>: the start needs the save
        /// folder's whole size and may read it at once; a button, which asks on every draw, and a
        /// press, whose preparing message is not up yet, take one step of the reading.
        /// </summary>
        internal static RewatchEntryVerdict EvaluateEntryForTree(string treeId, out Recording root,
            bool isStart)
        {
            root = null;
            var inputs = new RewatchEntryInputs();
            inputs.SceneIsSpaceCenter = ReadLoadedSceneCore() == GameScenes.SPACECENTER;
            inputs.SessionActive = IsActive;
            Recording owner = null;
            root = ResolveRoot(treeId);
            inputs.HasRoot = root != null;
            inputs.RootNeverLeftLaunchSite = LaunchSiteOnlyGhost.IsHidden(root);
            if (root != null)
                owner = RecordingStore.GetRewindRecording(root);
            ParsekScenario scenario = ParsekScenario.Instance;
            inputs.ReFlyMarkerLive = scenario != null && scenario.ActiveReFlySessionMarker != null;
            inputs.MergeJournalUnfinished = scenario != null
                && RewindLauncher.IsMergeJournalUnfinished(scenario.ActiveMergeJournal);
            inputs.PendingTree = PendingTreeSlot.HasPendingTree;
            if (owner != null)
            {
                string reason;
                // A rewatch is a visit that puts the save back afterwards, so a launch from before a
                // reinstall stays watchable (owner ruling 7, 2026-12-18).
                inputs.CanRewind = RewindLauncher.CanRewind(owner, out reason, isRecording: false,
                    allowBeforeReinstall: true);
                inputs.CanRewindReason = reason;
            }
            else
            {
                inputs.CanRewind = false;
                // A mission whose vessel was already flying when Parsek started recording it
                // says why it has no launch save; any other missing save keeps the fallback.
                inputs.CanRewindReason = root != null
                    && RewindLauncher.LineStartedWithoutLaunch(root, RecordingStore.CommittedTrees)
                    ? RewindLauncher.FlewBeforeRecordingReason
                    : null;
            }
            string folder = ReadSaveFolderCore();
            if (inputs.SceneIsSpaceCenter && !string.IsNullOrEmpty(folder))
            {
                inputs.MarkerPresent = RewatchReturnPoint.MarkerExists(RewatchReturnPoint.ReturnPointsRoot(), folder);
                if (isStart)
                    diskFacts.ForStart(folder, RealNow());
                else
                    diskFacts.Step(folder, RealNow(), tickCount);
                inputs.FreeDiskBytes = diskFacts.FreeBytes;
                inputs.FolderBytes = diskFacts.FolderBytes;
            }
            else
            {
                inputs.FreeDiskBytes = -1;
            }
            return RewatchDecisions.EvaluateEntry(inputs);
        }

        /// <summary>The mission tree's root recording (the tree's own root, else its earliest committed member).</summary>
        internal static Recording ResolveRoot(string treeId)
        {
            if (string.IsNullOrEmpty(treeId))
                return null;
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            RecordingTree tree = null;
            for (int i = 0; trees != null && i < trees.Count; i++)
                if (trees[i] != null && string.Equals(trees[i].Id, treeId, StringComparison.Ordinal))
                {
                    tree = trees[i];
                    break;
                }
            if (tree == null)
                return null;
            var committed = RecordingStore.CommittedRecordings;
            Recording best = null;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording r = committed[i];
                if (r == null || !string.Equals(r.TreeId, treeId, StringComparison.Ordinal))
                    continue;
                if (!string.IsNullOrEmpty(tree.RootRecordingId)
                    && string.Equals(r.RecordingId, tree.RootRecordingId, StringComparison.Ordinal))
                    return r;
                if (best == null || r.StartUT < best.StartUT)
                    best = r;
            }
            return best;
        }

        /// <summary>The committed index of a recording id, or -1.</summary>
        internal static int FindCommittedIndex(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return -1;
            var committed = RecordingStore.CommittedRecordings;
            for (int i = 0; i < committed.Count; i++)
                if (committed[i] != null && string.Equals(committed[i].RecordingId, recordingId, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        /// <summary>
        /// Press Rewatch (5.2, 5.3): the gates, the return point, then Rewind-to-Launch on the
        /// mission's root, unchanged. False with a refusal token when nothing started.
        /// </summary>
        internal static bool TryStart(string treeId, out string refusal)
        {
            startAttempts++;
            Recording root;
            RewatchEntryVerdict verdict = EvaluateEntryForTree(treeId, out root, isStart: true);
            if (!verdict.Allowed)
            {
                refusal = verdict.Token;
                ParsekLog.InfoRateLimited(Tag, "entry-refused-" + verdict.Token,
                    "Entry refused reason=" + verdict.Token + " mission=" + (treeId ?? "(none)"), 5.0);
                return false;
            }
            refusal = null;
            missionTreeId = treeId;
            rootRecordingId = root.RecordingId;
            saveFolder = ReadSaveFolderCore();
            hasLastReturn = false;
            lastReturnColdLoaded = false;
            failedLeaves = 0;
            restoreHeld = false;
            SetState(RewatchState.Preparing, "press");

            pointDir = RewatchReturnPoint.PointDirFor(RewatchReturnPoint.ReturnPointsRoot(), saveFolder);
            var marker = new RewatchMarker
            {
                SaveFolder = saveFolder,
                ProcessSessionId = ParsekProcess.ProcessSessionId.ToString("N"),
                StartedUtcTicks = DateTime.UtcNow.Ticks,
                MissionTreeId = treeId,
            };
            visitStartedUtcTicks = marker.StartedUtcTicks;
            string problem = RewatchReturnPoint.Prepare(RewatchReturnPoint.SaveDirFor(saveFolder), pointDir, marker,
                EntrySaveCore);
            if (problem != null)
            {
                refusal = "return-point-" + problem;
                ParsekLog.Warn(Tag, "Aborted phase=Preparing reason=" + refusal);
                ClearVisitMessage();
                ParsekLog.ScreenMessage("Rewatch could not start: the save could not be copied", 5f);
                SetState(RewatchState.Idle, "prepare-failed");
                ClearVisit();
                return false;
            }

            Recording owner = RecordingStore.GetRewindRecording(root);
            SetState(RewatchState.Rewinding, "return-point-ready");
            rewindSceneLoaded = false;
            rewindSceneIsSpaceCenter = false;
            framesInScene = 0;
            ParsekLog.Info(Tag, string.Format(ic, "Rewinding mission={0} root={1} save={2}",
                treeId, root.RecordingId, owner != null ? owner.RewindSaveFileName ?? "(none)" : "(none)"));
            bool loaded = false;
            bool refusalAnnounced = false;
            // The rewind's own Space Center load (synchronous inside InitiateRewind) passes the
            // scene-load gate once; any other load during the rewind wait aborts the rewatch.
            ownSceneLoadExpected = GameScenes.SPACECENTER.ToString();
            try
            {
                loaded = RewindLauncher.InitiateRewind(root, out refusalAnnounced, allowBeforeReinstall: true);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, "InitiateRewind threw " + ex.GetType().Name + ": " + ex.Message);
            }
            ownSceneLoadExpected = null;
            if (!loaded)
            {
                // The game never left the Space Center: put the files back, no load needed.
                ParsekLog.Warn(Tag, "Aborted phase=Rewinding reason=rewind-refused");
                SetState(RewatchState.Restoring, "rewind-refused");
                refusal = "rewind-refused";
                if (!RestoreFolder(false))
                {
                    HoldAfterFailedRestore("rewind-refused");
                    return false;
                }
                SetState(RewatchState.Idle, "rewind-refused");
                ClearVisitMessage();
                ClearVisit();
                // A damaged or held save file already posted its own message: one per click (R9).
                if (ShouldPostRewindRefusedMessage(refusalAnnounced))
                    ParsekLog.ScreenMessage(RewindRefusedMessage, 5f);
                else
                    ParsekLog.Info(Tag, "Rewind-refused message skipped: the rewind already showed why it stopped");
                return false;
            }
            return true;
        }

        /// <summary>The screen message of a Rewatch whose Rewind-to-Launch did not load.</summary>
        internal const string RewindRefusedMessage = "Rewatch could not start: the launch save did not load";

        /// <summary>
        /// Pure: whether a refused rewind posts <see cref="RewindRefusedMessage"/>; not when the
        /// launcher already posted its own message for the same click (ruling R9).
        /// </summary>
        internal static bool ShouldPostRewindRefusedMessage(bool refusalAnnounced)
        {
            return !refusalAnnounced;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string EntrySaveCore()
        {
            // The string overload runs Game.Updated() first, so every scenario module's OnSave
            // writes the current state (5.2 step 2).
            return GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
        }

        // ------------------------------------------------------------------ per frame

        /// <summary>
        /// Per frame from <c>ParsekScenario.Update</c> (every game scene): the Rewinding wait at
        /// the rewound Space Center, the Entering watchdog, and the quicksave / quickload notice
        /// in the visit's flight.
        /// </summary>
        internal static void Tick()
        {
            tickCount++;
            RewatchPutBackGate.TickNotice();
            if (restoreQueued)
            {
                // The restore message's frame must render before the synchronous restore.
                if (tickCount - restoreQueuedTick >= RestoreQueueTicks)
                    RunQueuedRestore();
                return;
            }
            if (pendingStartTreeId != null)
                TickPendingStart();
            if (pendingLeave)
            {
                pendingLeave = false;
                Leave(pendingLeaveReason);
                return;
            }
            // The jump to a mission moment (design 13): a queued press, then the warp's drive.
            TickJump();
            ReassertEndingWarpLock();
            switch (state)
            {
                case RewatchState.Rewinding:
                    if (pendingAbortReason != null)
                    {
                        string why = pendingAbortReason;
                        pendingAbortReason = null;
                        Abort(why);
                        break;
                    }
                    TickRewinding();
                    break;
                case RewatchState.Entering:
                    TickEntering();
                    break;
                case RewatchState.Watching:
                    NoteQuicksaveKeysCore();
                    // The countdown starts before the watched line's end, at 1x (design 11.21).
                    TickEndApproach();
                    break;
                case RewatchState.Ending:
                    NoteQuicksaveKeysCore();
                    TickEnding();
                    break;
                case RewatchState.Returning:
                    TickReturning();
                    break;
            }
        }

        // ------------------------------------------------------------------ ending (4)

        /// <summary>
        /// Watching -> Ending (design 4): the mission ended, or a pause-menu exit was confirmed. The far
        /// watch keeps the camera where it holds it; the countdown runs from the session's
        /// Update (<see cref="TickEnding"/>).
        /// </summary>
        private static void BeginEnding(RewatchLeaveReason reason)
        {
            // The Ending's own warp lock follows from the state change below.
            DropNextShip("ending", false);
            SetState(RewatchState.Ending, "end:" + reason);
            endingReason = reason;
            endingCountedSeconds = 0.0;
            endingLastReal = 0f;
            endingCounting = false;
            endingShown = 0;
            endingLeaveIssued = false;
            endingWarpDrops = 0;
            ParsekLog.Info(Tag, string.Format(ic,
                "Ending reason={0}: time warp to 1x, then a {1} s countdown at 1x, then back to the Space Center",
                reason, RewatchDecisions.EndCountdownSeconds));
        }

        /// <summary>
        /// One Update of the Ending countdown: time warp goes to 1x first (again if the player
        /// warps meanwhile; the count waits for 1x), then one number a second of real time at
        /// 1x, then the leave. Runs once; after a failed restore the visit stays in Ending and
        /// a pause-menu exit leaves again.
        /// </summary>
        private static void TickEnding()
        {
            if (endingLeaveIssued)
                return;
            float now = RealNow();
            int rateIndex;
            float rate;
            ReadWarp(out rateIndex, out rate);
            bool paused = ReadPaused();
            bool at1x = !paused && RewatchDecisions.IsWarpAt1x(rateIndex, rate);
            if (at1x && endingCounting)
                endingCountedSeconds += Math.Max(0.0, now - endingLastReal);
            endingLastReal = now;
            endingCounting = at1x;
            int number;
            RewatchEndingStep step = RewatchDecisions.DecideEndingTick(paused, rateIndex, rate, endingCountedSeconds,
                endingShown, out number);
            switch (step)
            {
                case RewatchEndingStep.Paused:
                    ParsekLog.VerboseRateLimited(Tag, "ending-paused",
                        "Ending: the game is paused; the countdown waits", 2.0);
                    break;
                case RewatchEndingStep.DropWarp:
                    endingWarpDrops++;
                    ParsekLog.Info(Tag, string.Format(ic,
                        "Ending: time warp to 1x from rateIndex={0} rate={1} (drop {2}{3}; the countdown waits for 1x, {4:F1} s counted)",
                        rateIndex, rate.ToString("0.##", ic), endingWarpDrops,
                        endingWarpDrops > 1 ? ", warp re-engaged during the countdown" : "", endingCountedSeconds));
                    DropWarpTo1x();
                    break;
                case RewatchEndingStep.WaitWarp:
                    ParsekLog.VerboseRateLimited(Tag, "ending-warp-wait",
                        "Ending: waiting for the rate to reach 1x rate=" + rate.ToString("0.##", ic), 1.0);
                    break;
                case RewatchEndingStep.Show:
                    endingShown = number;
                    ShowVisitMessage(RewatchDecisions.EndCountdownText(number, returnToMainMenu), 2f);
                    ParsekLog.Info(Tag, string.Format(ic, "Ending countdown {0} ({1:F1} s counted at 1x)",
                        number, endingCountedSeconds));
                    break;
                case RewatchEndingStep.Leave:
                    endingLeaveIssued = true;
                    ParsekLog.Info(Tag, string.Format(ic,
                        "Ending countdown done: {0:F1} s counted at 1x warpDrops={1}; leaving reason={2}",
                        endingCountedSeconds, endingWarpDrops, endingReason));
                    Leave(endingReason);
                    break;
            }
        }

        private static bool ReadPaused()
        {
            if (PausedForTesting != null)
                return PausedForTesting();
            return ReadPausedCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadPausedCore()
        {
            try
            {
                return FlightDriver.Pause;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void ReadWarp(out int rateIndex, out float rate)
        {
            if (WarpRateIndexForTesting != null || WarpRateForTesting != null)
            {
                rateIndex = WarpRateIndexForTesting != null ? WarpRateIndexForTesting() : 0;
                rate = WarpRateForTesting != null ? WarpRateForTesting() : 1f;
                return;
            }
            ReadWarpCore(out rateIndex, out rate);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadWarpCore(out int rateIndex, out float rate)
        {
            rateIndex = 0;
            rate = 1f;
            try
            {
                rateIndex = TimeWarp.CurrentRateIndex;
                rate = TimeWarp.CurrentRate;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "ending-warp-read", "Ending: time warp read threw "
                    + ex.GetType().Name + "; counting as 1x", 5.0);
            }
        }

        private static void DropWarpTo1x()
        {
            if (WarpTo1xForTesting != null)
            {
                WarpTo1xForTesting();
                return;
            }
            DropWarpTo1xCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DropWarpTo1xCore()
        {
            try
            {
                // Stock's own instant 1x, as the far watch's watch-end reset (rails or physics warp).
                TimeWarp.SetRate(0, true, false);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Ending: time warp SetRate(0) threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// A pressed start (5.2, 11.19): the first tick reads the gate and, when it passes, puts
        /// up the preparing message; the start itself (the entry save and the copy, which hold
        /// the game for a few seconds on a large career) runs <see cref="StartQueueTicks"/>
        /// ticks later, so the message's frame has rendered and the press never looks frozen.
        /// A refused gate starts nothing and shows nothing, as before.
        /// </summary>
        private static void TickPendingStart()
        {
            string treeId = pendingStartTreeId;
            bool shown = startQueuedTick >= 0;
            bool idle = state == RewatchState.Idle;
            string why = null;
            if (!shown)
            {
                if (!idle)
                    why = RewatchDecisions.TokenSessionActive;
                else
                {
                    RewatchEntryVerdict verdict = EntryVerdictForTesting != null
                        ? EntryVerdictForTesting(treeId) : EvaluateEntryForTree(treeId, out Recording _, isStart: false);
                    if (!verdict.Allowed)
                        why = verdict.Token;
                }
            }
            RewatchPendingStartStep step = RewatchDecisions.DecidePendingStart(shown, tickCount - startQueuedTick,
                StartQueueTicks, idle, why == null);
            switch (step)
            {
                case RewatchPendingStartStep.Refuse:
                    pendingStartTreeId = null;
                    startAttempts++;
                    ParsekLog.Info(Tag, "start from the Missions window refused reason=" + (why ?? "(none)"));
                    return;
                case RewatchPendingStartStep.ShowMessage:
                    startQueuedTick = tickCount;
                    // The Parsek windows hide first (remembering their layout, like the menus
                    // key), so the frame that renders before the start holds the game shows
                    // the message alone and no window stands frozen through the load.
                    windowsHiddenForStart = ParsekWindowsHost.Hide(WindowsHideVia);
                    ShowVisitMessage(RewatchDecisions.PreparingText, PreparingMessageSeconds);
                    ParsekLog.Info(Tag, "Preparing message shown mission=" + (treeId ?? "(none)")
                        + ": the start runs once the message's frame has rendered");
                    return;
                case RewatchPendingStartStep.Wait:
                    return;
            }
            pendingStartTreeId = null;
            startQueuedTick = -1;
            string refusal = state == RewatchState.Idle ? null : RewatchDecisions.TokenSessionActive;
            bool started = false;
            if (refusal == null)
            {
                if (StartForTesting != null)
                {
                    started = StartForTesting(treeId);
                    refusal = started ? null : "test";
                }
                else
                    started = TryStart(treeId, out refusal);
            }
            bool hidWindows = windowsHiddenForStart;
            windowsHiddenForStart = false;
            if (!started)
            {
                ParsekLog.Info(Tag, "start from the Missions window refused reason=" + (refusal ?? "(none)"));
                ClearVisitMessage();
                // A start that never left the Space Center gives the player the windows back.
                if (hidWindows)
                    ParsekWindowsHost.Show(WindowsShowAfterRefusalVia);
            }
        }

        /// <summary>The layout log's name for the Parsek windows hidden by a Rewatch start.</summary>
        internal const string WindowsHideVia = "rewatch";

        /// <summary>The layout log's name for the windows shown again after a refused start.</summary>
        internal const string WindowsShowAfterRefusalVia = "rewatch-refused";

        // Whether this pending start hid the Parsek windows (shown again if it is refused).
        private static bool windowsHiddenForStart;

        /// <summary>The preparing message's duration: it covers the copy and the rewind's load request.</summary>
        internal const float PreparingMessageSeconds = 10f;

        /// <summary>Takes the visit's message off the screen (the preparing message once the flight starts).</summary>
        private static void ClearVisitMessage()
        {
            ScreenMessage m = visitMessage;
            visitMessage = null;
            if (m != null)
                RemoveScreenMessageCore(m);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RemoveScreenMessageCore(ScreenMessage m)
        {
            try
            {
                ScreenMessages.RemoveMessage(m);
            }
            catch (Exception)
            {
            }
        }

        /// <summary>The visit's one screen message: the countdown's number, then the restore message.</summary>
        private static void ShowVisitMessage(string text, float duration)
        {
            visitMessage = ParsekLog.ReplaceScreenMessage(visitMessage, text, duration);
        }

        private static void TickRewinding()
        {
            if (rewindSceneLoaded)
                framesInScene++;
            RewatchRewindStep step = RewatchDecisions.DecideRewind(rewindSceneLoaded, rewindSceneIsSpaceCenter,
                RewindContext.IsRewinding, RecordingStore.RewindUTAdjustmentPending,
                RewindContext.RewindResourceAdjustmentInProgress, framesInScene,
                RealNow() - rewindSceneLoadedReal, RealNow() - stateEnteredReal);
            switch (step)
            {
                case RewatchRewindStep.Enter:
                    BeginEntering();
                    break;
                case RewatchRewindStep.AbortScene:
                    Abort("scene");
                    break;
                case RewatchRewindStep.AbortTimeout:
                    Abort("timeout");
                    break;
            }
        }

        private static void TickEntering()
        {
            // One abort per visit: a deferred or failed leave must not re-fire every frame.
            if (enteringWatchdogFired)
                return;
            if (enteringFlightLoaded)
                framesSinceFlightLoad++;
            float now = RealNow();
            RewatchEnteringCheck check = RewatchDecisions.DecideEntering(otherSceneLoadedWhileEntering,
                enteringFlightLoaded, now - enteringFlightLoadedReal, framesSinceFlightLoad, now - stateEnteredReal,
                EnteringOuterBoundSeconds());
            if (check == RewatchEnteringCheck.Wait)
                return;
            enteringWatchdogFired = true;
            RevokeHeldFlightStart();
            if (check == RewatchEnteringCheck.AbortTimeout && flightInitialSavePending)
            {
                // 60 s and EnteringTimeoutMinFrames frames after the flight's load (or no flight
                // load at all) stock's first save is past or never coming (FlightDriver.Start returned before PostInit):
                // the timeout overrides the deferral and restores now.
                ParsekLog.Warn(Tag, "Entering timeout: the flight start's first save is past or never coming; "
                    + "the deferral is overridden (flightLoaded=" + enteringFlightLoaded + ") frames=" + framesSinceFlightLoad);
                flightInitialSavePending = false;
                deferredLeave = false;
            }
            Abort(check == RewatchEnteringCheck.AbortScene ? "scene" : "timeout");
        }

        /// <summary>
        /// 5.3: at the rewound Space Center, the drone is added to the game's flight state on a
        /// parked orbit of the root's launch body, the clock set to the countdown (the root's
        /// start minus 10 s), and the flight started focused on it.
        /// </summary>
        private static void BeginEntering()
        {
            int rootIndex = FindCommittedIndex(rootRecordingId);
            if (rootIndex < 0)
            {
                Abort("root-gone");
                return;
            }
            Recording root = RecordingStore.CommittedRecordings[rootIndex];
            ShowMissionGhostsForVisit();
            try
            {
                BeginEnteringCore(root);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, "flight start threw " + ex.GetType().Name + ": " + ex.Message);
                // No flight is loading, so no flight start's first save is to come.
                flightInitialSavePending = false;
                ownSceneLoadExpected = null;
                ForgetHeldFlightStart();
                Abort("flight-start-threw");
            }
        }

        /// <summary>
        /// A rewatch always shows its mission, also one whose ghosts the player switched off:
        /// switches the mission's own recordings on for the visit. The return point was copied
        /// before this, so the put-back (at the leave, or at the next start after a crash) brings
        /// the player's switches back with the rest of the save.
        /// </summary>
        private static void ShowMissionGhostsForVisit()
        {
            int total = 0;
            int switchedOn = 0;
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec == null || !string.Equals(rec.TreeId, missionTreeId, StringComparison.Ordinal))
                    continue;
                total++;
                if (RecordingStore.SetRecordingPlaybackEnabled(rec, true))
                    switchedOn++;
            }
            ParsekLog.Info(Tag, "ghosts switched on for the visit mission=" + missionTreeId
                + " count=" + switchedOn.ToString(CultureInfo.InvariantCulture)
                + " of " + total.ToString(CultureInfo.InvariantCulture));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeginEnteringCore(Recording root)
        {
            CelestialBody body = ResolveLaunchBody(root);
            if (body == null)
            {
                Abort("no-body");
                return;
            }
            rootStartUT = GhostPlaybackEngine.ResolveGhostActivationStartUT(root);
            double nowUT = Planetarium.GetUniversalTime();
            countdownUT = RewatchDecisions.CountdownUT(rootStartUT);
            double startUT = double.IsNaN(countdownUT) ? nowUT : countdownUT;
            string why;
            ConfigNode node = CameraDrone.BuildRewatchDroneNode(body, startUT, out why);
            if (node == null)
            {
                Abort("drone-node:" + (why ?? "(none)"));
                return;
            }
            Game game = HighLogic.CurrentGame.Updated();
            if (game == null || game.flightState == null)
            {
                Abort("no-game");
                return;
            }
            var pv = new ProtoVessel(node, game);
            // At index 0, so no strip of another entry during the load can move the focus index.
            game.flightState.protoVessels.Insert(0, pv);
            game.flightState.activeVesselIdx = 0;
            game.flightState.universalTime = startUT;
            dronePid = pv.persistentId;
            droneGuid = pv.vesselID;
            SetState(RewatchState.Entering, "rewound-scene-ready");
            ClearVisitMessage();
            otherSceneLoadedWhileEntering = false;
            enteringFlightLoaded = false;
            framesSinceFlightLoad = 0;
            enteringWatchdogFired = false;
            ParsekLog.Info(Tag, string.Format(ic,
                "Entering drone={0} body={1} root={2} startUT={3} clockFrom={4} clockTo={5}",
                dronePid, body.bodyName, rootRecordingId ?? "(none)", RewatchDecisions.FormatUT(rootStartUT),
                RewatchDecisions.FormatUT(nowUT), RewatchDecisions.FormatUT(startUT)));
            // From here until flight ready no restore may run (the flight's first save is to come),
            // and the scene-load gate lets this one FLIGHT load through: at once, or when a mod
            // that held it repeats it.
            flightInitialSavePending = true;
            FlightState flightState = game.flightState;
            ownSceneLoadExpected = GameScenes.FLIGHT.ToString();
            FlightDriver.StartAndFocusVessel(game, 0);
            NoteFlightStartAsked(game, flightState);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static CelestialBody ResolveLaunchBody(Recording root)
        {
            string name = root != null ? root.StartBodyName : null;
            if (string.IsNullOrEmpty(name) && root != null && root.Points != null && root.Points.Count > 0)
                name = root.Points[0].bodyName;
            CelestialBody body = string.IsNullOrEmpty(name) ? null : FlightGlobals.GetBodyByName(name);
            return body ?? FlightGlobals.GetHomeBody();
        }

        // ------------------------------------------------------------------ load hooks

        /// <summary>
        /// <c>ParsekScenario.OnLoad</c>, right after <c>CameraDroneIdentity.ClearOnLoad</c>: the
        /// visit's flight start re-sets the drone identity before stock loads the vessels (5.3),
        /// so the drone's own load already sees it. False (nothing done) for any other load.
        /// </summary>
        internal static bool ReapplyDroneIdentityOnLoad(GameScenes scene)
        {
            if (!RewatchDecisions.ShouldReapplyDroneIdentity(state, scene == GameScenes.FLIGHT, dronePid))
                return false;
            CameraDroneIdentity.SetRewatchDrone(dronePid, droneGuid);
            return true;
        }

        /// <summary>
        /// <c>ParsekScenario.OnLoad</c>, once the load is classified: the rewind's own Space
        /// Center load is noted; the visit's flight load starts the Entering watchdog; a scene
        /// other than FLIGHT while Entering aborts; a load that reached the visit past the
        /// scene-load gate leaves it; the cold return logs <c>Returned</c> and ends the session
        /// (6.3); any other Cold load with no visit running clears the session.
        /// </summary>
        internal static void OnScenarioLoad(GameScenes scene, string coldReason)
        {
            // A Cold load other than the visit's own return starts from nothing (no visit
            // survives one); the return keeps its result for the seam's stop answer.
            if (coldReason != null && state != RewatchState.Returning)
            {
                if (state != RewatchState.Idle)
                    ParsekLog.Warn(Tag, "Aborted phase=" + state + " reason=cold-load:" + coldReason);
                ResetForColdLoad();
                return;
            }
            if (IsActive && state != RewatchState.Returning)
            {
                // A FLIGHT load runs stock's PostInit first save a few frames on; any other
                // scene's load means no flight scene is left to save.
                bool flight = scene == GameScenes.FLIGHT;
                if (flight != flightInitialSavePending)
                    ParsekLog.Verbose(Tag, "flight first save pending=" + flight + " (scene " + scene + " loaded)");
                flightInitialSavePending = flight;
                if (flight)
                    ForgetHeldFlightStart();
            }
            switch (state)
            {
                case RewatchState.Rewinding:
                    rewindSceneLoaded = true;
                    rewindSceneIsSpaceCenter = scene == GameScenes.SPACECENTER;
                    framesInScene = 0;
                    // The watchdog counts from here, never the loading screen before it.
                    rewindSceneLoadedReal = RealNow();
                    ParsekLog.Verbose(Tag, string.Format(ic, "rewound scene loaded scene={0} loadS={1}; watchdog {2} s from now",
                        scene, (rewindSceneLoadedReal - stateEnteredReal).ToString("0.0", ic),
                        RewatchDecisions.RewindTimeoutSeconds.ToString("F0", ic)));
                    break;
                case RewatchState.Entering:
                    if (scene != GameScenes.FLIGHT)
                    {
                        otherSceneLoadedWhileEntering = true;
                        ParsekLog.Warn(Tag, "Entering: scene " + scene + " loaded instead of the flight");
                    }
                    else if (!enteringFlightLoaded)
                    {
                        // The watchdog counts from here, never the loading screen before it.
                        enteringFlightLoaded = true;
                        enteringFlightLoadedReal = RealNow();
                        framesSinceFlightLoad = 0;
                        ParsekLog.Verbose(Tag, "Entering: the visit's flight loaded; watchdog "
                            + RewatchDecisions.EnteringTimeoutSeconds.ToString("F0", ic) + " s from now");
                    }
                    break;
                case RewatchState.Watching:
                case RewatchState.Ending:
                    // Every scene load in the visit goes through the scene-load gate, which turns
                    // it into the leave; one that got here anyway loaded the rewound save, so the
                    // visit leaves now (at flight ready when it is a flight).
                    ParsekLog.Warn(Tag, "scene " + scene + " loaded in the visit past the scene-load gate; leaving");
                    pendingLeave = true;
                    pendingLeaveReason = RewatchLeaveReason.SceneChange;
                    break;
                case RewatchState.Restoring:
                    if (restoreHeld)
                        ParsekLog.Warn(Tag, "scene " + scene + " loaded while the save could not be put back; "
                            + "the return point is kept for the next start");
                    break;
                case RewatchState.Returning:
                    lastReturnColdLoaded = string.Equals(coldReason, LoadReconcilePolicy.ColdReasonRewatchReturn,
                        StringComparison.Ordinal);
                    ParsekLog.Info(Tag, "Returned scene=" + scene + " coldReason=" + (coldReason ?? "(none)"));
                    DiscardPendingReturnPoint("restored");
                    SetState(RewatchState.Idle, "returned");
                    ClearVisit();
                    break;
            }
        }

        /// <summary>
        /// <c>ParsekFlight.OnFlightReady</c>: the visit's flight is up; the far watch adopts the
        /// drone with no ship on the root (5.4). Auto-record never starts here: the active vessel
        /// is the drone for the whole visit, and every recorder start refuses it.
        /// </summary>
        internal static void OnFlightReady(ParsekFlight flight)
        {
            if (!IsActive)
                return;
            // Stock fires flight ready right after the flight start's first save: from here a
            // restore is no longer written over.
            if (flightInitialSavePending)
            {
                flightInitialSavePending = false;
                ParsekLog.Verbose(Tag, "flight ready: the flight start's first save has run");
            }
            if (deferredLeave)
            {
                deferredLeave = false;
                ParsekLog.Info(Tag, "Running the deferred leave reason=" + deferredLeaveReason);
                Leave(deferredLeaveReason);
            }
            // A leave on its way out adopts nothing.
            if (restoreQueued || state != RewatchState.Entering)
                return;
            ParsekLog.Info(Tag, "Auto-record off in the rewatch flight: the active vessel is the camera drone");
            int rootIndex = FindCommittedIndex(rootRecordingId);
            Vessel drone = FindDroneCore(dronePid, droneGuid);
            string refusal = null;
            bool ok = flight != null && drone != null && rootIndex >= 0
                && flight.AdoptRewatchDroneForSession(drone, rootIndex, out refusal);
            if (!ok)
            {
                Abort("adopt-refused:" + (refusal ?? (drone == null ? "no-drone" : rootIndex < 0 ? "root-gone" : "no-far-watch")));
                return;
            }
            SetState(RewatchState.Watching, "adopted");
            ParsekLog.Info(Tag, string.Format(ic, "Adopted drone={0} member={1}", dronePid, rootRecordingId));
            missionDisplayName = ResolveMissionDisplayName(missionTreeId);
            ParsekLog.Info(Tag, "Overlay mission=\"" + (missionDisplayName ?? "") + "\" launchUT="
                + RewatchDecisions.FormatUT(rootStartUT) + ": the Watching box reads Rewatching while Watching");
            double now = ReadUniversalTimeCore();
            ParsekLog.Info(Tag, string.Format(ic, "Countdown startUT={0} holdFrom={1}",
                RewatchDecisions.FormatUT(rootStartUT), RewatchDecisions.FormatUT(now)));
            ParsekLog.Info(Tag, string.Format(ic, "Pre-start hold member={0} startUT={1}",
                rootRecordingId, RewatchDecisions.FormatUT(rootStartUT)));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vessel FindDroneCore(uint pid, Guid guid)
        {
            var vessels = FlightGlobals.Vessels;
            for (int i = 0; vessels != null && i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v != null && v.persistentId == pid && v.id == guid)
                    return v;
            }
            return null;
        }

        // ------------------------------------------------------------------ leaving (6)

        /// <summary>
        /// Leaves the visit (6.1): the restore message, then (from a later Update) put the save
        /// folder back (6.2) and load it cold into the Space Center (6.3). Safe to call more
        /// than once; only the visit's states act, and only one restore is queued at a time.
        /// </summary>
        internal static void Leave(RewatchLeaveReason reason)
        {
            if (restoreQueued)
            {
                ParsekLog.Verbose(Tag, "Leave ignored reason=" + reason + ": a restore is already queued");
                return;
            }
            // The clock is read only after a failed restore (the cool-down is all it decides).
            double sinceFailure = failedLeaves > 0 ? RealNow() - lastRestoreFailureReal : double.MaxValue;
            RewatchLeaveStep step = RewatchDecisions.DecideLeave(state, flightInitialSavePending,
                failedLeaves, sinceFailure);
            switch (step)
            {
                case RewatchLeaveStep.Ignore:
                    ParsekLog.Verbose(Tag, "Leave ignored reason=" + reason + " state=" + state);
                    return;
                case RewatchLeaveStep.Defer:
                    if (!deferredLeave)
                        ParsekLog.Info(Tag, "Leave deferred reason=" + reason + " state=" + state
                            + ": the flight start's first save has not run yet; the save is put back at flight ready");
                    deferredLeave = true;
                    deferredLeaveReason = reason;
                    return;
                case RewatchLeaveStep.CoolDown:
                    ParsekLog.InfoRateLimited(Tag, "leave-cooldown", "Leave waits reason=" + reason
                        + ": the last restore failed under "
                        + RewatchDecisions.RestoreRetryCooldownSeconds.ToString("F0", ic) + " s ago", 2.0);
                    // One message per failed restore, so a pressed key is never silent.
                    if (cooldownMessageForFailureReal != lastRestoreFailureReal)
                    {
                        cooldownMessageForFailureReal = lastRestoreFailureReal;
                        ParsekLog.ScreenMessage("Rewatch: the save is still being put back; leave again in a few seconds.", 5f);
                    }
                    return;
                case RewatchLeaveStep.GiveUp:
                    ParsekLog.InfoRateLimited(Tag, "leave-give-up", "Leave refused reason=" + reason
                        + ": the save could not be put back " + failedLeaves.ToString(ic)
                        + " times; the next start puts it back", 10.0);
                    return;
            }
            lastLeaveReason = reason;
            pendingLeave = false;
            ParsekLog.Info(Tag, "Leave reason=" + reason);
            QueueRestore(reason, false, null);
        }

        /// <summary>
        /// An abort (the watchdog, a failed rewind wait, a failed adoption): Leave(Aborted) in the
        /// visit's flight; before the flight, put the folder back and return the same way.
        /// </summary>
        private static void Abort(string reason)
        {
            ParsekLog.Warn(Tag, "Aborted phase=" + state + " reason=" + (reason ?? "(none)"));
            if (IsInVisitFlight)
            {
                Leave(RewatchLeaveReason.Aborted);
                return;
            }
            if (state != RewatchState.Rewinding)
                return;
            if (restoreQueued)
                return;
            lastLeaveReason = RewatchLeaveReason.Aborted;
            QueueRestore(RewatchLeaveReason.Aborted, true, reason);
        }

        /// <summary>
        /// Every leave's restore (6.1): the restore message goes up, then the restore itself
        /// runs from a later <see cref="Tick"/>, so the frame with the message renders before
        /// the synchronous restore holds the game.
        /// </summary>
        private static void QueueRestore(RewatchLeaveReason reason, bool isAbort, string abortWhy)
        {
            restoreQueued = true;
            restoreQueuedIsAbort = isAbort;
            restoreQueuedAbortWhy = abortWhy;
            restoreQueuedReason = reason;
            restoreQueuedTick = tickCount;
            ShowVisitMessage(RewatchDecisions.RestoringText, 30f);
            ParsekLog.Info(Tag, "Restore message shown reason=" + reason + " state=" + state
                + ": the restore runs once the message's frame has rendered");
        }

        /// <summary>The queued restore (from <see cref="Tick"/>): the leave's, or the rewind wait's abort's.</summary>
        private static void RunQueuedRestore()
        {
            restoreQueued = false;
            RewatchLeaveReason reason = restoreQueuedReason;
            if (restoreQueuedIsAbort)
            {
                string why = restoreQueuedAbortWhy;
                if (state != RewatchState.Rewinding)
                {
                    ParsekLog.Warn(Tag, "queued abort restore dropped state=" + state + " (no longer in the rewind wait)");
                    return;
                }
                SetState(RewatchState.Restoring, "abort:" + why);
                if (!RestoreFolder(true))
                {
                    HoldAfterFailedRestore("abort:" + why);
                    return;
                }
                SetState(RewatchState.Returning, "restored");
                ArmColdReturnAndLoad();
                return;
            }
            if (!IsInVisitFlight)
            {
                ParsekLog.Warn(Tag, "queued leave restore dropped reason=" + reason + " state=" + state);
                return;
            }
            if (flightInitialSavePending)
            {
                // A flight load slipped in after the leave was queued: its first save is to come.
                deferredLeave = true;
                deferredLeaveReason = reason;
                ParsekLog.Info(Tag, "Leave deferred reason=" + reason + " state=" + state
                    + ": the flight start's first save has not run yet; the save is put back at flight ready");
                return;
            }
            RewatchState from = state;
            SetState(RewatchState.Restoring, "leave:" + reason);
            if (RestoreFolder(true))
            {
                SetState(RewatchState.Returning, "restored");
                DisarmHeldFlightStart();
                if (returnToMainMenu)
                    ReturnToMainMenuAfterRestore();
                else
                    ArmColdReturnAndLoad();
                return;
            }
            // 6.2 / 6.4: a mixed folder is never loaded. The visit goes on; the copy and the
            // marker stay for another leave, or for the next start's recovery after a quit.
            failedLeaves++;
            lastRestoreFailureReal = RealNow();
            ParsekLog.Error(Tag, string.Format(ic,
                "Return restore failed after {0} attempts (leave {1} of {2}); the folder is not loaded, "
                + "the visit goes on in state {3}, the return point is kept",
                RewatchDecisions.RestoreAttemptsPerLeave, failedLeaves, RewatchDecisions.MaxFailedLeaves, from));
            SetState(from, "restore-failed");
            ShowVisitMessage(failedLeaves >= RewatchDecisions.MaxFailedLeaves
                ? "Rewatch: your save could not be put back. Go to the main menu (pause menu) and quit the game: the next start puts it back."
                : "Rewatch: your save could not be put back yet. Leave again to retry, or go to the main menu (pause menu) and quit the game: the next start puts it back.",
                10f);
        }

        /// <summary>
        /// 6.2 with up to <see cref="RewatchDecisions.RestoreAttemptsPerLeave"/> attempts. True only
        /// for a verified restore (the marker is then gone); false leaves the copy and the marker,
        /// and the caller must not load the folder.
        /// </summary>
        private static bool RestoreFolder(bool discardAtReturn)
        {
            if (RestoreForTesting == null && (string.IsNullOrEmpty(saveFolder) || string.IsNullOrEmpty(pointDir)))
            {
                ParsekLog.Error(Tag, "Return restore skipped: no return point");
                return false;
            }
            for (int attempt = 1; attempt <= RewatchDecisions.RestoreAttemptsPerLeave; attempt++)
            {
                RewatchReturnPoint.RestoreOutcome outcome = RestoreForTesting != null
                    ? RestoreForTesting()
                    : RewatchReturnPoint.Restore(RewatchReturnPoint.SaveDirFor(saveFolder), pointDir, "Return restore",
                        !discardAtReturn);
                hasLastReturn = true;
                lastRestored = outcome.Restored;
                lastDeleted = outcome.Deleted;
                lastVerified = outcome.Verified && outcome.Ok;
                if (outcome.Ok)
                {
                    // The copy goes with the cold return's load (its loading screen), not this frame.
                    if (discardAtReturn && RestoreForTesting == null)
                        pendingDiscardDir = pointDir;
                    return true;
                }
                ParsekLog.Warn(Tag, string.Format(ic, "Return restore attempt {0}/{1} failed problem={2}",
                    attempt, RewatchDecisions.RestoreAttemptsPerLeave, outcome.Problem ?? "(none)"));
            }
            return false;
        }

        /// <summary>
        /// A failed restore with no visit flight to stay in (the rewind wait's abort, a refused
        /// rewind): the session holds in Restoring, where the scene-load gate refuses every load,
        /// so the mixed folder is never loaded; the copy and the marker stay for the next start.
        /// </summary>
        private static void HoldAfterFailedRestore(string why)
        {
            restoreHeld = true;
            ParsekLog.Error(Tag, "Return restore failed after "
                + RewatchDecisions.RestoreAttemptsPerLeave.ToString(ic) + " attempts (" + (why ?? "(none)")
                + "); holding: no scene may load the folder, the return point is kept for the next start");
            ParsekLog.ScreenMessage("Rewatch: your save could not be put back. Go to the main menu (pause menu) and quit the game: the next start puts it back.", 10f);
        }

        /// <summary>
        /// 6.3: the main-menu transition's resets (a cold load reads everything from the
        /// restored files) with cold reason <c>rewatch-return</c>, then the Space Center load
        /// through the scene-exit interceptor's bypass token, so the flight-exit merge handling
        /// does not run on the rewatch flight.
        /// </summary>
        private static void ArmColdReturnAndLoad()
        {
            ExpectReturnLoad();
            if (ColdReturnForTesting != null)
            {
                ColdReturnForTesting();
                return;
            }
            ArmColdReturnAndLoadCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ArmColdReturnAndLoadCore()
        {
            ParsekScenario.ArmColdReturnForRewatch();
            ParsekFlight host = ParsekFlight.Instance;
            bool inFlight = HighLogic.LoadedSceneIsFlight;
            float timeScale = UnityEngine.Time.timeScale;
            if (RewatchDecisions.ShouldDeferReturnLoadToPhysicsStep(inFlight, host != null, timeScale))
            {
                ParsekLog.Info(Tag, "Return load: asked for after the next physics step, before the frame's Updates");
                host.StartCoroutine(LoadSpaceCenterAfterPhysicsStep());
                return;
            }
            ParsekLog.Info(Tag, "Return load: asked for at once (inFlight=" + inFlight + " host=" + (host != null)
                + " timeScale=" + timeScale.ToString("R", ic) + ")");
            LoadSpaceCenterForReturn();
        }

        private static IEnumerator LoadSpaceCenterAfterPhysicsStep()
        {
            yield return new UnityEngine.WaitForFixedUpdate();
            LoadSpaceCenterForReturn();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LoadSpaceCenterForReturn()
        {
            RewatchReturnBodyTraceProbe.AtRequest(GameScenes.SPACECENTER, "rewatch-return", false, CameraDrone.Is);
            RewatchReturnMainBodyPatch.ArmForThisFrame();
            returnLoadAsking = true;
            try { ParsekFlight.LoadSpaceCenterPastTheSceneExitInterceptor("rewatch-return"); }
            finally { returnLoadAsking = false; }
            RewatchReturnBodyTraceProbe.AtRequest(GameScenes.SPACECENTER, "rewatch-return", true, CameraDrone.Is);
        }

        /// <summary>
        /// A pause-menu Main Menu's return (6.1): the folder is put back, then the main menu
        /// loads past the scene-exit interceptor (no merge dialog, no persistent write). The
        /// main-menu transition resets every session store; a save loaded from there is Cold.
        /// The session ends at the main menu (<see cref="OnMainMenuLoaded"/>).
        /// </summary>
        private static void ReturnToMainMenuAfterRestore()
        {
            ParsekLog.Info(Tag, "Return to the main menu after the restore (pause-menu Main Menu)");
            ExpectReturnLoad();
            LoadMainMenuForReturn();
        }

        private static void LoadMainMenuForReturn()
        {
            if (MainMenuReturnForTesting != null)
            {
                MainMenuReturnForTesting();
                return;
            }
            ReturnToMainMenuCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReturnToMainMenuCore()
        {
            RewatchReturnBodyTraceProbe.AtRequest(GameScenes.MAINMENU, "rewatch-return-main-menu", false, CameraDrone.Is);
            returnLoadAsking = true;
            try { ParsekFlight.LoadScenePastTheSceneExitInterceptor(GameScenes.MAINMENU, "rewatch-return-main-menu"); }
            finally { returnLoadAsking = false; }
            RewatchReturnBodyTraceProbe.AtRequest(GameScenes.MAINMENU, "rewatch-return-main-menu", true, CameraDrone.Is);
        }

        /// <summary>
        /// The main menu is up (<c>RewatchRecoveryAddon.Awake</c>, before its recovery pass):
        /// a return to the main menu ends the session here (the return point is deleted now, so
        /// the recovery pass finds nothing of it). A held failed restore stays held: no save may
        /// load until the game restarts. True when a return ended here.
        /// </summary>
        internal static bool OnMainMenuLoaded()
        {
            if (state == RewatchState.Returning)
            {
                ParsekLog.Info(Tag, "Returned scene=MAINMENU coldReason=(none): the restored save loads Cold from here");
                DiscardPendingReturnPoint("restored");
                SetState(RewatchState.Idle, "returned-main-menu");
                ClearVisit();
                return true;
            }
            if (IsActive)
                ParsekLog.Info(Tag, "main menu up with the rewatch in state=" + state
                    + (restoreHeld ? " (holding: the save could not be put back; quit the game)" : ""));
            return false;
        }

        /// <summary>
        /// The game is closing (Unity's OnApplicationQuit, design 6.1 Quit): a running rewatch
        /// puts the save back now, with no return load; stock saves nothing on quit, so the
        /// folder stays the restored one. A failed restore keeps the copy and the marker for the
        /// next start's recovery. The seam's abandon skips this on purpose (the crash recovery's
        /// test). Preparing has no complete copy (its marker reads Copying, swept at the next
        /// start); Returning was already put back.
        /// </summary>
        internal static void OnApplicationQuit()
        {
            RewatchQuitStep step = RewatchDecisions.DecideQuit(state, abandonQuitArmed);
            switch (step)
            {
                case RewatchQuitStep.Nothing:
                    return;
                case RewatchQuitStep.KeepForRecovery:
                    ParsekLog.Warn(Tag, "Quit state=" + state
                        + ": the seam's abandon keeps the return point for the next start's recovery");
                    return;
                case RewatchQuitStep.AlreadyRestored:
                    ParsekLog.Info(Tag, "Quit state=" + state + ": the save was already put back");
                    DiscardPendingReturnPoint("quit");
                    return;
                case RewatchQuitStep.NoCopy:
                    ParsekLog.Info(Tag, "Quit state=" + state
                        + ": the copy is not complete; the save holds at most the entry save, the next start sweeps it");
                    return;
            }
            ParsekLog.Info(Tag, "Leave reason=" + RewatchLeaveReason.Quit + " state=" + state
                + ": the save is put back before the game closes (no return load)");
            lastLeaveReason = RewatchLeaveReason.Quit;
            restoreQueued = false;
            pendingLeave = false;
            deferredLeave = false;
            SetState(RewatchState.Restoring, "quit");
            if (RestoreFolder(false))
            {
                ParsekLog.Info(Tag, "Quit restore done verified=" + lastVerified + "; the game closes");
                SetState(RewatchState.Idle, "quit");
                ClearVisit();
                return;
            }
            restoreHeld = true;
            ParsekLog.Error(Tag, "Quit restore failed after " + RewatchDecisions.RestoreAttemptsPerLeave.ToString(ic)
                + " attempts; the return point is kept for the next start's recovery");
        }

        /// <summary>The seam's abandon: the next quit leaves the return point for the next start (test-only).</summary>
        internal static void ArmAbandonQuit()
        {
            abandonQuitArmed = true;
            ParsekLog.Warn(Tag, "abandon armed: the quit skips the restore and keeps the return point (test-only)");
        }

        /// <summary>The overlay's live facts (the Watching box reads them each draw).</summary>
        internal static RewatchOverlayFacts ReadOverlayFacts()
        {
            var facts = new RewatchOverlayFacts();
            facts.Mode = RewatchDecisions.DecideOverlay(state, restoreQueued || pendingLeave);
            if (facts.Mode != RewatchOverlayMode.Show)
                return facts;
            facts.MissionName = missionDisplayName;
            double now = UniversalTimeForTesting != null ? UniversalTimeForTesting() : ReadUniversalTimeCore();
            facts.ElapsedSeconds = double.IsNaN(rootStartUT) ? double.NaN : now - rootStartUT;
            // The end approach's settle (design 11.21): why a raised warp goes back to 1x.
            facts.HintText = ReadEndApproachHint(now);
            return facts;
        }

        /// <summary>The mission's name as the Missions window shows it, from its committed tree.</summary>
        private static string ResolveMissionDisplayName(string treeId)
        {
            if (string.IsNullOrEmpty(treeId))
                return null;
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            for (int i = 0; trees != null && i < trees.Count; i++)
                if (trees[i] != null && string.Equals(trees[i].Id, treeId, StringComparison.Ordinal))
                    return MissionStore.DisplayNameForTree(trees[i]);
            return null;
        }

        /// <summary>The cold return's arm only: a load already under way (stock's own) is the return.</summary>
        private static void ArmColdReturnOnly()
        {
            if (ColdReturnArmOnlyForTesting != null)
            {
                ColdReturnArmOnlyForTesting();
                return;
            }
            ArmColdReturnOnlyCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ArmColdReturnOnlyCore()
        {
            ParsekScenario.ArmColdReturnForRewatch();
        }

        /// <summary>
        /// Live: stock's flight start gave up before it started its first save. Its three early
        /// exits (incompatible flight state, no vessels, no ship; decompiled FlightDriver.Start)
        /// call LoadScene(SPACECENTER) and return before <c>flightStarted = true</c> and
        /// <c>StartCoroutine(PostInit())</c>, so in FLIGHT a load asked for while that static is
        /// still false comes with no first save behind it.
        /// </summary>
        private static bool FlightStartGaveUp()
        {
            if (FlightStartGaveUpForTesting != null)
                return FlightStartGaveUpForTesting();
            return ReadFlightStartGaveUpCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadFlightStartGaveUpCore()
        {
            return HighLogic.LoadedScene == GameScenes.FLIGHT && !FlightDriver.flightStarted;
        }

        /// <summary>
        /// The main menu's Load (<see cref="RewatchHooks.AllowMenuLoad"/>). A save this session could
        /// not put back (the hold after a failed restore) is tried once more on every click, of
        /// any save, because none may load before it is back; then the same gate as after a crash.
        /// </summary>
        internal static bool AllowMenuLoad(string folder)
        {
            if (state == RewatchState.Restoring && restoreHeld && !TryHeldRestoreAgain())
                return false;
            return RewatchPutBackGate.AllowMenuLoad(folder);
        }

        private static bool TryHeldRestoreAgain()
        {
            string folder = saveFolder;
            RewatchReturnPoint.RestoreOutcome outcome = RestoreForTesting != null ? RestoreForTesting()
                : RewatchReturnPoint.Restore(RewatchReturnPoint.SaveDirFor(folder), pointDir, "Return restore");
            if (!outcome.Ok)
            {
                bool nextStartOnly = outcome.Problem == RewatchReturnPoint.ProblemCareerCopyDamaged || outcome.Problem == "no-marker";
                ParsekLog.Info(Tag, "Load refused from=menu-load in the rewatch's own session folder=" + folder + " problem="
                    + (outcome.Problem ?? "-") + " file=" + (outcome.ProblemPath ?? "-") + " held=" + outcome.ProblemHeld);
                ParsekLog.ScreenMessage(nextStartOnly ? HeldQuitText : RewatchPutBackGate.MessageFor(folder, new RewatchFinish
                {
                    Result = RewatchFinishResult.Pending,
                    ProblemPath = outcome.ProblemPath,
                    ProblemHeld = outcome.ProblemHeld,
                }), 8f);
                return false;
            }
            lastRestored = outcome.Restored;
            lastDeleted = outcome.Deleted;
            lastVerified = outcome.Verified;
            hasLastReturn = true;
            ParsekLog.Info(Tag, "Put-back finished folder=" + folder + " from=menu-load in the rewatch's own session");
            SetState(RewatchState.Idle, "put-back-at-the-menu");
            ClearVisit();
            ParsekLog.ScreenMessage(RewatchPutBackGate.RecoveryMessage, 8f);
            return true;
        }

        /// <summary>One screen message at a time for a refused load in the hold (a player may click again).</summary>
        private static void HeldLoadRefusedMessage()
        {
            float now = RealNow();
            if (now - heldMessageReal < 5f && heldMessageReal > 0f)
                return;
            heldMessageReal = now;
            ParsekLog.ScreenMessage(HeldQuitText, 8f);
        }

        internal const string HeldQuitText =
            "Rewatch: your save could not be put back, so no save can load now. Quit the game: the next start puts it back.";

        // ------------------------------------------------------------------ helpers

        private static void SetState(RewatchState to, string why)
        {
            RewatchState from = state;
            if (from == to)
                return;
            if (!RewatchDecisions.IsLegalTransition(from, to))
                ParsekLog.Warn(Tag, "state " + from + " -> " + to + " is not a designed move (" + (why ?? "") + ")");
            state = to;
            // No permission of the visit's own loads outlives the visit's world.
            if (to == RewatchState.Restoring)
                ownSceneLoadExpected = null;
            stateEnteredReal = RealNow();
            ParsekLog.Info(Tag, "State " + from + " -> " + to + " (" + (why ?? "") + ")");
            ApplyEndingWarpLock(RewatchDecisions.EndingBlocksWarpRaise(to), "state-" + to);
        }

        /// <summary>
        /// Sets or removes stock's TIMEWARP control lock (the warp keys and the warp buttons) for
        /// the end countdown. Programmatic warp changes (the countdown's own drop to 1x) are not
        /// affected; a warp raised by anything else is still dropped by <see cref="TickEnding"/>.
        /// </summary>
        private static void ApplyEndingWarpLock(bool on, string why)
        {
            if (on == endingWarpLockSet)
                return;
            endingWarpLockSet = on;
            if (EndingWarpLockForTesting != null)
                EndingWarpLockForTesting(on);
            else
                ApplyEndingWarpLockCore(on);
            ParsekLog.Info(Tag, (on ? "Ending: time warp raise blocked (stock TIMEWARP lock " : "Ending: time warp raise unblocked (stock TIMEWARP lock ")
                + EndingWarpLockId + ", " + (why ?? "") + ")");
        }

        /// <summary>
        /// Every tick: a countdown's warp lock that is gone from stock's lock list is set again.
        /// Docking mode picked on the map empties the whole list, and the session's own flag
        /// still says the lock is on, so <see cref="ApplyEndingWarpLock"/> would do nothing.
        /// </summary>
        private static void ReassertEndingWarpLock()
        {
            if (!endingWarpLockSet || EndingWarpLockForTesting != null || IsEndingWarpLockHeldCore())
                return;
            ApplyEndingWarpLockCore(true);
            ParsekLog.InfoRateLimited(Tag, "ending-warp-lock-reasserted",
                "Ending: stock TIMEWARP lock " + EndingWarpLockId + " was cleared by something else: set again");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsEndingWarpLockHeldCore()
            => InputLockManager.lockStack.ContainsKey(EndingWarpLockId);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyEndingWarpLockCore(bool on)
        {
            try
            {
                if (on)
                    InputLockManager.SetControlLock(ControlTypes.TIMEWARP, EndingWarpLockId);
                else
                    InputLockManager.RemoveControlLock(EndingWarpLockId);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Ending: time warp lock " + (on ? "set" : "remove") + " threw "
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void ClearVisit()
        {
            missionTreeId = null;
            rootRecordingId = null;
            pointDir = null;
            visitStartedUtcTicks = 0;
            saveFolder = null;
            dronePid = 0;
            droneGuid = Guid.Empty;
            rootStartUT = double.NaN;
            countdownUT = double.NaN;
            rewindSceneLoaded = false;
            rewindSceneLoadedReal = 0f;
            rewindSceneIsSpaceCenter = false;
            framesInScene = 0;
            otherSceneLoadedWhileEntering = false;
            enteringFlightLoaded = false;
            enteringFlightLoadedReal = 0f;
            framesSinceFlightLoad = 0;
            enteringWatchdogFired = false;
            flightInitialSavePending = false;
            deferredLeave = false;
            deferredLeaveReason = RewatchLeaveReason.Aborted;
            ownSceneLoadExpected = null;
            failedLeaves = 0;
            lastRestoreFailureReal = 0f;
            restoreHeld = false;
            heldMessageReal = 0f;
            cooldownMessageForFailureReal = -1f;
            pendingAbortReason = null;
            endingReason = RewatchLeaveReason.MissionEnded;
            endingCountedSeconds = 0.0;
            endingLastReal = 0f;
            endingCounting = false;
            endingShown = 0;
            endingLeaveIssued = false;
            endingWarpDrops = 0;
            visitMessage = null;
            restoreQueued = false;
            restoreQueuedIsAbort = false;
            restoreQueuedAbortWhy = null;
            restoreQueuedReason = RewatchLeaveReason.Aborted;
            restoreQueuedTick = 0;
            returnToMainMenu = false;
            missionDisplayName = null;
            ClearJump();
            ClearEndApproach();
            ClearNextShip();
            ResetLostWatch();
            ClearHeldLoads();
        }

        /// <summary>
        /// Deletes the return point a verified restore left in phase Restored (6.2): from the
        /// cold return's load, so the deletion runs under the loading screen, not in the frozen
        /// flight frame. A crash before it leaves a Restored marker, which the next start sweeps.
        /// </summary>
        private static void DiscardPendingReturnPoint(string reason)
        {
            string dir = pendingDiscardDir;
            pendingDiscardDir = null;
            if (string.IsNullOrEmpty(dir))
                return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            RewatchReturnPoint.Discard(dir, reason);
            sw.Stop();
            ParsekLog.Verbose(Tag, "return point deleted at the cold return's load ms="
                + sw.ElapsedMilliseconds.ToString(ic));
        }

        /// <summary>A Cold load with no visit running: nothing of a previous visit stays.</summary>
        private static void ResetForColdLoad()
        {
            DiscardPendingReturnPoint("cold-load");
            pendingStartTreeId = null;
            abandonQuitArmed = false;
            startQueuedTick = -1;
            windowsHiddenForStart = false;
            tickCount = 0;
            pendingLeave = false;
            pendingLeaveReason = RewatchLeaveReason.Aborted;
            stateEnteredReal = 0f;
            state = RewatchState.Idle;
            ApplyEndingWarpLock(false, "cold-load");
            ClearVisit();
            diskFacts.Reset();
        }

        private static float RealNow()
        {
            return RealtimeForTesting != null ? RealtimeForTesting() : ReadRealtimeCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadRealtimeCore()
        {
            return UnityEngine.Time.realtimeSinceStartup;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GameScenes ReadLoadedSceneCore()
        {
            return HighLogic.LoadedScene;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadSaveFolderCore()
        {
            return HighLogic.SaveFolder;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadUniversalTimeCore()
        {
            try
            {
                return Planetarium.GetUniversalTime();
            }
            catch (Exception)
            {
                // Headless (no Planetarium): an unknown clock, which no decision reads as a time.
                return double.NaN;
            }
        }

        /// <summary>
        /// F5 / F9 in the visit's flight: the far watch's input lock refuses them; one line says
        /// so (rate-limited), so a pressed key is never silent.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void NoteQuicksaveKeysCore()
        {
            try
            {
                if (GameSettings.QUICKSAVE.GetKeyDown(true))
                    ParsekLog.InfoRateLimited(Tag, "quicksave-refused",
                        "Quicksave refused while rewatching (the save is put back on leaving)", 5.0);
                if (GameSettings.QUICKLOAD.GetKeyDown(true))
                    ParsekLog.InfoRateLimited(Tag, "quickload-refused",
                        "Quickload refused while rewatching", 5.0);
            }
            catch (Exception)
            {
            }
        }

        internal static void ResetForTesting()
        {
            RewatchPutBackGate.ResetForTesting();
            RewatchInUseLock.ResetForTesting();
            RewatchOwnSave.ResetForTesting();
            ResetForColdLoad();
            hasLastReturn = false;
            lastRestored = 0;
            lastDeleted = 0;
            lastVerified = false;
            lastReturnColdLoaded = false;
            lastLeaveReason = RewatchLeaveReason.Aborted;
            stateEnteredReal = 0f;
            RealtimeForTesting = null;
            RestoreForTesting = null;
            ColdReturnForTesting = null;
            ColdReturnArmOnlyForTesting = null;
            FlightStartGaveUpForTesting = null;
            WarpRateIndexForTesting = null;
            WarpRateForTesting = null;
            WarpTo1xForTesting = null;
            PausedForTesting = null;
            MainMenuReturnForTesting = null;
            UniversalTimeForTesting = null;
            abandonQuitArmed = false;
            EntryVerdictForTesting = null;
            StartForTesting = null;
            pendingDiscardDir = null;
            ResetJumpTestSeams();
            WatchedLineEndForTesting = null;
            PhysicsWarpRatesForTesting = null;
            FrameBoundRealSForTesting = null;
            EndingWarpLockForTesting = null;
            ResetNextShipTestSeams();
            ResetHeldLoadTestSeams();
        }

        /// <summary>Test seam: put the session in a state without running its side effects.</summary>
        internal static void SetStateForTesting(RewatchState s, string treeId, string rootId)
        {
            state = s;
            missionTreeId = treeId;
            rootRecordingId = rootId;
        }

        /// <summary>Test seam: the overlay's mission name and the root's launch UT.</summary>
        internal static void SetOverlayFactsForTesting(string missionName, double launchUT)
        {
            missionDisplayName = missionName;
            rootStartUT = launchUT;
        }

        /// <summary>Test seam: the rewatch's own next scene load (null clears it).</summary>
        internal static void SetOwnSceneLoadForTesting(string destination)
        {
            ownSceneLoadExpected = destination;
        }

        /// <summary>Test seam: a flight start whose first save has not run yet (5.3).</summary>
        internal static void SetFlightInitialSavePendingForTesting(bool pending, bool ownFlightLoadExpected)
        {
            flightInitialSavePending = pending;
            ownSceneLoadExpected = ownFlightLoadExpected ? GameScenes.FLIGHT.ToString() : null;
        }
    }
}
