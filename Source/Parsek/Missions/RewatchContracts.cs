using System;

namespace Parsek
{
    /// <summary>Why a rewatch is left (design 6.1).</summary>
    internal enum RewatchLeaveReason
    {
        PlayerStop,
        MissionButton,
        PauseMenuExit,
        MissionEnded,
        Quit,
        Aborted,
        Seam,
        /// <summary>A scene load other than the rewatch's own was asked for in the visit: it becomes the leave.</summary>
        SceneChange,
    }

    /// <summary>What the Watching box does in a rewatch (design 2, step 3).</summary>
    internal enum RewatchOverlayMode
    {
        /// <summary>No rewatch: the ordinary Watching box.</summary>
        None,
        /// <summary>A rewatch with nothing to show now (the entry, the countdown, a leave under way).</summary>
        Hidden,
        /// <summary>"Rewatching: mission, vessel, T+time".</summary>
        Show,
    }

    /// <summary>The rewatch overlay's live facts, read by the Watching box each draw.</summary>
    internal struct RewatchOverlayFacts
    {
        internal RewatchOverlayMode Mode;
        internal string MissionName;
        /// <summary>Game seconds since the root's launch (negative during the pad countdown).</summary>
        internal double ElapsedSeconds;
        /// <summary>The hint line under the title (the session's end-approach hint), or null for the default hint.</summary>
        internal string HintText;
    }

    /// <summary>The entry gate's answer: a machine token and the hover text, both null when allowed.</summary>
    internal struct RewatchEntryVerdict
    {
        internal string Token;
        internal string Hover;
        internal bool Allowed => Token == null;

        internal static RewatchEntryVerdict Refuse(string token, string hover)
        {
            return new RewatchEntryVerdict { Token = token, Hover = hover };
        }
    }

    /// <summary>
    /// The Mission Rewatch entry points the far watch and the Missions window call
    /// (docs/dev/design-mission-rewatch.md 5.1, 5.4, 6.1), installed by
    /// the rewatch session's static initialiser. They go through here, not to the
    /// session, so the session (which calls the stores, the rewind launcher and the flight back)
    /// closes no reference cycle with those two (the semantic residue ratchet,
    /// scripts/arch/test_semantic.py). Each one is a no-op until the session type is first used
    /// (ParsekScenario.Update touches it every frame).
    /// </summary>
    internal static class RewatchHooks
    {
        /// <summary>
        /// End the visit (the far watch's end): the mission's end and a player's exit start
        /// the Ending countdown, any other reason leaves; the leave and its restore
        /// run only from the session's own Update, never inside the caller.
        /// </summary>
        internal static Action<RewatchLeaveReason> Leave;
        /// <summary>The same end request from a GUI draw (the W* button).</summary>
        internal static Action<RewatchLeaveReason> RequestLeave;
        /// <summary>Start a rewatch of a mission's tree from the next Update (from a GUI draw).</summary>
        internal static Action<string> RequestStart;
        /// <summary>The entry gate for a mission's tree, read live.</summary>
        internal static Func<string, RewatchEntryVerdict> EvaluateEntry;
        /// <summary>The visit is in its flight and rewatches this tree.</summary>
        internal static Func<string, bool> IsWatchingMission;
        /// <summary>
        /// The scene-load gate (the HighLogic.LoadScene prefix), by destination scene name: false
        /// refuses the load (a load in the visit becomes the leave instead).
        /// </summary>
        internal static Func<string, bool> AllowSceneLoad;
        /// <summary>A rewatch owns the game (any state but Idle): Parsek's own time and scene actions are greyed.</summary>
        internal static Func<bool> IsRunning;
        /// <summary>A later start may still put this save folder back (design 6.4). Reads the disk.</summary>
        internal static Func<string, bool> ReturnPointPending;
        /// <summary>The save could not be put back: the main menu is the way out (the pause menu's Main Menu and Quit stay open).</summary>
        internal static Func<bool> MainMenuExitOpen;
        /// <summary>The rewatch flight is ending: no real vessel may be spawned into it.</summary>
        internal static Func<bool> BlocksRealSpawns;
        /// <summary>
        /// The visit is in its flight: no real vessel can be touched (no part menu, no crew hatch;
        /// design 15). Read by the interaction patches, which reach the session only through here.
        /// </summary>
        internal static Func<bool> BlocksVesselInteraction;

