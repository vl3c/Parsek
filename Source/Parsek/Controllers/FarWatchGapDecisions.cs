using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>Where the drone's attitude comes from this tick (design-far-watch.md 6.3 step 5).</summary>
    internal enum FarWatchDroneAttitudeSource
    {
        /// <summary>No ghost attitude was ever read: the drone keeps its build attitude.</summary>
        None,
        /// <summary>The watched copy is drawn: its root attitude is written to the drone.</summary>
        Ghost,
        /// <summary>The ghost is not drawn this tick: the last written attitude stays.</summary>
        Held,
    }

    /// <summary>What the far follow reads as its target this tick (item 30, item 31).</summary>
    internal enum FarWatchFollowSource
    {
        /// <summary>The recording trajectory at the watch clock (the newest copy, or a plain ghost).</summary>
        Trajectory,
        /// <summary>An older loop copy the watch camera follows: its drawn position.</summary>
        DrawnCopy,
        /// <summary>A hold between copies, or an older copy not drawn: no write, the drone coasts.</summary>
        HoldLast,
    }

    /// <summary>The far watch's answer when a mission's next copy is not drawn after the end hold (item 31).</summary>
    internal enum FarWatchMissionCopyStep
    {
        NotFarWatch,
        NoCopyFlying,
        HandBackNear,
        FollowFar,
    }

    /// <summary>One tick of the ended-vessel view (item 17).</summary>
    internal enum FarWatchEndedViewStep
    {
        /// <summary>The spawned vessel is not known or not loaded yet.</summary>
        Wait,
        /// <summary>The spawned vessel is loaded: the camera targets it and the drone moves beside it.</summary>
        Adopt,
        /// <summary>The camera is on the vessel; nothing to do.</summary>
        Hold,
        /// <summary>No vessel came in time: the watch hands back.</summary>
        Timeout,
        /// <summary>The vessel the camera was on is gone or unloaded: the watch hands back.</summary>
        Gone,
    }

    /// <summary>
    /// Pure decisions of the far-watch rules built after step 4: the ended-ghost camera (item 17),
    /// the loop copies (items 30 and 31), the camera at the lost ship's place (7.6), the drone's
    /// attitude (6.3 step 5) and the stock panels (12.1).
    /// </summary>
    internal static class FarWatchGapDecisions
    {
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>The overlap cycle value watch mode uses for a hold between copies.</summary>
        internal const int HoldCycle = -2;

        /// <summary>Physics ticks the ended-vessel view waits for the spawned vessel (about 10 s at 1x).</summary>
        internal const int EndedViewMaxWaitTicks = 500;

        internal static FarWatchDroneAttitudeSource ChooseDroneAttitudeSource(bool ghostDrawn, bool attitudeWrittenBefore)
        {
            if (ghostDrawn)
                return FarWatchDroneAttitudeSource.Ghost;
            return attitudeWrittenBefore ? FarWatchDroneAttitudeSource.Held : FarWatchDroneAttitudeSource.None;
        }

        /// <summary>
        /// The follow target for a watch on cycle <paramref name="watchedCycle"/> of a recording
        /// whose engine slot draws cycle <paramref name="slotCycle"/>: the trajectory at the watch
        /// clock is the slot's copy, so an older copy is followed where it is drawn, and a hold
        /// writes nothing (the drone coasts, as over a trajectory gap).
        /// </summary>
        internal static FarWatchFollowSource ChooseFollowSource(long watchedCycle, long slotCycle, bool olderCopyDrawn,
            bool copyHasOwnClock)
        {
            if (watchedCycle == HoldCycle)
                return FarWatchFollowSource.HoldLast;
            if (watchedCycle < 0 || slotCycle < 0 || watchedCycle == slotCycle)
                return FarWatchFollowSource.Trajectory;
            // A per-recording overlap loop resolves each copy on its own cycle clock (the watch
            // clock is read with the watched copy's state); a mission loop-unit member's clock
            // pins the newest copy, so an older one is read where it is drawn.
            if (copyHasOwnClock)
                return FarWatchFollowSource.Trajectory;
            return olderCopyDrawn ? FarWatchFollowSource.DrawnCopy : FarWatchFollowSource.HoldLast;
        }

        /// <summary>
        /// After the end hold of a mission loop whose next copy is not drawn (the through-line
        /// root not spawned near the camera), in a far watch (ruling 2026-11-28 14:39Z): a copy
        /// flying within 250 km of the ship on its body hands back to the near watch on it, a
        /// farther one is followed by the far watch, and with no copy flying the watch hands
        /// back as the near watch does when no copy appears (its 3-frame no-target exit).
        /// </summary>
        internal static FarWatchMissionCopyStep DecideMissionCopyAfterHold(bool farWatchFollowing, bool copyFlying,
            bool positionResolved, bool onShipBody, double distanceToShip)
        {
            if (!farWatchFollowing)
                return FarWatchMissionCopyStep.NotFarWatch;
            if (!copyFlying || !positionResolved || double.IsNaN(distanceToShip) || double.IsInfinity(distanceToShip))
                return FarWatchMissionCopyStep.NoCopyFlying;
            if (FarWatchDecisions.ShouldHandBackForDistance(FarWatchState.Following, onShipBody, distanceToShip))
                return FarWatchMissionCopyStep.HandBackNear;
            return FarWatchMissionCopyStep.FollowFar;
        }

        /// <summary>Whether a member's loop UT lies inside its own window (its copy is flying).</summary>
        internal static bool IsCopyFlying(double loopUT, double startUT, double endUT)
        {
            return !double.IsNaN(loopUT) && endUT > startUT && loopUT >= startUT && loopUT <= endUT;
        }

        /// <summary>A drawn-copy sample is taken at most once per rendered frame.</summary>
        internal static bool TakeDrawnSample(int lastSampleFrame, int frame)
        {
            return frame != lastSampleFrame;
        }

        /// <summary>
        /// The cycle the follow is on, for the re-key test: the watched overlap cycle when one is
        /// set, else the slot's cycle (-1 for a ghost that does not loop).
        /// </summary>
        internal static long EffectiveFollowCycle(long watchedCycle, long slotCycle)
        {
            if (watchedCycle >= 0 || watchedCycle == HoldCycle)
                return watchedCycle;
            return slotCycle;
        }

        /// <summary>
        /// Whether the follow moved to another copy of the same recording this tick (a hold ended,
        /// a W to a newer copy): the finite-difference sample must restart, or the next velocity
        /// spans the jump (item 31). A hold start or end alone is not a copy change.
        /// </summary>
        internal static bool FollowCycleChanged(long previousCycle, long currentCycle)
        {
            if (previousCycle == long.MinValue || currentCycle == HoldCycle || previousCycle == HoldCycle)
                return false;
            return previousCycle != currentCycle;
        }

        /// <summary>
        /// W during a far watch on a self-overlapping mission (item 30, owner ruling 2026-11-28):
        /// a copy of the same mission newer than the watched one is next, at any distance. The
        /// far follow then hands back to the near watch when that copy is within 250 km of the ship.
        /// </summary>
        internal static bool IsNewerMissionCopyForW(bool farWatchFollowing, bool newestResolved,
            long newestCycle, long watchedCycle)
        {
            return farWatchFollowing && newestResolved && watchedCycle >= 0 && newestCycle > watchedCycle;
        }

        /// <summary>
        /// The watch exit that comes with the watched ghost's end spawn keeps the far watch and
        /// its camera (item 17, ruled "ended ghost keeps camera"): only for the ghost the drone
        /// follows, armed by the policy for that recording.
        /// </summary>
        internal static bool ShouldKeepCameraForEndedGhost(FarWatchState state, bool followingGhost,
            string armedRecordingId, string followedRecordingId)
        {
            return state == FarWatchState.Following && followingGhost
                && !string.IsNullOrEmpty(armedRecordingId) && armedRecordingId == followedRecordingId;
        }

        internal static FarWatchEndedViewStep DecideEndedViewStep(uint vesselPid, bool found, bool loaded,
            bool targeted, int waitTicks, int maxWaitTicks)
        {
            if (targeted)
                return found && loaded ? FarWatchEndedViewStep.Hold : FarWatchEndedViewStep.Gone;
            if (vesselPid != 0 && found && loaded)
                return FarWatchEndedViewStep.Adopt;
            return waitTicks >= maxWaitTicks ? FarWatchEndedViewStep.Timeout : FarWatchEndedViewStep.Wait;
        }

        /// <summary>
        /// The ship was lost with the drone still active (7.6, ruling V2): the camera moves to
        /// the ship's last place once, while the watch waits in Aborted for stock's screen.
        /// </summary>
        internal static bool ShouldPlaceCameraAtShipLastPlace(FarWatchState state, bool pending,
            bool droneActive, bool haveLastPlace)
        {
            return pending && state == FarWatchState.Aborted && droneActive && haveLastPlace;
        }

        /// <summary>
        /// The ids of alarms bound to the drone (12.1): stock's alarm types store the vessel's
        /// persistentId, and the drone dies with the watch, so each is deleted at teardown.
        /// </summary>
        internal static List<uint> SelectDroneAlarmIds(IList<KeyValuePair<uint, uint>> alarmIdToVesselPid, uint dronePid)
        {
            var ids = new List<uint>();
            if (alarmIdToVesselPid == null || dronePid == 0)
                return ids;
            for (int i = 0; i < alarmIdToVesselPid.Count; i++)
                if (alarmIdToVesselPid[i].Value == dronePid)
                    ids.Add(alarmIdToVesselPid[i].Key);
            return ids;
        }

        /// <summary>
        /// Whether teardown shows the staging stack again: only when the far watch hid it, and
        /// only when it was shown before (a stack stock or the player had hidden stays hidden).
        /// </summary>
        internal static bool ShouldRestoreStageStack(bool hiddenByFarWatch, bool visibleBefore)
        {
            return hiddenByFarWatch && visibleBefore;
        }

        internal static string FormatAttitudeSourceLine(FarWatchDroneAttitudeSource from, FarWatchDroneAttitudeSource to,
            int recordingIndex, long cycle)
        {
            return string.Format(ic, "drone attitude source {0} -> {1} rec=#{2} cycle={3}",
                from, to, recordingIndex, cycle);
        }

        internal static string FormatFollowSourceLine(FarWatchFollowSource from, FarWatchFollowSource to,
            int recordingIndex, long watchedCycle, long slotCycle)
        {
            return string.Format(ic, "follow source {0} -> {1} rec=#{2} watchedCycle={3} slotCycle={4}",
                from, to, recordingIndex, watchedCycle, slotCycle);
        }
    }
}
