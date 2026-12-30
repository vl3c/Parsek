using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live checks that a jump made without a question names the ships it will lose, on the control
    /// that makes it (flight recorder design 14.6, todo DESIGN-REVIEW-2026-12-23). A real unloaded
    /// probe falls onto the Mun within half a minute; the text must name it, and the jump, made
    /// right after through the player's own entry, must lose that very ship.
    /// <list type="bullet">
    /// <item><c>JumpLossSpawnControl</c> (lane H89, <c>gloops-airshow</c> + <c>spawn-control-target</c>):
    /// the hover of Real Spawn Control's Warp, also with an alarm that ends the jump before the impact.</item>
    /// </list>
    /// The pointer is not moved: that the two buttons ask for the text while hovered is source-gated
    /// (<c>TimeJumpOtherShipPathTests</c>).
    /// </summary>
    public class JumpLossTextInGameTests
    {
        private const string Tag = "JumpLossTest";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const string LandedTargetName = "Spawn Control Target";
        private const float CandidateWaitSeconds = 20f;

        /// <summary>45 km over the Mun and falling at 1500 m/s: on the ground after 25 to 31 s,
        /// whatever the terrain (0 to 7.1 km).</summary>
        internal const double FallStartAltitude = 45000.0;
        internal const double FallSpeed = 1500.0;
        internal const double FallSideSpeed = 150.0;
        private const double LatestImpactSeconds = 31.0;

        [InGameTest(Category = "JumpLossSpawnControl", Scene = GameScenes.FLIGHT,
            Description = "The Warp hover of Real Spawn Control names a probe that hits the Mun before the jump ends, says nothing of it when an alarm ends the jump first, and the Warp then loses that probe")]
        public IEnumerator SpawnControlWarp_NamesTheShipItLoses()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            CelestialBody mun = FlightGlobals.GetBodyByName("Mun");
            NearbySpawnCandidate cand = default(NearbySpawnCandidate);
            bool found = false;
            float deadline = Time.realtimeSinceStartup + CandidateWaitSeconds;
            while (flight != null && !found && Time.realtimeSinceStartup < deadline)
            {
                foreach (NearbySpawnCandidate c in flight.NearbySpawnCandidates)
                {
                    if (c.vesselName != LandedTargetName)
                        continue;
                    cand = c;
                    found = true;
                }
                yield return null;
            }
            if (!found || mun == null || !OtherShipsClockJumpInGameTests.ProbePartExists())
            {
                InGameAssert.Skip("needs the stock Mun and a nearby replay of '" + LandedTargetName + "' (preset spawn-control-target)");
                yield break;
            }

            double t0 = Planetarium.GetUniversalTime();
            InGameAssert.IsTrue(t0 + LatestImpactSeconds + 5.0 < cand.endUT, string.Format(IC,
                "the lane reached the cell too late: ut={0:F1} end={1:F1}", t0, cand.endUT));
            ProtoVessel probe = OtherShipsClockJumpInGameTests.AddProbe("loss hover", FallOntoTheMun(mun));
            var alarms = new List<AlarmTypeBase>();
            try
            {
                yield return new WaitForSecondsRealtime(0.5f);
                InGameAssert.IsFalse(OtherShipsClockJumpInGameTests.IsGone(probe), "the probe must exist before the jump");

                AlarmTypeBase alarm = JumpAlarmInGameTests.AddAlarm(alarms, "before the impact",
                    Planetarium.GetUniversalTime() + 10.0, AlarmActions.WarpEnum.KillWarp);
                string hoverToAlarm = ReadWarpHover(flight, cand.recordingId, out double endAtAlarm);
                JumpAlarmInGameTests.RemoveAlarms(alarms);
                string hover = ReadWarpHover(flight, cand.recordingId, out double end);

                double from = Planetarium.GetUniversalTime();
                flight.WarpToRecordingEnd(cand.recordingIndex);
                // Read before the next fixed update, so stock's own check cannot stand in.
                bool gone = OtherShipsClockJumpInGameTests.IsGone(probe);
                double landed = Planetarium.GetUniversalTime();
                ParsekLog.Info(Tag, string.Format(IC,
                    "cell=spawn-control from={0:F1} endAtAlarm={1:F1} end={2:F1} landed={3:F1} gone={4} hoverToAlarm='{5}' hover='{6}'",
                    from, endAtAlarm, end, landed, gone, hoverToAlarm, hover));

                InGameAssert.IsTrue(Math.Abs(endAtAlarm - (alarm.ut - JumpAlarmStop.LeadSeconds)) < 0.5,
                    "with an alarm on the way the hover must ask about the way up to it");
                InGameAssert.IsFalse(hoverToAlarm.Contains("Lost on the way"),
                    "the alarm ends the jump before the impact, so nothing is lost: " + hoverToAlarm);
                InGameAssert.IsTrue(hover.EndsWith("Lost on the way: ClockJump loss hover (hits Mun)."),
                    "the hover must name the probe: " + hover);
                InGameAssert.IsTrue(Math.Abs(landed - end) < 0.5, "the Warp must end where the hover said");
                InGameAssert.IsTrue(gone, "the Warp must lose the ship its hover named");
            }
            finally
            {
                JumpAlarmInGameTests.RemoveAlarms(alarms);
                OtherShipsClockJumpInGameTests.RemoveProbe(probe);
            }
        }

        /// <summary>The hover the row's Warp button shows, made the way the window makes it.</summary>
        private static string ReadWarpHover(ParsekFlight flight, string recordingId, out double endUT)
        {
            double now = Planetarium.GetUniversalTime();
            InGameAssert.IsTrue(SpawnControlUI.TryFindRowForRecordingForTesting(flight, recordingId, now,
                out NearbySpawnCandidate cand, out SpawnCandidateRowPresentation row, out _), "the row is gone");
            InGameAssert.IsTrue(row.WarpButtonEnabled, "the Warp must be live: " + row.WarpButtonDisabledReason);
            endUT = ParsekFlightSpawnHost.SpawnWarpEndUT(cand, now);
            return SpawnControlPresentation.WarpHoverWithLosses(row, TimeJumpManager.LossHoverBeforeJump(endUT));
        }

        private static Orbit FallOntoTheMun(CelestialBody mun)
        {
            var orbit = new Orbit();
            orbit.UpdateFromStateVectors(new Vector3d(mun.Radius + FallStartAltitude, 0.0, 0.0),
                new Vector3d(-FallSpeed, FallSideSpeed, 0.0), mun, Planetarium.GetUniversalTime());
            return orbit;
        }
    }
}
