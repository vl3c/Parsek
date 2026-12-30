// [ERS-exempt] The near-watch resume after a hand-back finds the watched recording by id in
// the raw committed list, the index space WatchModeController keys on (as FarWatchController.cs).
using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The far watch's warp half (design-far-watch.md 8.4): the player picks any stock rate and
    /// mode (owner ruling 2026-11-29); the one limit is Parsek's ceiling over the return point,
    /// which protects the real ship. Stock's limit as it would read at the watched ghost is
    /// logged, report-only. The Harmony side is <see cref="FarWatchWarpLimitPatch"/> /
    /// <see cref="FarWatchWarpModePatch"/>.
    /// </summary>
    internal sealed partial class FarWatchController
    {
        private const string WarpTag = "FarWatchWarp";
        // The ghost's proper acceleration is a finite difference of its playback velocity; it is
        // read over at least this much game time so a sample seam does not read as thrust.
        internal const double GeeWindowSeconds = 1.0;
        private bool pendingWatchEntryReady;
        private bool postTeardownPending;
        private string postTeardownResumeId;
        private Vessel postTeardownSwitchTarget;
        private Action<Vessel> postTeardownSwitchReplay;
        private FarWatchReturnCause postTeardownMessageCause;
        private FarWatchRefusal postTeardownMessageRefusal;
        private string postTeardownShipName;
        private Vessel postTeardownShip;
        // The vessel a watched ghost spawned as, when the watch ended for it (item 17): its map
        // state is read once after the teardown (the vessel is not made active, so no switch logs it).
        private Vessel postTeardownSpawned;

        /// <summary>The watched ghost's body name from the last follow tick, or null (the overlay's "near" body).</summary>
        internal string WatchedGhostBodyName => followGhost && ghostWarpValid && ghostWarpBody != null ? ghostWarpBody.bodyName : null;

        /// <summary>The recording the drone follows, or null.</summary>
        internal Recording WatchedRecording => followGhost && ghostIndex >= 0 && ghostIndex < PlaybackRows.All.Count
            ? PlaybackRows.All[ghostIndex] : null;

        /// <summary>
        /// What the watched ship itself does, for stock's gauges and a mod, which read the active
        /// vessel, here the drone (<see cref="Patches.LentVesselFields"/>). The drone follows the ship but is
        /// held above the ground and never lands. Where the follow reads no ghost (past a recording's
        /// end, between loop copies), a ship held on its spot stands still there, and a coasting one
        /// flies as the drone does. False while the drone follows no ship.
        /// </summary>
        internal bool TryReadWatchedShip(out WatchedShipReadings readings)
        {
            readings = default(WatchedShipReadings);
            if (!OwnsWarp || !followGhost || !ghostWarpValid || drone == null)
                return false;
            readings.RecordingId = ghostRecordingId;
            readings.From = WatchedShipReadings.ChooseSource(shipSampled, surfaceHeld, shipPlaceRecordingId == ghostRecordingId);
            switch (readings.From)
            {
                case WatchedShipReadings.Source.Follow:
                    readings.ShipName = ghostShipName;
                    readings.Altitude = ghostAltitude;
                    readings.HeightAboveSurface = ghostHeight;
                    readings.SetMotion(ghostEnvironment, ghostWarpBody != null && ghostWarpBody.atmosphere,
                        ghostGroundVertical, ghostGroundHorizontal,
                        ghostVUp, Math.Sqrt(Math.Max(0.0, ghostSrfSpeedSq - ghostVUp * ghostVUp)));
                    readings.SetVelocity(ghostSurfaceVelocity, ghostUp, ghostGroundRotation);
                    readings.OverWater = ghostOverWater;
                    return true;
                case WatchedShipReadings.Source.LastPlace:
                    readings.Altitude = shipPlaceAltitude;
                    readings.HeightAboveSurface = shipPlaceHeight;
                    readings.SetMotion(ghostEnvironment, shipPlaceBody.atmosphere, 0.0, 0.0, 0.0, 0.0);
                    readings.SetVelocity(Vector3d.zero, Vector3d.zero, shipPlaceBody.getRFrmVel(drone.GetWorldPos3D()));
                    readings.OverWater = ghostOverWater;
                    break;
                default:
                    readings.ReadFrom(drone);
                    break;
            }
            Recording watched = WatchedRecording;
            readings.ShipName = watched != null ? watched.VesselName : ghostShipName;
            return true;
        }

        /// <summary>
        /// Moves the ground sample to this tick's place. <paramref name="dt"/> is the game time since
        /// the last sample; zero (a first sample, another body) reads as standing still, and NaN
        /// (a jump of the playback position) keeps the last speeds.
        /// </summary>
        private void SampleGroundSpeeds(CelestialBody body, Vector3d world, double dt)
        {
            double lat = body.GetLatitude(world), lon = body.GetLongitude(world), alt = body.GetAltitude(world);
            if (!double.IsNaN(dt))
                WatchedShipReadings.GroundSpeeds(prevGroundLat, prevGroundLon, prevGroundAlt, lat, lon, alt,
                    body.Radius, dt, out ghostGroundVertical, out ghostGroundHorizontal);
            prevGroundLat = lat;
            prevGroundLon = lon;
            prevGroundAlt = alt;
        }

        /// <summary>True while the drone holds focus for a running watch (the warp patches' gate).</summary>
        internal bool OwnsWarp => state == FarWatchState.Following || state == FarWatchState.HandoverOut;

        /// <summary>Whether a warp raise waits for the ship that comes back (<see cref="FarWatchWarpLimits.RefusesRaiseWhileShipReturns"/>).</summary>
        internal bool RefusesWarpRaise(int currentIndex, int requestedIndex, bool stockWarpTo)
        {
            if (state == FarWatchState.Idle && !settleWatch.Armed)
                return false;
            if (!FarWatchWarpLimits.RefusesRaiseWhileShipReturns(state, shipSpotCaptured, stockWarpTo, settleWatch.Armed,
                    settleWatch.Armed && IsActiveVesselCore(settleShip), currentIndex, requestedIndex))
                return false;
            ParsekLog.InfoRateLimited(WarpTag, "warp-raise-ship-returns", string.Format(ic,
                "warp stays as it is while the ship comes back: requested={0} current={1} state={2} settling={3}",
                requestedIndex, currentIndex, state, settleWatch.Armed), 5.0);
            return true;
        }

        private void NoteShipPlace(CelestialBody body, Vector3d world, string recordingId)
        {
            double terrain = SafeTerrain(body, body.GetLatitude(world), body.GetLongitude(world));
            ghostOverWater = body.ocean && terrain < 0.0;
            shipPlaceBody = body;
            shipPlaceAltitude = body.GetAltitude(world);
            shipPlaceHeight = shipPlaceAltitude - (ghostOverWater ? 0.0 : terrain);
            shipPlaceRecordingId = recordingId;
        }

        /// <summary>
        /// Refreshes the watched ghost's warp state from one follow tick's resolved ghost position
        /// and velocity (the values the drone is written from, before the terrain floor).
        /// </summary>
        private void UpdateGhostWarpState(CelestialBody body, Vector3d world, Vector3d r, Vector3d vObt, Vector3d vSrf, double ut)
        {
            NoteShipPlace(body, world, ghostRecordingId);
            shipSampled = true;
            Vector3d up = r.normalized;
            double g = body.gravParameter / Math.Max(1.0, r.sqrMagnitude);
            // An SOI hop restarts the gee window: the energy and angular momentum it compares
            // are relative to one body (FarWatchWarpLimits.NonGravitationalGee).
            if (FarWatchDecisions.ShouldRestartGeeWindow(ghostWarpBody != null ? ghostWarpBody.bodyName : null, body.bodyName))
                prevGhostVUT = double.NaN;
            ghostWarpBody = body;
            ghostAltitude = shipPlaceAltitude;
            ghostHeight = shipPlaceHeight;
            ghostVUp = Vector3d.Dot(vSrf, up);
            ghostSrfSpeedSq = vSrf.sqrMagnitude;
            ghostSurfaceVelocity = vSrf;
            ghostGroundRotation = vObt - vSrf;
            ghostUp = up;
            ghostGravity = g;
            ghostLanded = ghostHeight < GhostLandedHeightMeters && Math.Sqrt(ghostSrfSpeedSq) < GhostLandedSpeed;
            if (double.IsNaN(prevGhostVUT) || ut < prevGhostVUT)
            {
                prevGhostVObt = vObt;
                prevGhostR = r;
                prevGhostVUT = ut;
                ghostGee = 0.0;
            }
            else if (ut - prevGhostVUT >= GeeWindowSeconds)
            {
                ghostGee = FarWatchWarpLimits.NonGravitationalGee(prevGhostR, prevGhostVObt, r, vObt,
                    body.gravParameter, ut - prevGhostVUT);
                prevGhostVObt = vObt;
                prevGhostR = r;
                prevGhostVUT = ut;
            }
            FarWatchConic conic;
            ghostHasConic = FarWatchConicMath.TryFromStateVector(r, vObt, body.gravParameter, ut, body.bodyName, out conic);
            ghostConic = conic;
            ghostWarpValid = true;
        }

        /// <summary>
        /// The on-rails rate limit while the far watch owns the warp (8.4, owner ruling
        /// 2026-11-29: "i should be able to warp at any rate i want when watching a ghost"):
        /// every rate the player asks for is granted here, and the return-point ceiling
        /// (<see cref="ApplyWarpCeiling"/>) is the one limit. What stock would have allowed at the
        /// watched ghost (the ship in a hold watch) is evaluated and logged, report-only. False
        /// when the far watch does not own the warp, so stock runs its own method.
        /// </summary>
        internal bool TryEvaluateFarWatchWarpLimit(TimeWarp tw, int tgtRateIdx, bool lookAhead, out FarWatchWarpResult result)
        {
            result = default(FarWatchWarpResult);
            if (!OwnsWarp || tw == null)
                return false;
            FarWatchWarpInputs i;
            string source;
            bool haveReading = TryBuildWarpInputs(tw, tgtRateIdx, lookAhead, out i, out source);
            FarWatchWarpResult stock = haveReading ? FarWatchWarpLimits.EvaluateStock(i) : default(FarWatchWarpResult);
            result = FarWatchWarpLimits.GrantAnyRate(tgtRateIdx, tw.warpRates != null ? tw.warpRates.Length : 0);
            result.MinPeAllowed = haveReading ? stock.MinPeAllowed : 0.0;
            ParsekLog.InfoRateLimited(WarpTag, "warp-limit-any-" + source + "-" + tgtRateIdx,
                FarWatchWarpLimits.FormatAnyRateLine(source, RateAt(tw, tgtRateIdx), RateAt(tw, result.RateIndex),
                    haveReading, RateAt(tw, stock.RateIndex), stock.Reason), 5.0);
            return true;
        }

        private bool TryBuildWarpInputs(TimeWarp tw, int tgt, bool lookAhead, out FarWatchWarpInputs i, out string source)
        {
            i = new FarWatchWarpInputs
            {
                TargetRateIndex = tgt,
                LookAhead = lookAhead,
                Mode = GameSettings.ORBIT_WARP_MAXRATE_MODE,
                PeModeSurfaceMargin = GameSettings.ORBIT_WARP_PEMODE_SURFACE_MARGIN,
                WarpRates = tw.warpRates,
                MaxPhysicsRateIndex = tw.maxPhysicsRate_index,
                FixedDeltaTime = Time.fixedDeltaTime,
                GThreshold = TimeWarp.GThreshold,
                AnyLoadedEvaOnLadder = false,
                NowUT = Planetarium.GetUniversalTime(),
            };
            CelestialBody body;
            if (followGhost && ghostWarpValid && ghostWarpBody != null)
            {
                source = "ghost";
                body = ghostWarpBody;
                i.LandedOrSplashed = ghostLanded;
                i.SrfSpeedSq = ghostSrfSpeedSq;
                i.Altitude = ghostAltitude;
                i.GeeForce = ghostGee;
                i.HasConic = ghostHasConic;
                i.Conic = ghostConic;
            }
            else if (ship != null && ship.mainBody != null)
            {
                source = "ship";
                body = ship.mainBody;
                i.LandedOrSplashed = ship.LandedOrSplashed;
                // The ship is not the active vessel here: its own-frame surface speed, never
                // stock's field, which reads through the drone's frame (8.2 rule 5).
                string srfSource;
                double srf = FarWatchPathGatherer.SafetySurfaceSpeed(ship, false, out srfSource);
                i.SrfSpeedSq = double.IsNaN(srf) ? 0.0 : srf * srf;
                i.Altitude = ship.altitude;
                i.GeeForce = 0.0;
                FarWatchConic conic;
                i.HasConic = !ship.LandedOrSplashed && ship.orbit != null
                    && FarWatchConicMath.TryFromStateVector(ship.orbit.getRelativePositionAtUT(i.NowUT),
                        ship.orbit.getOrbitalVelocityAtUT(i.NowUT), body.gravParameter, i.NowUT, body.bodyName, out conic)
                    && Assign(out i.Conic, conic);
            }
            else
            {
                source = "none";
                return false;
            }
            i.AltitudeLimits = body.timeWarpAltitudeLimits;
            i.HasAtmosphere = body.atmosphere;
            i.AtmosphereDepth = body.atmosphereDepth;
            i.BodyRadius = body.Radius;
            i.HasSolidSurface = body.pqsController != null;
            if (i.HasSolidSurface)
            {
                i.PqsMaxHeight = body.pqsController.radiusMax - body.pqsController.radius;
                i.PqsMeshVertMax = body.pqsController.meshVertMax;
            }
            return true;
        }

        private static bool Assign(out FarWatchConic into, FarWatchConic value)
        {
            into = value;
            return true;
        }

        private static float RateAt(TimeWarp tw, int idx)
        {
            if (tw == null || tw.warpRates == null || tw.warpRates.Length == 0) return 1f;
            if (idx < 0) idx = 0;
            if (idx >= tw.warpRates.Length) idx = tw.warpRates.Length - 1;
            return tw.warpRates[idx];
        }

        /// <summary>
        /// Parsek's ceiling (8.4), every physics tick of a running watch: on-rails warp drops to
        /// the highest rate that leaves the return point at least 10 s of real time away. It
        /// reads only the return point, which is computed from the saved ship (never the drone,
        /// a ghost or its map vessel; owner ruling 2026-11-29). Also refreshes the overlay's
        /// warp-limit cause.
        /// </summary>
        private void ApplyWarpCeiling()
        {
            TimeWarp tw = TimeWarp.fetch;
            if (tw == null || !OwnsWarp)
            {
                warpLimitCause = "none";
                return;
            }
            double now = Planetarium.GetUniversalTime();
            int ceiling = FarWatchWarpLimits.CeilingRateIndex(tw.warpRates, Time.fixedDeltaTime, now, returnUT);
            string cause = "none";
            if (tw.Mode == TimeWarp.Modes.HIGH)
            {
                if (tw.current_rate_index > ceiling)
                {
                    string rule = FarWatchWarpLimits.DescribeCeiling(tw.warpRates, now, returnUT, ceiling);
                    ParsekLog.InfoRateLimited(WarpTag, "warp-limit-ceiling-" + rule,
                        FarWatchWarpLimits.FormatLimitLine(followGhost ? "ghost" : "ship", "ceiling:" + rule,
                            RateAt(tw, tw.current_rate_index), RateAt(tw, ceiling)), 5.0);
                    TimeWarp.SetRate(ceiling, true, false);
                }
                if (tw.current_rate_index >= ceiling && tw.warpRates != null && ceiling < tw.warpRates.Length - 1)
                    cause = FarWatchWarpLimits.DescribeCeiling(tw.warpRates, now, returnUT, ceiling);
            }
            if (cause != warpLimitCause)
                ParsekLog.Verbose(WarpTag, "warp limit cause " + warpLimitCause + " -> " + cause);
            warpLimitCause = cause;
        }

        /// <summary>
        /// True when a stock warp-mode switch to <paramref name="mode"/> is refused: while the far
        /// watch owns the warp (HandoverOut and Following), stock's automatic switch to LOW, which
        /// reads the drone in an atmosphere, is refused, so rails warp stays (owner ruling
        /// 2026-11-29; <see cref="FarWatchWarpLimits.RefusesAutomaticModeSwitch"/>). The player's
        /// own physics-warp request (the modifier key) is left to stock by the patch.
        /// </summary>
        internal bool ShouldRefuseStockModeSwitch(TimeWarp.Modes mode)
        {
            return FarWatchWarpLimits.RefusesAutomaticModeSwitch(OwnsWarp, mode == TimeWarp.Modes.LOW);
        }

        // Stock's private TimeWarp.setMode, looked up once: a miss is remembered, not retried per call.
        private MethodInfo stockSetMode;
        private bool stockSetModeLookedUp;
        private string warpModeLogKey;

        /// <summary>
        /// Rails warp back while the far watch owns the warp (8.4, owner ruling 2026-11-29): stock
        /// leaves LOW (physics) warp only when the active vessel, the drone, reads zero static
        /// pressure or is landed and still, which a drone in an atmosphere never does, so a LOW
        /// mode entered before the refusal (a pre-watch LOW, a player's physics warp ended at 1x)
        /// would hold the watch to physics rates. At rung 0 with the rate settled, stock's own
        /// <c>TimeWarp.setMode(HIGH)</c> is called, as stock does in vacuum
        /// (<see cref="FarWatchWarpLimits.DecideWarpMode"/>). Reads no vessel for the decision;
        /// the drone's situation is named on the line only. One line per change of step or mode.
        /// </summary>
        internal void ApplyRailsWarpMode(string context)
        {
            TimeWarp tw = TimeWarp.fetch;
            if (tw == null || !OwnsWarp)
            {
                warpModeLogKey = null;
                return;
            }
            FarWatchWarpModeStep step = FarWatchWarpLimits.DecideWarpMode(true, tw.Mode == TimeWarp.Modes.LOW,
                tw.current_rate_index, TimeWarp.CurrentRate == tw.tgt_rate, InputLockManager.IsLocked(ControlTypes.TIMEWARP),
                ReadModifierKeyHeldCore());
            bool restored = false;
            if (step == FarWatchWarpModeStep.RestoreRails)
                restored = InvokeStockSetMode(tw, TimeWarp.Modes.HIGH);
            if (step == FarWatchWarpModeStep.Settling)
                return;
            string key = step + "/" + tw.Mode + "/" + restored;
            if (key == warpModeLogKey)
                return;
            warpModeLogKey = key;
            string sit = drone != null ? drone.situation.ToString() : "none";
            ParsekLog.Info(WarpTag, FarWatchWarpLimits.FormatWarpModeLine(sit, tw.Mode.ToString(), step, restored,
                tw.current_rate_index, context));
        }

        private bool InvokeStockSetMode(TimeWarp tw, TimeWarp.Modes mode)
        {
            try
            {
                if (!stockSetModeLookedUp)
                {
                    stockSetModeLookedUp = true;
                    stockSetMode = typeof(TimeWarp).GetMethod("setMode", BindingFlags.Instance | BindingFlags.NonPublic,
                        null, new[] { typeof(TimeWarp.Modes) }, null);
                    if (stockSetMode == null)
                        ParsekLog.Warn(WarpTag, "stock TimeWarp.setMode(Modes) not found; the rails warp mode restore is off");
                }
                object ok = stockSetMode != null ? stockSetMode.Invoke(tw, new object[] { mode }) : null;
                return ok is bool b && b && tw.Mode == mode;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(WarpTag, "warp-mode-restore-threw",
                    "rails warp mode restore threw " + ex.GetType().Name + ": " + ex.Message, 5.0);
                return false;
            }
        }

        /// <summary>Stock's MODIFIER_KEY held this frame (the player's own physics-warp request).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadModifierKeyHeldCore()
        {
            try
            {
                return GameSettings.MODIFIER_KEY != null && GameSettings.MODIFIER_KEY.GetKey(false);
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ------------------------------------------------------------------ after the hand-back

        /// <summary>
        /// The hand-back's follow-ups (8.4 / 8.5), run in the first Update after the teardown: one
        /// screen message for a forced return, today's near watch on the ghost that came near, or
        /// today's switch to the vessel the player picked.
        /// </summary>
        private void RunPostTeardown()
        {
            if (!postTeardownPending || IsRunning)
                return;
            postTeardownPending = false;
            if (postTeardownMessageCause != FarWatchReturnCause.None)
            {
                // A stock craft's vessel name is a localization tag (#autoLOC_501232 is Kerbal X).
                string msg = FarWatchDecisions.ForcedReturnMessage(postTeardownMessageCause,
                    LocalizeVesselName(postTeardownShipName), postTeardownMessageRefusal);
                ParsekLog.Info(Tag, "forced-return screen message: " + msg);
                ParsekLog.ScreenMessage(msg, 5f);
            }
            if (postTeardownSpawned != null)
                LogSpawnedVesselMapState(postTeardownSpawned);
            if (postTeardownResumeId != null)
            {
                var committed = PlaybackRows.All;
                int idx = -1;
                for (int k = 0; k < committed.Count; k++)
                {
                    if (committed[k] != null && committed[k].RecordingId == postTeardownResumeId)
                    {
                        idx = k;
                        break;
                    }
                }
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "near watch resumes after the hand-back id={0} rec=#{1}", postTeardownResumeId, idx));
                if (idx >= 0 && !host.IsWatchingGhost)
                {
                    host.EnterNearWatch(idx);
                    ApplyHandbackCameraToResumedWatch(idx, postTeardownShip);
                    ResumeCarriedMountedCamera(idx);
                }
                carriedMountedCamera = null;
            }
            else
            {
                DropCameraCarry("no-near-watch-resume");
            }
            if (postTeardownSwitchTarget != null)
            {
                Vessel target = postTeardownSwitchTarget;
                bool alive = IsVesselAliveCore(target);
                bool active = alive && IsActiveVesselCore(target);
                FarWatchPostSwitch d = FarWatchDecisions.DecidePostTeardownSwitch(true, alive, active,
                    postTeardownSwitchReplay != null);
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "switch after the hand-back target={0} loaded={1} decision={2}",
                    alive ? target.persistentId : 0u, alive && target.loaded, d));
                if (d == FarWatchPostSwitch.ReplayThroughGates)
                {
                    try
                    {
                        postTeardownSwitchReplay(target);
                    }
                    catch (Exception ex)
                    {
                        ParsekLog.Warn(Tag, "the switch after the hand-back threw " + ex.GetType().Name + ": " + ex.Message);
                    }
                }
            }
            postTeardownResumeId = null;
            postTeardownShip = null;
            postTeardownSpawned = null;
            postTeardownSwitchTarget = null;
            postTeardownSwitchReplay = null;
            postTeardownMessageCause = FarWatchReturnCause.None;
            postTeardownMessageRefusal = FarWatchRefusal.None;
        }

        /// <summary>
        /// After a watch ended for its ghost's spawn: the spawned vessel's own map state, so its
        /// icon and orbit line are observable without a switch to it (the 2026-12-01 map fix read
        /// it at the switch, which no longer happens): <c>end spawn: spawned vessel map state
        /// pid=&lt;pid&gt; alive=&lt;b&gt; sit=&lt;s&gt; body=&lt;b&gt; mapView=&lt;b&gt;
        /// rendererEnabled=&lt;b&gt; drawIcons=&lt;mode&gt; active=&lt;b&gt;</c>.
        /// </summary>
        private void LogSpawnedVesselMapState(Vessel v)
        {
            try
            {
                bool alive = IsVesselAliveCore(v);
                OrbitRendererBase r = alive ? v.orbitRenderer : null;
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "end spawn: spawned vessel map state pid={0} alive={1} sit={2} body={3} mapView={4} rendererEnabled={5} drawIcons={6} active={7}",
                    alive ? v.persistentId : 0u, alive, alive ? v.situation.ToString() : "none",
                    alive && v.mainBody != null ? v.mainBody.bodyName : "none", MapView.MapIsEnabled,
                    r != null && r.enabled, r != null ? r.drawIcons.ToString() : "none", alive && IsActiveVesselCore(v)));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "end spawn: spawned vessel map state read threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static string LocalizeVesselName(string name)
        {
            if (string.IsNullOrEmpty(name) || !name.StartsWith("#", StringComparison.Ordinal))
                return name;
            return KSP.Localization.Localizer.Format(name);
        }

        /// <summary>Captures the follow-ups at the teardown, before the per-watch refs are cleared.</summary>
        private void CapturePostTeardown()
        {
            postTeardownPending = forcedReturnCause != FarWatchReturnCause.None
                || resumeNearWatchRecordingId != null || pendingSwitchTarget != null
                || endSpawnAnnounced != null;
            postTeardownSpawned = endSpawnAnnounced;
            endSpawnAnnounced = null;
            postTeardownMessageCause = forcedReturnCause;
            postTeardownMessageRefusal = forcedReturnRefusal;
            postTeardownShipName = shipName;
            postTeardownShip = ship;
            postTeardownResumeId = resumeNearWatchRecordingId;
            // The hand-back's camera carry serves only a near watch that resumes on a ghost.
            if (resumeNearWatchRecordingId == null)
            {
                handbackCameraPending = false;
                carriedMountedCamera = null;
            }
            postTeardownSwitchTarget = pendingSwitchTarget;
            postTeardownSwitchReplay = pendingSwitchReplay;
            forcedReturnCause = FarWatchReturnCause.None;
            forcedReturnRefusal = FarWatchRefusal.None;
            resumeNearWatchRecordingId = null;
            pendingSwitchTarget = null;
            pendingSwitchReplay = null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsVesselAliveCore(Vessel v)
        {
            try
            {
                return v != null && v.state != Vessel.State.DEAD;
            }
            catch (Exception)
            {
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsActiveVesselCore(Vessel v)
        {
            try
            {
                return FlightGlobals.ActiveVessel == v;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
