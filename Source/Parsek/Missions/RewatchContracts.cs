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
        /// End the visit (the far watch's end, [ or ]): the mission's end and the player's
        /// keys start the Ending countdown, any other reason leaves; the leave and its restore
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
        /// <summary>The save could not be put back: the main menu is the way out (the pause menu's Main Menu and Quit stay open).</summary>
        internal static Func<bool> MainMenuExitOpen;
        /// <summary>The rewatch flight is ending: no real vessel may be spawned into it.</summary>
        internal static Func<bool> BlocksRealSpawns;

        /// <summary>The visit is in its flight (Entering, Watching, Ending): the pause menu's exits leave the rewatch.</summary>
        internal static Func<bool> IsInVisitFlight;
        /// <summary>
        /// A pause-menu exit in the visit (design 6.1): the same end request as [ or ], with the
        /// destination after the restore (the main menu for Main Menu / Quit, else the Space Center).
        /// </summary>
        internal static Action<bool> RequestPauseMenuExit;
        /// <summary>The game is closing (Unity's OnApplicationQuit): a running rewatch puts the save back first.</summary>
        internal static Action ApplicationQuit;
        /// <summary>What the Watching box shows in a rewatch (design 2, step 3).</summary>
        internal static Func<RewatchOverlayFacts> OverlayFacts;

        /// <summary>The hover of a Parsek action greyed while a rewatch runs (design 2).</summary>
        internal const string NotWhileRewatchingText = "Not available while rewatching";

        /// <summary>The session installs its entry points (its static initialiser, once).</summary>
        internal static void Install(Action<RewatchLeaveReason> leave, Action<RewatchLeaveReason> requestLeave,
            Action<string> requestStart, Func<string, RewatchEntryVerdict> evaluateEntry,
            Func<string, bool> isWatchingMission, Func<string, bool> allowSceneLoad, Func<bool> isRunning,
            Func<bool> mainMenuExitOpen, Func<bool> blocksRealSpawns)
        {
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

        internal static void CallRequestLeave(RewatchLeaveReason reason)
        {
            RequestLeave?.Invoke(reason);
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
    }
}
