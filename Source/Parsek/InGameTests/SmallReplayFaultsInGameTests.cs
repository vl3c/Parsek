using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Three small faults of replays near the player, on a crewed ship in orbit: the cabin lights of
    /// a ship nobody flies, a ship that is there from its undock on, and a flown ship that a mod
    /// moves during time warp.
    /// </summary>
    public class SmallReplayFaultsInGameTests
    {
        private const string RecordingId = "small-replay-faults";
        private const double MissingSeconds = 5.0;
        private const double AfterSeconds = 2.0;
        private const double OffLimitMetres = 25.0;
        private const double LoweredMetres = 3000.0;
        private const int WarpIndex = 2; // 10x: allowed from 30 km up
        private const float WaitSeconds = 20f;
        private const float WarpAskSeconds = 0.5f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = "SmallReplayFaults", Scene = GameScenes.FLIGHT,
            Description = "Cabin lights switched on a ship nobody flies are in its recording (todo CABIN-LIGHTS-OF-THE-OTHER-SHIP)")]
        public void CabinLightsOfAShipNobodyFlies_AreRecorded()
        {
            Vessel ship = FlightGlobals.ActiveVessel;
            ModuleColorChanger cabin = FindCabinLights(ship);
            if (cabin == null)
            {
                InGameAssert.Skip("needs a flown ship with cabin lights and no lamp on that part");
                return;
            }
            double ut = Planetarium.GetUniversalTime();
            var tree = new RecordingTree { Id = "small-replay-faults-tree", TreeName = "Small Replay Faults" };
            var rec = new Recording
            {
                RecordingId = RecordingId, TreeId = tree.Id, VesselName = ship.vesselName,
                VesselPersistentId = ship.persistentId, ExplicitStartUT = ut, ExplicitEndUT = ut,
            };
            tree.Recordings[RecordingId] = rec;
            var background = new BackgroundRecorder(tree);
            background.InjectLoadedStateForTesting(ship.persistentId, RecordingId);

            // The first look notes what the ship is like now; only what follows counts.
            background.PollPartEventsForTesting(ship, ut);
            rec.PartEvents.Clear();
            bool before = cabin.animState;
            try
            {
                cabin.ToggleEvent();
                background.PollPartEventsForTesting(ship, ut + 1.0);
                cabin.ToggleEvent();
                background.PollPartEventsForTesting(ship, ut + 2.0);
            }
            finally
            {
                if (cabin.animState != before) cabin.ToggleEvent();
            }

            List<PartEvent> lights = rec.PartEvents.FindAll(e => e.partPersistentId == cabin.part.persistentId
                && (e.eventType == PartEventType.LightOn || e.eventType == PartEventType.LightOff));
            ParsekLog.Info("TestRunner", string.Format(IC, "SmallReplayFaults: cabin lights part={0} onBefore={1} events={2}",
                cabin.part.partInfo.name, before, string.Join(",", lights.ConvertAll(e => e.eventType.ToString()).ToArray())));
            InGameAssert.AreEqual(2, lights.Count, "one event for each switch of the cabin lights");
            InGameAssert.AreEqual(before ? PartEventType.LightOff : PartEventType.LightOn, lights[0].eventType, "the first switch");
            InGameAssert.AreEqual(before ? PartEventType.LightOn : PartEventType.LightOff, lights[1].eventType, "the second switch");
        }

        private static ModuleColorChanger FindCabinLights(Vessel ship)
        {
            if (ship == null || !ship.loaded) return null;
            foreach (Part part in ship.parts)
            {
                if (part.FindModuleImplementing<ModuleLight>() != null) continue;
                foreach (PartModule module in part.Modules)
                    if (module is ModuleColorChanger cabin && cabin.toggleInFlight) return cabin;
            }
            return null;
        }

        [InGameTest(Category = "SmallReplayFaults", Scene = GameScenes.FLIGHT,
            Description = "A ship whose recording begins with some missing seconds and then an orbit is drawn from its undock on, on that orbit (todo GHOST-OF-A-DEPLOYED-PART-COMES-LATE)")]
        public IEnumerator AShipThatUndocksInOrbit_IsThereFromTheUndockOn()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel ship = FlightGlobals.ActiveVessel;
            if (flight == null || ship == null || ship.packed || ship.situation != Vessel.Situations.ORBITING)
            {
                InGameAssert.Skip("needs a flown ship in orbit, off rails");
                yield break;
            }
            ConfigNode snapshot = FlightRecorder.TryBackupSnapshot(ship);
            InGameAssert.IsNotNull(snapshot, "the snapshot of the flown ship");
            // The flown ship's own coast: the replay has to be where the ship is.
            double undockUT = Planetarium.GetUniversalTime();
            double coastUT = undockUT + MissingSeconds;
            Recording rec = LateStarter(ship, snapshot, undockUT, coastUT);
            var engine = new GhostPlaybackEngine(flight.Positioner)
            {
                ResolvePlaybackDistanceOverride = flight.Positioner.ResolvePlaybackDistanceForEngine,
                ResolvePlaybackActiveVesselDistanceOverride = flight.Positioner.ResolvePlaybackActiveVesselDistanceForEngine
            };
            var rows = new IPlaybackTrajectory[] { rec };
            double firstShownUT = double.NaN, worstMissing = 0.0, worstAfter = 0.0;
            int missing = 0, after = 0;
            GameObject ghost = null;
            try
            {
                double ut = undockUT;
                while (ut < coastUT + AfterSeconds)
                {
                    ut = Planetarium.GetUniversalTime();
                    Frame(engine, rows, ut);
                    // What the frame shows: the late update places every ghost once more.
                    yield return new WaitForEndOfFrame();
                    if (Shown(engine))
                    {
                        ghost = engine.ghostStates[0].ghost;
                        double off = Vector3d.Distance(ghost.transform.position, ship.transform.position);
                        if (double.IsNaN(firstShownUT)) firstShownUT = ut;
                        if (ut < coastUT) { missing++; worstMissing = Math.Max(worstMissing, off); }
                        else { after++; worstAfter = Math.Max(worstAfter, off); }
                    }
                    yield return null;
                }
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "SmallReplayFaults: undock in orbit shownAfterS={0:F2} missingS={1:F1} framesInTheMissingPart={2} framesAfter={3} worstOffMissingM={4:F2} worstOffAfterM={5:F2}",
                    firstShownUT - undockUT, MissingSeconds, missing, after, worstMissing, worstAfter));
                InGameAssert.IsTrue(firstShownUT < coastUT - MissingSeconds / 2.0, "the ship is not there from its undock on");
                InGameAssert.IsTrue(missing > 10 && after > 10, "too few frames to judge");
                InGameAssert.IsLessThan(worstMissing, OffLimitMetres, "the ship is off its orbit in the missing seconds");
                InGameAssert.IsLessThan(worstAfter, OffLimitMetres, "the ship is off its orbit after them");
            }
            finally
            {
                flight.Lane.ghostPosEntries.RemoveAll(e => e.ghost == ghost);
                engine.DestroyAllGhosts();
                engine.Dispose();
            }
        }

        private static Recording LateStarter(Vessel ship, ConfigNode snapshot, double undockUT, double coastUT)
        {
            OrbitSegment coast = FlightRecorder.CreateOrbitSegmentFromVessel(ship, coastUT);
            // The elements belong to now; the segment only begins later.
            coast.endUT = coastUT + 600.0;
            var rec = new Recording
            {
                RecordingId = RecordingId, VesselName = ship.vesselName, PlaybackEnabled = true,
                VesselSnapshot = snapshot, GhostVisualSnapshot = snapshot.CreateCopy(),
                ExplicitStartUT = undockUT, ExplicitEndUT = coast.endUT,
            };
            rec.OrbitSegments.Add(coast);
            rec.TrackSections.Add(new TrackSection
            {
                startUT = coastUT, endUT = coast.endUT, environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, source = TrackSectionSource.Checkpoint,
                checkpoints = new List<OrbitSegment> { coast }, frames = new List<TrajectoryPoint>(),
            });
            return rec;
        }

        private static bool Shown(GhostPlaybackEngine engine)
            => engine.ghostStates.TryGetValue(0, out GhostPlaybackState s) && s?.ghost != null && s.ghost.activeInHierarchy;

        private static void Frame(GhostPlaybackEngine engine, IPlaybackTrajectory[] rows, double ut)
        {
            var flags = new[]
            {
                new TrajectoryPlaybackFlags { recordingId = rows[0].RecordingId, chainEndUT = rows[0].EndUT, vesselPersistentId = 999132 }
            };
            engine.UpdatePlayback(rows, flags, new FrameContext
            {
                currentUT = ut, warpRate = 1f, warpRateIndex = 0,
                activeVesselPos = FlightGlobals.ActiveVessel.transform.position,
                protectedIndex = -1, protectedLoopCycleIndex = -1, autoLoopIntervalSeconds = 120.0,
            });
        }

        [InGameTest(Category = "SmallReplayFaults", Scene = GameScenes.FLIGHT, RunLast = true,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = "Isolated-run only - this test records the flown ship, warps and changes its orbit.",
            Description = "A flown ship whose orbit a mod lowers during time warp is recorded on the new orbit from then on (todo FLOWN-SHIP-LOWERED-IN-WARP-REPLAYS-THE-OLD-ORBIT)")]
        public IEnumerator AFlownShipLoweredInWarp_IsRecordedOnItsNewOrbit()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel ship = FlightGlobals.ActiveVessel;
            if (flight == null || ship == null || ship.situation != Vessel.Situations.ORBITING || flight.IsRecording)
            {
                InGameAssert.Skip("needs a flown ship in orbit that is not being recorded");
                yield break;
            }
            string cutLine = null;
            var priorObserver = ParsekLog.TestObserverForTesting;
            bool started = false;
            try
            {
                ParsekLog.TestObserverForTesting = line =>
                {
                    if (line.Contains("Orbit changed on rails, not by stock")) cutLine = line;
                    priorObserver?.Invoke(line);
                };
                flight.StartRecording();
                started = flight.IsRecording;
                InGameAssert.IsTrue(started, "the recording did not start");
                yield return new WaitForSeconds(0.5f);
                FlightRecorder recorder = flight.ActiveRecorderForSerialization;

                // Stock keeps 1x while Vessel.geeForce, a mean of 20 physics frames, is over TimeWarp.GThreshold, as it is
                // just after a load (TimeWarp.getMaxOnRailsRateIdx), and it forgets the refused rate: ask again.
                float since = Time.realtimeSinceStartup;
                float asked = float.NegativeInfinity;
                int asks = 0;
                double geeAtFirstAsk = ship.geeForce;
                Func<bool> onRailsInWarp = () => TimeWarp.CurrentRateIndex == WarpIndex && ship.packed
                    && recorder.IsOnRailsForTesting;
                while (!onRailsInWarp() && Time.realtimeSinceStartup - since < WaitSeconds)
                {
                    if (TimeWarp.CurrentRateIndex != WarpIndex && Time.realtimeSinceStartup - asked > WarpAskSeconds)
                    {
                        asked = Time.realtimeSinceStartup;
                        asks++;
                        TimeWarp.SetRate(WarpIndex, true, false);
                    }
                    yield return new WaitForFixedUpdate();
                }
                string warp = string.Format(IC,
                    "asks={0} geeAtFirstAsk={1:F3} gee={2:F3} rateIndex={3} mode={4} altitude={5:F0} packed={6} recorderOnRails={7}",
                    asks, geeAtFirstAsk, ship.geeForce, TimeWarp.CurrentRateIndex, TimeWarp.WarpMode, ship.altitude,
                    ship.packed, recorder.IsOnRailsForTesting);
                ParsekLog.Info("TestRunner", "SmallReplayFaults: warp asked for " + warp);
                InGameAssert.IsTrue(onRailsInWarp(), "the ship did not go on rails in warp: " + warp);
                // The control: an orbit nobody touches is left alone, however often it is compared.
                for (int i = 0; i < 3 * MovedOrbit.CheckFrames; i++)
                    yield return new WaitForFixedUpdate();
                InGameAssert.IsNull(cutLine, "an untouched orbit was cut: " + cutLine);

                int segmentsBefore = recorder.OrbitSegments.Count;
                Orbit orbit = ship.orbitDriver.orbit;
                double from = orbit.semiMajorAxis;
                orbit.semiMajorAxis = from - LoweredMetres;
                orbit.Init();
                orbit.UpdateFromUT(Planetarium.GetUniversalTime());
                for (int i = 0; i < 3 * MovedOrbit.CheckFrames && cutLine == null; i++)
                    yield return new WaitForFixedUpdate();
                InGameAssert.IsNotNull(cutLine, "the lowered orbit was not noticed");
                double to = ship.orbitDriver.orbit.semiMajorAxis;
                InGameAssert.AreEqual(segmentsBefore + 1, recorder.OrbitSegments.Count, "the old orbit is one closed segment");
                double closed = recorder.OrbitSegments[segmentsBefore].semiMajorAxis;

                TimeWarp.SetRate(0, true, false);
                since = Time.realtimeSinceStartup;
                while (recorder.IsOnRailsForTesting && Time.realtimeSinceStartup - since < WaitSeconds)
                    yield return new WaitForFixedUpdate();
                InGameAssert.IsFalse(recorder.IsOnRailsForTesting, "the ship did not come off rails");
                InGameAssert.IsTrue(recorder.OrbitSegments.Count > segmentsBefore + 1, "the new orbit is not in the recording");
                OrbitSegment last = recorder.OrbitSegments[recorder.OrbitSegments.Count - 1];
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "SmallReplayFaults: orbit lowered in warp from={0:F1} to={1:F1} closedSma={2:F1} recordedSma={3:F1} gapS={4:F3}",
                    from, to, closed, last.semiMajorAxis, last.startUT - recorder.OrbitSegments[segmentsBefore].endUT));
                InGameAssert.IsLessThan(Math.Abs(closed - from), 1.0, "the closed segment is not the old orbit");
                InGameAssert.IsLessThan(Math.Abs(last.semiMajorAxis - (from - LoweredMetres)), 1.0, "the last segment is not the new orbit");
            }
            finally
            {
                ParsekLog.TestObserverForTesting = priorObserver;
                TimeWarp.SetRate(0, true, false);
                if (started && ParsekFlight.Instance != null && ParsekFlight.Instance.IsRecording)
                    ParsekFlight.Instance.StopRecording();
            }
        }
    }
}
