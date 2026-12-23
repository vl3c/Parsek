using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Spike S11: what a ghost near the player costs per frame. Copies of the flown vessel stand in a grid
    /// around it as rival flights on a second engine; branch mp/spike-s11 only, never merged.
    /// </summary>
    public sealed class SpikeS11Cost : IGhostLaneWatch, IGhostWorldLookup
    {
        private const string Tag = "SpikeS11";
        private const int SettleFrames = 60;
        private const int TimedFrames = 600;
        private const double StepMeters = 80.0;
        private static readonly int[] Counts = { 0, 8, 16, 32, 64, 0 };

        private GhostPlaybackEngine engine;

        [InGameTest(Category = "SpikeS11", Scene = GameScenes.FLIGHT, AllowBatchExecution = true,
            Description = "Frame time with 0 to 64 ghosts of the flown vessel beside it, in flight and on the map")]
        public IEnumerator GhostCostSweep()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            ConfigNode snapshot = v.LandedOrSplashed ? FlightRecorder.TryBackupSnapshot(v) : null;
            if (snapshot == null)
            {
                InGameAssert.Skip("Needs a landed vessel");
                yield break;
            }
            int vSync = QualitySettings.vSyncCount, cap = Application.targetFrameRate;
            ParsekFlight host = ParsekFlight.Instance;
            var lane = new ParsekFlightPlaybackLane(this, this, RecordingPlaybackCatalog.None);
            var positioner = new ParsekFlightGhostPositioner(host, lane);
            try
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "rig vessel={0} parts={1} step={2:F0}m screen={3}x{4} quality={5} frames={6}", v.vesselName, v.parts.Count,
                    StepMeters, Screen.width, Screen.height, QualitySettings.GetQualityLevel(), TimedFrames));
                foreach (int count in Counts)
                {
                    engine = new GhostPlaybackEngine(positioner, new ParsekFlightRivalLane.DiagnosticsSink(), null, RecordingPlaybackCatalog.None)
                    {
                        ResolvePlaybackDistanceOverride = positioner.ResolvePlaybackDistanceForEngine,
                        ResolvePlaybackActiveVesselDistanceOverride = positioner.ResolvePlaybackActiveVesselDistanceForEngine,
                    };
                    double ut0 = Planetarium.GetUniversalTime();
                    var flights = new List<RivalFlight>();
                    var flags = new TrajectoryPlaybackFlags[count];
                    for (int i = 0; i < count; i++)
                    {
                        flights.Add(Copy(v, snapshot, i, ut0));
                        flags[i] = new TrajectoryPlaybackFlags { recordingId = flights[i].RecordingId, chainEndUT = flights[i].EndUT };
                    }
                    float buildFrom = Time.realtimeSinceStartup, worstBuild = 0f;
                    int buildFrames = 0;
                    while (Built() < count && buildFrames < 6000)
                    {
                        Step(host, lane, positioner, flights, flags);
                        yield return null;
                        worstBuild = Math.Max(worstBuild, Time.unscaledDeltaTime * 1000f);
                        buildFrames++;
                    }
                    ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                        "built count={0} have={1} frames={2} seconds={3:F2} worstFrameMs={4:F1}",
                        count, Built(), buildFrames, Time.realtimeSinceStartup - buildFrom, worstBuild));
                    InGameAssert.AreEqual(count, Built(), "Every ghost must be built");

                    foreach (bool map in new[] { false, true })
                    {
                        if (map)
                            MapView.EnterMapView();
                        var frames = new List<double>();
                        var steps = new List<double>();
                        for (int f = 0; f < SettleFrames + TimedFrames; f++)
                        {
                            double step = Step(host, lane, positioner, flights, flags);
                            yield return null;
                            if (f < SettleFrames)
                                continue;
                            frames.Add(Time.unscaledDeltaTime * 1000.0);
                            steps.Add(step);
                        }
                        ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                            "cost count={0} map={1} active={2} {3} {4}", count, map, Active(), Line("frameMs", frames), Line("stepMs", steps)));
                        if (map)
                            MapView.ExitMapView();
                    }
                    engine.Dispose();
                    engine = null;
                    yield return null;
                    yield return null;
                }
            }
            finally
            {
                engine?.Dispose();
                engine = null;
                positioner.ClearOrbitPlaybackCaches();
                lane.ClearForTeardown("spike-s11");
                if (MapView.MapIsEnabled)
                    MapView.ExitMapView();
                QualitySettings.vSyncCount = vSync;
                Application.targetFrameRate = cap;
            }
        }

        private double Step(ParsekFlight host, ParsekFlightPlaybackLane lane, ParsekFlightGhostPositioner positioner,
            List<RivalFlight> flights, TrajectoryPlaybackFlags[] flags)
        {
            Stopwatch clock = Stopwatch.StartNew();
            lane.ghostPosEntries.Clear();
            engine.UpdatePlayback(flights, flags, new FrameContext
            {
                currentUT = Planetarium.GetUniversalTime(),
                warpRate = 1f,
                activeVesselPos = FlightGlobals.ActiveVessel.transform.position,
                protectedIndex = -1,
                protectedLoopCycleIndex = -1,
                mapViewEnabled = MapView.MapIsEnabled,
                autoLoopIntervalSeconds = LoopTiming.DefaultLoopIntervalSeconds,
            });
            host.PlaybackHost.ReapplyGhostsAtLateUpdate(lane, positioner);
            return clock.Elapsed.TotalMilliseconds;
        }

        // Rings around the flown vessel, the first one 80 m out, so the camera has about half of them in view.
        private static RivalFlight Copy(Vessel v, ConfigNode snapshot, int i, double ut0)
        {
            int side = 9;
            int cell = i < side * side / 2 ? i : i + 1;
            double metersPerDegree = v.mainBody.Radius * Math.PI / 180.0;
            var point = new TrajectoryPoint
            {
                ut = ut0 - 5.0,
                latitude = v.latitude + (cell / side - side / 2) * StepMeters / metersPerDegree,
                longitude = v.longitude + (cell % side - side / 2) * StepMeters / metersPerDegree,
                altitude = v.altitude,
                rotation = v.srfRelRotation,
                bodyName = v.mainBody.name,
                recordedGroundClearance = double.NaN,
            };
            TrajectoryPoint last = point;
            last.ut = ut0 + 100000.0;
            var flight = new RivalFlight(new RivalFlightHeader
            {
                PlayerId = "spike-s11",
                RecordingId = "copy" + i.ToString(CultureInfo.InvariantCulture),
                TreeId = "spike",
                VesselName = v.vesselName,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                StartUT = point.ut,
                EndUT = last.ut,
                Playable = true,
                TerrainHeightAtEnd = double.NaN,
            });
            InGameAssert.IsTrue(flight.AttachPayload(new RivalFlightPayload
            {
                Points = new List<TrajectoryPoint> { point, last },
                OrbitSegments = new List<OrbitSegment>(),
                TrackSections = new List<TrackSection>(),
                PartEvents = new List<PartEvent>(),
                GhostVisualSnapshot = snapshot,
            }, CoastBridgePlayback.LiveBodies, out string reason), "The copy must attach, got " + reason);
            return flight;
        }

        private int Built()
        {
            int built = 0;
            foreach (GhostPlaybackState state in engine.ghostStates.Values)
                if (state.ghost != null && state.pendingVisualBuild == null)
                    built++;
            return built;
        }

        private int Active()
        {
            int active = 0;
            foreach (GhostPlaybackState state in engine.ghostStates.Values)
                if (state.ghost != null && state.ghost.activeInHierarchy)
                    active++;
            return active;
        }

        private static string Line(string name, List<double> values)
        {
            double sum = 0.0;
            foreach (double value in values)
                sum += value;
            values.Sort();
            return string.Format(CultureInfo.InvariantCulture, "{0}[mean={1:F3} p50={2:F3} p99={3:F3} max={4:F3}]", name,
                sum / values.Count, values[values.Count / 2], values[values.Count * 99 / 100], values[values.Count - 1]);
        }

        bool IGhostLaneWatch.TryGetWatchedGhostAnchorWorldPosition(out Vector3d anchor)
        {
            anchor = Vector3d.zero;
            return false;
        }

        GameObject IGhostLaneWatch.WatchedGhostObject => null;

        ZoneRenderingResult IGhostLaneWatch.ApplyZoneRendering(int index, GhostPlaybackState state,
            IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex) =>
            ParsekFlight.Instance.ApplyZoneRenderingImpl(index, state, traj, distance, playbackUT, protectedIndex, watchable: false);

        bool IGhostWorldLookup.TryGetGhostWorldByRecordingId(string recordingId, out Vector3d world)
        {
            world = Vector3d.zero;
            return false;
        }
    }
}
