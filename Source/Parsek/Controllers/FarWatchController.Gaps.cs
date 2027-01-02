// [ERS-exempt] The mission copy after the hold finds the root recording by index in the raw
// committed list, the index space WatchModeController keys on (as FarWatchController.cs).
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The far-watch rules built after step 4 (design-far-watch.md 19.4): the ended ghost's
    /// spawn takes the focus (item 17), loop copies (items 30 and 31), the camera at the lost ship's place
    /// (7.6), the drone's attitude (6.3 step 5) and the stock panels (12.1). Pure halves in
    /// <see cref="FarWatchGapDecisions"/>.
    /// </summary>
    internal sealed partial class FarWatchController
    {
        // Item 17: the watched ghost ends as a real vessel.
        private string endSpawnArmedRecordingId;
        private bool endSpawnPending;
        private Vessel endSpawnTarget;
        // The spawned vessel of a GhostSpawned end, kept for the fallback when the ship cannot
        // take focus back (TryFallBackToSpawnedVessel).
        private Vessel endSpawnFallback;
        // The spawned vessel announced by the spawn end, read once after the teardown.
        private Vessel endSpawnAnnounced;
        private bool endSpawnSwitched;
        private int endSpawnLoadedFrames;

        // Items 30 / 31: the copy the follow is on.
        private long followedCycle = long.MinValue;
        private FarWatchFollowSource lastFollowSource = FarWatchFollowSource.Trajectory;
        // The recording, launch and replay UT of the last trajectory tick, for IsClockOnTheNextLaunch.
        private string lastReplayRecordingId;
        private long lastReplayLaunch = -1;
        private double lastReplayUT = double.NaN;
        private int lastDrawnSampleFrame = -1;
        // The last point written for a drawn copy, body-fixed; null body when there is none.
        private CelestialBody drawnPointBody;
        private double drawnPointLat, drawnPointLon, drawnPointAlt;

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

        private void ResetGapState()
        {
            endSpawnArmedRecordingId = null;
            endSpawnPending = false;
            endSpawnTarget = null;
            endSpawnFallback = null;
            endSpawnAnnounced = null;
            endSpawnSwitched = false;
            endSpawnLoadedFrames = 0;
            lastReplayRecordingId = null;
            followedCycle = long.MinValue;
            lastFollowSource = FarWatchFollowSource.Trajectory;
            lastDrawnSampleFrame = -1;
            drawnPointBody = null;
            lastAttitudeSource = FarWatchDroneAttitudeSource.None;
            attitudeWritten = false;
            shipLastPlaceKnown = false;
            shipLastPlacePending = false;
            shipLastBody = null;
            loopEndHeldRecordingId = null;
            passGoesOn = false;
            groundKeepsWatch = false;
        }

        // ------------------------------------------------------------------ item 17

        /// <summary>
        /// The policy is about to leave the watch because the watched ghost ends in a spawn: a far
        /// watch following that recording holds for the spawn, then ends with the normal hand-back
        /// to the ship (item 17, owner ruling 2026-12-01 11:29Z).
        /// </summary>
        internal void ArmEndSpawnSwitch(int index, string recordingId)
        {
            // A spawned real craft never takes the camera in a rewatch (design-mission-rewatch.md 5.4).
            if (!IsRunning || rewatch)
                return;
            if (!FarWatchGapDecisions.ShouldHoldForEndSpawn(state, followGhost, recordingId, ghostRecordingId))
            {
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "end-spawn switch not armed state={0} followGhost={1} rec=#{2} id={3} followed={4}",
                    state, followGhost, index, recordingId ?? "(null)", ghostRecordingId ?? "(null)"));
                return;
            }
            endSpawnArmedRecordingId = recordingId;
            ParsekLog.Info(Tag, string.Format(ic,
                "watched ghost ends as a real vessel rec=#{0} id={1}; the far watch holds for the spawn, then hands back to the ship",
                index, recordingId ?? "(null)"));
        }

        /// <summary>
        /// The watch exit of an armed end spawn: the far watch does not hand back yet; the drone
        /// stops following and holds where it is until the policy names the spawned vessel, in the
        /// same frame (<see cref="TryEndForGhostSpawned"/>), or the next tick hands back to the
        /// ship (<see cref="TickEndSpawnPending"/>). False for any other watch exit.
        /// </summary>
        internal bool TryHoldForEndSpawn()
        {
            string armed = endSpawnArmedRecordingId;
            endSpawnArmedRecordingId = null;
            if (!FarWatchGapDecisions.ShouldHoldForEndSpawn(state, followGhost, armed, ghostRecordingId))
            {
                if (armed != null)
                    ParsekLog.Info(Tag, string.Format(ic,
                        "end-spawn switch dropped state={0} followGhost={1} armed={2} followed={3}",
                        state, followGhost, armed, ghostRecordingId ?? "(null)"));
                return false;
            }
            followGhost = false;
            endSpawnPending = true;
            TerminalState? terminal = EndSpawnTerminalOf(armed);
            FarWatchEndSpawnHold hold = FarWatchGapDecisions.ChooseEndSpawnHold(terminal);
            CelestialBody holdAt = drone != null ? drone.mainBody : null;
            if (holdAt != null)
            {
                if (hold == FarWatchEndSpawnHold.BodyFixed)
                {
                    SetHoldPoint(holdAt, drone.GetWorldPos3D());
                }
                else
                {
                    // The drone goes onto the recording's end orbit, the one the end spawn uses,
                    // and coasts on rails beside the vessel spawned on it.
                    surfaceHeld = false;
                    holdBody = holdAt;
                }
            }
            LogPastEndHoldSummary("end-spawn");
            pastEndHeldRecordingId = null;
            if (hold == FarWatchEndSpawnHold.Inertial)
            {
                Recording endRec = EndSpawnRecordingOf(armed);
                if (endRec != null)
                    PlaceDroneOnEndOrbit("end-spawn", ghostIndex, endRec, hold, Planetarium.GetUniversalTime());
            }
            ParsekLog.Info(Tag, FarWatchGapDecisions.FormatEndSpawnHoldLine(hold, terminal, ghostIndex, armed,
                holdAt != null ? holdAt.bodyName : null));
            ParsekLog.Info(Tag, string.Format(ic,
                "end spawn pending: follow stopped, drone held rec=#{0} id={1}; waiting for the spawned vessel",
                ghostIndex, armed));
            return true;
        }

        /// <summary>The armed recording's terminal state, read from the committed list by id (null when gone).</summary>
        private TerminalState? EndSpawnTerminalOf(string recordingId)
        {
            Recording rec = EndSpawnRecordingOf(recordingId);
            return EscapingEnding.HoldEnding(rec);
        }

        /// <summary>The armed recording, read from the committed list by id (null when gone).</summary>
        private Recording EndSpawnRecordingOf(string recordingId)
        {
            var committed = RecordingStore.CommittedRecordings;
            if (ghostIndex >= 0 && ghostIndex < committed.Count && committed[ghostIndex].RecordingId == recordingId)
                return committed[ghostIndex];
            for (int i = 0; i < committed.Count; i++)
            {
                if (committed[i].RecordingId == recordingId)
                    return committed[i];
            }
            return null;
        }

        /// <summary>
        /// The policy's notice that the watched ghost became a real vessel (item 17, owner ruling
        /// 2026-12-01 11:29Z, V: "i agree with fable and you; 2", replacing the 2026-11-28 switch
        /// to it): while the end spawn is pending the far watch ends like every other end, with
        /// the normal hand-back to the ship (reason <see cref="FarWatchEndReason.GhostSpawned"/>)
        /// and one screen message naming the new vessel. When the ship cannot take focus back
        /// (lost or recovered) focus goes to the spawned vessel instead (reason
        /// <see cref="FarWatchEndReason.EndSpawnSwitch"/>), and a hand-back switch that fails later
        /// falls back the same way (<see cref="TryFallBackToSpawnedVessel"/>). False when no end
        /// spawn is pending (the caller takes the near-watch way).
        /// </summary>
        internal bool TryEndForGhostSpawned(uint pid)
        {
            if (!IsRunning || !endSpawnPending)
                return false;
            endSpawnPending = false;
            Vessel v = pid != 0 ? FindRealVesselByPid(pid) : null;
            bool shipUsable = IsVesselAliveCore(ship);
            string block = v != null && !shipUsable ? host.DescribeEndSpawnSwitchBlockForFarWatch(pid) : null;
            FarWatchGhostSpawnedEnd end = WatchEndSpawn.DecideFarEnd(shipUsable, v != null, block);
            if (v != null)
            {
                string bodyName = v.mainBody != null ? v.mainBody.bodyName : null;
                string name = LocalizeVesselName(v.vesselName);
                string message = WatchEndSpawn.FormatSpawnedMessage(name, v.situation, bodyName);
                ParsekLog.Info(WatchEndSpawn.Tag, WatchEndSpawn.FormatSpawnedLine(v.persistentId, name, v.situation,
                    bodyName, true, end.ToString(), message));
                ParsekLog.ScreenMessage(message, 5f);
                endSpawnAnnounced = v;
            }
            switch (end)
            {
                case FarWatchGhostSpawnedEnd.ReturnToShip:
                    endSpawnFallback = v;
                    ParsekLog.Info(Tag, string.Format(ic,
                        "end spawn: the watched ghost is now a real vessel pid={0}; handing back to the ship shipPid={1}",
                        pid, ship != null ? ship.persistentId : 0u));
                    RequestEnd(FarWatchEndReason.GhostSpawned);
                    return true;
                case FarWatchGhostSpawnedEnd.SwitchToSpawned:
                    ParsekLog.Info(Tag, string.Format(ic,
                        "end spawn: the ship cannot take focus back; switching from the drone to the spawned vessel pid={0} '{1}' loaded={2}",
                        pid, v.vesselName, v.loaded));
                    endSpawnTarget = v;
                    endSpawnSwitched = false;
                    endSpawnLoadedFrames = 0;
                    RequestEnd(FarWatchEndReason.EndSpawnSwitch);
                    return true;
                default:
                    ParsekLog.Info(Tag, string.Format(ic,
                        "end spawn: no vessel can take focus pid={0} found={1} block={2}; ending the watch",
                        pid, v != null, block ?? "none"));
                    RequestEnd(FarWatchEndReason.WatchExit);
                    return true;
            }
        }

        /// <summary>
        /// HandoverBack after a spawn end could not give the ship focus (it never loaded, the
        /// switch failed after its retry, the ship is gone): when the spawned vessel is alive and
        /// no gate refuses, the watch moves the drone beside it and switches to it instead of
        /// ending in Aborted (owner ruling 2026-12-01 11:29Z). The pending warp step follows
        /// (any focus, reason EndSpawnSwitch). False leaves the caller's abort.
        /// </summary>
        private bool TryFallBackToSpawnedVessel(string why)
        {
            Vessel v = endSpawnFallback;
            bool alive = IsVesselAliveCore(v);
            string block = alive ? host.DescribeEndSpawnSwitchBlockForFarWatch(v.persistentId) : null;
            if (!WatchEndSpawn.ShouldFallBackToSpawned(endReason == FarWatchEndReason.GhostSpawned, alive, block))
                return false;
            endSpawnFallback = null;
            ParsekLog.Warn(Tag, string.Format(ic,
                "end spawn: the hand-back to the ship failed reason={0}; falling back to the spawned vessel pid={1} '{2}'",
                why, v.persistentId, v.vesselName));
            endSpawnTarget = v;
            endSpawnSwitched = false;
            endSpawnLoadedFrames = 0;
            endReason = FarWatchEndReason.EndSpawnSwitch;
            shipLoadedFrames = 0;
            framesInState = 0;
            RetargetWarpStepToSpawned();
            PlaceBesideVessel(v, CameraDrone.HandbackOffsetMeters, "end-spawn-fallback");
            return true;
        }

        /// <summary>Puts the drone beside <paramref name="v"/> (the end spawn's fallback target).</summary>
        private void PlaceBesideVessel(Vessel v, double offsetMeters, string context)
        {
            if (v == null || v.mainBody == null)
                return;
            CelestialBody body = v.mainBody;
            double ut = Planetarium.GetUniversalTime();
            bool landed = v.LandedOrSplashed;
            Vector3d pos = landed
                ? body.GetWorldSurfacePosition(v.latitude, v.longitude, v.altitude)
                : v.orbit.getPositionAtUT(ut);
            Vector3d vel = landed ? body.getRFrmVel(pos) : v.orbit.getOrbitalVelocityAtUT(ut).xzy;
            PlaceDroneNear(body, pos, vel, landed, offsetMeters, context);
        }

        /// <summary>
        /// HandoverBack toward the end spawn's vessel (item 17): wait for it to load beside the
        /// drone, re-read the gates, then switch focus to it with the token and tear the drone
        /// down. The camera stays stock's on the new active vessel (no ship camera restore). A
        /// vessel that goes, never loads or is refused falls back to the hand-back to the ship.
        /// </summary>
        private void UpdateEndSpawnSwitch()
        {
            Vessel v = endSpawnTarget;
            bool alive = IsVesselAliveCore(v);
            bool loaded = alive && v.loaded;
            endSpawnLoadedFrames = loaded ? endSpawnLoadedFrames + 1 : 0;
            string block = alive && loaded ? host.DescribeEndSpawnSwitchBlockForFarWatch(v.persistentId) : null;
            FarWatchEndSpawnSwitchStep step = FarWatchGapDecisions.DecideEndSpawnSwitchStep(alive, loaded, block,
                endSpawnLoadedFrames, framesInState, ShipLoadedSettleFrames, ShipLoadMaxFrames);
            if (step == FarWatchEndSpawnSwitchStep.Wait)
                return;
            if (step == FarWatchEndSpawnSwitchStep.Switch && ForceSwitch(v, "spawned"))
            {
                endSpawnSwitched = true;
                Transition(FarWatchTrigger.HandbackSwitched, endReason);
                teardownWaitTerrain = FarWatchReturnChecks.TeardownWaitsForTerrain(v.Landed, v.Splashed);
                terrainReadyTicks = 0;
                teardownTicks = 0;
                // The ship's leg left the far watch's guarantees (7.4): from here it is an
                // ordinary background leg, so its kept run manifest goes as on any switch.
                if (ship != null)
                    host.VoidShipRunManifestForEndSpawnSwitch(ship.persistentId);
                ParsekLog.Info(Tag, string.Format(ic,
                    "end spawn: the spawned vessel pid={0} '{1}' is active; the ship shipPid={2} stays on rails",
                    v.persistentId, v.vesselName, ship != null ? ship.persistentId : 0u));
                DestroyDrone("end-spawn-switch");
                return;
            }
            string why = step == FarWatchEndSpawnSwitchStep.Switch ? "switch-failed"
                : FarWatchGapDecisions.EndSpawnSwitchFallbackReason(alive, loaded, block);
            ParsekLog.Info(Tag, string.Format(ic,
                "end spawn: switch to the spawned vessel pid={0} not made reason={1} frames={2}; handing back to the ship",
                v != null ? v.persistentId : 0u, why, framesInState));
            endSpawnTarget = null;
            endSpawnLoadedFrames = 0;
            endReason = FarWatchEndReason.WatchExit;
            shipLoadedFrames = 0;
            framesInState = 0;
            if (!BeginShipUnloadFirst())
                PlaceBesideShip(CameraDrone.HandbackOffsetMeters);
        }

        /// <summary>
        /// The tick after a pending end spawn that named no vessel (the spawn failed, was held, or
        /// the policy does not switch): the far watch hands back to the ship as on a watch exit.
        /// </summary>
        private void TickEndSpawnPending()
        {
            if (FarWatchGapDecisions.DecideEndSpawnStep(endSpawnPending, 0, false) != FarWatchEndSpawnStep.HandBackNoVessel)
                return;
            endSpawnPending = false;
            ParsekLog.Info(Tag, string.Format(ic,
                "end spawn: no spawned vessel came rec=#{0} id={1}; handing back to the ship",
                ghostIndex, ghostRecordingId ?? "(null)"));
            RequestEnd(FarWatchEndReason.WatchExit);
        }

        /// <summary>A live vessel by pid, never a ghost map ProtoVessel (as the near watch's activation).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vessel FindRealVesselByPid(uint pid)
        {
            Vessel v;
            if (!FlightGlobals.FindVessel(pid, out v) || v == null)
                return null;
            return GhostMapPresence.IsGhostMapVessel(v.persistentId) ? null : v;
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
        /// drawn position of an older copy, or the drone's own hold (<see cref="HoldForLoopCopy"/>). Restarts the velocity sample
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
                drawnPointBody = null;
                followSampled = false;
                followJumpPending = true;
                loopCopyRekeyWritePending = true;
                droneFollowWritten = false;
                prevBody = null;
                prevUT = double.NaN;
                invalidStreak = 0;
            }
            if (cycle != FarWatchGapDecisions.HoldCycle)
                followedCycle = cycle;
            bool olderDrawn = drawn && watchedCycle >= 0 && watchedCycle != slotCycle;
            bool ownClock = !host.IsLoopUnitMemberForFarWatch(index);
            // The hold is over and no copy of the mission is watched yet: the drone stays where the hold had it.
            if (watchedCycle != WatchedCycleNone || rec.RecordingId != loopEndHeldRecordingId)
                loopEndHeldRecordingId = null;
            bool holds = watchedCycle == FarWatchGapDecisions.HoldCycle || loopEndHeldRecordingId != null;
            FarWatchFollowSource src = holds ? FarWatchFollowSource.HoldLast
                : FarWatchGapDecisions.ChooseFollowSource(watchedCycle, slotCycle, olderDrawn, ownClock);
            if (src != lastFollowSource)
            {
                loopCopyCoast = null;
                ParsekLog.Info(Tag, FarWatchGapDecisions.FormatFollowSourceLine(lastFollowSource, src, index,
                    watchedCycle, slotCycle));
                lastFollowSource = src;
            }
            bool ended = src == FarWatchFollowSource.Trajectory && IsFollowedRunOver(index, rec, cycle, playbackUT);
            if (src == FarWatchFollowSource.Trajectory && !ended)
                NotePredictedTailFollow(index, rec, playbackUT);
            // Past the followed recording's end nothing is authored: the drone holds where it
            // last followed the ghost, as the near watch's camera stays on the ended ghost. A ship held
            // docked is on the live station all the time, and its last sample may lie before its dock.
            if (src == FarWatchFollowSource.Trajectory
                && host.WatchedGhostStateForFarWatch(index)?.dockedHold == null
                && (ended || FarWatchGapDecisions.IsPastRecordingEnd(playbackUT, rec.StartUT, FollowEndUT(rec))))
            {
                // Over a seam (at most a second) the last reading stands: beside a landed ship the
                // drone coasts above it, not on its path. Nothing goes on with a ship whose run is over.
                if (ended)
                {
                    seamCoastRecordingId = null;
                    HoldPastRecordingEnd(index, rec, FollowEndUT(rec), loopWentOn: true);
                }
                else if (CoastOverSeam(index, rec, playbackUT))
                    shipSampled = shipSampledBefore;
                else
                    HoldPastRecordingEnd(index, rec, playbackUT);
                return false;
            }
            if (pastEndHeldRecordingId != null)
                ReleasePastEndHold(index, rec, playbackUT);
            else if (seamCoastRecordingId != null)
                EndSeamCoast(index, rec, playbackUT);
            switch (src)
            {
                case FarWatchFollowSource.HoldLast:
                    // A ship that docked with the live station: the drone flies on beside the station, as the camera does.
                    if (holds && !surfaceHeld && loopCopyCoast == null && IsDroneOnClearOrbit()
                        && host.TryResolveStationHoldForFarWatch(index, out world))
                        return true;
                    HoldForLoopCopy(index, rec, holds);
                    return false;
                case FarWatchFollowSource.DrawnCopy:
                    // The drawn transform moves once per rendered frame, and a floating-origin
                    // shift written this frame reaches it only at the next placement: one
                    // sample per frame, or the finite difference reads zero or the shift.
                    int frame = ReadFrameCountCore();
                    if (!FarWatchGapDecisions.TakeDrawnSample(lastDrawnSampleFrame, frame))
                    {
                        shipSampled = shipSampledBefore;
                        RepeatDrawnPointNearGround();
                        return false;
                    }
                    lastDrawnSampleFrame = frame;
                    world = drawnPos;
                    return true;
                default:
                    // The watched copy's state carries the engine's loop turn-back stamp: without
                    // it a looping ghost's body-fixed stretch on an orbit-only body resolves
                    // unturned, a body rotation away from where the engine draws it (FW-5).
                    host.StampTickForFarWatch(index, rec, playbackUT);
                    if (host.Positioner.TryResolveStationSpot(host.WatchedGhostStateForFarWatch(index), out world)
                        || host.Positioner.TryResolvePlaybackWorldPosition(index, host.PlaybackTrajectoryForFarWatch(index, rec), host.WatchedGhostStateForFarWatch(index), playbackUT, out world))
                        return true;
                    HoldUnwrittenFollow("no-position", index);
                    return false;
            }
        }

        /// <summary>
        /// The physics ticks between the next launch of a loop and the frame that takes the watch off the
        /// ship whose run ended with it (<see cref="FarWatchGapDecisions.IsClockOnTheNextLaunch"/>): the drone
        /// holds as past the recording's end, where it would else go to the next ship's place. Logged once.
        /// </summary>
        private bool IsFollowedRunOver(int index, Recording rec, long cycle, double playbackUT)
        {
            bool same = lastReplayRecordingId == rec.RecordingId && lastReplayLaunch == cycle;
            if (same && playbackUT < lastReplayUT)
            {
                long newest = host.NewestLaunchForFarWatch(index);
                if (FarWatchGapDecisions.IsClockOnTheNextLaunch(playbackUT, lastReplayUT, cycle, newest))
                {
                    if (pastEndHeldRecordingId != rec.RecordingId)
                        ParsekLog.Info(Tag, string.Format(ic,
                            "the loop launched again before the watch left the ended ship rec=#{0} id={1} launch={2} newest={3} lastReplayUT={4:F2} replayUT={5:F2}; the drone holds",
                            index, rec.RecordingId, cycle, newest, lastReplayUT, playbackUT));
                    return true;
                }
            }
            lastReplayRecordingId = rec.RecordingId;
            lastReplayLaunch = cycle;
            lastReplayUT = playbackUT;
            return false;
        }

        /// <summary>
        /// The first follow write after a hold releases the hold point. Not before it: a tick that
        /// resolves no writable state in between keeps the drone at the point instead of letting
        /// it fall a tick and holding lower each time.
        /// </summary>
        private void ReleaseHoldOnFollowWrite(int index)
        {
            if (!surfaceHeld)
                return;
            surfaceHeld = false;
            ParsekLog.Verbose(DroneTag, string.Format(ic, "follow resumed; the hold point is released rec=#{0}", index));
        }

        /// <summary>
        /// A follow tick that writes no state (no ghost position, no body, a state stock cannot
        /// hold): a drone about to fall into the ground on its last arc is held where it stands,
        /// never under the terrain floor, as a hold between loop copies does, until a follow write resumes; any other coasts on
        /// (pure <see cref="FarWatchGapDecisions.DecideUnwrittenFollowHold"/>).
        /// </summary>
        private void HoldUnwrittenFollow(string why, int index,
            double minFallSeconds = FarWatchGapDecisions.UnwrittenFollowFallSeconds)
        {
            if (drone == null || destroyingDrone || drone.mainBody == null || drone.orbit == null)
                return;
            if (surfaceHeld)
            {
                WriteHoldPoint();
                return;
            }
            CelestialBody body = drone.mainBody;
            Vector3d pos = drone.GetWorldPos3D();
            body.GetLatLonAlt(pos, out double lat, out double lon, out double altitude);
            double terrain, ground, g, periapsisAboveGround, fallSeconds, tickSeconds;
            ReadDroneFall(body, lat, lon, altitude, out terrain, out ground, out g, out periapsisAboveGround,
                out fallSeconds, out tickSeconds);
            double clearance = altitude - ground;
            bool hold = FarWatchGapDecisions.DecideUnwrittenFollowHold(periapsisAboveGround, fallSeconds, tickSeconds,
                minFallSeconds);
            double heldAltitude = CameraDrone.UnwrittenHoldAltitude(altitude, terrain, body.ocean, g, tickSeconds);
            ParsekLog.InfoRateLimited(DroneTag, "unwritten-follow-" + why + "-" + hold, string.Format(ic,
                "follow tick wrote nothing why={0} held={1} rec=#{2} body={3} clearanceM={4:F0} periapsisAboveGroundM={5:F0} fallS={6:F1} heldClearanceM={7:F0}",
                why, hold, index, body.bodyName, clearance, periapsisAboveGround, fallSeconds,
                hold ? heldAltitude - ground : double.NaN), 5.0);
            if (!hold)
                return;
            SetHoldPoint(body, body.GetWorldSurfacePosition(lat, lon, heldAltitude));
            WriteHoldPoint();
        }

        /// <summary>How the drone's last arc comes down over the ground under it, for the unwritten ticks.</summary>
        private void ReadDroneFall(CelestialBody body, double lat, double lon, double altitude, out double terrain,
            out double ground, out double g, out double periapsisAboveGround, out double fallSeconds,
            out double tickSeconds)
        {
            terrain = SafeTerrain(body, lat, lon);
            ground = body.ocean ? Math.Max(0.0, terrain) : terrain;
            double vUp = Vector3d.Dot(drone.orbit.vel, drone.orbit.pos.normalized);
            g = body.gravParameter / Math.Max(1.0, drone.orbit.pos.sqrMagnitude);
            periapsisAboveGround = drone.orbit.PeA - ground;
            fallSeconds = FarWatchGapDecisions.SecondsToFall(altitude - ground, vUp, g);
            tickSeconds = TimeWarp.CurrentRate * Time.fixedDeltaTime;
        }

        /// <summary>A follow write of a drawn copy: its place is kept for the frame's later ticks.</summary>
        private void NoteDrawnPointWritten(bool drawnCopy, CelestialBody body, Vector3d world)
        {
            drawnPointBody = drawnCopy ? body : null;
            if (!drawnCopy)
                return;
            body.GetLatLonAlt(world, out drawnPointLat, out drawnPointLon, out drawnPointAlt);
        }

        /// <summary>
        /// A physics tick after the frame's one drawn-copy sample: stock has moved the drone a tick along
        /// its arc, which beside a landed ghost goes down (20 m at 100x on Kerbin). It is written back to
        /// the last followed point when that arc reaches the ground
        /// (<see cref="FarWatchGapDecisions.DecideRepeatDrawnPoint"/>). No hold is set and nothing is
        /// logged: the next frame's sample writes as usual. A hold still waiting for its first follow
        /// write stays at its own point.
        /// </summary>
        private void RepeatDrawnPointNearGround()
        {
            if (drone == null || destroyingDrone || drone.mainBody == null || drone.orbit == null)
                return;
            if (surfaceHeld)
            {
                WriteHoldPoint();
                return;
            }
            if (drawnPointBody == null || drawnPointBody != drone.mainBody)
                return;
            CelestialBody body = drawnPointBody;
            Vector3d pos = drone.GetWorldPos3D();
            double periapsisAboveGround, fallSeconds, tickSeconds;
            ReadDroneFall(body, body.GetLatitude(pos), body.GetLongitude(pos), body.GetAltitude(pos),
                out _, out _, out _, out periapsisAboveGround, out fallSeconds, out tickSeconds);
            if (!FarWatchGapDecisions.DecideRepeatDrawnPoint(periapsisAboveGround, fallSeconds, tickSeconds))
                return;
            Vector3d point = body.GetWorldSurfacePosition(drawnPointLat, drawnPointLon, drawnPointAlt);
            if (CameraDrone.WriteState(drone, body, point, body.getRFrmVel(point)))
                winWrites++;
        }

        // The loop copy hold under way coasts on the drone's own orbit (nothing is written): its
        // betweenCopies value, null when there is none. A copy that stops being drawn and then ends
        // is chosen for again, because only the end reads the recording's ending.
        private bool? loopCopyCoast;

        /// <summary>
        /// The watched copy is over, or an older copy is not drawn
        /// (<see cref="FarWatchGapDecisions.ChooseLoopCopyHold"/>). A body-fixed hold is written each
        /// tick, because a packed drone left on its last Kepler arc beside a landed ghost falls into
        /// the terrain (6.3, 6.4); an inertial one writes nothing. Chosen once per hold.
        /// </summary>
        private void HoldForLoopCopy(int index, Recording rec, bool betweenCopies)
        {
            if (drone == null || drone.mainBody == null)
                return;
            if (!surfaceHeld && loopCopyCoast != betweenCopies)
            {
                TerminalState? terminal = EscapingEnding.HoldEnding(rec);
                bool unfinishedOnClearOrbit = betweenCopies && FarWatchGapDecisions.EndsWithVesselFlyingOn(terminal)
                    && ParsekPlaybackPolicy.EndsUnfinishedOnClearOrbit(rec, out _);
                bool ghostCoasts = host.IsWatchedLineEndCoastingForFarWatch(index);
                bool ghostAtEndSpot = !ghostCoasts && host.IsWatchedLineEndHeldForFarWatch(index);
                bool clearOrbit = IsDroneOnClearOrbit();
                FarWatchEndSpawnHold hold = FarWatchGapDecisions.ChooseLoopCopyHold(
                    betweenCopies, terminal, unfinishedOnClearOrbit, ghostAtEndSpot, clearOrbit, ghostCoasts);
                loopCopyCoast = hold == FarWatchEndSpawnHold.Inertial ? betweenCopies : (bool?)null;
                if (loopCopyCoast == null)
                    SetHoldPoint(drone.mainBody, drone.GetWorldPos3D());
                ParsekLog.Info(DroneTag, FarWatchGapDecisions.FormatLoopCopyHoldLine(hold, betweenCopies, terminal,
                    ghostAtEndSpot, clearOrbit, index, rec.RecordingId, drone.mainBody.bodyName,
                    drone.mainBody.GetAltitude(drone.GetWorldPos3D()), ghostCoasts));
            }
            if (surfaceHeld)
                WriteHoldPoint();
        }

        /// <summary>
        /// The orbit the drone is on now clears its body's atmosphere (or surface) with the margin of
        /// <see cref="ParsekPlaybackPolicy.IsUnfinishedEndOnClearOrbit"/>: left alone, it never falls.
        /// </summary>
        private bool IsDroneOnClearOrbit()
        {
            Orbit orbit = drone != null ? drone.orbit : null;
            CelestialBody body = orbit != null ? orbit.referenceBody : null;
            return body != null && ParsekPlaybackPolicy.IsUnfinishedEndOnClearOrbit(null, true,
                orbit.semiMajorAxis, orbit.eccentricity, body.Radius, body.atmosphere ? body.atmosphereDepth : 0.0);
        }

        // The follow on a predicted (finalizer) tail: the segment it is on, and the samples there.
        private int predictedSegmentIndex = -1;
        private string predictedRecordingId;
        private int predictedIndex = -1;
        private int predictedSamples;
        private int predictedNotRendered;
        private double predictedMaxDevM;
        private double predictedFirstUT = double.NaN;
        private double predictedLastUT = double.NaN;

        /// <summary>True while the follow target is on a predicted segment (the deviation sample reads it).</summary>
        private bool OnPredictedTail => predictedSegmentIndex >= 0;

        /// <summary>
        /// Each trajectory follow tick: logs the follow entering a predicted segment of the
        /// followed recording and, when it leaves the predicted tail (its end, a segment change,
        /// another recording), the summary of the drone-to-ghost samples taken on it.
        /// </summary>
        private void NotePredictedTailFollow(int index, Recording rec, double playbackUT)
        {
            int seg = rec != null ? FarWatchGapDecisions.FindPredictedSegmentIndex(rec.OrbitSegments, playbackUT) : -1;
            string id = rec != null ? rec.RecordingId : null;
            if (seg == predictedSegmentIndex && id == predictedRecordingId)
            {
                if (seg >= 0)
                    predictedLastUT = playbackUT;
                return;
            }
            if (predictedSegmentIndex >= 0)
                LogPredictedTailSummary(seg >= 0 ? "segment-change" : "left-predicted-tail");
            predictedSegmentIndex = seg;
            predictedRecordingId = id;
            predictedIndex = index;
            if (seg < 0)
                return;
            OrbitSegment s = rec.OrbitSegments[seg];
            predictedSamples = 0;
            predictedNotRendered = 0;
            predictedMaxDevM = 0.0;
            predictedFirstUT = playbackUT;
            predictedLastUT = playbackUT;
            ParsekLog.Info(Tag, FarWatchGapDecisions.FormatPredictedTailEnterLine(index, id, seg, s.startUT,
                s.endUT, playbackUT, s.bodyName));
        }

        private void LogPredictedTailSummary(string reason)
        {
            ParsekLog.Info(Tag, FarWatchGapDecisions.FormatPredictedTailSummaryLine(reason, predictedIndex,
                predictedRecordingId, predictedSamples, predictedNotRendered, predictedMaxDevM,
                predictedFirstUT, predictedLastUT));
        }

        /// <summary>A deviation sample (or a frame the ghost was not drawn) while on the predicted tail.</summary>
        private void NotePredictedTailSample(bool rendered, double devM)
        {
            if (!OnPredictedTail)
                return;
            if (!rendered)
            {
                predictedNotRendered++;
                return;
            }
            predictedSamples++;
            if (devM > predictedMaxDevM)
                predictedMaxDevM = devM;
        }

        private void ResetPredictedTailFollow()
        {
            predictedSegmentIndex = -1;
            predictedRecordingId = null;
            predictedIndex = -1;
            predictedSamples = 0;
            predictedNotRendered = 0;
            predictedMaxDevM = 0.0;
            predictedFirstUT = double.NaN;
            predictedLastUT = double.NaN;
        }

        /// <summary>The recording the drone holds past the end of (null when the follow is not held there).</summary>
        private string pastEndHeldRecordingId;
        private FarWatchEndSpawnHold pastEndHold;
        private int pastEndHoldIndex = -1;
        private int pastEndHoldTicks;
        private double pastEndMinAltM = double.NaN;
        // The recording whose end orbit the drone was last put on (one placement per ending).
        private string endOrbitPlacedRecordingId;

        /// <summary>
        /// The last UT the follow reads from <paramref name="rec"/>'s trajectory
        /// (<see cref="FarWatchGapDecisions.ResolveFollowEndUT"/>): past its last authored sample
        /// the positioner clamps to a still point, which the follow velocity must never read.
        /// </summary>
        internal static double FollowEndUT(Recording rec)
        {
            if (rec == null)
                return double.NaN;
            double lastPointUT = rec.Points != null && rec.Points.Count > 0
                ? rec.Points[rec.Points.Count - 1].ut : double.NaN;
            double lastSegmentEndUT = rec.OrbitSegments != null && rec.OrbitSegments.Count > 0
                ? rec.OrbitSegments[RecordingEndpointResolver.LastEndingOrbitSegmentIndex(rec.OrbitSegments)].endUT
                : double.NaN;
            return FarWatchGapDecisions.ResolveFollowEndUT(rec.StartUT, rec.EndUT, lastPointUT, lastSegmentEndUT);
        }

        /// <summary>
        /// An orbiting hold starts (past the followed recording's end, or for its end spawn): the
        /// drone is written onto the recording's end orbit, the end spawn's own seed
        /// (<see cref="ParsekPlaybackPolicy.TryResolveContinuationEndOrbit"/>), the orbit the
        /// coasting or held ghost is drawn on. An end orbit that dips into the atmosphere, or a
        /// ground-scan end (its low point among the peaks), is not taken: the drone holds its
        /// spot body-fixed instead (pure <see cref="FarWatchGapDecisions.DecideEndOrbitPlacement"/>). Without it the drone kept the orbit of
        /// its last follow write, which a still target turns into a fall (todo
        /// FAR-WATCH-PAST-END-DRONE-FALLS). Once per recording ending.
        /// </summary>
        private void PlaceDroneOnEndOrbit(string context, int index, Recording rec, FarWatchEndSpawnHold hold,
            double evalUT)
        {
            if (drone == null || rec == null)
                return;
            if (hold == FarWatchEndSpawnHold.Inertial && endOrbitPlacedRecordingId == rec.RecordingId)
                return;
            OrbitSegment segment = default(OrbitSegment);
            bool encode;
            string source = "body-fixed";
            bool chosen = hold == FarWatchEndSpawnHold.Inertial
                && ParsekPlaybackPolicy.TryResolveContinuationEndOrbit(rec, evalUT,
                    out segment, out encode, out source, allowUnfinishedClearOrbit: true);
            CelestialBody body = chosen ? FlightGlobals.GetBodyByName(segment.bodyName) : null;
            bool valid = false;
            Vector3d pos = Vector3d.zero;
            Vector3d vel = Vector3d.zero;
            Orbit orbit = null;
            if (body != null)
            {
                try
                {
                    orbit = new Orbit(segment.inclination, segment.eccentricity, segment.semiMajorAxis,
                        segment.longitudeOfAscendingNode, segment.argumentOfPeriapsis,
                        segment.meanAnomalyAtEpoch, segment.epoch, body);
                    pos = orbit.getPositionAtUT(evalUT);
                    pos += host.Positioner.PastEndJoinOffset(rec, segment, orbit, body, pos, evalUT);
                    vel = TrajectoryMath.SwizzleZupBodyRelativeToWorld(orbit.getOrbitalVelocityAtUT(evalUT));
                    valid = CameraDrone.ValidateState(pos - body.position, vel, body.Radius, body.gravParameter)
                        == CameraDroneStateCheck.Valid;
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(DroneTag, string.Format(ic,
                        "end orbit state failed rec=#{0} id={1} source={2}: {3}",
                        index, rec.RecordingId, source, ex.Message));
                    valid = false;
                }
            }
            bool peInAtmosphere = orbit != null && body != null && body.atmosphere
                && orbit.PeA < body.atmosphereDepth;
            FarWatchEndOrbitPlacement placement = FarWatchGapDecisions.DecideEndOrbitPlacement(
                hold, chosen, body != null, valid, rec.GroundScanEndOrbit, peInAtmosphere);
            if (placement == FarWatchEndOrbitPlacement.NotOrbital)
                return;
            endOrbitPlacedRecordingId = rec.RecordingId;
            if (placement != FarWatchEndOrbitPlacement.Place)
            {
                ParsekLog.Info(DroneTag, FarWatchGapDecisions.FormatEndOrbitPlacementLine(placement, context, index,
                    rec.RecordingId, source, chosen ? segment.bodyName : null, double.NaN,
                    orbit != null ? orbit.PeA : double.NaN, orbit != null ? orbit.ApA : double.NaN, double.NaN));
                if (placement == FarWatchEndOrbitPlacement.KeepUnsafeOrbit && drone.mainBody != null)
                {
                    SetHoldPoint(drone.mainBody, drone.GetWorldPos3D());
                    WriteHoldPoint();
                }
                return;
            }
            double jump = (drone.GetWorldPos3D() - pos).magnitude;
            if (!CameraDrone.WriteState(drone, body, pos, vel))
                return;
            surfaceHeld = false;
            holdBody = body;
            ParsekLog.Info(DroneTag, FarWatchGapDecisions.FormatEndOrbitPlacementLine(placement, context, index,
                rec.RecordingId, source, body.bodyName, body.GetAltitude(pos), orbit.PeA, orbit.ApA, jump));
        }

        /// <summary>
        /// An orbiting hold of a looped or route ship: the drone stays on the orbit its last follow write
        /// gave it, the one this launch is drawn on. The recording's own end orbit is another one when the
        /// launch was aimed anew (82.6 Gm apart in lane FFL-97), nothing spawns at a loop's end, and the
        /// ship's next recording, which the watch goes over to within a few frames, starts where the drawn
        /// path ends. An orbit that comes down is not coasted on: the drone holds its spot.
        /// </summary>
        private void KeepDroneOnDrawnOrbit(int index, Recording rec, double playbackUT)
        {
            if (drone == null || drone.mainBody == null)
                return;
            bool clear = IsDroneOnClearOrbit();
            if (!clear)
                SetHoldPoint(drone.mainBody, drone.GetWorldPos3D());
            ParsekLog.Info(DroneTag, FarWatchGapDecisions.FormatKeptOnDrawnOrbitLine(index, rec.RecordingId,
                playbackUT, drone.mainBody.bodyName, clear, droneFollowWritten));
        }

        // The recording whose seam the drone is coasting over, and the frame its first tick past the end ran in.
        private string seamCoastRecordingId;
        private int seamCoastFirstFrame;

        /// <summary>
        /// The physics ticks between the end of a recording and the watch going over to the next one
        /// of the same ship. The watch goes over in the frame's update, so a second tick of a frame
        /// finds the clock past the end while the watch is still on the ended recording. A hold taken
        /// there stands still, and so does the tick that restarts the velocity sample after it, while
        /// the ship flies on (todo FAR-WATCH-CAMERA-WAITS-AT-A-RECORDING-END: 603 m at 1,508 m/s and
        /// 10x). The drone coasts on its last follow state instead, as the ship does. False once the
        /// hand-over is overdue (<see cref="FarWatchGapDecisions.CoastsOverSeam"/>) and when no
        /// recording takes the ship over: the past-end hold is right then.
        /// </summary>
        private bool CoastOverSeam(int index, Recording rec, double playbackUT)
        {
            if (drone == null || pastEndHeldRecordingId != null)
                return false;
            int frame = ReadFrameCountCore();
            bool started = seamCoastRecordingId == rec.RecordingId;
            if (!FarWatchGapDecisions.CoastsOverSeam(droneFollowWritten && SeamCarryTable.GoesOn(index),
                    playbackUT, FollowEndUT(rec), started ? frame - seamCoastFirstFrame : 0))
            {
                // The watch did not go over: the ended ghost stands behind the drone, so the hold
                // starts at the ghost again, as for a recording the drone never followed.
                if (started)
                    droneFollowWritten = false;
                seamCoastRecordingId = null;
                return false;
            }
            if (!started)
            {
                seamCoastRecordingId = rec.RecordingId;
                seamCoastFirstFrame = frame;
                ParsekLog.Info(Tag, string.Format(ic,
                    "follow past the recording end at a seam: the drone coasts on until the watch goes over rec=#{0} id={1} playbackUT={2:F2} endUT={3:F2}",
                    index, rec.RecordingId, playbackUT, rec.EndUT));
            }
            HoldUnwrittenFollow("seam", index, FarWatchGapDecisions.SeamCoastFallSeconds);
            return true;
        }

        /// <summary>
        /// The follow is back inside a recording after a seam: on the next recording the velocity
        /// carries over; back in the same one (a loop restart) the sample restarts as after a hold.
        /// </summary>
        private void EndSeamCoast(int index, Recording rec, double playbackUT)
        {
            bool sameRecording = seamCoastRecordingId == rec.RecordingId;
            ParsekLog.Info(Tag, string.Format(ic,
                "follow over the seam: from id={0} to rec=#{1} id={2} playbackUT={3:F2} velocity={4}",
                seamCoastRecordingId, index, rec.RecordingId, playbackUT, sameRecording ? "restarts" : "carried"));
            seamCoastRecordingId = null;
            if (sameRecording)
                RestartFollowSample();
        }

        private void RestartFollowSample()
        {
            followSampled = false;
            followJumpPending = true;
            droneFollowWritten = false;
            prevBody = null;
            prevUT = double.NaN;
            invalidStreak = 0;
        }

        /// <summary>
        /// The follow tick past the followed recording's end: the first tick picks the hold
        /// (<see cref="FarWatchGapDecisions.ChoosePastEndHold"/>) and logs it once; a body-fixed
        /// hold writes the hold point each tick, an inertial one writes nothing (the drone keeps
        /// the ghost's orbit its last follow write gave it). <paramref name="loopWentOn"/>: a loop's run is
        /// over, after which nothing spawns, so the drone stays on the orbit this launch was drawn on.
        /// </summary>
        private void HoldPastRecordingEnd(int index, Recording rec, double playbackUT, bool loopWentOn = false)
        {
            if (drone == null || drone.mainBody == null)
                return;
            if (pastEndHeldRecordingId != rec.RecordingId)
            {
                if (pastEndHeldRecordingId != null)
                    LogPastEndHoldSummary("other-recording");
                pastEndHeldRecordingId = rec.RecordingId;
                pastEndHoldIndex = index;
                pastEndHoldTicks = 0;
                pastEndMinAltM = double.NaN;
                TerminalState? terminal = EscapingEnding.HoldEnding(rec);
                string clearOrbitEvidence = null;
                bool fliesOn = FarWatchGapDecisions.EndsWithVesselFlyingOn(terminal);
                bool unfinishedOnClearOrbit = fliesOn
                    && ParsekPlaybackPolicy.EndsUnfinishedOnClearOrbit(rec, out clearOrbitEvidence);
                FarWatchEndSpawnHold hold = FarWatchGapDecisions.ChoosePastEndHold(terminal, unfinishedOnClearOrbit);
                if (fliesOn)
                    ParsekLog.Info(Tag, string.Format(ic,
                        "past-end hold of an unfinished recording: onClearOrbit={0} rec=#{1} id={2} evidence={3}",
                        unfinishedOnClearOrbit, index, rec.RecordingId, clearOrbitEvidence ?? "(none)"));
                pastEndHold = hold;
                FarWatchPastEndHoldSpot spot = FarWatchGapDecisions.ChoosePastEndHoldSpot(hold, droneFollowWritten);
                if (hold == FarWatchEndSpawnHold.BodyFixed)
                {
                    if (spot != FarWatchPastEndHoldSpot.AtTheGhost || !TryPlacePastEndHoldAtGhost(index, rec))
                        SetHoldPoint(drone.mainBody, drone.GetWorldPos3D());
                }
                else
                {
                    surfaceHeld = false;
                    holdBody = drone.mainBody;
                }
                ParsekLog.Info(Tag, FarWatchGapDecisions.FormatPastEndHoldLine(hold, terminal, index,
                    rec.RecordingId, playbackUT, rec.EndUT, drone.mainBody.bodyName));
                if (hold == FarWatchEndSpawnHold.Inertial
                    && FarWatchGapDecisions.KeepsDroneAtRewatchEnd(rewatch, RewatchSession.State == RewatchState.Ending))
                    ParsekLog.Info(DroneTag, string.Format(ic,
                        "drone kept on its last follow orbit past the end: the rewatch is ending, no end-orbit placement (the camera stays where it is) rec=#{0} id={1} playbackUT={2:F2}",
                        index, rec.RecordingId, playbackUT));
                else if (hold == FarWatchEndSpawnHold.Inertial && (loopWentOn || host.IsLoopUnitMemberForFarWatch(index)))
                    KeepDroneOnDrawnOrbit(index, rec, playbackUT);
                else
                    PlaceDroneOnEndOrbit("past-end", index, rec, hold, playbackUT);
            }
            if (surfaceHeld)
                WriteHoldPoint();
            NotePastEndHoldTick();
        }

        /// <summary>
        /// A body-fixed past-end hold of a recording the drone never followed
        /// (<see cref="FarWatchGapDecisions.ChoosePastEndHoldSpot"/>): the drone goes
        /// <see cref="CameraDrone.SpawnOffsetMeters"/> straight above the ghost, read from its
        /// drawn pose, else from the trajectory at the follow's last authored UT, and holds there.
        /// False when no ghost position or body resolves (the caller holds where the drone stands).
        /// </summary>
        private bool TryPlacePastEndHoldAtGhost(int index, Recording rec)
        {
            Vector3d ghost;
            Quaternion ignored;
            string source = "drawn";
            double endUT = FollowEndUT(rec);
            bool resolved = host.TryGetWatchedGhostRootPoseForFarWatch(out ghost, out ignored);
            if (!resolved)
            {
                source = "trajectory";
                resolved = host.Positioner.TryResolvePlaybackWorldPosition(index, host.PlaybackTrajectoryForFarWatch(index, rec), null, endUT, out ghost, host.LaunchCutForFarWatch(index, rec));
            }
            CelestialBody body = null;
            if (resolved)
            {
                CelestialBody mainBody = FlightGlobals.getMainBody(ghost);
                string recordingBody = ResolveRecordingBodyName(host.PlaybackTrajectoryForFarWatch(index, rec), endUT);
                CelestialBody recordingCelestial = string.IsNullOrEmpty(recordingBody)
                    ? null : FlightGlobals.GetBodyByName(recordingBody);
                FarWatchFollowBodySource bodySource = FarWatchDecisions.ChooseFollowBodySource(
                    recordingBody, recordingCelestial != null, mainBody != null);
                body = bodySource == FarWatchFollowBodySource.Recording ? recordingCelestial
                    : bodySource == FarWatchFollowBodySource.MainBody ? mainBody : null;
            }
            if (body == null)
            {
                ParsekLog.Warn(DroneTag, string.Format(ic,
                    "past-end hold could not place the drone at the ghost rec=#{0} id={1} ghostResolved={2}; the drone holds where it stands",
                    index, rec.RecordingId ?? "(null)", resolved));
                return false;
            }
            double jump = (drone.GetWorldPos3D() - ghost).magnitude;
            // A degenerate placement leaves the hold unset, so the caller's fallback runs.
            surfaceHeld = false;
            PlaceDroneNear(body, ghost, Vector3d.zero, true, CameraDrone.SpawnOffsetMeters, "past-end-at-ghost");
            if (!surfaceHeld || holdBody != body)
                return false;
            ParsekLog.Info(DroneTag, FarWatchGapDecisions.FormatPastEndGhostPlacementLine(index, rec.RecordingId,
                source, body.bodyName, jump, CameraDrone.SpawnOffsetMeters));
            NoteShipPlace(body, ghost, rec.RecordingId);
            ghostEnvironment = WatchedShipReadings.EnvironmentAt(rec.TrackSections, endUT);
            return true;
        }

        /// <summary>One past-end hold tick: the lowest drone altitude of the hold is kept for its summary.</summary>
        private void NotePastEndHoldTick()
        {
            if (drone == null || drone.mainBody == null)
                return;
            pastEndHoldTicks++;
            double alt = drone.mainBody.GetAltitude(drone.GetWorldPos3D());
            if (double.IsNaN(pastEndMinAltM) || alt < pastEndMinAltM)
                pastEndMinAltM = alt;
        }

        /// <summary>The one summary line of a past-end hold that ends (released, end spawn, teardown).</summary>
        private void LogPastEndHoldSummary(string reason)
        {
            if (pastEndHeldRecordingId == null)
                return;
            double alt = drone != null && drone.mainBody != null
                ? drone.mainBody.GetAltitude(drone.GetWorldPos3D()) : double.NaN;
            ParsekLog.Info(Tag, FarWatchGapDecisions.FormatPastEndHoldSummaryLine(reason, pastEndHoldIndex,
                pastEndHeldRecordingId, pastEndHold, pastEndHoldTicks, pastEndMinAltM, alt,
                drone != null && drone.mainBody != null ? drone.mainBody.bodyName : null));
        }

        /// <summary>
        /// The watch clock is back inside a recording (a loop restart, a rewind, another recording
        /// followed): the hold ends and the velocity sample restarts, so the drone's move from the
        /// hold point back to the ghost is not taken as speed.
        /// </summary>
        private void ReleasePastEndHold(int index, Recording rec, double playbackUT)
        {
            LogPastEndHoldSummary("released");
            // A later past-end hold of the same recording (a loop restart, a jump back and
            // forward) places the drone on its end orbit again.
            endOrbitPlacedRecordingId = null;
            ParsekLog.Info(Tag, string.Format(ic,
                "follow resumed inside a recording after the past-end hold of id={0} rec=#{1} id={2} playbackUT={3:F2}; velocity sample restarts",
                pastEndHeldRecordingId, index, rec.RecordingId, playbackUT));
            pastEndHeldRecordingId = null;
            followSampled = false;
            followJumpPending = true;
            droneFollowWritten = false;
            prevBody = null;
            prevUT = double.NaN;
            invalidStreak = 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCountCore() => Time.frameCount;

        // ------------------------------------------------------------------ item 31, copy not drawn

        // Watch mode's cycle when it watches no copy of a loop.
        private const long WatchedCycleNone = -1;
        // The recording whose loop end the drone still holds at while no next copy is watched (null: none).
        private string loopEndHeldRecordingId;

        private int pendingMissionCopyRoot = -1;
        private string pendingMissionCopyId;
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
            loopEndHeldRecordingId = ghostRecordingId;
            var rows = PlaybackRows.All;
            pendingMissionCopyId = rootIndex >= 0 && rootIndex < rows.Count ? rows[rootIndex]?.RecordingId : null;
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
            var committed = PlaybackRows.All;
            // By id: the rows may have shifted since the hold ended.
            int root = WatchModeController.ResolveIndexById(pendingMissionCopyRoot, pendingMissionCopyId, committed).newIndex;
            pendingMissionCopyRoot = -1;
            if (root < 0 || root >= committed.Count || committed[root] == null)
                return;
            Recording rec = committed[root];
            double ut = Planetarium.GetUniversalTime();
            double loopUT = host.ResolveGhostPlaybackUTForFarWatch(root, rec, ut);
            // Between two launches the span clock is pinned at the span end, the last member's own
            // end UT, so the clock alone reads as inside its window while the engine hides every
            // member.
            bool betweenLaunches = host.IsMissionBetweenLaunchesForFarWatch(root, rec, ut);
            bool flying = FarWatchGapDecisions.IsCopyFlying(loopUT, rec.StartUT, rec.EndUT, betweenLaunches);
            Vector3d world = Vector3d.zero;
            bool resolved = flying && host.Positioner.TryResolvePlaybackWorldPosition(root, host.PlaybackTrajectoryForFarWatch(root, rec), null, loopUT, out world, host.LaunchCutForFarWatch(root, rec));
            CelestialBody body = resolved ? FlightGlobals.getMainBody(world) : null;
            bool onShipBody = ship != null && body != null && ship.mainBody == body;
            double dist = resolved && ship != null ? (world - ship.GetWorldPos3D()).magnitude : double.NaN;
            FarWatchMissionCopyStep step = FarWatchGapDecisions.DecideMissionCopyAfterHold(
                state == FarWatchState.Following && followGhost, flying, resolved, onShipBody, dist,
                resolved && FarWatchGroundView.Needs(onShipBody, ReadHeightOverGround(body, world), dist));
            ParsekLog.Info(Tag, string.Format(ic,
                "mission copy after the hold root=#{0} id={1} flying={2} onShipBody={3} distToShipKm={4} step={5} betweenLaunches={6} loopUT={7}",
                root, rec.RecordingId, flying, onShipBody,
                double.IsNaN(dist) ? "n/a" : (dist / 1000.0).ToString("F1", ic), step, betweenLaunches,
                loopUT.ToString("F2", ic)));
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
                    carriedMountedCamera = host.ReadMountedCameraForFarWatch(out carriedMountedFov);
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
                    loopEndHeldRecordingId = null;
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
            ParsekLog.VerboseRateLimited(DroneTag, "far-watch-attitude", ic,
                $"drone attitude written rec=#{index} referenceTransformErrDeg={err:F2}",
                TickSummaryIntervalSeconds);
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
            endSpawnPending = false;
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
