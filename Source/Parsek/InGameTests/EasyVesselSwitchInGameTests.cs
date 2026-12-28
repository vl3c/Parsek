using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The mod Easy Vessel Switch (todo EASY-VESSEL-SWITCH-SKIPS-GATES), clicked as a player clicks
    /// it: the part under the mouse is written where stock keeps it and the mod's own click method
    /// runs. The mod compares the buttons pressed with the one it is set to, so "no button" set for
    /// the length of the call stands for the click. Every cell skips without the mod. A part taken off
    /// the flown ship is the second ship, so the cells run isolated and the flight is loaded again
    /// after each.
    /// </summary>
    public class EasyVesselSwitchInGameTests
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const float WaitSeconds = 20f;
        private const int HoldFrames = 30;

        private static UnityEngine.Object RequireMod()
        {
            Type type = AccessTools.TypeByName(EasyVesselSwitch.ControllerTypeName);
            if (type == null) InGameAssert.Skip("Easy Vessel Switch is not installed");
            UnityEngine.Object controller = UnityEngine.Object.FindObjectOfType(type);
            InGameAssert.IsTrue(controller != null, "the mod does not run in this flight");
            return controller;
        }

        private static void Click(object controller, string method, Part part)
        {
            FieldInfo button = controller.GetType().GetField("_switchMouseButton", AnyInstance);
            InGameAssert.IsTrue(button != null, "the mod has no _switchMouseButton");
            object chosen = button.GetValue(controller);
            Part hovered = Mouse.HoveredPart;
            try
            {
                button.SetValue(controller, Mouse.Buttons.None);
                Mouse.HoveredPart = part;
                controller.GetType().GetMethod(method, AnyInstance).Invoke(controller, null);
            }
            finally
            {
                Mouse.HoveredPart = hovered;
                button.SetValue(controller, chosen);
            }
        }

        private static void ClickShip(object controller, Vessel ship) =>
            Click(controller, EasyVesselSwitch.SwitchClickMethod, ship.rootPart);

        /// <summary>A part taken off a ship still on rails stays frozen: stock's
        /// <c>Part.decouple</c> makes the new ship off rails, so <c>Vessel.GoOffRails</c> returns
        /// before it unpacks the part, and gravity never moves it.</summary>
        private static IEnumerator WaitForOffRails(Vessel ship)
        {
            float start = Time.realtimeSinceStartup;
            while (!FlightGlobals.ready || ship.packed || ship.parts.Exists(p => p.packed))
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup - start < WaitSeconds, "the flown ship stayed on rails");
                yield return null;
            }
        }

        private static Part TakePartOff(Vessel ship)
        {
            Part piece = ship.parts.FindLast(p => p != ship.rootPart && p.children.Count == 0);
            piece.decouple();
            return piece;
        }

        private static IEnumerator WaitForSecondShip(Part piece, Vessel ship)
        {
            float start = Time.realtimeSinceStartup;
            while (piece.vessel == null || piece.vessel == ship || !piece.vessel.loaded || piece.vessel.packed || piece.packed)
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup - start < WaitSeconds, "the part taken off is no ship of its own");
                yield return null;
            }
            piece.vessel.vesselType = VesselType.Ship;
        }

        private static ParsekFlight RequireIdleFlight()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel ship = FlightGlobals.ActiveVessel;
            if (flight == null || ship == null || ship.parts.Count < 3) InGameAssert.Skip("needs a flown ship of three parts or more");
            if (flight.HasActiveTree || flight.HoldsFlightCameraForWatch) InGameAssert.Skip("needs no recording and no watch running");
            return flight;
        }

        private static string Describe()
        {
            SwitchSegmentSession session = ParsekScenario.Instance != null
                ? ParsekScenario.Instance.ActiveSwitchSegmentSession : null;
            return "active=" + FlightGlobals.ActiveVessel.persistentId
                + " recording=" + ParsekFlight.Instance.HasActiveTree
                + " session=" + (session != null ? session.FocusedVesselPersistentId : 0u);
        }

        private static IEnumerator WaitForSwitch(Vessel to, string what)
        {
            float start = Time.realtimeSinceStartup;
            while (FlightGlobals.ActiveVessel != to || !FlightGlobals.ready)
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup - start < WaitSeconds, what + " did not come: " + Describe());
                yield return null;
            }
            ParsekLog.Info("TestRunner", "Easy Vessel Switch " + what + ": " + Describe());
        }

        /// <summary>A switch that has a recording to decide is refused, with stock's message, while
        /// stock is not clear to save.</summary>
        private static IEnumerator WaitForClearToSave()
        {
            float start = Time.realtimeSinceStartup;
            while (FlightGlobals.ClearToSave(false) != ClearToSaveStatus.CLEAR)
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup - start < WaitSeconds,
                    "the game stayed not clear to save: " + FlightGlobals.ClearToSave() + " " + Describe());
                yield return null;
            }
        }

        [InGameTest(Category = "EasyVesselSwitch", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false, RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = "takes a part off the ship to have a second one; run it isolated",
            Description = "Easy Vessel Switch's click takes the rules of the [ and ] keys: refused in a Re-Fly for another ship, the mod's own switch when nothing is to be decided, and the segment left behind decided before the switch")]
        public IEnumerator Click_TakesTheSwitchRules()
        {
            object mod = RequireMod();
            ParsekFlight flight = RequireIdleFlight();
            Vessel first = FlightGlobals.ActiveVessel;
            yield return WaitForOffRails(first);
            Part piece = TakePartOff(first);
            yield return WaitForSecondShip(piece, first);
            Vessel second = piece.vessel;

            // A Re-Fly that owns neither ship: the click does nothing, then or later.
            try
            {
                ReFlySwitchGate.LiveSessionProviderForTesting = () => new ReFlySwitchGate.LiveSession
                {
                    Marker = new ReFlySessionMarker { SessionId = "evs-ingame-test" },
                };
                ClickShip(mod, second);
                for (int i = 0; i < HoldFrames; i++)
                {
                    InGameAssert.IsTrue(FlightGlobals.ActiveVessel == first, "the click switched in a Re-Fly: " + Describe());
                    yield return null;
                }
            }
            finally
            {
                ReFlySwitchGate.LiveSessionProviderForTesting = null;
            }
            ParsekLog.Info("TestRunner", "Easy Vessel Switch refused in a Re-Fly: " + Describe());

            // Nothing to decide: the mod's own switch, there and back.
            ClickShip(mod, second);
            yield return WaitForSwitch(second, "switch");
            yield return new WaitForSeconds(1f);
            ClickShip(mod, first);
            yield return WaitForSwitch(first, "switch back");
            yield return new WaitForSeconds(1f);

            try
            {
                // Recording, then the map's Switch To: a switch segment runs on the second ship.
                flight.StartRecording(suppressStartScreenMessage: true);
                InGameAssert.IsTrue(flight.HasActiveTree, "the recording did not start");
                yield return new WaitForSeconds(2f);
                MapFocusObjectOnSelectPatch.ReplayOwnedVesselSwitch(second, ReFlySwitchGate.PathMapSwitchTo,
                    "Easy Vessel Switch test", stockFarSwitchRule: false);
                yield return WaitForSwitch(second, "map switch");
                SwitchSegmentSession session = ParsekScenario.Instance.ActiveSwitchSegmentSession;
                InGameAssert.IsTrue(session != null && session.FocusedVesselPersistentId == second.persistentId,
                    "the map switch started no segment: " + Describe());

                // The click back: that segment is decided first, and the step switches.
                yield return new WaitForSeconds(2f);
                yield return WaitForClearToSave();
                Guid left = session.SessionId;
                ClickShip(mod, first);
                yield return WaitForSwitch(first, "click back from a segment");
                session = ParsekScenario.Instance.ActiveSwitchSegmentSession;
                InGameAssert.IsTrue(session == null || session.SessionId != left,
                    "the segment of the ship left was not decided: " + Describe());
            }
            finally
            {
                if (ParsekFlight.HasLiveRecorderForTagging()) flight.StopRecording();
                if (flight.HasActiveTree)
                    flight.AutoDiscardActiveTreeWithMessage("evs-ingame-test", null, "evs-ingame-test", false);
            }
        }

        private static int FindWatchableGhost(ParsekFlight flight)
        {
            for (int i = 0; i < RecordingStore.CommittedRecordings.Count; i++)
                if (flight.HasActiveGhost(i) && flight.IsGhostOnSameBody(i) && flight.IsGhostWithinVisualRange(i))
                    return i;
            return -1;
        }

        [InGameTest(Category = "EasyVesselSwitch", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false, RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = "takes a part off the ship to have a second one; run it isolated",
            Description = "In a watch Easy Vessel Switch's camera focus click leaves the camera on the ghost, and its switch click ends the watch and then switches")]
        public IEnumerator Clicks_InAWatch()
        {
            object mod = RequireMod();
            ParsekFlight flight = RequireIdleFlight();
            Vessel ship = FlightGlobals.ActiveVessel;
            float start = Time.realtimeSinceStartup;
            while (FindWatchableGhost(flight) < 0 && Time.realtimeSinceStartup - start < WaitSeconds) yield return null;
            int ghost = FindWatchableGhost(flight);
            if (ghost < 0) InGameAssert.Skip("no ghost in watch range");

            yield return WaitForOffRails(ship);
            Part piece = TakePartOff(ship);
            yield return WaitForSecondShip(piece, ship);
            Vessel second = piece.vessel;
            Part part = ship.parts[0] != ship.rootPart ? ship.parts[0] : ship.parts[1];
            try
            {
                flight.EnterWatchMode(ghost);
                InGameAssert.IsTrue(flight.IsWatchingGhost, "the watch did not start");
                for (int i = 0; i < HoldFrames; i++) yield return null;
                Transform watched = FlightCamera.fetch.Target;
                Click(mod, EasyVesselSwitch.FocusClickMethod, part);
                for (int i = 0; i < HoldFrames; i++)
                {
                    InGameAssert.IsTrue(flight.IsWatchingGhost && FlightCamera.fetch.Target == watched,
                        "the click moved the camera off the watched ghost in frame " + i);
                    yield return null;
                }
                ParsekLog.Info("TestRunner", "Easy Vessel Switch focus click left the watch alone");

                ClickShip(mod, second);
                InGameAssert.IsTrue(!flight.IsWatchingGhost, "the switch click did not end the watch");
                yield return WaitForSwitch(second, "switch out of a watch");
                for (int i = 0; i < HoldFrames; i++) yield return null;
                InGameAssert.IsTrue(!flight.IsWatchingGhost && FlightCamera.fetch.Target == second.vesselTransform,
                    "the camera is not on the ship switched to");

                Click(mod, EasyVesselSwitch.FocusClickMethod, part);
                InGameAssert.IsTrue(FlightCamera.fetch.Target == part.partTransform, "the click after the watch focused no part");
                ParsekLog.Info("TestRunner", "Easy Vessel Switch focus click works after the watch");
            }
            finally
            {
                if (flight.IsWatchingGhost) flight.ExitWatchMode();
                FlightCamera.fetch.TargetActiveVessel();
            }
        }
    }
}
