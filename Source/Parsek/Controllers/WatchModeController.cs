using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using KSP.UI.Screens.Mapview;
using UnityEngine;

namespace Parsek
{
    internal enum WatchCameraMode { Free, HorizonLocked }

    /// <summary>Where a captured watch camera state is read from (live, the last flight view, or none).</summary>
    internal enum WatchCameraCaptureSource { Live, LastFlightView, None }
    internal enum HorizonForwardSource
    {
        ProjectedVelocity,
        LastForwardFallback,
        ArbitraryPerpendicularFallback,
        /// <summary>No usable velocity and no last forward: stock's surface north (FoRModes.SRF_NORTH).</summary>
        StationaryNorth
    }

    internal enum OverlapBridgeRetargetState
    {
        None = 0,
        KeepBridge = 1,
        RetargetToPrimary = 2,
        ExitWatch = 3,
    }

    internal struct WatchCameraTransitionState
    {
        public float Distance;
        public float Pitch;
        public float Heading;
        public WatchCameraMode Mode;
        public bool UserModeOverride;
        public bool HasTargetRotation;
        public Quaternion TargetRotation;
        public bool HasWorldOrbitDirection;
        public Vector3 WorldOrbitDirection;
    }

    /// <summary>
    /// Owns camera-follow (watch mode) state and methods.
    /// Extracted from ParsekFlight to isolate watch-mode lifecycle.
    /// Watch mode locks the flight camera onto a ghost vessel, tracking it
    /// through loop/overlap cycle transitions, and restoring the camera
    /// to the active vessel on exit.
    /// </summary>
    // [ERS-exempt — Phase 3] WatchModeController tracks watchedRecordingIndex /
    // lineageProtectionRecordingIndex as indices into PlaybackRows.All (the raw committed list,
    // then the rows of further ships of looped flights) and passes that list to
    // GhostPlaybackLogic helpers that bounds-check against the same index space. Only the
    // rewatch-only readers stay on RecordingStore.CommittedRecordings: a rewatch plays no ship
    // rows. Routing through EffectiveState.ComputeERS() here would de-align indices and break
    // camera lineage protection across warp and chain transitions.
    // TODO(phase 6+): migrate WatchModeController to recording-id-keyed lineage tracking.
    internal partial class WatchModeController
    {
        private readonly ParsekFlight host;
        private bool exitingForWatchSwitch;

        internal const string WatchModeLockId = "ParsekWatch";
        // PITCH is in the mask so W (and S, the stock pitch-up key) cannot act
        // on the unattended active vessel while the player is observing a
        // ghost. W is repurposed to cycle through watchable ghosts; reading the
        // raw keypress via `Input.GetKeyDown` is unaffected by the lock.
        // Blocking S as well is intentional: the input lock is axis-granular,
        // not key-granular, and pitch-up on an unattended vessel is the same
        // unattended-flight hazard the rest of the mask already mitigates.
        // The wheels are in it for the same keys: stock binds W / S to the wheel
        // throttle and A / D to the wheel steering too, so W drove a parked rover
        // off. THROTTLE_CUT_MAX is Z / X, which stock reads apart from THROTTLE.
        internal const ControlTypes WatchModeLockMask =
            ControlTypes.STAGING | ControlTypes.THROTTLE | ControlTypes.THROTTLE_CUT_MAX |
            ControlTypes.WHEEL_THROTTLE | ControlTypes.WHEEL_STEER |
            ControlTypes.VESSEL_SWITCHING | ControlTypes.EVA_INPUT |
            ControlTypes.CAMERAMODES | ControlTypes.PITCH;
        // The near watch reaches 50 km (V, 2027-01-01; 200 km before), where the far watch takes over.
        // Exit adds a 5km hysteresis band: a target that transfers/rebuilds near the cutoff
        // does not enter and leave watch on the same frame, and a far watch that is refused for a
        // moment only (a pending window) is asked again.
        internal const float WatchEnterCutoffMeters = (float)FarWatchDecisions.NearWatchRangeMeters;
        internal const float WatchExitCutoffMeters = WatchEnterCutoffMeters + 5_000f;
        // Debounce: require this many consecutive frames over the exit cutoff
        // before actually exiting watch mode. Suppresses single-frame
        // false-positive trips caused by a stale cached distance computed
        // across a FloatingOrigin / Krakensbane frame seam during time warp.
        // Repro: logs/2026-04-27_1902/KSP.log line 208360 — cached 786169m
        // tripped the cutoff while the rendered ghost transform was ~81km
        // from the active vessel and a 90 ms-earlier sibling correctly
        // logged dist=80568m. Mirrors the existing `watchNoTargetFrames`
        // safety-net pattern for the no-camera-target path.
        internal const int WatchExitCutoffDebounceFrames = 3;
        /// <summary>Real seconds a watched ghost may have no readable distance before that counts as far
        /// (as long as the view waits for a kerbal's next ghost).</summary>
        internal const float UnreadDistanceWaitSeconds = KerbalFollowWaitSeconds;
        // Consecutive frames a watch session may spend with NO usable camera target
        // before it exits. Shared by both causes (ghost state / camera pivot gone, and
        // KSP-side FlightCamera infrastructure gone) via ClassifyWatchTargetLoss.
        // WATCH-LOOPED-PARK-TARGET-LOSS-NRE-STORM: the infrastructure cause used to be
        // uncounted, so a session could stay armed with nothing bound for the rest of
        // the scene (V15M measured ~86 such frames).
        internal const int WatchNoTargetExitFrames = 3;
        // Watch-mode tunables (entry camera defaults, pending-bridge budget) live
        // in ParsekConfig.cs under WatchMode.*. WatchModeLockId / WatchModeLockMask
        // are KSP ControlLocks identifiers and stay local.

        // Camera follow state — transient, never serialized
        private int watchedRecordingIndex = -1;       // -1 = not watching
        private string watchedRecordingId;             // stable across index shifts
        private string watchedIdentityGuid;            // launch guid of the vessel the session started on; kept across auto-follow
        private float watchStartTime;                  // Time.time when watch mode was entered
        private long watchedOverlapCycleIndex = -1;    // which overlap cycle the camera is following (-1 = ready for next, -2 = holding after explosion)
        private double overlapRetargetAfterUT = -1;    // delay re-target after watched cycle explodes
        private float missionHoldWaited;               // unpaused real seconds a due hold has found no mission copy to move to
        private GameObject overlapCameraAnchor;        // temp anchor so FlightCamera doesn't reference destroyed ghost
        private GameObject watchCycleBridgeAnchor;     // temp anchor parked at the watched ghost's last pose while the engine rebuilds it (loop-unit cycle change)
        private int overlapBridgeLastRetryFrame = -1;  // prevent double-counting bridge retries within one frame
        private Vessel savedCameraVessel;
        private float savedCameraDistance;
        private float savedCameraPitch;
        private float savedCameraHeading;
        private float watchEndHoldUntilRealTime = -1;  // non-looped end hold timer
        private float watchEndHoldMaxRealTime = -1;
        // The hold found a next ghost that had no mesh yet; when that ghost goes away the hold is
        // cut to LostTargetHoldSeconds instead of running out its deferred-transfer length.
        private bool watchEndHoldWaitsForTarget;
        internal const float LostTargetHoldSeconds = 3f;
        private double watchEndHoldPendingActivationUT = double.NaN;
        private int lineageProtectionRecordingIndex = -1; // post-watch debris visibility root
        private string lineageProtectionRecordingId;
        private double lineageProtectionUntilUT = double.NaN;
        private float savedPivotSharpness = 0.5f;
        private int watchNoTargetFrames;               // consecutive frames with no valid camera target (safety net)
        private float watchDistanceUnreadSinceReal = -1f; // real time the watched ghost's distance went unread, or -1
        private int watchCutoffConsecutiveFrames;      // consecutive frames the cached cutoff has tripped (debounce)
        private string watchCycleCursorRecordingId;    // W-key rotation cursor; persists across cycle presses and switching ExitWatchMode, cleared on full exit

        // Horizon-locked camera mode state
        private WatchCameraMode currentCameraMode = WatchCameraMode.Free;
        private bool userModeOverride;  // true when user pressed toggle; cleared on EnterWatchMode
        private bool suppressAutoModeAfterChainTransfer;
        // The automatic mode switch by stock's rule (WatchCameraOrbitSwitch): the watched
        // ghost's orbit class last frame and the body it was read on. Kept across chain
        // transfers; a new watch or a body change reads it afresh.
        private WatchOrbitClass watchOrbitClass;
        // An ordinary class change waiting out WatchCameraOrbitSwitch.HoldSeconds.
        private WatchOrbitClassHold watchOrbitClassHold;
        private bool watchOrbitModeCheckPending;
        // Set by the far watch's hand-back carry: the same ghost keeps being watched, so the
        // first reading of the resumed near watch keeps the carried mode (no class change).
        private bool watchOrbitFirstReadingKeepsMode;
        // A fresh watch entered before the ghost's class could be read: the first reading places
        // the entry framing in the mode it asks for, with no ease (nothing was set yet).
        private bool watchEntryClassUnread;
        // The watch was moved to another ship ([ ], a jump, W) and that ghost's class is not read yet.
        private bool watchStepFirstReading;
        private int watchStepFrame; // the frame of that switch
        private int watchEntryUnreadFrames; // watch frames the reading above has been missing
        private string watchOrbitClassBody;
        private bool hasRememberedFreeCameraState;
        private WatchCameraTransitionState rememberedFreeCameraState;
        private bool hasRememberedHorizonLockedCameraState;
        private WatchCameraTransitionState rememberedHorizonLockedCameraState;

        // Lazy-initialized GUI styles for the watch mode overlay
        private GUIStyle watchOverlayStyle;
        private GUIStyle watchOverlayHintStyle;
        // Position, drag and click block of the Watching box (WatchOverlayBox).
        private readonly WatchOverlayBox overlayBox = new WatchOverlayBox();
        private string lastLoggedWatchTargetMismatch;
        private string lastLoggedWatchFocusKey;
        private (string recordingId, long cycle, string body, WatchCameraMode mode, string velocityFrame,
            HorizonForwardSource source, string alignment)? lastLoggedHorizonVectorKey;
        // The horizon proxy's shown forward and its eased turn (WatchHorizonEase), with the ghost
        // state and camera mode it belongs to: another of either snaps instead of easing.
        private WatchHorizonEaseState horizonEase;
        private GhostPlaybackState horizonEaseOwner;
        private WatchCameraMode horizonEaseMode;
        private HorizonForwardSource horizonEaseLastSource;
        private long horizonEaseLoopCycle;
        private int horizonEasePlaybackIndex;
        private bool lastMapViewEnabled;
        private bool pendingMapFocusRestore;
        internal bool ensureGhostOrbitRenderersAttempted;

        internal WatchModeController(ParsekFlight host)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
        }

        // === Properties for external callers ===

        internal bool IsWatchingGhost => watchedRecordingIndex >= 0;
        internal int WatchedRecordingIndex => watchedRecordingIndex;

        /// <summary>True while the watch's end hold keeps the watched ghost past its end.</summary>
        internal bool IsInWatchEndHold =>
            watchEndHoldUntilRealTime > 0 || !double.IsNaN(watchEndHoldPendingActivationUT);
        /// <summary>Launch guid of the vessel the current watch session started on (null = unknown or not watching).</summary>
        internal string WatchedIdentityGuid => watchedIdentityGuid;
        internal int WatchProtectionRecordingIndex => ResolveWatchProtectionRecordingIndex();
        internal long WatchedLoopCycleIndex => watchedOverlapCycleIndex;
        internal void ExitWatchModePreservingLineage(bool skipCameraRestore = false, string endReason = null) =>
            ExitWatchMode(skipCameraRestore, preserveLineageProtection: true, endReason: endReason);

        private int ResolveWatchProtectionRecordingIndex()
        {
            if (watchedRecordingIndex >= 0)
                return watchedRecordingIndex;

            RefreshLineageProtection();
            return lineageProtectionRecordingIndex;
        }

        private void RefreshLineageProtection()
        {
            if (lineageProtectionRecordingIndex < 0)
                return;

            if (Planetarium.fetch != null
                && !double.IsNaN(lineageProtectionUntilUT)
                && Planetarium.GetUniversalTime() > lineageProtectionUntilUT)
            {
                ClearLineageProtection(
                    $"Lineage protection expired for recording #{lineageProtectionRecordingIndex} at UT {lineageProtectionUntilUT:F1}");
            }
        }

        private void ClearLineageProtection(string logMessage = null)
        {
            if (!string.IsNullOrEmpty(logMessage))
                ParsekLog.Info("CameraFollow", logMessage);

            lineageProtectionRecordingIndex = -1;
            lineageProtectionRecordingId = null;
            lineageProtectionUntilUT = double.NaN;
        }

        private void PreserveLineageProtectionOnExit()
        {
            var committed = PlaybackRows.All;
            if (watchedRecordingIndex < 0 || watchedRecordingIndex >= committed.Count)
            {
                ClearLineageProtection();
                return;
            }

            double currentUT = Planetarium.fetch != null
                ? Planetarium.GetUniversalTime()
                : committed[watchedRecordingIndex].EndUT;
            double protectionUntilUT = GhostPlaybackLogic.ComputeWatchLineageProtectionUntilUT(
                committed,
                RecordingStore.CommittedTrees,
                watchedRecordingIndex,
                currentUT);

            if (double.IsNaN(protectionUntilUT) || protectionUntilUT < currentUT)
            {
                ClearLineageProtection();
                return;
            }

            lineageProtectionRecordingIndex = watchedRecordingIndex;
            lineageProtectionRecordingId = committed[watchedRecordingIndex].RecordingId;
            lineageProtectionUntilUT = protectionUntilUT;
            ParsekLog.Info("CameraFollow",
                $"Retaining watched-lineage debris protection for #{watchedRecordingIndex} " +
                $"\"{committed[watchedRecordingIndex].VesselName}\" until UT {protectionUntilUT:F1}");
        }

        private void DestroyOverlapCameraAnchor(string context = null)
        {
            GameObject anchor = overlapCameraAnchor;
            overlapCameraAnchor = null;
            // The camera is moved off first: stock parents its pivot under a Transform target,
            // so destroying the anchor with the camera on it destroys the camera (FW-14).
            DestroyCameraAnchorObject(anchor, WatchCameraDoomedKind.HoldAnchor, context ?? "overlap-anchor-destroy");
        }

        private void DestroyWatchCycleBridgeAnchor()
        {
            GameObject bridge = watchCycleBridgeAnchor;
            watchCycleBridgeAnchor = null;
            DestroyCameraAnchorObject(bridge, WatchCameraDoomedKind.CycleBridge, "cycle-bridge-destroy");
        }

        /// <summary>
        /// Resolves the loop-cycle bridge anchor on the per-frame Continue path.
        ///
        /// <para>"Retired as soon as something rebinds" is only true if something DOES rebind.
        /// The measured V15M case rebinds through <see cref="FindWatchedGhostState"/>'s
        /// tracked-cycle-not-found fallback - but a destroy + respawn inside the safety-net
        /// budget that does NOT change the cycle index (the non-loop
        /// <c>watchedOverlapCycleIndex &lt; 0</c> branch; reachable through the
        /// before-activation-start and loop-schedule-unresolvable destroys) never enters that
        /// fallback, so the camera would sit on the static anchor for the rest of the session:
        /// HorizonLocked silently frozen, <see cref="LogWatchTargetMismatch"/> warning forever
        /// and repairing nothing. So this REBINDS as well as releases, which makes the
        /// contract self-enforcing rather than dependent on some other path firing.</para>
        ///
        /// <para>It never destroys an anchor the camera is still pointing at, so it cannot
        /// recreate the dangling-target hazard the bridge exists to prevent.</para>
        /// </summary>
        private void ResolveWatchCycleBridgeAnchor(FlightCamera flightCamera, GhostPlaybackState state)
        {
            if (!IsUnityObjectAvailable(watchCycleBridgeAnchor))
            {
                watchCycleBridgeAnchor = null;
                return;
            }
            if (flightCamera == null)
                return;

            bool cameraOnBridge = flightCamera.Target == watchCycleBridgeAnchor.transform;
            switch (ClassifyWatchCycleBridgeDisposition(
                        hasBridgeAnchor: true,
                        cameraBoundToBridge: cameraOnBridge,
                        replacementTargetUsable: CanCameraRideGhost(state)))
            {
                case WatchCycleBridgeDisposition.Release:
                    ParsekLog.Verbose("CameraFollow",
                        $"Watch cycle bridge released: rec=#{watchedRecordingIndex} " +
                        $"id={watchedRecordingId ?? "null"} cycle={watchedOverlapCycleIndex} " +
                        $"(camera rebound to '{flightCamera.Target?.name ?? "null"}')");
                    DestroyWatchCycleBridgeAnchor();
                    return;

                case WatchCycleBridgeDisposition.RebindThenRelease:
                    // DEAD SAFETY NET, not a designed retry loop: this method is only called
                    // from UpdateWatchCamera's Continue path, which by construction means the
                    // camera infrastructure resolved AND state.cameraPivot is non-null - the
                    // only two things TryRetargetWatchCameraPreservingState needs. Kept because
                    // a future caller could break that, and holding a LIVE anchor is the right
                    // degradation either way; read "retried next frame" as the consequence of
                    // not clearing the anchor, not as an expected cycle.
                    float bridgeDistance = flightCamera.Distance;
                    if (!TryRetargetWatchCameraPreservingState(state))
                    {
                        ParsekLog.WarnRateLimited("CameraFollow",
                            "watch-cycle-bridge-rebind-refused:" + watchedRecordingIndex.ToString(CultureInfo.InvariantCulture),
                            $"Watch cycle bridge rebind refused: rec=#{watchedRecordingIndex} " +
                            $"id={watchedRecordingId ?? "null"} cycle={watchedOverlapCycleIndex} " +
                            "- camera stays on the bridge anchor this frame (it is a live object, " +
                            "so this is safe) and the rebind is retried next frame",
                            minIntervalSeconds: 5.0);
                        return;
                    }
                    // Stock clamps the zoom to 75..400 m on a Transform target; the rebind keeps it.
                    flightCamera.SetDistance(bridgeDistance);
                    ParsekLog.Info("CameraFollow",
                        $"Watch cycle bridge rebound to the rebuilt ghost: rec=#{watchedRecordingIndex} " +
                        $"id={watchedRecordingId ?? "null"} cycle={watchedOverlapCycleIndex} " +
                        $"target='{flightCamera.Target?.name ?? "null"}' " +
                        $"cameraOn={IsCameraPivotOn(flightCamera)}");
                    DestroyWatchCycleBridgeAnchor();
                    return;

                case WatchCycleBridgeDisposition.Hold:
                    ParsekLog.VerboseRateLimited("CameraFollow",
                        "watch-cycle-bridge-hold:" + watchedRecordingIndex.ToString(CultureInfo.InvariantCulture),
                        $"Watch cycle bridge held: rec=#{watchedRecordingIndex} " +
                        $"id={watchedRecordingId ?? "null"} cycle={watchedOverlapCycleIndex} " +
                        "- no shown replacement ghost yet",
                        2.0);
                    return;
            }
        }

        /// <summary>
        /// WATCH-LOOPED-PARK-TARGET-LOSS-NRE-STORM. Called from
        /// <c>ParsekPlaybackPolicy.HandleGhostDestroyed</c>, which the engine fires BEFORE it
        /// tears the ghost's GameObject hierarchy down, so this is the last frame-safe moment
        /// to get the watch camera off a transform that is about to become a destroyed Unity
        /// object.
        ///
        /// <para>The measured trigger is the loop re-arm: a mission loop unit advances a
        /// cycle, <c>GhostPlaybackEngine</c> destroys the watched primary for a clean
        /// per-cycle rebuild ("chain-loop unit cycle change"), and until the next camera
        /// update rebinds it, <c>FlightCamera.Target</c> is the dead <c>horizonProxy</c>.
        /// #895 already documents that exact state as the cause of the stock per-frame NRE
        /// storm; this closes the cycle-change path it did not cover. The camera is parked on
        /// a standalone anchor at the doomed transform's pose - not snapped back to the
        /// player - so a normal loop watch is visually unchanged.</para>
        /// </summary>
        /// <remarks>
        /// GUARDED ON PURPOSE, and the guard is load-bearing rather than defensive habit.
        /// <c>GhostPlaybackEngine.DestroyGhost</c> invokes <c>OnGhostDestroyed</c> with no
        /// try/catch, BEFORE <c>DestroyGhostResourcesWithMetrics</c> and
        /// <c>ghostStates.Remove(index)</c> - and this is the first thing the subscriber does.
        /// A throw from any of the Unity touches below (<c>new GameObject</c>,
        /// <c>target.position</c>, <c>IsChildOf</c>, <c>SetTargetTransform</c>) would therefore
        /// unwind the destroy itself and leave a ghost that is neither torn down nor removed
        /// from <c>ghostStates</c>, so the loop could never rebuild it - strictly worse than
        /// the storm this method exists to prevent, on the exact frame it lands. The catch is
        /// broad for the same reason: the cost of swallowing is one skipped bridge (which is
        /// the pre-fix behaviour), and the cost of not swallowing is a zombie ghost.
        /// </remarks>
        internal void NotifyWatchedGhostDestroying(int destroyedIndex, GhostPlaybackState state)
        {
            if (watchedRecordingIndex < 0 || destroyedIndex != watchedRecordingIndex)
                return;

            try
            {
                BridgeWatchCameraOffDestroyingGhost(destroyedIndex, state);
            }
            catch (Exception ex)
            {
                // RATE-LIMITED, unlike a one-shot failure Warn: the thrower would most
                // likely be deterministic (a Unity API refusing in a particular scene
                // state), and the destroy this hangs off can repeat every frame while the
                // Continue path keeps resetting the no-target net - so an unlimited Warn
                // here is a per-frame flood in exactly the situation the flood is hardest
                // to read. Same 5 s interval as the no-bridge-needed Verbose above.
                ParsekLog.WarnRateLimited("CameraFollow",
                    "watch-destroy-bridge-failed:" + destroyedIndex.ToString(CultureInfo.InvariantCulture),
                    $"Watch camera bridge FAILED for destroying ghost #{destroyedIndex} " +
                    $"id={watchedRecordingId ?? "null"} cycle={watchedOverlapCycleIndex} " +
                    $"- degrading to no bridge so the engine's destroy still completes " +
                    $"({ex.GetType().Name}: {ex.Message})",
                    minIntervalSeconds: 5.0);
                // Never leave a half-built anchor behind; the next frame's safety net owns
                // whatever camera state this leaves.
                try { DestroyWatchCycleBridgeAnchor(); }
                catch (Exception) { watchCycleBridgeAnchor = null; }
            }
        }

        private void BridgeWatchCameraOffDestroyingGhost(int destroyedIndex, GhostPlaybackState state)
        {
            FlightCamera flightCamera = GetFlightCameraSafe();
            Transform target = flightCamera != null ? flightCamera.Target : null;
            bool targetBelongs = target != null && state != null
                && (target == state.horizonProxy
                    || target == state.cameraPivot
                    || (state.ghost != null && target.IsChildOf(state.ghost.transform)));

            if (!ShouldBridgeWatchCameraOffDestroyedGhost(
                    watchedRecordingIndex, destroyedIndex,
                    flightCamera != null, target != null, targetBelongs))
            {
                ParsekLog.VerboseRateLimited("CameraFollow",
                    "watch-destroy-no-bridge:" + destroyedIndex.ToString(CultureInfo.InvariantCulture),
                    $"Watched ghost #{destroyedIndex} destroyed with no camera bridge needed: " +
                    $"id={watchedRecordingId ?? "null"} cycle={watchedOverlapCycleIndex} " +
                    $"hasCamera={flightCamera != null} target='{target?.name ?? "null"}' " +
                    $"targetBelongsToGhost={targetBelongs}",
                    2.0);
                return;
            }

            DestroyWatchCycleBridgeAnchor();
            watchCycleBridgeAnchor = new GameObject("ParsekWatchCycleBridge");
            watchCycleBridgeAnchor.transform.position = target.position;
            watchCycleBridgeAnchor.transform.rotation = target.rotation;
            flightCamera.SetTargetTransform(watchCycleBridgeAnchor.transform);

            ParsekLog.Info("CameraFollow",
                $"Watch camera bridged off destroying ghost #{destroyedIndex} " +
                $"id={watchedRecordingId ?? "null"} cycle={watchedOverlapCycleIndex} " +
                $"target='{target.name}' pos={FormatVector3ForLogs(target.position)} " +
                $"(bridge anchor holds the pose until the rebuilt ghost is rebound)");
        }

        // Drives the cutoff debounce counter from inside the per-frame
        // ApplyZoneRenderingImpl path. Caller passes the cached cutoff
        // signal (true when state.lastDistance >= WatchExitCutoffMeters);
        // returns true when the counter has reached the debounce threshold
        // and the actual exit should fire this frame.
        internal bool RegisterWatchCutoffSampleAndShouldExit(bool cachedCutoffTripped)
        {
            if (!cachedCutoffTripped)
            {
                watchCutoffConsecutiveFrames = 0;
                return false;
            }
            watchCutoffConsecutiveFrames++;
            return ShouldExitWatchAfterCutoffDebounce(watchCutoffConsecutiveFrames);
        }

        /// <summary>
        /// Called for every frame of the watched ghost with its cutoff distance: true while that
        /// distance is unread and has been for less than <see cref="UnreadDistanceWaitSeconds"/>. A ghost
        /// has no place for some frames where one recording ends and the next begins; past the wait it
        /// counts as far, so a ghost that never gets a place does not hold the camera.
        /// </summary>
        internal bool WaitsForWatchDistance(double cutoffDistance)
        {
            if (!FarWatchDecisions.IsUnknownDistance(cutoffDistance))
            {
                watchDistanceUnreadSinceReal = -1f;
                return false;
            }
            float now = RealtimeNow();
            if (watchDistanceUnreadSinceReal < 0f)
            {
                watchDistanceUnreadSinceReal = now;
                ParsekLog.VerboseRateLimited("Zone", "watch-distance-unread",
                    $"Ghost #{watchedRecordingIndex} has no readable distance: the watch waits up to "
                    + $"{UnreadDistanceWaitSeconds.ToString("F0", CultureInfo.InvariantCulture)} s for one", 1.0);
            }
            return now - watchDistanceUnreadSinceReal < UnreadDistanceWaitSeconds;
        }

        internal int WatchCutoffConsecutiveFramesForDiagnostics =>
            watchCutoffConsecutiveFrames;

        internal static bool TryResolveWorldOrbitDirection(
            Quaternion cameraFrameRotation,
            float pitch,
            float heading,
            out Vector3 worldOrbitDirection)
        {
            worldOrbitDirection = Vector3.zero;
            Vector3 orbitDirection = RotateVectorByQuaternion(
                cameraFrameRotation,
                OrbitDirectionFromAngles(pitch, heading));
            float sqrMagnitude = orbitDirection.sqrMagnitude;
            if (sqrMagnitude <= 1e-6f || !IsFiniteVector3(orbitDirection))
                return false;

            worldOrbitDirection = orbitDirection / Mathf.Sqrt(sqrMagnitude);
            return true;
        }

        internal static bool TryGetCurrentFlightCameraPivotRotation(
            FlightCamera flightCamera,
            out Quaternion pivotRotation)
        {
            pivotRotation = new Quaternion(0f, 0f, 0f, 1f);
            if (flightCamera == null)
                return false;

            Quaternion rawPivotRotation;
            try
            {
                rawPivotRotation = flightCamera.pivotRotation;
            }
            catch (System.Security.SecurityException)
            {
                return false;
            }
            catch (MethodAccessException)
            {
                return false;
            }
            catch (MissingMethodException)
            {
                return false;
            }

            float sqrMagnitude =
                rawPivotRotation.x * rawPivotRotation.x
                + rawPivotRotation.y * rawPivotRotation.y
                + rawPivotRotation.z * rawPivotRotation.z
                + rawPivotRotation.w * rawPivotRotation.w;
            if (sqrMagnitude <= 1e-12f
                || float.IsNaN(sqrMagnitude)
                || float.IsInfinity(sqrMagnitude))
            {
                return false;
            }

            pivotRotation = NormalizeQuaternion(rawPivotRotation);
            return true;
        }

        private static bool TryResolveWorldOrbitDirectionForLogs(
            WatchCameraTransitionState cameraState,
            out Vector3 worldOrbitDirection)
        {
            worldOrbitDirection = Vector3.zero;
            if (cameraState.HasWorldOrbitDirection)
            {
                worldOrbitDirection = cameraState.WorldOrbitDirection.normalized;
                return true;
            }

            if (!cameraState.HasTargetRotation)
                return false;

            worldOrbitDirection = RotateVectorByQuaternion(
                cameraState.TargetRotation,
                OrbitDirectionFromAngles(cameraState.Pitch, cameraState.Heading)).normalized;
            return true;
        }

