using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A Real Spawn Control Warp that an alarm ends while the replay ship uses its RCS, as in a docking (flight
    /// recorder design 14.6.1): no recorded coast covers that moment, and the two places recorded around it stand in.
    /// The lane's replay only coasts, so the cell gives it, in memory and for the one press, a stretch of RCS flight
    /// along its own orbit: the orbit is then the truth the player's place is held to. Lane RSC-22
    /// (<c>eva2-lko-crewed</c> + <c>spawn-room</c>); skips without the lane's recording.
    /// </summary>
    public class JumpAlarmDockingInGameTests
    {
        private const string Tag = "JumpAlarmTest";
        private const string TargetId = "srm-target-rec";
        private const double AlarmLead = 15.0;
        private const double HalfStretchSeconds = 4.0;
        private const double SampleSeconds = 0.5;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = "JumpAlarmDocking", Scene = GameScenes.FLIGHT,
            Description = "A Real Spawn Control Warp that an alarm ends while the replay ship uses its RCS keeps the player beside it")]
        public IEnumerator OrbitWarp_StopsAtAnAlarmWhileTheReplayShipUsesItsRcs()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || !GhostMapPresence.TryGetCommittedRecordingById(TargetId, out int index, out Recording rec))
            {
                InGameAssert.Skip("needs the recording " + TargetId + " (preset spawn-room)");
                yield break;
            }
            float deadline = Time.realtimeSinceStartup + 20f;
            while (!flight.NearbySpawnCandidates.Exists(c => c.recordingIndex == index) && Time.realtimeSinceStartup < deadline)
                yield return null;
            yield return new WaitForFixedUpdate();

            double t0 = Planetarium.GetUniversalTime();
            InGameAssert.IsTrue(t0 + AlarmLead + 10.0 < rec.EndUT, string.Format(IC,
                "the lane reached the cell too late: ut={0:F1} end={1:F1}", t0, rec.EndUT));
            OrbitSegment coast = rec.OrbitSegments[0];
            CelestialBody body = FlightGlobals.ActiveVessel.mainBody;
            double stopUT = t0 + AlarmLead - JumpAlarmStop.LeadSeconds;
            List<OrbitSegment> coasts = rec.OrbitSegments;
            List<TrackSection> sections = rec.TrackSections;
            var alarms = new List<AlarmTypeBase>();
            try
            {
                OrbitSegment before = coast, after = coast;
                before.endUT = stopUT - HalfStretchSeconds;
                after.startUT = stopUT + HalfStretchSeconds;
                rec.OrbitSegments = new List<OrbitSegment> { before, after };
                rec.TrackSections = new List<TrackSection> { RcsStretch(coast, body, before.endUT, after.startUT, t0) };
                string coastReason = null;
                InGameAssert.IsFalse(TimeJumpReference.TryResolveReadyT0(
                        rec, stopUT, t0, true, out _, out _, out _, out coastReason),
                    "the stop must lie in no recorded coast, or the cell proves nothing");

                double distanceBefore = DistanceToTheOrbit(coast, body);
                AlarmTypeBase alarm = JumpAlarmInGameTests.AddAlarm(
                    alarms, "docking stop", t0 + AlarmLead, AlarmActions.WarpEnum.KillWarp);
                flight.WarpToRecordingEnd(index);
                double landed = Planetarium.GetUniversalTime();
                InGameAssert.IsTrue(Math.Abs(landed - stopUT) < 0.5, string.Format(IC,
                    "the jump must end just before the alarm: ut={0:F2} expected={1:F2}", landed, stopUT));
                deadline = Time.realtimeSinceStartup + 20f;
                while ((!alarm.Triggered || FlightGlobals.ActiveVessel.packed) && Time.realtimeSinceStartup < deadline)
                    yield return null;
                yield return new WaitForFixedUpdate();
                double distanceAtAlarm = DistanceToTheOrbit(coast, body);

                ParsekLog.Info(Tag, string.Format(IC,
                    "cell=docking from={0:F1} alarm={1:F1} stoppedAt={2:F1} coast={3} distanceBefore={4:F1}m distanceAtAlarm={5:F1}m rang={6}",
                    t0, alarm.ut, landed, coastReason, distanceBefore, distanceAtAlarm, alarm.Triggered));
                InGameAssert.IsTrue(alarm.Triggered, "stock must ring the alarm after the jump");
                InGameAssert.IsTrue(Math.Abs(distanceAtAlarm - distanceBefore) < 5.0, string.Format(IC,
                    "the player's ship is not where it stood beside the replay ship: {0:F1} m before, {1:F1} m after",
                    distanceBefore, distanceAtAlarm));
            }
            finally
            {
                rec.OrbitSegments = coasts;
                rec.TrackSections = sections;
                JumpAlarmInGameTests.RemoveAlarms(alarms);
            }
        }

        private static double DistanceToTheOrbit(OrbitSegment coast, CelestialBody body)
        {
            Vector3d ship = MapRenderProbe.BuildOrbitFromSegment(coast, body)
                .getPositionAtUT(Planetarium.GetUniversalTime());
            return Vector3d.Distance(ship, FlightGlobals.ActiveVessel.CoMD);
        }

        /// <summary>A section recorded under RCS, its places on the orbit, each stored as the recorder does: over the
        /// ground that is below the ship at its own moment.</summary>
        private static TrackSection RcsStretch(
            OrbitSegment coast, CelestialBody body, double startUT, double endUT, double nowUT)
        {
            Orbit orbit = MapRenderProbe.BuildOrbitFromSegment(coast, body);
            var frames = new List<TrajectoryPoint>();
            for (double ut = startUT; ut <= endUT + 1e-6; ut += SampleSeconds)
            {
                body.GetLatLonAlt(orbit.getPositionAtUT(ut), out double lat, out double lon, out double alt);
                frames.Add(new TrajectoryPoint
                {
                    ut = ut,
                    latitude = lat,
                    longitude = lon - 360.0 * (ut - nowUT) / body.rotationPeriod,
                    altitude = alt,
                    rotation = Quaternion.identity,
                    // Y-up, as the recorder writes it: the fit reads its direction.
                    velocity = orbit.getOrbitalVelocityAtUT(ut).xzy,
                    bodyName = body.bodyName,
                });
            }
            return new TrackSection
            {
                environment = SegmentEnvironment.ExoPropulsive,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT,
                endUT = endUT,
                frames = frames,
                source = TrackSectionSource.Active,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
            };
        }
    }
}
