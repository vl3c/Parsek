using System.Collections;
using System.Collections.Generic;
using KSP.UI.Screens;
using Parsek.InGameTests.Helpers;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof of when a leftover ends outside a recording (multiplayer R3E-13). Stock itself
    /// takes the vessel out each time: by its own destruction, by destroying the object as a scene
    /// unload does, and by the Tracking Station's delete. Each cell reads both halves from the save
    /// it runs in: a race save (RACE-10, RACE-11) and a single-player save (RACE-20).
    /// </summary>
    public class RaceVesselEndTests
    {
        private const string Tag = "RaceFactsInGame";
        private const double DeadlyAltitudeMeters = 5000.0;
        private const float StockKillTimeoutSeconds = 10f;

        [InGameTest(Category = "RaceFacts", Scene = GameScenes.FLIGHT,
            Description = "An unloaded committed vessel is put on an orbit deep in the atmosphere and stock "
                + "destroys it: a race save gets one VesselEnded row, a single-player save none.")]
        public IEnumerator ADestroyedLeftoverEndsInARaceOnly()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || !active.mainBody.atmosphere)
            {
                InGameAssert.Skip("requires an active vessel at a body with an atmosphere");
                yield break;
            }
            var leftover = new CommittedLeftoverFixture();
            try
            {
                IEnumerator create = leftover.Create(active, "Race leftover (destroyed)");
                while (create.MoveNext())
                    yield return create.Current;
                Vessel vessel = leftover.Vessel;
                double ut = Planetarium.GetUniversalTime();
                vessel.orbitDriver.orbit.UpdateFromOrbitAtUT(
                    CommittedLeftoverFixture.FarSideOrbit(vessel.mainBody, DeadlyAltitudeMeters, ut), ut, vessel.mainBody);
                float deadline = Time.realtimeSinceStartup + StockKillTimeoutSeconds;
                while (vessel.state != Vessel.State.DEAD && Time.realtimeSinceStartup < deadline)
                    yield return null;
                InGameAssert.IsTrue(vessel.state == Vessel.State.DEAD, "stock must destroy the vessel in the air");

                List<GameAction> rows = leftover.Rows(GameActionType.VesselEnded);
                Report("destroyed", leftover);
                InGameAssert.AreEqual(FactCapture.Armed ? 1 : 0, rows.Count, "VesselEnded rows");
                if (rows.Count == 1)
                {
                    InGameAssert.IsTrue(rows[0].EndCause == VesselEndCause.Destroyed, "the cause");
                    InGameAssert.IsTrue(rows[0].UT >= ut, "the row is dated at the loss");
                }
            }
            finally
            {
                leftover.Cleanup();
            }
        }

        [InGameTest(Category = "RaceFacts", Scene = GameScenes.FLIGHT,
            Description = "The object of a committed vessel is destroyed the way a scene unload destroys it: "
                + "no VesselEnded row in any save.")]
        public IEnumerator AnUnloadedLeftoverDoesNotEnd()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null)
            {
                InGameAssert.Skip("requires an active vessel");
                yield break;
            }
            var leftover = new CommittedLeftoverFixture();
            try
            {
                IEnumerator create = leftover.Create(active, "Race leftover (unloaded)");
                while (create.MoveNext())
                    yield return create.Current;
                Object.DestroyImmediate(leftover.Vessel.gameObject);
                yield return null;
                Report("unloaded", leftover);
                InGameAssert.AreEqual(0, leftover.Rows(GameActionType.VesselEnded).Count, "VesselEnded rows");
            }
            finally
            {
                leftover.Cleanup();
            }
        }

        [InGameTest(Category = "RaceFactsTrackingStation", Scene = GameScenes.TRACKSTATION,
            Description = "A committed vessel is deleted by the confirm of stock's Tracking Station delete: "
                + "one VesselTerminated row and no VesselEnded row, in a race and in single player.")]
        public IEnumerator ADeletedLeftoverGetsOneRow()
        {
            var station = Object.FindObjectOfType<SpaceTracking>();
            Vessel donor = FlightGlobals.Vessels.Find(v => v != null
                && VesselEndCaptureDecision.IsFlyableType(v.vesselType)
                && !GhostMapPresence.IsGhostOrDroneVessel(v.persistentId));
            if (station == null || donor == null)
            {
                InGameAssert.Skip("requires the Tracking Station and a vessel to copy");
                yield break;
            }
            var leftover = new CommittedLeftoverFixture();
            try
            {
                IEnumerator create = leftover.Create(donor, "Race leftover (deleted)");
                while (create.MoveNext())
                    yield return create.Current;
                Invoke(station, "buildVesselsList");
                station.SetVessel(leftover.Vessel, keepFocus: true);
                // Stock takes one selection per frame, and its delete makes one.
                yield return null;
                yield return null;
                Invoke(station, "OnVesselDeleteConfirm");
                yield return null;
                Report("deleted", leftover);
                InGameAssert.AreEqual(1, leftover.Rows(GameActionType.VesselTerminated).Count, "VesselTerminated rows");
                InGameAssert.AreEqual(0, leftover.Rows(GameActionType.VesselEnded).Count, "VesselEnded rows");
            }
            finally
            {
                leftover.Cleanup();
            }
        }

        private static void Invoke(SpaceTracking station, string method)
        {
            System.Reflection.MethodInfo target = HarmonyLib.AccessTools.Method(typeof(SpaceTracking), method);
            InGameAssert.IsNotNull(target, "SpaceTracking." + method);
            target.Invoke(station, null);
        }

        private static void Report(string how, CommittedLeftoverFixture leftover)
        {
            ParsekLog.Info("TestRunner", Tag + ": leftover " + how + " armed=" + (FactCapture.Armed ? "1" : "0")
                + " ended=" + leftover.Rows(GameActionType.VesselEnded).Count
                + " terminated=" + leftover.Rows(GameActionType.VesselTerminated).Count);
        }
    }
}
