using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The far-watch state machine (docs/dev/design-far-watch.md sections 4, 6, 7, 9.2):
    /// builds the camera drone beside the ship, hands focus to it, holds every vessel packed,
    /// moves the drone with the watched ghost (or keeps it beside the ship), hands focus back
    /// and tears down. One instance per flight scene, owned by <see cref="ParsekFlight"/>.
    /// Every end goes through <see cref="RequestEnd"/>; the pure decisions live in
    /// <see cref="FarWatchTransitions"/> and <see cref="CameraDrone"/>.
    /// In step 2 it is reachable only through the test-command seam (TestCommandFarWatch).
    /// </summary>
    // [ERS-exempt] The watched ghost is resolved by watch index and recording id in the raw
    // committed list, the index space WatchModeController and the playback engine key on.
    internal sealed partial class FarWatchController
    {
        private const string Tag = "FarWatch";
        private const string DroneTag = "CameraDrone";
        private const string CameraTag = "CameraFollow";
        internal const string InputLockId = "ParsekFarWatch";
        internal const ControlTypes InputLockMask =
            ControlTypes.QUICKSAVE | ControlTypes.QUICKLOAD | ControlTypes.STAGING
            | ControlTypes.THROTTLE | ControlTypes.THROTTLE_CUT_MAX | ControlTypes.WHEEL_THROTTLE
            | ControlTypes.WHEEL_STEER | ControlTypes.EVA_INPUT | ControlTypes.VESSEL_SWITCHING;

        internal const int SpawnLoadMaxFrames = 30;
        internal const int DroneLoadedSettleFrames = 2;
        internal const int ShipLoadedSettleFrames = 3;
        internal const int ShipLoadMaxFrames = 300;
        internal const int RecorderBackgroundMaxUpdates = 3;
        internal const int HoldTicksAfterTerrain = 10;
        internal const int TerrainWaitMaxTicks = 1500;
        internal const int InvalidStatesToEnd = 3;
        internal const double TickSummaryIntervalSeconds = 5.0;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        private readonly ParsekFlight host;
        private FarWatchState state = FarWatchState.Idle;
        private FarWatchEndReason endReason = FarWatchEndReason.None;

        private Vessel drone;
        private Vessel ship;
        private string shipName;
        private int ghostIndex = -1;
        private string ghostRecordingId;
        private bool followGhost;
        private bool destroyingDrone;
        private bool switchedOut;
        // The ship was lost after the hand-over out (7.6, V2): stock's flight-ended screen shows
        // once the ship is gone from the vessel list (a save taken inside onVesselWillDestroy
        // would still find it).
        private bool shipLostScreenPending;
        internal const int ShipLostScreenDelayFrames = 2;
        private bool cameraLost;

        // The ship's part count at the hand-over out; a change while the drone is active (a dock,
        // undock, coupling or part loss) voids the run manifest the hand-over kept (7.4).
        private int shipPartsAtHandover = -1;
        private bool shipStructureVoided;

        // Hold point (beside the ship, or the last written point).
        private bool surfaceHeld;
        private CelestialBody holdBody;
        private double holdLat, holdLon, holdAlt;

        /// <summary>The terrain of the bodies the watch leaves.</summary>
        private readonly FarWatchTerrainReset terrainReset = new FarWatchTerrainReset();
        /// <summary>The ground kept while the watch was away on the same body.</summary>
        private readonly FarWatchTerrainAlign terrainAlign = new FarWatchTerrainAlign();
        private int framesInState;
        private int shipLoadedFrames;
        private bool handbackRetried;
        // The hand-back switch's own once-only retry (7.6), apart from the placement retry above.
        private bool handbackSwitchRetried;
        private int recorderWaitUpdates;

        // Follow history (body-relative position at the previous tick).
        private Vector3d prevR;
        private double prevUT = double.NaN;
        private CelestialBody prevBody;
        private Vector3d lastVDiff;
        private Vector3d lastVObt;
        // The body the world frame turned with at the last follow tick, null while it did not turn.
        private string prevFrame;
        // False until the watch's first follow sample: that tick has no finite difference yet.
        private bool followSampled;
        // True until the watch's (or a re-key's) first follow write, which moves the drone to the ghost.
        private bool followJumpPending;
        // True while lastVDiff came from a finite difference at one body (not a seed, a carry
        // across an SOI hop or a stale value after a re-key): only then can a target jump be read.
        private bool followVelocityFromDifference;
        // Whether the last follow tick was a target jump (FarWatchDecisions.KeepsVelocityOverJump).
        private bool followTargetJumpedLastTick;
        private string lastBodyMatchKey;
        private int invalidStreak;

        // Camera: offset captured in onVesselSwitching, and the ship's watch-entry values.
        private bool switchCameraCaptured;
        private Vector3 switchCameraOffset;
        private FlightCamera.Modes switchCameraMode;
        private bool shipCameraSaved;
        private float shipCameraDistance;
        private float shipCameraPitchDeg;
        private float shipCameraHeadingDeg;

        private bool autosaveStopped;
        private bool inputLockSet;

        // Teardown.
        private bool teardownWaitTerrain;
        private int terrainReadyTicks;
        private int teardownTicks;

        // The landed ship's spot at the hand-over out and the settle check after the hand-back
        // (7.2 step 6): stepped from Tick while Idle, outliving the watch by about a second.
        private readonly FarWatchShipSettleWatch settleWatch = new FarWatchShipSettleWatch();
        private bool shipSpotCaptured;
        private CelestialBody shipSpotBody;
        private double shipSpotLat, shipSpotLon, shipSpotAlt;
        private Vessel settleShip;
        private uint settleShipPid;

        // Per-tick batch counters, one summary every TickSummaryIntervalSeconds.
        private int winTicks, winWrites, winSkips, winFloorClamps, winHoldRenewals, winRecentres;
        private double winMaxDev;
        // The drone against the ghost the engine drew (16.2), per watch: an independent check of
        // the mover's playback clock, sampled in LateUpdate after the engine placed the ghosts.
        private double ghostDevMax;
        private int ghostDevSamples, ghostDevSkips;
        // The samples taken above the ghost-hide rate (owner ruling 2026-11-29 12:06Z: the
        // watched ghost stays drawn at any warp), reported on their own line.
        private double highWarpDevMax;
        private int highWarpDevSamples;
        // The drone's distance from the floating origin at render time, at 1x, per watch (6.3
        // step 6): what render mods that read the camera once per frame see the world jump by.
        private double originDistMax;
        private int originDistSamples;
        private bool droneFollowWritten;
        // A follow-target jump (an SOI hop or a same-body teleport of the target): the written
        // jump is kept out of maxDevM and the drone-to-ghost sample is skipped for a few rendered
        // frames after it (the drawn ghost and the written drone can sit a frame apart across the
        // jump); counted and reported, never silently dropped.
        private int ghostDevSkipUntilFrame = -1;
        private int followJumps, ghostDevJumpSkips;
        private double ghostDevJumpWindowMax;
        private bool postJumpSamplePending;
        private string lastFollowJumpKind;
        // A re-key to another copy of a loop: the drone stands at the old copy until its first
        // write at the new one, and that frame's sample still reads the old spot, so the write
        // opens the jump sample window (kind LoopCopyRekey) like a target jump.
        private bool loopCopyRekeyWritePending;

        // Admission (8.1 / 8.2): the last verdict, the cached one the greyed controls poll, and the
        // baseline the in-watch re-check compares against (8.4).
        private FarWatchSafetyVerdict verdict;
        private bool hasCachedVerdict;
        private FarWatchSafetyVerdict cachedVerdict;
        private float cachedVerdictRealTime = -100f;
        private string lastVerdictKey;
        private double returnUT = double.NaN;
        private FarWatchReturnCause returnCause = FarWatchReturnCause.None;
        private CelestialBody recheckBody;
        private double recheckSma, recheckEcc;
        private string recheckNodeSig, recheckAlarmSig;
        private double recheckGameUT;
        private float recheckRealTime;

        // The end that was forced (return point, ship unsafe): one screen message at Idle (ruled).
        private FarWatchReturnCause forcedReturnCause = FarWatchReturnCause.None;
        // The re-check's refusal behind a ShipUnsafe forced return (the message names it).
        private FarWatchRefusal forcedReturnRefusal = FarWatchRefusal.None;
        // After the hand-back: re-enter today's near watch on this recording (8.4), or switch to
        // this vessel (8.5).
        private string resumeNearWatchRecordingId;
        private Vessel pendingSwitchTarget;
        // The switch's own gated path (the Re-Fly refusal, the pre-switch dialog, the intent arm),
        // replayed once the hand-back is done (8.5); a switch never bypasses them.
        private Action<Vessel> pendingSwitchReplay;
        // A direct far start (W on a far ghost): watch mode is entered at the drone's arrival.
        private int pendingWatchEntryIndex = -1;
        // The takeover attempts of the current near watch (paced; the snap-back message names the refusal).
        private readonly FarWatchTakeoverGate takeoverGate = new FarWatchTakeoverGate();

        // The watched ghost's state as the warp limits read it (8.4), refreshed every follow tick.
        private bool ghostWarpValid;
        private CelestialBody ghostWarpBody;
        private bool ghostLanded;
        private bool ghostOverWater;
        private SegmentEnvironment? ghostEnvironment;
        private string ghostShipName;
        private double ghostGroundVertical, ghostGroundHorizontal, prevGroundLat, prevGroundLon, prevGroundAlt;
        private double ghostAltitude, ghostHeight, ghostVUp, ghostSrfSpeedSq, ghostGee, ghostGravity;
        private Vector3d ghostSurfaceVelocity, ghostGroundRotation, ghostUp;
        // The follow tick just run read the ghost; the tick before it did.
        private bool shipSampled, shipSampledBefore;
        // Where the ship of shipPlaceRecordingId stands or was last read, before the terrain floor.
        private string shipPlaceRecordingId;
        private CelestialBody shipPlaceBody;
        private double shipPlaceAltitude, shipPlaceHeight;
        private bool ghostHasConic;
        private FarWatchConic ghostConic;
        private Vector3d prevGhostVObt;
        private Vector3d prevGhostR;
        private double prevGhostVUT = double.NaN;
        private string warpLimitCause = "none";
        internal const double GhostLandedHeightMeters = WatchedShipReadings.LandedHeightMeters;
        internal const double GhostLandedSpeed = WatchedShipReadings.LandedSpeed;

        internal FarWatchController(ParsekFlight host)
        {
            this.host = host;
        }

        internal FarWatchState State => state;
        internal bool IsRunning => FarWatchTransitions.IsRunning(state);
        internal bool HoldsTheFlightExits => FarWatchTransitions.HoldsTheFlightExits(state);
        internal FarWatchEndReason LastEndReason => endReason;
        internal Vessel Ship => ship;
        internal int GhostIndex => ghostIndex;
        internal bool IsFollowingGhost => followGhost;
        internal double ReturnUT => returnUT;
        internal FarWatchReturnCause ReturnCause => returnCause;
        internal string WarpLimitCause => warpLimitCause;

        // ------------------------------------------------------------------ admission

        /// <summary>
        /// The ship-safety verdict (8.1 / 8.2). Idle: the active vessel is the ship and stock's
        /// ClearToSave reads it; running: the parked ship, which cannot change state on rails.
        /// <paramref name="useCache"/> serves the greyed controls' poll from a one-second cache.
        /// </summary>
        internal FarWatchSafetyVerdict EvaluateAdmission(string trigger, bool useCache)
        {
            float real = Time.realtimeSinceStartup;
            if (useCache && hasCachedVerdict && real - cachedVerdictRealTime < 1f)
                return cachedVerdict;
            double now = Planetarium.GetUniversalTime();
            Vessel s = IsRunning ? ship : BorrowedFocus.FlownVessel();
            ClearToSaveStatus cts = ClearToSaveStatus.CLEAR;
            string pending = null;
            if (!IsRunning)
            {
                // logMsg false: the no-arg overload posts stock's refusal as a screen message,
                // and this runs on the Watch buttons' poll.
                try { cts = FlightGlobals.ClearToSave(false); } catch (Exception) { cts = ClearToSaveStatus.CLEAR; }
                string entry = FarWatchTransitions.EvaluateEntryRefusal(host.BuildFarWatchEntryInputs(-1, false, false));
                if (FarWatchTransitions.IsPendingWindowRefusal(entry))
                    pending = entry;
            }
            bool reFly = ParsekScenario.Instance != null && ParsekScenario.Instance.ActiveReFlySessionMarker != null;
            Dictionary<string, ExtrapolationBody> bodies;
            if (!IncompleteBallisticSceneExitFinalizer.TryBuildExtrapolationBodies("far-watch", now, out bodies))
                bodies = null;
            // While running, the subject is the saved ship (never the active drone), and it is
            // not the active vessel, so its surface speed is read in its own frame.
            FarWatchSafetyInputs inputs = FarWatchPathGatherer.Gather(s, !IsRunning, now, cts, pending, reFly, bodies,
                !IsRunning && s != null ? CollectExposed(s) : null);
            FarWatchSafetyVerdict v = FarWatchShipSafety.Evaluate(inputs);
            string line = FarWatchShipSafety.FormatVerdictLine(v, inputs.Ship != null ? inputs.Ship.Path : null,
                inputs.Exposed.Count, trigger, inputs.Ship);
            string key = v.Kind + "/" + v.Reason;
            if (key != lastVerdictKey)
            {
                lastVerdictKey = key;
                ParsekLog.Info("FarWatchSafety", line + (pending != null ? " window=" + pending : string.Empty));
            }
            else
            {
                ParsekLog.VerboseRateLimited("FarWatchSafety", "far-watch-verdict-" + key, line, 5.0);
            }
            cachedVerdict = v;
            hasCachedVerdict = true;
            cachedVerdictRealTime = real;
            return v;
        }

        /// <summary>
        /// Every other loaded vessel within its own pack range of the ship (the vessels stock keeps
        /// alive only because the ship is near; 8.2 rules 4, 6, 7). Map ghosts and the drone are
        /// never exposed. A range mod's longer pack range counts here, so a ship that only the mod
        /// keeps in physics is judged as one stock lets go of: the mod's range is off in the watch.
        /// </summary>
        private static List<Vessel> CollectExposed(Vessel ship)
        {
            var into = new List<Vessel>();
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            if (loaded == null)
                return into;
            Vector3d shipPos = ship.GetWorldPos3D();
            int skipped = 0;
            for (int k = 0; k < loaded.Count; k++)
            {
                Vessel v = loaded[k];
                if (v == null || v == ship || CameraDrone.Is(v) || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)
                    || v.vesselType == VesselType.Flag || v.vesselType == VesselType.SpaceObject)
                {
                    skipped++;
                    continue;
                }
                float pack;
                try { pack = v.vesselRanges.GetSituationRanges(v.situation).pack; }
                catch (Exception) { skipped++; continue; }
                if (!FarWatchShipSafety.IsExposed((v.GetWorldPos3D() - shipPos).magnitude, pack))
                {
                    skipped++;
                    continue;
                }
                into.Add(v);
            }
            // A refused start is asked again every second for as long as the ghost needs the drone.
            ParsekLog.VerboseRateLimited("FarWatchSafety", "exposed|" + into.Count + "|" + skipped, string.Format(ic,
                "exposed vessels collected count={0} skipped={1} loaded={2}", into.Count, skipped, loaded.Count));
            return into;
        }

        /// <summary>
        /// The hover reason of a greyed far-watch control (12.2) for a refused verdict: stock's
        /// own ClearToSave sentence for a stock refusal, else the sentence of the verdict's own cause.
        /// </summary>
        internal static string DescribeRefusalForHover(FarWatchSafetyVerdict v)
        {
            string key = FarWatchShipSafety.StockReasonKey(v.Reason);
            string stock = null;
            if (key != null)
            {
                try { stock = KSP.Localization.Localizer.Format(key); } catch (Exception) { stock = null; }
            }
            return FarWatchShipSafety.HoverText(v.Reason, stock, v.ReturnCause);
        }

        /// <summary>
        /// The one far-start predicate (8.1 to 8.3, D1): the entry refusals of
        /// <see cref="FarWatchTransitions.EvaluateEntryRefusal"/> first, then the ship's safety
        /// verdict. A Watch button's enabled state, its hover reason, the click, the takeover
        /// and <see cref="TryStart"/> all read it.
        /// </summary>
        internal FarWatchStartCheck EvaluateFarStart(int recordingIndex, bool follow, string trigger, bool useCache)
        {
            string entry = FarWatchTransitions.EvaluateEntryRefusal(host.BuildFarWatchEntryInputs(recordingIndex, IsRunning, follow));
            return FarWatchDecisions.ComposeStartCheck(entry, () => EvaluateAdmission(trigger, useCache),
                DescribeRefusalForHover);
        }

        private void AdoptVerdict(FarWatchSafetyVerdict v)
        {
            verdict = v;
            returnUT = v.HasReturn ? v.ReturnUT : double.NaN;
            returnCause = v.HasReturn ? v.ReturnCause : FarWatchReturnCause.None;
            if (v.HasReturn)
                ParsekLog.Info(Tag, string.Format(ic, "return point set returnUT={0} cause={1} dangerUT={2}",
                    v.ReturnUT.ToString("F1", ic), v.ReturnCause,
                    double.IsPositiveInfinity(v.DangerUT) ? "inf" : v.DangerUT.ToString("F1", ic)));
            CaptureRecheckBaseline();
        }

        private void CaptureRecheckBaseline()
        {
            recheckBody = ship != null ? ship.mainBody : null;
            recheckSma = ship != null && ship.orbit != null ? ship.orbit.semiMajorAxis : double.NaN;
            recheckEcc = ship != null && ship.orbit != null ? ship.orbit.eccentricity : double.NaN;
            var nodes = new List<double>();
            var alarms = new List<double>();
            if (ship != null)
            {
                FarWatchPathGatherer.ReadNodeUTs(ship, nodes);
                FarWatchPathGatherer.ReadAlarmUTs(ship.persistentId, alarms);
            }
            recheckNodeSig = FarWatchPathGatherer.Signature(nodes);
            recheckAlarmSig = FarWatchPathGatherer.Signature(alarms);
            recheckGameUT = Planetarium.GetUniversalTime();
            recheckRealTime = Time.realtimeSinceStartup;
        }

        /// <summary>
        /// The in-watch re-check (8.4): game time against the return point every tick (O(1)), and a
        /// recomputation of the path and verdict on an SOI change, an orbit change, a node or alarm
        /// change, or every 600 s of game time, at most once per real second.
        /// </summary>
        private void CheckReturnAndRecheck()
        {
            if (ship == null || state != FarWatchState.Following)
                return;
            double now = Planetarium.GetUniversalTime();
            if (FarWatchDecisions.IsReturnDue(now, returnUT))
            {
                ParsekLog.Info(Tag, string.Format(ic, "return point reached ut={0} returnUT={1} cause={2}",
                    now.ToString("F1", ic), returnUT.ToString("F1", ic), returnCause));
                forcedReturnCause = returnCause == FarWatchReturnCause.None ? FarWatchReturnCause.Danger : returnCause;
                RequestEnd(FarWatchEndReason.ReturnPoint);
                return;
            }
            float real = Time.realtimeSinceStartup;
            if (real - recheckRealTime < 1f)
                return;
            bool bodyChanged = ship.mainBody != recheckBody;
            bool orbitChanged = ship.orbit != null
                && (Math.Abs(ship.orbit.semiMajorAxis - recheckSma) > 1.0 || Math.Abs(ship.orbit.eccentricity - recheckEcc) > 1e-6);
            var nodes = new List<double>();
            var alarms = new List<double>();
            FarWatchPathGatherer.ReadNodeUTs(ship, nodes);
            FarWatchPathGatherer.ReadAlarmUTs(ship.persistentId, alarms);
            string trigger = FarWatchDecisions.RecheckTrigger(bodyChanged, orbitChanged,
                FarWatchPathGatherer.Signature(nodes) != recheckNodeSig,
                FarWatchPathGatherer.Signature(alarms) != recheckAlarmSig,
                now - recheckGameUT, real - recheckRealTime);
            if (trigger == null)
                return;
            FarWatchSafetyVerdict v = EvaluateAdmission(trigger, useCache: false);
            if (!v.IsAllowed)
            {
                forcedReturnCause = FarWatchDecisions.RecheckReturnCause(v);
                forcedReturnRefusal = v.Reason;
                ParsekLog.Info(Tag, string.Format(ic, "re-check refused the ship trigger={0} reason={1} cause={2}; handing back",
                    trigger, FarWatchShipSafety.RefusalToken(v.Reason), forcedReturnCause));
                RequestEnd(FarWatchEndReason.ShipUnsafe);
                return;
            }
            AdoptVerdict(v);
        }

        // ------------------------------------------------------------------ takeover and W

        /// <summary>
        /// Takeover from the near watch at 50 km (8.4): starts the far watch on the watched ghost
        /// when the far start is allowed. Every refusal paces the next attempt to one per real
        /// second (<see cref="FarWatchTakeoverGate"/>) and is remembered for this watch, so the
        /// 50 km snap-back names its reason once.
        /// </summary>
        internal void CheckTakeover(int recordingIndex, string recordingId, double distanceToShip, bool needsGround = false)
        {
            if (!FarWatchDecisions.ShouldTakeOver(host.IsWatchingGhost, state, distanceToShip, needsGround))
                return;
            double real = Time.realtimeSinceStartup;
            if (!takeoverGate.ShouldAttempt(recordingId, real))
                return;
            if (needsGround && takeoverGate.GroundRefusalStands)
            {
                ParsekLog.VerboseRateLimited(Tag, "takeover-ground-stands",
                    "near watch goes on over a low ghost: its takeover was refused rec=#" + recordingIndex.ToString(ic), 30.0);
                return;
            }
            string line = string.Format(ic, "takeover requested rec=#{0} id={1} distToShipKm={2}{3}",
                recordingIndex, recordingId ?? "(null)", (distanceToShip / 1000.0).ToString("F1", ic),
                needsGround ? " for=ground" : "");
            if (takeoverGate.IsFirstAttempt(recordingId, needsGround))
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.VerboseRateLimited(Tag, "takeover-requested", line, 5.0);
            FarWatchStartCheck check = EvaluateFarStart(recordingIndex, true, "takeover", useCache: false);
            string refusal = check.Refusal;
            if (refusal == null && TryStart(recordingIndex, true, false, out refusal))
            {
                takeoverGate.Clear();
                return;
            }
            // A refusal past the predicate (watch entry, the build) has no player-facing reason.
            string hover = check.Refusal != null ? check.Hover : null;
            bool changed = takeoverGate.RecordRefusal(recordingId, real, refusal ?? "(none)", hover, needsGround);
            string refusedLine = "takeover refused reason=" + (refusal ?? "(none)") + " rec=#" + recordingIndex.ToString(ic);
            if (changed)
                ParsekLog.Info(Tag, refusedLine);
            else
                ParsekLog.VerboseRateLimited(Tag, "takeover-refused-" + (refusal ?? "none"), refusedLine, 5.0);
        }

        /// <summary>The near-watched ghost asks for no takeover on this frame, or the player pressed Watch
        /// (<see cref="FarWatchTakeoverGate.ForgetGroundRefusal"/>).</summary>
        internal void ForgetGroundRefusal() => takeoverGate.ForgetGroundRefusal();

        /// <summary>
        /// Today's snap-back at the near-watch cutoff (8.4): when the takeover of this watch was
        /// refused, one screen message names that refusal's reason (ruled).
        /// </summary>
        internal void OnNearWatchSnapBack(string recordingId)
        {
            string msg = takeoverGate.TakeSnapBackMessage(recordingId);
            if (msg == null)
                return;
            ParsekLog.Info(Tag, "snap-back screen message: " + msg);
            ParsekLog.ScreenMessage(msg, 5f);
        }

        /// <summary>
        /// The W / Watch decision for recording <paramref name="recordingIndex"/> (12.2), one for
        /// the button and the click (D1): the far start reads <see cref="EvaluateFarStart"/>, and
        /// a running far watch takes a W only in Following. <paramref name="hover"/> is the
        /// refusal's hover reason, or null for today's.
        /// </summary>
        internal FarWatchWatchRequest DecideWatchRequest(int recordingIndex, bool ghostResolvable, bool isWatchedIndex,
            bool ghostOnShipBody, double distanceToShip, string trigger, bool useCache, out string hover,
            bool needsGround = false)
        {
            hover = null;
            // Any body (step 4): a far start is any resolvable ghost not within today's near watch.
            bool farStart = state == FarWatchState.Idle && ghostResolvable && !isWatchedIndex
                && IsFiniteD(distanceToShip)
                && (needsGround || !FarWatchDecisions.IsWithinNearWatch(ghostOnShipBody, distanceToShip));
            FarWatchStartCheck check = farStart ? EvaluateFarStart(recordingIndex, true, trigger, useCache) : default(FarWatchStartCheck);
            FarWatchWatchRequest d = FarWatchDecisions.DecideWatchRequest(state, followGhost, ghostResolvable, isWatchedIndex,
                ghostOnShipBody, distanceToShip, farStart && check.IsAllowed, rewatch, IsRewatchMemberIndex(recordingIndex), needsGround);
            hover = FarWatchDecisions.WatchRequestHover(d, check.Hover);
            return d;
        }

        /// <summary>
        /// Carries out a W decision the far watch owns (12.2): a direct far start, or a hand-back
        /// before a near watch. False for any other decision (the caller's).
        /// </summary>
        internal bool ActOnWatchRequest(FarWatchWatchRequest d, int recordingIndex, string recordingId)
        {
            switch (d)
            {
                case FarWatchWatchRequest.FarWatchDirect:
                    string refusal;
                    if (!TryStart(recordingIndex, true, true, out refusal))
                        ParsekLog.Info(Tag, "direct far start refused reason=" + (refusal ?? "(none)"));
                    return true;
                case FarWatchWatchRequest.HandBackThenNearWatch:
                    resumeNearWatchRecordingId = recordingId;
                    RequestEnd(FarWatchEndReason.WatchNearGhost);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// [ or ] while the far watch runs (12.2): ends it, the camera back on the ship. In a
        /// rewatch it never leaves: ] and [ step through the mission's vessels
        /// (design-mission-rewatch.md 2; the pause menu's exits are the way out, 11.17).
        /// </summary>
        internal void OnCycleKey(bool prev)
        {
            if (rewatch)
            {
                // During a warp the first press only drops time to 1x (owner card 2026-12-11,
                // design-mission-rewatch.md 13.9); the next press steps.
                if (RewatchSession.TryDropToRealTimeForCycleKey(prev ? "[" : "]"))
                    return;
                // A rewatch is left only through the pause menu (owner ruling 2026-12-09 22:50Z):
                // ] steps to the next vessel of the mission, [ to the previous one.
                bool stepped = host != null && host.StepRewatchMemberByKey(prev);
                // The player's step wins over a next-ship countdown (design-mission-rewatch.md 14, S8).
                if (stepped)
                    RewatchSession.NotePlayerMemberStep();
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "cycle key {0} pressed in a rewatch state={1}: {2}", prev ? "[" : "]", state,
                    stepped ? "stepped to another vessel of the mission" : "no step, the watch goes on"));
                return;
            }
            ParsekLog.Info(Tag, string.Format(ic, "cycle key {0} pressed state={1}; ending the far watch",
                prev ? "[" : "]", state));
            RequestEnd(FarWatchEndReason.PlayerStop);
        }

        // A pause-menu button pressed during the far watch (Load, Revert, the exits): it runs
        // from a freshly drawn menu once the hand-back lets the flight exits go (9.3).
        private int pauseMenuReplayLabelIndex = -1;
        private string pauseMenuReplayText;
        private float pauseMenuReplayArmedRealtime;
        internal const double PauseMenuReplayTimeoutSeconds = 60.0;

        /// <summary>
        /// Load, Revert or a flight exit from the pause menu during the far watch (9.3): end the
        /// watch the way [ or ] does, then run that button once the ship is back.
        /// </summary>
        internal void EndFromPauseMenu(int labelIndex, string optionText)
        {
            if (!IsRunning || rewatch)
            {
                ParsekLog.Verbose(Tag, "pause menu end ignored button=" + (optionText ?? "(none)")
                    + " running=" + IsRunning + " rewatch=" + rewatch);
                return;
            }
            pauseMenuReplayLabelIndex = labelIndex;
            pauseMenuReplayText = optionText;
            pauseMenuReplayArmedRealtime = Time.realtimeSinceStartup;
            ParsekLog.Info(Tag, string.Format(ic,
                "pause menu button={0} during the far watch state={1}: ending the watch, the button runs after the hand-back",
                optionText ?? "(none)", state));
            RequestEnd(FarWatchEndReason.PlayerStop);
        }

        private void TickPauseMenuReplay()
        {
            bool pending = pauseMenuReplayLabelIndex >= 0;
            if (!pending)
                return;
            double elapsed = Time.realtimeSinceStartup - pauseMenuReplayArmedRealtime;
            PauseMenuReplayStep step = FarWatchPauseMenuButtons.DecideReplay(
                pending, HoldsTheFlightExits, elapsed, PauseMenuReplayTimeoutSeconds,
                menuReopened: ReadPauseMenuOpenCore());
            if (step == PauseMenuReplayStep.Wait)
                return;
            int labelIndex = pauseMenuReplayLabelIndex;
            string text = pauseMenuReplayText;
            ClearPauseMenuReplay();
            if (step == PauseMenuReplayStep.Cancel)
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "pause menu button={0} cancelled: the pause menu was opened again during the hand-back ({1:F1}s)",
                    text ?? "(none)", elapsed));
                return;
            }
            if (step == PauseMenuReplayStep.Drop)
            {
                ParsekLog.Warn(Tag, string.Format(ic,
                    "pause menu button={0} dropped: the far watch still holds the flight exits after {1:F1}s state={2}",
                    text ?? "(none)", elapsed, state));
                return;
            }
            bool ran;
            try
            {
                ran = FarWatchPauseMenuButtons.TryRunStockButton(labelIndex);
            }
            catch (Exception ex)
            {
                ran = false;
                ParsekLog.Warn(Tag, "pause menu button replay threw " + ex.GetType().Name + ": " + ex.Message);
            }
            ParsekLog.Info(Tag, string.Format(ic,
                "pause menu button={0} after the far watch ended ({1:F1}s): {2}",
                text ?? "(none)", elapsed, ran ? "stock's button ran" : "button not found, the menu is left open"));
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool ReadPauseMenuOpenCore()
        {
            return PauseMenu.exists && PauseMenu.isOpen;
        }

        private void ClearPauseMenuReplay()
        {
            pauseMenuReplayLabelIndex = -1;
            pauseMenuReplayText = null;
        }

        /// <summary>
        /// A switch to another vessel during the watch (map Switch To, alarm Jump, any other
        /// switch the drone's token refused): hand back first, then today's switch runs with its
        /// own gates (8.5, ruled). <paramref name="gatedReplay"/> is that switch's gated path,
        /// called with the target once the ship is active again.
        /// </summary>
        internal void RequestEndThenSwitch(Vessel target, string source, Action<Vessel> gatedReplay)
        {
            if (!IsRunning)
                return;
            if (rewatch)
            {
                // No vessel switch in a rewatch (design-mission-rewatch.md 2): refused, the
                // visit goes on.
                ParsekLog.Info(RewatchDecisions.Tag, string.Format(ic, "Switch refused target={0} via={1}",
                    target != null ? target.vesselName : "(none)", source ?? "(none)"));
                return;
            }
            bool toShip = target != null && target == ship;
            pendingSwitchTarget = toShip ? null : target;
            pendingSwitchReplay = toShip ? null : gatedReplay;
            ParsekLog.Info(Tag, string.Format(ic, "switch requested during far watch target={0} toShip={1} source={2}",
                target != null ? target.persistentId : 0u, toShip, source ?? "(none)"));
            RequestEnd(FarWatchEndReason.SwitchRequested);
        }

        private static bool IsFiniteD(double x)
        {
            return !double.IsNaN(x) && !double.IsInfinity(x);
        }

        // ------------------------------------------------------------------ start

        /// <summary>
        /// Starts a far watch on recording <paramref name="recordingIndex"/> (the near watch is
        /// entered first when it is not already on that ghost). Returns false with a refusal
        /// reason when entry is refused; nothing is built then.
        /// </summary>
        internal bool TryStart(int recordingIndex, bool follow, bool direct, out string refusal)
        {
            // Entry (8.3) and admission (8.2): the ship must be safe on rails for the whole
            // watch, or until a return point far enough ahead.
            FarWatchStartCheck check = EvaluateFarStart(recordingIndex, follow, "start", useCache: false);
            refusal = check.Refusal;
            if (refusal != null)
            {
                ParsekLog.InfoRateLimited(Tag, "start-refused-" + refusal,
                    string.Format(ic, "start refused reason={0} rec=#{1}", refusal, recordingIndex), 5.0);
                return false;
            }
            FarWatchSafetyVerdict admission = check.Verdict;
            host.ReleaseShipHullCameraForFarWatch();
            host.ReleaseCameraToolsForFarWatch();

            Vessel active = FlightGlobals.ActiveVessel;
            // Follow needs the ghost camera; a hold watch keeps the camera on the drone beside
            // the ship, so a ghost beyond the near-watch range (or on another body) is fine. A
            // direct far start (W on a ghost past the near-watch range) enters watch mode when
            // the drone has focus, so the camera never sits on a ghost hundreds of km from the
            // active vessel.
            pendingWatchEntryIndex = -1;
            if (follow && direct && !(host.IsWatchingGhost && host.WatchedRecordingIndex == recordingIndex))
            {
                if (host.IsWatchingGhost)
                    host.ExitWatchMode(endReason: WatchEndWarp.KeepFarWatchStart);
                pendingWatchEntryIndex = recordingIndex;
            }
            else
            {
                if (follow && (!host.IsWatchingGhost || host.WatchedRecordingIndex != recordingIndex))
                    host.EnterNearWatch(recordingIndex);
                if (follow && (!host.IsWatchingGhost || host.WatchedRecordingIndex != recordingIndex))
                {
                    refusal = "watch-entry-refused";
                    ParsekLog.Info(Tag, string.Format(ic, "start refused reason={0} rec=#{1}", refusal, recordingIndex));
                    return false;
                }
            }

            ship = active;
            shipName = active.vesselName;
            ghostIndex = recordingIndex;
            var committed = PlaybackRows.All;
            ghostRecordingId = recordingIndex < committed.Count ? committed[recordingIndex].RecordingId : null;
            followGhost = follow;
            endReason = FarWatchEndReason.None;
            int keepPendingEntry = pendingWatchEntryIndex;
            ResetPerWatchState();
            pendingWatchEntryIndex = keepPendingEntry;
            AdoptVerdict(admission);

            // The switch runs at 1x; the near watch's rate goes back at Following (8.4 carry).
            CaptureTakeoverWarp();
            TimeWarp.SetRate(0, true);
            CameraDroneIdentity.SetShip(active.persistentId, active.id);
            Transition(FarWatchTrigger.StartAdmitted, FarWatchEndReason.None);

            CelestialBody body = active.mainBody;
            Vector3d droneWorld;
            bool held;
            if (!CameraDrone.TryComputeBesideShip(active.GetWorldPos3D(), body.position, active.obt_velocity,
                    active.LandedOrSplashed, CameraDrone.SpawnOffsetMeters, out droneWorld, out held))
            {
                FailSpawn(FarWatchEndReason.BuildFailed, "placement-degenerate");
                refusal = "placement-degenerate";
                return false;
            }
            Vector3d vel = active.obt_velocity;
            if (held)
            {
                SetHoldPoint(body, droneWorld);
                vel = body.getRFrmVel(droneWorld);
            }
            else
            {
                surfaceHeld = false;
                holdBody = body;
            }

            string why;
            Vessel built = CameraDrone.TryBuild(body, droneWorld, vel, held, out why);
            if (built == null)
            {
                FailSpawn(FarWatchEndReason.BuildFailed, why);
                refusal = "build-failed:" + why;
                return false;
            }
            drone = built;
            ParsekLog.Info(DroneTag, string.Format(ic,
                "drone placed beside ship pid={0} shipPid={1} distToShip={2} surfaceHeld={3} body={4}",
                built.persistentId, active.persistentId,
                (built.GetWorldPos3D() - active.GetWorldPos3D()).magnitude.ToString("F1", ic), held, body.bodyName));
            return true;
        }

        private void ResetPerWatchState()
        {
            if (settleWatch.Armed)
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "ship settle check dropped: a new far watch started shipPid={0} ticks={1}",
                    settleShipPid, settleWatch.Ticks));
                settleWatch.Disarm();
            }
            DropGroundHold("new-far-watch");
            awaitingShipUnload = false;
            settleShip = null;
            settleShipPid = 0;
            shipSpotCaptured = false;
            shipSpotBody = null;
            ResetReleaseTraceState();
            ResetCameraFrameHoldState();
            warpModeLogKey = null;
            followVelocitySourceKey = null;
            shipLostScreenPending = false;
            ResetShipLiveness();
            drone = null;
            destroyingDrone = false;
            switchedOut = false;
            cameraLost = false;
            shipPartsAtHandover = -1;
            shipStructureVoided = false;
            framesInState = 0;
            shipLoadedFrames = 0;
            handbackRetried = false;
            handbackSwitchRetried = false;
            recorderWaitUpdates = 0;
            prevUT = double.NaN;
            prevBody = null;
            lastVDiff = Vector3d.zero;
            lastVObt = Vector3d.zero;
            followSampled = false;
            followJumpPending = true;
            droneFollowWritten = false;
            ghostDevMax = 0.0;
            ghostDevSamples = 0;
            ghostDevSkips = 0;
            highWarpDevSamples = 0;
            highWarpDevMax = 0.0;
            originDistSamples = 0;
            originDistMax = 0.0;
            followVelocityFromDifference = false;
            followTargetJumpedLastTick = false;
            ghostDevSkipUntilFrame = -1;
            followJumps = 0;
            ghostDevJumpSkips = 0;
            pastEndHeldRecordingId = null;
            seamCoastRecordingId = null;
            ResetPredictedTailFollow();
            pastEndHoldIndex = -1;
            pastEndHoldTicks = 0;
            pastEndMinAltM = double.NaN;
            endOrbitPlacedRecordingId = null;
            ghostDevJumpWindowMax = 0.0;
            postJumpSamplePending = false;
            lastFollowJumpKind = null;
            loopCopyRekeyWritePending = false;
            lastBodyMatchKey = null;
            winTicks = winWrites = winSkips = winFloorClamps = winHoldRenewals = winRecentres = 0;
            winMaxDev = 0.0;
            invalidStreak = 0;
            switchCameraCaptured = false;
            shipCameraSaved = false;
            teardownWaitTerrain = false;
            terrainReadyTicks = 0;
            teardownTicks = 0;
            terrainAlign.Clear();
            groundSettle.Reset();
            groundAsItIs = false;
            returnUT = double.NaN;
            returnCause = FarWatchReturnCause.None;
            forcedReturnCause = FarWatchReturnCause.None;
            forcedReturnRefusal = FarWatchRefusal.None;
            resumeNearWatchRecordingId = null;
            pendingSwitchTarget = null;
            pendingSwitchReplay = null;
            pendingWatchEntryIndex = -1;
            pendingWatchEntryReady = false;
            postTeardownPending = false;
            ghostWarpValid = false;
            shipSampled = false;
            shipPlaceRecordingId = null;
            shipPlaceBody = null;
            ghostWarpBody = null;
            prevGhostVUT = double.NaN;
            warpLimitCause = "none";
            ResetGapState();
        }

        private void FailSpawn(FarWatchEndReason reason, string why)
        {
            ParsekLog.Warn(Tag, string.Format(ic, "spawn failed reason={0} detail={1}", reason, why ?? "(none)"));
            Transition(FarWatchTrigger.SpawnFailed, reason);
            ResolveAbort();
        }

        // ------------------------------------------------------------------ per-frame (Update)

        /// <summary>Per-frame progress of the frame-counted waits, and the camera net (7.5).</summary>
        internal void Update()
        {
            UpdateRewatchCurtain();
            TickPauseMenuReplay();
            if (!IsRunning)
            {
                terrainReset.Clear();
                RunPostTeardown();
                TickHandbackWarpCarry();
                return;
            }
            framesInState++;
            ReassertInputLock();
            CheckShipLiveness();
            CheckCamera();
            terrainReset.Tick();
            if (shipLastPlacePending)
                UpdateShipLastPlace();
            if (pendingMissionCopyRoot >= 0)
                UpdateMissionCopyAfterHold();
            if (FarWatchTransitions.ShouldShowShipLostScreen(state, shipLostScreenPending, framesInState, ShipLostScreenDelayFrames))
            {
                shipLostScreenPending = false;
                ShowShipLostFlightResults();
            }
            switch (state)
            {
                case FarWatchState.Spawning:
                    UpdateSpawning();
                    break;
                case FarWatchState.HandoverOut:
                    UpdateHandoverOut();
                    break;
                case FarWatchState.HandoverBack:
                    UpdateHandoverBack();
                    break;
                case FarWatchState.Following:
                    UpdateFollowingEntry();
                    break;
            }
        }

        /// <summary>
        /// A direct far start (12.2) enters watch mode once the drone has focus and the first
        /// follow tick has moved it to the ghost, so the camera never targets a ghost hundreds of
        /// km from the active vessel.
        /// </summary>
        private void UpdateFollowingEntry()
        {
            if (UpdateRewatchFollowingEntry())
                return;
            if (pendingWatchEntryIndex < 0 || !pendingWatchEntryReady)
                return;
            // The rows may have shifted since the start (a commit, another ship's row): by id.
            int idx = ResolveGhostIndex(PlaybackRows.All);
            pendingWatchEntryIndex = -1;
            pendingWatchEntryReady = false;
            host.EnterWatchModeForFarWatch(idx);
            bool ok = host.IsWatchingGhost && host.WatchedRecordingIndex == idx;
            ParsekLog.Info(Tag, string.Format(ic, "direct far start entered watch mode rec=#{0} ok={1}", idx, ok));
            if (!ok)
                RequestEnd(FarWatchEndReason.WatchExit);
            else
            {
                RestoreSwitchCamera();
                ResumeCarriedMountedCamera(idx);
            }
        }

        private void UpdateSpawning()
        {
            if (drone == null)
            {
                FailSpawn(FarWatchEndReason.BuildFailed, "drone-null");
                return;
            }
            if (!drone.loaded)
            {
                if (framesInState > SpawnLoadMaxFrames)
                {
                    FailSpawn(FarWatchEndReason.SpawnTimeout, "not-loaded-in-" + SpawnLoadMaxFrames.ToString(ic) + "-frames");
                }
                return;
            }
            shipLoadedFrames++;
            if (shipLoadedFrames < DroneLoadedSettleFrames)
                return;
            CheckBuiltModules();
            BeginHandoverOut();
        }

        private void CheckBuiltModules()
        {
            var partModules = new List<string>();
            var vesselModules = new List<string>();
            CameraDrone.CollectModuleNames(drone, partModules, vesselModules);
            List<string> problems = CameraDrone.DescribeModuleProblems(partModules, vesselModules);
            if (problems.Count > 0)
                ParsekLog.Warn(DroneTag, "drone module contract differs: " + string.Join(",", problems.ToArray()));
            else
                ParsekLog.Verbose(DroneTag, "drone module contract ok: part=" + string.Join("+", partModules.ToArray())
                    + " vessel=" + string.Join("+", vesselModules.ToArray()));
        }

        private void BeginHandoverOut()
        {
            Transition(FarWatchTrigger.DroneLoaded, FarWatchEndReason.None);
            StopAutosave();
            SetInputLock();
            host.DisarmPostSwitchAutoRecordForFarWatch();
            SaveShipCamera();
            CaptureShipSpot();
            ArmPrelaunchGuardAtWatchStart();

            if (!drone.loaded)
            {
                ParsekLog.Error(Tag, "HandoverOut: drone not loaded at the switch (loaded-before-switch rule)");
                Transition(FarWatchTrigger.SwitchOutFailed, FarWatchEndReason.SwitchFailed);
                ResolveAbort();
                return;
            }
            shipPartsAtHandover = ReadShipPartCount(ship);
            SpawnedHarvesterRestore.ArmForFarWatch(ship);
            bool ok = ForceSwitch(drone, "drone");
            if (!ok)
            {
                Transition(FarWatchTrigger.SwitchOutFailed, FarWatchEndReason.SwitchFailed);
                ResolveAbort();
                return;
            }
            switchedOut = true;
            MarkHandoverOutForReleaseTrace();
            recorderWaitUpdates = 0;
            try
            {
                drone.DetachPatchedConicsSolver();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(DroneTag, "DetachPatchedConicsSolver threw " + ex.GetType().Name);
            }
            host.RequestWatchMapFocusForFarWatch();
        }

        private void UpdateHandoverOut()
        {
            if (!switchedOut)
                return;
            if (host.IsRecorderBackgroundedOrIdleForFarWatch())
            {
                Transition(FarWatchTrigger.SwitchedToDrone, FarWatchEndReason.None);
                LogShipRecording("hand-over out");
                ApplyTakeoverWarpCarry();
                return;
            }
            recorderWaitUpdates++;
            if (recorderWaitUpdates > RecorderBackgroundMaxUpdates)
            {
                ParsekLog.Warn(Tag, string.Format(ic,
                    "recorder not backgrounded {0} updates after the switch; ending the watch",
                    recorderWaitUpdates));
                RequestEnd(FarWatchEndReason.RecorderNotBackgrounded);
            }
        }

        private void UpdateHandoverBack()
        {
            if (endSpawnTarget != null)
            {
                UpdateEndSpawnSwitch();
                return;
            }
            if (ship == null)
            {
                // The liveness check routes a vanished ship before this; a ship reference lost
                // any other way must not leave the hand-back waiting forever.
                if (!TryFallBackToSpawnedVessel("ship-gone"))
                    HandleShipLost();
                return;
            }
            if (StepShipUnloadFirst())
                return;
            if (!ship.loaded)
            {
                shipLoadedFrames = 0;
                if (framesInState > ShipLoadMaxFrames)
                {
                    if (!handbackRetried)
                    {
                        handbackRetried = true;
                        framesInState = 0;
                        ParsekLog.Error(Tag, string.Format(ic,
                            "ship not loaded {0} frames into HandoverBack; retrying the placement at {1} m",
                            ShipLoadMaxFrames, CameraDrone.HandbackRetryOffsetMeters));
                        PlaceBesideShip(CameraDrone.HandbackRetryOffsetMeters);
                    }
                    else if (TryFallBackToSpawnedVessel("ship-never-loaded"))
                    {
                        return;
                    }
                    else
                    {
                        ParsekLog.Error(Tag, "ship never loaded on HandoverBack; the drone stays parked");
                        Transition(FarWatchTrigger.ShipNeverLoaded, FarWatchEndReason.ShipNeverLoaded);
                        DropPendingSwitchForAbort();
                    }
                }
                return;
            }
            shipLoadedFrames++;
            if (shipLoadedFrames < ShipLoadedSettleFrames)
                return;
            if (FarWatchTransitions.DecideBeforeHandbackSwitch(cameraLost) == FarWatchHandbackSwitchStep.Abort)
            {
                AbortHandbackSwitch("camera-lost", FarWatchEndReason.CameraLost);
                return;
            }
            if (!ForceSwitch(ship, "ship"))
            {
                FarWatchHandbackSwitchStep step = FarWatchTransitions.DecideAfterFailedHandbackSwitch(cameraLost, handbackSwitchRetried);
                if (step == FarWatchHandbackSwitchStep.Retry)
                {
                    handbackSwitchRetried = true;
                    shipLoadedFrames = 0;
                    ParsekLog.Warn(Tag, string.Format(ic,
                        "hand-back switch to the ship failed; retrying once after {0} settle frames shipPid={1}",
                        ShipLoadedSettleFrames, ship.persistentId));
                    return;
                }
                if (!cameraLost && TryFallBackToSpawnedVessel("switch-failed-after-retry"))
                    return;
                AbortHandbackSwitch(cameraLost ? "camera-lost" : "switch-failed-after-retry",
                    cameraLost ? FarWatchEndReason.CameraLost : FarWatchEndReason.SwitchFailed);
                return;
            }
            Transition(FarWatchTrigger.HandbackSwitched, endReason);
            RestoreShipCamera();
            teardownWaitTerrain = FarWatchReturnChecks.TeardownWaitsForTerrain(ship.Landed, ship.Splashed);
            terrainReadyTicks = 0;
            teardownTicks = 0;
            DestroyDrone("hand-back");
        }

        /// <summary>
        /// The hand-back cannot give the ship focus: the watch ends in Aborted, holds the drone
        /// packed and waits for the scene exit (7.6), never retrying the switch again.
        /// </summary>
        private void AbortHandbackSwitch(string why, FarWatchEndReason reason)
        {
            ParsekLog.Error(Tag, string.Format(ic,
                "hand-back switch abandoned reason={0} retried={1} cameraLost={2} shipPid={3}; the watch ends in Aborted",
                why, handbackSwitchRetried, cameraLost, ship != null ? ship.persistentId : 0u));
            Transition(FarWatchTrigger.HandbackSwitchFailed, reason);
            ResolveAbort();
        }

        private bool ForceSwitch(Vessel target, string role)
        {
            bool loaded = target != null && target.loaded;
            bool packed = target != null && target.packed;
            bool ok = false;
            if (!loaded)
            {
                ParsekLog.Error(Tag, "ForceSetActiveVessel refused: target=" + role + " not loaded");
            }
            else
            {
                CameraDroneIdentity.BeginSwitch();
                float mapZoom = MapCameraZoom.ReadDistance();
                try
                {
                    ok = FlightGlobals.ForceSetActiveVessel(target);
                }
                catch (Exception ex)
                {
                    ParsekLog.Error(Tag, "ForceSetActiveVessel threw " + ex.GetType().Name + ": " + ex.Message
                        + " at " + FarWatchTransitions.FirstStackFrame(ex.StackTrace));
                }
                finally
                {
                    CameraDroneIdentity.EndSwitch();
                }
                // Stock's PlanetariumCamera.onVesselSwitching focuses the new vessel with SetTarget.
                MapCameraZoom.PutBack(mapZoom, "vessel-switch-" + role);
            }
            ParsekLog.Info(Tag, string.Format(ic,
                "ForceSetActiveVessel target={0} loaded={1} packed={2} result={3}", role, loaded, packed, ok));
            return ok;
        }

        // ------------------------------------------------------------------ physics tick

        /// <summary>
        /// Every physics tick while the drone exists (section 6.3 / 6.4): renew the unpack hold,
        /// keep the drone at its hold point or on the ghost, and run the teardown's terrain wait.
        /// </summary>
        internal void Tick()
        {
            if (!IsRunning)
            {
                TickGroundHold();
                TickShipSettle();
                return;
            }
            winTicks++;
            CheckShipLiveness();
            OrbitPhysicsManager.HoldVesselUnpack(2);
            winHoldRenewals++;
            TrackShipLoadForReleaseTrace();
            TickPrelaunchGuard();
            if (terrainAlign.Tick())
            {
                terrainReadyTicks = 0;
                groundSettle.TilesTurned();
            }

            if (state == FarWatchState.Teardown)
            {
                TickTeardown();
            }
            else
            {
                CheckShipStructure();
            }
            if (state == FarWatchState.Following)
                CheckReturnAndRecheck();
            if (state == FarWatchState.Following && endSpawnPending)
                TickEndSpawnPending();
            if (state != FarWatchState.Teardown && drone != null && !destroyingDrone)
            {
                if (state == FarWatchState.Following && followGhost)
                    TickFollow();
                else if (surfaceHeld)
                    WriteHoldPoint();
            }
            RecentreOriginOnDrone();
            ApplyRailsWarpMode("tick");
            ApplyWarpCeiling();

            ParsekLog.VerboseRateLimited(DroneTag, "far-watch-tick",
                $"{FormatTickLine()}", TickSummaryIntervalSeconds);
        }

        private string FormatTickLine()
            => FarWatchTransitions.FormatTickSummary(
                    winTicks, winWrites, winSkips, winFloorClamps, winMaxDev, winHoldRenewals,
                    ghostDevMax, ghostDevSamples, ghostDevSkips)
                + FarWatchTransitions.FormatFollowJumpSuffix(followJumps, ghostDevJumpSkips)
                + FarWatchTransitions.FormatRecentreSuffix(winRecentres);

        /// <summary>
        /// 6.3 step 6: the packed drone has no Krakensbane, so every physics tick, after the
        /// mover, the floating origin is put back on it, as Krakensbane keeps an unpacked ship at
        /// the origin. Stock's own threshold (500 m) would otherwise move the world in 500 m steps
        /// several times a second at orbital speed.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RecentreOriginOnDrone()
        {
            if (drone == null || destroyingDrone)
                return;
            try
            {
                Vector3d pos = drone.transform.position;
                if (!FarWatchDecisions.ShouldRecentreOriginOnDrone(IsActiveVesselCore(drone),
                        state == FarWatchState.Teardown, pos.magnitude))
                    return;
                FloatingOrigin.SetOffset(pos);
                winRecentres++;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(DroneTag, "origin-recentre-failed",
                    "origin recentre on the drone failed: " + ex.GetType().Name, TickSummaryIntervalSeconds);
            }
        }

        /// <summary>
        /// One render-time sample of the drone's distance from the floating origin (6.3 step 6),
        /// at 1x only: under warp the drone moves further per tick by design.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SampleOriginDistance()
        {
            double d = ((Vector3d)drone.transform.position).magnitude;
            if (!FarWatchDecisions.ShouldSampleOriginDistance(TimeWarp.CurrentRate, d))
                return;
            originDistSamples++;
            if (d > originDistMax)
                originDistMax = d;
        }

        /// <summary>
        /// While the drone holds focus the ship is packed and nobody flies it, so its part count
        /// stays as it was at the hand-over out. A change means a dock, undock, coupling or part
        /// loss reached it: its kept run manifest is voided once (7.4).
        /// </summary>
        private void CheckShipStructure()
        {
            if (!switchedOut || shipStructureVoided || ship == null)
                return;
            host.NoteFreeInputsCheatForFarWatch();
            int now = ReadShipPartCount(ship);
            if (!FarWatchTransitions.ShipStructureChanged(shipPartsAtHandover, now))
                return;
            shipStructureVoided = true;
            host.VoidShipRunManifestForFarWatch(ship.persistentId, shipPartsAtHandover, now);
        }

        /// <summary>The ship's part count: live parts while loaded, the snapshot parts while not.</summary>
        private static int ReadShipPartCount(Vessel v)
        {
            if (v == null)
                return -1;
            if (v.loaded)
                return v.parts != null ? v.parts.Count : -1;
            return v.protoVessel != null && v.protoVessel.protoPartSnapshots != null
                ? v.protoVessel.protoPartSnapshots.Count
                : -1;
        }

        private void TickTeardown()
        {
            teardownTicks++;
            if (teardownTicks == 1)
                ResetTeardownHitTrace();
            // The vessel that took focus: the ship, or the end spawn's vessel (item 17).
            Vessel tv = endSpawnSwitched ? endSpawnTarget : ship;
            if (teardownWaitTerrain && tv != null && tv.mainBody != null)
            {
                RaycastHit hit;
                bool hitTerrain = RaycastGroundUnder(tv, endSpawnSwitched ? double.NaN : shipRestHeight, out hit);
                RecordTeardownHit(hitTerrain, hit);
                terrainReadyTicks = CountReadyTicks(terrainReadyTicks, hitTerrain, tv,
                    endSpawnSwitched ? double.NaN : shipRestHeight);
                FarWatchTerrainStep step = FarWatchHandbackGround.DecideTerrainWait(terrainReadyTicks,
                    HoldTicksAfterTerrain, teardownTicks, TerrainWaitMaxTicks);
                if (step == FarWatchTerrainStep.Wait)
                    return;
                if (step == FarWatchTerrainStep.KeepOnRails)
                    BeginGroundHold(tv, endSpawnSwitched);
            }
            else if (teardownTicks < HoldTicksAfterTerrain)
            {
                return;
            }
            FinishTeardown();
        }

        private void FinishTeardown()
        {
            CapturePostTeardown();
            RemoveInputLock();
            RestartAutosave();
            Transition(FarWatchTrigger.TeardownComplete, endReason);
            LogShipRecording(endSpawnSwitched ? "end-spawn-switch" : "hand-back");
            CameraDrone.LogDronesLeft(FarWatchReturnChecks.DroneCheckTeardown, CameraDroneIdentity.DronePid);
            CameraDroneIdentity.Clear("teardown");
            FarWatchAwardScope.Clear();
            ParsekLog.Info(DroneTag, string.Format(ic, "hold released after {0} ticks (terrainWait={1})",
                teardownTicks, teardownWaitTerrain));
            LogHoldReleaseGround();
            // The ship's own hand-back only: the end spawn's vessel is stock's spawn, left to stock.
            // A ship whose ground never answered is placed and watched when the ground hold ends.
            bool held = !ReferenceEquals(groundHoldVessel, null);
            if (!endSpawnSwitched && !held)
                PlaceShipForRelease(ship, shipRestHeight);
            EndPrelaunchGuard(!endSpawnSwitched, "hold-released");
            // After the end spawn's switch the ship stays on rails, far away: no settle to watch.
            if (!endSpawnSwitched && !held)
                ArmShipSettle(ship);
            ClearRefs();
        }

        /// <summary>
        /// The landed ship's surface spot at the hand-over out, read back by the settle check
        /// once the ship unpacks after the hand-back (7.2 step 6).
        /// </summary>
        private void CaptureShipSpot()
        {
            shipSpotCaptured = false;
            shipSpotBody = null;
            shipRestHeight = double.NaN;
            if (ship == null || ship.mainBody == null)
                return;
            if (!FarWatchReturnChecks.ShouldCheckSettle(ship.Landed, ship.Splashed))
            {
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "ship spot not captured: no settle check for this ship shipPid={0} landed={1} splashed={2} sit={3}",
                    ship.persistentId, ship.Landed, ship.Splashed, ship.situation));
                return;
            }
            shipSpotBody = ship.mainBody;
            shipSpotLat = ship.latitude;
            shipSpotLon = ship.longitude;
            shipSpotAlt = ship.altitude;
            shipSpotCaptured = true;
            CaptureShipRestHeight();
            ParsekLog.Verbose(Tag, string.Format(ic,
                "ship spot captured shipPid={0} body={1} lat={2} lon={3} alt={4}",
                ship.persistentId, shipSpotBody.bodyName, shipSpotLat.ToString("F6", ic),
                shipSpotLon.ToString("F6", ic), shipSpotAlt.ToString("F2", ic)));
        }

        /// <summary>The hand-back reached Idle with the ship active: watch it settle (landed ships only).</summary>
        private void ArmShipSettle(Vessel s)
        {
            if (!shipSpotCaptured || s == null)
                return;
            settleShip = s;
            settleShipPid = s.persistentId;
            settleWatch.Arm();
            unpackTrace.Reset();
            ParsekLog.Verbose(Tag, string.Format(ic,
                "ship settle check armed shipPid={0} packed={1}", settleShipPid, s.packed));
        }

        /// <summary>One physics tick of the settle check while Idle; logs the verdict once.</summary>
        private void TickShipSettle()
        {
            if (!settleWatch.Armed)
                return;
            Vessel s = settleShip;
            bool alive = IsVesselAliveCore(s);
            bool packed = alive && s.packed;
            double drift = double.NaN;
            double speed = double.NaN;
            if (alive && !packed && s.mainBody == shipSpotBody && shipSpotBody != null)
            {
                drift = FarWatchReturnChecks.SurfaceDriftMeters(shipSpotLat, shipSpotLon, shipSpotAlt,
                    s.latitude, s.longitude, s.altitude, shipSpotBody.Radius);
                speed = s.srfSpeed;
            }
            SampleUnpackTrace(s, alive, packed);
            FarWatchShipSettle? verdict = settleWatch.Step(alive, packed, drift, speed);
            if (verdict == null)
                return;
            LogUnpackTrace();
            string line = FarWatchReturnChecks.FormatSettleLine(verdict.Value, settleShipPid,
                alive ? s.situation.ToString() : null, drift, speed, settleWatch.MaxSrfSpeed,
                settleWatch.Ticks, settleWatch.TicksAfterUnpack);
            if (verdict.Value == FarWatchShipSettle.Settled)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.Warn(Tag, line);
            settleShip = null;
            shipSpotCaptured = false;
            shipSpotBody = null;
        }

        /// <summary>
        /// The ship's recording at a hand-over (7.4, ruled "an ordinary vessel switch"): the id
        /// and where the tree holds it, so a lane can read that the hand-back resumes the same
        /// recording. Report-only.
        /// </summary>
        private void LogShipRecording(string moment)
        {
            if (ship == null)
                return;
            string tracked;
            string recId = host.DescribeShipRecordingForFarWatch(ship.persistentId, out tracked);
            ParsekLog.Info(Tag, FarWatchTransitions.FormatShipRecordingLine(moment, recId, tracked, ship.persistentId));
        }

        /// <summary>
        /// One LateUpdate sample of the drone against the ghost the engine drew this frame
        /// (16.2 <c>ghostDevM</c>): after the engine and the late re-apply placed the ghosts, so
        /// both positions are in this frame's world.
        /// </summary>
        internal void SampleGhostDeviation()
        {
            if (state != FarWatchState.Following || !followGhost || drone == null)
                return;
            SampleOriginDistance();
            Vector3d ghostWorld;
            bool rendered;
            bool resolved = host.TryGetWatchedGhostAnchorForFarWatch(out ghostWorld, out rendered);
            bool watchingFollowed = host.IsWatchingGhost && host.WatchedRecordingIndex == ghostIndex;
            // On the predicted tail every frame counts: a ghost not drawn there (mesh hidden or
            // its visuals unloaded) is counted, not skipped.
            if (droneFollowWritten && watchingFollowed && pendingWatchEntryIndex < 0
                && pastEndHeldRecordingId == null && seamCoastRecordingId == null && !(resolved && rendered))
                NotePredictedTailSample(false, 0.0);
            if (!FarWatchTransitions.ShouldSampleGhostDeviation(state, followGhost, droneFollowWritten,
                    pendingWatchEntryIndex >= 0, watchingFollowed, resolved && rendered,
                    pastEndHeldRecordingId != null || seamCoastRecordingId != null))
            {
                ghostDevSkips++;
                return;
            }
            double dev = (drone.GetWorldPos3D() - ghostWorld).magnitude;
            if (double.IsNaN(dev) || double.IsInfinity(dev))
            {
                ghostDevSkips++;
                return;
            }
            // The watch moved to another copy of the loop (a W press, the watched copy gone) and
            // the follow has not re-keyed yet: the drone still stands at the old copy this frame.
            if (FarWatchGapDecisions.FollowCycleChanged(followedCycle, FarWatchGapDecisions.EffectiveFollowCycle(
                    host.WatchedOverlapCycleIndexForFarWatch, host.SlotLoopCycleForFarWatch(ghostIndex))))
            {
                ghostDevJumpSkips++;
                if (dev > ghostDevJumpWindowMax)
                    ghostDevJumpWindowMax = dev;
                return;
            }
            if (FarWatchDecisions.InFollowJumpSampleWindow(ReadFrameCountCore(), ghostDevSkipUntilFrame))
            {
                ghostDevJumpSkips++;
                if (dev > ghostDevJumpWindowMax)
                    ghostDevJumpWindowMax = dev;
                return;
            }
            if (postJumpSamplePending)
            {
                // The first sample after the window: what the bound reads from here on. A real
                // follow error after the jump shows here and in every later sample.
                postJumpSamplePending = false;
                ParsekLog.Info(Tag, FarWatchTransitions.FormatPostJumpSampleLine(
                    lastFollowJumpKind, dev, ghostDevJumpWindowMax, ghostDevJumpSkips, ghostIndex));
            }
            ghostDevSamples++;
            if (dev > ghostDevMax)
                ghostDevMax = dev;
            NotePredictedTailSample(true, dev);
            if (TimeWarp.CurrentRate > WarpThresholds.GhostHide)
            {
                highWarpDevSamples++;
                if (dev > highWarpDevMax)
                    highWarpDevMax = dev;
            }
        }

        private string followVelocitySourceKey;

        /// <summary>One line per change of the follow velocity's source (the arc fit or the chord).</summary>
        private void NoteFollowVelocitySource(bool fitted, double dt, int index)
        {
            string key = fitted ? "arc" : "chord";
            if (key == followVelocitySourceKey)
                return;
            followVelocitySourceKey = key;
            ParsekLog.InfoRateLimited(Tag, "follow-velocity-source-" + key, string.Format(ic,
                "follow velocity source={0} tickGameS={1} warp={2}x rec=#{3}",
                key, dt.ToString("0.###", ic), TimeWarp.CurrentRate.ToString("0.##", ic), index), 5.0);
        }

        private void TickFollow()
        {
            shipSampledBefore = shipSampled;
            shipSampled = false;
            var committed = PlaybackRows.All;
            // A direct far start enters watch mode after this tick's write (UpdateFollowingEntry).
            if (pendingWatchEntryIndex < 0 && !RekeyToWatchedRecording(committed))
                return;
            int index = ResolveGhostIndex(committed);
            if (index < 0)
            {
                ParsekLog.Warn(Tag, "watched ghost recording is gone; ending the watch");
                HoldRewatchDroneWithoutTarget("ghost-recording-gone");
                RequestEnd(FarWatchEndReason.GhostGone);
                return;
            }
            Recording rec = committed[index];
            double ut = Planetarium.GetUniversalTime();
            // The watch camera's own clock (mission loop-unit span clock first): a per-recording
            // loop read alone puts a mission-unit member at the raw game UT, past its end, and
            // the drone lands on the recording's orbit tail far from the ghost on screen.
            double playbackUT = host.ResolveGhostPlaybackUTForFarWatch(index, rec, ut);
            // Mission Rewatch countdown: before the root's start the drone stands at the root's
            // first point, where its ghost is drawn (owner ruling 2026-12-01).
            playbackUT = ClampRewatchPlaybackUT(index, playbackUT, rec);

            // Items 30 / 31: an older loop copy is followed where it is drawn, a hold writes
            // nothing, and a move to another copy restarts the velocity sample.
            Vector3d world;
            bool ghostDrawn;
            Quaternion ghostRotation;
            long followCycle;
            if (!TryResolveFollowTarget(index, rec, playbackUT, out world, out ghostDrawn, out ghostRotation, out followCycle))
            {
                winSkips++;
                return;
            }
            // Any body (step 4, 6.3 step 2): the drone follows the ghost in the body its
            // recording is played back in, across an SOI boundary and from a ship at another
            // body (the first write hops the drone there); getMainBody only when the recording
            // names no body this game has.
            CelestialBody mainBody = FlightGlobals.getMainBody(world);
            IPlaybackTrajectory trajectory = host.PlaybackTrajectoryForFarWatch(index, rec);
            string recordingBody = ResolveRecordingBodyName(trajectory, playbackUT);
            CelestialBody recordingCelestial = string.IsNullOrEmpty(recordingBody)
                ? null : FlightGlobals.GetBodyByName(recordingBody);
            FarWatchFollowBodySource bodySource = FarWatchDecisions.ChooseFollowBodySource(
                recordingBody, recordingCelestial != null, mainBody != null);
            CelestialBody body = bodySource == FarWatchFollowBodySource.Recording ? recordingCelestial
                : bodySource == FarWatchFollowBodySource.MainBody ? mainBody : null;
            if (body == null)
            {
                winSkips++;
                HoldUnwrittenFollow("no-body", index);
                return;
            }
            LogRecordingBodyMatch(index, body.bodyName, recordingBody,
                mainBody != null ? mainBody.bodyName : null, bodySource);

            Vector3d r = world - body.position;
            bool rotating = FlightGlobals.RefFrameIsRotating;
            CelestialBody frameBody = FlightGlobals.currentMainBody ?? body;
            string frame = rotating ? frameBody.bodyName : null;
            if (FarWatchDecisions.ShouldSeedFollowSample(followSampled))
            {
                // The watch's first follow tick has no previous sample, so its velocity would be
                // only the body's rotation: keep the sample and write from the next tick, which
                // has a real finite difference. The drone coasts that tick beside the ship, or keeps
                // its hold point: on its arc it would fall the tick, kilometres at a high warp.
                followSampled = true;
                prevFrame = frame;
                prevR = r;
                prevUT = ut;
                prevBody = body;
                SampleGroundSpeeds(body, world, 0.0);
                followVelocityFromDifference = false;
                followTargetJumpedLastTick = false;
                winSkips++;
                string droneBody = drone.orbit != null && drone.orbit.referenceBody != null
                    ? drone.orbit.referenceBody.bodyName : null;
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "follow seeded body={0} droneBody={1} hop={2} rec=#{3}; the first write follows next tick",
                    body.bodyName, droneBody ?? "(none)",
                    FarWatchDecisions.IsCrossBodyWrite(droneBody, body.bodyName), index));
                if (surfaceHeld)
                    WriteHoldPoint();
                return;
            }
            // vSrf reads the follow body's own rotation; the finite difference is corrected by
            // the rotation of the frame itself, which turns with stock's dominant body (the
            // drone's), not the follow body, on the first write of a watch at another body.
            Vector3d rfrm = body.getRFrmVel(world);
            Vector3d frameRfrm = FarWatchDecisions.FrameRotationVelocity(rotating, frameBody.angularVelocity, r);
            lastVDiff = FarWatchDecisions.LastVelocityInFrame(lastVDiff, lastVObt, frameRfrm, frame != prevFrame);
            prevFrame = frame;
            Vector3d vObt;
            bool soiHop = prevBody != null && prevBody != body;
            bool canDifference = prevBody == body && !double.IsNaN(prevUT) && ut > prevUT;
            double targetJumpM = 0.0;
            bool targetJump = false;
            if (canDifference && followVelocityFromDifference && !followJumpPending)
            {
                // The target moved farther than the last velocity and an acceleration bound
                // allow: a teleport of the playback position (a section seam, a loop shift). The
                // last velocity is carried so the drone does not take the teleport as speed.
                targetJumpM = FarWatchDecisions.FollowTargetJumpMeters(r, prevR, lastVDiff, ut - prevUT);
                targetJump = FarWatchDecisions.IsFollowTargetJump(targetJumpM, ut - prevUT);
            }
            bool keepVelocity = FarWatchDecisions.KeepsVelocityOverJump(targetJump, followTargetJumpedLastTick);
            followTargetJumpedLastTick = targetJump;
            if (soiHop)
            {
                // The ghost hopped SOI this tick: its two positions are relative to different
                // bodies, so the last inertial velocity is carried across the way stock carries a
                // vessel's at an SOI change (Orbit.cs:533), and the finite difference resumes on
                // the next tick at the new body.
                vObt = FarWatchDecisions.CarryObtVelocityAcrossBodies(lastVObt,
                    prevBody.GetFrameVelAtUT(ut), body.GetFrameVelAtUT(ut));
                ParsekLog.Info(Tag, string.Format(ic,
                    "ghost crossed into another SOI from={0} to={1} rec=#{2} recordingBody={3} shipBody={4}",
                    prevBody.bodyName, body.bodyName, index, recordingBody ?? "none",
                    ship != null && ship.mainBody != null ? ship.mainBody.bodyName : "(none)"));
            }
            else
            {
                Vector3d vDiff = lastVDiff;
                bool fitted = false;
                Vector3d vFit = Vector3d.zero;
                if (canDifference && !keepVelocity)
                {
                    // The two-body arc through the last two samples (6.3 step 1): exact for a
                    // coasting ghost at any warp rate, where the chord lags half a tick.
                    double fitMiss;
                    fitted = FarWatchConicMath.TryFitFollowVelocity(prevR, r, ut - prevUT, body.gravParameter,
                        rotating, frameBody.angularVelocity, out vFit, out fitMiss);
                    if (!fitted)
                        vDiff = (r - prevR) / (ut - prevUT);
                    followVelocityFromDifference = true;
                    NoteFollowVelocitySource(fitted, ut - prevUT, index);
                }
                else if (!keepVelocity)
                {
                    followVelocityFromDifference = false;
                }
                vObt = fitted ? vFit : vDiff + frameRfrm;
            }
            if (soiHop)
                followVelocityFromDifference = false;
            lastVDiff = vObt - frameRfrm;
            lastVObt = vObt;
            SampleGroundSpeeds(body, world, keepVelocity ? double.NaN : canDifference ? ut - prevUT : 0.0);
            prevR = r;
            prevUT = ut;
            prevBody = body;
            Vector3d vSrf = vObt - rfrm;
            UpdateGhostWarpState(body, world, r, vObt, vSrf, ut);
            ghostShipName = rec.VesselName;
            ghostEnvironment = WatchedShipReadings.EnvironmentAt(trajectory != null ? trajectory.TrackSections : null, playbackUT);

            // Hand back for distance (8.4): the ghost came within 30 km of the ship on its body.
            // A ghost at another body never hands back for distance (its near watch needs the body).
            // One that only passes the ship stays with the far watch, and a hold at a loop's end has nothing to hand over.
            if (ship != null && pendingWatchEntryIndex < 0 && lastFollowSource != FarWatchFollowSource.HoldLast)
            {
                double distToShip = (world - ship.GetWorldPos3D()).magnitude;
                bool onShipBody = ship.mainBody == body;
                if (!FarWatchDecisions.ShouldHandBackForDistance(state, onShipBody, distToShip))
                {
                    passGoesOn = false;
                    shipPassGoesOn = false;
                }
                else if (!ShipOnlyPassesStandingGhost(body, world, r, vSrf, canDifference, ut, distToShip, index)
                    && !GhostOnlyPassesShip(body, r, vObt, canDifference, ut, distToShip, index))
                {
                    ParsekLog.Info(Tag, string.Format(ic,
                        "ghost came near the ship distToShipKm={0} rec=#{1}; handing back to the near watch",
                        (distToShip / 1000.0).ToString("F1", ic), index));
                    resumeNearWatchRecordingId = ghostRecordingId;
                    RequestEnd(FarWatchEndReason.GhostNearShip);
                    return;
                }
            }

            ApplyFloor(body, ref world, ref vObt, vSrf, r);

            // The write makes the same change, so the check judges the state that is written.
            Vector3d heldVObt = vObt;
            CameraDrone.MakeHoldable(world - body.position, ref heldVObt, body.gravParameter);
            CameraDroneStateCheck check = CameraDrone.ValidateState(world - body.position, heldVObt, body.Radius, body.gravParameter);
            if (check != CameraDroneStateCheck.Valid)
            {
                invalidStreak++;
                winSkips++;
                ParsekLog.WarnRateLimited(DroneTag, "far-watch-invalid-state",
                    string.Format(ic, "invalid drone state check={0} streak={1} rec=#{2}", check, invalidStreak, index), 5.0);
                HoldUnwrittenFollow("invalid-state", index);
                if (invalidStreak >= InvalidStatesToEnd)
                    RequestEnd(FarWatchEndReason.InvalidState);
                return;
            }
            invalidStreak = 0;
            double dev = (drone.GetWorldPos3D() - world).magnitude;
            // The first write of a watch (and after a re-key) moves the drone from beside the
            // ship to the ghost by design: logged once, kept out of maxDevM, which is the follow
            // error from then on.
            bool jump = followJumpPending;
            // An SOI hop or a same-body teleport of the target is a jump of the TARGET, not a
            // follow error: kept out of maxDevM like the first write, logged with its size.
            bool targetMoved = !jump && (soiHop || targetJump);
            if (!jump && !targetMoved && dev > winMaxDev) winMaxDev = dev;
            Quaternion? attitude = ChooseDroneAttitude(ghostDrawn, ghostRotation, index, followCycle);
            // The camera's frame is the drone's (7.7): the jump to the ghost turns it, so the
            // takeover's view is read before the write and written again in the new frame.
            Vector3 heldView;
            bool holdView = TryReadViewBeforeDroneJump(jump, out heldView);
            if (CameraDrone.WriteState(drone, body, world, vObt, recordingBody, attitude))
            {
                winWrites++;
                ReleaseHoldOnFollowWrite(index);
                NoteDrawnPointWritten(lastFollowSource == FarWatchFollowSource.DrawnCopy, body, world);
                if (jump)
                {
                    followJumpPending = false;
                    ParsekLog.Info(DroneTag, string.Format(ic,
                        "drone first follow write at the ghost jumpM={0} body={1} rec=#{2}",
                        dev.ToString("F1", ic), body.bodyName, index));
                    ReplaceViewAfterDroneJump(holdView, heldView, dev);
                    if (loopCopyRekeyWritePending)
                        OpenRekeySampleWindow(index);
                }
                loopCopyRekeyWritePending = false;
                if (targetMoved)
                    NoteFollowTargetJump(soiHop ? "SoiHop" : "SameBody", dev, soiHop ? double.NaN : targetJumpM,
                        body.bodyName, index, world);
                droneFollowWritten = true;
                if (attitude.HasValue)
                    LogAttitudeAgreement(attitude.Value, index);
                if (pendingWatchEntryIndex >= 0)
                    pendingWatchEntryReady = true;
            }
        }

        // The watched ghost is within the hand-back distance and only passes the ship (one line per pass).
        private bool passGoesOn;
        // The same, with the ghost standing on the ground and the ship passing over it (one line per pass).
        private bool shipPassGoesOn;

        /// <summary>
        /// <see cref="FarWatchPass.ShipPassesStandingGhost"/> for this tick's ghost: it stands on the ground while
        /// the player's ship only passes over it, and the ground round it is drawn only with the drone there
        /// (<see cref="FarWatchGroundView"/>). A tick with no measured velocity keeps the last answer.
        /// </summary>
        private bool ShipOnlyPassesStandingGhost(CelestialBody body, Vector3d world, Vector3d r, Vector3d vSrf,
            bool velocityMeasured, double ut, double distToShip, int index)
        {
            if (!velocityMeasured)
                return shipPassGoesOn;
            double height = ReadHeightOverGround(body, world);
            double closest = double.NaN;
            bool passes = FarWatchGroundView.Stands(height, vSrf.magnitude) && ship.orbit != null
                && !ship.LandedOrSplashed && ship.situation != Vessel.Situations.PRELAUNCH
                && FarWatchPass.ShipPassesStandingGhost(r, ship.GetWorldPos3D() - body.position,
                    ship.orbit.getOrbitalVelocityAtUT(ut).xzy, body.angularVelocity, body.gravParameter,
                    body.Radius + (body.atmosphere ? body.atmosphereDepth : 0.0), out closest, out _);
            if (passes && !shipPassGoesOn)
                ParsekLog.Info(Tag, string.Format(ic,
                    "the ship only passes the ghost on the ground distToShipKm={0} heightM={1} closestKm={2} rec=#{3}; the far watch goes on",
                    (distToShip / 1000.0).ToString("F1", ic), height.ToString("F0", ic),
                    (closest / 1000.0).ToString("F1", ic), index));
            shipPassGoesOn = passes;
            return passes;
        }

        /// <summary>The height of a point over the ground or sea of <paramref name="body"/>; NaN for a body with no ground.</summary>
        private static double ReadHeightOverGround(CelestialBody body, Vector3d world)
        {
            if (body == null || body.pqsController == null)
                return double.NaN;
            body.GetLatLonAlt(world, out double lat, out double lon, out double alt);
            return FarWatchGroundView.HeightOverGround(alt, SafeTerrain(body, lat, lon), body.ocean);
        }

        /// <summary>
        /// <see cref="FarWatchPass.Passes"/> for this tick's ghost. A tick with no measured velocity (the first
        /// after a change of recording) keeps the last answer.
        /// </summary>
        private bool GhostOnlyPassesShip(CelestialBody body, Vector3d r, Vector3d vObt, bool velocityMeasured, double ut,
            double distToShip, int index)
        {
            if (!velocityMeasured)
                return passGoesOn;
            bool onGround = ship.LandedOrSplashed || ship.situation == Vessel.Situations.PRELAUNCH;
            Vector3d shipVel = Vector3d.zero;
            if (!onGround)
            {
                if (ship.orbit == null)
                    return false;
                shipVel = ship.orbit.getOrbitalVelocityAtUT(ut).xzy;
            }
            double closest, awaySeconds;
            bool passes = FarWatchPass.Passes(r, vObt, ship.GetWorldPos3D() - body.position, shipVel, onGround,
                body.angularVelocity, body.gravParameter, body.Radius + (body.atmosphere ? body.atmosphereDepth : 0.0),
                out closest, out awaySeconds);
            if (passes && !passGoesOn)
                ParsekLog.Info(Tag, string.Format(ic,
                    "ghost only passes the ship distToShipKm={0} closestKm={1} awayInS={2} rec=#{3}; the far watch goes on",
                    (distToShip / 1000.0).ToString("F1", ic), (closest / 1000.0).ToString("F1", ic),
                    awaySeconds.ToString("F0", ic), index));
            passGoesOn = passes;
            return passes;
        }

        /// <summary>
        /// The first write after a re-key to another loop copy: the drone-to-ghost sample of this
        /// frame still reads the drone at the old copy, so the short sample window opens (no
        /// follow jump is counted: the target did not jump, the follow moved).
        /// </summary>
        private void OpenRekeySampleWindow(int index)
        {
            lastFollowJumpKind = FarWatchDecisions.LoopCopyRekeyJumpKind;
            ghostDevJumpWindowMax = 0.0;
            postJumpSamplePending = true;
            ghostDevSkipUntilFrame = ReadFrameCountCore() + FarWatchDecisions.FollowJumpSampleSkipFrames;
            ParsekLog.Info(DroneTag, string.Format(ic,
                "drone written at the re-keyed loop copy rec=#{0}; ghost deviation samples skip {1} frame(s)",
                index, FarWatchDecisions.FollowJumpSampleSkipFrames));
        }

        /// <summary>
        /// A written jump of the follow target (an SOI hop or a same-body teleport): logged with
        /// the drone's move, the target's own jump and where the drawn ghost stood against the new
        /// target when the tick ran, and opens the short sample window after it.
        /// </summary>
        private void NoteFollowTargetJump(string kind, double droneMoveM, double targetJumpM,
            string bodyName, int index, Vector3d target)
        {
            followJumps++;
            lastFollowJumpKind = kind;
            ghostDevJumpWindowMax = 0.0;
            postJumpSamplePending = true;
            ghostDevSkipUntilFrame = ReadFrameCountCore() + FarWatchDecisions.FollowJumpSampleSkipFrames;
            Vector3d drawn;
            bool rendered;
            double drawnToTargetM = host.TryGetWatchedGhostAnchorForFarWatch(out drawn, out rendered) && rendered
                ? (drawn - target).magnitude : double.NaN;
            ParsekLog.Info(DroneTag, FarWatchTransitions.FormatFollowTargetJumpLine(
                kind, droneMoveM, targetJumpM, drawnToTargetM, bodyName, index, followJumps,
                FarWatchDecisions.FollowJumpSampleSkipFrames));
        }

        /// <summary>The watched recording's own body at <paramref name="playbackUT"/> (6.3 step 2), or null.</summary>
        private static string ResolveRecordingBodyName(IPlaybackTrajectory drawn, double playbackUT)
        {
            InterpolationResult interp;
            if (drawn != null && GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(drawn, playbackUT, out interp)
                && !string.IsNullOrEmpty(interp.bodyName))
                return interp.bodyName;
            return null;
        }

        /// <summary>
        /// The follow body, the recording's own body and <c>getMainBody</c> at the ghost (6.3
        /// step 2), logged once per change of the set: a loop-shifted ghost can lie inside
        /// another body's SOI sphere (<c>mainBody</c> differs), and a recording with no body
        /// this game has falls back to <c>getMainBody</c> (<c>source=MainBody</c>, match False).
        /// </summary>
        private void LogRecordingBodyMatch(int index, string body, string recordingBody, string mainBody,
            FarWatchFollowBodySource source)
        {
            string key = FarWatchDecisions.FollowBodyKey(body, recordingBody, mainBody, source);
            if (key == lastBodyMatchKey)
                return;
            lastBodyMatchKey = key;
            ParsekLog.Info(Tag, string.Format(ic,
                "follow body={0} recordingBody={1} match={2} rec=#{3} mainBody={4} source={5}",
                body ?? "(none)", recordingBody ?? "none",
                recordingBody == null ? "n/a" : (recordingBody == body ? "True" : "False"), index,
                mainBody ?? "(none)", source));
        }

        /// <summary>
        /// Keeps a follow watch on watch mode's target: a chain segment transfer or a ghost switch
        /// moves the watch to another recording and the drone follows it; a watch that ended
        /// without reaching the far-watch teardown ends the far watch. False when the tick stops.
        /// </summary>
        private bool RekeyToWatchedRecording(IReadOnlyList<Recording> committed)
        {
            bool watching = host.IsWatchingGhost;
            int watchedIndex = watching ? host.WatchedRecordingIndex : -1;
            string watchedId = watchedIndex >= 0 && watchedIndex < committed.Count && committed[watchedIndex] != null
                ? committed[watchedIndex].RecordingId : null;
            FarWatchFollowRekey decision = FarWatchTransitions.DecideFollowRekey(
                watching, watchedIndex, watchedId, ghostIndex, ghostRecordingId);
            switch (decision)
            {
                case FarWatchFollowRekey.Keep:
                    return true;
                case FarWatchFollowRekey.Rekey:
                    ParsekLog.Info(Tag, string.Format(ic,
                        "follow re-keyed to the watched recording from=#{0} id={1} to=#{2} id={3}",
                        ghostIndex, ghostRecordingId ?? "(null)", watchedIndex, watchedId ?? "(null)"));
                    ghostIndex = watchedIndex;
                    ghostRecordingId = watchedId;
                    followJumpPending = true;
                    // The drone still stands at the old ghost until the next write: no
                    // deviation sample until it has been written to the new one.
                    droneFollowWritten = false;
                    prevBody = null;
                    prevUT = double.NaN;
                    invalidStreak = 0;
                    return true;
                default:
                    // A rewatch's end countdown keeps the far watch in place for seconds after its
                    // target is gone and this branch then repeats every frame: one line per target.
                    // Once the rewatch's leave has started, or while its next-ship hand-over holds
                    // the drone after a crash, the loss is designed: Info.
                    string lostKey = "follow-lost-target-" + (ghostRecordingId ?? "null");
                    string lostLine = string.Format(ic,
                        "follow watch lost its watch-mode target rec=#{0} id={1}; ending the watch",
                        ghostIndex, ghostRecordingId ?? "(null)");
                    if (FarWatchTransitions.IsLostTargetPartOfRewatchLeave(rewatch, RewatchSession.State,
                            RewatchSession.NextShipPhase != RewatchNextShipPhase.None))
                        ParsekLog.InfoRateLimited(Tag, lostKey, lostLine + " (rewatch leave under way)");
                    else
                        ParsekLog.WarnRateLimited(Tag, lostKey, lostLine);
                    HoldRewatchDroneWithoutTarget("watch-target-lost");
                    RequestEnd(FarWatchEndReason.WatchExit);
                    return false;
            }
        }

        private int ResolveGhostIndex(IReadOnlyList<Recording> committed)
        {
            if (ghostIndex >= 0 && ghostIndex < committed.Count
                && committed[ghostIndex] != null && committed[ghostIndex].RecordingId == ghostRecordingId)
                return ghostIndex;
            for (int i = 0; i < committed.Count; i++)
            {
                if (committed[i] != null && committed[i].RecordingId == ghostRecordingId)
                {
                    ghostIndex = i;
                    return i;
                }
            }
            return -1;
        }

        private void ApplyFloor(CelestialBody body, ref Vector3d world, ref Vector3d vObt, Vector3d vSrf, Vector3d r)
        {
            body.GetLatLonAlt(world, out double lat, out double lon, out double alt);
            double terrain = SafeTerrain(body, lat, lon);
            bool ocean = body.ocean && terrain < 0.0;
            Vector3d up = r.normalized;
            double vUp = Vector3d.Dot(vSrf, up);
            double g = body.gravParameter / Math.Max(1.0, r.sqrMagnitude);
            double floor = CameraDrone.TerrainFloorMeters(vUp, TimeWarp.CurrentRate * Time.fixedDeltaTime, g);
            bool clamped;
            double written = CameraDrone.ClampAltitudeToFloor(alt, terrain, ocean, floor, out clamped);
            if (!clamped)
                return;
            winFloorClamps++;
            world = body.GetWorldSurfacePosition(lat, lon, written);
            if (vUp < 0.0)
                vObt -= up * vUp;
        }

        private static double SafeTerrain(CelestialBody body, double lat, double lon)
        {
            if (body == null || body.pqsController == null) return 0.0;
            try { return body.TerrainAltitude(lat, lon, true); }
            catch (Exception) { return 0.0; }
        }

        private void SetHoldPoint(CelestialBody body, Vector3d world)
        {
            surfaceHeld = true;
            holdBody = body;
            body.GetLatLonAlt(world, out holdLat, out holdLon, out holdAlt);
        }

        private void WriteHoldPoint()
        {
            if (holdBody == null) return;
            Vector3d pos = holdBody.GetWorldSurfacePosition(holdLat, holdLon, holdAlt);
            if (CameraDrone.WriteState(drone, holdBody, pos, holdBody.getRFrmVel(pos)))
                winWrites++;
        }

        /// <summary>Puts the drone <paramref name="offsetMeters"/> beside the ship (7.2 step 1).</summary>
        private void PlaceBesideShip(double offsetMeters)
        {
            if (drone == null || ship == null || ship.mainBody == null)
                return;
            CelestialBody body = ship.mainBody;
            double ut = Planetarium.GetUniversalTime();
            bool landed = ship.LandedOrSplashed;
            Vector3d shipPos = landed
                ? body.GetWorldSurfacePosition(ship.latitude, ship.longitude, ship.altitude)
                : ship.orbit.getPositionAtUT(ut);
            Vector3d shipVel = landed ? body.getRFrmVel(shipPos) : ship.orbit.getOrbitalVelocityAtUT(ut).xzy;
            Vector3d pos;
            bool held;
            if (!CameraDrone.TryComputeBesideShip(shipPos, body.position, shipVel, landed, offsetMeters, out pos, out held))
            {
                ParsekLog.Error(DroneTag, "hand-back placement degenerate; drone left where it is");
                return;
            }
            if (drone.mainBody != body)
                ParsekLog.Info(DroneTag, string.Format(ic, "hand-back crosses bodies {0} -> {1}",
                    drone.mainBody != null ? drone.mainBody.bodyName : "(none)", body.bodyName));
            if (held)
            {
                SetHoldPoint(body, pos);
                WriteHoldPoint();
            }
            else
            {
                surfaceHeld = false;
                holdBody = body;
                CameraDrone.WriteState(drone, body, pos, shipVel);
            }
            ParsekLog.Info(DroneTag, string.Format(ic,
                "drone placed for hand-back offset={0} surfaceHeld={1} body={2} shipLoaded={3}",
                offsetMeters.ToString("F0", ic), held, body.bodyName, ship.loaded));
        }

        // ------------------------------------------------------------------ end

        /// <summary>
        /// The one entry for every end of a far watch (design 7.5). From Spawning it aborts (the
        /// drone is not active); from HandoverOut / Following it starts the hand-back; a scene
        /// exit tears down with no switch. Later states ignore it.
        /// </summary>
        internal void RequestEnd(FarWatchEndReason reason)
        {
            // A scene exit also reaches an idle watch: a carry still waiting must not cross it.
            if (reason == FarWatchEndReason.SceneExit)
            {
                OnSceneExit();
                return;
            }
            if (!IsRunning)
            {
                ParsekLog.Verbose(Tag, "RequestEnd ignored (idle) reason=" + reason);
                return;
            }
            // Mission Rewatch (5.4): no ship to hand back to; every end leaves the rewatch.
            if (rewatch)
            {
                HandleRewatchEnd(reason);
                return;
            }
            // During the watched ghost's end-spawn countdown the far watch ends through the spawn's
            // hand-off (item 17), which decides between the ship and the spawned vessel; a switch
            // to another vessel keeps its own end (todo WATCH-END-COUNTDOWN).
            if (reason != FarWatchEndReason.SwitchRequested && state == FarWatchState.Following
                && host.TryCompleteEndSpawnCountdownFromFarWatch("far-" + reason))
            {
                ParsekLog.Info(Tag, "RequestEnd reason=" + reason
                    + " during the end-spawn countdown: the spawn's hand-off ends the far watch");
                return;
            }
            switch (state)
            {
                case FarWatchState.Spawning:
                    Transition(FarWatchTrigger.EndRequested, reason);
                    ResolveAbort();
                    break;
                case FarWatchState.HandoverOut:
                case FarWatchState.Following:
                    Transition(FarWatchTrigger.EndRequested, reason);
                    BeginHandoverBack();
                    break;
                default:
                    ParsekLog.Verbose(Tag, string.Format(ic,
                        "RequestEnd ignored in state={0} reason={1}", state, reason));
                    break;
            }
        }

        private void BeginHandoverBack()
        {
            // The hand-back runs at 1x; the far watch's rate goes back after the teardown (8.4 carry).
            CaptureHandbackWarp();
            CaptureHandbackCamera();
            TimeWarp.SetRate(0, true);
            // The rate-limited tick summary can miss a watch's last seconds, so its final counts print here.
            if (winTicks > 0)
                ParsekLog.Verbose(DroneTag, FormatTickLine() + FarWatchTransitions.TickSummaryAtWatchEnd);
            // Samples are taken only while Following, so the watch's deviation is complete here.
            if (followGhost)
                ParsekLog.Info(Tag, FarWatchTransitions.FormatGhostDeviationLine(
                    ghostDevMax, ghostDevSamples, ghostDevSkips, ghostRecordingId)
                    + FarWatchTransitions.FormatFollowJumpSuffix(followJumps, ghostDevJumpSkips));
            if (followGhost)
                ParsekLog.Info(Tag, FarWatchTransitions.FormatHighWarpDeviationLine(
                    highWarpDevMax, highWarpDevSamples, WarpThresholds.GhostHide, ghostRecordingId));
            if (followGhost)
                ParsekLog.Info(Tag, FarWatchTransitions.FormatOriginDistanceLine(
                    originDistMax, originDistSamples, ghostRecordingId));
            LogPastEndHoldSummary("watch-end");
            pastEndHeldRecordingId = null;
            seamCoastRecordingId = null;
            if (OnPredictedTail)
                LogPredictedTailSummary("watch-end");
            ResetPredictedTailFollow();
            followGhost = false;
            shipLoadedFrames = 0;
            if (host.IsWatchingGhost)
                host.ExitWatchMode(skipCameraRestore: true);
            // Item 17: the end spawn's vessel is beside the drone; focus goes straight to it.
            if (endSpawnTarget != null)
                return;
            ArmPrelaunchGuard();
            if (!BeginShipUnloadFirst())
                PlaceBesideShip(CameraDrone.HandbackOffsetMeters);
        }

        /// <summary>
        /// Scene exit (7.5): no switch; stop owning the drone and keep its ids for the next
        /// save / load strip. The hold and autosave go with the scene; the input lock is global
        /// and is removed here.
        /// </summary>
        /// <summary>
        /// The in-game test runner's between-run reset: end a far watch in this frame, with no
        /// hand-back wait. The drone is destroyed only once it is not the active vessel (a switch
        /// to the loaded ship first); with no ship to switch to the watch and its ids are kept and
        /// false returned, so the caller must not drop the ids of a drone that still exists.
        /// </summary>
        internal bool EndForTestRunnerReset(string reason)
        {
            if (!IsRunning)
            {
                // A hand-back carry or a resume's camera carry may still wait for the idle tick.
                DropGroundHold("test-runner-reset");
                DropWarpCarries("test-runner-reset");
                DropCameraCarry("test-runner-reset");
                return true;
            }
            // Mission Rewatch: the far watch is the visit itself, never a test's leftover.
            if (rewatch)
            {
                ParsekLog.Info(Tag, "test-runner reset reason=" + (reason ?? "(none)")
                    + ": the rewatch flight's far watch stays");
                return false;
            }
            Vessel active = null;
            try { active = FlightGlobals.ActiveVessel; } catch (Exception) { }
            bool droneActive = drone != null && active == drone;
            bool shipLoaded = ship != null && ship.loaded;
            FarWatchImmediateEnd decision = FarWatchTransitions.DecideImmediateEnd(drone != null, droneActive, shipLoaded);
            ParsekLog.Info(Tag, string.Format(ic,
                "test-runner reset reason={0} state={1} decision={2} droneActive={3} shipLoaded={4}",
                reason ?? "(none)", state, decision, droneActive, shipLoaded));
            if (decision == FarWatchImmediateEnd.KeepUntilGone)
            {
                ParsekLog.Warn(Tag, "test-runner reset: the drone is active and no loaded ship can take over; far watch and drone ids kept");
                RequestEnd(FarWatchEndReason.TestRunnerReset);
                return false;
            }
            if (decision == FarWatchImmediateEnd.SwitchToShipThenDestroy)
            {
                if (!ForceSwitch(ship, "ship"))
                {
                    ParsekLog.Warn(Tag, "test-runner reset: switch to the ship failed; far watch and drone ids kept");
                    RequestEnd(FarWatchEndReason.TestRunnerReset);
                    return false;
                }
                RestoreShipCamera();
            }
            if (drone != null)
                DestroyDrone("test-runner-reset");
            DropWarpCarries("test-runner-reset");
            DropCameraCarry("test-runner-reset");
            RemoveInputLock();
            RestartAutosave();
            Transition(FarWatchTrigger.SceneExit, FarWatchEndReason.TestRunnerReset);
            CameraDroneIdentity.Clear("test-runner-reset");
            FarWatchAwardScope.Clear();
            ClearRefs();
            return true;
        }

        internal void OnSceneExit()
        {
            ClearPauseMenuReplay();
            if (!IsRunning)
            {
                // A hand-back carry or a resume's camera carry may still wait for the idle tick.
                DropGroundHold("scene-exit");
                DropWarpCarries("scene-exit");
                DropCameraCarry("scene-exit");
                return;
            }
            // The camera object outlives the scene: give stock's pitch range back first.
            StopModeEase("scene-exit");
            endReason = FarWatchEndReason.SceneExit;
            Transition(FarWatchTrigger.SceneExit, FarWatchEndReason.SceneExit);
            ClearRewatch();
            DropWarpCarries("scene-exit");
            DropCameraCarry("scene-exit");
            followGhost = false;
            RemoveInputLock();
            DeleteDroneAlarms(CameraDroneIdentity.DronePid, "scene-exit");
            if (CameraDroneIdentity.Exists)
                CameraDroneIdentity.MarkStripPending();
            else
                CameraDroneIdentity.Clear("scene-exit-no-drone");
            ClearRefs();
        }

        /// <summary>ParsekFlight.OnDestroy: a running watch ends like a scene exit.</summary>
        internal void Dispose()
        {
            if (IsRunning)
                OnSceneExit();
            DropGroundHold("controller-destroyed");
            DropWarpCarries("controller-destroyed");
            DropCameraCarry("controller-destroyed");
        }

        /// <summary>
        /// The drone is being destroyed (7.6). Our own Die at hand-back or abort is expected;
        /// anything else is a loss.
        /// </summary>
        internal void OnDroneWillDestroy(Vessel v)
        {
            if (destroyingDrone || state == FarWatchState.Teardown)
            {
                ParsekLog.Verbose(DroneTag, "drone destroy observed (expected) pid=" + (v != null ? v.persistentId.ToString(ic) : "?"));
                drone = null;
                return;
            }
            bool wasActive = v != null && v == FlightGlobals.ActiveVessel;
            ParsekLog.Error(DroneTag, string.Format(ic, "drone lost state={0} active={1} pid={2}",
                state, wasActive, v != null ? v.persistentId : 0u));
            drone = null;
            if (!IsRunning)
                return;
            if (!FarWatchTransitions.TryTransition(state, FarWatchTrigger.DroneLost, out FarWatchState _))
                return;
            Transition(FarWatchTrigger.DroneLost, FarWatchEndReason.DroneLost);
            ResolveAbort();
        }

        /// <summary>Any vessel destroyed: the player ship lost during the watch (7.6).</summary>
        internal void OnVesselWillDestroy(Vessel v)
        {
            if (!IsRunning || v == null || ship == null || v != ship)
                return;
            ParsekLog.Error(Tag, string.Format(ic, "player ship lost during far watch state={0} shipPid={1}",
                state, v.persistentId));
            CaptureShipLastPlace(v);
            ship = null;
            HandleShipLost();
        }

        /// <summary>
        /// The ship is gone (its destroy callback, or the liveness check for a ship stock removed
        /// with no destroy event): abort, and with the drone still active show stock's screen.
        /// The caller has captured the last place and dropped the ship reference.
        /// </summary>
        private void HandleShipLost()
        {
            // From here no save may look for the ship: the strip removes the drone with no ship
            // repair and never refuses the save (stock's flight-ended screen saves on its exits).
            CameraDroneIdentity.MarkShipLost();
            if (FarWatchTransitions.TryTransition(state, FarWatchTrigger.ShipLost, out FarWatchState _))
            {
                Transition(FarWatchTrigger.ShipLost, FarWatchEndReason.ShipLost);
                followGhost = false;
                ResolveAbort();
                // Still aborted: the drone is the active vessel and no ship is left to hand back
                // to. Stock shows nothing (the ship was not active), so Parsek shows its screen.
                shipLostScreenPending = state == FarWatchState.Aborted;
                shipLastPlacePending = shipLostScreenPending;
                if (shipLostScreenPending)
                    ParsekLog.Info(Tag, string.Format(ic,
                        "ship lost with the drone active: stock's flight-ended screen shows in {0} frames",
                        ShipLostScreenDelayFrames));
            }
        }

        /// <summary>
        /// Stock's flight-ended screen, shown the way <c>FlightLogger.waitAndEndFlight</c> shows it
        /// (decompiled 1.12.5): the persistent save, then <c>FlightResultsDialog.Display</c> with
        /// its exit controls (Revert and Space Center) and the catastrophic-failure message. Both
        /// buttons leave the flight through stock code; every save strips the drone (9.1).
        /// </summary>
        private void ShowShipLostFlightResults()
        {
            try
            {
                Game game = HighLogic.CurrentGame;
                if (game == null)
                {
                    ParsekLog.Warn(Tag, "ship-lost screen: no current game; nothing shown");
                    return;
                }
                if (game.Mode == Game.Modes.MISSION)
                {
                    ParsekLog.Info(Tag, "ship-lost screen: mission mode, stock shows no flight results; nothing shown");
                    return;
                }
                GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                KSP.UI.Dialogs.FlightResultsDialog.showExitControls = true;
                KSP.UI.Dialogs.FlightResultsDialog.allowClosingDialog = true;
                KSP.UI.Dialogs.FlightResultsDialog.Display(
                    KSP.Localization.Localizer.Format("#autoLOC_135586",
                        KSP.Localization.Localizer.Format("#autoLOC_135143")));
                ParsekLog.Info(Tag, string.Format(ic,
                    "ship-lost screen shown (stock FlightResultsDialog, exit controls on) ship='{0}'",
                    shipName ?? "(unknown)"));
            }
            catch (Exception e)
            {
                ParsekLog.Error(Tag, "ship-lost screen failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>
        /// Aborted (7.6): a drone that is not active is destroyed and the watch ends at once; a
        /// lost active drone hands focus to a loaded ship. With no loaded ship the watch stays
        /// Aborted with the drone parked (or dead) and the fences up until the scene exits.
        /// </summary>
        private void ResolveAbort()
        {
            if (state != FarWatchState.Aborted)
                return;
            // Mission Rewatch (6.1): no ship to hand focus to; the visit leaves.
            if (rewatch)
            {
                ParsekLog.Warn(Tag, "rewatch far watch aborted reason=" + endReason + "; leaving the rewatch");
                RewatchHooks.CallLeave(RewatchLeaveReason.Aborted);
                return;
            }
            Vessel active = FlightGlobals.ActiveVessel;
            bool droneActive = drone != null && active == drone;
            bool droneAlive = drone != null && !droneActive;
            if (!switchedOut || (droneAlive && active == ship))
            {
                LogAbortSwitch(FarWatchDecisions.DecideAbortSwitch(true, pendingSwitchTarget != null));
                // The ship never lost focus: a switch asked for meanwhile (a Switch To during
                // Spawning) runs after the abort as it would after a hand-back.
                CapturePostTeardown();
                ScheduleAbortWarpCarry();
                if (drone != null)
                    DestroyDrone("abort");
                RemoveInputLock();
                RestartAutosave();
                Transition(FarWatchTrigger.AbortResolved, endReason);
                CameraDroneIdentity.Clear("abort");
                FarWatchAwardScope.Clear();
                ClearRefs();
                return;
            }
            // A loss after the drone took focus carries no rate; one that hands focus back to the
            // ship goes to 1x there (8.4, owner ruling 2026-12-01).
            takeoverWarpPending = false;
            if (ship != null && ship.loaded && active != ship && endReason == FarWatchEndReason.DroneLost)
            {
                if (ForceSwitch(ship, "ship"))
                {
                    Transition(FarWatchTrigger.AbortToTeardown, endReason);
                    // The loss ends on the ship: 1x once it holds focus (owner ruling 2026-12-01).
                    ScheduleLossWarpReset();
                    RestoreShipCamera();
                    teardownWaitTerrain = FarWatchReturnChecks.TeardownWaitsForTerrain(ship.Landed, ship.Splashed);
                    terrainReadyTicks = 0;
                    teardownTicks = 0;
                    return;
                }
            }
            DropPendingSwitchForAbort();
            ParsekLog.Error(Tag, string.Format(ic,
                "far watch aborted with no hand-back reason={0} shipLoaded={1} droneAlive={2}; waiting for the scene exit",
                endReason, ship != null && ship.loaded, drone != null));
        }

        /// <summary>The watch waits in Aborted with no hand-back: a pending switch can never run.</summary>
        private void DropPendingSwitchForAbort()
        {
            if (FarWatchDecisions.DecideAbortSwitch(false, pendingSwitchTarget != null) != FarWatchAbortSwitch.Dropped)
                return;
            LogAbortSwitch(FarWatchAbortSwitch.Dropped);
            pendingSwitchTarget = null;
            pendingSwitchReplay = null;
        }

        private void LogAbortSwitch(FarWatchAbortSwitch d)
        {
            if (d == FarWatchAbortSwitch.None)
                return;
            ParsekLog.Info(Tag, string.Format(ic, "switch asked for during the far watch target={0} after the abort: {1}",
                pendingSwitchTarget != null ? pendingSwitchTarget.persistentId : 0u,
                d == FarWatchAbortSwitch.Replayed ? "replayed once the watch is idle" : "dropped (no hand-back; the ship never gets focus)"));
        }

        private void DestroyDrone(string reason)
        {
            if (drone == null) return;
            destroyingDrone = true;
            Vessel d = drone;
            DeleteDroneAlarms(d.persistentId, reason);
            try
            {
                CameraDrone.Destroy(d, reason);
            }
            finally
            {
                drone = null;
                destroyingDrone = false;
            }
        }

        private void ClearRefs()
        {
            ClearRewatch();
            SpawnedHarvesterRestore.FarWatchOver();
            EndPrelaunchGuard(false, "watch-ended");
            shipPrelaunchAtStart = false;
            drone = null;
            ship = null;
            ghostIndex = -1;
            ghostRecordingId = null;
            followGhost = false;
            surfaceHeld = false;
            holdBody = null;
            endSpawnPending = false;
            endSpawnTarget = null;
            endSpawnFallback = null;
            endSpawnSwitched = false;
            endSpawnLoadedFrames = 0;
        }

        // ------------------------------------------------------------------ camera

        /// <summary>
        /// <c>onVesselSwitching(from, to)</c> while the drone exists: capture the camera's offset
        /// from its pivot and the camera mode, so the view is restored by world position (7.7).
        /// </summary>
        internal void OnVesselSwitching(Vessel from, Vessel to)
        {
            if (!IsRunning) return;
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null) return;
            Transform pivot = cam.GetPivot();
            if (pivot == null) return;
            switchCameraOffset = SettledCameraOffset(cam, pivot);
            switchCameraMode = cam.mode;
            switchCameraCaptured = true;
            CaptureSwitchHorizon(cam);
            ParsekLog.Verbose(CameraTag, string.Format(ic,
                "far-watch switch capture from={0} to={1} mode={2} offsetM={3}",
                from != null ? from.persistentId : 0u, to != null ? to.persistentId : 0u, cam.mode,
                switchCameraOffset.magnitude.ToString("F1", ic)));
        }

        /// <summary>
        /// <c>OnVesselSwitchComplete(drone)</c>, after watch mode re-targeted the ghost: place the
        /// camera by world position (never copying pitch / heading across targets, 7.7).
        /// </summary>
        internal void OnDroneArrival()
        {
            ParsekLog.Info(Tag, string.Format(ic, "drone arrival handled state={0} watching={1}",
                state, host.IsWatchingGhost));
            if (!host.IsWatchingGhost)
            {
                RetargetCameraToDrone("drone-arrival-no-watch");
                return;
            }
            RestoreSwitchCamera();
        }

        private void RestoreSwitchCamera()
        {
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null || !switchCameraCaptured) return;
            if (!IsPositionRestoreMode(switchCameraMode))
            {
                ParsekLog.Info(CameraTag, "far-watch camera position restore skipped: mode=" + switchCameraMode);
                return;
            }
            Transform pivot = cam.GetPivot();
            if (pivot == null) return;
            if (cam.mode != switchCameraMode)
                cam.setModeImmediate(switchCameraMode);
            PlaceSwitchCameraCarried(cam, pivot);
            ParsekLog.Info(CameraTag, string.Format(ic,
                "far-watch camera placed by world position mode={0} offsetM={1}",
                cam.mode, switchCameraOffset.magnitude.ToString("F1", ic)));
        }

        internal static bool IsPositionRestoreMode(FlightCamera.Modes mode)
        {
            return mode == FlightCamera.Modes.AUTO || mode == FlightCamera.Modes.FREE
                || mode == FlightCamera.Modes.ORBITAL || mode == FlightCamera.Modes.CHASE;
        }

        /// <summary>
        /// The ship's own camera values for the hand-back (7.1 step 2): the near watch's
        /// watch-entry values when it captured them on the ship, else the live camera while it
        /// still targets the ship (a direct far start), else none (the hand-back only retargets).
        /// </summary>
        private void SaveShipCamera()
        {
            if (shipCameraSaved) return;
            bool watchEntry = host.TryGetWatchSavedCameraForFarWatch(out Vessel v, out float dist, out float pitchDeg, out float hdgDeg)
                && v == ship;
            FlightCamera cam = FlightCamera.fetch;
            bool liveOnShip = !watchEntry && cam != null && ship != null
                && cam.targetMode == FlightCamera.TargetMode.Vessel && cam.vesselTarget == ship;
            FarWatchShipCameraSource source = FarWatchReturnChecks.ChooseShipCameraSource(watchEntry, liveOnShip);
            if (source == FarWatchShipCameraSource.LiveCamera)
            {
                dist = host.ReadShipZoomForFarWatch(cam, ship);
                pitchDeg = cam.camPitch * Mathf.Rad2Deg;
                hdgDeg = cam.camHdg * Mathf.Rad2Deg;
            }
            if (source == FarWatchShipCameraSource.None)
            {
                ParsekLog.Verbose(CameraTag, string.Format(ic,
                    "far-watch saved no ship camera source=None shipPid={0}", ship != null ? ship.persistentId : 0u));
                return;
            }
            shipCameraDistance = dist;
            shipCameraPitchDeg = pitchDeg;
            shipCameraHeadingDeg = hdgDeg;
            shipCameraSaved = true;
            ParsekLog.Verbose(CameraTag, string.Format(ic,
                "far-watch saved the ship's camera source={0} dist={1} pitchDeg={2} hdgDeg={3}",
                source, dist.ToString("F1", ic), pitchDeg.ToString("F1", ic), hdgDeg.ToString("F1", ic)));
        }

        /// <summary>Hand-back: the watch-entry values go back onto the ship they were captured on (7.2 step 5).</summary>
        private void RestoreShipCamera()
        {
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null || ship == null) return;
            cam.SetTargetVessel(ship);
            if (shipCameraSaved)
            {
                // The ship's own AUTO mode with its frame blend finished, or stock's next LateUpdate
                // blends from the drone's held frame and reads the angles back over the saved ones.
                if (cam.mode == FlightCamera.Modes.AUTO)
                {
                    cam.autoMode = FlightCamera.GetAutoModeForVessel(ship);
                    SetFrameBlendDone(cam);
                }
                cam.SetDistance(shipCameraDistance);
                cam.camPitch = shipCameraPitchDeg * Mathf.Deg2Rad;
                cam.camHdg = shipCameraHeadingDeg * Mathf.Deg2Rad;
            }
            ParsekLog.Info(CameraTag, string.Format(ic,
                "far-watch hand-back camera restored onto the ship saved={0} shipPid={1} autoMode={2}",
                shipCameraSaved, ship.persistentId, cam.autoMode));
        }

        /// <summary>
        /// Same-frame re-target on a watch exit while the drone exists (7.5): the active drone in
        /// Vessel mode (which has the destroy rescue), never a ghost transform.
        /// </summary>
        internal static void RetargetCameraToDrone(string context)
        {
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null) return;
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || !CameraDrone.Is(active))
                return;
            cam.TargetActiveVessel();
            ParsekLog.Info(CameraTag, "far-watch camera re-targeted to the drone context=" + (context ?? "(none)"));
        }

        /// <summary>
        /// The camera net's re-target (7.5): the active vessel in Vessel mode, the drone while it
        /// is active and the ship in every other state the drone exists in, never a ghost.
        /// </summary>
        private static void RetargetCameraToActiveVessel(string context)
        {
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null) return;
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null)
            {
                ParsekLog.Warn(CameraTag, "far-watch camera net: no active vessel to re-target to context=" + (context ?? "(none)"));
                return;
            }
            cam.TargetActiveVessel();
            ParsekLog.Info(CameraTag, string.Format(ic,
                "far-watch camera re-targeted to the active vessel pid={0} drone={1} context={2}",
                active.persistentId, CameraDrone.Is(active), context ?? "(none)"));
        }

        private void CheckCamera()
        {
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null)
            {
                if (!cameraLost)
                {
                    cameraLost = true;
                    ParsekLog.Error(CameraTag, "FlightCamera.fetch is null during far watch (camera lost; unrecoverable in this scene)");
                }
                return;
            }
            if (!FarWatchTransitions.CameraNetRuns(state))
                return;
            Transform target = cam.Target;
            if (target == null)
            {
                RetargetCameraToActiveVessel("net-null-target");
                return;
            }
            GhostPlaybackEngine engine = host.Engine;
            if (engine == null || engine.ghostStates == null)
                return;
            int watched = host.IsWatchingGhost ? host.WatchedRecordingIndex : -1;
            foreach (var kv in engine.ghostStates)
            {
                if (kv.Key == watched || kv.Value == null || kv.Value.ghost == null)
                    continue;
                if (target.IsChildOf(kv.Value.ghost.transform))
                {
                    ParsekLog.Warn(CameraTag, string.Format(ic,
                        "far-watch camera net: camera under unowned ghost #{0} '{1}' state={2}; re-targeting to the active vessel",
                        kv.Key, kv.Value.ghost.name, state));
                    RetargetCameraToActiveVessel("net-unowned-ghost");
                    return;
                }
            }
        }

        // ------------------------------------------------------------------ saves and input

        private void StopAutosave()
        {
            FlightAutoSave fas = FlightAutoSave.fetch;
            if (fas == null)
            {
                ParsekLog.Verbose(Tag, "autosave not present; nothing to stop");
                return;
            }
            fas.StopAllCoroutines();
            autosaveStopped = true;
            ParsekLog.Info(Tag, "autosave coroutine stopped for the far watch");
        }

        private void RestartAutosave()
        {
            if (!autosaveStopped) return;
            autosaveStopped = false;
            FlightAutoSave fas = FlightAutoSave.fetch;
            if (fas == null) return;
            try
            {
                fas.Start();
                ParsekLog.Info(Tag, "autosave coroutine restarted");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "autosave restart threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// The lock mask: in a rewatch also stock's SAS hold, because F there toggles the
        /// rewatched mission's Profile window (design-mission-rewatch.md 13) and the drone has no
        /// controls to hold; and the action group keys and RCS, because no real vessel may be
        /// acted on in a visit (design-mission-rewatch.md 15; they reach only the drone, so this is
        /// the belt to the interaction patches' braces).
        /// </summary>
        internal static ControlTypes InputLockMaskFor(bool rewatchDrone)
            => rewatchDrone ? InputLockMask | RewatchExtraLockMask : InputLockMask;

        /// <summary>The keys a rewatch locks on top of a far watch's mask.</summary>
        internal const ControlTypes RewatchExtraLockMask =
            ControlTypes.SAS | ControlTypes.GROUPS_ALL | ControlTypes.CUSTOM_ACTION_GROUPS | ControlTypes.RCS;

        private void SetInputLock()
        {
            ControlTypes mask = InputLockMaskFor(rewatch);
            InputLockManager.SetControlLock(mask, InputLockId);
            inputLockSet = true;
            ParsekLog.Info(Tag, "input lock set " + InputLockId + ": " + mask);
            HideStageStack();
        }

        // Docking mode picked on the map empties stock's whole lock list (see
        // WatchModeController.ShouldReassertControlLock); the far watch goes on.
        private void ReassertInputLock()
        {
            if (!WatchModeController.ShouldReassertControlLock(
                    inputLockSet, InputLockManager.lockStack.ContainsKey(InputLockId)))
                return;
            InputLockManager.SetControlLock(InputLockMaskFor(rewatch), InputLockId);
            ParsekLog.InfoRateLimited(Tag, "input-lock-reasserted",
                "input lock " + InputLockId + " was cleared by something else: set again");
        }

        private void RemoveInputLock()
        {
            RestoreStageStack("input-lock-removed");
            if (!inputLockSet) return;
            InputLockManager.RemoveControlLock(InputLockId);
            inputLockSet = false;
            ParsekLog.Info(Tag, "input lock removed " + InputLockId);
        }

        // ------------------------------------------------------------------ transitions

        private void Transition(FarWatchTrigger trigger, FarWatchEndReason reason)
        {
            FarWatchState from = state;
            FarWatchState to;
            if (!FarWatchTransitions.TryTransition(from, trigger, out to))
            {
                ParsekLog.Warn(Tag, string.Format(ic, "illegal transition ignored state={0} trigger={1}", from, trigger));
                return;
            }
            state = to;
            framesInState = 0;
            if (reason != FarWatchEndReason.None)
                endReason = reason;
            double ut = 0.0;
            try { ut = Planetarium.GetUniversalTime(); } catch (Exception) { }
            ParsekLog.Info(Tag, FarWatchTransitions.FormatTransitionLine(
                from, to, endReason, ghostRecordingId, shipName,
                CameraDroneIdentity.ShipPid, CameraDroneIdentity.DronePid, ut));
        }
    }
}
