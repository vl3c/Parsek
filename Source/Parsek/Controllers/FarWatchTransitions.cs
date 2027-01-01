using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>The far-watch states of design-far-watch.md 4.1.</summary>
    internal enum FarWatchState
    {
        Idle,
        Spawning,
        HandoverOut,
        Following,
        HandoverBack,
        Teardown,
        Aborted,
    }

    /// <summary>The events that move the far-watch state machine (design 4.2).</summary>
    internal enum FarWatchTrigger
    {
        StartAdmitted,
        DroneLoaded,
        SpawnFailed,
        SwitchedToDrone,
        SwitchOutFailed,
        EndRequested,
        DroneLost,
        ShipLost,
        HandbackSwitched,
        ShipNeverLoaded,
        /// <summary>The hand-back switch to the ship failed after its one retry, or the camera is lost (7.6).</summary>
        HandbackSwitchFailed,
        TeardownComplete,
        AbortToTeardown,
        AbortResolved,
        SceneExit,
        /// <summary>
        /// Mission Rewatch (design-mission-rewatch.md 5.4): the rewatch flight's drone, loaded
        /// as the active vessel by the flight start, is adopted with no ship: Idle -> Following.
        /// </summary>
        RewatchAdopt,
    }

    /// <summary>
    /// Why a far watch ended (design 7.5: one closed enum, logged on every transition).
    /// </summary>
    internal enum FarWatchEndReason
    {
        None,
        SeamStop,
        WatchExit,
        SceneExit,
        DroneLost,
        ShipLost,
        SpawnTimeout,
        BuildFailed,
        SwitchFailed,
        ShipNeverLoaded,
        InvalidState,
        RecorderNotBackgrounded,
        GhostGone,
        CameraLost,
        ControllerDestroyed,
        TestRunnerReset,
        /// <summary>[ or ], or the W* / stop control (step 3).</summary>
        PlayerStop,
        /// <summary>The return point came (8.5): air or ground ahead, a node, an alarm.</summary>
        ReturnPoint,
        /// <summary>A re-check found the ship no longer safe on rails (8.4).</summary>
        ShipUnsafe,
        /// <summary>The watched ghost came within 30 km of the ship (8.4 hysteresis).</summary>
        GhostNearShip,
        /// <summary>W / Watch on a ghost near the ship: hand back, then near watch (8.4).</summary>
        WatchNearGhost,
        /// <summary>A switch to another vessel was asked for: hand back, then switch (8.5).</summary>
        SwitchRequested,
        /// <summary>
        /// The watched ghost ended as a real vessel and the player's ship cannot take focus back
        /// (lost, or the hand-back switch failed): focus goes from the drone to the spawned vessel
        /// (item 17's fallback, owner ruling 2026-12-01 11:29Z).
        /// </summary>
        EndSpawnSwitch,
        /// <summary>
        /// The watched ghost ended as a real vessel: the watch ends like every other end, with the
        /// normal hand-back to the player's ship and one screen message naming the new vessel
        /// (item 17, owner ruling 2026-12-01 11:29Z, replacing the 2026-11-28 switch to it).
        /// </summary>
        GhostSpawned,
    }

    /// <summary>How the in-game test runner's between-run reset ends a far watch at once.</summary>
    internal enum FarWatchImmediateEnd
    {
        /// <summary>No drone vessel: end the watch and drop the ids.</summary>
        NoDrone,
        /// <summary>The drone exists but is not active: destroy it, end the watch, drop the ids.</summary>
        DestroyInactiveDrone,
        /// <summary>The drone is active and the ship is loaded: switch to the ship, then destroy it.</summary>
        SwitchToShipThenDestroy,
        /// <summary>The drone is active and no ship can take over: keep the watch and its ids
        /// (a live drone with no identity would be saved and flown as an ordinary vessel).</summary>
        KeepUntilGone,
    }

    /// <summary>The hand-back switch to the ship (design 7.2 step 3, 7.6).</summary>
    internal enum FarWatchHandbackSwitchStep
    {
        /// <summary>Call ForceSetActiveVessel(ship).</summary>
        Attempt,
        /// <summary>The switch failed once: wait the settle frames again and try once more.</summary>
        Retry,
        /// <summary>No more attempts: the watch ends in Aborted and waits for the scene exit.</summary>
        Abort,
    }

    /// <summary>What a follow tick does with watch mode's current target (see DecideFollowRekey).</summary>
    internal enum FarWatchFollowRekey
    {
        Keep,
        Rekey,
        WatchGone,
    }

    /// <summary>
    /// Inputs of the far-watch entry refusal (design 8.3 pending windows plus the scene /
    /// vessel preconditions). Plain values so the decision is pure.
    /// </summary>
    internal struct FarWatchEntryInputs
    {
        internal bool InFlightScene;
        internal bool AlreadyActive;
        internal bool HasActiveVessel;
        internal bool ActiveVesselIsEva;
        internal bool ActiveVesselIsGhostOrDrone;
        internal bool PendingSplitInProgress;
        internal bool PendingSplitRecorder;
        internal bool DeferredJointBreakCheckInFlight;
        internal bool CrashCoalescerPendingBreakup;
        internal bool PendingTreeDockMerge;
        internal bool PendingAutoRecord;
        internal bool ChainToVesselPending;
        internal bool TransitionToBackgroundPending;
        internal bool TimeJumpPlacementArmed;
        internal bool TimeJumpPlacementWatched;
        internal bool RestoringActiveTree;
        /// <summary>A mod holds the focus or lifts ships for a moment (<see cref="BorrowedFocus"/>).</summary>
        internal bool FocusBorrowed;
        /// <summary>
        /// The ship still holds stock's post-load physics hold (<c>Vessel.HoldPhysics</c>): it
        /// has not unpacked since it loaded, and stock removes the hold only at its unpack.
        /// </summary>
        internal bool ShipPhysicsHold;
        internal bool ReFlyActive;
        /// <summary>The ship records a supply run that has mined, and leaving the ship would cost the run its
        /// proof (<see cref="FlightRecorder.FarWatchWouldLoseMinedRun"/>).</summary>
        internal bool RecordsMinedRun;
        internal bool GhostResolvable;
        /// <summary>Follow mode moves the drone with the ghost; hold mode keeps it beside the ship.</summary>
        internal bool FollowGhost;
    }

    /// <summary>
    /// The pure far-watch decisions: the transition table of design 4.2 as data, the entry
    /// refusal and the transition log line.
    /// </summary>
    internal static class FarWatchTransitions
    {
        /// <summary>
        /// The next state for (state, trigger), or false for an illegal pair. The scene exit is
        /// legal from every non-Idle state (no hand-back, design 7.5).
        /// </summary>
        internal static bool TryTransition(FarWatchState from, FarWatchTrigger trigger, out FarWatchState to)
        {
            to = from;
            if (trigger == FarWatchTrigger.SceneExit)
            {
                if (from == FarWatchState.Idle)
                    return false;
                to = FarWatchState.Idle;
                return true;
            }
            switch (from)
            {
                case FarWatchState.Idle:
                    if (trigger == FarWatchTrigger.StartAdmitted) { to = FarWatchState.Spawning; return true; }
                    if (trigger == FarWatchTrigger.RewatchAdopt) { to = FarWatchState.Following; return true; }
                    return false;
                case FarWatchState.Spawning:
                    if (trigger == FarWatchTrigger.DroneLoaded) { to = FarWatchState.HandoverOut; return true; }
                    if (trigger == FarWatchTrigger.SpawnFailed
                        || trigger == FarWatchTrigger.DroneLost
                        || trigger == FarWatchTrigger.ShipLost
                        || trigger == FarWatchTrigger.EndRequested) { to = FarWatchState.Aborted; return true; }
                    return false;
                case FarWatchState.HandoverOut:
                    if (trigger == FarWatchTrigger.SwitchedToDrone) { to = FarWatchState.Following; return true; }
                    if (trigger == FarWatchTrigger.SwitchOutFailed
                        || trigger == FarWatchTrigger.DroneLost
                        || trigger == FarWatchTrigger.ShipLost) { to = FarWatchState.Aborted; return true; }
                    if (trigger == FarWatchTrigger.EndRequested) { to = FarWatchState.HandoverBack; return true; }
                    return false;
                case FarWatchState.Following:
                    if (trigger == FarWatchTrigger.EndRequested) { to = FarWatchState.HandoverBack; return true; }
                    if (trigger == FarWatchTrigger.DroneLost || trigger == FarWatchTrigger.ShipLost)
                    { to = FarWatchState.Aborted; return true; }
                    return false;
                case FarWatchState.HandoverBack:
                    if (trigger == FarWatchTrigger.HandbackSwitched) { to = FarWatchState.Teardown; return true; }
                    if (trigger == FarWatchTrigger.ShipNeverLoaded
                        || trigger == FarWatchTrigger.HandbackSwitchFailed
                        || trigger == FarWatchTrigger.DroneLost
                        || trigger == FarWatchTrigger.ShipLost) { to = FarWatchState.Aborted; return true; }
                    return false;
                case FarWatchState.Teardown:
                    if (trigger == FarWatchTrigger.TeardownComplete) { to = FarWatchState.Idle; return true; }
                    return false;
                case FarWatchState.Aborted:
                    if (trigger == FarWatchTrigger.AbortToTeardown) { to = FarWatchState.Teardown; return true; }
                    if (trigger == FarWatchTrigger.AbortResolved) { to = FarWatchState.Idle; return true; }
                    return false;
            }
            return false;
        }

        /// <summary>The first frame of a stack trace, trimmed, or "(no stack)". Pure.</summary>
        internal static string FirstStackFrame(string stackTrace)
        {
            return ParsekLog.FirstStackFrame(stackTrace);
        }

        /// <summary>
        /// Before the hand-back switch: with the flight camera lost the switch cannot succeed
        /// (stock's <c>Vessel.MakeInactive</c> reads the camera and throws), so it is not tried
        /// (7.6, the controller stops every call that touches the camera). Pure.
        /// </summary>
        internal static FarWatchHandbackSwitchStep DecideBeforeHandbackSwitch(bool cameraLost)
        {
            return cameraLost ? FarWatchHandbackSwitchStep.Abort : FarWatchHandbackSwitchStep.Attempt;
        }

        /// <summary>
        /// After a hand-back switch that returned false or threw: one retry after the settle
        /// frames, the same once-only rule as the placement retry of a ship that never loads
        /// (<c>handbackRetried</c>, 7.6), then Aborted. A lost camera aborts at once. Pure.
        /// </summary>
        internal static FarWatchHandbackSwitchStep DecideAfterFailedHandbackSwitch(bool cameraLost, bool alreadyRetried)
        {
            return cameraLost || alreadyRetried ? FarWatchHandbackSwitchStep.Abort : FarWatchHandbackSwitchStep.Retry;
        }

        /// <summary>
        /// A follow watch's ghost against the watch-mode target, read every follow tick: Keep
        /// while watch mode watches the drone's ghost, Rekey when it watches another recording (a
        /// chain segment transfer or a ghost switch keeps the watch, so the drone follows the new
        /// recording), WatchGone when watch mode watches nothing (an exit that did not reach the
        /// far-watch teardown).
        /// </summary>
        internal static FarWatchFollowRekey DecideFollowRekey(
            bool watching, int watchedIndex, string watchedRecordingId, int ghostIndex, string ghostRecordingId)
        {
            if (!watching || watchedIndex < 0)
                return FarWatchFollowRekey.WatchGone;
            if (watchedIndex == ghostIndex && string.Equals(watchedRecordingId, ghostRecordingId, StringComparison.Ordinal))
                return FarWatchFollowRekey.Keep;
            return FarWatchFollowRekey.Rekey;
        }

        /// <summary>
        /// Whether a follow watch losing its watch-mode target is the designed end of a rewatch
        /// rather than a fault: the rewatch has already started its leave (Ending or later), whose
        /// restore exits watch mode while the far watch still ticks. Logged as Info then, else Warn.
        /// </summary>
        internal static bool IsLostTargetPartOfRewatchLeave(bool rewatch, RewatchState state)
        {
            return rewatch
                && (state == RewatchState.Ending
                    || state == RewatchState.Restoring
                    || state == RewatchState.Returning);
        }

        /// <summary>
        /// As the two-argument form, and also while a rewatch's next-ship hand-over runs
        /// (design-mission-rewatch.md 14): after a crash the wreck hold's expiry exits the watch
        /// and the far watch holds the drone with no target through the "Next: &lt;ship&gt;"
        /// countdown until the jump enters the watch on the next ship, which is designed.
        /// </summary>
        internal static bool IsLostTargetPartOfRewatchLeave(bool rewatch, RewatchState state, bool nextShipHandOver)
        {
            return IsLostTargetPartOfRewatchLeave(rewatch, state)
                || (rewatch && nextShipHandOver && state == RewatchState.Watching);
        }

        /// <summary>
        /// Stock's flight-ended screen after a ship loss with the drone active (7.6, V2): once,
        /// while the watch is still aborted, a few frames after the loss so the ship is gone from
        /// the vessel list when the screen's save runs.
        /// </summary>
        internal static bool ShouldShowShipLostScreen(FarWatchState state, bool pending, int framesInState, int delayFrames)
        {
            return pending && state == FarWatchState.Aborted && framesInState >= delayFrames;
        }

        /// <summary>The between-run reset's choice (see <see cref="FarWatchImmediateEnd"/>).</summary>
        internal static FarWatchImmediateEnd DecideImmediateEnd(bool droneExists, bool droneActive, bool shipLoaded)
        {
            if (!droneExists)
                return FarWatchImmediateEnd.NoDrone;
            if (!droneActive)
                return FarWatchImmediateEnd.DestroyInactiveDrone;
            return shipLoaded ? FarWatchImmediateEnd.SwitchToShipThenDestroy : FarWatchImmediateEnd.KeepUntilGone;
        }

        /// <summary>
        /// The per-frame camera net runs in every state the drone may exist in, spawning and
        /// teardown included: a watch exit there restores the camera to the active vessel, and a
        /// camera left under a ghost transform must still be caught.
        /// </summary>
        internal static bool CameraNetRuns(FarWatchState state)
        {
            return IsRunning(state);
        }

        /// <summary>True in every state where the drone may exist (everything but Idle).</summary>
        internal static bool IsRunning(FarWatchState state)
        {
            return state != FarWatchState.Idle;
        }

        /// <summary>
        /// Whether the ways out of the flight (the pause menu's Save / Load / Revert / Space
        /// Center / Tracking Station / Main Menu / Quit, the altimeter's Space Center and Recover)
        /// stay greyed and blocked: only while a hand-back can still come. In Aborted with no
        /// hand-back (7.6: the ship never loaded, or the drone died with the ship unloaded) the
        /// watch waits for a scene exit and the stop keys do nothing, so those exits are the way
        /// out and stay live.
        /// </summary>
        internal static bool HoldsTheFlightExits(FarWatchState state)
        {
            return IsRunning(state) && state != FarWatchState.Aborted;
        }

        /// <summary>The entry refusal while the ship holds stock's post-load physics hold.</summary>
        internal const string PhysicsHoldRefusal = "pending-physics-hold";

        /// <summary>The entry refusal while the ship records a supply run that has mined.</summary>
        internal const string MinedRunRefusal = "records-mined-run";

        /// <summary>
        /// The far-watch entry refusal: null when entry is allowed, else the first reason in a
        /// fixed order (scene and vessel first, then the pending windows of 8.3, then the ghost).
        /// </summary>
        internal static string EvaluateEntryRefusal(FarWatchEntryInputs i)
        {
            if (!i.InFlightScene) return "not-flight";
            if (i.AlreadyActive) return "already-active";
            if (!i.HasActiveVessel) return "no-active-vessel";
            if (i.ActiveVesselIsGhostOrDrone) return "active-is-ghost-or-drone";
            if (i.ActiveVesselIsEva) return "active-is-eva";
            if (i.PendingSplitInProgress) return "pending-split";
            if (i.PendingSplitRecorder) return "pending-split-recorder";
            if (i.DeferredJointBreakCheckInFlight) return "pending-joint-break-check";
            if (i.CrashCoalescerPendingBreakup) return "pending-breakup";
            if (i.PendingTreeDockMerge) return "pending-dock-merge";
            if (i.PendingAutoRecord) return "pending-auto-record";
            if (i.ChainToVesselPending) return "pending-board-merge";
            if (i.TransitionToBackgroundPending) return "pending-background-transition";
            if (i.TimeJumpPlacementArmed) return "time-jump-placement-armed";
            if (i.TimeJumpPlacementWatched) return "time-jump-placement-watched";
            if (i.RestoringActiveTree) return "restoring-active-tree";
            // Physics Range Extender has the focus on a far landed ship, or still holds one above its
            // ground, for a few seconds: the hand-over would start from the wrong ship, or park a
            // lifted one.
            if (i.FocusBorrowed) return "pending-borrowed-focus";
            // Stock's physicsHold (Vessel.AddPhysicsHoldLock at a load of the active vessel,
            // landed or PRELAUNCH; removed only by the unpack, GoOffRails, or the ground-contact
            // check, Die and OnDestroy) locks every control but UI / MAP / PAUSE / camera /
            // QUICKLOAD / GUI, TIMEWARP included. The far watch keeps the ship packed every tick
            // (OrbitPhysicsManager.HoldVesselUnpack), so a watch started inside the hold would
            // keep stock's lock, and warp, locked for the whole watch. The hold lifts on its own
            // about a second after the load, so it is a pending window (hover: busy).
            if (i.ShipPhysicsHold) return PhysicsHoldRefusal;
            if (i.ReFlyActive) return "refly-active";
            if (i.RecordsMinedRun) return MinedRunRefusal;
            if (!i.GhostResolvable) return "ghost-not-resolvable";
            // Step 4: a follow watch moves the drone to the ghost at any body (6.3 step 2).
            return null;
        }

        /// <summary>
        /// An entry refusal that names a one-frame pending window of 8.3 (the safety check's
        /// rule 2, hover "busy"), as opposed to a scene, vessel or ghost precondition.
        /// </summary>
        internal static bool IsPendingWindowRefusal(string refusal)
        {
            if (string.IsNullOrEmpty(refusal))
                return false;
            return refusal.StartsWith("pending-", StringComparison.Ordinal)
                || refusal.StartsWith("time-jump-", StringComparison.Ordinal)
                || refusal == "restoring-active-tree";
        }

        /// <summary>
        /// The ship's part count moved while the drone held focus (7.4): a dock, undock,
        /// coupling or part loss. An unknown count (-1) on either side never reads as a change.
        /// </summary>
        internal static bool ShipStructureChanged(int partsAtHandover, int partsNow)
        {
            return partsAtHandover >= 0 && partsNow >= 0 && partsAtHandover != partsNow;
        }

        /// <summary>The section 16.2 transition line (invariant culture; tests read it).</summary>
        internal static string FormatTransitionLine(
            FarWatchState from, FarWatchState to, FarWatchEndReason reason, string ghostRecordingId,
            string shipName, uint shipPid, uint dronePid, double ut)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "FarWatch transition from={0} to={1} reason={2} ghostRec={3} ship={4} shipPid={5} dronePid={6} ut={7}",
                from, to, reason, string.IsNullOrEmpty(ghostRecordingId) ? "(none)" : ghostRecordingId,
                string.IsNullOrEmpty(shipName) ? "(none)" : shipName, shipPid, dronePid,
                ut.ToString("F2", CultureInfo.InvariantCulture));
        }

        /// <summary>The section 16.2 per-tick summary line (shared rate-limit key).</summary>
        internal static string FormatTickSummary(
            int ticks, int writes, int skips, int floorClamps, double maxDeviationMeters, int holdRenewals)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "ticks={0} writes={1} skips={2} floorClamps={3} maxDevM={4} holdRenewals={5}",
                ticks, writes, skips, floorClamps,
                maxDeviationMeters.ToString("F1", CultureInfo.InvariantCulture), holdRenewals);
        }

        /// <summary>
        /// The tick summary plus the drone-to-ghost check (16.2): <c>maxDevM</c> measures the
        /// drone against the mover's own target, so a wrong playback clock moves both and stays
        /// invisible to it; <c>ghostDevM</c> measures the drone against the ghost the engine
        /// drew this frame (an independent clock), max over the current watch.
        /// </summary>
        internal static string FormatTickSummary(
            int ticks, int writes, int skips, int floorClamps, double maxDeviationMeters, int holdRenewals,
            double ghostDeviationMeters, int ghostDevSamples, int ghostDevSkips)
        {
            return FormatTickSummary(ticks, writes, skips, floorClamps, maxDeviationMeters, holdRenewals)
                + string.Format(CultureInfo.InvariantCulture, " ghostDevM={0} ghostDevSamples={1} ghostDevSkips={2}",
                    FormatGhostDeviation(ghostDeviationMeters, ghostDevSamples), ghostDevSamples, ghostDevSkips);
        }

        /// <summary>Marks the one tick summary printed at the start of the hand-back, outside the rate limit.</summary>
        internal const string TickSummaryAtWatchEnd = " at=watch-end";

        /// <summary>The ship's recording at a hand-over (7.4), report-only.</summary>
        internal static string FormatShipRecordingLine(string moment, string recordingId, string tracked, uint shipPid)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "ship recording at the {0} recId={1} tracked={2} shipPid={3}",
                moment ?? "(none)", string.IsNullOrEmpty(recordingId) ? "none" : recordingId,
                string.IsNullOrEmpty(tracked) ? "none" : tracked, shipPid);
        }

        /// <summary>
        /// The follow-target jump counts appended to the tick summary and the per-watch deviation
        /// line (16.2): jumps written, and drone-to-ghost samples skipped in the frames after one.
        /// Appended at the end so the existing lane patterns keep matching.
        /// </summary>
        internal static string FormatFollowJumpSuffix(int followJumps, int jumpSkips)
        {
            return string.Format(CultureInfo.InvariantCulture,
                " followJumps={0} jumpSkips={1}", followJumps, jumpSkips);
        }

        /// <summary>The tick summary's origin recentre count (6.3 step 6).</summary>
        internal static string FormatRecentreSuffix(int recentres)
        {
            return string.Format(CultureInfo.InvariantCulture, " recentres={0}", recentres);
        }

        /// <summary>A written follow-target jump (Info, CameraDrone; 16.2).</summary>
        internal static string FormatFollowTargetJumpLine(
            string kind, double droneMoveMeters, double targetJumpMeters, double drawnToTargetMeters,
            string bodyName, int recordingIndex, int jumpNumber, int skipFrames)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "drone follow target jumped kind={0} droneMoveM={1} targetJumpM={2} drawnToTargetM={3} body={4} rec=#{5} jump={6}; kept out of maxDevM, ghost samples skipped for {7} frames",
                kind ?? "(none)", FormatMetersOrNa(droneMoveMeters), FormatMetersOrNa(targetJumpMeters),
                FormatMetersOrNa(drawnToTargetMeters), bodyName ?? "(none)", recordingIndex, jumpNumber,
                skipFrames);
        }

        /// <summary>The first drone-to-ghost sample after a jump's skip window (Info, FarWatch; 16.2).</summary>
        internal static string FormatPostJumpSampleLine(
            string kind, double devMeters, double windowMaxMeters, int jumpSkips, int recordingIndex)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "ghost deviation after the follow target jump kind={0} devM={1} windowMaxDevM={2} jumpSkips={3} rec=#{4}",
                kind ?? "(none)", FormatMetersOrNa(devMeters), FormatMetersOrNa(windowMaxMeters), jumpSkips,
                recordingIndex);
        }

        private static string FormatMetersOrNa(double meters)
        {
            return double.IsNaN(meters) || double.IsInfinity(meters)
                ? "n/a" : meters.ToString("F1", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The per-watch origin line at the end of a watch (Info, 6.3 step 6): the largest
        /// render-time distance of the drone from the floating origin at 1x. With the per-tick
        /// re-centre it stays near zero; stock's own threshold would let it reach 500 m.
        /// </summary>
        internal static string FormatOriginDistanceLine(double maxDistanceMeters, int samples, string ghostRecordingId)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "origin distance over the watch samples={0} maxOriginDistM={1} ghostRec={2}",
                samples, samples > 0 ? maxDistanceMeters.ToString("F1", CultureInfo.InvariantCulture) : "n/a",
                string.IsNullOrEmpty(ghostRecordingId) ? "(none)" : ghostRecordingId);
        }

        /// <summary>The per-watch drone-to-ghost line at the end of a watch (Info, 16.2).</summary>
        internal static string FormatGhostDeviationLine(
            double maxGhostDeviationMeters, int samples, int skips, string ghostRecordingId)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "ghost deviation over the watch samples={0} skips={1} maxGhostDevM={2} ghostRec={3}",
                samples, skips, FormatGhostDeviation(maxGhostDeviationMeters, samples),
                string.IsNullOrEmpty(ghostRecordingId) ? "(none)" : ghostRecordingId);
        }

        /// <summary>
        /// The deviation samples taken above the ghost-hide rate (owner ruling 2026-11-29 12:06Z):
        /// <c>ghost deviation above the ghost-hide rate (&gt;&lt;r&gt;x) samples=&lt;n&gt;
        /// maxGhostDevM=&lt;m|n/a&gt; ghostRec=&lt;id&gt;</c>.
        /// </summary>
        internal static string FormatHighWarpDeviationLine(
            double maxGhostDeviationMeters, int samples, float ghostHideRate, string ghostRecordingId)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "ghost deviation above the ghost-hide rate (>{0}x) samples={1} maxGhostDevM={2} ghostRec={3}",
                ghostHideRate.ToString("0.##", CultureInfo.InvariantCulture), samples,
                FormatGhostDeviation(maxGhostDeviationMeters, samples),
                string.IsNullOrEmpty(ghostRecordingId) ? "(none)" : ghostRecordingId);
        }

        private static string FormatGhostDeviation(double meters, int samples)
        {
            return samples > 0 && !double.IsNaN(meters) && !double.IsInfinity(meters)
                ? meters.ToString("F1", CultureInfo.InvariantCulture)
                : "n/a";
        }

        /// <summary>
        /// Whether this frame's drone-to-ghost distance is a fair sample (16.2): a follow watch
        /// in Following whose drone has taken at least one follow write, watch mode on the
        /// followed recording, and a ghost the engine drew this frame (a hidden or retired ghost
        /// is not repositioned). At any warp rate: since the owner ruling of 2026-11-29 12:06Z
        /// the watched ghost keeps its mesh above the ghost-hide rate
        /// (<see cref="GhostPlaybackLogic.ClassifyWarpHideWatchExemption"/>), so it is placed every
        /// frame and the sample stays fair; before it, samples stopped above 50x.
        /// Not while the follow holds past the followed recording's end: nothing is authored
        /// there, the drone coasts the ghost's last orbit while the near watch's end hold keeps
        /// the ghost frozen at its endpoint, so the distance grows with the hold's game time and
        /// measures the hold, not a follow error.
        /// </summary>
        internal static bool ShouldSampleGhostDeviation(
            FarWatchState state, bool followGhost, bool droneWritten, bool pendingWatchEntry,
            bool watchingFollowedRecording, bool ghostRendered, bool followHeldPastEnd)
        {
            return state == FarWatchState.Following && followGhost && droneWritten && !pendingWatchEntry
                && watchingFollowedRecording && ghostRendered && !followHeldPastEnd;
        }
    }
}
