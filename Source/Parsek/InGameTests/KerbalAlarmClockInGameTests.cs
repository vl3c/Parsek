using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using Parsek.Patches;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The mod Kerbal Alarm Clock and its "Jump to Ship" button in flight (todo
    /// KAC-JUMP-TO-SHIP-SKIPS-GATES), pressed as its alarm window presses it: the mod's own
    /// <c>JumpToVessel(ship)</c>, which the mod's worker carries out a moment later. The button
    /// outside flight is the <c>AlarmJump clock=kac</c> seam step of lane KAC-1. And a time jump
    /// that stops at an alarm of the mod's own list (flight recorder design 14.6.1, lane KAC-2).
    /// </summary>
    public class KerbalAlarmClockInGameTests
    {
        private const float WaitSeconds = 20f;

        // The mod's worker runs ten times a second.
        private const float WorkerSeconds = 1f;

        private static IEnumerator WaitForSwitch(Vessel to, string what)
        {
            float start = Time.realtimeSinceStartup;
            while (FlightGlobals.ActiveVessel != to)
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup - start < WaitSeconds,
                    what + " did not come: " + KerbalEngineerInGameTests.Describe());
                yield return null;
            }
            // Past the mod's own run of the switch, so its Postfix has read the intent.
            yield return null;
            ParsekLog.Info("TestRunner", "Kerbal Alarm Clock " + what + ": " + KerbalEngineerInGameTests.Describe());
        }

        [InGameTest(Category = "KerbalAlarmClockSwitch", Scene = GameScenes.FLIGHT,
            Description = "Kerbal Alarm Clock's Jump to Ship takes the switch rules in flight: refused in a Re-Fly for another ship, else it switches with the intent armed and decides the recording left behind")]
        public IEnumerator JumpToShip_TakesTheSwitchRules()
        {
            if (KerbalAlarmClockSwitch.Clock == null) InGameAssert.Skip("Kerbal Alarm Clock is not installed");
            MethodInfo jump = KerbalAlarmClockSwitch.ResolveJump(KerbalAlarmClockSwitch.Clock);
            InGameAssert.IsTrue(jump != null, "the mod has no JumpToVessel");
            UnityEngine.Object clock = UnityEngine.Object.FindObjectOfType(KerbalAlarmClockSwitch.Clock);
            InGameAssert.IsTrue(clock != null, "the mod is installed and not running");

            ParsekFlight flight = ParsekFlight.Instance;
            Vessel first = FlightGlobals.ActiveVessel;
            Vessel second = first != null ? KerbalEngineerInGameTests.FindShipBeside(first) : null;
            if (flight == null || second == null) InGameAssert.Skip("needs a second real ship in physics range");
            if (flight.HasActiveTree || flight.HoldsFlightCameraForWatch) InGameAssert.Skip("needs no recording and no watch running");

            // A Re-Fly that owns neither ship: the press does nothing and is not kept for later.
            try
            {
                ReFlySwitchGate.LiveSessionProviderForTesting = () => new ReFlySwitchGate.LiveSession
                {
                    Marker = new ReFlySessionMarker { SessionId = "kac-ingame-test" },
                };
                jump.Invoke(clock, new object[] { second });
                yield return new WaitForSeconds(WorkerSeconds);
                InGameAssert.IsTrue(FlightGlobals.ActiveVessel == first,
                    "the press switched in a Re-Fly: " + KerbalEngineerInGameTests.Describe());
            }
            finally
            {
                ReFlySwitchGate.LiveSessionProviderForTesting = null;
            }
            yield return new WaitForSeconds(WorkerSeconds);
            InGameAssert.IsTrue(FlightGlobals.ActiveVessel == first,
                "the refused press was carried out later: " + KerbalEngineerInGameTests.Describe());
            ParsekLog.Info("TestRunner", "Kerbal Alarm Clock refused in a Re-Fly: " + KerbalEngineerInGameTests.Describe());

            try
            {
                // Recording, no switch segment yet: the mod's own switch with the intent armed.
                flight.StartRecording(suppressStartScreenMessage: true);
                InGameAssert.IsTrue(flight.HasActiveTree, "the recording did not start");
                yield return new WaitForSeconds(2f);
                jump.Invoke(clock, new object[] { second });
                yield return WaitForSwitch(second, "switch while recording");
                SwitchSegmentSession session = ParsekScenario.Instance.ActiveSwitchSegmentSession;
                InGameAssert.IsTrue(session != null && session.FocusedVesselPersistentId == second.persistentId,
                    "the switch started no segment on the ship switched to: " + KerbalEngineerInGameTests.Describe());

                // A segment runs on the ship left: it is decided first, and that step switches.
                yield return new WaitForSeconds(2f);
                Guid left = session.SessionId;
                jump.Invoke(clock, new object[] { first });
                yield return WaitForSwitch(first, "switch back");
                session = ParsekScenario.Instance.ActiveSwitchSegmentSession;
                InGameAssert.IsTrue(session == null || session.SessionId != left,
                    "the segment of the ship left was not decided: " + KerbalEngineerInGameTests.Describe());
            }
            finally
            {
                if (ParsekFlight.HasLiveRecorderForTagging()) flight.StopRecording();
                if (flight.HasActiveTree)
                    flight.AutoDiscardActiveTreeWithMessage("kac-ingame-test", null, "kac-ingame-test", false);
            }
        }

        /// <summary>The alarm by which the jump cell knows its lane: in a player's game it skips
        /// and moves no clock.</summary>
        private const string LaneAlarm = "kac2-later";

        [InGameTest(Category = "KerbalAlarmClockJump", Scene = GameScenes.SPACECENTER,
            Description = "A Warp to Time at the Space Center runs past a Kerbal Alarm Clock alarm that does nothing, ends just before one that stops warp, and goes on when asked again")]
        public IEnumerator WarpToTime_StopsAtTheModsAlarm_ThenGoesOn()
        {
            if (KerbalAlarmClockTestList.Alarms == null || KerbalAlarmClockTestList.Find(LaneAlarm) == null)
                InGameAssert.Skip("needs Kerbal Alarm Clock with the alarm " + LaneAlarm + " of lane KAC-2");
            CultureInfo ic = CultureInfo.InvariantCulture;
            double t0 = Planetarium.GetUniversalTime();
            double target = t0 + 200.0;
            object passed = null, stop = null;
            try
            {
                passed = KerbalAlarmClockTestList.Add("kac nothing", t0 + 50.0, null, KerbalAlarmClockTestList.DoNothing);
                stop = KerbalAlarmClockTestList.Add("kac stop", t0 + 100.0, null, KerbalAlarmClockTestList.StopWarp);
                WarpToTimeController.JumpForward("Warp to Time", target);
                double landed = Planetarium.GetUniversalTime();
                InGameAssert.IsTrue(Math.Abs(landed - (t0 + 100.0 - JumpAlarmStop.LeadSeconds)) < 0.5,
                    string.Format(ic, "the jump must end just before the alarm: from={0:F1} ut={1:F1}", t0, landed));
                InGameAssert.IsFalse(KerbalAlarmClockTestList.HasRung(stop), "the alarm must ring after the jump, not in it");

                float start = Time.realtimeSinceStartup;
                while (!KerbalAlarmClockTestList.HasRung(stop) && Time.realtimeSinceStartup - start < WaitSeconds)
                    yield return null;
                InGameAssert.IsTrue(KerbalAlarmClockTestList.HasRung(stop), "the mod did not ring the alarm after the jump");

                WarpToTimeController.JumpForward("Warp to Time", target);
                double landedAgain = Planetarium.GetUniversalTime();
                ParsekLog.Info("TestRunner", string.Format(ic,
                    "Kerbal Alarm Clock jump: from={0:F1} alarm={1:F1} stoppedAt={2:F1} secondWarpTo={3:F1} target={4:F1}",
                    t0, KerbalAlarmClockTestList.TimeOf(stop), landed, landedAgain, target));
                InGameAssert.IsTrue(Math.Abs(landedAgain - target) < 0.5,
                    string.Format(ic, "the second warp must reach its target: ut={0:F1} target={1:F1}", landedAgain, target));
            }
            finally
            {
                KerbalAlarmClockTestList.Alarms.Remove(passed);
                KerbalAlarmClockTestList.Alarms.Remove(stop);
            }
        }
    }
}
