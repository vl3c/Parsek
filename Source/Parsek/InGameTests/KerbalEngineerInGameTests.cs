using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The mod Kerbal Engineer Redux and its "Switch to Target" button (todo
    /// KER-SWITCH-TO-TARGET-SKIPS-GATES), pressed as its window presses it: the mod's own
    /// <c>SwitchToVessel(target, active)</c>, which the mod's next <c>Update</c> carries out.
    /// </summary>
    public class KerbalEngineerInGameTests
    {
        private const float WaitSeconds = 20f;
        private const int HoldFrames = 30;

        private static MethodInfo RequireButton()
        {
            Type core = AccessTools.TypeByName(KerbalEngineerSwitch.CoreTypeName);
            if (core == null) InGameAssert.Skip("Kerbal Engineer is not installed");
            MethodInfo press = core.GetMethod("SwitchToVessel", BindingFlags.Static | BindingFlags.Public);
            InGameAssert.IsTrue(press != null, "the mod has no SwitchToVessel");
            return press;
        }

        internal static Vessel FindShipBeside(Vessel ship)
        {
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
                if (v != null && v != ship && !v.packed && !v.isEVA && v.vesselType > VesselType.SpaceObject
                    && !GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    return v;
            return null;
        }

        private static uint TargetPid()
        {
            Vessel t = FlightGlobals.fetch.VesselTarget != null ? FlightGlobals.fetch.VesselTarget.GetVessel() : null;
            return t != null ? t.persistentId : 0u;
        }

        internal static string Describe()
        {
            SwitchSegmentSession session = ParsekScenario.Instance != null
                ? ParsekScenario.Instance.ActiveSwitchSegmentSession : null;
            return "active=" + FlightGlobals.ActiveVessel.persistentId + " target=" + TargetPid()
                + " recording=" + ParsekFlight.Instance.HasActiveTree
                + " session=" + (session != null ? session.FocusedVesselPersistentId : 0u)
                + " intent=" + (ParsekScenario.Instance != null && ParsekScenario.Instance.CurrentStockActionIntent != null);
        }

        private static IEnumerator WaitForSwitch(Vessel to, Vessel from, string what)
        {
            float start = Time.realtimeSinceStartup;
            while (FlightGlobals.ActiveVessel != to || TargetPid() != from.persistentId)
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup - start < WaitSeconds, what + " did not come: " + Describe());
                yield return null;
            }
            ParsekLog.Info("TestRunner", "Kerbal Engineer " + what + ": " + Describe());
        }

        [InGameTest(Category = "KerbalEngineerSwitch", Scene = GameScenes.FLIGHT,
            Description = "Kerbal Engineer's Switch to Target takes the switch rules: refused in a Re-Fly for another ship, else it switches with the intent armed, decides the recording left behind and hands the old ship over as the target")]
        public IEnumerator SwitchToTarget_TakesTheSwitchRules()
        {
            MethodInfo press = RequireButton();
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel first = FlightGlobals.ActiveVessel;
            Vessel second = first != null ? FindShipBeside(first) : null;
            if (flight == null || second == null) InGameAssert.Skip("needs a second real ship in physics range");
            if (flight.HasActiveTree || flight.HoldsFlightCameraForWatch) InGameAssert.Skip("needs no recording and no watch running");

            // A Re-Fly that owns neither ship: the press does nothing and is not kept for later.
            try
            {
                ReFlySwitchGate.LiveSessionProviderForTesting = () => new ReFlySwitchGate.LiveSession
                {
                    Marker = new ReFlySessionMarker { SessionId = "ker-ingame-test" },
                };
                press.Invoke(null, new object[] { second, first });
                for (int i = 0; i < HoldFrames; i++)
                {
                    yield return null;
                    InGameAssert.IsTrue(FlightGlobals.ActiveVessel == first, "the press switched in a Re-Fly: " + Describe());
                }
            }
            finally
            {
                ReFlySwitchGate.LiveSessionProviderForTesting = null;
            }
            for (int i = 0; i < HoldFrames; i++) yield return null;
            InGameAssert.IsTrue(FlightGlobals.ActiveVessel == first, "the refused press was carried out later: " + Describe());
            ParsekLog.Info("TestRunner", "Kerbal Engineer refused in a Re-Fly: " + Describe());

            try
            {
                // Recording, no switch segment yet: the mod's own switch with the intent armed.
                flight.StartRecording(suppressStartScreenMessage: true);
                InGameAssert.IsTrue(flight.HasActiveTree, "the recording did not start");
                yield return new WaitForSeconds(2f);
                press.Invoke(null, new object[] { second, first });
                yield return WaitForSwitch(second, first, "switch while recording");
                SwitchSegmentSession session = ParsekScenario.Instance.ActiveSwitchSegmentSession;
                InGameAssert.IsTrue(session != null && session.FocusedVesselPersistentId == second.persistentId,
                    "the switch started no segment on the ship switched to: " + Describe());

                // A segment runs on the ship left: it is decided first, and that step switches.
                yield return new WaitForSeconds(2f);
                Guid left = session.SessionId;
                press.Invoke(null, new object[] { first, second });
                yield return WaitForSwitch(first, second, "switch back");
                session = ParsekScenario.Instance.ActiveSwitchSegmentSession;
                InGameAssert.IsTrue(session == null || session.SessionId != left,
                    "the segment of the ship left was not decided: " + Describe());
            }
            finally
            {
                if (ParsekFlight.HasLiveRecorderForTagging()) flight.StopRecording();
                if (flight.HasActiveTree)
                    flight.AutoDiscardActiveTreeWithMessage("ker-ingame-test", null, "ker-ingame-test", false);
            }
        }
    }
}