        private void LogCapturedWatchCameraState(
            string context,
            int targetIndex,
            string targetRecordingId,
            WatchCameraTransitionState cameraState)
        {
            FlightCamera flightCamera = FlightCamera.fetch;
            if (flightCamera?.transform == null)
                return;

            Transform sourceTarget = flightCamera.Target;
            bool hasCapturedWorldOrbitDirection = TryResolveWorldOrbitDirectionForLogs(
                cameraState,
                out var capturedWorldOrbitDirection);
            bool hasPivotRotation = TryGetCurrentFlightCameraPivotRotation(
                flightCamera,
                out var pivotRotation);
            Vector3 pivotWorldOrbitDirection = Vector3.zero;
            bool hasPivotWorldOrbitDirection = hasPivotRotation
                && TryResolveWorldOrbitDirection(
                    pivotRotation,
                    cameraState.Pitch,
                    cameraState.Heading,
                    out pivotWorldOrbitDirection);
            bool hasGeometricWorldOrbitDirection = TryGetCurrentFlightCameraGeometricOrbitDirection(
                flightCamera,
                out var orbitCenter,
                out var geometricWorldOrbitDirection);
            string sourceBasis = cameraState.HasTargetRotation
                ? FormatRotationBasisForLogs(cameraState.TargetRotation)
                : "basis=?";
            string pivotBasis = hasPivotRotation
                ? FormatRotationBasisForLogs(pivotRotation)
                : "basis=?";

            ParsekLog.Info("CameraFollow",
                $"Watch camera capture ({context}): rec=#{targetIndex} id={targetRecordingId ?? "null"} " +
                $"sourceTarget={sourceTarget?.name ?? "null"} cameraPos={FormatVector3ForLogs(flightCamera.transform.position)} " +
                $"orbitCenter={FormatVector3ForLogs(orbitCenter)} distance={cameraState.Distance.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"pitch={cameraState.Pitch.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"hdg={cameraState.Heading.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"mode={cameraState.Mode} override={cameraState.UserModeOverride} " +
                $"capturedWorldOrbit={(hasCapturedWorldOrbitDirection ? FormatVector3ForLogs(capturedWorldOrbitDirection) : "?")} " +
                $"pivotWorldOrbit={(hasPivotWorldOrbitDirection ? FormatVector3ForLogs(pivotWorldOrbitDirection) : "?")} " +
                $"geometricWorldOrbit={(hasGeometricWorldOrbitDirection ? FormatVector3ForLogs(geometricWorldOrbitDirection) : "?")} " +
                $"targetDir={FormatVector3ForLogs(flightCamera.targetDirection)} " +
                $"endDir={FormatVector3ForLogs(flightCamera.endDirection)} " +
                $"pivotBasis={pivotBasis} targetBasis={sourceBasis}");
        }

        private void LogAppliedWatchCameraTransfer(
            string context,
            GhostPlaybackState state,
            WatchCameraTransitionState cameraState,
            Transform watchTarget,
            float pitch,
            float heading)
        {
            Vector3 localOrbitDirection = OrbitDirectionFromAngles(pitch, heading);
            bool hasSourceWorldOrbit = TryResolveWorldOrbitDirectionForLogs(
                cameraState,
                out var sourceWorldOrbit);
            bool hasResolvedWorldOrbit = watchTarget != null;
            Vector3 resolvedWorldOrbit = hasResolvedWorldOrbit
                ? RotateVectorByQuaternion(watchTarget.rotation, localOrbitDirection).normalized
                : Vector3.zero;
            string targetBasis = watchTarget != null
                ? FormatRotationBasisForLogs(watchTarget.rotation)
                : "basis=?";

            ParsekLog.Info("CameraFollow",
                $"Watch camera apply ({context}): rec=#{watchedRecordingIndex} id={watchedRecordingId ?? "null"} " +
                $"target={watchTarget?.name ?? "null"} targetPos={(watchTarget != null ? FormatVector3ForLogs(watchTarget.position) : "?")} " +
                $"pivotPos={(state?.cameraPivot != null ? FormatVector3ForLogs(state.cameraPivot.position) : "?")} " +
                $"distance={cameraState.Distance.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"pitch={pitch.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"hdg={heading.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"localOrbit={FormatVector3ForLogs(localOrbitDirection)} " +
                $"sourceWorldOrbit={(hasSourceWorldOrbit ? FormatVector3ForLogs(sourceWorldOrbit) : "?")} " +
                $"resolvedWorldOrbit={(hasResolvedWorldOrbit ? FormatVector3ForLogs(resolvedWorldOrbit) : "?")} " +
                $"mode={cameraState.Mode} override={cameraState.UserModeOverride} " +
                $"{targetBasis}");
        }

        private string ResolveWatchStateSource(GhostPlaybackState state)
        {
            if (state == null) return "missing";
            if (watchedOverlapCycleIndex == -2) return "hold";

            GhostPlaybackState primary;
            bool hasPrimary = host.Engine.ghostStates.TryGetValue(watchedRecordingIndex, out primary)
                && primary != null;
            if (hasPrimary && ReferenceEquals(primary, state))
                return "primary";
            return "overlap";
        }

        private double ResolveWatchDistanceMeters(GhostPlaybackState state)
        {
            if (state == null) return double.NaN;

            double distMeters = state.lastDistance;
            if ((double.IsNaN(distMeters) || distMeters <= 0)
                && state.ghost != null
                && BorrowedFocus.FlownVessel() != null)
            {
                distMeters = Vector3d.Distance(
                    state.ghost.transform.position,
                    BorrowedFocus.FlownVessel().transform.position);
            }

            return distMeters;
        }

        private string BuildWatchFocusSummary(GhostPlaybackState state)
        {
            var committed = PlaybackRows.All;
            string vesselName = watchedRecordingIndex >= 0 && watchedRecordingIndex < committed.Count
                ? committed[watchedRecordingIndex].VesselName
                : "?";
            Transform expectedTarget = state != null
                ? (GetWatchTarget(state.cameraPivot) ?? state.ghost?.transform)
                : null;
            Transform actualTarget = FlightCamera.fetch != null ? FlightCamera.fetch.Target : null;
            Vessel activeVessel = BorrowedFocus.FlownVessel();
            double distMeters = ResolveWatchDistanceMeters(state);
            string ghostBody = state?.lastInterpolatedBodyName ?? "null";
            string activeBody = activeVessel?.mainBody?.name ?? "null";
            string activeName = activeVessel?.vesselName ?? "null";
            string zone = state != null ? state.currentZone.ToString() : "None";
            bool targetMatches = IsCameraOnGhostTarget(actualTarget, expectedTarget);

            return
                $"watch=active rec=#{watchedRecordingIndex} id={watchedRecordingId ?? "null"} " +
                $"vessel=\"{vesselName}\" source={ResolveWatchStateSource(state)} cycle={watchedOverlapCycleIndex} " +
                $"mode={currentCameraMode} expectedTarget={expectedTarget?.name ?? "null"} " +
                $"actualTarget={actualTarget?.name ?? "null"} targetMatches={targetMatches} " +
                $"zone={zone} dist={FormatWatchDistanceForLogs(distMeters)} " +
                $"alt={(state != null ? state.lastInterpolatedAltitude.ToString("F0", CultureInfo.InvariantCulture) : "?")}m " +
                $"ghostBody={ghostBody} activeVessel=\"{activeName}\" activeBody={activeBody}";
        }

        private string BuildWatchFocusKey(GhostPlaybackState state)
        {
            Transform expectedTarget = state != null
                ? (GetWatchTarget(state.cameraPivot) ?? state.ghost?.transform)
                : null;
            Transform actualTarget = FlightCamera.fetch != null ? FlightCamera.fetch.Target : null;
            string zone = state != null ? state.currentZone.ToString() : "None";

            return $"{watchedRecordingId ?? "null"}|{watchedRecordingIndex}|{ResolveWatchStateSource(state)}|" +
                   $"{watchedOverlapCycleIndex}|{currentCameraMode}|{expectedTarget?.name ?? "null"}|" +
                   $"{actualTarget?.name ?? "null"}|{zone}";
        }

        internal string DescribeWatchFocusForLogs()
        {
            if (watchedRecordingIndex < 0)
                return "watch=inactive";
            return BuildWatchFocusSummary(FindWatchedGhostState());
        }

        internal string DescribeWatchEligibilityForLogs(int index)
        {
            var ghostStates = host.Engine.ghostStates;
            GhostPlaybackState state;
            bool hasGhost = ghostStates.TryGetValue(index, out state) && state != null && state.ghost != null;
            string ghostBody = hasGhost ? (state.lastInterpolatedBodyName ?? "null") : "null";
            string activeBodyName = BorrowedFocus.FlownVessel()?.mainBody?.name;
            string activeBody = activeBodyName ?? "null";
            double distMeters = hasGhost ? ResolveWatchDistanceMeters(state) : double.NaN;
            bool sameBody = hasGhost
                && !string.IsNullOrEmpty(ghostBody)
                && !string.IsNullOrEmpty(activeBodyName)
                && ghostBody == activeBodyName;
            bool inRange = hasGhost && IsWithinWatchEntryRange(distMeters);
            string zone = hasGhost ? state.currentZone.ToString() : "None";
            bool isWatched = index == watchedRecordingIndex;

            return
                $"watchEval(rec=#{index} watched={isWatched} watchedIndex={watchedRecordingIndex} " +
                $"hasGhost={hasGhost} ghostActive={(hasGhost && state.ghost.activeSelf)} zone={zone} " +
                $"dist={FormatWatchDistanceForLogs(distMeters)} " +
                $"enterCutoff={(WatchEnterCutoffMeters / 1000f).ToString("F0", CultureInfo.InvariantCulture)}km " +
                $"exitCutoff={(WatchExitCutoffMeters / 1000f).ToString("F0", CultureInfo.InvariantCulture)}km " +
                $"ghostBody={ghostBody} activeBody={activeBody} sameBody={sameBody} inRange={inRange})";
        }

        // === Camera event handlers for engine loop/overlap cycle transitions ===

        internal void HandleLoopCameraAction(CameraActionEvent evt)
        {
            // Edge 10 (chain-loop unit watch transfer): a unit-internal segment boundary / span wrap
            // moves the visible ghost to a DIFFERENT (sibling) member index. The engine fires this
            // only when the camera is already watching a member of the unit, so evt.Index is the NEW
            // live member, which is != watchedRecordingIndex (the OLD member). This branch MUST run
            // BEFORE the watched-index early-return below — that guard is precisely the
            // evt.Index != watchedRecordingIndex case, so it would otherwise drop the handoff.
            // Reuses the proven cross-index TransferWatchToNextSegment (camera-state preserving). If
            // the new live ghost is not spawned yet, the transfer defers (returns false); the
            // keep-watched-owner-alive fallback (KeepWatchedUnitGhostAlive on the engine) holds the
            // currently-watched member's ghost so the camera never targets a deactivated ghost even
            // if this single event is dropped. The engine re-fires this event every frame while the
            // transfer is pending (it does not advance its handoff edge until WatchedRecordingIndex
            // actually lands on the live member), so a deferred transfer here is retried next frame
            // rather than lost; we log the deferred outcome and let the engine drive the retry.
            if (evt.Action == CameraActionType.UnitHandoffRetarget)
            {
                if (watchedRecordingIndex < 0) return; // not watching anything
                if (watchedRecordingIndex == evt.Index) return; // already on the live member
                bool transferred = TransferWatchToNextSegment(evt.Index, evt.RequiredCycleIndex);
                if (!transferred)
                    ParsekLog.VerboseRateLimited(
                        "CameraFollow", "unit-handoff-defer",
                        $"Unit handoff retarget to #{evt.Index} deferred (target ghost not ready) "
                            + "- engine will re-fire next frame");
                return;
            }

            if (watchedRecordingIndex != evt.Index) return; // not watching this recording

            switch (evt.Action)
            {
                case CameraActionType.ExitWatch:
                    ExitWatchModePreservingLineage(endReason: WatchEndWarp.ReasonGhostEnded);
                    break;

                case CameraActionType.ExplosionHoldStart:
                    PlaceOverlapCameraAnchor("ParsekLoopCameraAnchor", evt.AnchorPosition);
                    overlapRetargetAfterUT = evt.HoldUntilUT;
                    watchedOverlapCycleIndex = -2;
                    DropLineEndHold();
                    ParsekLog.Info("CameraFollow",
                        $"Loop: camera holding at explosion for #{evt.Index}");
                    break;

                case CameraActionType.ExplosionHoldEnd:
                    // Non-destroyed loop boundary: ghost will be destroyed and respawned.
                    // Create a temporary camera anchor at the ghost's last position to bridge
                    // the gap between destroy and respawn — without this, FlightCamera detects
                    // a null target and snaps back to the active vessel.
                    watchedOverlapCycleIndex = -1;
                    overlapRetargetAfterUT = -1;
                    watchNoTargetFrames = 0;
                    overlapBridgeLastRetryFrame = -1;
                    PlaceOverlapCameraAnchor("ParsekLoopCameraBridge", evt.AnchorPosition);
                    ParsekLog.Info("CameraFollow",
                        $"Loop: camera bridged at cycle boundary for #{evt.Index}");
                    break;

                case CameraActionType.EndHoldStart:
                    // The watched line of a mission loop unit ended (its last member's end, then
                    // the unit's wait for the next cycle): the engine keeps the ended ghost drawn
                    // at its end spot, the camera holds there, and the post-hold step
                    // (TryResolveOverlapRetarget) moves to the mission's next copy or ends the
                    // watch (todo FAR-WATCH-CHAIN-LOOP-END-TRAP).
                    overlapRetargetAfterUT = evt.HoldUntilUT;
                    watchedOverlapCycleIndex = GhostPlaybackEngine.WatchHoldCycleIndex;
                    watchNoTargetFrames = 0;
                    overlapBridgeLastRetryFrame = -1;
                    ParsekLog.Info("CameraFollow",
                        $"Loop: camera holding at the end of #{evt.Index} cycle={evt.NewCycleIndex} (the watched line of the mission ended)"
                            + (evt.AnchorUnresolved ? " (its place is unknown, holding where the camera is)" : ""));
                    PlaceOverlapCameraAnchor(
                        "ParsekLoopCameraAnchor", evt.AnchorPosition, keepCameraPlace: evt.AnchorUnresolved);
                    StartLineEndHold(evt.Index, evt.Trajectory, evt.NewCycleIndex);
                    break;

                case CameraActionType.RetargetToNewGhost:
                    if (watchedOverlapCycleIndex == -1 && evt.GhostPivot != null && FlightCamera.fetch != null)
                    {
                        TryRetargetWatchCameraPreservingState(
                            FindGhostStateByCameraPivot(evt.GhostPivot),
                            evt.GhostPivot);
                        watchedOverlapCycleIndex = evt.NewCycleIndex;
                        // Clean up the bridge anchor now that camera is on the new ghost
                        DestroyOverlapCameraAnchor();
                        ParsekLog.Info("CameraFollow",
                            $"Loop: camera retargeted to ghost #{evt.Index} cycle={evt.NewCycleIndex}");
                    }
                    break;
            }
        }

        internal void HandleOverlapCameraAction(CameraActionEvent evt)
        {
            if (watchedRecordingIndex != evt.Index) return;

            switch (evt.Action)
            {
                case CameraActionType.RetargetToNewGhost:
                    if (watchedOverlapCycleIndex == -1 && evt.GhostPivot != null && FlightCamera.fetch != null)
                    {
                        TryRetargetWatchCameraPreservingState(
                            FindGhostStateByCameraPivot(evt.GhostPivot),
                            evt.GhostPivot);
                        watchedOverlapCycleIndex = evt.NewCycleIndex;
                        DestroyOverlapCameraAnchor();
                        ParsekLog.Info("CameraFollow",
                            $"Overlap: camera retargeted to ghost #{evt.Index} cycle={evt.NewCycleIndex}");
                    }
                    break;

                case CameraActionType.ExplosionHoldStart:
                    // Only react when the expiring cycle is the one we're watching.
                    // Other cycles of the same recording expiring must not yank the camera.
                    if (ShouldIgnoreOverlapCycleEvent(evt.NewCycleIndex, watchedOverlapCycleIndex))
                    {
                        // Rate-limit key is per (recording, action) — NOT per cycle index —
                        // because cycle indices grow without bound over a session, which
                        // would leak one rate-limit-state entry per expired non-watched
                        // cycle in ParsekLog.rateLimitStateByKey. The message still carries
                        // the cycle numbers for diagnostic value.
                        ParsekLog.VerboseRateLimited("CameraFollow",
                            $"overlap-hold-start-skip-{evt.Index}",
                            $"Overlap: hold start for #{evt.Index} cycle={evt.NewCycleIndex} " +
                            $"ignored (watching cycle={watchedOverlapCycleIndex})");
                        break;
                    }
                    overlapRetargetAfterUT = evt.HoldUntilUT;
                    watchedOverlapCycleIndex = -2;
                    DropLineEndHold();
                    watchNoTargetFrames = 0;
                    overlapBridgeLastRetryFrame = -1;
                    PlaceOverlapCameraAnchor("ParsekOverlapCameraAnchor", evt.AnchorPosition);
                    ParsekLog.Info("CameraFollow",
                        $"Overlap: camera holding at explosion for #{evt.Index} cycle={evt.NewCycleIndex}");
                    StartLoopEndCountdownIfTheWatchEnds(evt.Index, evt.Trajectory, evt.NewCycleIndex);
                    break;

                case CameraActionType.ExplosionHoldEnd:
                    if (ShouldIgnoreOverlapCycleEvent(evt.NewCycleIndex, watchedOverlapCycleIndex))
                    {
                        // See overlap-hold-start-skip above for why the key omits cycle index.
                        ParsekLog.VerboseRateLimited("CameraFollow",
                            $"overlap-hold-end-skip-{evt.Index}",
                            $"Overlap: hold end for #{evt.Index} cycle={evt.NewCycleIndex} " +
                            $"ignored (watching cycle={watchedOverlapCycleIndex})");
                        break;
                    }
                    watchedOverlapCycleIndex = -1;
                    overlapRetargetAfterUT = -1;
                    watchNoTargetFrames = 0;
                    overlapBridgeLastRetryFrame = -1;
                    PlaceOverlapCameraAnchor("ParsekOverlapCameraBridge", evt.AnchorPosition);
                    if (TryResolveOverlapBridgeRetarget())
                    {
                        ParsekLog.Info("CameraFollow",
                            $"Overlap: camera bridged at quiet expiry for #{evt.Index} cycle={evt.NewCycleIndex}");
                    }
                    break;

                case CameraActionType.EndHoldStart:
                    if (ShouldIgnoreOverlapCycleEvent(evt.NewCycleIndex, watchedOverlapCycleIndex))
                        break;
                    overlapRetargetAfterUT = evt.HoldUntilUT;
                    watchedOverlapCycleIndex = GhostPlaybackEngine.WatchHoldCycleIndex;
                    watchNoTargetFrames = 0;
                    overlapBridgeLastRetryFrame = -1;
                    ParsekLog.Info("CameraFollow",
                        $"Overlap: camera holding at the end of #{evt.Index} cycle={evt.NewCycleIndex}"
                            + (evt.AnchorUnresolved ? " (its place is unknown, holding where the camera is)" : ""));
                    PlaceOverlapCameraAnchor(
                        "ParsekOverlapCameraAnchor", evt.AnchorPosition, keepCameraPlace: evt.AnchorUnresolved);
                    StartLineEndHold(evt.Index, evt.Trajectory, evt.NewCycleIndex);
                    break;
            }
        }

        /// <summary>
        /// Returns true if recording at index has a live playback shell.
        /// Hidden-tier ghosts may have unloaded visuals but are still watchable.
        /// </summary>
        internal bool HasActiveGhost(int index)
        {
            var ghostStates = host.Engine.ghostStates;
            GhostPlaybackState s;
            return ghostStates.TryGetValue(index, out s) && s != null;
        }

        /// <summary>
        /// Returns true when the ghost at index was retired by the playback engine on
        /// its most recent render frame because the playback UT fell outside the
        /// recording's authored parent-anchored coverage. A retired ghost is hidden
        /// and has no renderable position, so EnsureGhostVisualsLoadedForWatch ->
        /// TryStartWatchSession would fail. Out-of-coverage parent-anchored ghosts are
        /// retired on every frame, so the flag is stable across the input frame.
        /// </summary>
        internal bool IsGhostCoverageRetired(int index)
        {
            var ghostStates = host.Engine.ghostStates;
            GhostPlaybackState s;
            return ghostStates.TryGetValue(index, out s)
                && s != null
                && s.anchorRetiredThisFrame;
        }

        /// <summary>
        /// Returns true if the ghost at index is within the watch camera range.
        /// Active watches use the wider exit cutoff; idle watch affordances use
        /// the entry cutoff.
        /// </summary>
        internal bool IsGhostWithinVisualRange(int index)
        {
            var ghostStates = host.Engine.ghostStates;
            GhostPlaybackState s = index == watchedRecordingIndex
                ? FindWatchedGhostState()
                : null;
            if (s == null && (!ghostStates.TryGetValue(index, out s) || s == null))
                return false;
            return index == watchedRecordingIndex
                ? IsWithinWatchExitRange(s.lastDistance)
                : IsWithinWatchEntryRange(s.lastDistance);
        }

        /// <summary>
        /// W steps to the ships round the watched one (V, 2027-01-01: "cycle through nearby ghosts in a 50km
        /// radius"). A ghost past the range of the active vessel is not drawn and has no position, so
        /// <see cref="IsGhostWithinVisualRange"/> comes first. Between two flights the watched ghost may
        /// have none either: then any drawn ghost counts as near.
        /// </summary>
        private bool IsGhostNearWatchedGhost(int index)
        {
            GhostPlaybackState watched = FindWatchedGhostState();
            GhostPlaybackState other;
            if (watched == null || watched.ghost == null
                || !host.Engine.ghostStates.TryGetValue(index, out other) || other == null || other.ghost == null)
                return true;
            return ReadGhostSeparationCore(watched.ghost.transform, other.ghost.transform) < WatchEnterCutoffMeters;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ReadGhostSeparationCore(Transform a, Transform b) => (a.position - b.position).magnitude;

        internal bool IsWatchedGhostState(int recordingIndex, GhostPlaybackState state)
        {
            if (state == null) return false;
            return recordingIndex == watchedRecordingIndex
                && state.loopCycleIndex == watchedOverlapCycleIndex;
        }

        /// <summary>
        /// Returns true if the ghost at index is on the same celestial body as the active vessel.
        ///
        /// <para>THE SINGLE FORWARDER for the watch-entry SAME-BODY term. NINE consumers reach
        /// the decision through here, so the evidence rule is fixed in exactly one place: seven
        /// via <c>ParsekFlight.IsGhostOnSameBody</c> (the recordings table's row button and its
        /// group-W rotation, the Missions window's watch target, the timeline W button, the map
        /// ghost menu's two sites, and the M-A2 <c>enterwatchmode</c> candidate triple), the
        /// in-controller <c>CycleToNextWatchable</c>, and - the one that actually ADMITS an
        /// entry rather than selecting a target - <c>TryResolveWatchEntryState</c>, which
        /// carried an INLINE duplicate of this comparison until it was routed here.</para>
        ///
        /// <para>WATCH-ENTRY-REFUSED-INSIDE-QUOTED-RANGE: a stale
        /// <c>lastInterpolatedBodyName</c> (the spawn seed a render-zone-hidden ghost keeps
        /// indefinitely) is NEVER the deciding evidence. When the cached reading is not current
        /// the ghost's body is resolved positioning-free from its own recorded trajectory at the
        /// loop-mapped playback UT; only if that fails does the cache decide, which pins the
        /// pre-change answer for recordings nothing can resolve. Genuinely cross-body ghosts
        /// still refuse (design E5).</para>
        /// </summary>
        internal bool IsGhostOnSameBody(int index)
        {
            string activeBodyName = BorrowedFocus.FlownVessel()?.mainBody?.name;

            var ghostStates = host.Engine.ghostStates;
            GhostPlaybackState state;
            bool hasState = ghostStates.TryGetValue(index, out state) && state != null;

            // Per-frame memo. The term is re-evaluated by several affordances for every visible
            // row every frame, and the stale branch below walks the recording's trajectory; one
            // resolution per ghost per frame also keeps the decision and the diagnostics triple
            // reporting the same answer within a frame.
            //
            // ONE CASE IT DELIBERATELY DOES NOT CHASE: a ghost whose zone flips Beyond->Visual
            // MID-FRAME, after this memo was taken but before the engine refreshed the cached
            // reading. The memo then holds a trajectory-resolved answer while a cache-current
            // one has become available. Both describe the same ghost at the same UT, so the
            // answers agree except in the window where the two disagree about the body at all -
            // and it self-corrects on the next frame, because the memo is keyed on
            // `Time.frameCount`. Invalidating on the cached name instead would defeat the point
            // of the memo (the name is exactly what the expensive branch exists to distrust).
            int frame = Time.frameCount;
            SameBodyTermMemo memo;
            if (sameBodyTermMemoByIndex.TryGetValue(index, out memo)
                && memo.frame == frame
                && memo.hasState == hasState
                && string.Equals(memo.activeBodyName, activeBodyName, StringComparison.Ordinal))
            {
                return memo.onSameBody;
            }

            bool trajectoryResolved = false;
            string trajectoryBodyName = null;
            string cachedBodyName = hasState ? state.lastInterpolatedBodyName : null;
            RenderingZone zone = hasState ? state.currentZone : RenderingZone.Beyond;
            bool hiddenByZone = hasState && IsGhostNotPlaced(state);
            string recordingId = null;

            var committed = PlaybackRows.All;
            Recording rec = index >= 0 && index < committed.Count ? committed[index] : null;
            if (rec != null)
                recordingId = rec.RecordingId;

            if (hasState && !IsWatchBodyReadingCurrent(cachedBodyName, zone, hiddenByZone))
            {
                IPlaybackTrajectory traj = rec != null ? host.PlaybackTrajectoryForFarWatch(index, rec) : null;
                if (traj != null)
                {
                    double currentUT = Planetarium.fetch != null
                        ? Planetarium.GetUniversalTime()
                        : rec.EndUT;
                    double playbackUT = ResolveWatchPlaybackUT(rec, state, currentUT, index);
                    if (GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                            traj, playbackUT, out InterpolationResult interp))
                    {
                        trajectoryResolved = true;
                        trajectoryBodyName = interp.bodyName;
                    }
                }
            }

            WatchBodyDecision decision = ResolveAndLogWatchSameBodyDecision(
                index, recordingId, hasState, cachedBodyName, zone,
                trajectoryResolved, trajectoryBodyName, activeBodyName, hiddenByZone);

            sameBodyTermMemoByIndex[index] = new SameBodyTermMemo
            {
                frame = frame,
                hasState = hasState,
                activeBodyName = activeBodyName,
                onSameBody = decision.OnSameBody,
                decision = decision,
            };
            return decision.OnSameBody;
        }

        /// <summary>
        /// Whether the ghost at index is at the body named <paramref name="bodyName"/> (the far
        /// watch's ship body, design-far-watch.md 8.4: while the drone is active the active
        /// vessel's body is the drone's, not the ship's). The same evidence as
        /// <see cref="IsGhostOnSameBody"/> (one resolution per ghost per frame), compared against
        /// another body by the pure <see cref="ResolveWatchBodyDecisionAgainst"/>.
        /// </summary>
        internal bool IsGhostAtBody(int index, string bodyName)
        {
            return ResolveWatchBodyDecisionAgainst(ReadWatchBodyDecision(index), bodyName).OnSameBody;
        }

        /// <summary>The body half of a Watch affordance for one ghost (design-far-watch.md 12.2, step 4).</summary>
        internal WatchBodyAffordance ResolveWatchBodyAffordanceForIndex(int index, bool farWatchAvailable)
        {
            return ResolveWatchBodyAffordance(ReadWatchBodyDecision(index), farWatchAvailable);
        }

        private WatchBodyDecision ReadWatchBodyDecision(int index)
        {
            IsGhostOnSameBody(index);
            SameBodyTermMemo memo;
            return sameBodyTermMemoByIndex.TryGetValue(index, out memo)
                ? memo.decision
                : new WatchBodyDecision { Evidence = WatchBodyEvidence.NoState };
        }

        private struct SameBodyTermMemo
        {
            internal int frame;
            internal bool hasState;
            internal string activeBodyName;
            internal bool onSameBody;
            internal WatchBodyDecision decision;
        }

        private readonly Dictionary<int, SameBodyTermMemo> sameBodyTermMemoByIndex =
            new Dictionary<int, SameBodyTermMemo>();

        /// <summary>
        /// True when the ghost at index is actually being positioned, so its
        /// <c>lastInterpolatedBodyName</c> describes where it is NOW.
        ///
        /// <para>WATCH-ENTRY-REFUSED-INSIDE-QUOTED-RANGE: the field is seeded once at spawn
        /// (<c>CreatePendingSpawnState</c>) and refreshed only on the POSITIONING path, which
        /// the render-zone hide skips - so a ghost in <see cref="RenderingZone.Beyond"/>, or one
        /// the distance LOD hides inside <see cref="RenderingZone.Visual"/>
        /// (<c>GhostPlaybackState.hiddenByZone</c>), holds a spawn-time value that can be arbitrarily stale. V7M measured a ghost
        /// holding <c>Kerbin</c> across both refusals while the observer AND the ghost's own
        /// replay were at Minmus. Reporting that refusal as "different body" is a claim the
        /// product never observed; this predicate is what lets the affordance say
        /// "not rendered" instead.</para>
        ///
        /// <para>IT IS NO LONGER REPORTING-ONLY (2026-08-28). The same predicate is now the
        /// DISPATCH inside <see cref="IsGhostOnSameBody"/>: a not-current reading sends the
        /// term to the recording's own trajectory instead of the cache, so a stale seed can
        /// neither refuse a same-body ghost nor rescue a cross-body one. The affordance still
        /// uses it to word the DISABLED state, which now only arises when the trajectory could
        /// not resolve either.</para>
        /// </summary>
        internal bool IsGhostBodyReadingCurrent(int index)
        {
            var ghostStates = host.Engine.ghostStates;
            GhostPlaybackState state;
            if (!ghostStates.TryGetValue(index, out state) || state == null)
                return false;
            return IsWatchBodyReadingCurrent(
                state.lastInterpolatedBodyName, state.currentZone, IsGhostNotPlaced(state));
        }

        // The watch overlay box in scaled-root units (one title line, no far-watch clause, at
        // its default spot); the FXC flight rig masks the same box out of its frame comparisons
        // (FxFlightComparePlan.WatchOverlayMaskPx). Width and top are WatchOverlayBox's own.
        internal const float WatchOverlayBoxWidth = WatchOverlayBox.BoxWidth;
        internal const float WatchOverlayBoxHeight = 50f;
        internal const float WatchOverlayBoxTop = WatchOverlayBox.DefaultTop;

        /// <summary>
        /// Draws the on-screen overlay when in watch mode: vessel name and return hint.
        /// Called from OnGUI when watchedRecordingIndex >= 0.
        /// </summary>
        /// <summary>
        /// Frees the Watching box's click-block lock and cancels a drag in progress. Called
        /// on watch exit and by ParsekFlight.OnGUI whenever the box is not drawn (pause menu
        /// open, not watching); a no-op when nothing is held.
        /// </summary>
        internal void ReleaseWatchOverlayInput(string reason)
        {
            overlayBox.ReleaseInput(reason);
        }

        internal bool IsWatchOverlayLockHeldForTesting => overlayBox.IsLockHeld;

        internal void DrawWatchModeOverlay()
        {
            if (watchOverlayStyle == null)
            {
                watchOverlayStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 16,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.UpperCenter,
                    normal = { textColor = Color.white }
                };
                watchOverlayHintStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    alignment = TextAnchor.UpperCenter,
                    normal = { textColor = new Color(1f, 1f, 1f, 0.7f) }
                };
            }

            string vesselName = "";
            var committed = PlaybackRows.All;
            if (watchedRecordingIndex >= 0 && watchedRecordingIndex < committed.Count)
                vesselName = committed[watchedRecordingIndex].VesselName;

            // Distance from the ghost to the player's ship. During a far watch the active vessel
            // is the camera drone sitting on the ghost, so the ship comes from the far-watch
            // identity (FarWatchPlayerVessel answers the active vessel when no drone exists);
            // GetWorldPos3D also places an unloaded ship hundreds of km away.
            string distText = "";
            GhostPlaybackState watchState = ResolveWatchedStateReadOnly();
            Vessel playerShip = FarWatchPlayerVessel.Resolve();
            if (watchState?.ghost != null && playerShip != null)
            {
                double dist = Vector3d.Distance(
                    (Vector3d)watchState.ghost.transform.position,
                    playerShip.GetWorldPos3D());
                distText = FormatWatchDistance(dist);
            }

            // The far-watch clause (design-far-watch.md 8.4, ruled): the return time and why warp
            // is held below the requested rate, on a line of its own under the hint.
            string farClause = host.BuildFarWatchOverlayClause();
            string mountedName = MountedCameraNameOnScreen;
            string modeLabel = mountedName != null ? " [" + mountedName + "]"
                : currentCameraMode == WatchCameraMode.HorizonLocked ? " [Horizon]" : " [Free]";
            const float boxW = WatchOverlayBox.BoxWidth;
            GUIStyle titleStyle = watchOverlayStyle;
            // Mission Rewatch (design-mission-rewatch.md 2, step 3): the same box reads
            // "Rewatching: <mission>, <vessel>, T+<time>" (no ship, so no distance) and its hint
            // names the leave; ParsekFlight.OnGUI does not draw it at all while it is hidden.
            RewatchOverlayFacts rewatchFacts = RewatchHooks.CallOverlayFacts();
            bool rewatchTitle = rewatchFacts.Mode == RewatchOverlayMode.Show;
            string[] titleLines = rewatchTitle
                ? RewatchDecisions.BuildOverlayTitleLines(rewatchFacts.MissionName, vesselName,
                    RewatchDecisions.FormatMissionClock(rewatchFacts.ElapsedSeconds),
                    text => titleStyle.CalcSize(new GUIContent(text)).x, boxW - WatchOverlayTitlePadding)
                : BuildWatchOverlayTitleLines(vesselName, distText, modeLabel,
                    text => titleStyle.CalcSize(new GUIContent(text)).x, boxW - WatchOverlayTitlePadding);
            float titleH = 22f * titleLines.Length;
            float boxH = titleH + 28f + (string.IsNullOrEmpty(farClause) ? 0f : 18f);
            // The player can drag the box; the stored or default spot is clamped so the
            // whole box stays on screen at this height (WatchOverlayBox).
            Rect bgRect = overlayBox.Resolve(boxW, boxH);
            float x = bgRect.x;
            float y = bgRect.y;

            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(bgRect, Texture2D.whiteTexture);
            GUI.color = Color.white;

            for (int i = 0; i < titleLines.Length; i++)
                GUI.Label(new Rect(x, y + 5 + 22f * i, boxW, 22f), titleLines[i], watchOverlayStyle);
            float hintY = y + 5 + titleH;
            GUI.Label(new Rect(x, hintY, boxW, 18f),
                rewatchTitle ? (rewatchFacts.HintText ?? RewatchDecisions.OverlayHintText) : "[ ] return  |  V camera  |  W cycle",
                watchOverlayHintStyle);
            if (!string.IsNullOrEmpty(farClause))
                GUI.Label(new Rect(x, hintY + 18f, boxW, 18f), farClause, watchOverlayHintStyle);
        }

        /// <summary>
        /// Short overlay distance in the units stock's map uses: m, km, Mm, Gm, Tm. One decimal
        /// under 10 of a unit ("4.2 km"), whole numbers from 10 ("290 km", "1234 m" never: 1.2 km).
        /// </summary>
        internal static string FormatWatchDistance(double meters)
        {
            if (double.IsNaN(meters) || double.IsInfinity(meters) || meters < 0)
                return "?";
            string[] units = { "m", "km", "Mm", "Gm", "Tm" };
            double value = meters;
            int u = 0;
            while (u < units.Length - 1 && Math.Round(value, value < 10 ? 1 : 0) >= 1000)
            {
                value /= 1000.0;
                u++;
            }
            if (u == 0)
                return value.ToString("F0", CultureInfo.InvariantCulture) + " m";
            string format = Math.Round(value, 1) < 10 ? "F1" : "F0";
            return value.ToString(format, CultureInfo.InvariantCulture) + " " + units[u];
        }

        /// <summary>Horizontal room the overlay title leaves at the box edges, in scaled-root pixels.</summary>
        internal const float WatchOverlayTitlePadding = 12f;

