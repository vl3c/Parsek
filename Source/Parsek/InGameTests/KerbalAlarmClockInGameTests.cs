using System;
using System.Collections;
using System.Reflection;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The mod Kerbal Alarm Clock and its "Jump to Ship" button in flight (todo
    /// KAC-JUMP-TO-SHIP-SKIPS-GATES), pressed as its alarm window presses it: the mod's own
    /// <c>JumpToVessel(ship)</c>, which the mod's worker carries out a moment later. The button
    /// outside flight is the <c>AlarmJump clock=kac</c> seam step of lane KAC-1.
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
    }
}
