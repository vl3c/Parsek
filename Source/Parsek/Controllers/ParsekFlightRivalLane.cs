using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The rivals' flights in the flight scene (multiplayer design 7.7, 15.6): a ghost engine of its
    /// own beside the player's, with its own positioner, playback lane and policy, over the flights of
    /// one <see cref="RivalStore"/>. The two engines share the frame, the scene and the spawn budget and
    /// nothing else: no slot number, recording id or log key of one means anything in the other.
    ///
    /// <para>A rival is only seen. Nothing here reads or writes the player's recordings, ledger or
    /// vessels, no rival ghost can be watched, and a fault in a rival's files stops the rivals for the
    /// scene, never the player's own flight.</para>
    /// </summary>
    internal sealed class ParsekFlightRivalLane : IGhostLaneWatch, IGhostWorldLookup
    {
        private readonly ParsekFlight host;
        private readonly RaceRuntime race;
        private readonly RivalStore store;
        private readonly RivalPlaces places;
        private readonly Action<int, RivalFlight> replaced;
        private readonly ParsekFlightPlaybackLane lane;
        private readonly ParsekFlightGhostPositioner positioner;
        private readonly GhostPlaybackEngine engine;
        private readonly RivalPlaybackPolicy policy;
        private readonly RivalSeams seams;
        private readonly Func<int, bool> hasGhost;
        private readonly RivalMapPresence map;
        private readonly RivalFilterButtons filters;
        private readonly RivalFlags plaques;

        // One entry per slot, reused from frame to frame.
        private readonly TrajectoryPlaybackFlags[] flags;
        private readonly RivalLaneVerdict[] verdicts;
        private readonly Func<string, bool> isShown;
        private readonly RivalOpenQueue opens;
        private readonly RivalGhostRoom room = new RivalGhostRoom();
        private readonly RivalLeftoverRange range = new RivalLeftoverRange();
        private readonly Func<RivalFlight, bool> isNear;
        private double now;
        private readonly RivalStyleSource styles;
        private readonly RivalLaneCost cost = new RivalLaneCost();
        private readonly string[] labels;
        private GUIStyle labelStyle;
        private int labelsShown = -1;
        private readonly ParsekLog.Lane log = new ParsekLog.Lane("rival");
        private bool stopped;

        /// <summary>
        /// The lane of the race that runs now, once per frame after the player's own playback. The
        /// session can come, go or be replaced one frame after the scene has begun
        /// (<c>ParsekRaceBoot.DecideWhenLoaded</c>), so the lane follows it instead of being built with
        /// the scene. With no race this is one null check.
        /// </summary>
        /// <param name="spawnBudget">Shared with the player's own engine; null gives the lane its own.</param>
        internal static void Drive(ref ParsekFlightRivalLane current, ParsekFlight host, GhostSpawnFrameBudget spawnBudget)
        {
            RaceRuntime race = RaceRuntime.Current;
            if (race != null || current != null)
                Drive(ref current, host, race, Planetarium.GetUniversalTime(), spawnBudget);
        }

        /// <summary>The same over a race and at a moment of the caller's choice.</summary>
        internal static void Drive(ref ParsekFlightRivalLane current, ParsekFlight host, RaceRuntime race,
            double ut, GhostSpawnFrameBudget spawnBudget)
        {
            if (current != null && !ReferenceEquals(current.race, race))
            {
                current.Dispose();
                current = null;
            }
            if (race == null)
                return;
            if (current == null)
                current = new ParsekFlightRivalLane(host, race, spawnBudget);
            current.Tick(ut);
        }

        /// <summary>For the in-game cells: the lane of a race over flights made there.</summary>
        internal static ParsekFlightRivalLane ForTesting(ParsekFlight host, RaceRuntime race, RivalStore made)
        {
            return new ParsekFlightRivalLane(host, race, null, made);
        }

        private ParsekFlightRivalLane(ParsekFlight host, RaceRuntime race, GhostSpawnFrameBudget spawnBudget, RivalStore made = null)
        {
            this.host = host;
            this.race = race;
            isShown = race.IsRivalShown;
            opens = new RivalOpenQueue(Open);
            isNear = range.IsNear;

            ParsekLog.Lane before = ParsekLog.EnterLane(log);
            try
            {
                race.SceneReady(GameScenes.FLIGHT, CoastBridgePlayback.LiveBodies);
                store = made ?? race.Rivals;
                places = new RivalPlaces(store, CoastBridgePlayback.LiveBodies);
                replaced = Replaced;
                flags = new TrajectoryPlaybackFlags[places.Flights.Count];
                verdicts = new RivalLaneVerdict[places.Flights.Count];
                styles = new RivalStyleSource(store.Looks);
                labels = new string[places.Flights.Count];
                for (int i = 0; i < labels.Length; i++)
                    labels[i] = styles.LabelOf(places.Flights[i]);
                lane = new ParsekFlightPlaybackLane(this, this, RecordingPlaybackCatalog.None) { GroundLift = new RivalGroundLift(places.Flights).At };
                positioner = new ParsekFlightGhostPositioner(host, lane);
                engine = new GhostPlaybackEngine(positioner, new DiagnosticsSink(), spawnBudget,
                    RecordingPlaybackCatalog.None, buildOptionsSource: styles, styleSource: styles)
                {
                    ResolvePlaybackDistanceOverride = positioner.ResolvePlaybackDistanceForEngine,
                    ResolvePlaybackActiveVesselDistanceOverride = positioner.ResolvePlaybackActiveVesselDistanceForEngine,
                    ResolvePlaybackPlace =
                        (int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, out Vector3d place)
                            => positioner.TryResolvePlaybackWorldPosition(index, traj, state, playbackUT, out place),
                };
                lane.LoopTurnBackBodiesOf = engine.LoopTurnBackBodiesOf;
                engine.MayBuildGhost = slot => room.Take(
                    engine.TryGetGhostState(slot, out GhostPlaybackState state) && GhostPlaybackEngine.IsBuiltOrBuilding(state),
                    leftover: places.IsLoop(slot) || places.Flights[slot].IsDrawnOnAt(now));
                seams = new RivalSeams(places.Flights, places.ShipOf, RecordingSidecarStore.ConfigNodesEquivalent);
                engine.ResolveSeamHandoverPair = seams.PairOf;
                var breakups = new RivalBreakups(places.Flights, places.ShipOf);
                engine.ResolvePartsCarriedOn = breakups.PartsCarriedOn;
                engine.ResolvePartsOfNextShips = breakups.PartsOfNextShips;
                hasGhost = slot => engine.TryGetGhostState(slot, out GhostPlaybackState state) && state != null;
                policy = new RivalPlaybackPolicy(engine);
                map = new RivalMapPresence(places.Flights, styles, isShown, race.IsRivalOnMap);
                filters = new RivalFilterButtons(race, map.CountOf);
                plaques = new RivalFlags(store.Flags, isShown);
                ParsekLog.Info(RivalFlight.LogTag, "lane built flights="
                    + store.Flights.Count.ToString(CultureInfo.InvariantCulture)
                    + " sharedSpawnBudget=" + (spawnBudget != null)
                    + (store.LoopShips.Count > 0 ? " loopShips=" + store.LoopShips.Count.ToString(CultureInfo.InvariantCulture) : ""));
            }
            catch (Exception ex)
            {
                // Kept as a stopped lane: thrown on, it would be built again in every frame.
                Stop("build", ex);
            }
            finally
            {
                ParsekLog.ExitLane(before);
            }
        }

        /// <summary>
        /// In order of time, then the ships that fly again and again (<see cref="RivalPlaces"/>): a slot number of
        /// <see cref="Engine"/> is an index of this list. Empty when the lane could not be built.
        /// </summary>
        internal IReadOnlyList<RivalFlight> Flights => policy != null ? places.Flights : new RivalFlight[0];

        /// <summary>Null when the lane could not be built.</summary>
        internal GhostPlaybackEngine Engine => engine;

        /// <summary>Null when the lane could not be built.</summary>
        internal RivalMapPresence Map => map;

        /// <summary>Null when the lane could not be built.</summary>
        internal RivalFilterButtons Filters => filters;

        /// <summary>Null when the lane could not be built.</summary>
        internal RivalFlags Plaques => plaques;

        /// <summary>
        /// Before stock focuses another vessel by its place in the live list and reloads: the save it
        /// reloads from holds no ghost, so none may stand in the list (the own ones go beside it).
        /// </summary>
        internal void ClearMapForFarSwitch()
        {
            map?.RemoveAll("far-switch");
        }

        internal bool IsStopped => stopped;

        internal RivalOpenQueue Opens => opens;

        internal RivalGhostRoom Room => room;

        internal RivalLaneVerdict VerdictOf(int slot) => verdicts[slot];

        private void Tick(double ut)
        {
            if (stopped)
                return;
            ParsekLog.Lane before = ParsekLog.EnterLane(log);
            long begin = Stopwatch.GetTimestamp();
            try
            {
                lane.ghostPosEntries.Clear();
                // As the player's own playback: the clock is not the one the scene will go on with.
                if (GhostPlaybackLogic.ShouldSkipTimelinePlaybackForPendingReFlyInvoke(RewindInvokeContext.Pending))
                    return;
                now = ut;
                double lead = RivalLaneFrame.OpenLeadSeconds(TimeWarp.CurrentRate);
                places.Tick(ut, lead, replaced);
                range.Tick(places.Flights, ut, Time.realtimeSinceStartup, DistanceOfLeftover);
                opens.Tick(places.Flights, ut, lead, isShown, isNear);
                RivalLaneFrame.ComputeFlags(places.Flights, ut, lead, isShown, flags, verdicts, isNear);
                seams.Stamp(ut, flags, hasGhost);
                int own = host.Engine != null ? host.Engine.CountBuiltGhosts(andBuilding: false) : 0;
                int rivals = engine.CountBuiltGhosts(andBuilding: true);
                room.Begin(own + rivals);
                engine.UpdatePlayback(places.Flights, flags, new FrameContext
                {
                    currentUT = ut,
                    warpRate = TimeWarp.CurrentRate,
                    warpRateIndex = TimeWarp.CurrentRateIndex,
                    activeVesselPos = BorrowedFocus.FlownVessel() != null
                        ? (Vector3d)BorrowedFocus.FlownVessel().transform.position
                        : Vector3d.zero,
                    protectedIndex = -1,
                    protectedLoopCycleIndex = -1,
                    externalGhostCount = 0,
                    mapViewEnabled = MapView.MapIsEnabled,
                    autoLoopIntervalSeconds = LoopTiming.DefaultLoopIntervalSeconds,
                    activeReFlyMarker = null,
                });
                map.Tick(ut, Time.realtimeSinceStartup);
                filters.Tick(Time.realtimeSinceStartup);
                TickPlaques(ut);
                if (room.Refused > 0)
                    ParsekLog.VerboseRateLimited(RivalFlight.LogTag, "ghost-room", string.Format(CultureInfo.InvariantCulture,
                        "no room for more ghosts: refused={0} own={1} rivals={2} max={3}", room.Refused, own, rivals,
                        room.Max));
                CountCost((Stopwatch.GetTimestamp() - begin) * 1000.0 / Stopwatch.Frequency, Time.realtimeSinceStartup);
            }
            catch (Exception ex)
            {
                Stop("tick", ex);
            }
            finally
            {
                ParsekLog.ExitLane(before);
            }
        }

        // Another flight of the same ship: nothing that was built or worked out for the one before is its own.
        private void Replaced(int slot, RivalFlight before)
        {
            engine.RestartSlot(slot, before, flags[slot], "next launch");
            positioner.ClearOrbitPlaybackCaches();
            map.Replace(places.Flights[slot]);
        }

        // The camera drone is the active vessel while a far watch runs.
        private static double DistanceOfLeftover(RivalFlight flight, double ut)
        {
            Vessel active = BorrowedFocus.FlownVessel();
            return active != null ? RivalMapPresence.LeftoverDistance(flight, ut, active.GetWorldPos3D()) : double.NaN;
        }

        private void TickPlaques(double ut)
        {
            Vessel active = BorrowedFocus.FlownVessel();
            plaques.Tick(ut, Time.realtimeSinceStartup, active != null ? active.GetWorldPos3D() : (Vector3d?)null);
        }

        private void CountCost(double ms, double realSeconds)
        {
            if (places.Flights.Count == 0 || !cost.Add(ms, realSeconds))
                return;
            ParsekLog.Verbose(RivalFlight.LogTag, string.Format(CultureInfo.InvariantCulture,
                "lane cost: flights={0} ghosts={1} onMap={2} opened={3} refused={4} frames={5} meanMs={6:F2} longestMs={7:F1}",
                places.Flights.Count, engine.CountBuiltGhosts(andBuilding: false), map.Count, opens.Opened, room.Refused,
                cost.Frames, cost.MeanMs, cost.LongestMs));
            cost.Restart();
        }

        private Func<bool> Open(RivalFlight flight)
        {
            return new RivalFlightLoader.PayloadLoad(flight, store.PathsOf(flight),
                CoastBridgePlayback.LiveBodies, GhostVisualBuilder.IsPartInstalled).Step;
        }

        /// <summary>After the player's own ghosts are placed again (<c>LateUpdate</c>).</summary>
        internal void ReapplyAtLateUpdate()
        {
            Reapply(null, lateUpdate: true);
        }

        /// <summary><c>Camera.onPreCull</c>.</summary>
        internal void ReapplyAtCameraPreCull(Camera camera)
        {
            Reapply(camera, lateUpdate: false);
        }

        private void Reapply(Camera camera, bool lateUpdate)
        {
            if (stopped)
                return;
            ParsekLog.Lane before = ParsekLog.EnterLane(log);
            try
            {
                if (lateUpdate)
                {
                    host.PlaybackHost.ReapplyGhostsAtLateUpdate(lane, positioner);
                    // Before the pass of the player's own ghosts, which ends the frame for all marks.
                    foreach (KeyValuePair<int, GhostPlaybackState> kv in engine.ghostStates)
                        GhostHullMarkerPass.PutRival(map.PidOf(places.Flights[kv.Key]), kv.Value);
                }
                else
                    host.PlaybackHost.ReapplyGhostsAtCameraPreCull(camera, lane, positioner);
            }
            catch (Exception ex)
            {
                Stop("reapply", ex);
            }
            finally
            {
                ParsekLog.ExitLane(before);
            }
        }

        /// <summary>
        /// The rival's name and the vessel's over each ghost in view (<c>OnGUI</c>). Stock's rules for a
        /// ship's own label hold (<c>VesselLabels.ProcessLabel</c>): none on the map, none while the player
        /// has the labels switched off, none farther from the flown vessel than stock labels a ship.
        /// </summary>
        internal void DrawLabels()
        {
            if (stopped || Event.current.type != EventType.Repaint)
                return;
            ParsekLog.Lane before = ParsekLog.EnterLane(log);
            try
            {
                int shown = 0;
                Camera camera = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
                Vessel flown = BorrowedFocus.FlownVessel();
                if (GameSettings.FLT_VESSEL_LABELS && !MapView.MapIsEnabled && VesselLabels.Instance != null
                    && camera != null && flown != null)
                    shown = DrawLabels(camera, flown.transform.position, VesselLabels.Instance.ShipLabel.maxDrawDistance);
                if (shown == labelsShown)
                    return;
                labelsShown = shown;
                ParsekLog.VerboseRateLimited(RivalFlight.LogTag, "labels", "labels shown="
                    + shown.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception ex)
            {
                Stop("labels", ex);
            }
            finally
            {
                ParsekLog.ExitLane(before);
            }
        }

        private int DrawLabels(Camera camera, Vector3 from, float farthest)
        {
            if (labelStyle == null)
                // A rival types the names: no markup of theirs is followed.
                labelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.UpperCenter,
                    richText = false,
                    normal = { textColor = Color.white },
                };
            int shown = 0;
            Color content = GUI.contentColor;
            foreach (KeyValuePair<int, GhostPlaybackState> slot in engine.ghostStates)
            {
                GameObject ghost = slot.Value.ghost;
                if (labels[slot.Key] == null || ghost == null || !ghost.activeInHierarchy || slot.Value.explosionFired)
                    continue;
                Vector3 place = ghost.transform.position;
                if ((place - from).sqrMagnitude > farthest * farthest
                    || !SpawnWarningUI.TryPlaceGhostLabel(camera.WorldToScreenPoint(place), Screen.width, Screen.height, out Rect rect))
                    continue;
                GUI.contentColor = styles.StyleOf(places.Flights[slot.Key]).Color;
                GUI.Label(rect, labels[slot.Key], labelStyle);
                shown++;
            }
            GUI.contentColor = content;
            return shown;
        }

        /// <summary>How many labels the last frame drew; -1 before the first.</summary>
        internal int LabelsShown => labelsShown;

        // What a rival's file made the engine trip over once it would trip over every frame, and the
        // rest of the player's own frame comes after it.
        private void Stop(string where, Exception ex)
        {
            stopped = true;
            ParsekLog.Error(RivalFlight.LogTag, "stopped for this scene: " + where + " threw "
                + ParsekLog.DescribeException(ex));
            Teardown("fault");
        }

        internal void Dispose()
        {
            ParsekLog.Lane before = ParsekLog.EnterLane(log);
            try
            {
                if (!stopped)
                    Teardown("disposed");
                stopped = true;
            }
            finally
            {
                ParsekLog.ExitLane(before);
            }
            race.SceneExit();
        }

        private void Teardown(string reason)
        {
            try
            {
                // First and on its own: an open plaque holds the player's controls.
                plaques?.Dispose();
            }
            catch (Exception ex)
            {
                ParsekLog.Error(RivalFlight.LogTag, "teardown of the flags threw " + ParsekLog.DescribeException(ex));
            }
            try
            {
                // Each is null when the lane could not be built. The map vessels first: they are stock's.
                filters?.Dispose();
                map?.Dispose();
                policy?.Dispose();
                engine?.Dispose();
                positioner?.ClearOrbitPlaybackCaches();
                lane?.ghostPosEntries.Clear();
                lane?.ClearForTeardown("rival-lane-" + reason);
            }
            catch (Exception ex)
            {
                // The callers go on with the player's own frame or scene end.
                ParsekLog.Error(RivalFlight.LogTag, "teardown threw " + ParsekLog.DescribeException(ex));
            }
        }

        // ------------------------------------------------------------------ nothing of a rival is watched

        bool IGhostLaneWatch.TryGetWatchedGhostAnchorWorldPosition(out Vector3d anchor)
        {
            anchor = Vector3d.zero;
            return false;
        }

        GameObject IGhostLaneWatch.WatchedGhostObject => null;

        ZoneRenderingResult IGhostLaneWatch.ApplyZoneRendering(int index, GhostPlaybackState state,
            IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex) =>
            host.ApplyZoneRenderingImpl(index, state, traj, distance, playbackUT, protectedIndex, watchable: false);

        bool IGhostWorldLookup.TryGetGhostWorldByRecordingId(string recordingId, out Vector3d world) =>
            engine.TryGetGhostWorldByRecordingId(recordingId, out world);

        /// <summary>
        /// Keeps the rivals out of the player's own diagnostics: the session's ghost counters and the
        /// playback budget are read as those of the player's engine. A frame over the budget is said in
        /// this lane's own line.
        /// </summary>
        internal sealed class DiagnosticsSink : IGhostPlaybackDiagnosticsSink
        {
            /// <summary>The census lines are read as the player's own flights.</summary>
            public bool WritesGhostCensus => false;

            public void CountGhostBuild() { }
            public void CountReentryFxDeferred() { }
            public void CountReentryFxSkipped() { }
            public void CountReentryFxBuild() { }
            public void CountGhostReusedAcrossCycle() { }
            public void CountGhostDestroy() { }
            public void ClearPlaybackBudget() { }

            public void PublishPlaybackBudget(long totalMicroseconds, long spawnMicroseconds, long destroyMicroseconds,
                int ghostsProcessed, float warpRate, GhostObservability ghostObservability) { }

            public void AppendPlaybackFrame(float realtime, long totalMicroseconds) { }

            public void CheckPlaybackBudgetThreshold(
                long totalMicroseconds, int ghostsProcessed, float warpRate, PlaybackBudgetPhases phases)
            {
                if (totalMicroseconds <= DiagnosticsComputation.PlaybackBudgetThresholdMs * 1000.0)
                    return;
                ParsekLog.VerboseRateLimited(RivalFlight.LogTag, "frame-over-budget", string.Format(CultureInfo.InvariantCulture,
                    "frame over budget ms={0:F1} ghosts={1} spawns={2} warp={3:F1}x", totalMicroseconds / 1000.0,
                    ghostsProcessed, phases.spawnsAttempted, warpRate));
            }
        }
    }
}