        /// <summary>Whether the main menu may load a save folder: false while a crashed rewatch's put-back is unfinished (6.4).</summary>
        internal static Func<string, bool> AllowMenuLoad;
        /// <summary>
        /// The visit's start (UTC ticks) while a save written now is the visit's rewound world, else 0:
        /// the value of <see cref="RewatchVisitStamp"/>.
        /// </summary>
        internal static Func<long> VisitStampTicks;
        /// <summary>
        /// The save folder is put back while the rewound game is still in memory (Returning): no
        /// save may be written until the return's load has read the folder (6.3).
        /// </summary>
        internal static Func<bool> RefusesSaves;

        /// <summary>
        /// The rewatched mission's tree id while the visit is in its flight (Entering, Watching,
        /// Ending), else null: the mission-only rule (design 2) reads it at every watch, map
        /// focus and switch entry.
        /// </summary>
        internal static Func<string> VisitMissionTreeId;
        /// <summary>
        /// A ghost map vessel's committed recording index by its persistent id:
        /// <see cref="NotAGhostMapVessel"/> for a vessel that is no ghost, -1 for a ghost with no
        /// recording (the map rule reads it; the patches reach the ghost registry only through here).
        /// </summary>
        internal static Func<uint, int> GhostRecordingIndexForPid;
        /// <summary>The tree id of the committed recording at an index, or null.</summary>
        internal static Func<int, string> RecordingTreeIdAt;
        /// <summary>The name of the body the watched ghost (and the drone) is in, or null.</summary>
        internal static Func<string> WatchedBodyName;
        /// <summary>The visit is in its flight (Entering, Watching, Ending): the pause menu's exits leave the rewatch.</summary>
        internal static Func<bool> IsInVisitFlight;
        /// <summary>
        /// A pause-menu exit in the visit (design 6.1), the player's only way out: an end request with the
        /// destination after the restore (the main menu for Main Menu / Quit, else the Space Center).
        /// </summary>
        internal static Action<bool> RequestPauseMenuExit;
        /// <summary>The game is closing (Unity's OnApplicationQuit): a running rewatch puts the save back first.</summary>
        internal static Action ApplicationQuit;
        /// <summary>What the Watching box shows in a rewatch (design 2, step 3).</summary>
        internal static Func<RewatchOverlayFacts> OverlayFacts;

        /// <summary>The jump's live facts for a Profile window on this tree (design 13).</summary>
        internal static Func<string, RewatchJumpFacts> JumpFacts;
        /// <summary>
        /// A jump press (the Profile row's `&gt;`, the seam): queued for the session's next Update,
        /// never run inside the GUI draw. Answers null when queued, else the refusal token.
        /// </summary>
        internal static Func<RewatchJumpRequest, string> RequestJump;
        /// <summary>Stop a running jump (the target row's `x`), from the next Update.</summary>
        internal static Action<string> RequestCancelJump;

        /// <summary>
        /// The end of the original pass of the mission line holding a recording, NaN when unknown
        /// (design 14: `[` `]` skip a loop repeat after it).
        /// </summary>
        internal static Func<string, double> MemberLineEndUT;

        /// <summary>The recording whose ship the camera is leaving for the next one: its real spawn waits (design 14.1 rule 3).</summary>
        internal static Func<string, bool> HoldsRealSpawnOf;

        /// <summary>
        /// A recording a Profile jump's follow is about to watch (design 13.9): built at any warp
        /// like the watched successor.
        /// </summary>
        internal static Func<string, bool> JumpFollowWarpExempt;

        /// <summary>
        /// A Profile jump's follow moves the watch (design 13.9), so the watch's own
        /// control-split follow stands down.
        /// </summary>
        internal static Func<bool> JumpFollowActive;

        /// <summary>The answer of <see cref="GhostRecordingIndexForPid"/> for a vessel that is no ghost.</summary>
        internal const int NotAGhostMapVessel = -2;

        internal static int CallGhostRecordingIndexForPid(uint pid)
        {
            return GhostRecordingIndexForPid != null ? GhostRecordingIndexForPid(pid) : NotAGhostMapVessel;
        }

        internal static string CallRecordingTreeIdAt(int index)
        {
            return RecordingTreeIdAt != null ? RecordingTreeIdAt(index) : null;
        }

        internal static string CallWatchedBodyName()
        {
            return WatchedBodyName != null ? WatchedBodyName() : null;
        }

