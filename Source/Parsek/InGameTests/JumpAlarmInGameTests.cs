using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using KSP.UI.Screens;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live checks for the rule that a time jump stops at an alarm (flight recorder design
    /// 14.6.1): real alarms of stock's Alarm Clock, the real entries a player's button runs, and
    /// stock itself rings the alarm afterwards. One category per scene and host; a cell that does
    /// not find its lane's injected recording skips, so a batch in a player's game moves no clock.
    /// <list type="bullet">
    /// <item><c>JumpAlarmOrbit</c> (lane H81, <c>eva2-lko-crewed</c> + <c>spawn-room</c>).</item>
    /// <item><c>JumpAlarmStation</c> (lane RSC-16, <c>eva2-lko-crewed</c> + <c>station-raised</c>).</item>
    /// <item><c>JumpAlarmLanded</c> (lane H82, <c>gloops-airshow</c> + <c>spawn-control-target</c>).</item>
    /// <item><c>JumpAlarmTrackingStation</c> (lane H83) and <c>JumpAlarmSpaceCenter</c> (lane H84),
    /// both <c>eva2-lko-crewed</c> + <c>leaves-departure</c>.</item>
    /// </list>
    /// </summary>
    public class JumpAlarmInGameTests
    {
        private const string Tag = "JumpAlarmTest";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const string OrbitTargetId = "srm-target-rec";
        private const string RaisedStationId = "rsc7-station-tip";
        private const string LandedTargetName = "Spawn Control Target";
        private const string StationTargetId = "ldp-target-rec";

        /// <summary>The clock runs on between the jump and the reading of it.</summary>
        private const double ClockToleranceSeconds = 0.5;
        private const float CandidateWaitSeconds = 20f;
        private const float RingWaitSeconds = 20f;
        private const float SpawnWaitSeconds = 30f;

        // ---------- flight, in orbit ----------

        [InGameTest(Category = "JumpAlarmOrbit", Scene = GameScenes.FLIGHT,
            Description = "A Real Spawn Control Warp in orbit with an alarm on the way ends beside the replay ship just before it rings, and the next Warp makes the ship real")]
        public IEnumerator OrbitWarp_StopsAtTheAlarm_ThenTheNextWarpSpawns()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || !GhostMapPresence.TryGetCommittedRecordingById(
                    OrbitTargetId, out int index, out Recording rec))
            {
                InGameAssert.Skip("needs the recording " + OrbitTargetId + " (preset spawn-room)");
                yield break;
            }
            yield return WaitForCandidate(flight, index);
            double t0 = Planetarium.GetUniversalTime();
            const double alarmLead = 15.0;
            InGameAssert.IsTrue(t0 + alarmLead + 10.0 < rec.EndUT, string.Format(IC,
                "the lane reached the cell too late: ut={0:F1} end={1:F1}", t0, rec.EndUT));

            Vessel active = FlightGlobals.ActiveVessel;
            double distanceBefore = GhostDistance(flight, active);
            var alarms = new List<AlarmTypeBase>();
            try
            {
                AlarmTypeBase alarm = AddAlarm(alarms, "orbit stop", t0 + alarmLead, AlarmActions.WarpEnum.KillWarp);
                flight.WarpToRecordingEnd(index);
                double landed = Planetarium.GetUniversalTime();
                AssertStoppedBefore(alarm, landed);
                yield return WaitForRing(alarm);
                yield return new WaitForFixedUpdate();

                double distanceAtAlarm = GhostDistance(flight, active);
                bool spawnedAtStop = rec.SpawnedVesselPersistentId != 0;
                flight.WarpToRecordingEnd(index);
                double landedAgain = Planetarium.GetUniversalTime();
                yield return WaitForSpawn(rec);
                uint pid = rec.SpawnedVesselPersistentId;

                ParsekLog.Info(Tag, string.Format(IC,
                    "cell=orbit from={0:F1} alarm={1:F1} stoppedAt={2:F1} distanceBefore={3:F1}m distanceAtAlarm={4:F1}m "
                    + "spawnedAtStop={5} secondWarpTo={6:F1} end={7:F1} spawned={8}",
                    t0, alarm.ut, landed, distanceBefore, distanceAtAlarm, spawnedAtStop,
                    landedAgain, rec.EndUT, pid != 0));
                InGameAssert.IsFalse(spawnedAtStop, "the replay ship became real at the alarm, before its recording ends");
                InGameAssert.IsTrue(Math.Abs(distanceAtAlarm - distanceBefore) < 5.0, string.Format(IC,
                    "the player's ship is not beside the replay ship after the stop: {0:F1} m before, {1:F1} m after",
                    distanceBefore, distanceAtAlarm));
                InGameAssert.IsTrue(Math.Abs(landedAgain - rec.EndUT) < ClockToleranceSeconds, string.Format(IC,
                    "the second Warp must reach the recording's end: ut={0:F1} end={1:F1}", landedAgain, rec.EndUT));
                InGameAssert.IsTrue(pid != 0, "the replay ship must be real after the second Warp");
            }
            finally
            {
                RemoveAlarms(alarms);
            }
        }

        [InGameTest(Category = "JumpAlarmStation", Scene = GameScenes.FLIGHT,
            Description = "Beside a station that a later flight raises, a Warp to its departure ends beside its replay just before an alarm on the way, the next one reaches the departure's lead although an alarm rings between the two, and nothing becomes real")]
        public IEnumerator DepartureWarp_StopsAtTheAlarm_ThenGoesOnToTheDeparture()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || !GhostMapPresence.TryGetCommittedRecordingById(
                    RaisedStationId, out int index, out Recording rec))
            {
                InGameAssert.Skip("needs the recording " + RaisedStationId + " (preset station-raised)");
                yield break;
            }
            yield return WaitForCandidate(flight, index);
            NearbySpawnCandidate row = flight.NearbySpawnCandidates.Find(c => c.recordingIndex == index);
            InGameAssert.IsTrue(row.willDepart, "the station's later flight raises it, so the row must read Leaves");
            double lead = row.departureUT - JumpLead.Seconds;
            double t0 = Planetarium.GetUniversalTime();
            const double alarmLead = 30.0;
            InGameAssert.IsTrue(t0 + alarmLead + 30.0 < lead, string.Format(IC,
                "the lane reached the cell too late: ut={0:F1} departure={1:F1}", t0, row.departureUT));

            Vessel active = FlightGlobals.ActiveVessel;
            double distanceBefore = Vector3d.Distance(DrawnStation(flight, index), active.CoMD);
            var alarms = new List<AlarmTypeBase>();
            try
            {
                AlarmTypeBase onTheWay = AddAlarm(alarms, "station stop", t0 + alarmLead, AlarmActions.WarpEnum.KillWarp);
                // Between the Warp's end and the burn: no part of the jump.
                AlarmTypeBase atTheEnd = AddAlarm(alarms, "station burn", lead + 8.0, AlarmActions.WarpEnum.KillWarp);
                flight.WarpToDeparture(index, row.departureUT, row.drawnKey);
                double landed = Planetarium.GetUniversalTime();
                AssertStoppedBefore(onTheWay, landed);
                yield return WaitForRing(onTheWay);
                // Two new scans: the station waits for its later flight now, so its row names another replay.
                int scan = flight.ProximityCheckGeneration;
                float settled = Time.realtimeSinceStartup + CandidateWaitSeconds;
                while ((active.packed || flight.ProximityCheckGeneration < scan + 2) && Time.realtimeSinceStartup < settled)
                    yield return null;
                yield return WaitForCandidate(flight, index);
                yield return new WaitForFixedUpdate();
                double distanceAtAlarm = Vector3d.Distance(DrawnStation(flight, index), active.CoMD);
                NearbySpawnCandidate again = flight.NearbySpawnCandidates.Find(c => c.recordingIndex == index);
                flight.WarpToDeparture(index, again.departureUT, again.drawnKey);
                double landedAgain = Planetarium.GetUniversalTime();
                bool rangInTheJump = atTheEnd.Triggered;
                yield return WaitForRing(atTheEnd);
                yield return new WaitForFixedUpdate();
                double distanceAtDeparture = Vector3d.Distance(DrawnStation(flight, index), active.CoMD);

                ParsekLog.Info(Tag, string.Format(IC,
                    "cell=station from={0:F1} alarm={1:F1} stoppedAt={2:F1} secondWarpTo={3:F1} lead={4:F1} departure={5:F1}/{6:F1} "
                    + "distanceBefore={7:F1}m distanceAtAlarm={8:F1}m distanceAtDeparture={9:F1}m spawned={10}",
                    t0, onTheWay.ut, landed, landedAgain, lead, row.departureUT, again.departureUT,
                    distanceBefore, distanceAtAlarm, distanceAtDeparture, rec.SpawnedVesselPersistentId != 0));
                InGameAssert.IsTrue(again.willDepart && Math.Abs(again.departureUT - row.departureUT) < 0.01,
                    "the departure must be the same after the stop at the alarm");
                InGameAssert.IsTrue(Math.Abs(landedAgain - lead) < ClockToleranceSeconds, string.Format(IC,
                    "the second Warp must reach the departure's lead: ut={0:F1} lead={1:F1}", landedAgain, lead));
                InGameAssert.IsFalse(rangInTheJump, "an alarm after the jump's end must ring by itself");
                InGameAssert.IsTrue(Math.Abs(distanceAtAlarm - distanceBefore) < 5.0
                    && Math.Abs(distanceAtDeparture - distanceBefore) < 8.0, string.Format(IC,
                    "the player's ship is not beside the replay: {0:F1} m before, {1:F1} m at the alarm, {2:F1} m at the departure",
                    distanceBefore, distanceAtAlarm, distanceAtDeparture));
                InGameAssert.IsTrue(rec.SpawnedVesselPersistentId == 0, "the station became real before it left");
            }
            finally
            {
                RemoveAlarms(alarms);
            }
        }

        private static Vector3d DrawnStation(ParsekFlight flight, int index)
        {
            foreach (NearbySpawnCandidate c in flight.NearbySpawnCandidates)
            {
                if (c.recordingIndex != index)
                    continue;
                Vector3d? at = flight.SpawnHost.TryGetDrawnGhostWorldPosition(c.drawnKey);
                if (at.HasValue)
                    return at.Value;
            }
            // Between two scans the station's next flight may have taken over from the one listed.
            Vector3d? tip = flight.SpawnHost.TryGetDrawnGhostWorldPosition(RaisedStationId);
            InGameAssert.IsTrue(tip.HasValue, "the station's replay must be drawn");
            return tip.Value;
        }

        // ---------- flight, on the ground ----------

        [InGameTest(Category = "JumpAlarmLanded", Scene = GameScenes.FLIGHT,
            Description = "On the ground a Warp and a Fast-Forward end just before an alarm that stops warp or pauses the game, run past one that does nothing, and the last Warp makes the ship real")]
        public IEnumerator LandedJumps_StopAtTheAlarmsThatStopAWarp()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            int index = -1;
            Recording rec = null;
            float deadline = Time.realtimeSinceStartup + CandidateWaitSeconds;
            while (flight != null && index < 0 && Time.realtimeSinceStartup < deadline)
            {
                foreach (NearbySpawnCandidate c in flight.NearbySpawnCandidates)
                    if (c.vesselName == LandedTargetName
                        && GhostMapPresence.TryGetCommittedRecordingById(c.recordingId, out index, out rec))
                        break;
                yield return null;
            }
            if (index < 0 || rec == null)
            {
                InGameAssert.Skip("needs a nearby replay of '" + LandedTargetName + "' (preset spawn-control-target)");
                yield break;
            }

            double t0 = Planetarium.GetUniversalTime();
            InGameAssert.IsTrue(t0 + 45.0 < rec.EndUT, string.Format(IC,
                "the lane reached the cell too late: ut={0:F1} end={1:F1}", t0, rec.EndUT));
            Vessel active = FlightGlobals.ActiveVessel;
            double lat = active.latitude, lon = active.longitude;
            var alarms = new List<AlarmTypeBase>();
            try
            {
                // Past an alarm set to do nothing, up to the one that stops warp.
                AlarmTypeBase quiet = AddAlarm(alarms, "landed nothing", t0 + 8.0, AlarmActions.WarpEnum.DoNothing);
                AlarmTypeBase stop = AddAlarm(alarms, "landed stop", t0 + 18.0, AlarmActions.WarpEnum.KillWarp);
                flight.WarpToRecordingEnd(index);
                double landed = Planetarium.GetUniversalTime();
                AssertStoppedBefore(stop, landed);
                bool spawnedAtStop = rec.SpawnedVesselPersistentId != 0;
                yield return WaitForRing(stop);
                InGameAssert.IsTrue(quiet.Triggered, "the alarm set to do nothing must have rung too");
                double moved = Vector3d.Distance(
                    active.mainBody.GetWorldSurfacePosition(lat, lon, 0.0),
                    active.mainBody.GetWorldSurfacePosition(active.latitude, active.longitude, 0.0));

                // A Fast-Forward up to one that pauses the game: stock pauses, one second later.
                double t1 = Planetarium.GetUniversalTime();
                AlarmTypeBase pause = AddAlarm(alarms, "landed pause", t1 + 8.0, AlarmActions.WarpEnum.PauseGame);
                flight.FastForwardToEventUT(
                    t1 + 15.0 + RecordingStore.RewindToLaunchLeadTimeSeconds, "jump alarm test");
                double landedPause = Planetarium.GetUniversalTime();
                AssertStoppedBefore(pause, landedPause);
                yield return WaitForRing(pause);
                bool paused = FlightDriver.Pause;
                RemoveAlarms(alarms);
                yield return new WaitForSecondsRealtime(0.5f);

                // No alarm left: all the way, and the ship becomes real.
                flight.WarpToRecordingEnd(index);
                double landedEnd = Planetarium.GetUniversalTime();
                yield return WaitForSpawn(rec);
                uint pid = rec.SpawnedVesselPersistentId;

                ParsekLog.Info(Tag, string.Format(IC,
                    "cell=landed from={0:F1} quietAlarm={1:F1} alarm={2:F1} stoppedAt={3:F1} moved={4:F1}m spawnedAtStop={5} "
                    + "pauseAlarm={6:F1} pauseStoppedAt={7:F1} paused={8} lastWarpTo={9:F1} end={10:F1} spawned={11}",
                    t0, quiet.ut, stop.ut, landed, moved, spawnedAtStop,
                    pause.ut, landedPause, paused, landedEnd, rec.EndUT, pid != 0));
                InGameAssert.IsFalse(spawnedAtStop, "the replay ship became real at the alarm, before its recording ends");
                InGameAssert.IsTrue(moved < 1.0, string.Format(IC, "the ship on the ground moved {0:F1} m", moved));
                InGameAssert.IsTrue(paused, "stock must pause the game when the second alarm rings");
                InGameAssert.IsTrue(Math.Abs(landedEnd - rec.EndUT) < ClockToleranceSeconds, string.Format(IC,
                    "the last Warp must reach the recording's end: ut={0:F1} end={1:F1}", landedEnd, rec.EndUT));
                InGameAssert.IsTrue(pid != 0, "the replay ship must be real after the last Warp");
            }
            finally
            {
                RemoveAlarms(alarms);
            }
        }

        // ---------- the Space Center ----------

        [InGameTest(Category = "JumpAlarmSpaceCenter", Scene = GameScenes.SPACECENTER,
            Description = "A Warp to Time at the Space Center runs past an alarm that does nothing, ends just before one that stops warp, and goes on when asked again")]
        public IEnumerator WarpToTime_StopsAtTheAlarm_ThenGoesOn()
        {
            if (!GhostMapPresence.TryGetCommittedRecordingById(StationTargetId, out _, out Recording rec))
            {
                InGameAssert.Skip("needs the recording " + StationTargetId + " (preset leaves-departure)");
                yield break;
            }
            double t0 = Planetarium.GetUniversalTime();
            double target = t0 + 200.0;
            InGameAssert.IsTrue(target + 300.0 < rec.EndUT, "the replay must run past the target");
            var alarms = new List<AlarmTypeBase>();
            try
            {
                AddAlarm(alarms, "ksc nothing", t0 + 50.0, AlarmActions.WarpEnum.DoNothing);
                AlarmTypeBase alarm = AddAlarm(alarms, "ksc stop", t0 + 100.0, AlarmActions.WarpEnum.KillWarp);
                WarpToTimeController.JumpForward("Warp to Time", target);
                double landed = Planetarium.GetUniversalTime();
                AssertStoppedBefore(alarm, landed);
                yield return WaitForRing(alarm);
                WarpToTimeController.JumpForward("Warp to Time", target);
                double landedAgain = Planetarium.GetUniversalTime();
                ParsekLog.Info(Tag, string.Format(IC,
                    "cell=space-center from={0:F1} alarm={1:F1} stoppedAt={2:F1} secondWarpTo={3:F1} target={4:F1}",
                    t0, alarm.ut, landed, landedAgain, target));
                InGameAssert.IsTrue(Math.Abs(landedAgain - target) < ClockToleranceSeconds, string.Format(IC,
                    "the second warp must reach its target: ut={0:F1} target={1:F1}", landedAgain, target));
            }
            finally
            {
                RemoveAlarms(alarms);
            }
        }

        // ---------- the Tracking Station ----------

        [InGameTest(Category = "JumpAlarmTrackingStation", Scene = GameScenes.TRACKSTATION,
            Description = "Warp to Spawn with an alarm before the spawn ends just before it with no ship made and the replay still selected; pressed again it makes the ship real")]
        public IEnumerator WarpToSpawn_StopsAtTheAlarm_ThenSpawns()
        {
            var host = UnityEngine.Object.FindObjectOfType<ParsekTrackingStation>();
            var tracking = UnityEngine.Object.FindObjectOfType<SpaceTracking>();
            if (host == null || tracking == null || !GhostMapPresence.TryGetCommittedRecordingById(
                    StationTargetId, out int index, out Recording rec))
            {
                InGameAssert.Skip("needs the recording " + StationTargetId + " (preset leaves-departure)");
                yield break;
            }
            Vessel ghost = null;
            float deadline = Time.realtimeSinceStartup + CandidateWaitSeconds;
            while (ghost == null && Time.realtimeSinceStartup < deadline)
            {
                uint ghostPid = GhostMapPresence.GetGhostVesselPidForRecording(index);
                if (ghostPid != 0)
                    ghost = FlightGlobals.Vessels.Find(v => v != null && v.persistentId == ghostPid);
                yield return null;
            }
            InGameAssert.IsNotNull(ghost, "the running replay must have a Tracking Station ghost");

            var alarms = new List<AlarmTypeBase>();
            try
            {
                AccessTools.Method(typeof(SpaceTracking), "onVesselIconClick").Invoke(tracking, new object[] { ghost });
                yield return null;
                InGameAssert.IsTrue(GhostTrackingStationSelection.HasSelectedGhost, "a click must select the ghost");

                double t0 = Planetarium.GetUniversalTime();
                AlarmTypeBase alarm = AddAlarm(alarms, "station stop", t0 + 60.0, AlarmActions.WarpEnum.KillWarp);
                PressWarpToSpawn(host);
                double landed = Planetarium.GetUniversalTime();
                AssertStoppedBefore(alarm, landed);
                bool spawnedAtStop = rec.SpawnedVesselPersistentId != 0;
                yield return WaitForRing(alarm);
                bool stillSelected = GhostTrackingStationSelection.HasSelectedGhost;
                InGameAssert.IsTrue(stillSelected, "the replay must stay selected after the stop, for the next press");

                PressWarpToSpawn(host);
                double landedAgain = Planetarium.GetUniversalTime();
                yield return WaitForSpawn(rec);
                uint pid = rec.SpawnedVesselPersistentId;
                ParsekLog.Info(Tag, string.Format(IC,
                    "cell=tracking-station from={0:F1} alarm={1:F1} stoppedAt={2:F1} spawnedAtStop={3} stillSelected={4} "
                    + "secondWarpTo={5:F1} end={6:F1} spawned={7}",
                    t0, alarm.ut, landed, spawnedAtStop, stillSelected, landedAgain, rec.EndUT, pid != 0));
                InGameAssert.IsFalse(spawnedAtStop, "Warp to Spawn made the ship real at the alarm");
                InGameAssert.IsTrue(Math.Abs(landedAgain - rec.EndUT) < ClockToleranceSeconds, string.Format(IC,
                    "the second press must reach the spawn: ut={0:F1} end={1:F1}", landedAgain, rec.EndUT));
                InGameAssert.IsTrue(pid != 0, "the ship must be real after the second press");
            }
            finally
            {
                RemoveAlarms(alarms);
            }
        }

        // ---------- shared ----------

        /// <summary>An alarm as the player's own window adds it: with a message, deleted once closed.</summary>
        internal static AlarmTypeBase AddAlarm(
            List<AlarmTypeBase> added, string title, double ut, AlarmActions.WarpEnum warp)
        {
            var alarm = new AlarmTypeRaw
            {
                title = title,
                description = "Parsek jump alarm test",
                ut = ut,
                actions = new AlarmActions(warp, AlarmActions.MessageEnum.Yes, false, true),
            };
            InGameAssert.IsTrue(AlarmClockScenario.AddAlarm(alarm), "stock refused the alarm '" + title + "'");
            added.Add(alarm);
            return alarm;
        }

        /// <summary>Closes the messages, as the player's Close button does, and drops alarms that
        /// have not rung.</summary>
        internal static void RemoveAlarms(List<AlarmTypeBase> alarms)
        {
            foreach (AlarmTypeBase alarm in alarms)
            {
                var dialog = Traverse.Create(alarm).Field("dialogObject").GetValue<AlarmClockMessageDialog>();
                if (dialog != null)
                    AccessTools.Method(typeof(AlarmClockMessageDialog), "OnClose").Invoke(dialog, null);
                if (AlarmClockScenario.Instance != null && AlarmClockScenario.Instance.alarms.ContainsKey(alarm.Id))
                    AlarmClockScenario.DeleteAlarm(alarm.Id);
            }
            alarms.Clear();
            if (FlightDriver.Pause)
                FlightDriver.SetPause(false);
        }

        private static void AssertStoppedBefore(AlarmTypeBase alarm, double ut)
        {
            double expected = alarm.ut - JumpAlarmStop.LeadSeconds;
            InGameAssert.IsTrue(Math.Abs(ut - expected) < ClockToleranceSeconds, string.Format(IC,
                "the jump must end just before the alarm '{0}': ut={1:F2} expected={2:F2}", alarm.title, ut, expected));
            InGameAssert.IsFalse(alarm.Triggered, "the alarm must ring by itself after the jump, not in it");
        }

        private static IEnumerator WaitForRing(AlarmTypeBase alarm)
        {
            float deadline = Time.realtimeSinceStartup + RingWaitSeconds;
            while (!alarm.Triggered && Time.realtimeSinceStartup < deadline)
                yield return null;
            InGameAssert.IsTrue(alarm.Triggered, "stock did not ring the alarm '" + alarm.title + "' after the jump");
            yield return null;
        }

        private static IEnumerator WaitForSpawn(Recording rec)
        {
            float deadline = Time.realtimeSinceStartup + SpawnWaitSeconds;
            while (rec.SpawnedVesselPersistentId == 0 && Time.realtimeSinceStartup < deadline)
                yield return null;
        }

        private static IEnumerator WaitForCandidate(ParsekFlight flight, int index)
        {
            float deadline = Time.realtimeSinceStartup + CandidateWaitSeconds;
            while (!flight.NearbySpawnCandidates.Exists(c => c.recordingIndex == index)
                   && Time.realtimeSinceStartup < deadline)
                yield return null;
            InGameAssert.IsTrue(flight.NearbySpawnCandidates.Exists(c => c.recordingIndex == index),
                "Real Spawn Control never listed the replay ship");
        }

        private static double GhostDistance(ParsekFlight flight, Vessel active)
        {
            Vector3d? ghost = flight.SpawnHost.TryGetDrawnGhostWorldPosition(OrbitTargetId);
            InGameAssert.IsTrue(ghost.HasValue, "the replay ship must be drawn");
            return Vector3d.Distance(ghost.Value, active.CoMD);
        }

        private static void PressWarpToSpawn(ParsekTrackingStation host)
        {
            AccessTools.Method(typeof(ParsekTrackingStation), "MaterializeSelectedGhost").Invoke(host,
                new object[] { GhostTrackingStationSelection.SelectedGhost, Planetarium.GetUniversalTime() });
        }
    }
}
