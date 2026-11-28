// [ERS-exempt] The mission copy after the hold finds the root recording by index in the raw
// committed list, the index space WatchModeController keys on (as FarWatchController.cs).
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The far-watch rules built after step 4 (design-far-watch.md 19.4): the ended ghost keeps
    /// the camera (item 17), loop copies (items 30 and 31), the camera at the lost ship's place
    /// (7.6), the drone's attitude (6.3 step 5) and the stock panels (12.1). Pure halves in
    /// <see cref="FarWatchGapDecisions"/>.
    /// </summary>
    internal sealed partial class FarWatchController
    {
        // Item 17: the watched ghost ends as a real vessel.
        private string endedKeepArmedRecordingId;
        private bool viewingEndedVessel;
        private uint endedVesselPid;
        private bool endedVesselTargeted;
        private int endedViewWaitTicks;

        // Items 30 / 31: the copy the follow is on.
        private long followedCycle = long.MinValue;
        private FarWatchFollowSource lastFollowSource = FarWatchFollowSource.Trajectory;
        private int lastDrawnSampleFrame = -1;

        // 6.3 step 5: the drone's attitude.
        private FarWatchDroneAttitudeSource lastAttitudeSource = FarWatchDroneAttitudeSource.None;
        private bool attitudeWritten;

        // 7.6: the ship's last place.
        private bool shipLastPlaceKnown;
        private bool shipLastPlacePending;
        private CelestialBody shipLastBody;
        private Vector3d shipLastWorld;

        // 12.1: the staging stack.
        private bool stageStackHidden;
        private bool stageStackVisibleBefore;

        internal bool IsViewingEndedVessel => viewingEndedVessel;

        private void ResetGapState()
        {
            endedKeepArmedRecordingId = null;
            viewingEndedVessel = false;
            endedVesselPid = 0;
            endedVesselTargeted = false;
            endedViewWaitTicks = 0;
            followedCycle = long.MinValue;
            lastFollowSource = FarWatchFollowSource.Trajectory;
            lastDrawnSampleFrame = -1;
            lastAttitudeSource = FarWatchDroneAttitudeSource.None;
            attitudeWritten = false;
            shipLastPlaceKnown = false;
            shipLastPlacePending = false;
            shipLastBody = null;
        }

        // ------------------------------------------------------------------ item 17

        /// <summary>
        /// The policy is about to leave the watch because the watched ghost ends in a spawn: a far
        /// watch following that recording keeps its camera instead of handing back (item 17).
        /// </summary>
        internal void ArmEndedGhostKeep(int index, string recordingId)
        {
            if (!IsRunning)
                return;
            if (state != FarWatchState.Following || !followGhost || recordingId != ghostRecordingId)
            {
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "ended-ghost keep not armed state={0} followGhost={1} rec=#{2} id={3} followed={4}",
                    state, followGhost, index, recordingId ?? "(null)", ghostRecordingId ?? "(null)"));
                return;
            }
            endedKeepArmedRecordingId = recordingId;
            ParsekLog.Info(Tag, string.Format(ic,
                "watched ghost ends as a real vessel rec=#{0} id={1}; the far watch keeps the camera",
                index, recordingId ?? "(null)"));
        }

        /// <summary>
        /// The watch exit of an armed end spawn: the drone stops following and holds where it is,
        /// the ship stays parked, and the camera waits for the spawned vessel. False for any other
        /// watch exit (the caller ends the far watch).
        /// </summary>
        internal bool TryKeepCameraForEndedGhost()
        {
            string armed = endedKeepArmedRecordingId;
            endedKeepArmedRecordingId = null;
            if (!FarWatchGapDecisions.ShouldKeepCameraForEndedGhost(state, followGhost, armed, ghostRecordingId))
            {
                if (armed != null)
                    ParsekLog.Info(Tag, string.Format(ic,
                        "ended-ghost keep dropped state={0} followGhost={1} armed={2} followed={3}",
                        state, followGhost, armed, ghostRecordingId ?? "(null)"));
                return false;
            }
            followGhost = false;
            viewingEndedVessel = true;
            endedVesselPid = 0;
            endedVesselTargeted = false;
            endedViewWaitTicks = 0;
            if (drone != null && drone.mainBody != null)
                SetHoldPoint(drone.mainBody, drone.GetWorldPos3D());
            ParsekLog.Info(Tag, string.Format(ic,
                "ended-ghost view: follow stopped, drone held at its spot body={0} rec=#{1} id={2}; waiting for the spawned vessel",
                drone != null && drone.mainBody != null ? drone.mainBody.bodyName : "(none)", ghostIndex, armed));
            return true;
        }

        /// <summary>
        /// The policy's "activate the spawned vessel" after the end spawn: in the ended-ghost view
        /// the vessel is adopted as the camera target instead (no focus move, item 17).
        /// </summary>
        internal bool TryAdoptEndedVessel(uint pid)
        {
            if (!IsRunning || !viewingEndedVessel || state != FarWatchState.Following || endedVesselPid != 0)
                return false;
            endedVesselPid = pid;
            ParsekLog.Info(Tag, string.Format(ic,
                "ended-ghost view: spawned vessel pid={0} adopted as the camera target (no focus switch)", pid));
            return true;
        }

        private void TickEndedView()
        {
            endedViewWaitTicks++;
            Vessel v = endedVesselPid != 0 ? FindVesselByPid(endedVesselPid) : null;
            FarWatchEndedViewStep step = FarWatchGapDecisions.DecideEndedViewStep(endedVesselPid, v != null,
                v != null && v.loaded, endedVesselTargeted, endedViewWaitTicks, FarWatchGapDecisions.EndedViewMaxWaitTicks);
            switch (step)
            {
                case FarWatchEndedViewStep.Adopt:
                    endedVesselTargeted = true;
                    PlaceDroneNear(v.mainBody, ReadVesselWorld(v), ReadVesselVelocity(v), v.LandedOrSplashed,
                        CameraDrone.SpawnOffsetMeters, "ended-vessel");
                    TargetCameraOnVessel(v);
                    ParsekLog.Info(CameraTag, string.Format(ic,
                        "ended-ghost view: camera on the spawned vessel pid={0} '{1}' landed={2} waitedTicks={3}",
                        v.persistentId, v.vesselName, v.LandedOrSplashed, endedViewWaitTicks));
                    break;
                case FarWatchEndedViewStep.Timeout:
                    ParsekLog.Warn(Tag, string.Format(ic,
                        "ended-ghost view: no spawned vessel loaded in {0} ticks pid={1}; ending the far watch",
                        endedViewWaitTicks, endedVesselPid));
                    viewingEndedVessel = false;
                    RequestEnd(FarWatchEndReason.WatchExit);
                    break;
                case FarWatchEndedViewStep.Gone:
                    ParsekLog.Info(Tag, string.Format(ic,
                        "ended-ghost view: the spawned vessel pid={0} is gone or unloaded; ending the far watch",
                        endedVesselPid));
                    viewingEndedVessel = false;
                    RequestEnd(FarWatchEndReason.EndedVesselGone);
                    break;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vessel FindVesselByPid(uint pid)
        {
            Vessel v;
            return FlightGlobals.FindVessel(pid, out v) ? v : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector3d ReadVesselWorld(Vessel v)
        {
            CelestialBody body = v.mainBody;
            if (v.LandedOrSplashed || v.orbit == null)
                return body.GetWorldSurfacePosition(v.latitude, v.longitude, v.altitude);
            return v.orbit.getPositionAtUT(Planetarium.GetUniversalTime());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector3d ReadVesselVelocity(Vessel v)
        {
            if (v.LandedOrSplashed || v.orbit == null)
                return v.mainBody.getRFrmVel(ReadVesselWorld(v));
            return v.orbit.getOrbitalVelocityAtUT(Planetarium.GetUniversalTime()).xzy;
        }

        /// <summary>The camera in Vessel mode on a vessel that is not active (its destroy rescue re-targets the drone).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TargetCameraOnVessel(Vessel v)
        {
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null || v == null)
                return;
            cam.SetTargetVessel(v);
        }

        /// <summary>
        /// Puts the drone <paramref name="offsetMeters"/> from a point: along the orbit normal with
        /// matched velocity in flight, straight up and surface-held when <paramref name="held"/>.
        /// </summary>
        private void PlaceDroneNear(CelestialBody body, Vector3d world, Vector3d vel, bool held, double offsetMeters,
            string context)
        {
            if (drone == null || body == null)
                return;
            Vector3d pos;
            bool surfaceHold;
            if (!CameraDrone.TryComputeBesideShip(world, body.position, vel, held, offsetMeters, out pos, out surfaceHold))
            {
                ParsekLog.Error(DroneTag, "drone placement degenerate context=" + context + "; drone left where it is");
                return;
            }
            if (surfaceHold)
            {
                SetHoldPoint(body, pos);
                WriteHoldPoint();
            }
            else
            {
                surfaceHeld = false;
                holdBody = body;
                CameraDrone.WriteState(drone, body, pos, vel);
            }
            ParsekLog.Info(DroneTag, string.Format(ic,
                "drone placed context={0} offset={1} surfaceHeld={2} body={3}",
                context, offsetMeters.ToString("F0", ic), surfaceHold, body.bodyName));
        }

        // ------------------------------------------------------------------ items 30 / 31

        /// <summary>
        /// The follow target this tick: the trajectory at the watch clock for the slot's copy, the
        /// drawn position of an older copy, or a body-fixed hold of the drone's spot during a hold. Restarts the velocity sample
        /// when the follow moved to another copy. False when the tick writes nothing.
        /// </summary>
        private bool TryResolveFollowTarget(int index, Recording rec, double playbackUT, out Vector3d world,
            out bool drawn, out Quaternion drawnRotation, out long cycle)
        {
            world = Vector3d.zero;
            long watchedCycle = host.WatchedOverlapCycleIndexForFarWatch;
            long slotCycle = host.SlotLoopCycleForFarWatch(index);
            Vector3d drawnPos;
            drawn = host.TryGetWatchedGhostRootPoseForFarWatch(out drawnPos, out drawnRotation);
            cycle = FarWatchGapDecisions.EffectiveFollowCycle(watchedCycle, slotCycle);
            if (FarWatchGapDecisions.FollowCycleChanged(followedCycle, cycle))
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "follow re-keyed to another loop copy rec=#{0} fromCycle={1} toCycle={2}; velocity sample restarts",
                    index, followedCycle, cycle));
                followSampled = false;
                followJumpPending = true;
                droneFollowWritten = false;
                prevBody = null;
                prevUT = double.NaN;
                invalidStreak = 0;
            }
            if (cycle != FarWatchGapDecisions.HoldCycle)
                followedCycle = cycle;
            bool olderDrawn = drawn && watchedCycle >= 0 && watchedCycle != slotCycle;
            bool ownClock = !host.IsLoopUnitMemberForFarWatch(index);
            FarWatchFollowSource src = FarWatchGapDecisions.ChooseFollowSource(watchedCycle, slotCycle, olderDrawn, ownClock);
            if (src != lastFollowSource)
            {
                ParsekLog.Info(Tag, FarWatchGapDecisions.FormatFollowSourceLine(lastFollowSource, src, index,
                    watchedCycle, slotCycle));
                lastFollowSource = src;
            }
            if (src != FarWatchFollowSource.HoldLast && surfaceHeld)
            {
                surfaceHeld = false;
                ParsekLog.Verbose(DroneTag, string.Format(ic, "follow resumed; the hold point is released rec=#{0}", index));
            }
            switch (src)
            {
                case FarWatchFollowSource.HoldLast:
                    // A hold between copies (the watched copy ended, often on the ground): the
                    // drone holds its spot body-fixed, because a packed drone left on its last
                    // Kepler arc beside a landed ghost falls into the terrain (6.3, 6.4).
                    if (drone != null && drone.mainBody != null)
                    {
                        if (!surfaceHeld)
                            SetHoldPoint(drone.mainBody, drone.GetWorldPos3D());
                        WriteHoldPoint();
                    }
                    return false;
                case FarWatchFollowSource.DrawnCopy:
                    // The drawn transform moves once per rendered frame, and a floating-origin
                    // shift written this frame reaches it only at the next placement: one
                    // sample per frame, or the finite difference reads zero or the shift.
                    int frame = ReadFrameCountCore();
                    if (!FarWatchGapDecisions.TakeDrawnSample(lastDrawnSampleFrame, frame))
                        return false;
                    lastDrawnSampleFrame = frame;
                    world = drawnPos;
                    return true;
                default:
                    return host.Positioner.TryResolvePlaybackWorldPosition(index, rec, null, playbackUT, out world);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCountCore() => Time.frameCount;

        // ------------------------------------------------------------------ item 31, copy not drawn

        private int pendingMissionCopyRoot = -1;
        private bool keepThroughNextWatchExit;

        /// <summary>
        /// Watch mode's end hold of a mission ended and the next copy (the through-line root) is
        /// not drawn: the far watch answers on its next update, before watch mode's 3-frame
        /// no-target exit (calling into the watch from inside its own update is not safe).
        /// </summary>
        internal void NotifyMissionCopyNotDrawn(int rootIndex)
        {
            if (!IsRunning || state != FarWatchState.Following || !followGhost)
                return;
            pendingMissionCopyRoot = rootIndex;
            ParsekLog.Verbose(Tag, string.Format(ic, "mission copy not drawn after the hold root=#{0}; deciding next update", rootIndex));
        }

        /// <summary>A watch exit the far watch asked for itself (a far copy taken over): not an end.</summary>
        internal bool ConsumeWatchExitKeep()
        {
            if (!keepThroughNextWatchExit)
                return false;
            keepThroughNextWatchExit = false;
            return true;
        }

        private void UpdateMissionCopyAfterHold()
        {
            int root = pendingMissionCopyRoot;
            pendingMissionCopyRoot = -1;
            var committed = RecordingStore.CommittedRecordings;
            if (root < 0 || root >= committed.Count || committed[root] == null)
                return;
            Recording rec = committed[root];
            double ut = Planetarium.GetUniversalTime();
            double loopUT = host.ResolveGhostPlaybackUTForFarWatch(root, rec, ut);
            bool flying = FarWatchGapDecisions.IsCopyFlying(loopUT, rec.StartUT, rec.EndUT);
            Vector3d world = Vector3d.zero;
            bool resolved = flying && host.Positioner.TryResolvePlaybackWorldPosition(root, rec, null, loopUT, out world);
            CelestialBody body = resolved ? FlightGlobals.getMainBody(world) : null;
            bool onShipBody = ship != null && body != null && ship.mainBody == body;
            double dist = resolved && ship != null ? (world - ship.GetWorldPos3D()).magnitude : double.NaN;
            FarWatchMissionCopyStep step = FarWatchGapDecisions.DecideMissionCopyAfterHold(
                state == FarWatchState.Following && followGhost, flying, resolved, onShipBody, dist);
            ParsekLog.Info(Tag, string.Format(ic,
                "mission copy after the hold root=#{0} id={1} flying={2} onShipBody={3} distToShipKm={4} step={5}",
                root, rec.RecordingId, flying, onShipBody,
                double.IsNaN(dist) ? "n/a" : (dist / 1000.0).ToString("F1", ic), step));
            switch (step)
            {
                case FarWatchMissionCopyStep.HandBackNear:
                    resumeNearWatchRecordingId = rec.RecordingId;
                    RequestEnd(FarWatchEndReason.GhostNearShip);
                    break;
                case FarWatchMissionCopyStep.FollowFar:
                    ParsekLog.Info(Tag, string.Format(ic,
                        "far watch follows the mission's newest copy rec=#{0} id={1}; watch mode re-enters after the first write",
                        root, rec.RecordingId));
                    keepThroughNextWatchExit = true;
                    if (host.IsWatchingGhost)
                        host.ExitWatchMode(skipCameraRestore: true);
                    keepThroughNextWatchExit = false;
                    ghostIndex = root;
                    ghostRecordingId = rec.RecordingId;
                    pendingWatchEntryIndex = root;
                    pendingWatchEntryReady = false;
                    followSampled = false;
                    followJumpPending = true;
                    droneFollowWritten = false;
                    prevBody = null;
                    prevUT = double.NaN;
                    followedCycle = long.MinValue;
                    invalidStreak = 0;
                    break;
                // NoCopyFlying: watch mode's no-target exit hands back (WatchExit), as it ends a
                // near watch when no copy appears.
            }
        }

        // ------------------------------------------------------------------ 6.3 step 5

        /// <summary>The attitude to write with this tick's state, or null to keep the drone's.</summary>
        private Quaternion? ChooseDroneAttitude(bool drawn, Quaternion drawnRotation, int index, long cycle)
        {
            FarWatchDroneAttitudeSource src = FarWatchGapDecisions.ChooseDroneAttitudeSource(drawn, attitudeWritten);
            if (src != lastAttitudeSource)
            {
                ParsekLog.Info(DroneTag, FarWatchGapDecisions.FormatAttitudeSourceLine(lastAttitudeSource, src, index, cycle));
                lastAttitudeSource = src;
            }
            if (src != FarWatchDroneAttitudeSource.Ghost)
                return null;
            attitudeWritten = true;
            return drawnRotation;
        }

        /// <summary>The navball's reading against the ghost after a write (rate-limited proof line).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void LogAttitudeAgreement(Quaternion ghostRotation, int index)
        {
            if (drone == null)
                return;
            Transform rt = drone.ReferenceTransform;
            if (rt == null)
                return;
            float err = Quaternion.Angle(rt.rotation, ghostRotation);
            ParsekLog.VerboseRateLimited(DroneTag, "far-watch-attitude",
                string.Format(ic, "drone attitude written rec=#{0} referenceTransformErrDeg={1}",
                    index, err.ToString("F2", ic)), TickSummaryIntervalSeconds);
        }

        // ------------------------------------------------------------------ 7.6

        /// <summary>The ship's last place, read in its destroy callback (7.6, ruling V2).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void CaptureShipLastPlace(Vessel v)
        {
            shipLastPlaceKnown = false;
            try
            {
                if (v == null || v.mainBody == null)
                    return;
                shipLastBody = v.mainBody;
                shipLastWorld = v.GetWorldPos3D();
                shipLastPlaceKnown = true;
                ParsekLog.Info(Tag, string.Format(ic, "ship last place captured body={0} altitude={1}",
                    shipLastBody.bodyName, v.altitude.ToString("F0", ic)));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "ship last place not captured: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// Once, the frame after the ship was lost with the drone active: the watch camera stops,
        /// the drone holds straight above where the ship was (surface-held, so a crash site keeps
        /// it above the ground) and the camera targets it, while stock's screen comes up.
        /// </summary>
        private void UpdateShipLastPlace()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            bool droneActive = drone != null && active == drone;
            if (!FarWatchGapDecisions.ShouldPlaceCameraAtShipLastPlace(state, shipLastPlacePending, droneActive,
                    shipLastPlaceKnown && shipLastBody != null))
            {
                if (shipLastPlacePending && state != FarWatchState.Aborted)
                    shipLastPlacePending = false;
                return;
            }
            shipLastPlacePending = false;
            followGhost = false;
            viewingEndedVessel = false;
            if (host.IsWatchingGhost)
                host.ExitWatchMode(skipCameraRestore: true);
            PlaceDroneNear(shipLastBody, shipLastWorld, Vector3d.zero, true, CameraDrone.HandbackOffsetMeters,
                "ship-last-place");
            RetargetCameraToDrone("ship-last-place");
            ParsekLog.Info(CameraTag, string.Format(ic, "camera at the lost ship's last place body={0}",
                shipLastBody.bodyName));
        }

        // ------------------------------------------------------------------ 12.1

        /// <summary>Hides stock's staging stack for the watch (12.1): the drone has nothing to stage.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void HideStageStack()
        {
            try
            {
                KSP.UI.Screens.StageManager sm = KSP.UI.Screens.StageManager.Instance;
                if (sm == null || stageStackHidden)
                    return;
                stageStackVisibleBefore = sm.Visible;
                KSP.UI.Screens.StageManager.ShowHideStageStack(false);
                stageStackHidden = true;
                ParsekLog.Info(Tag, string.Format(ic, "staging stack hidden for the far watch visibleBefore={0}",
                    stageStackVisibleBefore));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "staging stack hide threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>Every end path that removes the far-watch input lock shows the stack again.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RestoreStageStack(string context)
        {
            if (!stageStackHidden)
                return;
            bool restore = FarWatchGapDecisions.ShouldRestoreStageStack(stageStackHidden, stageStackVisibleBefore);
            stageStackHidden = false;
            try
            {
                if (restore && KSP.UI.Screens.StageManager.Instance != null)
                    KSP.UI.Screens.StageManager.ShowHideStageStack(true);
                ParsekLog.Info(Tag, string.Format(ic, "staging stack restored shown={0} context={1}", restore, context));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "staging stack restore threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>Deletes every stock alarm still bound to the drone, with one Info line (12.1).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void DeleteDroneAlarms(uint dronePid, string context)
        {
            try
            {
                AlarmClockScenario sc = AlarmClockScenario.Instance;
                if (sc == null || sc.alarms == null || dronePid == 0)
                    return;
                var pairs = new List<KeyValuePair<uint, uint>>(sc.alarms.Count);
                for (int i = 0; i < sc.alarms.Count; i++)
                {
                    AlarmTypeBase a = sc.alarms.At(i);
                    if (a != null)
                        pairs.Add(new KeyValuePair<uint, uint>(a.Id, a.vesselId));
                }
                List<uint> ids = FarWatchGapDecisions.SelectDroneAlarmIds(pairs, dronePid);
                int deleted = 0;
                for (int i = 0; i < ids.Count; i++)
                    if (AlarmClockScenario.DeleteAlarm(ids[i]))
                        deleted++;
                if (ids.Count > 0)
                    ParsekLog.Info(Tag, string.Format(ic, "drone alarms deleted count={0} of={1} dronePid={2} context={3}",
                        deleted, ids.Count, dronePid, context));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "drone alarm cleanup threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
