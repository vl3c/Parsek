using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using Parsek.Patches;
using ToolbarControl_NS;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The mod Trajectories during a watch (todo TRAJECTORIES-OFF-IN-WATCH), read off the installed
    /// mod's own objects: its line renderers, its window, its toolbar button and its settings.
    /// Two categories, so a lane can put a Mission Rewatch between them (no batch runs inside a
    /// rewatch): the first switches the mod on and leaves it on, the second watches a ghost and
    /// gives back the choices from before the first. Every cell skips without the mod.
    /// </summary>
    public class TrajectoriesInGameTests
    {
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const float WaitSeconds = 15f;
        private const int HoldFrames = 30;

        private static readonly string[] Choices = { "DisplayTrajectories", "DisplayTrajectoriesInFlight", "MainGUIEnabled" };

        // What the player had before TrajectoriesTurnOn; TrajectoriesWatch puts it back.
        private static bool[] choicesBeforeTurnOn;

        private static Type ModType(string name)
        {
            Type type = AccessTools.TypeByName("Trajectories." + name);
            InGameAssert.IsTrue(type != null, "the mod has no type " + name);
            return type;
        }

        private static void RequireMod()
        {
            if (AccessTools.TypeByName(TrajectoriesWatchOff.StepTypeName) == null)
                InGameAssert.Skip("Trajectories is not installed");
            InGameAssert.IsTrue(PlanetariumCamera.Camera != null && FlightCamera.fetch != null, "no map or flight camera");
        }

        private static bool[] ReadChoices()
        {
            return Array.ConvertAll(Choices, c => (bool)ModType("Settings").GetProperty(c, AnyStatic).GetValue(null, null));
        }

        private static void WriteChoices(params bool[] values)
        {
            for (int i = 0; i < Choices.Length; i++)
                ModType("Settings").GetProperty(Choices[i], AnyStatic).SetValue(null, values[i], null);
        }

        private static bool AnyEnabled(GameObject host, string typeName)
        {
            foreach (Component c in host.GetComponents(ModType(typeName)))
                if (((Behaviour)c).enabled) return true;
            return false;
        }

        private static bool FlightLineShown() => AnyEnabled(FlightCamera.fetch.mainCamera.gameObject, "GfxUtil+TrajectoryLine");
        private static bool MapLineShown() => AnyEnabled(PlanetariumCamera.Camera.gameObject, "MapOverlay+MapTrajectoryRenderer");

        private static bool WindowShown()
        {
            var window = ModType("MainGUI").GetField("popup_dialog", AnyStatic).GetValue(null) as PopupDialog;
            return window != null && window.gameObject.activeSelf;
        }

        private static bool ButtonLive()
        {
            var button = ModType("AppLauncherButton").GetField("toolbarControl", AnyStatic).GetValue(null) as ToolbarControl;
            InGameAssert.IsTrue(button != null, "the mod has no toolbar button");
            return button.Enabled;
        }

        private static string Describe()
        {
            bool[] c = ReadChoices();
            return "chosen line=" + c[0] + " inFlight=" + c[1] + " window=" + c[2] + "; shown flightLine=" + FlightLineShown()
                + " mapLine=" + MapLineShown() + " window=" + WindowShown() + " buttonLive=" + ButtonLive()
                + " held=" + TrajectoriesWatchPatch.WatchOff.IsHeld;
        }

        private static IEnumerator WaitFor(Func<bool> done, string what)
        {
            float start = Time.realtimeSinceStartup;
            while (!done())
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup - start < WaitSeconds, what + " did not come: " + Describe());
                yield return null;
            }
        }

        private static IEnumerator AssertOff(string where)
        {
            for (int i = 0; i < HoldFrames; i++)
            {
                yield return null;
                InGameAssert.IsTrue(!FlightLineShown() && !MapLineShown() && !WindowShown() && !ButtonLive(),
                    where + " frame " + i + ": " + Describe());
            }
            ParsekLog.Info("TestRunner", "Trajectories off " + where + ": " + Describe());
        }

        private static int FindWatchableGhost(ParsekFlight flight)
        {
            for (int i = 0; i < RecordingStore.CommittedRecordings.Count; i++)
                if (flight.HasActiveGhost(i) && flight.IsGhostOnSameBody(i) && flight.IsGhostWithinVisualRange(i))
                    return i;
            return -1;
        }

        private static void RequireShipThatDrawsALine()
        {
            Vessel ship = FlightGlobals.ActiveVessel;
            if (ParsekFlight.Instance == null || ship == null || ship.LandedOrSplashed || ship.isEVA)
                InGameAssert.Skip("needs a flown ship above the ground: the mod draws no line for another");
            if (ParsekFlight.Instance.HoldsFlightCameraForWatch || MapView.MapIsEnabled)
                InGameAssert.Skip("needs the flight view with no watch running");
        }

        [InGameTest(Category = "TrajectoriesTurnOn", Scene = GameScenes.FLIGHT,
            Description = "With no watch Trajectories works as ever: its line, its window and its button show; it stays on for TrajectoriesWatch, which gives the player's choices back")]
        public IEnumerator SwitchedOn_ShowsWithNoWatch()
        {
            RequireMod();
            RequireShipThatDrawsALine();
            if (choicesBeforeTurnOn == null) choicesBeforeTurnOn = ReadChoices();
            WriteChoices(true, true, true);
            yield return WaitFor(() => FlightLineShown() && WindowShown() && ButtonLive(), "the mod's line and window");
            ParsekLog.Info("TestRunner", "Trajectories switched on: " + Describe());
        }

        [InGameTest(Category = "TrajectoriesWatch", Scene = GameScenes.FLIGHT,
            Description = "Trajectories switched on by the player goes off in a watch, in flight and on the map, and shows its line and window again after it")]
        public IEnumerator OnBeforeAWatch_OffInIt_BackAfter()
        {
            RequireMod();
            ParsekFlight flight = ParsekFlight.Instance;
            bool[] before = choicesBeforeTurnOn ?? ReadChoices();
            choicesBeforeTurnOn = null;
            ParsekLog.Info("TestRunner", "Trajectories at the start: " + Describe());
            try
            {
                RequireShipThatDrawsALine();
                float start = Time.realtimeSinceStartup;
                while (FindWatchableGhost(flight) < 0 && Time.realtimeSinceStartup - start < WaitSeconds)
                    yield return null;
                int ghost = FindWatchableGhost(flight);
                if (ghost < 0) InGameAssert.Skip("no ghost in watch range");

                WriteChoices(true, true, true);
                yield return WaitFor(() => FlightLineShown() && WindowShown() && ButtonLive(), "the mod's line and window");
                ParsekLog.Info("TestRunner", "Trajectories on before the watch: " + Describe());

                flight.EnterWatchMode(ghost);
                InGameAssert.IsTrue(flight.IsWatchingGhost, "the watch did not start");
                yield return null;
                yield return AssertOff("in the watch");
                MapView.EnterMapView();
                yield return WaitFor(() => MapView.MapIsEnabled, "the map");
                yield return AssertOff("on the map in the watch");
                InGameAssert.IsTrue(flight.IsWatchingGhost, "the watch ended early");
                bool[] during = ReadChoices();
                InGameAssert.IsTrue(during[0] && during[1] && during[2], "the watch changed the player's choices: " + Describe());

                flight.ExitWatchMode();
                yield return WaitFor(() => MapLineShown() && WindowShown() && ButtonLive(), "the mod's map line and window after the watch");
                MapView.ExitMapView();
                yield return WaitFor(() => FlightLineShown() && WindowShown(), "the mod's line and window in flight after the watch");
                ParsekLog.Info("TestRunner", "Trajectories back after the watch: " + Describe());
            }
            finally
            {
                WriteChoices(before);
                if (flight != null && flight.IsWatchingGhost) flight.ExitWatchMode();
                if (MapView.MapIsEnabled) MapView.ExitMapView();
            }
        }
    }
}
