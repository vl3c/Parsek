using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Mission Rewatch on the far watch (docs/dev/design-mission-rewatch.md 5.4): the rewatch
    /// flight starts with the camera drone as the active vessel and no player ship, so the far
    /// watch adopts it straight into Following, never hands back, and every end request leaves
    /// the rewatch (through <see cref="RewatchHooks"/>) instead.
    /// </summary>
    // [ERS-exempt] The rewatched root is adopted by its committed-list index, the index space
    // WatchModeController and the playback engine key on (as FarWatchController.cs).
    internal sealed partial class FarWatchController
    {
        private bool rewatch;
        // The rewatch's root, followed from the first frame: before its ghost exists (or before
        // the drone's first follow write moved it to the ghost) watch mode is entered by the
        // per-frame retry in UpdateRewatchFollowingEntry.
        private int rewatchRootIndex = -1;

        internal bool IsRewatch => rewatch;

        /// <summary>The recording the far watch follows (it moves with the chain-seam hand-over), or null.</summary>
        internal string FollowedRecordingId => ghostRecordingId;

        /// <summary>
        /// The mission-only rule (design-mission-rewatch.md 2, owner ruling 2026-12-01 15:53Z):
        /// in a rewatch only a recording of the rewatched mission can be watched; outside one
        /// every recording passes.
        /// </summary>
        internal bool IsRewatchMemberIndex(int index)
        {
            if (!rewatch)
                return true;
            var committed = RecordingStore.CommittedRecordings;
            Recording rec = index >= 0 && index < committed.Count ? committed[index] : null;
            return RewatchMissionOnly.IsMember(RewatchHooks.CallVisitMissionTreeId(), rec != null ? rec.TreeId : null);
        }

        /// <summary>The drone's body in a rewatch (the drone stands at the watched ghost), else null.</summary>
        internal CelestialBody RewatchDroneBody => rewatch && drone != null ? drone.mainBody : null;

        // Stock's map Tab / Shift-Tab focus cycling (PlanetariumCamera.TabSwitchTargets) is off for
        // the visit (owner ruling 2026-12-01 18:14Z): W is the rewatch's cycle. Restored at the end.
        private bool tabSwitchSaved;
        private bool tabSwitchSavedValue;

        private void DisableMapTabCycling()
        {
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            if (cam == null)
            {
                ParsekLog.Warn(RewatchDecisions.Tag, "Map Tab cycling not turned off: no map camera");
                return;
            }
            if (!tabSwitchSaved)
            {
                tabSwitchSaved = true;
                tabSwitchSavedValue = cam.TabSwitchTargets;
            }
            cam.TabSwitchTargets = false;
            ParsekLog.Info(RewatchDecisions.Tag, "Map Tab focus cycling off for the visit (was "
                + (tabSwitchSavedValue ? "on" : "off") + "): W steps between the mission's vessels");
        }

        private void RestoreMapTabCycling()
        {
            if (!tabSwitchSaved)
                return;
            tabSwitchSaved = false;
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            if (cam != null)
                cam.TabSwitchTargets = tabSwitchSavedValue;
            ParsekLog.Verbose(RewatchDecisions.Tag, "Map Tab focus cycling restored to "
                + (tabSwitchSavedValue ? "on" : "off") + (cam == null ? " (no map camera left)" : ""));
        }

        /// <summary>The slot is the rewatched root (its ghost is held at its first point before its start).</summary>
        internal bool IsRewatchRootIndex(int index)
        {
            return rewatch && rewatchRootIndex >= 0 && index == rewatchRootIndex;
        }

        /// <summary>
        /// Adopts the rewatch flight's drone (5.4, trigger RewatchAdopt, Idle -> Following): no
        /// ship, no hand-over out, no ship camera capture; the input lock is set (quicksave and
        /// quickload included) and the staging stack hidden; the autosave loop is stopped as a
        /// far watch stops it. Watch mode on the root is entered by the per-frame retry once the
        /// root's ghost exists and the drone stands at it.
        /// </summary>
        internal bool AdoptRewatchDrone(Vessel droneVessel, int rootIndex, out string refusal)
        {
            refusal = null;
            if (state != FarWatchState.Idle)
            {
                refusal = "far-watch-not-idle";
                return false;
            }
            if (droneVessel == null)
            {
                refusal = "no-drone";
                return false;
            }
            var committed = RecordingStore.CommittedRecordings;
            if (rootIndex < 0 || rootIndex >= committed.Count || committed[rootIndex] == null)
            {
                refusal = "root-unknown";
                return false;
            }
            if (!FarWatchTransitions.TryTransition(state, FarWatchTrigger.RewatchAdopt, out FarWatchState _))
            {
                refusal = "transition-refused";
                return false;
            }
            ResetPerWatchState();
            drone = droneVessel;
            ship = null;
            shipName = null;
            ghostIndex = rootIndex;
            ghostRecordingId = committed[rootIndex].RecordingId;
            followGhost = true;
            endReason = FarWatchEndReason.None;
            rewatch = true;
            rewatchRootIndex = rootIndex;
            switchedOut = true;
            surfaceHeld = false;
            holdBody = droneVessel.mainBody;
            pendingWatchEntryIndex = rootIndex;
            pendingWatchEntryReady = false;
            Transition(FarWatchTrigger.RewatchAdopt, FarWatchEndReason.None);
            StopAutosave();
            SetInputLock();
            CloseOpenPartMenusForRewatch("rewatch-adopt");
            try
            {
                droneVessel.DetachPatchedConicsSolver();
            }
            catch (System.Exception ex)
            {
                ParsekLog.Warn(DroneTag, "DetachPatchedConicsSolver threw " + ex.GetType().Name);
            }
            CameraDrone.MakeInert(droneVessel, "rewatch-adopt");
            DisableMapTabCycling();
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "rewatch drone adopted pid={0} rec=#{1} id={2}", droneVessel.persistentId, rootIndex,
                ghostRecordingId ?? "(null)"));
            return true;
        }

        /// <summary>
        /// The visit's interaction lock (design-mission-rewatch.md 15): any part menu still open
        /// when the drone is adopted is closed once (stock's <c>Deselect(true)</c>: every unpinned
        /// window and the resource menus); from here on the <c>SelectPart</c> prefix opens none.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void CloseOpenPartMenusForRewatch(string why)
        {
            try
            {
                UIPartActionController upac = UIPartActionController.Instance;
                if (upac == null)
                {
                    ParsekLog.Verbose(RewatchDecisions.Tag, "Interaction lock: no part menu controller at " + why);
                    return;
                }
                int open = upac.windows != null ? upac.windows.Count : 0;
                upac.Deselect(true);
                int left = upac.windows != null ? upac.windows.Count : 0;
                ParsekLog.Info(RewatchDecisions.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Interaction lock: part menus closed at {0} open={1} left={2}", why, open, left));
            }
            catch (System.Exception ex)
            {
                ParsekLog.Warn(RewatchDecisions.Tag, "Interaction lock: closing part menus at " + why
                    + " threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// The rewatch's watch-mode entry (5.4): retried every frame until the root's ghost
        /// exists and the drone's first follow write stood it at the ghost, never the direct far
        /// start's one-shot end. True when this frame belonged to the rewatch entry.
        /// </summary>
        private bool UpdateRewatchFollowingEntry()
        {
            if (!rewatch || pendingWatchEntryIndex < 0)
                return false;
            int idx = pendingWatchEntryIndex;
            if (!pendingWatchEntryReady || !host.HasActiveGhost(idx))
                return true;
            host.EnterWatchModeForFarWatch(idx);
            bool ok = host.IsWatchingGhost && host.WatchedRecordingIndex == idx;
            if (!ok)
            {
                ParsekLog.VerboseRateLimited(Tag, "rewatch-entry-retry",
                    "rewatch watch-mode entry not taken yet rec=#" + idx.ToString(CultureInfo.InvariantCulture)
                    + "; retrying next frame", 2.0);
                return true;
            }
            pendingWatchEntryIndex = -1;
            pendingWatchEntryReady = false;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "rewatch entered watch mode rec=#{0} id={1}", idx, ghostRecordingId ?? "(null)"));
            host.RequestWatchMapFocusForFarWatch();
            RestoreSwitchCamera();
            ApplyRewatchPadFraming();
            return true;
        }

        /// <summary>
        /// The rewatch's first view (design-mission-rewatch.md 11.18): stock's own pad framing
        /// (<see cref="RewatchEntryView"/>: FlightCamera's start distance, pitch and heading in the
        /// surface-north frame it gives a landed vessel) around the root's ghost, written in the
        /// frame stock reads for the drone with stock's frame blend skipped (the drone's AUTO mode
        /// changed from ORBITAL on its parking orbit to FREE at the pad). The curtain lifts a few
        /// frames after this write; a check line reads back the view stock placed.
        /// </summary>
        private void ApplyRewatchPadFraming()
        {
            rewatchPadFramed = true;
            rewatchPadFramedFrame = ReadFrameCountCore();
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null)
            {
                ParsekLog.Warn(CameraTag, "rewatch pad framing skipped: no flight camera");
                return;
            }
            Vector3 horizonDir = RewatchEntryView.StockPadHorizonDirection();
            float beforePitch = cam.camPitch, beforeHdg = cam.camHdg;
            Transform pivot = cam.GetPivot();
            FarWatchCameraFrame frame = FarWatchCameraFrame.Unsupported;
            string autoMode = "none";
            float p = 0f, h = 0f, d = 0f;
            bool applied = false;
            Vector3 up, north, east;
            if (pivot != null && drone != null && TryHorizonAt(pivot.position, out up, out north, out east))
            {
                Vector3 offset = FarWatchCameraCarry.FromHorizon(horizonDir, up, north, east)
                    * RewatchEntryView.StockPadDistanceMeters;
                applied = TryWriteCarriedView(cam, drone, offset, out frame, out autoMode, out p, out h, out d);
            }
            float hp, hh;
            FarWatchCameraCarry.HorizonAngles(horizonDir, out hp, out hh);
            ParsekLog.Info(CameraTag, FarWatchCameraCarry.FormatCarryLine("rewatch-pad", cam.mode.ToString(), autoMode,
                frame, host.WatchCameraModeNameForFarWatch, beforePitch, beforeHdg, p, h,
                applied ? d : RewatchEntryView.StockPadDistanceMeters, hp, hh, applied)
                + " stockPadPitchRad=0.2 stockPadHdgRad=0.3");
            if (applied)
                ArmCameraCheck("rewatch-pad", horizonDir);
        }

        // ------------------------------------------------------------------ entry curtain

        // Per flight scene (one controller per ParsekFlight): up from the visit's first frame
        // until the pad framing is on screen, never raised again once lifted.
        private bool curtainRaised;
        private bool curtainLifted;
        private bool curtainDrawn;
        private float curtainRaisedRealTime;
        private bool rewatchPadFramed;
        private int rewatchPadFramedFrame;

        /// <summary>
        /// Every frame, ahead of the far watch's own update: raises the curtain on the visit's
        /// flight scene, lifts it once the pad framing is on screen (or the visit ended, or the
        /// bound passed). Lifted once, it stays down for the rest of the scene.
        /// </summary>
        private void UpdateRewatchCurtain()
        {
            if (curtainLifted)
            {
                curtainDrawn = false;
                return;
            }
            bool visit = RewatchEntryView.IsVisitFlightState(RewatchSession.State);
            if (!curtainRaised && !visit)
            {
                curtainDrawn = false;
                return;
            }
            float now = Time.realtimeSinceStartup;
            int framesSinceFramed = rewatchPadFramed ? ReadFrameCountCore() - rewatchPadFramedFrame : 0;
            double secondsRaised = curtainRaised ? now - curtainRaisedRealTime : 0.0;
            RewatchCurtainAction action = RewatchEntryView.Decide(curtainRaised, curtainLifted, visit,
                rewatchPadFramed, framesSinceFramed, secondsRaised);
            switch (action)
            {
                case RewatchCurtainAction.Raise:
                    curtainRaised = true;
                    curtainRaisedRealTime = now;
                    ParsekLog.Info(Tag, "rewatch entry curtain raised state=" + RewatchSession.State
                        + ": the view stays black until the pad framing is on screen");
                    break;
                case RewatchCurtainAction.LiftFramed:
                case RewatchCurtainAction.LiftLeft:
                case RewatchCurtainAction.LiftTimeout:
                    curtainRaised = false;
                    curtainLifted = true;
                    string line = RewatchEntryView.FormatLiftLine(action, secondsRaised, framesSinceFramed);
                    if (action == RewatchCurtainAction.LiftTimeout)
                        ParsekLog.Warn(Tag, line);
                    else
                        ParsekLog.Info(Tag, line);
                    break;
            }
            curtainDrawn = RewatchEntryView.IsDrawn(action);
        }

        /// <summary>The entry curtain is up this frame (the Watching box waits under it).</summary>
        internal bool IsRewatchCurtainDrawn => curtainDrawn;

        /// <summary>ParsekFlight.OnGUI: the curtain, a black screen over the 3D view, while it is up.</summary>
        internal void DrawRewatchCurtain()
        {
            if (!curtainDrawn)
                return;
            Event e = Event.current;
            if (e == null || e.type != EventType.Repaint)
                return;
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.blackTexture,
                ScaleMode.StretchToFill, false);
        }

        /// <summary>
        /// The playback UT the drone reads in a rewatch: before the root's start it is held at
        /// the root's first point (the countdown on the pad, owner ruling 2026-12-01).
        /// </summary>
        private double ClampRewatchPlaybackUT(int index, double playbackUT, IPlaybackTrajectory traj)
        {
            if (!rewatch || index != rewatchRootIndex || traj == null)
                return playbackUT;
            return RewatchDecisions.ClampToMemberStart(true, playbackUT,
                GhostPlaybackEngine.ResolveGhostActivationStartUT(traj));
        }

        /// <summary>
        /// Every end request of a rewatch's far watch (5.4): there is no ship to hand back to,
        /// so the request goes to the rewatch session, which starts its Ending countdown (the
        /// mission's end) or leaves from its own next Update; the far watch stays in
        /// Following and keeps the camera where it holds it. A switch request is refused instead
        /// (no vessel switch in a rewatch, design 2).
        /// </summary>
        private void HandleRewatchEnd(FarWatchEndReason reason)
        {
            bool repeat = endReason == reason;
            endReason = reason;
            RewatchLeaveReason leave = RewatchDecisions.LeaveReasonForFarWatchEnd(reason);
            string line = string.Format(CultureInfo.InvariantCulture,
                "rewatch far watch end reason={0} rec={1}: ending the rewatch ({2})",
                reason, ghostRecordingId ?? "(null)", leave);
            // A lost watch target asks again every frame while the countdown runs.
            if (repeat && reason != FarWatchEndReason.PlayerStop)
                ParsekLog.VerboseRateLimited(Tag, "rewatch-end-repeat-" + reason, line, 2.0);
            else
                ParsekLog.Info(Tag, line);
            RewatchHooks.CallLeave(leave);
        }

        // The target the lost-target hold last logged for (one Info line per lost target).
        private string rewatchLostTargetHeldId;

        /// <summary>
        /// A rewatch tick with no follow target (the watched ghost is gone, or watch mode lost it,
        /// while the session counts down; design-mission-rewatch.md 11.21): keep the drone at its
        /// hold point the way the far watch's own hold does (<see cref="WriteHoldPoint"/>), so the
        /// camera never falls with a free drone during the countdown. A drone whose own orbit clears
        /// the body cannot fall: it coasts on.
        /// </summary>
        private void HoldRewatchDroneWithoutTarget(string why)
        {
            bool inertial = pastEndHeldRecordingId != null && pastEndHold == FarWatchEndSpawnHold.Inertial;
            FarWatchLostTargetHold step = FarWatchGapDecisions.DecideRewatchLostTargetHold(rewatch,
                drone != null && drone.mainBody != null && !destroyingDrone, surfaceHeld, inertial,
                IsDroneOnClearOrbit());
            if (step == FarWatchLostTargetHold.None)
            {
                if (rewatch && drone != null && !destroyingDrone && rewatchLostTargetHeldId != ghostRecordingId)
                {
                    rewatchLostTargetHeldId = ghostRecordingId;
                    ParsekLog.Info(DroneTag, string.Format(CultureInfo.InvariantCulture,
                        "rewatch drone held with no follow target why={0} rec={1} hold=coast body={2} altM={3:F0} pastEndHold={4} session={5}",
                        why, ghostRecordingId ?? "(null)", drone.mainBody != null ? drone.mainBody.bodyName : "(none)",
                        drone.mainBody != null ? drone.mainBody.GetAltitude(drone.GetWorldPos3D()) : double.NaN,
                        inertial, RewatchSession.State));
                }
                return;
            }
            bool set = step == FarWatchLostTargetHold.SetAndWriteHold;
            if (set)
                SetHoldPoint(drone.mainBody, drone.GetWorldPos3D());
            WriteHoldPoint();
            if (set || rewatchLostTargetHeldId != ghostRecordingId)
            {
                rewatchLostTargetHeldId = ghostRecordingId;
                ParsekLog.Info(DroneTag, string.Format(CultureInfo.InvariantCulture,
                    "rewatch drone held with no follow target why={0} rec={1} hold={2} body={3} altM={4:F0} session={5}",
                    why, ghostRecordingId ?? "(null)", set ? "new-at-drone" : "kept",
                    holdBody != null ? holdBody.bodyName : "(none)", holdAlt, RewatchSession.State));
            }
        }

        /// <summary>The scene exit and the controller's teardown end the rewatch role with the watch.</summary>
        private void ClearRewatch()
        {
            RestoreMapTabCycling();
            rewatch = false;
            rewatchRootIndex = -1;
            rewatchLostTargetHeldId = null;
        }
    }
}
