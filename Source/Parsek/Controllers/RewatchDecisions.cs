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
    }

    /// <summary>The live facts the entry gate reads (design 5.1). Plain values so the gate is pure.</summary>
    internal struct RewatchEntryInputs
    {
        internal bool SceneIsSpaceCenter;
        internal bool SessionActive;
        internal bool HasRoot;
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

    /// <summary>What the Entering watchdog does (design 4).</summary>
    internal enum RewatchEnteringCheck
    {
        Wait,
        AbortTimeout,
        AbortScene,
    }

    /// <summary>What the Rewinding wait does at the rewound Space Center (design 5.3).</summary>
    internal enum RewatchRewindStep
    {
        Wait,
        Enter,
        AbortScene,
        AbortTimeout,
    }

    /// <summary>
    /// The pure Mission Rewatch decisions (design 4, 5.1, 5.3, 5.4, 6.1). No Unity or KSP calls;
    /// <see cref="RewatchSession"/> and the seam feed them plain values.
    /// </summary>
    internal static class RewatchDecisions
    {
        internal const string Tag = "Rewatch";

        /// <summary>
        /// The countdown (owner ruling 2026-12-01 10:29Z): the flight starts this many seconds
        /// before the root recording's start, with its ghost drawn standing at its first point.
        /// </summary>
        internal const double CountdownSeconds = 10.0;
        internal const double EnteringTimeoutSeconds = 60.0;
        internal const double RewindTimeoutSeconds = 120.0;
        /// <summary>Frames the rewound Space Center runs before the flight start is requested.</summary>
        internal const int RewoundSceneSettleFrames = 10;
        internal const long DiskHeadroomBytes = 200L * 1024L * 1024L;

        internal const string TokenWrongScene = "wrong-scene";
        internal const string TokenSessionActive = "rewatch-active";
        internal const string TokenNoRoot = "no-root";
        internal const string TokenNoLaunchSave = "no-launch-save";
        internal const string TokenReFly = "refly-active";
        internal const string TokenMergeUnfinished = "merge-unfinished";
        internal const string TokenPendingTree = "pending-tree";
        internal const string TokenPreviousPending = "previous-rewatch-pending";
        internal const string TokenDiskSpace = "disk-space";

        internal const string HoverWrongScene = "Rewatch works from the Space Center";
        internal const string HoverSessionActive = "A rewatch is already running";
        internal const string HoverNoRoot = "Nothing of this mission was recorded";
        internal const string HoverReFly = "Finish the Re-Fly first";
        internal const string HoverMergeUnfinished = "A merge is still being finished";
        internal const string HoverPendingTree = "Merge or discard your last flight first";
        internal const string HoverPreviousPending = "A previous rewatch is still being undone";
        internal const string HoverDiskSpace = "Not enough free disk space to rewatch";
        internal const string HoverNoLaunchSaveFallback = "This mission has no launch save";

        /// <summary>
        /// The entry gate (5.1), in order: scene, a running session, the mission root, the
        /// Re-Fly marker, an unfinished merge journal, a pending tree, Rewind-to-Launch's own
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
                    return to == RewatchState.Returning || to == RewatchState.Idle;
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
        /// Space Center, or the timeout, aborts.
        /// </summary>
        internal static RewatchRewindStep DecideRewind(bool sceneLoaded, bool sceneIsSpaceCenter, bool rewinding,
            bool utAdjustmentPending, bool resourceAdjustmentInProgress, int framesInScene,
            double elapsedRealSeconds)
        {
            if (sceneLoaded && !sceneIsSpaceCenter)
                return RewatchRewindStep.AbortScene;
            if (elapsedRealSeconds >= RewindTimeoutSeconds)
                return RewatchRewindStep.AbortTimeout;
            if (!sceneLoaded || rewinding || utAdjustmentPending || resourceAdjustmentInProgress)
                return RewatchRewindStep.Wait;
            return framesInScene >= RewoundSceneSettleFrames ? RewatchRewindStep.Enter : RewatchRewindStep.Wait;
        }

        /// <summary>
        /// The Entering watchdog (4): a scene other than FLIGHT loaded after the flight start was
        /// requested, or the drone was not adopted within <see cref="EnteringTimeoutSeconds"/>
        /// of real time.
        /// </summary>
        internal static RewatchEnteringCheck DecideEntering(bool otherSceneLoaded, double elapsedRealSeconds)
        {
            if (otherSceneLoaded)
                return RewatchEnteringCheck.AbortScene;
            if (elapsedRealSeconds >= EnteringTimeoutSeconds)
                return RewatchEnteringCheck.AbortTimeout;
            return RewatchEnteringCheck.Wait;
        }

        /// <summary>
        /// The flight start's OnLoad re-sets the drone identity (5.3): only while Entering, only
        /// in FLIGHT, and only with a drone built.
        /// </summary>
        internal static bool ShouldReapplyDroneIdentity(RewatchState state, bool sceneIsFlight, uint dronePid)
        {
            return state == RewatchState.Entering && sceneIsFlight && dronePid != 0;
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
        /// the followed vessel's flight ending (the mission's end, until step 3's 10 s hold), and
        /// every other end an abort.
        /// </summary>
        internal static RewatchLeaveReason LeaveReasonForFarWatchEnd(FarWatchEndReason reason)
        {
            switch (reason)
            {
                case FarWatchEndReason.PlayerStop: return RewatchLeaveReason.PlayerStop;
                case FarWatchEndReason.SeamStop: return RewatchLeaveReason.Seam;
                case FarWatchEndReason.WatchExit:
                case FarWatchEndReason.GhostGone:
                    return RewatchLeaveReason.MissionEnded;
                default: return RewatchLeaveReason.Aborted;
            }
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