        /// <summary>
        /// The overlay title as one line when it fits <paramref name="availableWidth"/>, else two:
        /// the vessel name on the first and the distance with the camera mode on the second, so
        /// a long name never clips the distance. <paramref name="measure"/> is the label style's
        /// width of a string (GUIStyle.CalcSize at draw time; a fake in tests).
        /// </summary>
        internal static string[] BuildWatchOverlayTitleLines(string vesselName, string distText,
            string modeLabel, Func<string, float> measure, float availableWidth)
        {
            string head = "Watching: " + (vesselName ?? "");
            string tail = string.IsNullOrEmpty(distText)
                ? (modeLabel ?? "").TrimStart()
                : "(" + distText + ")" + (modeLabel ?? "");
            string oneLine = string.IsNullOrEmpty(distText)
                ? head + (modeLabel ?? "")
                : head + "  " + tail;
            if (measure == null || measure(oneLine) <= availableWidth || string.IsNullOrEmpty(tail))
                return new[] { oneLine };
            return new[] { head, tail };
        }


        /// <summary>
        /// Captures the current FlightCamera orbit and target basis so watch-mode
        /// transitions can preserve the current world-facing direction.
        /// </summary>
        private static bool TryCaptureCurrentFlightCameraState(
            WatchCameraMode mode,
            bool userModeOverride,
            out WatchCameraTransitionState cameraState)
        {
            cameraState = default(WatchCameraTransitionState);

            FlightCamera flightCamera = FlightCamera.fetch;
            if (flightCamera == null)
                return false;

            cameraState.Distance = flightCamera.Distance;
            // KSP stores camPitch / camHdg in RADIANS; Parsek's OrbitDirectionFromAngles
            // / CompensateCameraAngles / DecomposeOrbitDirectionInTargetFrame all treat
            // their angle arguments as DEGREES (they Deg2Rad internally). Convert at the
            // KSP boundary so every WatchCameraTransitionState field is in degrees.
            cameraState.Pitch = flightCamera.camPitch * Mathf.Rad2Deg;
            cameraState.Heading = flightCamera.camHdg * Mathf.Rad2Deg;
            cameraState.Mode = mode;
            cameraState.UserModeOverride = userModeOverride;
            if (flightCamera.Target != null)
            {
                cameraState.HasTargetRotation = true;
                cameraState.TargetRotation = flightCamera.Target.rotation;
            }
            if (TryGetCurrentFlightCameraWorldOrbitDirection(
                    flightCamera,
                    out var worldOrbitDirection))
            {
                cameraState.HasWorldOrbitDirection = true;
                cameraState.WorldOrbitDirection = worldOrbitDirection;
            }
            return true;
        }

        internal static bool TryGetCurrentFlightCameraWorldOrbitDirection(
            FlightCamera flightCamera,
            out Vector3 worldOrbitDirection)
        {
            worldOrbitDirection = Vector3.zero;
            if (flightCamera == null)
                return false;

            if (TryGetCurrentFlightCameraPivotRotation(flightCamera, out var pivotRotation)
                && TryResolveWorldOrbitDirection(
                    pivotRotation,
                    flightCamera.camPitch * Mathf.Rad2Deg,
                    flightCamera.camHdg * Mathf.Rad2Deg,
                    out worldOrbitDirection))
            {
                return true;
            }

            return TryGetCurrentFlightCameraGeometricOrbitDirection(
                flightCamera,
                out _,
                out worldOrbitDirection);
        }

        internal static bool TryGetCurrentFlightCameraGeometricOrbitDirection(
            FlightCamera flightCamera,
            out Vector3 orbitCenter,
            out Vector3 worldOrbitDirection)
        {
            orbitCenter = Vector3.zero;
            worldOrbitDirection = Vector3.zero;
            if (flightCamera?.transform == null)
                return false;

            if (flightCamera.transform.parent != null)
            {
                orbitCenter = flightCamera.transform.parent.position;
            }
            else if (flightCamera.Target != null)
            {
                orbitCenter = flightCamera.Target.position;
            }
            else
            {
                return false;
            }

            Vector3 orbitVector = flightCamera.transform.position - orbitCenter;
            float sqrMagnitude = orbitVector.sqrMagnitude;
            if (sqrMagnitude <= 1e-6f || !IsFiniteVector3(orbitVector))
            {
                return false;
            }

            worldOrbitDirection = orbitVector / Mathf.Sqrt(sqrMagnitude);
            return true;
        }

