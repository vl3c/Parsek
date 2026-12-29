using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The mod BonVoyage beside Parsek (todo BONVOYAGE-DRIVES-NOT-RECORDED), flown by lane PP-131: the
    /// first cell gives the flown rover a drive order through the mod's own calls, the second looks at
    /// the replay of the drive once it is committed.
    /// </summary>
    public class AwayDriveInGameTests
    {
        /// <summary>About 3 km on Kerbin: three corners of the mod's path, and outside the 2.4 km the
        /// mod keeps from the flown ship.</summary>
        private const double DriveDegrees = 0.29;
        /// <summary>The save lane PP-131 loads after the first cell, the rover's order in it.</summary>
        private const string OrderedSaveName = "pp131-ordered";
        private const double LastStretchMetres = 300.0;
        private const float BuildSeconds = 8f;
        private const int Looks = 40;
        private const int StandLooks = 5;
        private const double StandLimitMetres = 2.0;
        private const double HeightLimitMetres = 1.5;
        private const double NoseLimitDegrees = 15.0;
        private const double ArrivalLimitMetres = 50.0;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = "AwayDriveOrder", Scene = GameScenes.FLIGHT,
            Description = "BonVoyage: a drive order given to the flown rover through the mod's own route finder is noticed, so the visit that gave it is kept")]
        public void ADriveOrder_IsNoticed()
        {
            Vessel rover = FlightGlobals.ActiveVessel;
            object controller = RequireController(rover);
            Type type = controller.GetType();
            MethodInfo findRoute = AccessTools.Method(type, "FindRoute", new[] { typeof(double), typeof(double) });
            MethodInfo activate = AccessTools.Method(type, "Activate", new Type[0]);
            InGameAssert.IsTrue(findRoute != null && activate != null, "the mod's order calls are gone");

            var visit = new Recording
            {
                VesselPersistentId = rover.persistentId,
                RecordedVesselGuid = AnchorDetector.TryReadLiveVesselGuid(rover)
            };
            double before = Planetarium.GetUniversalTime();
            InGameAssert.IsFalse(BonVoyageBridge.OrderChangedSince(visit, before), "an order is reported before one was given");

            // The rover's RTGs may not feed four motors by the mod's sums; the cheat is on for its check only.
            bool endless = CheatOptions.InfiniteElectricity;
            bool found = false, started;
            double latitude = 0.0, longitude = 0.0;
            try
            {
                CheatOptions.InfiniteElectricity = true;
                for (int i = 0; i < 8 && !found; i++)
                {
                    // West first: open ground, away from the buildings.
                    double angle = Math.PI + i * Math.PI / 4.0;
                    latitude = rover.latitude + DriveDegrees * Math.Sin(angle);
                    longitude = rover.longitude + DriveDegrees * Math.Cos(angle);
                    found = (bool)findRoute.Invoke(controller, new object[] { latitude, longitude });
                }
                InGameAssert.IsTrue(found, "the mod finds no way in any direction");
                started = (bool)activate.Invoke(controller, new object[0]);
            }
            finally
            {
                CheatOptions.InfiniteElectricity = endless;
            }
            InGameAssert.IsTrue(started, "the mod refused the order");
            InGameAssert.IsTrue(BonVoyageBridge.OrderChangedSince(visit, before), "the order was not noticed");
            // The batch's end loads the state from before the cell; the lane goes on from this save.
            InGameAssert.IsFalse(string.IsNullOrEmpty(
                GamePersistence.SaveGame(OrderedSaveName, HighLogic.SaveFolder, SaveMode.OVERWRITE)), "the save with the order failed");
            ParsekLog.Info("TestRunner", string.Format(IC, "Drive ordered: pid={0} from lat={1:F4} lon={2:F4} to lat={3:F4} lon={4:F4}",
                rover.persistentId, rover.latitude, rover.longitude, latitude, longitude));
        }

        private static object RequireController(Vessel rover)
        {
            if (!BonVoyageBridge.Available) InGameAssert.Skip("BonVoyage is not installed");
            Type mod = AccessTools.TypeByName(BonVoyageBridge.ModTypeName);
            object instance = AccessTools.DeclaredProperty(mod, BonVoyageBridge.InstanceProperty).GetValue(null, null);
            var controllers = AccessTools.DeclaredField(mod, BonVoyageBridge.ControllersField).GetValue(instance) as IDictionary;
            if (rover == null || controllers == null || !controllers.Contains(rover.id))
                InGameAssert.Skip("the flown ship has no BonVoyage autopilot; needs a rover with one");
            return controllers[rover.id];
        }

        [InGameTest(Category = "AwayDriveReplay", Scene = GameScenes.FLIGHT,
            Description = "BonVoyage: the replay of a recorded drive rolls over the ground with its nose forward, ends where the rover stands and stays there until the visit")]
        public IEnumerator TheReplayOfADrive_RollsOverTheGround()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel rover = FlightGlobals.ActiveVessel;
            if (flight == null || rover == null || !FindDrive(rover, out Recording rec, out TrackSection drive))
            {
                InGameAssert.Skip("needs the flown rover to stand at the end of a committed drive");
                yield break;
            }
            CelestialBody body = rover.mainBody;
            TrajectoryPoint end = drive.frames[drive.frames.Count - 1];
            double arrival = Vector3d.Distance(rover.GetWorldPos3D(),
                body.GetWorldSurfacePosition(end.latitude, end.longitude, rover.altitude));
            double stretch = Stretch(body, drive, out double fromUT, out double toUT);

            // The flight's own answers: a replay built over several frames has no object to measure to,
            // and without them its distance is unknown, which hides it and stops the build.
            var engine = new GhostPlaybackEngine(flight.Positioner)
            {
                ResolvePlaybackDistanceOverride = flight.Positioner.ResolvePlaybackDistanceForEngine,
                ResolvePlaybackActiveVesselDistanceOverride = flight.Positioner.ResolvePlaybackActiveVesselDistanceForEngine
            };
            var rows = new IPlaybackTrajectory[] { rec };
            Vector3 nose = AwayDriveInsert.NoseAxis(rec.GhostVisualSnapshot, false);
            GameObject ghost = null;
            double worstHeight = 0.0, worstNose = 0.0, rolled = 0.0;
            int looks = 0;
            try
            {
                float started = Time.realtimeSinceStartup;
                while (!Shown(engine) && Time.realtimeSinceStartup - started < BuildSeconds)
                {
                    Frame(engine, rows, fromUT);
                    yield return null;
                }
                InGameAssert.IsTrue(Shown(engine), "the drive's replay was never drawn");
                ghost = engine.ghostStates[0].ghost;
                Vector3d last = Vector3d.zero;
                for (int i = 0; i <= Looks; i++)
                {
                    Frame(engine, rows, fromUT + (toUT - fromUT) * i / Looks);
                    // What the frame shows: the late update places every ghost once more.
                    yield return new WaitForEndOfFrame();
                    InGameAssert.IsTrue(Shown(engine), "the replay is gone in the middle of the drive");
                    Vector3d at = ghost.transform.position;
                    double latitude = body.GetLatitude(at), longitude = body.GetLongitude(at);
                    double height = body.GetAltitude(at) - body.TerrainAltitude(latitude, longitude, true);
                    worstHeight = Math.Max(worstHeight, Math.Abs(height - end.recordedGroundClearance));
                    Vector3d place = body.GetRelSurfacePosition(latitude, longitude, 0.0);
                    if (i > 0)
                    {
                        // Body-fixed axes: the floating origin may move between two frames.
                        Vector3d way = place - last;
                        Vector3d up = place.normalized;
                        way -= up * Vector3d.Dot(way, up);
                        Vector3d pointing = (Vector3d)(Quaternion.Inverse(body.bodyTransform.rotation)
                            * (ghost.transform.rotation * nose));
                        pointing -= up * Vector3d.Dot(pointing, up);
                        rolled += way.magnitude;
                        worstNose = Math.Max(worstNose, Vector3d.Angle(way, pointing));
                    }
                    last = place;
                    looks++;
                    yield return null;
                }
                // It stands there until the visit: no time in which the rover is gone.
                double standsUntil = StandsUntil(rec, drive);
                double moved = 0.0;
                for (int i = 1; i <= StandLooks; i++)
                {
                    Frame(engine, rows, Math.Min(standsUntil - 1e-3, drive.endUT + (standsUntil - drive.endUT) * i / StandLooks));
                    yield return new WaitForEndOfFrame();
                    InGameAssert.IsTrue(Shown(engine), "the replay is gone between the drive and the visit");
                    ghost = engine.ghostStates[0].ghost;
                    Vector3d at = ghost.transform.position;
                    moved = Math.Max(moved, Vector3d.Distance(
                        body.GetRelSurfacePosition(body.GetLatitude(at), body.GetLongitude(at), 0.0),
                        body.GetRelSurfacePosition(end.latitude, end.longitude, 0.0)));
                    yield return null;
                }
                ParsekLog.Info("TestRunner", string.Format(IC, "Drive stand: rec={0} fromUT={1:F1} untilUT={2:F1} stoodS={3:F0} looks={4} movedM={5:F2}",
                    rec.RecordingId, drive.endUT, standsUntil, standsUntil - drive.endUT, StandLooks, moved));
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "Drive replay: rec={0} points={1} looks={2} rolledM={3:F0} clearanceM={4:F2} worstHeightErrorM={5:F2} worstNoseErrorDeg={6:F1} arrivalOffM={7:F1}",
                    rec.RecordingId, drive.frames.Count, looks, rolled, end.recordedGroundClearance, worstHeight, worstNose, arrival));
                InGameAssert.IsTrue(rolled > stretch / 2.0, "the replay did not move");
                InGameAssert.IsLessThan(worstHeight, HeightLimitMetres, "the replay does not stay on the ground");
                InGameAssert.IsLessThan(worstNose, NoseLimitDegrees, "the replay does not drive nose first");
                InGameAssert.IsTrue(standsUntil - drive.endUT > 0.0, "nothing shows the rover between the drive and the visit");
                InGameAssert.IsLessThan(moved, StandLimitMetres, "the replay does not stand still after the drive");
                InGameAssert.IsLessThan(arrival, ArrivalLimitMetres, "the drive does not end where the rover stands");
            }
            finally
            {
                flight.Lane.ghostPosEntries.RemoveAll(e => e.ghost == ghost);
                engine.DestroyAllGhosts();
                engine.Dispose();
            }
        }

        // The committed drive that ends nearest to the flown rover, within a kilometre.
        private static bool FindDrive(Vessel rover, out Recording rec, out TrackSection drive)
        {
            rec = null;
            drive = default(TrackSection);
            foreach (Recording candidate in EffectiveState.ComputeERS())
                foreach (TrackSection section in candidate.TrackSections)
                {
                    if (section.environment != SegmentEnvironment.SurfaceMobile || section.source != TrackSectionSource.Background
                        || section.frames == null || section.frames.Count < 3) continue;
                    TrajectoryPoint end = section.frames[section.frames.Count - 1];
                    if (end.bodyName != rover.mainBody.name || double.IsNaN(end.recordedGroundClearance)
                        || Vector3d.Distance(rover.GetWorldPos3D(),
                            rover.mainBody.GetWorldSurfacePosition(end.latitude, end.longitude, end.altitude)) > 1000.0) continue;
                    rec = candidate;
                    drive = section;
                }
            return rec != null;
        }

        // Where the time after the drive ends: at the first section the visit sampled, or with the recording.
        private static double StandsUntil(Recording rec, TrackSection drive)
        {
            foreach (TrackSection section in rec.TrackSections)
                if (section.startUT >= drive.endUT && section.source != TrackSectionSource.Background)
                    return section.startUT;
            return rec.EndUT;
        }

        // The last LastStretchMetres of the drive, or its last leg when that is shorter: one direction. Its length.
        private static double Stretch(CelestialBody body, TrackSection drive, out double fromUT, out double toUT)
        {
            int last = drive.frames.Count - 1;
            while (last > 1 && Metres(body, drive.frames[last - 1], drive.frames[last]) < 1.0) last--;
            TrajectoryPoint a = drive.frames[last - 1], b = drive.frames[last];
            double leg = Metres(body, a, b);
            double part = Math.Min(1.0, LastStretchMetres / Math.Max(leg, 1.0));
            toUT = b.ut - 1e-3;
            fromUT = b.ut - (b.ut - a.ut) * part * 0.99;
            return leg * part;
        }

        private static double Metres(CelestialBody body, TrajectoryPoint a, TrajectoryPoint b)
            => Vector3d.Distance(body.GetRelSurfacePosition(a.latitude, a.longitude, 0.0),
                body.GetRelSurfacePosition(b.latitude, b.longitude, 0.0));

        private static bool Shown(GhostPlaybackEngine engine)
            => engine.ghostStates.TryGetValue(0, out GhostPlaybackState s) && s?.ghost != null && s.ghost.activeInHierarchy;

        private static void Frame(GhostPlaybackEngine engine, IPlaybackTrajectory[] rows, double ut)
        {
            var flags = new[]
            {
                new TrajectoryPlaybackFlags { recordingId = rows[0].RecordingId, chainEndUT = rows[0].EndUT, vesselPersistentId = 999131 }
            };
            engine.UpdatePlayback(rows, flags, new FrameContext
            {
                currentUT = ut, warpRate = 1f, warpRateIndex = 0,
                activeVesselPos = FlightGlobals.ActiveVessel.transform.position,
                protectedIndex = -1, protectedLoopCycleIndex = -1, autoLoopIntervalSeconds = 120.0,
            });
        }
    }
}
