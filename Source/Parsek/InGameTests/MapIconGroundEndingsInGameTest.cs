using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    // Map icons step 9 (todo MAP-ICON-GROUND-ENDINGS): a landed ghost keeps a map vessel, and the
    // player's navigation target on that map vessel moves to the real vessel the per-recording
    // end spawn creates. Over the real resolver, the real Placed create, the real FlightGlobals
    // target and the real SpawnHost.SpawnVesselOrChainTip (VesselSpawner.SpawnOrRecoverIfTooClose
    // underneath): a Landed EVA-kerbal recording ~200 m from the active vessel resolves Placed,
    // its map vessel is made the target, the end spawn runs, and the target is the spawned vessel.
    public class MapIconGroundEndingsInGameTest
    {
        private const string TestCrewName = "ParsekTestGroundEndingTarget";
        private const uint FakePid = 912641977u;

        [InGameTest(Category = "MapRender", Scene = GameScenes.FLIGHT,
            Description = "A landed ghost keeps a Placed map vessel, and a navigation target on it moves to the real vessel the per-recording end spawn creates")]
        public IEnumerator LandedGhost_TargetSurvivesThePerRecordingEndSpawn()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            ParsekFlight flight = ParsekFlight.Instance;
            if (active == null || active.mainBody == null || flight == null
                || HighLogic.CurrentGame?.CrewRoster == null)
            {
                InGameAssert.Skip("needs a FLIGHT scene with an active vessel, a body and ParsekFlight");
                yield break;
            }
            if (!active.LandedOrSplashed)
            {
                InGameAssert.Skip("needs a landed active vessel (the spawn lands a kerbal beside it)");
                yield break;
            }

            CelestialBody body = active.mainBody;
            System.Func<double> prevUTNow = GhostMapPresence.CurrentUTNow;
            List<Recording> prevRecordings = RecordingStore.CommittedRecordings != null
                ? new List<Recording>(RecordingStore.CommittedRecordings)
                : new List<Recording>();
            List<RecordingTree> prevTrees = RecordingStore.CommittedTrees != null
                ? new List<RecordingTree>(RecordingStore.CommittedTrees)
                : new List<RecordingTree>();
            ITargetable prevTarget = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;

            ProtoCrewMember kerbal = null;
            Vessel spawned = null;
            uint ghostPid = 0u;
            RecordingStore.ClearCommittedInternal();
            RecordingStore.ClearCommittedTreesInternal();
            GhostMapPresence.RemoveAllGhostVessels("ground-ending-test-start");
            try
            {
                kerbal = HighLogic.CurrentGame.CrewRoster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                kerbal.ChangeName(TestCrewName);
                kerbal.rosterStatus = ProtoCrewMember.RosterStatus.Available;

                double liveUT = Planetarium.GetUniversalTime();
                Recording rec = BuildLandedRecording(body, active, liveUT);
                RecordingStore.AddCommittedInternal(rec);
                int idx = RecordingStore.CommittedRecordings.Count - 1;

                // The landed ghost at its touchdown: inside its surface hold it resolves Placed.
                double holdUT = liveUT - 10.0;
                GhostMapPresence.CurrentUTNow = () => holdUT;
                int cached = -1;
                GhostMapPresence.TrackingStationGhostSource source = GhostMapPresence.ResolveMapPresenceGhostSource(
                    rec, false, false, holdUT, true, "ground-ending-ingame", ref cached,
                    out OrbitSegment _, out TrajectoryPoint point, out string skipReason,
                    recordingIndex: idx, allowPlacedSource: true);
                InGameAssert.IsTrue(source == GhostMapPresence.TrackingStationGhostSource.Placed,
                    "a landed ghost in its surface hold resolves Placed, was " + source + " (" + (skipReason ?? "-") + ")");
                Vessel ghost = GhostMapPresence.CreateGhostVesselFromSource(
                    idx, rec, GhostMapPresence.TrackingStationGhostSource.Placed,
                    default(OrbitSegment), point, holdUT, loopEpochShiftSeconds: 0.0);
                if (ghost == null)
                {
                    InGameAssert.Skip("the Placed ghost map vessel did not build in this context");
                    yield break;
                }
                ghostPid = ghost.persistentId;
                InGameAssert.IsTrue(ghost.vesselName.StartsWith(GhostMapPresence.GhostVesselNamePrefix,
                    System.StringComparison.Ordinal), "the landed ghost's map vessel carries the 'Ghost: ' name");

                FlightGlobals.fetch.SetVesselTarget(ghost);
                yield return null;
                Vessel targetBefore = FlightGlobals.fetch.VesselTarget != null
                    ? FlightGlobals.fetch.VesselTarget.GetVessel() : null;
                if (targetBefore == null || targetBefore.persistentId != ghostPid)
                {
                    InGameAssert.Skip("stock refused to target the ghost map vessel in this context");
                    yield break;
                }

                // The real per-recording end spawn.
                GhostMapPresence.CurrentUTNow = prevUTNow;
                flight.SpawnHost.SpawnVesselOrChainTip(rec, idx);
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                yield return null;

                InGameAssert.IsTrue(rec.VesselSpawned && rec.SpawnedVesselPersistentId != 0,
                    "the end spawn must create the landed kerbal");
                spawned = FlightRecorder.FindVesselByPid(rec.SpawnedVesselPersistentId);
                InGameAssert.IsNotNull(spawned, "the spawned vessel must be findable by its pid");
                Vessel targetAfter = FlightGlobals.fetch.VesselTarget != null
                    ? FlightGlobals.fetch.VesselTarget.GetVessel() : null;
                InGameAssert.IsTrue(targetAfter != null && targetAfter.persistentId == rec.SpawnedVesselPersistentId,
                    string.Format(CultureInfo.InvariantCulture,
                        "the navigation target must move from the ghost (pid={0}) to the spawned vessel (pid={1}), was {2}",
                        ghostPid, rec.SpawnedVesselPersistentId,
                        targetAfter != null ? targetAfter.persistentId.ToString(CultureInfo.InvariantCulture) : "(none)"));
                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "GroundEndingTarget: ghostPid={0} spawnedPid={1} source={2} targetMoved=True",
                    ghostPid, rec.SpawnedVesselPersistentId, source));
            }
            finally
            {
                GhostMapPresence.CurrentUTNow = prevUTNow;
                GhostMapPresence.RemoveAllGhostVessels("ground-ending-test-cleanup");
                if (spawned != null && spawned.protoVessel != null)
                {
                    try
                    {
                        ShipConstruction.RecoverVesselFromFlight(
                            spawned.protoVessel, HighLogic.CurrentGame.flightState, true);
                    }
                    catch (System.Exception ex)
                    {
                        ParsekLog.Warn("TestRunner", "GroundEndingTarget cleanup failed: " + ex.Message);
                    }
                }
                if (kerbal != null)
                {
                    try { HighLogic.CurrentGame.CrewRoster.Remove(kerbal); }
                    catch { /* best-effort */ }
                }
                if (FlightGlobals.fetch != null)
                {
                    Vessel prevVessel = prevTarget != null ? prevTarget.GetVessel() : null;
                    if (prevVessel != null && prevVessel.persistentId != 0u)
                        FlightGlobals.fetch.SetVesselTarget(prevTarget);
                    else
                        FlightGlobals.fetch.SetVesselTarget(null);
                }
                RecordingStore.ClearCommittedInternal();
                RecordingStore.ClearCommittedTreesInternal();
                for (int i = 0; i < prevRecordings.Count; i++)
                    RecordingStore.AddCommittedInternal(prevRecordings[i]);
                for (int i = 0; i < prevTrees.Count; i++)
                    RecordingStore.AddCommittedTreeInternal(prevTrees[i]);
            }
        }

        // A kerbal walking 20 samples north to a spot ~200 m from the active vessel, landed there,
        // its recording ending 30 s after touchdown (the surface hold).
        private static Recording BuildLandedRecording(CelestialBody body, Vessel active, double liveUT)
        {
            double latStepDeg = 10.0 / body.Radius * (180.0 / System.Math.PI);
            double baseLat = active.latitude + 10.0 * latStepDeg;
            double lon = active.longitude;
            double endLat = baseLat + 19 * latStepDeg;
            double endAlt = body.TerrainAltitude(endLat, lon) + 0.5;
            int bodyIndex = FlightGlobals.Bodies.IndexOf(body);
            ConfigNode snapshot = Helpers.InGameKerbalEvaSnapshot.Build(
                TestCrewName, endLat, lon, endAlt, bodyIndex < 0 ? 1 : bodyIndex, FakePid);
            var rec = new Recording
            {
                RecordingId = "ground-ending-" + System.Guid.NewGuid().ToString("N"),
                VesselName = TestCrewName,
                VesselPersistentId = FakePid,
                EvaCrewName = TestCrewName,
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Landed,
                PlaybackEnabled = true,
            };
            double ut0 = liveUT - 60.0;
            for (int i = 0; i < 20; i++)
            {
                double lat = baseLat + i * latStepDeg;
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = ut0 + i,
                    latitude = lat,
                    longitude = lon,
                    altitude = body.TerrainAltitude(lat, lon) + 0.5,
                    bodyName = body.name,
                    rotation = Quaternion.identity,
                    velocity = Vector3.zero,
                });
            }
            rec.ExplicitStartUT = ut0;
            rec.ExplicitEndUT = liveUT;
            rec.MarkFilesDirty();
            return rec;
        }
    }
}