        /// <summary>
        /// Captures the live ghost-relative camera orbit so manual watch switches
        /// can reuse it on the next target instead of resetting to the default entry view.
        /// </summary>
        private bool TryCaptureActiveWatchCameraState(out WatchCameraTransitionState cameraState)
        {
            WatchCameraCaptureSource source = ChooseWatchCameraCaptureSource(
                ReadMapViewEnabledCore(), hasLastFlightViewCameraState);
            switch (source)
            {
                case WatchCameraCaptureSource.Live:
                    return TryCaptureCurrentFlightCameraState(
                        currentCameraMode,
                        userModeOverride,
                        out cameraState);
                case WatchCameraCaptureSource.LastFlightView:
                    cameraState = lastFlightViewCameraState;
                    // Only stock's zoom is parked in map view: the angles are the ones Parsek last
                    // wrote (a mode change, an SOI turn), so a hand-over keeps those.
                    FlightCamera parkedCamera = FlightCamera.fetch;
                    if (parkedCamera != null)
                        cameraState = WithParkedCameraAngles(cameraState, parkedCamera.camPitch, parkedCamera.camHdg);
                    cameraState.Mode = currentCameraMode;
                    cameraState.UserModeOverride = userModeOverride;
                    ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                        "Watch camera state read from the last flight view (map view on): rec=#{0} distance={1:F1} pitch={2:F1} hdg={3:F1} mode={4}",
                        watchedRecordingIndex, cameraState.Distance, cameraState.Pitch, cameraState.Heading,
                        currentCameraMode));
                    return true;
                default:
                    cameraState = default(WatchCameraTransitionState);
                    ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                        "Watch camera state not captured (map view on, no flight view state yet): rec=#{0}",
                        watchedRecordingIndex));
                    return false;
            }
        }

        /// <summary>
        /// The last flight-view state with the angles the flight camera holds now (stock's
        /// radians), for a capture in map view. Stock's map view (MapView.enterMapView /
        /// exitMapView) parks the camera and changes its distance, never camPitch / camHdg. The
        /// direction read before the map belongs to the old angles and is dropped.
        /// </summary>
        internal static WatchCameraTransitionState WithParkedCameraAngles(
            WatchCameraTransitionState lastFlightView, float camPitchRad, float camHdgRad)
        {
            WatchCameraTransitionState state = MakeWatchCameraStateTargetRelative(lastFlightView);
            state.Pitch = camPitchRad * Mathf.Rad2Deg;
            state.Heading = camHdgRad * Mathf.Rad2Deg;
            return state;
        }

        // The last watch camera state read in the flight view, for a capture asked in map view.
        private bool hasLastFlightViewCameraState;
        private WatchCameraTransitionState lastFlightViewCameraState;
        private bool watchMapViewSeen;
        private bool watchMapViewWasOn;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadMapViewEnabledCore() => MapView.MapIsEnabled;
        internal static bool IsMapViewOnForFarWatch => ReadMapViewEnabledCore();

        /// <summary>
        /// Once per watch frame: in the flight view the live camera state is kept as the last
        /// flight-view state, and a map-view toggle logs the camera distance either side.
        /// </summary>
        private void TrackWatchMapViewCamera()
        {
            bool mapOn = ReadMapViewEnabledCore();
            FlightCamera cam = FlightCamera.fetch;
            double live = cam != null ? cam.Distance : double.NaN;
            if (watchMapViewSeen && mapOn != watchMapViewWasOn)
            {
                ParsekLog.Info("CameraFollow", FormatWatchMapViewToggleLine(mapOn, watchedRecordingIndex,
                    host != null && host.IsFarWatchRunningForWatch, live, hasLastFlightViewCameraState,
                    lastFlightViewCameraState.Distance, currentCameraMode));
                if (mapOn)
                    NoteViewBeforeMap(cam);
                if (!mapOn && cam != null)
                {
                    if (!hasLastFlightViewCameraState)
                        TakeMapOpenViewAsFirst(cam);
                    RestoreZoomAfterMap(cam, live, hasLastFlightViewCameraState
                        ? lastFlightViewCameraState.Distance : viewBeforeMapDistance);
                    PlaceViewAfterMap(cam);
                }
            }
            TickViewAfterMapCheck(cam, mapOn);
            watchMapViewSeen = true;
            watchMapViewWasOn = mapOn;
            if (!mapOn && TryCaptureCurrentFlightCameraState(currentCameraMode, userModeOverride,
                    out WatchCameraTransitionState state))
            {
                lastFlightViewCameraState = state;
                hasLastFlightViewCameraState = true;
            }
        }

        /// <summary>
        /// Stock's map exit sets the flight camera to its start distance (30 m); a watch camera
        /// keeps the zoom the player had before the map (7.7: it moves only at a set point).
        /// </summary>
        private void RestoreZoomAfterMap(FlightCamera cam, double stockDistance, float distance)
        {
            if (!ShouldRestoreZoomAfterMap(stockDistance, distance))
                return;
            cam.SetDistance(distance);
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch camera zoom restored after the map: rec=#{0} distance={1:F1} stockDistance={2:F1}",
                watchedRecordingIndex, cam.Distance, stockDistance));
        }

        /// <summary>Pure: a usable zoom from before the map that stock's exit changed.</summary>
        internal static bool ShouldRestoreZoomAfterMap(double stockDistance, float distance)
        {
            return distance > 0f && !float.IsInfinity(distance) && !(Math.Abs(stockDistance - distance) < 0.1);
        }

        private void RememberWatchCameraState(WatchCameraTransitionState cameraState)
        {
            switch (cameraState.Mode)
            {
                case WatchCameraMode.Free:
                    rememberedFreeCameraState = cameraState;
                    hasRememberedFreeCameraState = true;
                    break;

                case WatchCameraMode.HorizonLocked:
                    rememberedHorizonLockedCameraState = cameraState;
                    hasRememberedHorizonLockedCameraState = true;
                    break;
            }
        }

        private bool TryGetRememberedWatchCameraState(
            WatchCameraMode mode,
            out WatchCameraTransitionState cameraState)
        {
            cameraState = default(WatchCameraTransitionState);
            switch (mode)
            {
                case WatchCameraMode.Free:
                    if (!hasRememberedFreeCameraState)
                        return false;
                    cameraState = rememberedFreeCameraState;
                    return true;

                case WatchCameraMode.HorizonLocked:
                    if (!hasRememberedHorizonLockedCameraState)
                        return false;
                    cameraState = rememberedHorizonLockedCameraState;
                    return true;

                default:
                    return false;
            }
        }

        private void ClearRememberedWatchCameraStates()
        {
            hasRememberedFreeCameraState = false;
            rememberedFreeCameraState = default(WatchCameraTransitionState);
            hasRememberedHorizonLockedCameraState = false;
            rememberedHorizonLockedCameraState = default(WatchCameraTransitionState);
        }

        /// <summary>
        /// Returns a copy of <paramref name="cameraState"/> with the world-direction
        /// and source-target-rotation basis fields cleared so restoring the state
        /// on a different ghost re-applies the captured (pitch, hdg) directly
        /// relative to the new target's transform. Used for mode-swap bookmarks
        /// (V-toggle, auto-mode atmosphere crossings), explicit user W->W switches,
        /// and chain auto-follow transfers — in all three cases the captured
        /// world-direction is unreliable as a "same view" signal: the captured
        /// WorldOrbitDirection is computed from KSP's flightCamera.pivotRotation,
        /// which is the body-relative-upright frame, NOT the horizon proxy / camera
        /// pivot the camera is actually composing camPitch/camHdg against. Decomposing
        /// that direction onto the destination ghost's basis produces visually
        /// surprising local angles even on a same-frame handoff.
        /// </summary>
        internal static WatchCameraTransitionState MakeWatchCameraStateTargetRelative(
            WatchCameraTransitionState cameraState)
        {
            cameraState.HasTargetRotation = false;
            cameraState.TargetRotation = Quaternion.identity;
            cameraState.HasWorldOrbitDirection = false;
            cameraState.WorldOrbitDirection = Vector3.zero;
            return cameraState;
        }

        private void RememberWatchCameraStateAsTargetRelative(WatchCameraTransitionState cameraState)
        {
            RememberWatchCameraState(MakeWatchCameraStateTargetRelative(cameraState));
        }

        private void RememberCurrentWatchCameraState()
        {
            if (!TryCaptureActiveWatchCameraState(out var cameraState))
                return;
            // A mode ease under way keeps the view it is going to, not the one it shows now.
            float easePitch, easeHdg;
            if (TryGetModeEaseTarget(cameraState.Mode, out easePitch, out easeHdg))
            {
                cameraState.Pitch = easePitch * Mathf.Rad2Deg;
                cameraState.Heading = easeHdg * Mathf.Rad2Deg;
            }
            RememberWatchCameraStateAsTargetRelative(cameraState);
        }

        private bool TryRestoreRememberedWatchCameraState(
            GhostPlaybackState state,
            WatchCameraMode mode,
            bool modeOverride,
            string logContext)
        {
            if (!TryGetRememberedWatchCameraState(mode, out var cameraState))
            {
                if (!string.IsNullOrEmpty(logContext))
                {
                    ParsekLog.Verbose("CameraFollow",
                        $"Watch camera mode restore skipped ({logContext}): mode={mode} hasSavedState=False");
                }
                return false;
            }

            cameraState.Mode = mode;
            cameraState.UserModeOverride = modeOverride;
            return TryApplySwitchedWatchCameraState(state, cameraState, logContext);
        }

        /// <summary>
        /// The mode a watch starts in on a ghost: the current one when a switch to another ghost
        /// or a chain transfer keeps it (<paramref name="preserveMode"/>), the player chose it
        /// with V or the ghost's class is not read yet, else the ghost's orbit class's
        /// (<see cref="WatchCameraOrbitSwitch.EntryMode"/>, a fresh entry).
        /// </summary>
        internal static WatchCameraMode ResolveSwitchCameraMode(
            WatchCameraMode currentMode,
            bool userModeOverride,
            WatchOrbitClass orbitClass,
            bool preserveMode = false)
        {
            if (preserveMode || userModeOverride || orbitClass == WatchOrbitClass.Unknown)
                return currentMode;
            return WatchCameraOrbitSwitch.EntryMode(orbitClass);
        }

        /// <summary>
        /// Where a captured watch camera state comes from. The flight camera is read only in the
        /// flight view: in map view it is parked (the Mun watch's segment transfer read stock's
        /// 150 km maximum distance there and applied it to the new ghost), so the last state
        /// captured in the flight view is used, or nothing when none was.
        /// </summary>
        internal static WatchCameraCaptureSource ChooseWatchCameraCaptureSource(bool mapViewOn,
            bool hasLastFlightViewState)
        {
            if (!mapViewOn)
                return WatchCameraCaptureSource.Live;
            return hasLastFlightViewState ? WatchCameraCaptureSource.LastFlightView : WatchCameraCaptureSource.None;
        }

        /// <summary>Pure: only a segment transfer (the watch continues) keeps the last flight-view camera state.</summary>
        internal static bool ShouldKeepLastFlightViewStateOnReset(bool exitingForWatchSwitch)
        {
            return exitingForWatchSwitch;
        }

        /// <summary>The one line of a map-view toggle during a watch, with the camera distance either side.</summary>
        internal static string FormatWatchMapViewToggleLine(bool entered, int recordingIndex, bool farWatch,
            double liveDistance, bool hasLastFlightView, double lastFlightViewDistance, WatchCameraMode mode)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera map {0}: rec=#{1} farWatch={2} mode={3} liveDistance={4:F1} lastFlightViewDistance={5}",
                entered ? "entry" : "exit", recordingIndex, farWatch, mode, liveDistance,
                hasLastFlightView ? lastFlightViewDistance.ToString("F1", CultureInfo.InvariantCulture) : "none");
        }

        internal static (float pitch, float heading) CompensateTransferredWatchAngles(
            WatchCameraTransitionState currentState,
            Quaternion newTargetRotation)
        {
            if (currentState.HasWorldOrbitDirection)
                return DecomposeOrbitDirectionInTargetFrame(
                    currentState.WorldOrbitDirection,
                    newTargetRotation);

            if (!currentState.HasTargetRotation)
                return (currentState.Pitch, currentState.Heading);

            return CompensateCameraAngles(
                currentState.TargetRotation,
                newTargetRotation,
                currentState.Pitch,
                currentState.Heading);
        }

        /// <summary>
        /// Builds the canonical framing used when the player enters watch mode on
        /// a ghost for the first time (not a W->W switch). We intentionally do not
        /// transfer angles from the active vessel — an on-pad rocket's camera
        /// basis has nothing to do with the ghost's horizon basis, and decomposing
        /// one into the other produces arbitrary off-axis framings. Instead place
        /// the camera behind the ghost at a fixed default pitch/heading/distance,
        /// which matches the expected "default KSC-side orientation".
        /// </summary>
        internal static WatchCameraTransitionState PrepareFreshWatchCameraState(
            WatchCameraTransitionState currentState,
            WatchOrbitClass orbitClass)
        {
            var mode = ResolveSwitchCameraMode(
                currentState.Mode,
                userModeOverride: false,
                orbitClass);
            return new WatchCameraTransitionState
            {
                Distance = WatchMode.EntryDistance,
                Pitch = WatchMode.EntryPitchDegrees,
                Heading = WatchMode.EntryHeadingDegrees,
                Mode = mode,
                UserModeOverride = false,
                HasTargetRotation = false,
                HasWorldOrbitDirection = false
            };
        }

        private WatchCameraTransitionState ResolveSwitchCameraStateForGhost(
            WatchCameraTransitionState currentState,
            GhostPlaybackState state,
            bool preserveMode = false)
        {
            currentState.Mode = ResolveSwitchCameraMode(
                currentState.Mode,
                currentState.UserModeOverride,
                ReadFreshWatchOrbitClass(state),
                preserveMode);
            return currentState;
        }

        private WatchCameraTransitionState BuildCanonicalFreshWatchCameraState(
            GhostPlaybackState state)
        {
            // default(WatchCameraTransitionState).Mode is Free; PrepareFreshWatchCameraState
            // makes it HorizonLocked on a Surface path by stock's camera rule.
            return PrepareFreshWatchCameraState(
                default(WatchCameraTransitionState),
                ReadFreshWatchOrbitClass(state));
        }

        private bool TryApplySwitchedWatchCameraState(
            GhostPlaybackState state,
            WatchCameraTransitionState cameraState,
            string logContext = null)
        {
            FlightCamera flightCamera = FlightCamera.fetch;
            if (flightCamera == null || state == null)
                return false;

            StopNearModeEase("retarget", log: true);
            currentCameraMode = cameraState.Mode;
            userModeOverride = cameraState.UserModeOverride;

            PrimeWatchTargetOrientation(state);

            Transform watchTarget = GetWatchTarget(state.cameraPivot) ?? state.ghost?.transform;
            var (pitch, heading) = watchTarget != null
                ? CompensateTransferredWatchAngles(cameraState, watchTarget.rotation)
                : (cameraState.Pitch, cameraState.Heading);
            if (watchTarget != null)
                AimCameraAtGhostTarget(flightCamera, watchTarget, logContext ?? "switch");

            flightCamera.SetDistance(cameraState.Distance);
            // pitch / heading are in degrees (Parsek's internal convention); convert
            // to radians for KSP's FlightCamera, which uses radians throughout.
            flightCamera.camPitch = pitch * Mathf.Deg2Rad;
            flightCamera.camHdg = heading * Mathf.Deg2Rad;

            Transform cameraParent = WatchCameraParent(flightCamera);
            if (cameraParent != null && state.cameraPivot != null)
                cameraParent.position = state.cameraPivot.position;

            if (!string.IsNullOrEmpty(logContext))
                LogAppliedWatchCameraTransfer(
                    logContext,
                    state,
                    cameraState,
                    watchTarget,
                    pitch,
                    heading);

            return true;
        }

        internal static bool TryResolveRetargetedWatchAngles(
            bool hasCapturedState,
            WatchCameraTransitionState cameraState,
            Quaternion newTargetRotation,
            out float pitch,
            out float heading)
        {
            pitch = cameraState.Pitch;
            heading = cameraState.Heading;
            if (!hasCapturedState)
                return false;

            // Target-relative, like a segment transfer: stock composes the angles in the frame
            // of reference, never in the target's rotation, and the captured world direction
            // applies them on top of a pivot rotation that already holds them.
            (pitch, heading) = CompensateTransferredWatchAngles(
                MakeWatchCameraStateTargetRelative(cameraState), newTargetRotation);
            return true;
        }

        private bool TryRetargetWatchCameraPreservingState(Transform newTarget)
        {
            FlightCamera flightCamera = FlightCamera.fetch;
            if (flightCamera == null || newTarget == null)
                return false;

            bool hasCapturedState = TryCaptureActiveWatchCameraState(out var cameraState);
            AimCameraAtGhostTarget(flightCamera, newTarget, "retarget");
            if (TryResolveRetargetedWatchAngles(
                    hasCapturedState,
                    cameraState,
                    newTarget.rotation,
                    out var pitchDeg,
                    out var headingDeg))
            {
                flightCamera.camPitch = pitchDeg * Mathf.Deg2Rad;
                flightCamera.camHdg = headingDeg * Mathf.Deg2Rad;
            }

            return true;
        }

        private bool TryRetargetWatchCameraPreservingState(
            GhostPlaybackState state,
            Transform fallbackTarget = null)
        {
            if (state != null)
            {
                // HorizonLocked mode targets horizonProxy, whose rotation is only valid
                // after we prime the replacement ghost for the current frame.
                PrimeWatchTargetOrientation(state);
                Transform target = GetWatchTarget(state.cameraPivot) ?? state.ghost?.transform;
                if (TryRetargetWatchCameraPreservingState(target))
                    return true;
            }

            return TryRetargetWatchCameraPreservingState(fallbackTarget);
        }

        private GhostPlaybackState FindGhostStateByCameraPivot(Transform ghostPivot)
        {
            if (ghostPivot == null)
                return null;

            var ghostStates = host.Engine.ghostStates;
            GhostPlaybackState primary;
            if (ghostStates.TryGetValue(watchedRecordingIndex, out primary)
                && primary != null
                && primary.cameraPivot == ghostPivot)
            {
                return primary;
            }

            List<GhostPlaybackState> overlaps;
            if (host.Engine.TryGetOverlapGhosts(watchedRecordingIndex, out overlaps) && overlaps != null)
            {
                for (int i = 0; i < overlaps.Count; i++)
                {
                    GhostPlaybackState overlap = overlaps[i];
                    // EXCLUDE the boundary-overlap secondary (plan invariant 4): defense-in-depth. The
                    // secondary is never camera-bound so its pivot can't match a watch pivot, but exclude
                    // it explicitly to keep all four watch-selection sites consistent.
                    if (overlap != null && !overlap.isBoundaryOverlapSecondary
                        && overlap.cameraPivot == ghostPivot)
                        return overlap;
                }
            }

            return null;
        }

        /// <summary>
        /// Enter watch mode: point the camera at a ghost vessel.
        /// If already watching the same recording, toggles off (exits watch mode).
        /// If watching a different recording, switches to the new one (preserves camera state).
        /// </summary>
        // Set only for the duration of EnterWatchModeForFarWatch: the far watch moves the drone
        // (the active vessel) to the ghost, so the 50 km entry guard, the same-body term and
        // the loop-phase reset do not apply (the drone already sits at the ghost's current
        // phase).
        private bool farWatchEntryBypass;

        /// <summary>
        /// Watch entry for the far watch (design-far-watch.md 12.2): today's entry with the 50 km
        /// distance guard skipped and no loop-phase reset (the drone was written at the ghost's
        /// current phase, so a reset to the loop start would leave it far from the ghost). The
        /// ghost-state and session-suppression checks still apply. The same-body term does not
        /// decide (<see cref="DecideWatchEntryBodyTerm"/>): the drone was written at the ghost's
        /// position, and its body (the SOI holding that position) can differ from the body the
        /// ghost's recording names near an SOI seam.
        /// </summary>
        internal void EnterWatchModeForFarWatch(int index)
        {
            ParsekLog.Info("CameraFollow", "EnterWatchMode for the far watch: distance guard and loop-phase reset skipped for ghost #"
                + index.ToString(CultureInfo.InvariantCulture));
            farWatchEntryBypass = true;
            try
            {
                EnterWatchMode(index);
            }
            finally
            {
                farWatchEntryBypass = false;
            }
        }

        internal void EnterWatchMode(int index)
        {
            RestoreOrbitCameraForLogic();
            var committed = PlaybackRows.All;
            if (index < 0 || index >= committed.Count) return;

            // Toggle off: if already watching this recording, exit
            if (watchedRecordingIndex == index)
            {
                ExitWatchMode(endReason: WatchEndWarp.ReasonPlayerStop);
                return;
            }

            Recording rec;
            GhostPlaybackState gs;
            if (!TryResolveWatchEntryState(index, committed, out rec, out gs))
                return;

            ShowUnattendedFlightWarningIfNeeded();
            ReleaseShipHullCamera("watch-entry");
            // A step to another ship in a far watch keeps it: the drone stays the active vessel.
            if (!CameraDroneIdentity.Exists)
                ReleaseCameraTools("watch-entry");

            // If already watching a different recording, exit first (switch case -- preserve camera state)
            bool switching = watchedRecordingIndex >= 0 && watchedRecordingIndex != index;
            if (switching)
                SettleModeEaseForGhostSwitch();
            WatchCameraTransitionState switchCameraState = default(WatchCameraTransitionState);
            bool hasSwitchCameraState = switching && TryCaptureActiveWatchCameraState(out switchCameraState);
            LostWatchView lostView = lostWatchView;
            bool lostWatchFound = !switching && enteringForLostWatch && lostView.Valid;
            if (switching)
            {
                if (hasSwitchCameraState)
                {
                    LogCapturedWatchCameraState(
                        "switch-source",
                        index,
                        rec.RecordingId,
                        switchCameraState);
                }
                else
                {
                    ParsekLog.Warn("CameraFollow",
                        $"Watch camera capture unavailable (switch-source): rec=#{index} id={rec.RecordingId ?? "null"}");
                }
            }
            else if (lostWatchFound)
            {
                ResetMapFocusHold();
            }
            else
            {
                // Fresh entry intentionally does NOT capture the active vessel's
                // camera orientation. The player-vessel frame (upright on the pad,
                // for example) is meaningless relative to the ghost's horizon
                // basis, so decomposing one into the other produces arbitrary
                // side-of-vessel framings that flip with velocity direction.
                ParsekLog.Info("CameraFollow",
                    $"Watch camera capture (fresh-entry-source): rec=#{index} id={rec.RecordingId ?? "null"} " +
                    $"using canonical framing (no active-vessel transfer) " +
                    $"pitch={WatchMode.EntryPitchDegrees.ToString("F1", CultureInfo.InvariantCulture)} " +
                    $"hdg={WatchMode.EntryHeadingDegrees.ToString("F1", CultureInfo.InvariantCulture)} " +
                    $"distance={WatchMode.EntryDistance.ToString("F1", CultureInfo.InvariantCulture)}");
                ResetMapFocusHold();
            }
            if (switching && hasSwitchCameraState)
            {
                // Drop the world-direction and apply the captured (pitch, hdg)
                // directly relative to the new target. The captured world-direction
                // path is unreliable here (and on chain transfers — see
                // MakeWatchCameraStateTargetRelative XML doc) because the
                // captured WorldOrbitDirection comes from flightCamera.pivotRotation
                // (KSP body-relative-upright), not the horizon proxy / camera pivot.
                switchCameraState = MakeWatchCameraStateTargetRelative(switchCameraState);
                RememberWatchCameraState(switchCameraState);
            }
            bool preservedHasRememberedFreeCameraState = hasRememberedFreeCameraState;
            WatchCameraTransitionState preservedFreeCameraState = rememberedFreeCameraState;
            bool preservedHasRememberedHorizonLockedCameraState = hasRememberedHorizonLockedCameraState;
            WatchCameraTransitionState preservedHorizonLockedCameraState = rememberedHorizonLockedCameraState;
            Vessel preservedCameraVessel = savedCameraVessel;
            float preservedCameraDistance = savedCameraDistance;
            float preservedCameraPitch = savedCameraPitch;
            float preservedCameraHeading = savedCameraHeading;
            LostWatchView leftView = switching ? TakeViewForLostWatch() : default(LostWatchView);
            if (switching)
            {
                // Another ship is a cut (7.7): no turn of the last picture runs on over it.
                StopWatchCameraRoll("ghost-switch");
                ParsekLog.Info("CameraFollow", $"Switching watch from #{watchedRecordingIndex} to #{index} \"{committed[index].VesselName}\"");
                // The player's choice wins over the kerbal whose eyes are the view.
                ResetKerbalFollow();
                exitingForWatchSwitch = true;
                try
                {
                    ExitWatchMode(skipCameraRestore: true);
                }
                finally
                {
                    exitingForWatchSwitch = false;
                }
            }

            if (!TryStartWatchSession(index, rec, gs, out gs))
            {
                // #895 regression guard. When switching, the block above already
                // ran ExitWatchMode(skipCameraRestore: true), so FlightCamera is
                // still pointed at the PREVIOUS ghost's transform. If that ghost
                // is destroyed this frame (e.g. it reached end-of-playback, or the
                // new target is an out-of-coverage parent-anchored child that can
                // never load), the camera target becomes a destroyed Unity object
                // and stock per-frame systems (FlightGlobals.UpdateInformation,
                // Sun, AmbienceControl, CrewHatchController, UIPartActionController)
                // throw an NRE every frame, flooding the log and freezing the game.
                // Restore the camera to the anchor vessel before bailing so it
                // never references a dead ghost. Fresh entry (!switching) tore
                // nothing down, so the camera is still on the player vessel.
                // While the camera drone holds focus the camera goes to the drone, as on every
                // other exit (design-far-watch.md 7.5): the ship may be packed and far away, and
                // the far watch, finding no watched ghost, hands back on its next tick.
                if (switching)
                {
                    // The old watch is over: a rewatch finds its ship again, in the view it had.
                    lostWatchView = leftView;
                    if (!host.TryRetargetCameraToDroneAfterFailedSwitch())
                        RestoreCameraToAnchorVessel(
                            preservedCameraVessel, preservedCameraDistance,
                            preservedCameraPitch, preservedCameraHeading,
                            context: $"failed-switch rec=#{index} id={rec.RecordingId ?? "null"}");
                    ResetWarpAfterFailedSwitch(index);
                }
                return;
            }

            // Lift the #573 active/source rewind spawn-suppression only after the
            // watch session has actually started. Clearing it earlier would leave
            // the marker gone if TryStartWatchSession fails (visual load failure /
            // policy refusal), breaking the "background ghosts remain suppressed
            // unless explicitly engaged" guarantee.
            // A further ship never spawns: watching it says nothing about its recording.
            if (rec.ShipRowOf == null && ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(rec.Flown))
            {
                ParsekLog.Verbose("CameraFollow",
                    $"Watch entry cleared post-rewind spawn suppression: rec=#{index} " +
                    $"id={rec.RecordingId} vessel=\"{rec.VesselName}\" " +
                    $"(#573 active/source protection lifted; spawn eligibility re-evaluated next frame)");
            }

            if (switching)
            {
                hasRememberedFreeCameraState = preservedHasRememberedFreeCameraState;
                rememberedFreeCameraState = preservedFreeCameraState;
                hasRememberedHorizonLockedCameraState = preservedHasRememberedHorizonLockedCameraState;
                rememberedHorizonLockedCameraState = preservedHorizonLockedCameraState;
            }

            // Save camera state only when entering fresh (not switching between ghosts)
            if (!switching)
            {
                DisarmPostExitCameraProbe();
                savedCameraVessel = BorrowedFocus.FlownVessel();
                savedCameraDistance = ReadShipZoom(FlightCamera.fetch, savedCameraVessel, "watch-entry");
                // Internal convention: store pitch/hdg in degrees (see TryCaptureCurrentFlightCameraState).
                savedCameraPitch = FlightCamera.fetch.camPitch * Mathf.Rad2Deg;
                savedCameraHeading = FlightCamera.fetch.camHdg * Mathf.Rad2Deg;
                savedPivotSharpness = FlightCamera.fetch.pivotTranslateSharpness;
            }
            else
            {
                // Keep Backspace restore pointed at the original player vessel/camera state
                // even after hopping between multiple ghosts in one watch session.
                // Manual W->W retargeting is still the same watch session, so an explicit
                // V-toggle override should stay in force until the user exits watch mode.
                savedCameraVessel = preservedCameraVessel;
                savedCameraDistance = preservedCameraDistance;
                savedCameraPitch = preservedCameraPitch;
                savedCameraHeading = preservedCameraHeading;
            }

            // Disable KSP's internal pivot tracking -- we drive the camera manually
            FlightCamera.fetch.pivotTranslateSharpness = 0f;

            // A switch keeps the mode: the new ghost's first orbit reading, later in this frame,
            // changes it through ChangeWatchCameraMode, at the new mode's own saved view.
            Quaternion switchPivotRotation = Quaternion.identity;
            bool hasSwitchPivotRotation = switching && TryReadCameraPivotRotation(out switchPivotRotation);
            bool restoredSwitchCameraState = switching
                && hasSwitchCameraState
                && TryApplySwitchedWatchCameraState(
                    gs,
                    ResolveSwitchCameraStateForGhost(switchCameraState, gs, preserveMode: true),
                    logContext: "switch-apply");
            if (hasSwitchPivotRotation)
                WriteCameraPivotRotation(switchPivotRotation);
            if (restoredSwitchCameraState)
                PlaceViewForGhostSwitch();
            bool restoredFreshEntryCameraState = !switching
                && (lostWatchFound
                    ? ApplyLostWatchView(gs, lostView)
                    : TryApplySwitchedWatchCameraState(
                        gs,
                        BuildCanonicalFreshWatchCameraState(gs),
                        logContext: "fresh-entry-apply"));

            if (!restoredSwitchCameraState && !restoredFreshEntryCameraState)
            {
                // Fall back to the legacy entry framing if we couldn't capture/apply the
                // source camera basis (for example if FlightCamera was unavailable).
                var watchTarget = GetWatchTarget(gs.cameraPivot) ?? gs.ghost?.transform;
                if (watchTarget != null)
                    AimCameraAtGhostTarget(FlightCamera.fetch, watchTarget, "entry-fallback");
                FlightCamera.fetch.SetDistance(WatchMode.EntryDistance);  // override [75,400] entry clamp
                ParsekLog.Warn("CameraFollow",
                    $"Watch camera transfer fallback: rec=#{index} id={rec.RecordingId ?? "null"} " +
                    $"switching={switching} hasSwitchState={hasSwitchCameraState} " +
                    $"target={watchTarget?.name ?? "null"} " +
                    $"targetPos={(watchTarget != null ? FormatVector3ForLogs(watchTarget.position) : "?")} " +
                    $"targetBasis={(watchTarget != null ? FormatRotationBasisForLogs(watchTarget.rotation) : "basis=?")}");
            }
            if (!switching)
                PlaceEntryViewUnderMap();
            RememberCurrentWatchCameraState();
            watchEntryClassUnread = !switching && ReadFreshWatchOrbitClass(gs) == WatchOrbitClass.Unknown;
            watchEntryUnreadFrames = 0;
            if (lostWatchFound)
                watchEntryClassUnread = false;
            watchStepFirstReading = switching;
            watchStepFrame = switching ? ReadRollFrameCore() : 0;

            var activeWatchTarget = GetWatchTarget(gs.cameraPivot) ?? gs.ghost?.transform;
            watchedOverlapCycleIndex = gs.loopCycleIndex; // track which cycle we're following
            if (activeWatchTarget != null && gs.ghost != null)
            {
                ParsekLog.Info("CameraFollow",
                    $"EnterWatchMode: ghost #{index} \"{committed[index].VesselName}\"" +
                    $" target='{activeWatchTarget.name}' pivotLocal=({activeWatchTarget.localPosition.x:F2},{activeWatchTarget.localPosition.y:F2},{activeWatchTarget.localPosition.z:F2})" +
                    $" ghostPos=({gs.ghost.transform.position.x:F1},{gs.ghost.transform.position.y:F1},{gs.ghost.transform.position.z:F1})" +
                    $" camDist={FlightCamera.fetch.Distance.ToString("F1", CultureInfo.InvariantCulture)}");
            }
            else
            {
                ParsekLog.Info("CameraFollow",
                    $"EnterWatchMode: ghost #{index} \"{committed[index].VesselName}\" waiting for rebuilt camera target");
            }

            // Block inputs that could affect the active vessel
            InputLockManager.SetControlLock(WatchModeLockMask, WatchModeLockId);
            ParsekLog.Verbose("CameraFollow", $"InputLockManager control lock \"{WatchModeLockId}\" set: {WatchModeLockMask}");

            ResetWatchEntryTransientState();

            string body = gs.lastInterpolatedBodyName ?? "?";
            string altStr = gs.lastInterpolatedAltitude.ToString("F0", CultureInfo.InvariantCulture);
            ParsekLog.Info("CameraFollow",
                $"Entering watch mode for recording #{index} \"{committed[index].VesselName}\" \u2014 ghost at alt {altStr}m on {body}");
            LogWatchFocusStateChanged(gs, force: true, context: "enter");
        }

        private bool TryResolveWatchEntryState(
            int index,
            IReadOnlyList<Recording> committed,
            out Recording rec,
            out GhostPlaybackState gs)
        {
            rec = null;
            gs = null;

            // Phase 7 of Rewind-to-Staging (design §3.3): during an active re-fly
            // session, recordings in the session's suppressed subtree have no
            // physical presence — refuse watch-mode entry on them.
            if (SessionSuppressionState.IsActive
                && SessionSuppressionState.IsSuppressedRecordingIndex(PlaybackRows.RecordedIndexOf(index)))
            {
                ParsekLog.Info("ReFlySession",
                    $"Watch mode entry refused: recording #{index} " +
                    $"\"{committed[index].VesselName}\" is session-suppressed by active re-fly");
                return false;
            }

            // Ghost playback state must exist. Hidden-tier ghosts may not currently
            // have a loaded mesh, but watch mode is allowed to force a rebuild.
            var ghostStates = host.Engine.ghostStates;
            if (!ghostStates.TryGetValue(index, out gs) || gs == null)
                return false;

            // Ghost must be on the same body as the active vessel.
            //
            // WATCH-ENTRY-REFUSED-INSIDE-QUOTED-RANGE: this used to be an INLINE duplicate of
            // the term - `gs.lastInterpolatedBodyName != activeBody` - which made it a SECOND
            // reader of the spawn seed, invisible to a grep for `IsGhostOnSameBody`. It is the
            // gate that decides, too: the auto-select conjunction only picks the index, and
            // this is what `EnterWatchMode(index)` itself consults, silently. Leaving it inline
            // while fixing the selector would have made the selector accept a ghost this method
            // then refused without a word - a timeout rather than a refusal. It routes through
            // the one fixed forwarder now, which resolves a not-current reading from the
            // recording's own trajectory.
            //
            // The refusal stays SILENT here by design (the forwarder's own change-keyed
            // `Watch same-body term:` line names the evidence); the DISTANCE guard below is the
            // one that logs, and W1-watch-distance-cutoff's required token depends on reaching it.
            WatchEntryBodyTerm bodyTerm = DecideWatchEntryBodyTerm(IsGhostOnSameBody(index), farWatchEntryBypass);
            if (bodyTerm == WatchEntryBodyTerm.Refuse)
                return false;
            if (bodyTerm == WatchEntryBodyTerm.SkippedForFarWatch)
                LogFarWatchEntryBodyTermSkipped(index);

            rec = committed[index];

            // Distance guard: KSP rendering breaks when camera is far from the active vessel
            // (FloatingOrigin, terrain, atmosphere, skybox are all anchored to active vessel).
            // Refuse new watch entry if the ghost is at or beyond the entry cutoff.
            if (!farWatchEntryBypass && BorrowedFocus.FlownVessel() != null)
            {
                double distMeters = gs.lastDistance;
                if (distMeters <= 0 && gs.ghost != null)
                {
                    distMeters = Vector3d.Distance(
                        gs.ghost.transform.position, BorrowedFocus.FlownVessel().transform.position);
                }
                if (FarWatchDecisions.IsUnknownDistance(distMeters))
                {
                    ParsekLog.Info("CameraFollow", $"EnterWatchMode refused: ghost #{index} "
                        + $"\"{committed[index].VesselName}\" has no readable distance now");
                    return false;
                }
                if (!IsWithinWatchEntryRange(distMeters))
                {
                    float distKm = (float)(distMeters / 1000.0);
                    float maxWatchKm = WatchEnterCutoffMeters / 1000f;
                    ParsekLog.Info("CameraFollow",
                        $"EnterWatchMode refused: ghost #{index} \"{committed[index].VesselName}\" " +
                        $"is {distKm.ToString("F0", CultureInfo.InvariantCulture)}km from active vessel (max {maxWatchKm.ToString("F0", CultureInfo.InvariantCulture)}km)");
                    ParsekLog.ScreenMessage($"Ghost too far to watch ({distKm:F0}km, max {maxWatchKm:F0}km)", 3f);
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// The far watch's entry went past a same-body term that placed the ghost at another body
        /// than the drone (<see cref="DecideWatchEntryBodyTerm"/>): one Info line naming both.
        /// </summary>
        private void LogFarWatchEntryBodyTermSkipped(int index)
        {
            SameBodyTermMemo memo;
            bool hasMemo = sameBodyTermMemoByIndex.TryGetValue(index, out memo);
            string ghostBody = hasMemo ? memo.decision.GhostBodyName : null;
            string activeBody = hasMemo ? memo.activeBodyName : null;
            ParsekLog.Info("CameraFollow",
                "EnterWatchMode for the far watch: same-body term skipped for ghost #"
                + index.ToString(CultureInfo.InvariantCulture)
                + " ghostBody=" + (string.IsNullOrEmpty(ghostBody) ? "(none)" : ghostBody)
                + " activeBody=" + (string.IsNullOrEmpty(activeBody) ? "(none)" : activeBody)
                + " evidence=" + (hasMemo ? DescribeWatchBodyEvidence(memo.decision.Evidence) : "no-state")
                + " (the drone was written at the ghost's position)");
        }

        private static void ShowUnattendedFlightWarningIfNeeded()
        {
            // Flight warning: if active vessel is in an unsafe state, show a brief screen message
            var av = FarWatchPlayerVessel.Resolve();
            if (av != null)
            {
                double pe = av.orbit != null ? av.orbit.PeA : 0;
                double atmoHeight = av.mainBody != null ? av.mainBody.atmosphereDepth : 0;
                if (!IsVesselSituationSafe(av.situation, pe, atmoHeight))
                {
                    ParsekLog.Verbose("CameraFollow", $"Showing flight warning \u2014 active vessel situation: {av.situation}");
                    ParsekLog.ScreenMessage("Your vessel continues unattended", 3f);
                }
            }
        }

        private void ResetWatchEntryTransientState()
        {
            InterruptEndCountdown("watch-entry");
            // Reset entry-time hold and diagnostic state.
            watchEndHoldUntilRealTime = -1;
            watchEndHoldMaxRealTime = -1;
            watchEndHoldPendingActivationUT = double.NaN;
            watchNoTargetFrames = 0;
            watchCutoffConsecutiveFrames = 0;
            watchDistanceUnreadSinceReal = -1f;
            lastLoggedWatchTargetMismatch = null;
            lastLoggedWatchFocusKey = null;
        }

        internal bool TryStartWatchSession(int index, Recording rec, GhostPlaybackState currentState,
            out GhostPlaybackState loadedState)
        {
            loadedState = null;
            if (rec == null || currentState == null)
                return false;

            // If the ghost is currently beyond visual range and the recording loops,
            // reset the loop phase so the ghost starts from the beginning of the recording
            // (at the pad) instead of wherever it is mid-flight (e.g. near the Mun).
            //
            // WATCH-ENTRY-REFUSED-INSIDE-QUOTED-RANGE: that reset is written for an observer
            // near the loop START. Now that the body term resolves from the trajectory, entry
            // also succeeds for an observer at an ARRIVAL PARK whose ghost's current phase is
            // alongside them - and for that shape the loop start is another body tens of
            // thousands of km away, so the reset would teleport the camera cross-body and the
            // exit debounce would auto-exit within frames. ShouldResetLoopPhaseForWatch
            // skips it when the current phase is itself watchable.
            double currentUT = Planetarium.fetch != null
                ? Planetarium.GetUniversalTime()
                : rec.EndUT;
            double watchLoadUT = currentUT;
            bool shouldLoopPlayback = host.ShouldLoopPlaybackForWatch(rec);
            double loopIntervalSeconds = shouldLoopPlayback
                ? host.GetLoopIntervalSecondsForWatch(rec, index)
                : 0.0;
            // #381: overlap dispatch is period < duration, not interval < 0.
            // #409: share the effective-loop-duration helper with ResolveWatchPlaybackUT.
            double watchRecDuration = GhostPlaybackEngine.EffectiveLoopDuration(rec);
            bool usesOverlapLooping = shouldLoopPlayback
                && GhostPlaybackLogic.IsOverlapLoop(loopIntervalSeconds, watchRecDuration);
            bool currentPhaseOnSameBody = IsGhostOnSameBody(index);
            // Through the PACKAGED fallback, not `currentState.lastDistance` raw. The entry gate
            // in TryResolveWatchEntryState deliberately falls back to a live transform measure
            // when the cached distance is unset, and today all four combinations of the two
            // reads agree - but a reset-skip that disagreed with the gate that just admitted the
            // entry is exactly the divergence this seam exists to prevent, so they read the
            // same number by construction rather than by coincidence.
            double currentPhaseDistanceMeters = ResolveWatchDistanceMeters(currentState);
            bool currentPhaseWithinEntryRange =
                IsWithinWatchEntryRange(currentPhaseDistanceMeters);
            bool resetLoopPhaseForWatch = ShouldResetLoopPhaseForWatch(
                zoneBeyond: currentState.currentZone == RenderingZone.Beyond,
                shouldLoopPlayback: shouldLoopPlayback,
                usesOverlapLooping: usesOverlapLooping,
                currentPhaseOnSameBody: currentPhaseOnSameBody,
                currentPhaseWithinEntryRange: currentPhaseWithinEntryRange,
                farWatchEntry: farWatchEntryBypass);
            ParsekLog.Info("CameraFollow",
                $"Watch loop-phase decision: rec=#{index} id={rec.RecordingId ?? "null"} "
                + $"reset={(resetLoopPhaseForWatch ? "T" : "F")} "
                + $"zone={currentState.currentZone} loops={(shouldLoopPlayback ? "T" : "F")} "
                + $"overlap={(usesOverlapLooping ? "T" : "F")} "
                + $"phaseSameBody={(currentPhaseOnSameBody ? "T" : "F")} "
                + $"farWatch={(farWatchEntryBypass ? "T" : "F")} "
                + $"phaseDist={FormatWatchDistanceForLogs(currentPhaseDistanceMeters)}");
            if (resetLoopPhaseForWatch)
            {
                ResetLoopPhaseForWatch(index, currentState, rec);
                watchLoadUT = GhostPlaybackEngine.EffectiveLoopStartUT(rec);
            }
            else
            {
                watchLoadUT = ResolveWatchPlaybackUT(rec, currentState, watchLoadUT, index);
            }

            if (!host.Engine.EnsureGhostVisualsLoadedForWatch(index, rec, watchLoadUT,
                currentUT: currentUT,
                forceRebuildLoadedVisuals: resetLoopPhaseForWatch))
                return false;

            host.Engine.ghostStates.TryGetValue(index, out loadedState);
            return TryCommitWatchSessionStart(index, rec, loadedState);
        }

        internal bool TryCommitWatchSessionStart(int index, Recording rec, GhostPlaybackState loadedState)
        {
            if (rec == null || loadedState == null)
                return false;

            ClearLineageProtection();
            watchedRecordingIndex = index;
            watchedRecordingId = rec.RecordingId;
            watchedIdentityGuid = VesselLaunchIdentity.NormalizeGuid(rec.RecordedVesselGuid);
            ParsekLog.Verbose("Watch",
                $"Watch session identity: #{index} \"{rec.VesselName}\" id={rec.RecordingId} " +
                $"identity={(watchedIdentityGuid ?? "unknown")}");
            watchStartTime = RealtimeNow();

            // Reset camera mode state for new watch session
            userModeOverride = false;
            suppressAutoModeAfterChainTransfer = false;
            ResetWatchOrbitClass();
            watchStepFirstReading = false;
            lostWatchView = default(LostWatchView);
            // The hand-back's keep belongs to the ghost it was carried onto (set after this entry).
            watchOrbitFirstReadingKeepsMode = false;
            currentCameraMode = WatchCameraMode.Free; // the entry framing picks the mode by the orbit class
            ClearRememberedWatchCameraStates();
            StopNearModeEase("watch-start", log: true);
            StopWatchCameraRoll("watch-start");
            lastLoggedHorizonVectorKey = null;
            ResetHorizonEase();
            // Reset the one-shot EnsureGhostOrbitRenderers latch on every watch
            // session start. Entering watch while map view is already open primes
            // pendingMapFocusRestore to true without an off→on transition, so
            // UpdateMapFocusRestore's in-place reset wouldn't fire — a stale
            // latch from the previous session would then skip renderer creation
            // until the player toggles map view.
            ensureGhostOrbitRenderersAttempted = false;
            (lastMapViewEnabled, pendingMapFocusRestore) =
                InitializeMapFocusRestoreState(MapView.MapIsEnabled);
            return true;
        }

        internal void FinalizeAutomaticExitForTesting() =>
            ResetWatchState(preserveLineageProtection: true, destroyOverlapAnchor: false);

        private void ResetWatchState(bool preserveLineageProtection, bool destroyOverlapAnchor)
        {
            watchMapViewSeen = false;
            // A switch to another ship keeps the chosen camera when that ship has it too.
            if (!exitingForWatchSwitch)
                DropMountedCamera("watch-over");
            // The last flight-view camera state is one watch's: a segment transfer keeps it (it
            // captured before this reset and may transfer again in map view), any other exit drops
            // it, so a later watch never applies an earlier watch's view.
            if (!ShouldKeepLastFlightViewStateOnReset(exitingForWatchSwitch))
                hasLastFlightViewCameraState = false;
            if (preserveLineageProtection)
                PreserveLineageProtectionOnExit();
            else
                ClearLineageProtection();

            watchedRecordingIndex = -1;
            watchedRecordingId = null;
            watchedIdentityGuid = null;
            watchedOverlapCycleIndex = -1;
            overlapRetargetAfterUT = -1;
            DropLineEndHold();
            stationHoldRecordingId = null;
            // Tidiness, not correctness: the memo is already keyed on Time.frameCount, so a
            // stale entry can never be read on a later frame. Dropping it here keeps the
            // dictionary from carrying indices of recordings a supersede or delete has since
            // renumbered, for the rest of the scene.
            sameBodyTermMemoByIndex.Clear();
            if (destroyOverlapAnchor)
                DestroyOverlapCameraAnchor();
            else
                overlapCameraAnchor = null;
            // The cycle bridge is only ever a stand-in for a ghost transform that no longer
            // exists; a session teardown that keeps the camera on it (destroyOverlapAnchor
            // false, i.e. a watch switch) would leave the SAME dangling-target hazard the
            // bridge exists to prevent, so it follows the overlap anchor's contract exactly.
            if (destroyOverlapAnchor)
                DestroyWatchCycleBridgeAnchor();
            else
                watchCycleBridgeAnchor = null;
            overlapBridgeLastRetryFrame = -1;
            savedCameraVessel = null;
            savedCameraDistance = 0f;
            savedCameraPitch = 0f;
            savedCameraHeading = 0f;
            watchEndHoldUntilRealTime = -1;
            watchEndHoldMaxRealTime = -1;
            watchEndHoldPendingActivationUT = double.NaN;
            watchNoTargetFrames = 0;
            watchCutoffConsecutiveFrames = 0;
            watchDistanceUnreadSinceReal = -1f;
            // watchCycleCursorRecordingId is NOT cleared here: a switching
            // ExitWatchMode (skipCameraRestore=true) called from inside
            // EnterWatchMode while the W-cycle is in flight must preserve the
            // cursor so the next press advances correctly. Full exits clear
            // the cursor explicitly in ExitWatchMode below.
            currentCameraMode = WatchCameraMode.Free;
            userModeOverride = false;
            suppressAutoModeAfterChainTransfer = false;
            ResetWatchOrbitClass();
            ClearRememberedWatchCameraStates();
            StopNearModeEase("watch-reset", log: true);
            StopWatchCameraRoll("watch-reset");
            lastLoggedWatchTargetMismatch = null;
            lastLoggedWatchFocusKey = null;
            lastLoggedHorizonVectorKey = null;
            ResetHorizonEase();
            lastMapViewEnabled = false;
            pendingMapFocusRestore = false;
            ensureGhostOrbitRenderersAttempted = false;
            EndMapFocusHoldOnReset();
        }

        /// <summary>
        /// The vessel name the watch-exit line names: the saved camera vessel's when one
        /// was saved, else the active vessel's. Stock keeps a stock craft's name as its
        /// "#autoLOC_..." key until display time, so the name goes through the localizer.
        /// </summary>
        internal static string ResolveWatchExitTargetName(
            bool hasSavedCameraVessel, string savedVesselName, string activeVesselName)
        {
            string raw = hasSavedCameraVessel ? savedVesselName : activeVesselName;
            if (raw == null)
                return hasSavedCameraVessel ? null : "unknown";
            return Recording.ResolveLocalizedName(raw);
        }

        private void RestoreCameraAfterWatchExit(bool skipCameraRestore)
        {
            FlightCamera flightCamera = GetFlightCameraSafe();
            if (flightCamera != null)
                flightCamera.pivotTranslateSharpness = savedPivotSharpness;

            if (skipCameraRestore)
                return;

            var committed = PlaybackRows.All;
            Vessel activeVessel = GetActiveVesselSafe();
            string recVesselName = watchedRecordingIndex < committed.Count
                ? committed[watchedRecordingIndex].VesselName : "?";
            string targetName = ResolveWatchExitTargetName(
                savedCameraVessel != null, savedCameraVessel?.vesselName, activeVessel?.vesselName);
            ParsekLog.Info("CameraFollow",
                $"Exiting watch mode for recording #{watchedRecordingIndex} \"{recVesselName}\" \u2014 returning to {targetName}");

            if (flightCamera == null)
                return;

            if (savedCameraVessel != null && savedCameraVessel.gameObject != null)
            {
                flightCamera.SetTargetVessel(savedCameraVessel);
                ReleaseNearFrameForExit(flightCamera, activeVessel, "watch-exit");
                flightCamera.SetDistance(savedCameraDistance);
                // savedCameraPitch / savedCameraHeading are stored in degrees; KSP wants radians.
                flightCamera.camPitch = savedCameraPitch * Mathf.Deg2Rad;
                flightCamera.camHdg = savedCameraHeading * Mathf.Deg2Rad;
                ParsekLog.Verbose("CameraFollow",
                    $"FlightCamera.SetTargetVessel restored to {savedCameraVessel.vesselName}, distance={savedCameraDistance.ToString("F1", CultureInfo.InvariantCulture)}");
            }
            else if (activeVessel != null)
            {
                flightCamera.SetTargetVessel(activeVessel);
                ParsekLog.Verbose("CameraFollow",
                    $"FlightCamera.SetTargetVessel restored to {activeVessel.vesselName}, distance={savedCameraDistance.ToString("F1", CultureInfo.InvariantCulture)}");
            }
            else
            {
                return;
            }

            ArmPostExitCameraProbe($"rec=#{watchedRecordingIndex} \"{recVesselName}\" -> {targetName}");
        }

        /// <summary>
        /// Points FlightCamera back at the anchor (player) vessel, falling back to
        /// the current active vessel when the preferred vessel is gone. Used by the
        /// failed-switch recovery in <see cref="EnterWatchMode"/>: a switch tears
        /// down the previous session with skipCameraRestore=true (camera still bound
        /// to the previous ghost), and if the new session fails to start the camera
        /// would otherwise reference a ghost transform that may be destroyed the same
        /// frame, triggering a stock per-frame NRE storm and freezing the game.
        /// </summary>
        private void RestoreCameraToAnchorVessel(
            Vessel preferredVessel,
            float distance,
            float pitchDegrees,
            float headingDegrees,
            string context)
        {
            FlightCamera flightCamera = GetFlightCameraSafe();
            if (flightCamera == null)
                return;

            Vessel target = (preferredVessel != null && preferredVessel.gameObject != null)
                ? preferredVessel
                : GetActiveVesselSafe();
            if (target == null || target.gameObject == null)
            {
                ParsekLog.Warn("CameraFollow",
                    $"Watch camera anchor restore ({context}): no live vessel to target; camera left as-is");
                return;
            }

            flightCamera.SetTargetVessel(target);
            ReleaseNearFrameForExit(flightCamera, GetActiveVesselSafe(), context);
            if (distance > 0f)
                flightCamera.SetDistance(distance);
            // Stored pitch/hdg are degrees (see TryCaptureCurrentFlightCameraState); KSP wants radians.
            flightCamera.camPitch = pitchDegrees * Mathf.Deg2Rad;
            flightCamera.camHdg = headingDegrees * Mathf.Deg2Rad;
            ParsekLog.Info("CameraFollow",
                $"Watch camera anchor restore ({context}): target={target.vesselName} " +
                $"distance={distance.ToString("F1", CultureInfo.InvariantCulture)}");
        }

        /// <summary>
        /// Resets the loop phase offset so a beyond-range looping ghost restarts from
        /// the beginning of the recording when the player enters watch mode.
        /// </summary>
        private void ResetLoopPhaseForWatch(int index, GhostPlaybackState gs, Recording rec)
        {
            double currentUT = Planetarium.GetUniversalTime();
            if (!host.TryGetLoopScheduleForWatch(
                    rec,
                    index,
                    out _,
                    out double scheduleStartUT,
                    out _,
                    out double intervalSeconds))
            {
                return;
            }

            // #381: cycleDuration = launch-to-launch period (clamped). Dead-code fallback removed.
            double cycleDuration = Math.Max(intervalSeconds, LoopTiming.MinCycleDuration);

            var loopPhaseOffsets = host.Engine.loopPhaseOffsets;

            // Current elapsed time (with any existing offset)
            double elapsed = currentUT - scheduleStartUT;
            double existingOffset;
            if (loopPhaseOffsets.TryGetValue(index, out existingOffset))
                elapsed += existingOffset;

            // Compute where we are in the current cycle
            int curCycle = (int)Math.Floor(elapsed / cycleDuration);
            if (curCycle < 0) curCycle = 0;
            double cycleTime = elapsed - (curCycle * cycleDuration);

            // Shift elapsed so cycleTime becomes 0 (= recording start)
            double newOffset = (existingOffset) - cycleTime;
            loopPhaseOffsets[index] = newOffset;

            // Re-show the ghost so the camera has something to target
            PrimeLoopWatchResetState(gs);

            ParsekLog.Info("CameraFollow",
                string.Format(CultureInfo.InvariantCulture,
                    "Watch mode loop reset: ghost #{0} \"{1}\" cycleTime={2:F1}s -> offset={3:F1}s (ghost repositioned to recording start)",
                    index, rec.VesselName, cycleTime, newOffset));
        }

        internal static void PrimeLoopWatchResetState(GhostPlaybackState state)
        {
            if (state == null)
                return;

            state.currentZone = RenderingZone.Physics;
            state.playbackIndex = 0;
            state.partEventIndex = 0;
            state.loopPartMaskCursor = -1;
            state.pauseHidden = false;
            state.explosionFired = false;
        }

        /// <summary>
        /// Exit watch mode: return camera to the active vessel.
        /// When skipCameraRestore is true (switching between ghosts), the camera is not restored.
        /// <paramref name="endReason"/> names the end for the watch-end warp rule
        /// (<see cref="WatchEndWarp"/>): a camera back on the ship sets time warp to 1x unless the
        /// reason is a keep reason; null is a plain watch exit.
        /// </summary>
        internal void ExitWatchMode(bool skipCameraRestore = false, bool preserveLineageProtection = false,
            string endReason = null)
        {
            // Mission Rewatch (owner rulings 2026-12-01 15:34Z, 2026-12-09 22:50Z): only the
            // pause menu's exits leave a rewatch, so a player's watch exit (Stop Watching, a W*
            // toggle, Watch on the watched ghost) is refused; the far watch's own exits carry
            // other reasons and pass.
            if (watchedRecordingIndex >= 0 && RewatchMissionOnly.RefusesWatchExit(
                    host != null && host.IsRewatchForWatch && RewatchHooks.CallIsInVisitFlight(),
                    string.Equals(endReason, WatchEndWarp.ReasonPlayerStop, StringComparison.Ordinal)))
            {
                ParsekLog.Info(RewatchDecisions.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Watch exit refused rec=#{0}: only the pause menu leaves a rewatch", watchedRecordingIndex));
                return;
            }
            // The Watching box stops drawing with watch mode: free its click block and drop
            // any drag before anything else, even when no ghost is watched.
            ReleaseWatchOverlayInput("watch-exit");
            if (watchedRecordingIndex < 0) return;
            RestoreOrbitCameraForLogic();
            // An end spawn's countdown still hands the vessel over (its own exit ends the watch).
            if (TryCompleteEndSpawnCountdownEarly(WatchEndWarp.NearReasonToken(endReason), skipCameraRestore))
                return;
            InterruptEndCountdown(WatchEndWarp.NearReasonToken(endReason));
            NoteViewForLostWatch();
            // While the camera drone is the active vessel the normal restore would go to the drone
            // or a ghost transform: skip it and re-target the drone in this same frame below; the
            // ship's camera comes back at the far-watch hand-back (design 7.5). While the drone
            // exists but is not active (spawning, hand-over, teardown, abort) the camera goes back
            // to the active vessel as on any exit, never left under a ghost.
            bool droneExists = CameraDroneIdentity.Exists;
            bool droneActive = droneExists && IsActiveVesselCameraDrone();
            bool skipRestore = ShouldSkipCameraRestoreOnWatchExit(skipCameraRestore, droneExists, droneActive);
            if (skipRestore && !skipCameraRestore)
                ParsekLog.Info("CameraFollow", "watch exit while the camera drone is the active vessel: normal camera restore skipped");
            else if (droneExists && !droneActive && !skipCameraRestore)
                ParsekLog.Info("CameraFollow", "watch exit while the camera drone exists but is not active: camera restored to the active vessel");
            skipCameraRestore = skipRestore;
            // Owner ruling 2026-12-01: a watch that ends with the camera back on the ship goes to 1x.
            bool resetWarp = WatchEndWarp.NearExitResetsWarp(!skipCameraRestore, exitingForWatchSwitch, droneExists, endReason);
            RestoreCameraAfterWatchExit(skipCameraRestore);

            // Remove input locks
            RemoveWatchModeControlLockSafe();
            ParsekLog.Verbose("CameraFollow", $"InputLockManager control lock \"{WatchModeLockId}\" removed");

            ResetWatchState(preserveLineageProtection, destroyOverlapAnchor: true);
            // Full exits drop the W-cycle cursor. Switching exits (called from
            // inside EnterWatchMode with skipCameraRestore=true) intentionally
            // do not, so a cycle in flight survives the internal switch.
            if (!skipCameraRestore)
                watchCycleCursorRecordingId = null;

            if (resetWarp)
            {
                if (host != null)
                    host.ScheduleWatchEndWarpReset(WatchEndWarp.NearReasonToken(endReason));
            }
            else if (!exitingForWatchSwitch)
            {
                ParsekLog.Verbose(WatchEndWarp.Tag, string.Format(CultureInfo.InvariantCulture,
                    "watch end: near watch exit keeps time warp reason={0} cameraToShip={1} drone={2}",
                    WatchEndWarp.NearReasonToken(endReason), !skipCameraRestore, droneExists));
            }

            if (droneExists && !exitingForWatchSwitch)
            {
                // One teardown owns every far-watch exit (pattern A5): the host, which owns
                // the far watch, ends it and re-targets the camera.
                if (host != null)
                    host.EndFarWatchOnWatchExit();
            }
        }

        /// <summary>
        /// A switch to another ghost that did not start after the old watch had ended is a watch
        /// end on the ship (owner ruling 2026-12-01): the old watch's own exit kept the rate for
        /// the switch. With a camera drone the far watch's hand-back owns the warp.
        /// </summary>
        internal void ResetWarpAfterFailedSwitch(int index)
        {
            bool reset = WatchEndWarp.NearExitResetsWarp(cameraRestoredToShip: true, switchingWatch: false,
                droneExists: CameraDroneIdentity.Exists, endReason: WatchEndWarp.ReasonSwitchFailed);
            ParsekLog.Info(WatchEndWarp.Tag, string.Format(CultureInfo.InvariantCulture,
                "watch end: the switch to #{0} did not start and the old watch is over; {1}",
                index, reset ? "time warp goes to 1x" : "the far watch ends and sets the time warp"));
            if (reset && !ReferenceEquals(host, null))
                host.ScheduleWatchEndWarpReset(WatchEndWarp.ReasonSwitchFailed);
        }

        /// <summary>
        /// A watch exit skips the normal camera restore when the caller asked for it (a switch or
        /// a transfer) or while the camera drone is the active vessel; a drone that exists but is
        /// not active does not skip it (the camera would stay under the ghost).
        /// </summary>
        internal static bool ShouldSkipCameraRestoreOnWatchExit(bool requestedSkip, bool droneExists, bool droneActive)
        {
            return requestedSkip || (droneExists && droneActive);
        }

        private static bool IsActiveVesselCameraDrone()
        {
            Vessel active = GetActiveVesselSafe();
            return active != null && CameraDroneIdentity.IsDrone(active.persistentId, active.id);
        }

        /// <summary>Far watch: the map camera follows the watched ghost again after the hand-over (12.1).</summary>
        internal void RequestMapFocusRestoreForFarWatch()
        {
            if (watchedRecordingIndex < 0) return;
            pendingMapFocusRestore = true;
            ensureGhostOrbitRenderersAttempted = false;
            ParsekLog.Verbose("CameraFollow", "far watch requested a map focus restore on the watched ghost");
        }

        /// <summary>The camera values watch mode saved at entry (the player ship's), for the far-watch hand-back.</summary>
        internal bool TryGetSavedCameraForFarWatch(
            out Vessel vessel, out float distance, out float pitchDegrees, out float headingDegrees)
        {
            vessel = savedCameraVessel;
            distance = savedCameraDistance;
            pitchDegrees = savedCameraPitch;
            headingDegrees = savedCameraHeading;
            return watchedRecordingIndex >= 0 && savedCameraVessel != null;
        }

        /// <summary>
        /// Advances watch mode to the next watchable ghost. Bound to W in flight.
        /// Uses the same eligibility predicate as the group W button (not debris,
        /// active ghost, same body, within visual range). Logs the press outcome
        /// for diagnostics.
        /// </summary>
        internal void CycleToNextWatchable()
        {
            if (!IsWatchingGhost)
                return;
            // Mission Rewatch (owner ruling 2026-12-09 22:50Z, design-mission-rewatch.md 2): W
            // does nothing; [ and ] step through the mission's vessels (StepRewatchMember).
            if (host != null && host.IsRewatchForWatch && RewatchHooks.CallVisitMissionTreeId() != null)
            {
                ParsekLog.Info(RewatchDecisions.Tag, string.Format(CultureInfo.InvariantCulture,
                    "W does nothing in a rewatch (rec=#{0}): [ or ] step through the mission's vessels",
                    watchedRecordingIndex));
                return;
            }
            if (TryCycleToNewerMissionCopyInFarWatch())
                return;
            if (TryCycleToNewerOverlapCopyInFarWatch(PlaybackRows.All))
                return;

            var committed = PlaybackRows.All;
            Func<int, bool> isEligible = idx =>
            {
                if (idx < 0 || idx >= committed.Count) return false;
                var r = committed[idx];
                if (r == null || r.IsDebris) return false;
                if (!HasActiveGhost(idx)) return false;
                // A controlled-decoupled child (IsDebris=false, ParentAnchorRecordingId!=null)
                // passes the IsDebris filter but may be out of authored coverage at the
                // current UT, in which case the engine retired it and watch entry would
                // fail. Skip it so the cycle never steers the camera onto a target it
                // cannot enter (#895 regression).
                if (IsGhostCoverageRetired(idx)) return false;
                if (!IsGhostOnSameBody(idx)) return false;
                if (!IsGhostWithinVisualRange(idx)) return false;
                return idx == watchedRecordingIndex || IsGhostNearWatchedGhost(idx);
            };

            CycleResolution resolution = ResolveCycleTarget(
                committed, isEligible, watchedRecordingIndex, watchCycleCursorRecordingId);

            string watchedName = watchedRecordingIndex >= 0 && watchedRecordingIndex < committed.Count
                ? committed[watchedRecordingIndex]?.VesselName ?? "?"
                : "?";

            if (!resolution.HasTarget)
            {
                string reason = resolution.IsToggleOff
                    ? "only the current target is eligible"
                    : (resolution.TotalEligible == 0
                        ? "no eligible ghosts"
                        : "resolved next id could not be mapped to an index");
                ParsekLog.Info("CameraFollow",
                    $"WatchCycle: no advance from #{watchedRecordingIndex} \"{watchedName}\" " +
                    $"({reason}; total={resolution.TotalEligible})");
                return;
            }

            string nextName = committed[resolution.NextIndex]?.VesselName ?? "?";
            ParsekLog.Info("CameraFollow",
                $"WatchCycle: advancing from #{watchedRecordingIndex} \"{watchedName}\" " +
                $"to #{resolution.NextIndex} \"{nextName}\" " +
                $"(pos={resolution.Position}/{resolution.TotalEligible}, wrap={resolution.IsWrap})");

            // Advance the cursor BEFORE invoking EnterWatchMode. The cursor is a
            // rotation hint, not a "currently watched" claim: advancing it on
            // every press (success or failure) keeps the cycle moving forward
            // through stuck targets (visuals refused to load, target slipped out
            // of entry range between resolve and entry, etc.) instead of looping
            // on a single bad pick.
            //
            // ResetWatchState no longer clears the cursor, and ExitWatchMode
            // only clears it on full exits (not the switching skip-camera path
            // EnterWatchMode runs when handing off between ghosts), so the
            // cursor survives the internal switching ExitWatchMode here.
            watchCycleCursorRecordingId = resolution.NextRecordingId;
            // In a far watch W takes the same decision as the W buttons (12.2): a hand-back when
            // the next ghost is within 30 km of the ship, a follow switch when it is far, a
            // refusal outside Following.
            if (host != null && host.IsFarWatchRunningForWatch)
            {
                ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                    "WatchCycle: far watch running state={0}; W routed through the watch decision to #{1}",
                    host.FarWatchStateNameForWatch, resolution.NextIndex));
                host.EnterWatchMode(resolution.NextIndex);
                return;
            }
            EnterWatchMode(resolution.NextIndex);
        }

        /// <summary>
        /// [ or ] in a Mission Rewatch (design-mission-rewatch.md 2, owner ruling 2026-12-09
        /// 22:50Z): ] the next, [ the previous flying vessel or EVA kerbal of the rewatched
        /// mission, in launch order from the watched one (debris skipped, any body, any range:
        /// the far watch moves the drone to it), wrapping; a no-op, logged, when there is no
        /// other. Returns true when it stepped. Outside a rewatch's visit it does nothing.
        /// </summary>
        internal bool StepRewatchMember(bool backward)
        {
            string key = backward ? "[" : "]";
            string rewatchTreeId = IsWatchingGhost && host != null && host.IsRewatchForWatch
                ? RewatchHooks.CallVisitMissionTreeId() : null;
            if (rewatchTreeId == null)
            {
                ParsekLog.Verbose(RewatchDecisions.Tag, "Cycle key " + key
                    + " pressed with no rewatch ghost watched: nothing to step");
                return false;
            }
            return CycleToNextRewatchMember(RecordingStore.CommittedRecordings, rewatchTreeId, backward, key);
        }

        private bool CycleToNextRewatchMember(IReadOnlyList<Recording> committed, string rewatchTreeId,
            bool backward, string key)
        {
            // A loop repeat past the line's original pass is not the mission flying (owner item
            // 5, design-mission-rewatch.md 14).
            double nowUT = Planetarium.GetUniversalTime();
            Func<int, bool> isEligible = idx =>
            {
                if (idx < 0 || idx >= committed.Count) return false;
                var r = committed[idx];
                if (r == null) return false;
                bool member = RewatchMissionOnly.IsMember(rewatchTreeId, r.TreeId);
                return RewatchMissionOnly.IsCycleCandidate(member, r.IsDebris,
                    member && HasActiveGhost(idx), member && IsGhostCoverageRetired(idx),
                    member ? RewatchHooks.CallMemberLineEndUT(r.RecordingId) : double.NaN, nowUT);
            };
            // The step is from the watched vessel (the far watch can move on along a chain by
            // itself), so ] and [ are each other's undo.
            string watchedId = watchedRecordingIndex >= 0 && watchedRecordingIndex < committed.Count
                ? committed[watchedRecordingIndex]?.RecordingId : null;
            CycleResolution resolution = ResolveCycleTarget(
                committed, isEligible, watchedRecordingIndex, watchedId ?? watchCycleCursorRecordingId, backward);
            if (!resolution.HasTarget)
            {
                ParsekLog.Info(RewatchDecisions.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Cycle key {0}: no other vessel of the mission is flying (from rec=#{1}, flying={2})",
                    key, watchedRecordingIndex, resolution.TotalEligible));
                return false;
            }
            watchCycleCursorRecordingId = resolution.NextRecordingId;
            ParsekLog.Info(RewatchDecisions.Tag, string.Format(CultureInfo.InvariantCulture,
                "Step from=#{0} to=#{1} via={2} (pos={3}/{4}, wrap={5})", watchedRecordingIndex, resolution.NextIndex,
                key, resolution.Position, resolution.TotalEligible, resolution.IsWrap));
            host.EnterWatchMode(resolution.NextIndex);
            return true;
        }

        /// <summary>
        /// The rewatched mission's ghost rows for the next-ship pick (design-mission-rewatch.md 14):
        /// every recording of the mission's tree, debris included (the pick drops it), with its
        /// live ghost facts: drawn (a playback state whose coverage is not retired), the body
        /// (the watched ship's when the ghost is on the drone's body), and the straight-line
        /// distance from the camera (the drone stands at the watched ship). The line ends come
        /// from the session's Profile lines.
        /// </summary>
        internal List<RewatchNextShipCandidate> CollectRewatchShipRows(string rewatchTreeId, string watchedBody)
        {
            var rows = new List<RewatchNextShipCandidate>();
            if (string.IsNullOrEmpty(rewatchTreeId) || host == null || host.Engine == null)
                return rows;
            var committed = RecordingStore.CommittedRecordings;
            var ghostStates = host.Engine.ghostStates;
            int ghosts = 0;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording r = committed[i];
                if (r == null || !RewatchMissionOnly.IsMember(rewatchTreeId, r.TreeId))
                    continue;
                GhostPlaybackState s;
                bool has = ghostStates.TryGetValue(i, out s) && s != null;
                bool drawn = has && !s.anchorRetiredThisFrame;
                string body = null;
                if (drawn && !r.IsDebris)
                {
                    ghosts++;
                    if (IsGhostOnSameBody(i))
                        body = watchedBody;
                    else
                    {
                        body = s.lastInterpolatedBodyName;
                        // A stale cached name that reads as the watched body is not evidence.
                        if (string.Equals(body, watchedBody, StringComparison.Ordinal))
                            body = "(other)";
                    }
                }
                rows.Add(new RewatchNextShipCandidate
                {
                    RecordingId = r.RecordingId,
                    Name = r.VesselName,
                    Body = body,
                    // double.MaxValue is the engine's "no mesh to measure to".
                    Distance = drawn && s.lastDistance > 0.0 && s.lastDistance < double.MaxValue
                        ? s.lastDistance : double.NaN,
                    LineEndUT = double.NaN,
                    LineStartUT = double.NaN,
                    Debris = r.IsDebris,
                    HasGhost = drawn,
                });
            }
            // The wait for the ghosts reads the rows every Update; a changed count prints at once.
            ParsekLog.VerboseRateLimited(RewatchDecisions.Tag,
                "next-ship-rows|" + rows.Count.ToString(CultureInfo.InvariantCulture)
                    + "|" + ghosts.ToString(CultureInfo.InvariantCulture),
                string.Format(CultureInfo.InvariantCulture,
                "NextShip rows tree={0} rows={1} drawnShips={2} watchedBody={3}",
                rewatchTreeId, rows.Count, ghosts, watchedBody ?? "(none)"));
            return rows;
        }

        /// <summary>Test seam: the next-ship jump's watch entry (null = the host's far-watch-routed entry).</summary>
        internal Action<int> NextShipEnterForTesting;

        /// <summary>
        /// The next-ship jump (design 14): the camera moves to the rewatched mission's recording
        /// <paramref name="recordingId"/> through the far watch's own W decision, as [ ] moves
        /// it (the far watch follows it). It does not need a ghost watched: after a crash the
        /// wreck hold's expiry has exited the watch while the visit's far watch stays in
        /// Following and holds the drone (<c>HoldRewatchDroneWithoutTarget</c>), and the jump
        /// then enters the watch afresh on the new ship, the way the visit's first entry does.
        /// False, logged, when the visit, the recording or its drawn ghost is not there, or the
        /// watch did not take the entry (<see cref="RewatchDecisions.NextShipTransferRefusal"/>).
        /// </summary>
        internal bool TransferRewatchToRecording(string recordingId, string via = "next-ship")
        {
            if (string.IsNullOrEmpty(via))
                via = "next-ship";
            // A reference test (not Unity's destroyed-object ==): the host owns this controller.
            bool rewatchFarWatch = !ReferenceEquals(host, null) && host.IsRewatchForWatch;
            string rewatchTreeId = rewatchFarWatch ? RewatchHooks.CallVisitMissionTreeId() : null;
            var committed = RecordingStore.CommittedRecordings;
            int idx = -1;
            for (int i = 0; recordingId != null && i < committed.Count; i++)
                if (committed[i] != null && string.Equals(committed[i].RecordingId, recordingId, StringComparison.Ordinal))
                {
                    idx = i;
                    break;
                }
            bool found = idx >= 0;
            bool member = found && RewatchMissionOnly.IsMember(rewatchTreeId, committed[idx].TreeId);
            string refusal = RewatchDecisions.NextShipTransferRefusal(rewatchFarWatch, rewatchTreeId, found,
                found ? committed[idx].TreeId : null,
                member && HasActiveGhost(idx), member && IsGhostCoverageRetired(idx));
            if (refusal != null)
            {
                string refusedLine = string.Format(CultureInfo.InvariantCulture,
                    "Step to rec={0} via={1} refused: {2}", recordingId ?? "(none)", via, refusal);
                // A Profile jump's follow retries every Update while its row's ghost is not built
                // yet (design-mission-rewatch.md 13.9): one line per recording and reason.
                if (string.Equals(via, RewatchSession.JumpFollowVia, StringComparison.Ordinal))
                    ParsekLog.InfoRateLimited(RewatchDecisions.Tag,
                        "step-refused|" + via + "|" + (recordingId ?? "(none)") + "|" + refusal, refusedLine);
                else
                    ParsekLog.Info(RewatchDecisions.Tag, refusedLine);
                return false;
            }
            int from = watchedRecordingIndex;
            watchCycleCursorRecordingId = recordingId;
            ParsekLog.Info(RewatchDecisions.Tag, string.Format(CultureInfo.InvariantCulture,
                "Step from=#{0} to=#{1} via={2} rec={3}", from, idx, via, recordingId));
            if (NextShipEnterForTesting != null)
                NextShipEnterForTesting(idx);
            else
            {
                bool playerHeldMapFocus = TrackPlayerMapFocus();
                enteringForLostWatch = string.Equals(via, RewatchSession.LostWatchVia, StringComparison.Ordinal);
                try
                {
                    host.EnterWatchMode(idx);
                }
                finally
                {
                    enteringForLostWatch = false;
                }
                if (IsWatchingGhost && watchedRecordingIndex == idx)
                    KeepMapFocusAcrossHandOver(playerHeldMapFocus);
            }
            if (IsWatchingGhost && watchedRecordingIndex == idx)
                return true;
            ParsekLog.Info(RewatchDecisions.Tag, string.Format(CultureInfo.InvariantCulture,
                "Step to rec={0} via={1} refused: {2} (from=#{3} watching={4} watched=#{5} farWatch={6})",
                recordingId, via, RewatchDecisions.NextShipRefusalEntryNotTaken, from, IsWatchingGhost,
                watchedRecordingIndex, host.FarWatchStateNameForWatch));
            return false;
        }

        /// <summary>
        /// Determines whether a vessel's flight situation is safe for unattended flight.
        /// Safe means the vessel will not crash or deorbit while the player watches a ghost.
        /// </summary>
        internal static bool IsVesselSituationSafe(Vessel.Situations situation, double periapsis, double atmosphereAltitude)
        {
            switch (situation)
            {
                case Vessel.Situations.LANDED:
                case Vessel.Situations.SPLASHED:
                case Vessel.Situations.PRELAUNCH:
                case Vessel.Situations.DOCKED:
                    return true;

                case Vessel.Situations.ORBITING:
                    return periapsis > atmosphereAltitude;

                case Vessel.Situations.FLYING:
                case Vessel.Situations.SUB_ORBITAL:
                case Vessel.Situations.ESCAPING:
                    return false;

                default:
                    return false;
            }
        }

        // === Horizon-locked camera mode — instance methods ===

        /// <summary>
        /// Resolves the CelestialBody for the watched ghost, reusing the
        /// ghost's cached audio body lookup to avoid per-frame linear scan.
        /// </summary>
        private CelestialBody ResolveBody(GhostPlaybackState state)
        {
            string bodyName = state.lastInterpolatedBodyName;
            if (string.IsNullOrEmpty(bodyName)) return null;
            if (state.cachedAudioBody != null && state.cachedAudioBodyName == bodyName)
                return state.cachedAudioBody;
            var body = FlightGlobals.Bodies?.Find(b => b.name == bodyName);
            if (body != null)
            {
                state.cachedAudioBody = body;
                state.cachedAudioBodyName = bodyName;
            }
            return body;
        }

        /// <summary>
        /// Returns the correct camera target transform based on current mode.
        /// For cameraPivot transforms with a horizonProxy child, returns horizonProxy
        /// when in HorizonLocked mode. For anchor transforms (no children), returns
        /// the anchor itself (Free mode during explosion/bridge holds).
        /// </summary>
        private Transform GetWatchTarget(Transform cameraPivot)
        {
            if (currentCameraMode != WatchCameraMode.HorizonLocked || cameraPivot == null)
                return cameraPivot;
            var proxy = cameraPivot.Find("horizonProxy");
            return proxy != null ? proxy : cameraPivot;
        }

        /// <summary>
        /// Switches the FlightCamera target between cameraPivot and horizonProxy
        /// based on current mode, with pitch/heading compensation to prevent snap.
        /// </summary>
        private void ApplyCameraTarget(GhostPlaybackState state)
        {
            if (FlightCamera.fetch == null || state == null) return;
            Transform oldTarget = FlightCamera.fetch.Target;
            Transform newTarget = currentCameraMode == WatchCameraMode.HorizonLocked
                ? (state.horizonProxy ?? state.cameraPivot)
                : state.cameraPivot;
            if (newTarget == null) newTarget = state.cameraPivot;
            if (newTarget == null || newTarget == oldTarget) return;

            // Compensate pitch/heading to prevent visual snap on mode switch.
            // CompensateCameraAngles works in degrees; KSP's FlightCamera uses radians,
            // so convert at the boundary on both the read and the write.
            Quaternion oldRot = oldTarget != null ? oldTarget.rotation : Quaternion.identity;
            Quaternion newRot = newTarget.rotation;
            var (newPitchDeg, newHdgDeg) = CompensateCameraAngles(
                oldRot, newRot,
                FlightCamera.fetch.camPitch * Mathf.Rad2Deg,
                FlightCamera.fetch.camHdg * Mathf.Rad2Deg);

            AimCameraAtGhostTarget(FlightCamera.fetch, newTarget, "mode");
            FlightCamera.fetch.camPitch = newPitchDeg * Mathf.Deg2Rad;
            FlightCamera.fetch.camHdg = newHdgDeg * Mathf.Deg2Rad;
        }

        internal WatchCameraMode CurrentWatchCameraModeForFarWatch => currentCameraMode;

        /// <summary>
        /// The body whose horizon <see cref="UpdateHorizonProxy"/> holds the watched ghost level
        /// with. Null while the ghost is not placed: its body is then a reading from before.
        /// </summary>
        internal CelestialBody WatchedGhostBodyForFarWatch
        {
            get
            {
                GhostPlaybackState state = FindWatchedGhostState();
                return state != null && IsWatchBodyReadingCurrent(
                    state.lastInterpolatedBodyName, state.currentZone, IsGhostNotPlaced(state))
                    ? ResolveBody(state) : null;
            }
        }
        internal bool UserModeOverrideForFarWatch => userModeOverride;
        internal bool LastModeChangeByPlayerForFarWatch => lastModeChangeByPlayer;
        private bool lastModeChangeByPlayer;
        internal bool SuppressAutoModeForFarWatch => suppressAutoModeAfterChainTransfer;

        /// <summary>
        /// The far watch's hand-back camera carry (design-far-watch.md 7.7): the near watch that
        /// resumes on the ghost takes the far watch's watch camera mode and its player override,
        /// instead of the fresh entry's orbit-class choice. The camera target follows the mode. The
        /// far watch's automatic-mode hold after a chain transfer is carried too: the fresh entry
        /// cleared it, and without it the first frame's automatic choice switched the mode back and
        /// restored the fresh entry's framing over the carried view (FW-2, 2026-11-29_2349).
        /// </summary>
        internal void ApplyCarriedWatchCameraModeForFarWatch(WatchCameraMode mode, bool userOverride,
            bool suppressAutoMode)
        {
            var state = FindWatchedGhostState();
            if (state == null)
                return;
            WatchCameraMode before = currentCameraMode;
            userModeOverride = userOverride;
            suppressAutoModeAfterChainTransfer = suppressAutoMode;
            watchOrbitFirstReadingKeepsMode = true;
            if (mode != currentCameraMode)
            {
                currentCameraMode = mode;
                lastLoggedHorizonVectorKey = null;
                PrimeWatchTargetOrientation(state);
                ApplyCameraTarget(state);
            }
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch camera mode carried from the far watch: {0} -> {1} userOverride={2} autoModeHeld={3}",
                before, currentCameraMode, userOverride, suppressAutoMode));
        }

        /// <summary>
        /// Toggles between Free and HorizonLocked camera modes (V), with the watched ship's own
        /// cameras between Horizon and Free when it has any. The player's choice holds
        /// until the next V press or the next orbit class change (7.7).
        /// </summary>
        internal void ToggleCameraMode()
        {
            if (watchedRecordingIndex < 0) return;

            var state = FindWatchedGhostState();
            if (state == null) return;

            if (TryLeaveCameraTools()) return;
            if (TryStepMountedCamera(state)) return;

            WatchCameraMode nextMode = currentCameraMode == WatchCameraMode.Free
                ? WatchCameraMode.HorizonLocked
                : WatchCameraMode.Free;
            ChangeWatchCameraMode(state, nextMode, byPlayer: true);

            ParsekLog.Info("CameraFollow",
                $"Watch camera mode toggled to {currentCameraMode} (user override)");
            ParsekLog.ScreenMessage(
                currentCameraMode == WatchCameraMode.HorizonLocked
                    ? "Camera: Horizon Locked"
                    : "Camera: Free",
                2f);
        }

        /// <summary>
        /// Puts the watch camera in <paramref name="nextMode"/>, for a V press or the automatic
        /// switch by the orbit class: the outgoing mode's view is remembered, the incoming one's
        /// restored (else the target framing), and the view eases from the one on screen to it
        /// (the near watch in the held frame, the far watch in the drone's frame, 7.7).
        /// With <paramref name="carryView"/> (an automatic switch on the ghost already on screen,
        /// owner report 2026-12-21) the view and zoom on screen stay, whatever the incoming mode
        /// had saved: stock's own automatic switch reads its angles back from where the camera
        /// stands (FlightCamera.LateUpdate, SetCamCoordsFromPosition) and eases only the up.
        /// With <paramref name="cut"/> (the first reading right after a switch to another ship,
        /// owner 2026-12-23) nothing eases: the camera is at the incoming mode's view, level with
        /// its frame, on the first picture of the new ship.
        /// </summary>
        private void ChangeWatchCameraMode(GhostPlaybackState state, WatchCameraMode nextMode, bool byPlayer,
            bool carryView = false, bool cut = false)
        {
            WatchCameraMode previousMode = currentCameraMode;
            lastModeChangeByPlayer = byPlayer;
            Vector3 viewOffset = Vector3.zero;
            bool hasViewOffset = nearFrameHoldActive && TryReadNearWatchViewOffset(out viewOffset);
            FlightCamera heldCamera = carryView ? FlightCamera.fetch : null;
            float heldPitch = 0f, heldHdg = 0f;
            if (heldCamera != null)
            {
                heldPitch = heldCamera.camPitch;
                heldHdg = heldCamera.camHdg;
                if ((!hasViewOffset || !nearFrameCarryPending)
                    && TryReadNearHeldViewDirection(heldCamera, out Vector3 heldDirection))
                {
                    viewOffset = heldDirection;
                    hasViewOffset = true;
                }
            }
            // The frame flips below with the line of sight kept; which way is up eases on its own (7.7).
            if (cut)
                StopWatchCameraRoll("ghost-switch");
            else
                ArmWatchCameraRoll(byPlayer ? "toggle" : "orbit");
            // The outgoing mode keeps the view an ease under way was going to (RememberCurrent...).
            RememberCurrentWatchCameraState();
            StopNearModeEase("mode-changed", log: true);
            if (byPlayer)
            {
                userModeOverride = true;
                // The player's press is the set point: no first-reading switch waiting behind an
                // SOI turn or a hand-back may undo it.
                watchOrbitModeCheckPending = false;
                watchOrbitFirstReadingKeepsMode = false;
                watchEntryClassUnread = false;
            }
            suppressAutoModeAfterChainTransfer = false;
            currentCameraMode = nextMode;
            lastLoggedHorizonVectorKey = null;

            PrimeWatchTargetOrientation(state);
            bool remembered = !carryView && TryRestoreRememberedWatchCameraState(
                state,
                nextMode,
                modeOverride: userModeOverride,
                logContext: byPlayer ? "toggle-restore" : "orbit-restore");
            if (!remembered)
                ApplyCameraTarget(state);
            if (heldCamera != null)
            {
                // The re-target turns the angles by the targets' rotations, which stock never reads.
                heldCamera.camPitch = heldPitch;
                heldCamera.camHdg = heldHdg;
            }
            // A near watch holds the frame of the mode (7.7): the frame applies at once and the
            // view eases from the one on screen to the mode's.
            PlaceNearWatchViewAfterModeChange(remembered, hasViewOffset, viewOffset, previousMode, byPlayer ? "toggle" : "orbit", carryView, cut);
            // A far watch holds the drone's frame and flips it here (7.7); its view eases in the
            // new frame after the near watch's restore, which knows only the ghost's rotation.
            if (host != null)
                host.ApplyFarWatchCameraModeToggle(previousMode, nextMode, carryView, cut);
            // The new mode keeps the view its ease is going to, not the ease's first frame.
            RememberCurrentWatchCameraState();
        }

        /// <summary>
        /// Updates the horizonProxy rotation and steps the orbit class each frame (the automatic
        /// mode switch runs only when the class changes, 7.7).
        /// Called from UpdateWatchCamera after the camera position is driven.
        /// </summary>
        private void UpdateHorizonProxy(GhostPlaybackState state)
        {
            if (state.horizonProxy == null) return;

            CelestialBody body = ResolveBody(state);

            // Keep the proxy rotation current before any mode switch so camera-target
            // compensation sees the correct frame on the first HorizonLocked frame.
            if (body != null)
            {
                UpdateHorizonProxyRotation(state, body);
                StepWatchOrbitClass(state, body);
            }
        }

        private void ResetWatchOrbitClass()
        {
            watchOrbitModeCheckPending = false;
            watchOrbitClass = WatchOrbitClass.Unknown;
            watchOrbitClassHold = default(WatchOrbitClassHold);
            watchOrbitClassBody = null;
            watchEntryClassUnread = false;
        }

        /// <summary>One reading of the watched ghost's path for stock's camera rule.</summary>
        private struct WatchOrbitReading
        {
            public bool Landed;
            public bool Readable;   // stock's rule gave a class (not Unknown) on this reading
            public double Eccentricity;
            public double PeriapsisAltitude;
            public double PeriapsisPressureAtm;
            public double Altitude;
        }

        /// <summary>
        /// The watched ghost's orbit class this frame (<see cref="WatchCameraOrbitSwitch"/>) from
        /// <paramref name="previous"/>.
        /// </summary>
        private static WatchOrbitClass ReadWatchOrbitClass(GhostPlaybackState state, CelestialBody body,
            WatchOrbitClass previous, out WatchOrbitReading reading)
        {
            reading = new WatchOrbitReading
            {
                Landed = state.lastInterpolatedSurfaceVelocitySource == GhostSurfaceVelocitySource.SurfaceHold,
                Eccentricity = double.NaN,
                PeriapsisAltitude = double.NaN,
                PeriapsisPressureAtm = double.NaN,
                Altitude = state.lastInterpolatedAltitude,
            };
            TryReadGhostOrbitShape(state, body, out reading.PeriapsisAltitude, out reading.Eccentricity);
            Func<double, double> pressureAtm = alt => ReadStaticPressureAtm(body, alt);
            if (!double.IsNaN(reading.PeriapsisAltitude) && reading.PeriapsisAltitude > 0.0)
                reading.PeriapsisPressureAtm = pressureAtm(reading.PeriapsisAltitude);
            reading.Readable = WatchCameraOrbitSwitch.Classify(reading.Landed, reading.Eccentricity,
                reading.PeriapsisAltitude, reading.Altitude, body.Radius, pressureAtm) != WatchOrbitClass.Unknown;
            return WatchCameraOrbitSwitch.StepClass(previous, reading.Landed, reading.Eccentricity,
                reading.PeriapsisAltitude, reading.Altitude, body.Radius, pressureAtm);
        }

        /// <summary>Stock's static pressure at <paramref name="altitude"/> in atmospheres: 0 on an airless body or above the air.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadStaticPressureAtm(CelestialBody body, double altitude)
        {
            if (body == null || !body.atmosphere || double.IsNaN(altitude) || altitude >= body.atmosphereDepth)
                return 0.0;
            return FlightGlobals.getStaticPressure(altitude, body) * WatchCameraOrbitSwitch.KpaToAtmospheres;
        }

        /// <summary>
        /// The class a watch entering <paramref name="state"/> reads, with no history; by its
        /// height alone while its velocity is not read yet (a ghost built this frame).
        /// </summary>
        private WatchOrbitClass ReadFreshWatchOrbitClass(GhostPlaybackState state)
        {
            CelestialBody body = ResolveBody(state);
            if (state == null || body == null)
                return WatchOrbitClass.Unknown;
            WatchOrbitClass read = ReadWatchOrbitClass(state, body, WatchOrbitClass.Unknown, out WatchOrbitReading reading);
            return read != WatchOrbitClass.Unknown
                ? read
                : WatchCameraOrbitSwitch.ClassifyByHeight(reading.Altitude, alt => ReadStaticPressureAtm(body, alt));
        }

        /// <summary>
        /// The two-body periapsis height and eccentricity of the ghost's path, from its position
        /// and surface velocity (inertial = surface + the body's rotation at the ghost). False
        /// without a surface velocity.
        /// </summary>
        private static bool TryReadGhostOrbitShape(GhostPlaybackState state, CelestialBody body,
            out double periapsisAltitude, out double eccentricity)
        {
            periapsisAltitude = double.NaN;
            eccentricity = double.NaN;
            if (state == null || state.cameraPivot == null
                || state.lastInterpolatedSurfaceVelocitySource == GhostSurfaceVelocitySource.None)
                return false;
            Vector3d pos = state.cameraPivot.position;
            Vector3d r = pos - body.position;
            Vector3d v = (Vector3d)state.lastInterpolatedSurfaceVelocity + body.getRFrmVel(pos);
            return WatchCameraOrbitSwitch.TryOrbitShape(r.x, r.y, r.z, v.x, v.y, v.z,
                body.gravParameter, body.Radius, out periapsisAltitude, out eccentricity);
        }

        /// <summary>
        /// Steps the watched ghost's orbit class and, when it changes, switches the camera mode it
        /// asks for (owner ruling 2026-12-14 21:24Z, stock's rule, 7.7): Orbital makes
        /// HorizonLocked Free, Surface makes Free HorizonLocked; near and far watch alike, whatever
        /// the player chose with V before. An ordinary change switches once the new class has held
        /// <see cref="WatchCameraOrbitSwitch.HoldSecondsAt"/> of real time (a reading of the old class
        /// in between cancels it: a seam's bad velocity); a landed reading switches at once. A
        /// first reading (a new ghost, a jump, a body change) also switches at once and brings the
        /// mode in line with the class; after a body change it waits for the far
        /// watch's SOI turn to end, which is that change's set point.
        /// </summary>
        private void StepWatchOrbitClass(GhostPlaybackState state, CelestialBody body)
        {
            string bodyName = body.bodyName;
            bool bodyChanged = false;
            if (watchOrbitClass != WatchOrbitClass.Unknown
                && !string.Equals(bodyName, watchOrbitClassBody, StringComparison.Ordinal))
            {
                ParsekLog.Info("CameraFollow", "Watch camera orbit class read afresh: body "
                    + (watchOrbitClassBody ?? "?") + " -> " + bodyName);
                ResetWatchOrbitClass();
                bodyChanged = true;
            }
            WatchOrbitClass from = watchOrbitClass;
            WatchOrbitClass stepped = ReadWatchOrbitClass(state, body, from, out WatchOrbitReading reading);
            WatchOrbitClass dropped = watchOrbitClassHold.Pending;
            float holdSeconds = WatchCameraOrbitSwitch.HoldSecondsAt(GetCurrentWarpRateSafe());
            WatchOrbitHoldOutcome hold = WatchCameraOrbitSwitch.StepHold(ref watchOrbitClassHold, from, stepped,
                reading.Landed, reading.Readable, RealtimeNow(), holdSeconds, out float heldSeconds);
            if (hold == WatchOrbitHoldOutcome.Cancelled)
                ParsekLog.Verbose("CameraFollow", WatchCameraOrbitSwitch.FormatHoldCancelledLine(from, dropped,
                    currentCameraMode, heldSeconds, holdSeconds, reading.Eccentricity, reading.PeriapsisAltitude, reading.Altitude, bodyName));
            WatchOrbitClass to = hold == WatchOrbitHoldOutcome.Confirmed || hold == WatchOrbitHoldOutcome.Immediate
                ? stepped : from;
            watchOrbitClass = to;
            watchOrbitClassBody = bodyName;
            bool soiTurn = host != null && host.IsFarWatchSoiTurnActive;
            if (watchEntryClassUnread && to == WatchOrbitClass.Unknown)
                TickUnreadEntryFraming();
            bool entryFraming = watchEntryClassUnread;
            // A step or a jump to another ship is a cut: its first reading gives the new mode's
            // saved view with no ease. Every other automatic switch keeps the view on screen.
            bool steppedGhost = watchStepFirstReading;
            if (to != WatchOrbitClass.Unknown)
            {
                watchEntryClassUnread = false;
                watchStepFirstReading = false;
            }
            if (to == from)
            {
                // A first reading taken during the far watch's SOI turn waits for the turn's end:
                // the turn is that change's set point, and a mode switch would stop it.
                if (!watchOrbitModeCheckPending || soiTurn)
                    return;
                watchOrbitModeCheckPending = false;
                from = WatchOrbitClass.Unknown;
            }
            else
            {
                ParsekLog.Info("CameraFollow", WatchCameraOrbitSwitch.FormatClassLine(from, to, currentCameraMode,
                    reading.Eccentricity, reading.PeriapsisAltitude, reading.PeriapsisPressureAtm, reading.Altitude, bodyName,
                    hold == WatchOrbitHoldOutcome.Confirmed ? heldSeconds : 0.0));
                watchOrbitModeCheckPending = false;
                if (from == WatchOrbitClass.Unknown && watchOrbitFirstReadingKeepsMode)
                {
                    watchOrbitFirstReadingKeepsMode = false;
                    ParsekLog.Info("CameraFollow", "Watch camera orbit class: first reading after the far watch hand-back keeps the carried mode "
                        + currentCameraMode);
                    return;
                }
                watchOrbitFirstReadingKeepsMode = false;
                if (from == WatchOrbitClass.Unknown && (soiTurn || bodyChanged))
                {
                    watchOrbitModeCheckPending = true;
                    return;
                }
            }
            if (!WatchCameraOrbitSwitch.TryModeForClassChange(from, to, currentCameraMode, out WatchCameraMode next))
                return;
            bool farWatch = host != null && host.IsFarWatchRunningForWatch;
            ParsekLog.Info("CameraFollow", WatchCameraOrbitSwitch.FormatSwitchLine(currentCameraMode, next,
                from, to, reading.Eccentricity, reading.PeriapsisAltitude, reading.PeriapsisPressureAtm,
                reading.Altitude, bodyName, farWatch));
            if (entryFraming)
            {
                PlaceEntryFramingInMode(state, to);
                return;
            }
            int framesSinceSwitch = ReadRollFrameCore() - watchStepFrame;
            bool cut = WatchCameraOrbitSwitch.IsGhostSwitchCut(steppedGhost, framesSinceSwitch);
            if (steppedGhost)
                ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                    "Watch camera mode set by the new ghost's first reading: rec=#{0} mode={1} framesSinceSwitch={2} cut={3}",
                    watchedRecordingIndex, next, framesSinceSwitch, cut));
            ChangeWatchCameraMode(state, next, byPlayer: false, carryView: !steppedGhost, cut: cut);
        }

        /// <summary>
        /// A watch frame with the ghost's class still unread after the entry: once the player
        /// turns the camera, or after <see cref="WatchCameraOrbitSwitch.EntryFramingFrames"/>
        /// frames, the view on screen is kept and the first reading switches the mode with its
        /// ease instead of placing the entry framing again.
        /// </summary>
        private void TickUnreadEntryFraming()
        {
            watchEntryUnreadFrames++;
            string close = WatchCameraOrbitSwitch.EntryFramingCloseReason(watchEntryUnreadFrames,
                WatchCameraInput.IsPlayerTurning(), host != null && host.IsRewatchCurtainDrawnForWatch);
            if (close == null)
                return;
            watchEntryClassUnread = false;
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch camera entry framing kept: the ghost's orbit class is still unread reason={0} frames={1} mode={2} rec=#{3}",
                close, watchEntryUnreadFrames, currentCameraMode, watchedRecordingIndex));
        }

        /// <summary>
        /// The first reading of a watch entered before the ghost's class could be read: the entry
        /// framing is written again in the mode <paramref name="orbitClass"/> asks for, at once and
        /// with no ease, and the mode it was entered in keeps no view (it was never the player's).
        /// </summary>
        private void PlaceEntryFramingInMode(GhostPlaybackState state, WatchOrbitClass orbitClass)
        {
            WatchCameraMode entered = currentCameraMode;
            lastModeChangeByPlayer = false;
            StopWatchCameraRoll("entry-framing");
            ClearRememberedWatchCameraStates();
            lastLoggedHorizonVectorKey = null;
            TryApplySwitchedWatchCameraState(state,
                PrepareFreshWatchCameraState(default(WatchCameraTransitionState), orbitClass),
                logContext: "first-reading-apply");
            PlaceNearWatchViewAfterModeChange(remembered: true, hasViewOffset: false, viewOffset: Vector3.zero,
                fromMode: entered, context: "first-reading");
            if (host != null)
                host.PlaceFarWatchEntryView();
            RememberCurrentWatchCameraState();
            ParsekLog.Info("CameraFollow", "Watch camera entry framing placed by the first reading: from="
                + entered + " to=" + currentCameraMode + " class=" + orbitClass);
        }

        private void PrimeWatchTargetOrientation(GhostPlaybackState state)
        {
            if (state == null || currentCameraMode != WatchCameraMode.HorizonLocked)
                return;

            CelestialBody body = ResolveBody(state);
            if (body == null)
                return;

            UpdateHorizonProxyRotation(state, body);
        }

        private void UpdateHorizonProxyRotation(GhostPlaybackState state, CelestialBody body)
        {
            if (state?.horizonProxy == null || state.cameraPivot == null || body == null)
                return;

            Vector3 ghostPos = state.cameraPivot.position;
            Vector3 up = (ghostPos - body.position).normalized;
            // Only the inertial heading above the surface-heading band adds this term; it is never
            // subtracted from the recorded vector (see ResolveWatchHeadingVelocity).
            Vector3 bodyFrameVelocity = (Vector3)body.getRFrmVel(ghostPos);
            // Stock frames a landed vessel facing surface north (FoRModes.SRF_NORTH), so a
            // stationary ghost's basis faces north along the spin axis too.
            Vector3 northAxis = body.bodyTransform != null ? body.bodyTransform.up : Vector3.up;
            var (forward, horizonVelocity, headingVelocity,
                headingFrame, source) =
                ComputeWatchHorizonBasis(
                    body.atmosphere, body.atmosphereDepth, body.inverseRotThresholdAltitude,
                    state.lastInterpolatedAltitude,
                    up, state.lastInterpolatedSurfaceVelocity,
                    state.lastInterpolatedSurfaceVelocitySource,
                    state.lastInterpolatedVelocity, bodyFrameVelocity,
                    state.lastValidHorizonForward, northAxis);
            Vector3 shown = StepHorizonEase(state, forward, up, source);
            state.horizonProxy.rotation = Quaternion.LookRotation(shown, up);
            state.lastValidHorizonForward = forward;
            LogHorizonForwardState(state, up, forward, horizonVelocity,
                headingVelocity, bodyFrameVelocity, headingFrame, source);
        }

        private void ResetHorizonEase()
        {
            horizonEase = default(WatchHorizonEaseState);
            horizonEaseOwner = null;
        }

        /// <summary>
        /// The forward the horizon proxy shows this frame: the basis forward, reached over
        /// <see cref="WatchHorizonEase.DurationSeconds"/> of real time when it turned by more than
        /// <see cref="WatchHorizonEase.MinAngleDeg"/>; at once for another ghost or camera mode.
        /// </summary>
        private Vector3 StepHorizonEase(GhostPlaybackState state, Vector3 forward, Vector3 up,
            HorizonForwardSource source)
        {
            bool ownerChanged = !ReferenceEquals(horizonEaseOwner, state);
            bool immediate = WatchHorizonEase.ShouldSnap(
                ownerChanged,
                horizonEaseMode != currentCameraMode,
                CurrentWarpRateNow(),
                !ownerChanged && state.loopCycleIndex != horizonEaseLoopCycle,
                !ownerChanged && state.playbackIndex < horizonEasePlaybackIndex);
            horizonEaseOwner = state;
            horizonEaseMode = currentCameraMode;
            horizonEaseLoopCycle = state.loopCycleIndex;
            horizonEasePlaybackIndex = state.playbackIndex;
            HorizonForwardSource fromSource = horizonEaseLastSource;
            horizonEaseLastSource = source;
            Vector3 shown = WatchHorizonEase.Step(ref horizonEase, forward, up, ReadUnscaledDeltaTimeCore(),
                immediate, out WatchHorizonEaseEvent ev);
            // Rate-limited: a watch can turn often (a winding descent), and one line per ease would
            // not stay bounded.
            if (ev == WatchHorizonEaseEvent.Started)
            {
                ParsekLog.InfoRateLimited("CameraFollow", "watch-horizon-ease-start", WatchHorizonEase.FormatStartLine(watchedRecordingIndex,
                    watchedRecordingId, fromSource.ToString(), source.ToString(), horizonEase.AngleDeg,
                    ReadCameraViewHeadingToken()), 5.0);
            }
            else if (ev == WatchHorizonEaseEvent.Finished)
            {
                ParsekLog.InfoRateLimited("CameraFollow", "watch-horizon-ease-done", WatchHorizonEase.FormatEndLine(
                    watchedRecordingIndex, watchedRecordingId, horizonEase.ElapsedSeconds,
                    ReadCameraViewHeadingToken()), 5.0);
            }
            return shown;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadUnscaledDeltaTimeCore() => Time.unscaledDeltaTime;

        /// <summary>
        /// The camera's heading around its pivot relative to the ghost's north, in degrees, read
        /// from where stock placed it (<c>?</c> when unreadable): the ease's start and end lines
        /// carry it, so a log shows whether the view turned with the basis.
        /// </summary>
        private static string ReadCameraViewHeadingToken()
        {
            try
            {
                FlightCamera cam = FlightCamera.fetch;
                Transform pivot = cam != null ? cam.GetPivot() : null;
                if (pivot == null)
                    return "?";
                Vector3 pivotPos = pivot.position;
                Vector3 offset = cam.transform.position - pivotPos;
                CelestialBody body = FlightGlobals.getMainBody((Vector3d)pivotPos);
                if (body == null || body.bodyTransform == null || offset.sqrMagnitude < 1e-6f)
                    return "?";
                if (!FarWatchCameraCarry.TryHorizonBasis(pivotPos, (Vector3)body.position, body.bodyTransform.up,
                        out Vector3 hUp, out Vector3 hNorth, out Vector3 hEast))
                    return "?";
                FarWatchCameraCarry.HorizonAngles(
                    FarWatchCameraCarry.ToHorizon(offset.normalized, hUp, hNorth, hEast),
                    out float _, out float hdg);
                return hdg.ToString("F1", CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                return "?";
            }
        }

        /// <summary>
        /// Finds the next recording to auto-follow when the watched recording ends.
        /// Handles two cases:
        /// 1. Chain continuation: next segment with same ChainId, ChainBranch 0, the next ChainIndex (a hole is stepped over)
        /// 2. Tree branching: child recording via ChildBranchPointId, preferring same VesselPersistentId
        /// Returns the committed-list index of the next recording, or -1 if none found.
        /// Only returns a target if its ghost is already active (spawned and playing).
        /// </summary>
        internal int FindNextWatchTarget(int currentIndex, Recording currentRec)
        {
            // The kerbal whose eyes are the view comes before the ship he left. A launch of an
            // overlapping mission is followed by TryFollowKerbal, which names its copy.
            int kerbalRow = FindKerbalRow(currentIndex, out long? cycle);
            if (kerbalRow >= 0 && kerbalRow != currentIndex && !cycle.HasValue)
                return kerbalRow;

            var scenario = ParsekScenario.Instance;
            var supersedes = object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes;
            ParsekLog.VerboseRateLimited("Watch", "findNextWatch",
                $"FindNextWatchTarget: currentIndex={currentIndex}, chainId={currentRec.ChainId ?? "null"}, chainIndex={currentRec.ChainIndex}, treeId={currentRec.TreeId ?? "null"}, childBpId={currentRec.ChildBranchPointId ?? "null"}, supersedes={(supersedes != null ? supersedes.Count : 0)}");

            int result = GhostPlaybackLogic.FindNextWatchTarget(
                currentRec,
                PlaybackRows.All,
                RecordingStore.CommittedTrees,
                HasActiveGhost,
                supersedes,
                watchedIdentityGuid);

            if (result >= 0)
                ParsekLog.InfoRateLimited("Watch", $"find-next-watch-found-{currentIndex}-{result}",
                    $"FindNextWatchTarget: found target at index {result} " +
                    $"(watchedIdentity={(watchedIdentityGuid ?? "unknown")})", 5.0);

            return result;
        }

        /// <summary>
        /// Host side of <see cref="GhostPlaybackEngine.ResolveWatchedBranchContinuation"/>: where
        /// the watched vessel of a looped mission went at a dock, boarding or undock. Answers for the
        /// index the engine asks about, never only for the current one: the engine asks once per
        /// unit member with the frame's watched index, and a transfer the first answer caused has
        /// already moved <see cref="WatchedRecordingIndex"/> when the later members ask. The
        /// session's identity survives that transfer, so every answer of the frame is the same.
        /// </summary>
        internal int FindWatchedBranchContinuation(int watchedIndex, Func<int, bool> isLive)
        {
            var committed = PlaybackRows.All;
            if (watchedIndex < 0 || watchedIndex >= committed.Count || watchedRecordingIndex < 0)
                return -1;

            var scenario = ParsekScenario.Instance;
            var supersedes = object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes;
            return GhostPlaybackLogic.FindUnitBranchWatchTarget(
                committed[watchedIndex], committed, RecordingStore.CommittedTrees,
                isLive, supersedes, watchedIdentityGuid);
        }

        /// <summary>Host side of <see cref="GhostPlaybackEngine.WatchesVessel"/>.</summary>
        internal bool WatchesVessel(string launchGuid)
            => VesselLaunchIdentity.GuidsPositivelySameIdentity(launchGuid, watchedIdentityGuid);

        /// <summary>
        /// Transfers watch mode from the current recording to the next segment.
        /// Preserves camera state (no restore to player vessel) since we're switching between ghosts.
        /// With <paramref name="requiredCycle"/> (an overlapping mission) the transfer lands only on that
        /// launch's own copy, built now when it is the slot's, and defers until it exists.
        /// </summary>
        internal bool TransferWatchToNextSegment(int nextIndex, long? requiredCycle = null)
        {
            var committed = PlaybackRows.All;
            if (nextIndex < 0 || nextIndex >= committed.Count) return false;

            GhostPlaybackState cycleCopy = null;
            if (requiredCycle.HasValue
                && !TryPrepareTransferCopy(nextIndex, committed[nextIndex], requiredCycle.Value, out cycleCopy))
            {
                LogAutoFollowDeferred(nextIndex, committed[nextIndex].RecordingId);
                return false;
            }

            string oldName = watchedRecordingIndex >= 0 && watchedRecordingIndex < committed.Count
                ? committed[watchedRecordingIndex].VesselName : "?";
            string newName = committed[nextIndex].VesselName;

            // The continuation ghost spawn lags the chain-end detection by
            // one or two physics frames, so this deferral path is the normal
            // transient state, not a fault — log at rate-limited Verbose.
            var ghostStates = host.Engine.ghostStates;
            GhostPlaybackState gs = cycleCopy;
            if (!requiredCycle.HasValue)
                LoadFarHandOverTarget(nextIndex, committed[nextIndex]);
            if (!requiredCycle.HasValue
                && (!ghostStates.TryGetValue(nextIndex, out gs) || gs == null || gs.ghost == null))
            {
                LogAutoFollowDeferred(nextIndex, committed[nextIndex].RecordingId);
                return false;
            }

            ParsekLog.Info("CameraFollow",
                $"Auto-following: #{watchedRecordingIndex} \"{oldName}\" -> #{nextIndex} \"{newName}\"");

            // Preserve original camera state across the transition
            // (ExitWatchMode clears these, but we want Backspace to restore to the original vessel)
            Vessel preservedVessel = savedCameraVessel;
            float preservedDistance = savedCameraDistance;
            float preservedPitch = savedCameraPitch;
            float preservedHeading = savedCameraHeading;
            WatchCameraTransitionState transferCameraState = default(WatchCameraTransitionState);
            bool hasTransferCameraState = TryCaptureActiveWatchCameraState(out transferCameraState);
            if (hasTransferCameraState)
            {
                // Drop the captured WorldOrbitDirection / TargetRotation and
                // apply the user's last camPitch/camHdg directly relative to
                // the next ghost's horizon proxy. See
                // MakeWatchCameraStateTargetRelative XML doc for why the
                // world-direction path is unreliable even on a same-frame
                // chain handoff: the captured WorldOrbitDirection comes from
                // flightCamera.pivotRotation (KSP body-relative-upright), not
                // the horizon proxy the camera is actually composing against.
                // The chain boundary is continuous in body / position / velocity,
                // so the new horizon proxy has near-identical rotation to the
                // old one and applying the same local angles preserves the view.
                transferCameraState = MakeWatchCameraStateTargetRelative(transferCameraState);
                RememberWatchCameraState(transferCameraState);
            }
            bool preservedHasRememberedFreeCameraState = hasRememberedFreeCameraState;
            WatchCameraTransitionState preservedFreeCameraState = rememberedFreeCameraState;
            bool preservedHasRememberedHorizonLockedCameraState = hasRememberedHorizonLockedCameraState;
            WatchCameraTransitionState preservedHorizonLockedCameraState = rememberedHorizonLockedCameraState;
            // Preserve camera mode across chain transfers — user's V toggle should stick
            var preservedCameraMode = currentCameraMode;
            bool preservedModeOverride = userModeOverride;
            // The orbit class carries across a chain transfer: the next segment continues
            // the same flight, so only a real class change on it switches the mode (7.7).
            WatchOrbitClass preservedOrbitClass = watchOrbitClass;
            string preservedOrbitClassBody = watchOrbitClassBody;
            WatchOrbitClassHold preservedOrbitClassHold = watchOrbitClassHold;
            bool preservedModeCheckPending = watchOrbitModeCheckPending;

            // The session keeps following the vessel it started on across the transfer.
            string preservedIdentityGuid = watchedIdentityGuid;

            // A mode ease under way goes on over the next segment (7.7), so the exit must not end it.
            WatchModeEaseCarry easeCarry = TakeModeEaseForTransfer();
            WatchCameraRollEaseState rollCarry = rollEase;
            rollEase = default(WatchCameraRollEaseState);
            bool playerHeldMapFocus = TrackPlayerMapFocus();

            // Switch watch mode: exit old (preserving camera position), enter new. A segment
            // transfer keeps the watch, so a far watch survives it and re-keys to the new segment.
            // The continuation takes the watch, so an end spawn's countdown only stops: the exit
            // below would otherwise make the spawn's hand-off and arm the far watch to leave for it.
            InterruptEndCountdown(WatchEndCountdown.InterruptedAutoFollow);
            exitingForWatchSwitch = true;
            try
            {
                ExitWatchMode(skipCameraRestore: true);
            }
            finally
            {
                exitingForWatchSwitch = false;
            }

            // Set up new watch state
            watchedRecordingIndex = nextIndex;
            watchedRecordingId = committed[nextIndex].RecordingId;
            watchedIdentityGuid = preservedIdentityGuid;
            KeepMapFocusAcrossHandOver(playerHeldMapFocus);

            // Restore saved camera state so Backspace returns to original vessel
            savedCameraVessel = preservedVessel;
            savedCameraDistance = preservedDistance;
            savedCameraPitch = preservedPitch;
            savedCameraHeading = preservedHeading;
            currentCameraMode = preservedCameraMode;
            userModeOverride = preservedModeOverride;
            watchOrbitClass = preservedOrbitClass;
            watchOrbitClassBody = preservedOrbitClassBody;
            watchOrbitClassHold = preservedOrbitClassHold;
            watchOrbitModeCheckPending = preservedModeCheckPending;
            suppressAutoModeAfterChainTransfer = !preservedModeOverride;
            hasRememberedFreeCameraState = preservedHasRememberedFreeCameraState;
            rememberedFreeCameraState = preservedFreeCameraState;
            hasRememberedHorizonLockedCameraState = preservedHasRememberedHorizonLockedCameraState;
            rememberedHorizonLockedCameraState = preservedHorizonLockedCameraState;
            watchedOverlapCycleIndex = gs.loopCycleIndex;
            watchNoTargetFrames = 0;
            if (FlightCamera.fetch != null)
                FlightCamera.fetch.pivotTranslateSharpness = 0f;
            PrimeWatchTargetOrientation(gs);
            bool restoredTransferCameraState = hasTransferCameraState
                && TryApplySwitchedWatchCameraState(
                    gs,
                    ResolveSwitchCameraStateForGhost(transferCameraState, gs, preserveMode: true),
                    logContext: "segment-apply");
            if (!restoredTransferCameraState)
                ApplyCameraTarget(gs);
            ResumeModeEaseAfterTransfer(easeCarry);
            rollEase = rollCarry;
            RememberCurrentWatchCameraState();
            Transform cameraParent = WatchCameraParent(FlightCamera.fetch);
            if (cameraParent != null && gs.cameraPivot != null)
                cameraParent.position = gs.cameraPivot.position;
            InputLockManager.SetControlLock(WatchModeLockMask, WatchModeLockId);
            ParsekLog.Verbose("CameraFollow",
                $"InputLockManager control lock \"{WatchModeLockId}\" re-set after transfer");

            watchEndHoldUntilRealTime = -1;
            watchEndHoldMaxRealTime = -1;
            watchEndHoldPendingActivationUT = double.NaN;

            // Reset watch start time so the zone-exemption logging starts fresh
            // for the new segment (no stale elapsed time from the previous segment)
            watchStartTime = RealtimeNow();

            ParsekLog.Info("CameraFollow",
                $"TransferWatch re-target: ghost #{nextIndex} \"{newName}\"" +
                $" target='{(FlightCamera.fetch?.Target != null ? FlightCamera.fetch.Target.name : "null")}'" +
                $" cycle={watchedOverlapCycleIndex} mode={currentCameraMode}" +
                $" ghostPos=({gs.ghost.transform.position.x:F1},{gs.ghost.transform.position.y:F1},{gs.ghost.transform.position.z:F1})" +
                $" pivotPos=({gs.cameraPivot.position.x:F1},{gs.cameraPivot.position.y:F1},{gs.cameraPivot.position.z:F1})" +
                $" camDist={FlightCamera.fetch.Distance:F1}" +
                $" watchStartTime={watchStartTime.ToString("F2", CultureInfo.InvariantCulture)}");
            GhostAudioCensus.Request("watch-transfer:'" + newName + "'", null);
            LogWatchFocusStateChanged(gs, force: true, context: "transfer");
            return true;
        }

        /// <summary>
        /// The copy of one launch on one index, ready for the camera: the slot's copy is built now, so the
        /// camera waits on an ended copy for a frame rather than for the time-sliced build; an overlap copy
        /// must already be built. False = not yet.
        /// </summary>
        private bool TryPrepareTransferCopy(int index, Recording rec, long cycle, out GhostPlaybackState copy)
        {
            if (!host.Engine.TryGetCopyOfCycle(index, cycle, out copy))
                return false;
            if (IsCopyReadyForCamera(copy))
                return true;
            if (!host.Engine.TryGetGhostState(index, out GhostPlaybackState slot)
                || !ReferenceEquals(slot, copy))
                return false;
            double currentUT = CurrentUTNow();
            return host.Engine.EnsureGhostVisualsLoadedForWatch(
                    index, rec, ResolveWatchPlaybackUT(rec, copy, currentUT, index), currentUT: currentUT)
                && IsCopyReadyForCamera(copy);
        }

        /// <summary>
        /// Loads the ghost a far watch goes over to when it is out of range of the camera
        /// (<see cref="FarWatchGapDecisions.LoadsHandOverTarget"/>): two pieces of one looped flight can be drawn
        /// far apart, and the camera leaves the first only for a ghost that is there.
        /// </summary>
        private void LoadFarHandOverTarget(int index, Recording rec)
        {
            if (!host.IsFarWatchRunningForWatch || !host.Engine.TryGetGhostState(index, out GhostPlaybackState target)
                || !FarWatchGapDecisions.LoadsHandOverTarget(true, target != null,
                    IsCopyReadyForCamera(target), target != null && target.currentZone == RenderingZone.Beyond))
                return;
            double currentUT = CurrentUTNow();
            bool loaded = host.Engine.EnsureGhostVisualsLoadedForWatch(index, host.PlaybackTrajectoryForFarWatch(index, rec),
                ResolveWatchPlaybackUT(rec, target, currentUT, index), currentUT: currentUT);
            ParsekLog.InfoRateLimited("CameraFollow", "far-hand-over-load-" + rec.RecordingId, string.Format(
                CultureInfo.InvariantCulture,
                "far watch loads the ghost it goes over to, out of the camera's range: #{0} id={1} loaded={2}",
                index, rec.RecordingId, loaded), 5.0);
        }

        private static bool IsCopyReadyForCamera(GhostPlaybackState copy)
        {
            return copy != null && copy.ghost != null && copy.cameraPivot != null;
        }

        /// <summary>
        /// Checks whether the watched ghost is still active. Exits watch mode if the
        /// primary ghost is gone and no matching overlap cycle exists.
        /// </summary>
        internal void ValidateWatchedGhostStillActive()
        {
            if (watchedRecordingIndex < 0) return;
            if (HasPendingOverlapBridgeRetarget()) return;
            if (host.Engine.TryGetGhostState(watchedRecordingIndex, out var primary) && primary != null) return;

            // Check overlap ghosts
            bool hasOverlap = false;
            if (watchedOverlapCycleIndex >= 0)
            {
                List<GhostPlaybackState> overlaps;
                if (host.Engine.TryGetOverlapGhosts(watchedRecordingIndex, out overlaps))
                {
                    for (int i = 0; i < overlaps.Count; i++)
                    {
                        // EXCLUDE the boundary-overlap secondary (plan invariant 4): it lives in
                        // overlapGhosts[i] storage but the camera must NEVER bind it. At a cycle-boundary
                        // handoff the secondary's cycle (N+1) can transiently equal watchedOverlapCycleIndex;
                        // without this guard a momentarily-absent primary could keep watch alive against the
                        // secondary. Matches the guards at FindWatchedGhostState / TryGetWatchedGhostAnchorWorldPosition.
                        if (overlaps[i] != null && !overlaps[i].isBoundaryOverlapSecondary
                            && overlaps[i].loopCycleIndex == watchedOverlapCycleIndex)
                        { hasOverlap = true; break; }
                    }
                }
            }
            if (!hasOverlap && watchedOverlapCycleIndex != -2) // -2 = holding after explosion
            {
                ParsekLog.Info("CameraFollow",
                    $"Watched ghost #{watchedRecordingIndex} no longer active \u2014 exiting watch mode");
                ExitWatchModePreservingLineage(endReason: WatchEndWarp.ReasonGhostGone);
            }
        }

        /// <summary>
        /// Drive the camera pivot position every frame during watch mode.
        /// pivotTranslateSharpness is zeroed for the entire watch session to prevent
        /// KSP from pulling the camera back toward the active vessel.
        /// </summary>
        internal void UpdateWatchCamera()
        {
            if (watchedRecordingIndex < 0)
            {
                if (pivotEase.HasCentre)
                    EndWatchPivotEase();
                TickPostExitCameraProbe();
                return;
            }

            // Phase 7 of Rewind-to-Staging (design §3.3): if the watched
            // recording entered the session-suppressed subtree (e.g. player
            // just invoked an RP that supersedes the watched recording's
            // ancestor), exit watch mode so the camera falls back to the
            // newly-spawned provisional re-fly vessel / active vessel.
            if (SessionSuppressionState.IsActive
                && SessionSuppressionState.IsSuppressedRecordingIndex(PlaybackRows.RecordedIndexOf(watchedRecordingIndex)))
            {
                ParsekLog.Info("ReFlySession",
                    $"Watch mode exited: anchor recording #{watchedRecordingIndex} " +
                    $"suppressed by session");
                ExitWatchModePreservingLineage(endReason: WatchEndWarp.ReasonReFlySuppressed);
                return;
            }

            ReassertWatchModeControlLock();
            HandleRewatchTabRecenter();
            UpdateMapFocusRestore();
            TrackWatchMapViewCamera();

            // Watch-end hold timer: after non-looped playback completes, the ghost
            // is held visible for a few seconds so the user sees the terminal state.
            // During the hold, try to auto-follow to a continuation ghost each frame
            // (continuation may not exist yet at completion time -- spawn race condition).
            // Once expired, destroy the ghost and exit watch mode.
            if (ProcessWatchEndHoldTimer())
            {
                TickNearCameraDuringEndHold();
                return;
            }

            // The view through a kerbal's eyes goes where he goes (owner 2026-12-28).
            if (TryFollowKerbal())
                return;

            // A split the watched recording flies on past, where control left it (owner
            // 2026-12-19): the watch goes to the ship that took the controllers.
            if (KerbalFollowOwnsSplits)
            {
                // Kept open while he changes rows: if the follow gives up, control decides that split after all.
                if (!KerbalIsChangingRows)
                    ResetControlSplitFollow(watchedRecordingId, CurrentUTNow());
            }
            else if (TryFollowControlAtContinuingSplit())
                return;

            // Safety net: orphaned -2 state with invalid timer -- clear to -1 so
            // normal logic can take over (or exit watch mode via safety net below)
            if (watchedOverlapCycleIndex == -2 && overlapRetargetAfterUT <= 0)
            {
                ParsekLog.Warn("CameraFollow",
                    $"Orphaned hold state (overlapRetargetAfterUT={overlapRetargetAfterUT:F1}) \u2014 clearing");
                watchedOverlapCycleIndex = -1;
                DestroyOverlapCameraAnchor();
            }

            // Delayed re-target after watched overlap cycle exploded
            if (TryResolveOverlapRetarget())
                return;
            if (TryResolveOverlapBridgeRetarget())
                return;

            // Find the ghost we're actually following -- may be an overlap ghost, not the primary
            GhostPlaybackState state = FindWatchedGhostState();

            FlightCamera flightCamera = GetFlightCameraSafe();
            Transform cameraTransform = flightCamera != null ? flightCamera.transform : null;
            Transform cameraParent = cameraTransform != null ? WatchCameraParent(flightCamera) : null;
            string cameraInfraReason = ClassifyWatchCameraInfrastructure(
                flightCamera != null,
                cameraTransform != null,
                cameraParent != null);
            bool cameraInfraReady = cameraInfraReason == "ready";

            // WATCH-LOOPED-PARK-TARGET-LOSS-NRE-STORM: both loss causes are counted by ONE
            // net now. The camera-infrastructure case used to `return` uncounted from above
            // the ghost-side net, so a session whose FlightCamera never resolved again stayed
            // armed to scene end with nothing bound to it (V15M measured one
            // `flight-camera-missing` Warn, ~86 frames of stock NREs and no camera restore at
            // teardown). Waiting a few frames is still correct - a one-frame gap at a ghost
            // rebuild is routine - but the wait is now bounded.
            WatchTargetLossAction lossAction = ClassifyWatchTargetLoss(
                cameraInfraReady,
                state != null,
                state?.cameraPivot != null,
                watchNoTargetFrames + 1,
                WatchNoTargetExitFrames);

            if (lossAction != WatchTargetLossAction.Continue)
            {
                watchNoTargetFrames++;
                if (!cameraInfraReady)
                {
                    ParsekLog.WarnRateLimited(
                        "CameraFollow",
                        "watch-camera-infra:" + watchedRecordingIndex.ToString(CultureInfo.InvariantCulture) +
                        ":" + cameraInfraReason,
                        BuildWatchCameraInfrastructureMessage(
                            watchedRecordingIndex,
                            watchedRecordingId,
                            cameraInfraReason,
                            state?.vesselName,
                            watchedOverlapCycleIndex,
                            GetLoadedSceneNameSafe(),
                            state != null,
                            state?.ghost != null,
                            state?.cameraPivot != null),
                        minIntervalSeconds: 5.0);
                }
                if (lossAction == WatchTargetLossAction.ExitWatch)
                {
                    ParsekLog.Warn("CameraFollow",
                        BuildWatchTargetLossExitMessage(
                            watchNoTargetFrames,
                            cameraInfraReady,
                            cameraInfraReason,
                            watchedRecordingIndex,
                            watchedRecordingId,
                            watchedOverlapCycleIndex));
                    ExitWatchModePreservingLineage(endReason: WatchEndWarp.ReasonTargetLost);
                }
                return;
            }

            // Valid target found -- reset safety counter
            watchNoTargetFrames = 0;

            // Resolve any live cycle bridge: release it if something already rebound the
            // camera, otherwise rebind onto this frame's real target and then release. Doing
            // the rebind HERE is what makes the bridge self-clearing on the paths that never
            // enter the cycle fallback (see ResolveWatchCycleBridgeAnchor).
            ResolveWatchCycleBridgeAnchor(flightCamera, state);
            KeepCameraOnWhileGhostHidden(flightCamera, state);

            // Keep sharpness zeroed -- KSP resets it on various events
            flightCamera.pivotTranslateSharpness = 0f;

            // Drive camera orbit center to the cameraPivot's world position
            TickWatchPivotEase(state);
            cameraParent.position = state.cameraPivot.position;

            // Update horizon proxy rotation and auto-detect camera mode
            UpdateHorizonProxy(state);
            TickNearWatchFrameCarry();
            TickNearModeEase();
            LogWatchTargetMismatch(state);
            LogWatchFocusStateChanged(state);
        }

        /// <summary>
        /// The end hold's camera frame. The camera itself rides the held ghost (stock parents its
        /// pivot to the watch target), so only the turns that write angles every frame need a tick:
        /// a frame carry or a mode ease under way when the ghost reached its end would otherwise
        /// stop half-way for the whole hold. Nothing runs once the hold ended the watch.
        /// </summary>
        private void TickNearCameraDuringEndHold()
        {
            if (watchedRecordingIndex < 0)
                return;
            KeepCameraOnDuringEndHold();
            TickWatchPivotEase(FindWatchedGhostState());
            TickNearWatchFrameCarry();
            TickNearModeEase();
        }

        private void LogMapFocusRestoreDecision(
            uint ghostPid,
            Vessel ghostVessel,
            bool hasPlanetariumCamera,
            string reason)
        {
            bool hasGhostVessel = ghostVessel != null;
            bool hasMapObject = hasGhostVessel && ghostVessel.mapObject != null;
            bool hasOrbitRenderer = hasGhostVessel && ghostVessel.orbitRenderer != null;
            string stateKey = string.Format(CultureInfo.InvariantCulture,
                "{0}|{1}|{2}|{3}",
                string.IsNullOrEmpty(watchedRecordingId) ? "(none)" : watchedRecordingId,
                watchedRecordingIndex,
                ghostPid,
                reason ?? "(none)");
            ParsekLog.VerboseOnChange(
                "GhostMap",
                "map-focus-restore",
                stateKey,
                BuildMapFocusRestoreDecisionMessage(
                    watchedRecordingIndex,
                    ghostPid,
                    hasGhostVessel,
                    hasMapObject,
                    hasOrbitRenderer,
                    hasPlanetariumCamera,
                    reason));
        }

        private void UpdateMapFocusRestore()
        {
            TrackPlayerMapFocus();
            bool wasPending = pendingMapFocusRestore;
            (lastMapViewEnabled, pendingMapFocusRestore, bool shouldAttemptRestore) =
                AdvanceMapFocusRestoreState(lastMapViewEnabled, pendingMapFocusRestore, MapView.MapIsEnabled);
            // Reset the "already attempted to create renderers this pending window"
            // latch whenever pendingMapFocusRestore transitions off→on, so a later
            // pending restore still triggers one ensure pass even if the previous
            // attempt didn't find the ghost vessel yet.
            if (pendingMapFocusRestore && !wasPending)
                ensureGhostOrbitRenderersAttempted = false;
            if (!shouldAttemptRestore)
            {
                if (lastMapViewEnabled)
                    HandMapFocusOffHiddenGhostIcon();
                else
                    hiddenIconGap = default(HiddenIconGap);
                return;
            }

            uint ghostPid = GhostMapPresence.GetGhostVesselPidForRecording(watchedRecordingIndex);
            if (ghostPid == 0)
            {
                bool hasPlanetariumCamera = PlanetariumCamera.fetch != null;
                string reason = ClassifyMapFocusRestore(
                    ghostPid,
                    hasGhostVessel: false,
                    hasMapObject: false,
                    hasPlanetariumCamera: hasPlanetariumCamera);
                LogMapFocusRestoreDecision(ghostPid, null, hasPlanetariumCamera, reason);
                return;
            }

            // FlightRecorder.FindVesselByPid refuses every ghost vessel by contract, so the
            // watched ghost is looked up in the ghost map presence's own stores.
            Vessel ghostVessel = GhostMapPresence.FindGhostMapVesselByPid(ghostPid);
            if (ghostVessel == null)
            {
                bool hasPlanetariumCamera = PlanetariumCamera.fetch != null;
                string reason = ClassifyMapFocusRestore(
                    ghostPid,
                    hasGhostVessel: false,
                    hasMapObject: false,
                    hasPlanetariumCamera: hasPlanetariumCamera);
                LogMapFocusRestoreDecision(ghostPid, null, hasPlanetariumCamera, reason);
                return;
            }

            if ((ghostVessel.mapObject == null || ghostVessel.orbitRenderer == null)
                && MapView.fetch != null
                && !ensureGhostOrbitRenderersAttempted)
            {
                GhostMapPresence.EnsureGhostOrbitRenderers();
                ensureGhostOrbitRenderersAttempted = true;
            }

            PlanetariumCamera planetariumCamera = PlanetariumCamera.fetch;
            string restoreReason = ClassifyMapFocusRestore(
                ghostPid,
                hasGhostVessel: true,
                hasMapObject: ghostVessel.mapObject != null,
                hasPlanetariumCamera: planetariumCamera != null,
                ghostIconHidden: GhostMapPresence.ShouldDrawNonProtoMarkerForGhost(ghostPid));
            if (restoreReason != "ready")
            {
                LogMapFocusRestoreDecision(ghostPid, ghostVessel, planetariumCamera != null, restoreReason);
                return;
            }

            LogMapFocusRestoreDecision(ghostPid, ghostVessel, planetariumCamera != null, restoreReason);
            if (DropMapFocusRestoreForPlayer(ghostVessel.vesselName))
                return;
            MapCameraZoom.SetTargetKeepingZoom(planetariumCamera, ghostVessel.mapObject, "watch-focus-restore");
            pendingMapFocusRestore = false;
            ParsekLog.Info("GhostMap",
                $"Restored map focus to watched ghost '{ghostVessel.vesselName}' (recIndex={watchedRecordingIndex})");
        }

        /// <summary>
        /// The map camera already sits on the watched ghost's map vessel (restored while its icon
        /// showed, or picked by the player) and the ghost's leg has since passed to the polyline or the
        /// icon floor: that map vessel is no longer where the ghost is, so the camera goes back to the
        /// active vessel and the restore re-arms for when the icon returns. A hand-over between two
        /// kinds of trajectory can leave the icon out for a frame or two; the focus stays through
        /// such a gap (<see cref="HiddenIconGapSeconds"/>).
        /// </summary>
        private void HandMapFocusOffHiddenGhostIcon()
        {
            uint ghostPid = GhostMapPresence.GetGhostVesselPidForRecording(watchedRecordingIndex);
            Vessel ghostVessel = ghostPid != 0 ? GhostMapPresence.FindGhostMapVesselByPid(ghostPid) : null;
            if (ghostVessel == null || ghostVessel.mapObject == null)
            {
                hiddenIconGap = default(HiddenIconGap);
                return;
            }
            PlanetariumCamera planetariumCamera = PlanetariumCamera.fetch;
            bool cameraOnGhost = planetariumCamera != null
                && ReferenceEquals(planetariumCamera.target, ghostVessel.mapObject);
            bool hidden = ShouldHandMapFocusOffHiddenGhost(
                MapView.MapIsEnabled,
                cameraOnGhost,
                cameraOnGhost && GhostMapPresence.ShouldDrawNonProtoMarkerForGhost(ghostPid));
            if (!HiddenIconOutlastsGap(ref hiddenIconGap, ghostPid, hidden, Time.unscaledTime))
                return;

            GhostMapPresence.RetargetPlanetariumCameraOffDyingGhosts(
                new List<Vessel> { ghostVessel }, "watched-ghost-icon-hidden", sceneTeardown: false);
            pendingMapFocusRestore = true;
            ensureGhostOrbitRenderersAttempted = false;
            ParsekLog.Info("GhostMap",
                $"Map focus handed off watched ghost '{ghostVessel.vesselName}' (recIndex={watchedRecordingIndex}): " +
                "its icon is hidden while the trajectory line shows the ghost; focus returns when the icon does");
        }

        private static string GetLoadedSceneNameSafe()
        {
            try
            {
                return HighLogic.LoadedScene.ToString();
            }
            catch
            {
                return "n/a";
            }
        }

        /// <summary>
        /// Processes the watch-end hold timer: tries auto-follow to continuation each frame,
        /// destroys ghost and exits watch mode when expired.
        /// Returns true if watch camera update should return early (hold active or resolved).
        /// </summary>
        private bool ProcessWatchEndHoldTimer()
        {
            if (watchEndHoldUntilRealTime <= 0 && double.IsNaN(watchEndHoldPendingActivationUT))
                return false;

            TickEndCountdown();
            int idx = watchedRecordingIndex;
            var committed = PlaybackRows.All;
            var ghostStates = host.Engine.ghostStates;

            // Try auto-follow each frame during the hold -- continuation ghost
            // may have spawned since the initial check in HandlePlaybackCompleted
            if (idx >= 0 && idx < committed.Count)
            {
                int nextTarget = FindNextWatchTarget(idx, committed[idx]);
                if (nextTarget >= 0)
                {
                    if (TransferWatchToNextSegment(nextTarget))
                    {
                        ParsekLog.Info("CameraFollow",
                            $"Watch hold auto-follow: #{idx} \u2192 #{nextTarget} (during hold period)");
                        InterruptEndCountdown(WatchEndCountdown.InterruptedAutoFollow);
                        watchEndHoldUntilRealTime = -1;
                        GhostPlaybackState held;
                        if (ghostStates.TryGetValue(idx, out held) && held != null)
                        {
                            var traj = committed[idx] as IPlaybackTrajectory;
                            host.Engine.DestroyGhost(idx, traj, default(TrajectoryPlaybackFlags),
                                reason: "auto-followed during hold");
                        }
                    }
                    else
                    {
                        watchEndHoldWaitsForTarget = true;
                        ParsekLog.VerboseRateLimited("CameraFollow",
                            $"watch-hold-transfer-deferred-{idx}-{nextTarget}",
                            $"Watch hold transfer deferred: #{idx} \u2192 #{nextTarget} " +
                            "target ghost not active yet");
                    }
                    return true;
                }
            }

            if (!double.IsNaN(watchEndHoldPendingActivationUT))
            {
                double currentUT = CurrentUTNow();
                if (!double.IsNaN(currentUT) && currentUT + 0.001 < watchEndHoldPendingActivationUT)
                {
                    float recomputedHoldSeconds = GhostPlaybackLogic.ComputePendingWatchHoldSeconds(
                        0f,
                        currentUT,
                        watchEndHoldPendingActivationUT,
                        CurrentWarpRateNow());
                    float recomputedHoldUntil = RealtimeNow() + recomputedHoldSeconds;
                    if (watchEndHoldMaxRealTime > 0f)
                        recomputedHoldUntil = Mathf.Min(recomputedHoldUntil, watchEndHoldMaxRealTime);
                    if (watchEndHoldUntilRealTime < recomputedHoldUntil)
                        watchEndHoldUntilRealTime = recomputedHoldUntil;
                    return true;
                }

                watchEndHoldPendingActivationUT = double.NaN;
                // Whatever the hold's age: a wait longer than its real-time cap (low warp, the
                // pause menu) would otherwise end on the frame the continuation starts.
                float postActivationGraceUntil = RealtimeNow() + WatchMode.PendingPostActivationGraceSeconds;
                if (watchEndHoldUntilRealTime < postActivationGraceUntil)
                    watchEndHoldUntilRealTime = postActivationGraceUntil;
            }

            CutHoldWhenItsTargetWentAway(idx);

            // Hold expired -- no continuation found, destroy and exit
            if (RealtimeNow() >= watchEndHoldUntilRealTime)
            {
                // An end spawn's countdown hands the spawned vessel over through the policy.
                if (FinishEndCountdownAtHoldExpiry())
                {
                    watchEndHoldUntilRealTime = -1;
                    return true;
                }
                ParsekLog.Info("CameraFollow",
                    $"Watch hold expired for #{idx} at t={watchEndHoldUntilRealTime:F1} \u2014 destroying ghost and exiting watch");
                watchEndHoldUntilRealTime = -1;
                GhostPlaybackState held;
                if (ghostStates.TryGetValue(idx, out held) && held != null && !StaysAfterTheWatch(idx))
                {
                    if (idx >= 0 && idx < committed.Count)
                    {
                        var traj = committed[idx] as IPlaybackTrajectory;
                        host.Engine.DestroyGhost(idx, traj, default(TrajectoryPlaybackFlags), reason: "watch hold expired");
                    }
                }
                ExitWatchModePreservingLineage(endReason: WatchEndWarp.ReasonEndHoldExpired);
                return true;
            }

            // Still in hold period -- don't process further (ghost is frozen at final pos)
            return true;
        }

        /// <summary>
        /// The hold waited for a ghost that has gone without being drawn (its recording ended
        /// first, at high warp) and no other continuation flies: the rest of the long
        /// deferred-transfer wait would only freeze the camera, so it ends within
        /// <see cref="LostTargetHoldSeconds"/>. A countdown keeps its own length.
        /// </summary>
        private void CutHoldWhenItsTargetWentAway(int idx)
        {
            if (!watchEndHoldWaitsForTarget)
                return;
            watchEndHoldWaitsForTarget = false;
            float until = RealtimeNow() + LostTargetHoldSeconds;
            if (IsEndCountdownRunning || watchEndHoldUntilRealTime <= until)
                return;
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch hold cut for #{0}: the ghost it waited for is gone and no continuation flies, holdUntilRealTime={1:F1} was {2:F1}",
                idx, until, watchEndHoldUntilRealTime));
            watchEndHoldUntilRealTime = until;
        }

        /// <summary>
        /// True when the engine draws the recording's own loop (its Loop toggle, outside any
        /// mission loop unit): the engine keeps drawing its cycles, so a watch on one of them
        /// stays. Reads the engine's own loop decision, not the Loop toggle's offer rule
        /// (<see cref="Recording.IsLoopableRecording"/>): a row the load's optimizer split off a
        /// looped recording (an orbital coast with no launch site) keeps the loop and is drawn
        /// looping although the table would not offer the toggle on it.
        /// </summary>
        internal static bool RecordingLoopsOnItsOwn(Recording rec)
        {
            return rec != null && GhostPlaybackEngine.ShouldLoopPlayback(rec);
        }

        /// <summary>
        /// Resolves the ghost state being followed in watch mode. Searches overlap ghosts
        /// when watching a specific cycle, falls back to primary if the tracked cycle is lost.
        /// </summary>
        private GhostPlaybackState FindWatchedGhostState()
        {
            var ghostStates = host.Engine.ghostStates;
            var overlapGhosts = host.Engine.overlapGhosts;
            GhostPlaybackState state = null;
            if (watchedOverlapCycleIndex >= 0)
            {
                // A loop-cycle watch whose recording has LEFT its mission loop unit (the player
                // trimmed it out via the composition checkboxes, or turned the loop off) has no
                // live loop ghost to follow. Falling back to a stale/dying primary below would
                // point the camera at a destroyed transform (null FlightCamera.Target), which
                // floods stock KSP with NREs. Return null so the per-frame no-target safety net
                // exits watch cleanly and restores the active-vessel camera. A recording looping on
                // its own Loop toggle is never a unit member and keeps its cycles: it stays watched,
                // and so does a dropped stage while its parent loops.
                if (!host.Engine.IsDrawnByALoop(watchedRecordingIndex, PlaybackRows.All))
                {
                    ParsekLog.VerboseRateLimited("CameraFollow",
                        "watch-member-dropped:" + watchedRecordingIndex.ToString(CultureInfo.InvariantCulture),
                        $"Watched recording #{watchedRecordingIndex} \"{watchedRecordingId}\" left its mission " +
                        "loop unit (interval trimmed out or loop off); releasing watch target (the " +
                        "no-target safety net will exit watch)",
                        5.0);
                    return null;
                }
                // Look for the watched cycle in the overlap list. EXCLUDE the boundary-overlap secondary
                // (docs/dev/plan-launch-boundary-overlap.md invariant 4): it lives in overlapGhosts[i] storage but
                // the camera must NEVER bind it - the watch always follows the long-lived primary through-line.
                List<GhostPlaybackState> overlaps;
                if (overlapGhosts.TryGetValue(watchedRecordingIndex, out overlaps))
                {
                    for (int i = 0; i < overlaps.Count; i++)
                    {
                        if (overlaps[i] != null && !overlaps[i].isBoundaryOverlapSecondary
                            && overlaps[i].loopCycleIndex == watchedOverlapCycleIndex)
                        {
                            state = overlaps[i];
                            break;
                        }
                    }
                }
                // Also check if the primary IS the watched cycle
                if (state == null)
                {
                    GhostPlaybackState primary;
                    if (ghostStates.TryGetValue(watchedRecordingIndex, out primary)
                        && primary != null && primary.loopCycleIndex == watchedOverlapCycleIndex)
                    {
                        if ((primary.ghost == null || primary.cameraPivot == null)
                            && !TryEnsurePrimaryWatchGhostLoaded(primary, out primary))
                            primary = null;
                        state = primary;
                    }
                }

                // Fallback: tracked cycle not found -- switch to primary if available
                if (state == null)
                {
                    GhostPlaybackState primary;
                    if (ghostStates.TryGetValue(watchedRecordingIndex, out primary)
                        && primary != null)
                    {
                        if ((primary.ghost == null || primary.cameraPivot == null)
                            && !TryEnsurePrimaryWatchGhostLoaded(primary, out primary))
                            primary = null;
                    }
                    bool primaryUsable = primary != null && primary.ghost != null && primary.cameraPivot != null;
                    // WATCH-LOOPED-PARK-TARGET-LOSS-NRE-STORM: the retarget is what makes the
                    // fallback real. It used to be fired-and-forgotten behind a
                    // `FlightCamera.fetch != null` guard, so when the camera was gone the
                    // rebind was SKIPPED and the branch still announced the fallback and
                    // adopted the primary's cycle - the V15M log's `cycle-fallback` line reads
                    // `actualTarget=null targetMatches=False` one line later for exactly that
                    // reason, and the session then rode on with nothing bound. Commit only on
                    // a rebind that actually took; otherwise release the target so the
                    // per-frame safety net converges on a clean exit.
                    bool retargeted = primaryUsable
                        && FlightCamera.fetch != null
                        && TryRetargetWatchCameraPreservingState(primary);
                    switch (ClassifyWatchCycleFallback(primaryUsable, retargeted))
                    {
                        case WatchCycleFallbackDecision.Commit:
                            state = primary;
                            watchedOverlapCycleIndex = primary.loopCycleIndex;
                            ParsekLog.Info("CameraFollow",
                                $"Watched cycle lost \u2014 falling back to primary cycle={primary.loopCycleIndex}");
                            LogWatchFocusStateChanged(primary, force: true, context: "cycle-fallback");
                            break;
                        case WatchCycleFallbackDecision.ReleaseTarget:
                            ParsekLog.WarnRateLimited("CameraFollow",
                                "watch-cycle-fallback-unbound:" + watchedRecordingIndex.ToString(CultureInfo.InvariantCulture),
                                $"Watched cycle lost and the camera refused the rebind to primary " +
                                $"cycle={primary.loopCycleIndex} (rec=#{watchedRecordingIndex} " +
                                $"id={watchedRecordingId ?? "null"}) \u2014 releasing the watch target " +
                                "instead of claiming a bound fallback; the no-target safety net will exit watch",
                                minIntervalSeconds: 5.0);
                            break;
                        case WatchCycleFallbackDecision.NoPrimary:
                            ParsekLog.VerboseRateLimited("CameraFollow",
                                "watch-cycle-fallback-no-primary:" + watchedRecordingIndex.ToString(CultureInfo.InvariantCulture),
                                $"Watched cycle lost with no usable primary ghost " +
                                $"(rec=#{watchedRecordingIndex} id={watchedRecordingId ?? "null"} " +
                                $"cycle={watchedOverlapCycleIndex}) \u2014 waiting for the next spawn",
                                5.0);
                            break;
                    }
                }
            }
            else
            {
                ghostStates.TryGetValue(watchedRecordingIndex, out state);
                if (state != null && (state.ghost == null || state.cameraPivot == null))
                    TryEnsurePrimaryWatchGhostLoaded(state, out state);
            }
            return state;
        }

        /// <summary>
        /// Read-only resolve of the watched ghost's camera-anchor world position, used to
        /// center the ghost render-distance LOD radius on the watched ghost (what the camera
        /// is actually following) instead of the active vessel while in watch mode.
        ///
        /// Deliberately side-effect free, unlike <see cref="FindWatchedGhostState"/>: it does
        /// NOT retarget the camera, log, load visuals, or mutate <c>watchedOverlapCycleIndex</c>,
        /// so it is safe to call from the per-frame, per-ghost LOD distance path. Returns false
        /// when not watching or the watched ghost has no live transform this frame; the caller
        /// then falls back to the active vessel.
        /// </summary>
        internal bool TryGetWatchedGhostAnchorWorldPosition(out Vector3d worldPosition)
        {
            return TryGetWatchedGhostAnchorWorldPosition(out worldPosition, out _);
        }

        /// <summary>
        /// The same anchor, plus whether the watched ghost's own object is active this frame
        /// (<paramref name="rendered"/>): a hidden or retired ghost keeps its last transform,
        /// which the far watch's drone-to-ghost check must not read as the ghost's place.
        /// </summary>
        internal bool TryGetWatchedGhostAnchorWorldPosition(out Vector3d worldPosition, out bool rendered)
        {
            rendered = false;
            worldPosition = Vector3d.zero;
            GhostPlaybackState state = ResolveWatchedStateReadOnly();
            Transform anchor = null;
            if (state != null)
                anchor = state.cameraPivot != null
                    ? state.cameraPivot
                    : (state.ghost != null ? state.ghost.transform : null);
            if (anchor == null)
                return false;

            worldPosition = (Vector3d)anchor.position;
            rendered = state.ghost != null && state.ghost.activeInHierarchy;
            return true;
        }

        /// <summary>
        /// Read-only: the watched copy's ghost root, when it is drawn this frame (the far-watch
        /// drone reads its attitude, 6.3 step 5, and an older copy's position, item 30). Same
        /// lookup and the same side-effect freedom as <see cref="TryGetWatchedGhostAnchorWorldPosition"/>.
        /// </summary>
        internal bool TryGetWatchedGhostRootPose(out Vector3d worldPosition, out Quaternion worldRotation)
        {
            worldPosition = Vector3d.zero;
            worldRotation = Quaternion.identity;
            GhostPlaybackState state = ResolveWatchedStateReadOnly();
            if (state == null || state.ghost == null || !state.ghost.activeSelf)
                return false;
            Transform root = state.ghost.transform;
            worldPosition = (Vector3d)root.position;
            worldRotation = root.rotation;
            return true;
        }

        /// <summary>The watched ship's throttle, 0 to 1, or null while it is not on screen.</summary>
        internal float? WatchedShipThrottle()
        {
            GhostPlaybackState state = ResolveWatchedStateReadOnly();
            return state != null ? WatchCabinView.ReadThrottle(state) : (float?)null;
        }

        private GhostPlaybackState ResolveWatchedStateReadOnly()
        {
            if (watchedRecordingIndex < 0 || host == null || host.Engine == null)
                return null;

            GhostPlaybackState state = null;
            var ghostStates = host.Engine.ghostStates;
            var overlapGhosts = host.Engine.overlapGhosts;

            if (watchedOverlapCycleIndex >= 0 && overlapGhosts != null)
            {
                List<GhostPlaybackState> overlaps;
                if (overlapGhosts.TryGetValue(watchedRecordingIndex, out overlaps) && overlaps != null)
                {
                    for (int i = 0; i < overlaps.Count; i++)
                    {
                        // EXCLUDE the boundary-overlap secondary (plan invariant 4): the camera never binds it.
                        if (overlaps[i] != null && !overlaps[i].isBoundaryOverlapSecondary
                            && overlaps[i].loopCycleIndex == watchedOverlapCycleIndex)
                        {
                            state = overlaps[i];
                            break;
                        }
                    }
                }
            }

            if (state == null && ghostStates != null)
                ghostStates.TryGetValue(watchedRecordingIndex, out state);
            // In the seam frame the watched piece's ghost belongs to the next piece until the
            // watch moves on after the loop (todo SEAM-HANDOVER-NEAR-WATCH).
            return GhostPlaybackLogic.FollowSeamHandover(state);
        }

        private bool TryResolveOverlapRetarget()
        {
            if (watchedOverlapCycleIndex != -2 || overlapRetargetAfterUT <= 0)
            {
                missionHoldWaited = 0f;
                DropLineEndHold();
                return false;
            }

            var ghostStates = host.Engine.ghostStates;

            bool shownLongEnough = !KeepsLineEndHoldNow();
            if (CurrentUTNow() >= overlapRetargetAfterUT && shownLongEnough)
            {
                NoteLineEndHoldOver();
                // An overlapping mission's copies end at their own ends, so the row the camera held on
                // (or the mission's first row) may have no copy for the rest of the period.
                if (host.Engine.IsSelfOverlapUnitMember(watchedRecordingIndex))
                    return !TryRestartMissionWatchAfterHold();

                // The hold anchor goes only once the camera has somewhere else to be: destroyed
                // with the camera still on it, it takes the camera with it (stock parents the
                // pivot under a Transform target), which is fatal whenever no copy is ready.
                overlapRetargetAfterUT = -1;

                // Mission through-line restart: when the held recording is a Mission loop-unit
                // member (its terminal stage just exploded), restart the camera on the unit's
                // THROUGH-LINE ROOT (the first stage of a fresh mission instance, at the trimmed
                // start) rather than the exploded member's own primary cycle. That cycle is the
                // upper stage mid-flight, and for a relative-anchored member it can be retired at an
                // invalid position the very frame the hold ends (the "jump to an invalid spot" the
                // player saw). The root's newest cycle is a fresh launch near the mission start, so
                // the watch loops cleanly: launch -> stages -> explosion -> hold -> launch again.
                // A unit's own root whose line ended (the engine's line-end hold) has no copy of its
                // own to fall back on: its kept ghost is the ended one, so it waits like a root
                // that is not drawn yet.
                bool unitLineEnded = host.Engine.IsUnitLineEndHeld(watchedRecordingIndex);
                if (host.Engine.TryGetUnitThroughLineRoot(watchedRecordingIndex, out int rootIndex)
                    && (rootIndex != watchedRecordingIndex || unitLineEnded))
                {
                    // The transfer's own watch exit would destroy the anchor with the camera still
                    // on it; it is held here and destroyed once the transfer has moved the camera.
                    GameObject holdAnchor = overlapCameraAnchor;
                    overlapCameraAnchor = null;
                    if (rootIndex != watchedRecordingIndex && TransferWatchToNextSegment(rootIndex))
                    {
                        DestroyCameraAnchorObject(holdAnchor, WatchCameraDoomedKind.HoldAnchor, "hold-ended-transfer");
                        ParsekLog.Info("CameraFollow",
                            $"Overlap: hold ended, restarted mission watch on through-line root #{rootIndex}");
                    }
                    else
                    {
                        // Root not spawned yet -- wait for the next spawn rather than falling back to
                        // the exploded member's (possibly invalid) primary. The camera leaves the hold
                        // anchor for a vessel (the drone during a far watch) before it is destroyed.
                        DestroyCameraAnchorObject(holdAnchor, WatchCameraDoomedKind.HoldAnchor, "hold-ended-root-not-spawned");
                        watchedOverlapCycleIndex = -1;
                        watchNoTargetFrames = 0;
                        ParsekLog.Info("CameraFollow",
                            $"Overlap: hold ended, mission through-line root #{rootIndex} not spawned yet — waiting for next spawn");
                        // A far watch answers for a copy far from the camera (item 31).
                        host.NotifyFarWatchMissionCopyNotDrawn(rootIndex);
                    }
                    return false;
                }

                // Immediately target the current primary ghost so FlightCamera
                // doesn't reference the destroyed anchor
                GhostPlaybackState primary;
                bool primaryReady = ghostStates.TryGetValue(watchedRecordingIndex, out primary)
                    && primary != null;
                if (primaryReady && (primary.ghost == null || primary.cameraPivot == null))
                    primaryReady = TryEnsurePrimaryWatchGhostLoaded(primary, out primary);

                if (FlightCamera.fetch != null
                    && primaryReady
                    && primary != null && primary.ghost != null)
                {
                    TryRetargetWatchCameraPreservingState(primary);
                    DestroyOverlapCameraAnchor("hold-ended-primary");
                    watchedOverlapCycleIndex = primary.loopCycleIndex;
                    watchNoTargetFrames = 0;
                    ParsekLog.Info("CameraFollow",
                        $"Overlap: hold ended, now following cycle={primary.loopCycleIndex}");
                    LogWatchFocusStateChanged(primary, force: true, context: "hold-ended");
                }
                else
                {
                    // No primary available yet -- set -1, let safety net below
                    // exit watch mode if no ghost appears within a few frames. The camera
                    // leaves the hold anchor first.
                    DestroyOverlapCameraAnchor("hold-ended-no-primary");
                    watchedOverlapCycleIndex = -1;
                    ParsekLog.Info("CameraFollow",
                        $"Overlap: hold ended, no primary ghost available \u2014 waiting for next spawn");
                }
                return false;
            }
            else
            {
                // During hold, keep camera where it is (don't update position), except beside a
                // line-end ghost that coasts on its orbit: the camera stays on that ghost, never on the
                // row's next copy, which takes its place when the mission relaunches during the hold.
                missionHoldWaited = 0f;
                if (host.Engine.TryGetCoastingLineEndGhost(watchedRecordingIndex, out GhostPlaybackState coasting))
                    MoveHoldAnchorToGhost(coasting);
                else
                    MoveHoldAnchorWithStation();
                if (FlightCamera.fetch != null)
                    FlightCamera.fetch.pivotTranslateSharpness = 0f;
                watchNoTargetFrames = 0;
                return true;
            }
        }

        private const int MissionCopyNotMoved = 0;
        private const int MissionCopyTransferred = 1;
        private const int MissionCopyRetargeted = 2;

        /// <summary>
        /// Moves the watch to copy <paramref name="targetCycle"/> of the mission: a segment transfer
        /// for another member, a camera retarget for another copy of the watched one. Shared by the
        /// hold restart and the far watch's W to a newer copy (design-far-watch.md item 30).
        /// </summary>
        private int TryMoveWatchToMissionCopy(int targetIndex, long targetCycle, string context)
        {
            if (targetIndex != watchedRecordingIndex)
                return TransferWatchToNextSegment(targetIndex, targetCycle) ? MissionCopyTransferred : MissionCopyNotMoved;
            if (TryPrepareTransferCopy(
                    targetIndex, PlaybackRows.All[targetIndex], targetCycle,
                    out GhostPlaybackState copy)
                && TryRetargetWatchCameraPreservingState(copy))
            {
                overlapRetargetAfterUT = -1;
                watchedOverlapCycleIndex = copy.loopCycleIndex;
                watchNoTargetFrames = 0;
                DestroyOverlapCameraAnchor();
                LogWatchFocusStateChanged(copy, force: true, context: context);
                return MissionCopyRetargeted;
            }
            return MissionCopyNotMoved;
        }

        /// <summary>
        /// W during a far watch on a self-overlapping mission (item 30, owner ruling 2026-11-28):
        /// the newest copy of the same mission comes first, at any distance. Once there, the far
        /// follow hands back to the near watch if that copy is within 30 km of the ship.
        /// </summary>
        private bool TryCycleToNewerMissionCopyInFarWatch()
        {
            bool following = host != null && host.IsFarWatchFollowingSettledForWatch;
            if (!following || host.Engine == null || watchedOverlapCycleIndex == GhostPlaybackEngine.WatchHoldCycleIndex)
                return false;
            long watchedCycle = watchedOverlapCycleIndex >= 0
                ? watchedOverlapCycleIndex
                : host.SlotLoopCycleForFarWatch(watchedRecordingIndex);
            bool resolved = host.Engine.TryResolveSelfOverlapRestart(
                watchedRecordingIndex, PlaybackRows.All, CurrentUTNow(),
                out int targetIndex, out long targetCycle);
            if (!FarWatchGapDecisions.IsNewerMissionCopyForW(following, resolved, targetCycle, watchedCycle))
            {
                ParsekLog.Verbose("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                    "W in far watch: no newer copy of the mission rec=#{0} watchedCycle={1} resolved={2} newest=#{3} cycle={4}",
                    watchedRecordingIndex, watchedCycle, resolved, targetIndex, targetCycle));
                return false;
            }
            int from = watchedRecordingIndex;
            int moved = TryMoveWatchToMissionCopy(targetIndex, targetCycle, "far-w-newer-copy");
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "W in far watch: newer copy of the mission from=#{0} cycle={1} to=#{2} cycle={3} moved={4}",
                from, watchedCycle, targetIndex, targetCycle, moved != MissionCopyNotMoved));
            return moved != MissionCopyNotMoved;
        }

        // A hold deadline in the past (zero and below mean "no hold").
        private const double HoldAlreadyDueUT = 1e-3;

        /// <summary>
        /// After a hold in an overlapping mission: the camera moves to a copy that is drawn now
        /// (<see cref="GhostPlaybackEngine.TryResolveSelfOverlapRestart"/>). With none, or one whose mesh
        /// is not ready, the hold goes on and the next frame tries again, for at most
        /// <see cref="WatchMode.MaxPendingHoldSeconds"/> as the player sees them (the same under physics warp,
        /// none in the pause menu: <see cref="UnpausedFrameSeconds"/>): then the
        /// watch ends as it does in a loop that does not overlap (todo LOOP-WATCH-HOLD-HAS-NO-LIMIT).
        /// </summary>
        private bool TryRestartMissionWatchAfterHold()
        {
            int endedIndex = watchedRecordingIndex;
            double currentUT = CurrentUTNow();
            if (host.Engine.TryResolveSelfOverlapRestart(
                    endedIndex, PlaybackRows.All, currentUT,
                    out int targetIndex, out long targetCycle))
            {
                int moved = TryMoveWatchToMissionCopy(targetIndex, targetCycle, "hold-ended");
                if (moved == MissionCopyTransferred)
                {
                    ParsekLog.Info("CameraFollow",
                        $"Overlap: hold ended, restarted mission watch on #{targetIndex} cycle={targetCycle}");
                    return true;
                }
                if (moved == MissionCopyRetargeted)
                {
                    ParsekLog.Info("CameraFollow",
                        $"Overlap: hold ended, now following cycle={watchedOverlapCycleIndex}");
                    return true;
                }
            }

            missionHoldWaited += UnpausedFrameSecondsNow();
            if (missionHoldWaited >= WatchMode.MaxPendingHoldSeconds)
            {
                ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                    "Overlap: hold of #{0} ended after {1:F0} s with no copy of the mission to follow, exiting watch",
                    endedIndex, missionHoldWaited));
                ExitWatchModePreservingLineage(endReason: WatchEndWarp.ReasonGhostEnded);
                return false;
            }

            ParsekLog.VerboseRateLimited("CameraFollow",
                "overlap-hold-waits:" + endedIndex.ToString(CultureInfo.InvariantCulture),
                $"Overlap: hold of #{endedIndex} goes on, no copy of the mission to follow yet", 5.0);
            KeepHoldCameraStill();
            return false;
        }

        // Not inlined: transforms are Unity reads.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void MoveHoldAnchorToGhost(GhostPlaybackState state)
        {
            if (state?.ghost != null && overlapCameraAnchor != null)
                overlapCameraAnchor.transform.position = state.ghost.transform.position;
        }

        // Not inlined: FlightCamera is a Unity read.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void KeepHoldCameraStill()
        {
            if (FlightCamera.fetch != null)
                FlightCamera.fetch.pivotTranslateSharpness = 0f;
            watchNoTargetFrames = 0;
        }

        // Not inlined: creates the anchor object and points the stock camera at it.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void PlaceOverlapCameraAnchor(string anchorName, Vector3 position, bool keepCameraPlace = false)
        {
            Transform cameraParent = WatchCameraParent(FlightCamera.fetch);
            if (keepCameraPlace && cameraParent != null)
                position = cameraParent.position;
            // The new anchor takes the camera before the old one is destroyed, so the camera is
            // never under an anchor at its destroy (a back-to-back hold re-places it).
            GameObject previous = overlapCameraAnchor;
            overlapCameraAnchor = new UnityEngine.GameObject(anchorName);
            overlapCameraAnchor.transform.position = position;
            if (FlightCamera.fetch != null)
                FlightCamera.fetch.SetTargetTransform(overlapCameraAnchor.transform);
            DestroyCameraAnchorObject(previous, WatchCameraDoomedKind.HoldAnchor, "anchor-replaced");
        }

        private bool HasPendingOverlapBridgeRetarget()
        {
            return watchedOverlapCycleIndex == -1 && IsUnityObjectAvailable(overlapCameraAnchor);
        }

        internal static OverlapBridgeRetargetState ResolveOverlapBridgeRetargetState(
            bool hasPendingBridge,
            bool primaryReady,
            int bridgeWaitFrames,
            int maxBridgeWaitFrames)
        {
            if (!hasPendingBridge)
                return OverlapBridgeRetargetState.None;

            if (primaryReady)
                return OverlapBridgeRetargetState.RetargetToPrimary;

            if (bridgeWaitFrames >= maxBridgeWaitFrames)
                return OverlapBridgeRetargetState.ExitWatch;

            return OverlapBridgeRetargetState.KeepBridge;
        }

        internal static int AdvanceOverlapBridgeWaitFrames(
            int currentWaitFrames,
            int currentFrame,
            int lastRetryFrame)
        {
            return currentFrame == lastRetryFrame
                ? currentWaitFrames
                : currentWaitFrames + 1;
        }

        private bool TryResolveOverlapBridgeRetarget()
        {
            bool hasPendingBridge = HasPendingOverlapBridgeRetarget();
            FlightCamera flightCamera = GetFlightCameraSafe();
            bool hasFlightCamera = IsUnityObjectAvailable(flightCamera);
            int currentFrame = GetFrameCountSafe();
            var ghostStates = host.Engine.ghostStates;
            GhostPlaybackState primary;
            bool primaryReady = ghostStates.TryGetValue(watchedRecordingIndex, out primary)
                && primary != null;
            if (primaryReady && (!IsUnityObjectAvailable(primary.ghost) || !IsUnityObjectAvailable(primary.cameraPivot)))
                primaryReady = TryEnsurePrimaryWatchGhostLoaded(primary, out primary);

            bool canRetargetToPrimary = primaryReady && primary != null
                && IsUnityObjectAvailable(primary.ghost)
                && IsUnityObjectAvailable(primary.cameraPivot);
            int bridgeWaitFrames = hasPendingBridge
                ? AdvanceOverlapBridgeWaitFrames(watchNoTargetFrames, currentFrame, overlapBridgeLastRetryFrame)
                : 0;
            OverlapBridgeRetargetState bridgeState = ResolveOverlapBridgeRetargetState(
                hasPendingBridge,
                canRetargetToPrimary,
                bridgeWaitFrames,
                WatchMode.MaxPendingOverlapBridgeFrames);
            if (bridgeState == OverlapBridgeRetargetState.None)
                return false;

            overlapBridgeLastRetryFrame = currentFrame;

            if (bridgeState == OverlapBridgeRetargetState.ExitWatch
                && host.Engine.IsSelfOverlapUnitMember(watchedRecordingIndex))
            {
                // An edit of the loop ended the watched copy and the new schedule has no copy of this
                // row now: the bridge becomes a hold, which picks up any copy of the mission.
                watchedOverlapCycleIndex = GhostPlaybackEngine.WatchHoldCycleIndex;
                DropLineEndHold();
                overlapRetargetAfterUT = HoldAlreadyDueUT;
                watchNoTargetFrames = 0;
                overlapBridgeLastRetryFrame = -1;
                ParsekLog.Info("CameraFollow",
                    $"Overlap: bridge of #{watchedRecordingIndex} found no copy of its row - holding for the mission");
                return true;
            }

            if (bridgeState == OverlapBridgeRetargetState.ExitWatch)
            {
                watchNoTargetFrames = bridgeWaitFrames;
                ParsekLog.Info("CameraFollow",
                    $"Overlap: bridge expired for #{watchedRecordingIndex} after {bridgeWaitFrames} frames without a primary ghost");
                DestroyOverlapCameraAnchor();
                ExitWatchModePreservingLineage(endReason: WatchEndWarp.ReasonGhostGone);
                return true;
            }

            if (bridgeState == OverlapBridgeRetargetState.RetargetToPrimary)
            {
                if (hasFlightCamera)
                {
                    try
                    {
                        TryRetargetWatchCameraPreservingState(primary);
                    }
                    catch (System.Security.SecurityException)
                    {
                    }
                    catch (MethodAccessException)
                    {
                    }
                    catch (MissingMethodException)
                    {
                    }
                }

                watchedOverlapCycleIndex = primary.loopCycleIndex;
                watchNoTargetFrames = 0;
                overlapBridgeLastRetryFrame = -1;
                DestroyOverlapCameraAnchor();
                ParsekLog.Info("CameraFollow",
                    $"Overlap: camera retargeted after quiet expiry for #{watchedRecordingIndex} cycle={primary.loopCycleIndex}");
                if (hasFlightCamera)
                    LogWatchFocusStateChanged(primary, force: true, context: "quiet-expiry-bridge");
                return false;
            }

            if (hasFlightCamera)
            {
                try
                {
                    KeepCameraOnOverlapAnchor(flightCamera);
                }
                catch (System.Security.SecurityException)
                {
                }
                catch (MethodAccessException)
                {
                }
                catch (MissingMethodException)
                {
                }
            }

            watchNoTargetFrames = bridgeWaitFrames;
            return true;
        }

        // Not inlined: the live camera is a Unity read.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void ReturnCameraToOverlapAnchor()
        {
            if (FlightCamera.fetch != null)
                KeepCameraOnOverlapAnchor(FlightCamera.fetch);
        }

        // Not inlined: the anchor's transform is a Unity call.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void KeepCameraOnOverlapAnchor(FlightCamera flightCamera)
        {
            flightCamera.pivotTranslateSharpness = 0f;
            if (IsUnityObjectAvailable(overlapCameraAnchor)
                && flightCamera.Target != overlapCameraAnchor.transform)
            {
                flightCamera.SetTargetTransform(overlapCameraAnchor.transform);
            }
        }

        private void LogWatchTargetMismatch(GhostPlaybackState state)
        {
            if (FlightCamera.fetch == null || state == null) return;
            // Camera Tools clears stock's target while its camera stands still.
            if (toolsOn) return;

            Transform expectedTarget = GetWatchTarget(state.cameraPivot) ?? state.ghost?.transform;
            Transform actualTarget = FlightCamera.fetch.Target;
            if (expectedTarget == null || IsCameraOnGhostTarget(actualTarget, expectedTarget))
            {
                lastLoggedWatchTargetMismatch = null;
                return;
            }

            string actualName = actualTarget != null ? actualTarget.name : "null";
            string mismatchKey = $"{watchedRecordingId}:{expectedTarget.name}:{actualName}:{watchedOverlapCycleIndex}:{currentCameraMode}";
            if (mismatchKey == lastLoggedWatchTargetMismatch)
                return;

            lastLoggedWatchTargetMismatch = mismatchKey;
            ParsekLog.Warn("CameraFollow",
                $"Watch target mismatch: rec=#{watchedRecordingIndex} id={watchedRecordingId ?? "null"} " +
                $"expected='{expectedTarget.name}' actual='{actualName}' cycle={watchedOverlapCycleIndex} " +
                $"mode={currentCameraMode} pivotPos=({state.cameraPivot.position.x:F1},{state.cameraPivot.position.y:F1},{state.cameraPivot.position.z:F1})");
        }

        private void LogHorizonForwardState(GhostPlaybackState state, Vector3 up, Vector3 forward,
            Vector3 horizonVelocity, Vector3 headingVelocity, Vector3 bodyFrameVelocity,
            string headingFrame, HorizonForwardSource source)
        {
            if (state == null || currentCameraMode != WatchCameraMode.HorizonLocked)
                return;

            Vector3 rawHorizonVelocity = Vector3.ProjectOnPlane(
                state.lastInterpolatedVelocity, up);
            string velocityFrame = headingFrame ?? HeadingFramePlayback;

            string rawAlignment = DescribeHorizonAlignment(forward, rawHorizonVelocity);
            // Compared as values: this runs every frame of a horizon-locked watch.
            var key = (watchedRecordingId ?? "null", watchedOverlapCycleIndex,
                state.lastInterpolatedBodyName ?? "null", currentCameraMode, velocityFrame, source, rawAlignment);
            if (!lastLoggedHorizonVectorKey.HasValue || !key.Equals(lastLoggedHorizonVectorKey.Value))
            {
                lastLoggedHorizonVectorKey = key;
                ParsekLog.Info("CameraFollow", FormatHorizonBasis(state, forward, horizonVelocity, headingVelocity,
                    bodyFrameVelocity, velocityFrame, source, rawAlignment));
            }

            // The mode is HorizonLocked here (the guard above).
            ParsekLog.VerboseRateLimited(
                "CameraFollow",
                $"watch-horizon:{watchedRecordingId ?? "null"}:{watchedOverlapCycleIndex}:{nameof(WatchCameraMode.HorizonLocked)}",
                $"{FormatHorizonBasis(state, forward, horizonVelocity, headingVelocity, bodyFrameVelocity, velocityFrame, source, rawAlignment)}",
                minIntervalSeconds: 10.0);
        }

        private string FormatHorizonBasis(GhostPlaybackState state, Vector3 forward,
            Vector3 horizonVelocity, Vector3 headingVelocity, Vector3 bodyFrameVelocity,
            string velocityFrame, HorizonForwardSource source, string rawAlignment)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch horizon basis: rec=#{0} id={1} cycle={2} mode={3} body={4} alt={5:F0}m " +
                "velocityFrame={6} source={7} rawAlignment={8} playbackVel={9} bodyVel={10} " +
                "headingVel={11} horizonVel={12} forward={13} surfaceVelSource={14}",
                watchedRecordingIndex,
                watchedRecordingId ?? "null",
                watchedOverlapCycleIndex,
                currentCameraMode,
                state.lastInterpolatedBodyName ?? "null",
                state.lastInterpolatedAltitude,
                velocityFrame,
                source,
                rawAlignment,
                FormatVector3ForLogs(state.lastInterpolatedVelocity),
                FormatVector3ForLogs(bodyFrameVelocity),
                FormatVector3ForLogs(headingVelocity),
                FormatVector3ForLogs(horizonVelocity),
                FormatVector3ForLogs(forward),
                GhostSurfaceVelocity.SourceToken(state.lastInterpolatedSurfaceVelocitySource));
        }

        private static string DescribeHorizonAlignment(Vector3 forward, Vector3 velocity)
        {
            if (velocity.sqrMagnitude < 0.01f)
                return "fallback";
            return Vector3.Dot(forward, velocity) >= 0f ? "prograde" : "retrograde";
        }

        private void LogWatchFocusStateChanged(GhostPlaybackState state, bool force = false, string context = null)
        {
            if (watchedRecordingIndex < 0) return;

            string key = BuildWatchFocusKey(state);
            if (!force && key == lastLoggedWatchFocusKey)
                return;

            lastLoggedWatchFocusKey = key;
            string prefix = string.IsNullOrEmpty(context) ? "Watch focus" : $"Watch focus ({context})";
            ParsekLog.Info("CameraFollow", $"{prefix}: {BuildWatchFocusSummary(state)}");
        }

        internal double ResolveWatchPlaybackUT(
            Recording rec, GhostPlaybackState currentState, double fallbackUT, int recordingIndex)
        {
            // Mission loop-unit members do NOT carry a per-recording LoopPlayback flag, so the
            // ShouldLoopPlaybackForWatch fallback below would feed the RAW Planetarium UT into the
            // watch-sync path (ApplyPartEvents is monotonic, replaying every staging / decouple
            // event past the member's window end and leaving only the never-jettisoned parts).
            // Resolve such a member through the unit's shared span clock instead, matching the UT
            // the engine renders the member at in UpdateUnitMemberPlayback. Non-members /
            // non-looping watch return false here and fall through to the unchanged path below.
            if (recordingIndex >= 0 && rec != null
                && host.TryResolveUnitMemberPlaybackUTForWatch(
                    recordingIndex, fallbackUT, rec.StartUT, rec.EndUT, out double spanLoopUT,
                    // Of overlapping copies, the state's own: a launch is due on a physics tick
                    // before the engine has moved the slot on to the new copy.
                    currentState != null ? currentState.loopCycleIndex : -1))
            {
                // Per frame from the watch camera and the far-watch follow: one line per
                // recording every 5 s.
                ParsekLog.VerboseRateLimited("CameraFollow", "watch-ut-span-clock-" + recordingIndex,
                    $"Watch UT resolved via Mission span clock: rec #{recordingIndex} rawUT="
                        + fallbackUT.ToString("F2", CultureInfo.InvariantCulture)
                        + " loopUT=" + spanLoopUT.ToString("F2", CultureInfo.InvariantCulture), 5.0);
                return spanLoopUT;
            }

            if (rec == null)
                return fallbackUT;
            if (!host.ShouldLoopPlaybackForWatch(rec))
            {
                // A dropped stage that rides its looping parent is no member and has no loop of its
                // own: the engine draws it on the parent's clock.
                if (recordingIndex < 0 || !host.TryResolveLoopRiderPlaybackUTForWatch(
                        recordingIndex, fallbackUT,
                        currentState != null ? currentState.loopCycleIndex : -1, out double riderUT))
                    return fallbackUT;
                ParsekLog.VerboseRateLimited("CameraFollow", "watch-ut-rider-clock-" + recordingIndex,
                    $"Watch UT resolved via looping parent's clock: rec #{recordingIndex} parent #{rec.LoopSyncParentIdx} rawUT="
                        + fallbackUT.ToString("F2", CultureInfo.InvariantCulture)
                        + " loopUT=" + riderUT.ToString("F2", CultureInfo.InvariantCulture), 5.0);
                return riderUT;
            }

            // `recordingIndex`, NOT the `watchedRecordingIndex` FIELD. `recIdx` is a DATA KEY
            // in both helpers, not a "which ghost am I watching" flag: TryGetLoopSchedule
            // indexes `cachedTrajectories` (the committed list) with it to resolve THIS
            // recording's auto-loop launch schedule, and TryComputeLoopPlaybackUT below indexes
            // `engine.loopPhaseOffsets` with it. Reading the field resolved row Y's playback UT
            // from row X's schedule slot and phase offset whenever this ran for a row other
            // than the watched one - which, now that the body term calls in here, is every
            // Recordings-table row on every frame once anything is being watched. On a
            // multi-body loop that puts the resolved body on the wrong side of an SOI change
            // and hands the Watch affordance and CycleToNextWatchable a quietly WRONG answer
            // (selector and entry gate agree on it, so it is wrong rather than a timeout).
            // The field is also -1 or stale at the entry-time call from TryStartWatchSession,
            // which runs before `watchedRecordingIndex` is assigned.
            if (!host.TryGetLoopScheduleForWatch(
                    rec,
                    recordingIndex,
                    out double playbackStartUT,
                    out double scheduleStartUT,
                    out double resolveDuration,
                    out double intervalSeconds))
            {
                return fallbackUT;
            }

            if (GhostPlaybackLogic.IsOverlapLoop(intervalSeconds, resolveDuration))
            {
                if (currentState == null || currentState.loopCycleIndex < 0)
                    return fallbackUT;

                if (resolveDuration <= LoopTiming.MinCycleDuration)
                    return fallbackUT;

                // #443: engine's UpdateOverlapPlayback assigns loopCycleIndex using the
                // cadence-adjusted cadence (ComputeEffectiveLaunchCadence). Watch mode MUST
                // reconstruct cycleStartUT with the same effective cadence or the computed
                // phase drifts by (effective - user) * loopCycleIndex. Dispatch (IsOverlapLoop
                // above) still uses the user period — that matches the engine's dispatch at
                // GhostPlaybackEngine.cs:900.
                return ComputeWatchOverlapPlaybackUT(
                    Planetarium.GetUniversalTime(),
                    scheduleStartUT,
                    playbackStartUT,
                    resolveDuration,
                    intervalSeconds,
                    currentState.loopCycleIndex,
                    GhostPlayback.MaxOverlapGhostsPerRecording);
            }

            if (host.TryComputeLoopPlaybackUTForWatch(rec, Planetarium.GetUniversalTime(),
                out double loopUT, out _, out _, recordingIndex))
            {
                return loopUT;
            }

            return fallbackUT;
        }

        /// <summary>
        /// Pure: the watch-sync playback UT for one overlap-loop cycle, resolved against
        /// the cadence the ENGINE actually launches cycles at rather than the user's stored
        /// loop period. The engine raises the period when the cap on simultaneously-live
        /// cycles would be exceeded (ComputeEffectiveLaunchCadence) and assigns
        /// loopCycleIndex with that raised value, so reconstructing the cycle start from the
        /// user period drifts the watch camera by (effective - user) * loopCycleIndex (#443).
        /// Dispatch into the overlap branch still uses the user period, matching the engine.
        /// </summary>
        internal static double ComputeWatchOverlapPlaybackUT(
            double currentUT,
            double scheduleStartUT,
            double playbackStartUT,
            double duration,
            double userPeriodSeconds,
            long loopCycleIndex,
            int maxOverlapGhosts)
        {
            double effectiveCadence = GhostPlaybackLogic.ComputeEffectiveLaunchCadence(
                userPeriodSeconds, duration, maxOverlapGhosts);

            return GhostPlaybackLogic.ComputeOverlapCyclePlaybackUT(
                currentUT,
                scheduleStartUT,
                playbackStartUT,
                duration,
                effectiveCadence, loopCycleIndex);
        }

        private bool TryEnsurePrimaryWatchGhostLoaded(
            GhostPlaybackState currentState, out GhostPlaybackState state)
        {
            state = null;
            int index = watchedRecordingIndex;
            if (index < 0)
                return false;

            var committed = PlaybackRows.All;
            if (index >= committed.Count)
                return false;

            var traj = committed[index] as IPlaybackTrajectory;
            if (traj == null)
                return false;

            double currentUT = Planetarium.GetUniversalTime();
            double playbackUT = ResolveWatchPlaybackUT(committed[index], currentState, currentUT, index);

            if (!host.Engine.EnsureGhostVisualsLoadedForWatch(index, traj, playbackUT,
                    currentUT: currentUT))
                return false;

            return host.Engine.TryGetGhostState(index, out state)
                && state != null
                && state.ghost != null
                && state.cameraPivot != null;
        }

        /// <summary>
        /// Handles camera state reset when overlap ghosts are destroyed for a recording.
        /// Called from ParsekFlight.DestroyAllOverlapGhosts after the engine destroys them.
        /// </summary>
        internal void OnOverlapGhostsDestroyed(int recIdx)
        {
            if (watchedRecordingIndex == recIdx && watchedOverlapCycleIndex != -1)
            {
                ParsekLog.Info("CameraFollow",
                    $"Overlap ghosts destroyed for watched recording #{recIdx} \u2014 resetting overlap cycle tracking from {watchedOverlapCycleIndex}");
                watchedOverlapCycleIndex = -1;
                overlapRetargetAfterUT = -1;
            }
        }

        /// <summary>
        /// Handles watch mode state update when a committed recording leaves the list.
        /// Called from ParsekFlight.OnCommittedRecordingRemoved.
        /// </summary>
        internal void OnRecordingDeleted(int index)
        {
            RebindWatchSlots(
                (idx, id) => ComputeWatchIndexAfterDelete(idx, id, index, PlaybackRows.All),
                $"deleted at #{index}");
        }

        /// <summary>
        /// Insert mirror of <see cref="OnRecordingDeleted"/>: a recording was inserted at
        /// <paramref name="index"/> (the optimizer's split second half, the Re-Fly origin
        /// splitter's TIP), so a watched or lineage-protected index at or above it moved up
        /// by one. Called from ParsekFlight's CommittedRecordingInserted handler after the
        /// committed list has shifted.
        /// </summary>
        internal void OnRecordingInserted(int index)
        {
            RebindWatchSlots(
                (idx, id) => ComputeWatchIndexAfterInsert(idx, id, index, PlaybackRows.All),
                $"inserted at #{index}");
        }

        /// <summary>
        /// The row at <paramref name="index"/> is about to go because its ship no longer flies (loop
        /// off, fewer ships, leg trimmed out). A watch on it ends here, before its ghost is
        /// destroyed under the camera, as for a mission member that leaves its loop unit.
        /// </summary>
        internal void OnShipRowLeaving(int index, Recording row)
        {
            if (!EndsWatchWithShipRow(row, index, watchedRecordingIndex))
                return;
            ParsekLog.Info("CameraFollow",
                $"Watched ship row #{index} id={row.RecordingId} left the loop unit " +
                "(interval trimmed out, loop off or fewer ships) - exiting watch before its ghost is torn down");
            ExitWatchModePreservingLineage(endReason: WatchEndWarp.ReasonLoopUnitLeft);
        }

        internal static bool EndsWatchWithShipRow(Recording leaving, int index, int watchedIndex)
        {
            return leaving != null && leaving.ShipRowOf != null && index >= 0 && index == watchedIndex;
        }

        // One body for both directions: the watched slot exits watch mode when its id is
        // gone, the lineage-protection slot clears; both just re-point when the id moved.
        private void RebindWatchSlots(
            Func<int, string, (int newIndex, string newId)> resolve, string cause)
        {
            if (watchedRecordingIndex >= 0)
            {
                var result = resolve(watchedRecordingIndex, watchedRecordingId);
                if (result.newIndex < 0)
                {
                    ParsekLog.Warn("CameraFollow",
                        $"Watched recording \"{watchedRecordingId}\" gone after recording {cause} - auto-exiting watch mode");
                    ExitWatchMode(endReason: WatchEndWarp.ReasonGhostGone);
                }
                else
                {
                    int oldIdx = watchedRecordingIndex;
                    watchedRecordingIndex = result.newIndex;
                    watchedRecordingId = result.newId;
                    if (oldIdx != result.newIndex)
                        ParsekLog.Info("CameraFollow",
                            $"Recording {cause} - watchedRecordingIndex adjusted from {oldIdx} to {result.newIndex}");
                }
            }

            if (lineageProtectionRecordingIndex >= 0)
            {
                var protectionResult = resolve(lineageProtectionRecordingIndex, lineageProtectionRecordingId);
                if (protectionResult.newIndex < 0)
                {
                    ClearLineageProtection(
                        $"Protected watch-lineage root \"{lineageProtectionRecordingId}\" gone after recording {cause} - clearing retained debris protection");
                }
                else
                {
                    lineageProtectionRecordingIndex = protectionResult.newIndex;
                    lineageProtectionRecordingId = protectionResult.newId;
                }
            }
        }

        /// <summary>
        /// Handles vessel switch re-targeting: when KSP switches the active vessel
        /// while in watch mode, re-point the camera at the watched ghost: the launch the player
        /// watches, not the row's newest one. While the camera waits on the anchor at an end or for
        /// the next launch's ghost, it goes back to that anchor instead.
        /// </summary>
        internal void OnVesselSwitchComplete()
        {
            if (watchedRecordingIndex < 0) return;

            if (HasPendingOverlapBridgeRetarget()
                || (watchedOverlapCycleIndex == GhostPlaybackEngine.WatchHoldCycleIndex
                    && IsUnityObjectAvailable(overlapCameraAnchor)))
            {
                ParsekLog.Info("CameraFollow",
                    $"onVesselChange: camera stays at the anchor it waits on, ghost #{watchedRecordingIndex} " +
                    $"watchedCycle={watchedOverlapCycleIndex}");
                ReturnCameraToOverlapAnchor();
                return;
            }

            GhostPlaybackState ws = ResolveWatchedStateReadOnly();
            if (ws != null && ws.ghost != null)
            {
                TryRetargetWatchCameraPreservingState(ws);
                var boundTarget = FlightCamera.fetch?.Target ?? GetWatchTarget(ws.cameraPivot) ?? ws.ghost.transform;
                ParsekLog.Info("CameraFollow",
                    $"onVesselChange re-target: ghost #{watchedRecordingIndex}" +
                    $" target='{boundTarget?.name ?? "null"}'" +
                    $" localPos=({(boundTarget != null ? boundTarget.localPosition.x.ToString("F2", CultureInfo.InvariantCulture) : "?")}," +
                    $"{(boundTarget != null ? boundTarget.localPosition.y.ToString("F2", CultureInfo.InvariantCulture) : "?")}," +
                    $"{(boundTarget != null ? boundTarget.localPosition.z.ToString("F2", CultureInfo.InvariantCulture) : "?")})" +
                    $" worldPos=({(boundTarget != null ? boundTarget.position.x.ToString("F1", CultureInfo.InvariantCulture) : "?")}," +
                    $"{(boundTarget != null ? boundTarget.position.y.ToString("F1", CultureInfo.InvariantCulture) : "?")}," +
                    $"{(boundTarget != null ? boundTarget.position.z.ToString("F1", CultureInfo.InvariantCulture) : "?")})" +
                    $" camDist={FlightCamera.fetch.Distance:F1}");
                LogWatchFocusStateChanged(ws, force: true, context: "vessel-switch");
            }
        }

        /// <summary>
        /// Handles vessel destruction while in watch mode.
        /// </summary>
        internal void OnVesselWillDestroy(Vessel v)
        {
            if (watchedRecordingIndex < 0) return;

            // Null out saved camera vessel if it's being destroyed
            if (savedCameraVessel != null && v == savedCameraVessel)
                savedCameraVessel = null;

            // If the active vessel is destroyed while watching, exit watch mode.
            // Skip camera restore because ActiveVessel is the dying vessel -- KSP will
            // assign a new active vessel and handle the camera itself.
            if (v == BorrowedFocus.FlownVessel())
            {
                ParsekLog.Warn("CameraFollow",
                    $"Active vessel destroyed while watching ghost #{watchedRecordingIndex} \u2014 skipping camera restore (dying vessel), KSP will reassign");
                ExitWatchMode(skipCameraRestore: true);
            }
        }

        /// <summary>
        /// Sets the watch hold timer. Called by policy when playback ends for a watched recording.
        /// </summary>
        internal void StartWatchHold(
            float holdUntilRealTime,
            double pendingActivationUT = double.NaN,
            float holdMaxRealTime = -1f)
        {
            watchEndHoldUntilRealTime = holdUntilRealTime;
            watchEndHoldMaxRealTime = holdMaxRealTime > 0f ? holdMaxRealTime : holdUntilRealTime;
            watchEndHoldPendingActivationUT = pendingActivationUT;
            watchEndHoldWaitsForTarget = false;
            ParsekLog.Info("CameraFollow",
                $"Watch hold timer set: holdUntilRealTime={holdUntilRealTime:F1}" +
                (double.IsNaN(pendingActivationUT)
                    ? string.Empty
                    : $" pendingActivationUT={pendingActivationUT:F1}") +
                $" (watched #{watchedRecordingIndex})");
        }
    }
}
