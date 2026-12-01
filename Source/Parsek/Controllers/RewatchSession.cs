using System;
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
    internal static class RewatchSession
    {
        private const string Tag = RewatchDecisions.Tag;
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        private static RewatchState state = RewatchState.Idle;
        private static string missionTreeId;
        private static string rootRecordingId;
        private static string saveFolder;
        private static string pointDir;
        private static double rootStartUT = double.NaN;
        private static double countdownUT = double.NaN;
        private static uint dronePid;
        private static Guid droneGuid = Guid.Empty;
        private static float stateEnteredReal;
        private static bool rewindSceneLoaded;
        private static bool rewindSceneIsSpaceCenter;
        private static int framesInScene;
        private static bool otherSceneLoadedWhileEntering;
        private static RewatchLeaveReason lastLeaveReason = RewatchLeaveReason.Aborted;
        private static bool hasLastReturn;
        private static int lastRestored;
        private static int lastDeleted;
        private static bool lastVerified;
        private static bool lastReturnColdLoaded;

        // Disk gate cache: the save folder walk is too slow for the button's every frame.
        private static float diskCheckedReal = -1000f;
        private static string diskCheckedFolder;
        private static long diskFreeBytes = -1;
        private static long diskFolderBytes;
        internal const float DiskCheckIntervalSeconds = 5f;

        /// <summary>Test seam: the real-time clock (null = Unity's).</summary>
        internal static Func<float> RealtimeForTesting;

        internal static RewatchState State => state;
        internal static bool IsActive => RewatchDecisions.IsActive(state);
        internal static bool IsInVisitFlight => RewatchDecisions.IsInVisitFlight(state);
        internal static string MissionTreeId => missionTreeId;
        internal static string RootRecordingId => rootRecordingId;
        internal static uint DronePid => dronePid;
        internal static double CountdownStartUT => countdownUT;
        internal static double RootStartUT => rootStartUT;
        internal static bool HasLastReturn => hasLastReturn;
        internal static int LastRestored => lastRestored;
        internal static int LastDeleted => lastDeleted;
        internal static bool LastVerified => lastVerified;
        internal static bool LastReturnColdLoaded => lastReturnColdLoaded;
        internal static RewatchLeaveReason LastLeaveReason => lastLeaveReason;

        // A Rewatch press, run from the next Update (never inside the button's GUI draw).
        private static string pendingStartTreeId;
        // Every TryStart run, refused or not (the seam's start reads it to know its press ran).
        private static int startAttempts;

        internal static int StartAttempts => startAttempts;

        /// <summary>The scene is the Space Center (the only scene that offers Rewatch).</summary>
        internal static bool IsSpaceCenterScene()
        {
            return ReadLoadedSceneCore() == GameScenes.SPACECENTER;
        }

        // A leave asked for from a GUI draw (the W* button), run from the next Update.
        private static bool pendingLeave;
        private static RewatchLeaveReason pendingLeaveReason;

        /// <summary>A leave from a GUI draw: <see cref="Leave"/> runs from the next <see cref="Tick"/>.</summary>
        internal static void RequestLeave(RewatchLeaveReason reason)
        {
            if (!IsInVisitFlight)
                return;
            pendingLeave = true;
            pendingLeaveReason = reason;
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

        // ------------------------------------------------------------------ entry (5.1)

        /// <summary>
        /// The entry gate for a mission's tree (5.1), read live: the button's enabled state and
        /// hover, and the start's refusal.
        /// </summary>
        internal static RewatchEntryVerdict EvaluateEntryForTree(string treeId, out Recording root)
        {
            root = null;
            var inputs = new RewatchEntryInputs();
            inputs.SceneIsSpaceCenter = ReadLoadedSceneCore() == GameScenes.SPACECENTER;
            inputs.SessionActive = IsActive;
            Recording owner = null;
            root = ResolveRoot(treeId);
            inputs.HasRoot = root != null;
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
                inputs.CanRewind = RewindLauncher.CanRewind(owner, out reason, isRecording: false);
                inputs.CanRewindReason = reason;
            }
            else
            {
                inputs.CanRewind = false;
                inputs.CanRewindReason = null;
            }
            string folder = ReadSaveFolderCore();
            if (inputs.SceneIsSpaceCenter && !string.IsNullOrEmpty(folder))
            {
                inputs.MarkerPresent = RewatchReturnPoint.MarkerExists(RewatchReturnPoint.ReturnPointsRoot(), folder);
                RefreshDiskFacts(folder);
                inputs.FreeDiskBytes = diskFreeBytes;
                inputs.FolderBytes = diskFolderBytes;
            }
            else
            {
                inputs.FreeDiskBytes = -1;
            }
            return RewatchDecisions.EvaluateEntry(inputs);
        }

        private static void RefreshDiskFacts(string folder)
        {
            float now = RealNow();
            if (string.Equals(folder, diskCheckedFolder, StringComparison.Ordinal)
                && now - diskCheckedReal < DiskCheckIntervalSeconds)
                return;
            diskCheckedFolder = folder;
            diskCheckedReal = now;
            string saveDir = RewatchReturnPoint.SaveDirFor(folder);
            diskFolderBytes = Math.Max(0L, RewatchReturnPoint.FolderBytes(saveDir));
            diskFreeBytes = RewatchReturnPoint.FreeBytes(saveDir);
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
            RewatchEntryVerdict verdict = EvaluateEntryForTree(treeId, out root);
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
            SetState(RewatchState.Preparing, "press");

            pointDir = RewatchReturnPoint.PointDirFor(RewatchReturnPoint.ReturnPointsRoot(), saveFolder);
            var marker = new RewatchMarker
            {
                SaveFolder = saveFolder,
                ProcessSessionId = ParsekProcess.ProcessSessionId.ToString("N"),
                StartedUtcTicks = DateTime.UtcNow.Ticks,
                MissionTreeId = treeId,
            };
            string problem = RewatchReturnPoint.Prepare(RewatchReturnPoint.SaveDirFor(saveFolder), pointDir, marker,
                EntrySaveCore);
            if (problem != null)
            {
                refusal = "return-point-" + problem;
                ParsekLog.Warn(Tag, "Aborted phase=Preparing reason=" + refusal);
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
            try
            {
                loaded = RewindLauncher.InitiateRewind(root);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, "InitiateRewind threw " + ex.GetType().Name + ": " + ex.Message);
            }
            if (!loaded)
            {
                // The game never left the Space Center: put the files back, no load needed.
                ParsekLog.Warn(Tag, "Aborted phase=Rewinding reason=rewind-refused");
                SetState(RewatchState.Restoring, "rewind-refused");
                RestoreFolder();
                SetState(RewatchState.Idle, "rewind-refused");
                ClearVisit();
                refusal = "rewind-refused";
                ParsekLog.ScreenMessage("Rewatch could not start: the launch save did not load", 5f);
                return false;
            }
            return true;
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
            if (pendingStartTreeId != null)
            {
                string treeId = pendingStartTreeId;
                pendingStartTreeId = null;
                string refusal;
                if (state == RewatchState.Idle && !TryStart(treeId, out refusal))
                    ParsekLog.Info(Tag, "start from the Missions window refused reason=" + (refusal ?? "(none)"));
            }
            if (pendingLeave)
            {
                pendingLeave = false;
                Leave(pendingLeaveReason);
                return;
            }
            switch (state)
            {
                case RewatchState.Rewinding:
                    TickRewinding();
                    break;
                case RewatchState.Entering:
                    TickEntering();
                    break;
                case RewatchState.Watching:
                case RewatchState.Ending:
                    NoteQuicksaveKeysCore();
                    break;
            }
        }

        private static void TickRewinding()
        {
            if (rewindSceneLoaded)
                framesInScene++;
            RewatchRewindStep step = RewatchDecisions.DecideRewind(rewindSceneLoaded, rewindSceneIsSpaceCenter,
                RewindContext.IsRewinding, RecordingStore.RewindUTAdjustmentPending,
                RewindContext.RewindResourceAdjustmentInProgress, framesInScene, RealNow() - stateEnteredReal);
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
            RewatchEnteringCheck check = RewatchDecisions.DecideEntering(otherSceneLoadedWhileEntering,
                RealNow() - stateEnteredReal);
            if (check == RewatchEnteringCheck.AbortScene)
                Abort("scene");
            else if (check == RewatchEnteringCheck.AbortTimeout)
                Abort("timeout");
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
            try
            {
                BeginEnteringCore(root);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, "flight start threw " + ex.GetType().Name + ": " + ex.Message);
                Abort("flight-start-threw");
            }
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
            otherSceneLoadedWhileEntering = false;
            ParsekLog.Info(Tag, string.Format(ic,
                "Entering drone={0} body={1} root={2} startUT={3} clockFrom={4} clockTo={5}",
                dronePid, body.bodyName, rootRecordingId ?? "(none)", RewatchDecisions.FormatUT(rootStartUT),
                RewatchDecisions.FormatUT(nowUT), RewatchDecisions.FormatUT(startUT)));
            FlightDriver.StartAndFocusVessel(game, 0);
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
        /// Center load is noted; a scene other than FLIGHT while Entering aborts; the cold
        /// return logs <c>Returned</c> and ends the session (6.3); any other Cold load with no
        /// visit running clears the session.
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
            switch (state)
            {
                case RewatchState.Rewinding:
                    rewindSceneLoaded = true;
                    rewindSceneIsSpaceCenter = scene == GameScenes.SPACECENTER;
                    framesInScene = 0;
                    ParsekLog.Verbose(Tag, "rewound scene loaded scene=" + scene);
                    break;
                case RewatchState.Entering:
                    if (scene != GameScenes.FLIGHT)
                    {
                        otherSceneLoadedWhileEntering = true;
                        ParsekLog.Warn(Tag, "Entering: scene " + scene + " loaded instead of the flight");
                    }
                    break;
                case RewatchState.Returning:
                    lastReturnColdLoaded = string.Equals(coldReason, LoadReconcilePolicy.ColdReasonRewatchReturn,
                        StringComparison.Ordinal);
                    ParsekLog.Info(Tag, "Returned scene=" + scene + " coldReason=" + (coldReason ?? "(none)"));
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
            if (state != RewatchState.Entering)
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
        /// Leaves the visit (6.1): put the save folder back (6.2), then load it cold into the
        /// Space Center (6.3). Safe to call more than once; only the visit's states act.
        /// </summary>
        internal static void Leave(RewatchLeaveReason reason)
        {
            if (!IsInVisitFlight)
            {
                ParsekLog.Verbose(Tag, "Leave ignored reason=" + reason + " state=" + state);
                return;
            }
            lastLeaveReason = reason;
            ParsekLog.Info(Tag, "Leave reason=" + reason);
            SetState(RewatchState.Restoring, "leave:" + reason);
            RestoreFolder();
            SetState(RewatchState.Returning, "restored");
            ArmColdReturnAndLoad();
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
            lastLeaveReason = RewatchLeaveReason.Aborted;
            SetState(RewatchState.Restoring, "abort:" + reason);
            RestoreFolder();
            SetState(RewatchState.Returning, "restored");
            ArmColdReturnAndLoad();
        }

        private static void RestoreFolder()
        {
            if (string.IsNullOrEmpty(saveFolder) || string.IsNullOrEmpty(pointDir))
            {
                ParsekLog.Error(Tag, "Return restore skipped: no return point");
                return;
            }
            RewatchReturnPoint.RestoreOutcome outcome = RewatchReturnPoint.Restore(
                RewatchReturnPoint.SaveDirFor(saveFolder), pointDir, "Return restore");
            hasLastReturn = true;
            lastRestored = outcome.Restored;
            lastDeleted = outcome.Deleted;
            lastVerified = outcome.Verified && outcome.Ok;
            if (!outcome.Ok)
                ParsekLog.ScreenMessage("Rewatch: the save could not be fully put back; it will be retried at the next start", 8f);
        }

        /// <summary>
        /// 6.3: the main-menu transition's resets (a cold load reads everything from the
        /// restored files) with cold reason <c>rewatch-return</c>, then the Space Center load
        /// through the scene-exit interceptor's bypass token, so the flight-exit merge handling
        /// does not run on the rewatch flight.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ArmColdReturnAndLoad()
        {
            ParsekScenario.ArmColdReturnForRewatch();
            ParsekFlight.LoadSpaceCenterPastTheSceneExitInterceptor("rewatch-return");
        }

        /// <summary>
        /// The seam's test-only quit without leaving (lane shapes of step 3): the process ends
        /// with the marker in place, for the next start's recovery.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void AbandonAndQuit()
        {
            ParsekLog.Warn(Tag, "abandon: quitting mid-rewatch without leaving state=" + state + " (test-only)");
            UnityEngine.Application.Quit();
        }

        // ------------------------------------------------------------------ helpers

        private static void SetState(RewatchState to, string why)
        {
            RewatchState from = state;
            if (from == to)
                return;
            if (!RewatchDecisions.IsLegalTransition(from, to))
                ParsekLog.Warn(Tag, "state " + from + " -> " + to + " is not a designed move (" + (why ?? "") + ")");
            state = to;
            stateEnteredReal = RealNow();
            ParsekLog.Info(Tag, "State " + from + " -> " + to + " (" + (why ?? "") + ")");
        }

        private static void ClearVisit()
        {
            missionTreeId = null;
            rootRecordingId = null;
            pointDir = null;
            saveFolder = null;
            dronePid = 0;
            droneGuid = Guid.Empty;
            rootStartUT = double.NaN;
            countdownUT = double.NaN;
            rewindSceneLoaded = false;
            rewindSceneIsSpaceCenter = false;
            framesInScene = 0;
            otherSceneLoadedWhileEntering = false;
        }

        /// <summary>A Cold load with no visit running: nothing of a previous visit stays.</summary>
        private static void ResetForColdLoad()
        {
            pendingStartTreeId = null;
            pendingLeave = false;
            pendingLeaveReason = RewatchLeaveReason.Aborted;
            stateEnteredReal = 0f;
            state = RewatchState.Idle;
            ClearVisit();
            diskCheckedFolder = null;
            diskCheckedReal = -1000f;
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
            return Planetarium.GetUniversalTime();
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
            ResetForColdLoad();
            hasLastReturn = false;
            lastRestored = 0;
            lastDeleted = 0;
            lastVerified = false;
            lastReturnColdLoaded = false;
            lastLeaveReason = RewatchLeaveReason.Aborted;
            stateEnteredReal = 0f;
            diskFreeBytes = -1;
            diskFolderBytes = 0;
            RealtimeForTesting = null;
        }

        /// <summary>Test seam: put the session in a state without running its side effects.</summary>
        internal static void SetStateForTesting(RewatchState s, string treeId, string rootId)
        {
            state = s;
            missionTreeId = treeId;
            rootRecordingId = rootId;
        }
    }
}