        /// <summary>The visit's mission tree id, or null outside the visit's flight (and until the session installs it).</summary>
        internal static string CallVisitMissionTreeId()
        {
            return VisitMissionTreeId != null ? VisitMissionTreeId() : null;
        }

        /// <summary>The hover of a Parsek action greyed while a rewatch runs (design 2).</summary>
        internal const string NotWhileRewatchingText = CameraDroneIdentity.NotWhileRewatchingText;

        /// <summary>
        /// The session installs its entry points (its static initialiser, once), the
        /// mission-only rule's reads included (step 2).
        /// </summary>
        internal static void Install(Action<RewatchLeaveReason> leave, Action<RewatchLeaveReason> requestLeave,
            Action<string> requestStart, Func<string, RewatchEntryVerdict> evaluateEntry,
            Func<string, bool> isWatchingMission, Func<string, bool> allowSceneLoad, Func<bool> isRunning,
            Func<bool> mainMenuExitOpen, Func<bool> blocksRealSpawns, Func<string> visitMissionTreeId,
            Func<uint, int> ghostRecordingIndexForPid, Func<int, string> recordingTreeIdAt, Func<string> watchedBodyName)
        {
            VisitMissionTreeId = visitMissionTreeId;
            GhostRecordingIndexForPid = ghostRecordingIndexForPid;
            RecordingTreeIdAt = recordingTreeIdAt;
            WatchedBodyName = watchedBodyName;
            Leave = leave;
            RequestLeave = requestLeave;
            RequestStart = requestStart;
            EvaluateEntry = evaluateEntry;
            IsWatchingMission = isWatchingMission;
            AllowSceneLoad = allowSceneLoad;
            IsRunning = isRunning;
            MainMenuExitOpen = mainMenuExitOpen;
            BlocksRealSpawns = blocksRealSpawns;
        }

        /// <summary>The session installs its step-3 entry points (the pause menu, the quit, the overlay).</summary>
        internal static void InstallFinish(Func<bool> isInVisitFlight, Action<bool> requestPauseMenuExit,
            Action applicationQuit, Func<RewatchOverlayFacts> overlayFacts)
        {
            IsInVisitFlight = isInVisitFlight;
            RequestPauseMenuExit = requestPauseMenuExit;
            ApplicationQuit = applicationQuit;
            OverlayFacts = overlayFacts;
        }

        /// <summary>The session installs the real-vessel interaction lock (design 15).</summary>
        internal static void InstallInteraction(Func<bool> blocksVesselInteraction)
        {
            BlocksVesselInteraction = blocksVesselInteraction;
        }

        /// <summary>The session installs the gate that keeps a save closed until it is put back, and the stamp that says whose a save is (6.4).</summary>
        internal static void InstallPutBackGate(Func<string, bool> allowMenuLoad, Func<long> visitStampTicks,
            Func<bool> refusesSaves)
        {
            AllowMenuLoad = allowMenuLoad;
            VisitStampTicks = visitStampTicks;
            RefusesSaves = refusesSaves;
        }

        /// <summary>The session installs the jump's entry points (design 13).</summary>
        internal static void InstallJump(Func<string, RewatchJumpFacts> jumpFacts,
            Func<RewatchJumpRequest, string> requestJump, Action<string> requestCancelJump)
        {
            JumpFacts = jumpFacts;
            RequestJump = requestJump;
            RequestCancelJump = requestCancelJump;
        }

        /// <summary>The next-ship reads (design 14), installed by the session.</summary>
        internal static void InstallNextShip(Func<string, double> memberLineEndUT, Func<string, bool> holdsRealSpawnOf)
        {
            MemberLineEndUT = memberLineEndUT;
            HoldsRealSpawnOf = holdsRealSpawnOf;
        }

        /// <summary>The leftover return point's read (design 5.2), installed by the session.</summary>
        internal static void InstallReturnPoint(Func<string, bool> returnPointPending)
        {
            ReturnPointPending = returnPointPending;
        }

        /// <summary>False (no return point) until the session installs the read.</summary>
        internal static bool CallReturnPointPending(string saveFolder)
        {
            return ReturnPointPending != null && ReturnPointPending(saveFolder);
        }

