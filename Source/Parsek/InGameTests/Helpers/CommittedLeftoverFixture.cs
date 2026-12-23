using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek.InGameTests.Helpers
{
    /// <summary>
    /// A leftover for the race-facts cells (multiplayer R3E-13): an uncrewed copy of a vessel of the
    /// save on a high parking orbit, unloaded, with a committed recording of it that ended a few
    /// seconds ago. <see cref="Cleanup"/> takes out the copy, the recording, its ledger rows and the event of its loss.
    /// </summary>
    internal sealed class CommittedLeftoverFixture
    {
        private const double ParkingAltitudeMeters = 250000.0;
        private const float SettleTimeoutSeconds = 10f;

        internal Vessel Vessel;
        internal Recording Recording;

        /// <summary>Leaves <see cref="Vessel"/> null when the copy never came up: the test fails on it.</summary>
        internal IEnumerator Create(Vessel donor, string name)
        {
            ConfigNode node = FlightRecorder.TryBackupSnapshot(donor);
            InGameAssert.IsNotNull(node, "a snapshot of '" + donor.vesselName + "'");
            foreach (ConfigNode part in node.GetNodes("PART"))
                part.RemoveValues("crew");
            CelestialBody body = donor.mainBody;
            double ut = Planetarium.GetUniversalTime();
            var velocity = new Vector3d(Math.Sqrt(body.gravParameter / (body.Radius + ParkingAltitudeMeters)), 0, 0);
            uint pid = VesselSpawner.SpawnAtPosition(node, body, 0, 0, ParkingAltitudeMeters, velocity, ut,
                terminalState: TerminalState.Orbiting, orbitOverride: FarSideOrbit(body, ParkingAltitudeMeters, ut));
            InGameAssert.IsTrue(pid != 0, "the copy must spawn");
            float deadline = Time.realtimeSinceStartup + SettleTimeoutSeconds;
            Vessel found = null;
            // The map object names its vessel only from its own Start, a frame after the spawn: selecting the
            // copy before that breaks inside stock's PlanetariumCamera.SetTarget.
            while (Time.realtimeSinceStartup < deadline
                && !(FlightGlobals.FindVessel(pid, out found) && found != null && !found.loaded && IsOnTheMap(found)))
                yield return null;
            InGameAssert.IsTrue(found != null && !found.loaded && IsOnTheMap(found),
                "the copy must stand in the world unloaded, with its map object started");
            Vessel = found;

            string guid = found.id.ToString("N");
            double now = Planetarium.GetUniversalTime();
            Recording = new Recording
            {
                RecordingId = "race-leftover-" + guid,
                VesselName = name,
                VesselPersistentId = found.persistentId,
                RecordedVesselGuid = guid,
                TerminalStateValue = TerminalState.Orbiting,
                ExplicitStartUT = now - 10.0,
                ExplicitEndUT = now - 5.0,
            };
            RecordingStore.AddRecordingWithTreeForTesting(Recording, name);
        }

        private static bool IsOnTheMap(Vessel vessel)
            => vessel.mapObject != null && vessel.mapObject.vessel != null;

        /// <summary>A circular orbit on the far side of the body from the launch site's meridian.</summary>
        internal static Orbit FarSideOrbit(CelestialBody body, double altitude, double ut)
        {
            var orbit = new Orbit(0, 0, body.Radius + altitude, 0, 180, Math.PI, ut, body);
            orbit.Init();
            orbit.UpdateFromUT(ut);
            return orbit;
        }

        internal List<GameAction> Rows(GameActionType type)
        {
            var rows = new List<GameAction>();
            foreach (GameAction row in EffectiveState.ComputeELS())
                if (row.Type == type && row.RecordingId == Recording.RecordingId)
                    rows.Add(row);
            return rows;
        }

        /// <summary>Main's own record of the loss: its row (a direct one keeps its event too), or the
        /// event a running flight holds until it is committed.</summary>
        internal int LossesMainFiled()
        {
            int count = 0;
            foreach (GameAction row in EffectiveState.ComputeELS())
                if (RecoveredRecordingEvidence.IsVesselDestroyedRow(row, Recording.RecordingId))
                    count++;
            if (count > 0)
                return count;
            foreach (GameStateEvent evt in GameStateStore.Events)
                if (IsLossEvent(evt))
                    count++;
            return count;
        }

        private bool IsLossEvent(GameStateEvent evt)
            => evt.eventType == GameStateEventType.VesselDestroyed && evt.key == Recording.RecordingId;

        /// <summary>The map camera hangs on what it looks at, and goes with it when that is destroyed.</summary>
        private static void TakeMapCameraOff(Vessel vessel)
        {
            PlanetariumCamera camera = PlanetariumCamera.fetch;
            if (camera != null && vessel.mapObject != null && camera.target == vessel.mapObject)
                camera.SetTarget(vessel.mainBody.MapObject);
        }

        internal void Cleanup()
        {
            if (Recording != null)
            {
                RecordingStore.RemoveCommittedTreeById(Recording.TreeId, "race-leftover-cleanup");
                Ledger.RemoveWhere(row => row.RecordingId == Recording.RecordingId
                    || RecoveredRecordingEvidence.IsVesselDestroyedRow(row, Recording.RecordingId),
                    "race-leftover-cleanup");
                foreach (GameStateEvent evt in new List<GameStateEvent>(GameStateStore.Events))
                    if (IsLossEvent(evt))
                        GameStateStore.RemoveEvent(evt);
            }
            if (Vessel != null && Vessel.state != Vessel.State.DEAD)
            {
                TakeMapCameraOff(Vessel);
                Vessel.Die();
            }
        }
    }
}