        /// <summary>The jump follow's read (design 13.9), installed by the session.</summary>
        internal static void InstallJumpFollow(Func<string, bool> jumpFollowWarpExempt, Func<bool> jumpFollowActive)
        {
            JumpFollowWarpExempt = jumpFollowWarpExempt;
            JumpFollowActive = jumpFollowActive;
        }

        /// <summary>False (nothing exempt) until the session installs the read.</summary>
        internal static bool CallIsJumpFollowWarpExempt(string recordingId)
        {
            return JumpFollowWarpExempt != null && JumpFollowWarpExempt(recordingId);
        }

        /// <summary>False (no follow) until the session installs the read.</summary>
        internal static bool CallIsJumpFollowActive()
        {
            return JumpFollowActive != null && JumpFollowActive();
        }

        /// <summary>A member line's original-pass end; NaN (no loop term) until the session installs it.</summary>
        internal static double CallMemberLineEndUT(string recordingId)
        {
            return MemberLineEndUT != null ? MemberLineEndUT(recordingId) : double.NaN;
        }

        internal static bool CallHoldsRealSpawnOf(string recordingId)
        {
            return HoldsRealSpawnOf != null && HoldsRealSpawnOf(recordingId);
        }

        /// <summary>The jump facts for a tree; not in the visit until the session installs them.</summary>
        internal static RewatchJumpFacts CallJumpFacts(string treeId)
        {
            return JumpFacts != null ? JumpFacts(treeId) : default(RewatchJumpFacts);
        }

        /// <summary>A jump press; "not-ready" until the session installs the entry point.</summary>
        internal static string CallRequestJump(RewatchJumpRequest request)
        {
            return RequestJump != null ? RequestJump(request) : "not-ready";
        }

        internal static void CallRequestCancelJump(string why)
        {
            RequestCancelJump?.Invoke(why);
        }

        internal static bool CallIsInVisitFlight()
        {
            return IsInVisitFlight != null && IsInVisitFlight();
        }

        internal static void CallRequestPauseMenuExit(bool toMainMenu)
        {
            RequestPauseMenuExit?.Invoke(toMainMenu);
        }

        internal static void CallApplicationQuit()
        {
            ApplicationQuit?.Invoke();
        }

        /// <summary>The overlay facts, or <see cref="RewatchOverlayMode.None"/> until the session installs them.</summary>
        internal static RewatchOverlayFacts CallOverlayFacts()
        {
            return OverlayFacts != null ? OverlayFacts() : default(RewatchOverlayFacts);
        }

        internal static void CallLeave(RewatchLeaveReason reason)
        {
            Leave?.Invoke(reason);
        }

        internal static void CallRequestStart(string treeId)
        {
            RequestStart?.Invoke(treeId);
        }

        internal static RewatchEntryVerdict CallEvaluateEntry(string treeId)
        {
            return EvaluateEntry != null
                ? EvaluateEntry(treeId)
                : RewatchEntryVerdict.Refuse("not-ready", "Rewatch is not ready yet");
        }

        internal static bool CallIsWatchingMission(string treeId)
        {
            return IsWatchingMission != null && IsWatchingMission(treeId);
        }

        /// <summary>True (let the load through) until the session installs its gate.</summary>
        internal static bool CallAllowSceneLoad(string destination)
        {
            return AllowSceneLoad == null || AllowSceneLoad(destination);
        }

        /// <summary>True (let the load through) until the session installs its gate.</summary>
        internal static bool CallAllowMenuLoad(string saveFolder)
        {
            return AllowMenuLoad == null || AllowMenuLoad(saveFolder);
        }

        /// <summary>0 (no visit) until the session installs the read.</summary>
        internal static long CallVisitStampTicks()
        {
            return VisitStampTicks != null ? VisitStampTicks() : 0L;
        }

        internal static bool CallRefusesSaves()
        {
            return RefusesSaves != null && RefusesSaves();
        }

        internal static bool CallIsRunning()
        {
            return IsRunning != null && IsRunning();
        }

        internal static bool CallMainMenuExitOpen()
        {
            return MainMenuExitOpen != null && MainMenuExitOpen();
        }

        internal static bool CallBlocksRealSpawns()
        {
            return BlocksRealSpawns != null && BlocksRealSpawns();
        }

        /// <summary>False (nothing blocked) until the session installs the lock.</summary>
        internal static bool CallBlocksVesselInteraction()
        {
            return BlocksVesselInteraction != null && BlocksVesselInteraction();
        }
    }
}
