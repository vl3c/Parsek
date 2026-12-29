using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The mod Tracking Station Evolved (its code is named BetterTracking) draws its own list in
    /// place of stock's. It makes its rows from stock's hidden ones, two frames after stock builds
    /// them, so what Parsek does to stock's list has to arrive there. Nothing in Parsek names the
    /// mod; this cell is what says so. Lane PP-133.
    /// </summary>
    public partial class TrackingStationRuntimeTests
    {
        private const string EvolvedControllerTypeName = "BetterTracking.Tracking_Controller";
        private const double EvolvedLoopRunSeconds = 20.0;
        private const int EvolvedRebuildsPerRun = 3;
        private const BindingFlags EvolvedMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static MonoBehaviour RequireEvolvedList()
        {
            Type type = AccessTools.TypeByName(EvolvedControllerTypeName);
            if (type == null) InGameAssert.Skip("Tracking Station Evolved is not installed");
            var list = UnityEngine.Object.FindObjectOfType(type) as MonoBehaviour;
            InGameAssert.IsTrue(list != null, "the mod's list is not running");
            return list;
        }

        /// <summary>The mod's rows of the groups its window shows (it opens grouped by planet).</summary>
        private static List<object> EvolvedRows(MonoBehaviour list)
        {
            var groups = AccessTools.Field(list.GetType(), "_TrackingGroups")?.GetValue(list) as IEnumerable;
            InGameAssert.IsTrue(groups != null, "the mod's list has no groups");
            var rows = new List<object>();
            foreach (object group in groups)
            {
                AddEvolvedRows(group, rows);
                foreach (object moon in (IEnumerable)EvolvedValue(group, "SubGroups"))
                    AddEvolvedRows(moon, rows);
            }
            return rows;
        }

        private static void AddEvolvedRows(object group, List<object> rows)
        {
            foreach (object row in (IEnumerable)EvolvedValue(group, "Vessels"))
                rows.Add(row);
        }

        private static object EvolvedValue(object of, string name)
        {
            PropertyInfo property = of.GetType().GetProperty(name, EvolvedMembers);
            InGameAssert.IsTrue(property != null, "the mod's " + of.GetType().Name + " has no " + name);
            return property.GetValue(of, null);
        }

        private static List<object> EvolvedRowsOf(MonoBehaviour list, Vessel ship)
            => EvolvedRows(list).FindAll(row => ReferenceEquals(EvolvedValue(row, "Vessel"), ship));

        /// <summary>
        /// A stock rebuild destroys the stock rows the mod's rows point at, and the mod makes its own
        /// again two frames later (its WidgetListReset). In between a row has no ship and a click on it
        /// does nothing, so a count or a click waits until every row has its ship.
        /// </summary>
        private static bool EvolvedListSettled(MonoBehaviour list)
        {
            FieldInfo waiting = AccessTools.Field(list.GetType(), "_widgetAwakeSet");
            InGameAssert.IsTrue(waiting != null, "the mod's list has no _widgetAwakeSet");
            return !(bool)waiting.GetValue(list)
                && EvolvedRows(list).TrueForAll(row => EvolvedValue(row, "Vessel") as Vessel != null);
        }

        /// <summary>
        /// Clicks the ship's row in the frame it finds the list settled: the test resumes from a wait
        /// a frame later, when the row can be gone again.
        /// </summary>
        private static IEnumerator ClickEvolvedRowOf(MonoBehaviour list, Vessel ship, string what)
        {
            return WaitForEvolved(() =>
            {
                if (!EvolvedListSettled(list)) return false;
                List<object> rows = EvolvedRowsOf(list, ship);
                if (rows.Count != 1) return false;
                PressEvolvedRow(rows[0]);
                return true;
            }, what);
        }

        /// <summary>A click on a row: its mouse-over, then its toggle, as the mod's UI calls them.</summary>
        private static void PressEvolvedRow(object row)
        {
            var mouse = new PointerEventData(EventSystem.current);
            row.GetType().GetMethod("OnMouseChange", EvolvedMembers).Invoke(row, new object[] { mouse, true });
            row.GetType().GetMethod("OnToggle", EvolvedMembers).Invoke(row, new object[] { true });
            row.GetType().GetMethod("OnMouseChange", EvolvedMembers).Invoke(row, new object[] { mouse, false });
        }

        private static IEnumerator WaitForEvolved(Func<bool> met, string what)
        {
            int frames = 0;
            while (!met())
            {
                InGameAssert.IsTrue(frames++ < GhostPopupWaitFrames, string.Format(CultureInfo.InvariantCulture,
                    "{0} did not come within {1} frames", what, GhostPopupWaitFrames));
                yield return null;
            }
        }

        [InGameTest(Category = "TrackingStationEvolved", Scene = GameScenes.TRACKSTATION,
            Description = "Tracking Station Evolved's own list: a looped replay has one row while it replays and none in the pause between runs, a click on it opens the replay's popup each time, and a click on a real ship selects it with Fly live")]
        public IEnumerator EvolvedList_HoldsTheReplaysAndTheShips()
        {
            MonoBehaviour list = RequireEvolvedList();
            using (var scope = new SyntheticTrackingStationRecordingScope("evolved-row", (ut, label) =>
            {
                Recording rec = BuildSyntheticTrackingStationShortLoopRecording(ut, label);
                SetSyntheticTrackingStationEndUT(rec, ut + EvolvedLoopRunSeconds);
                return rec;
            }))
            using (var capture = new TrackingStationLogCapture())
            {
                var host = UnityEngine.Object.FindObjectOfType<ParsekTrackingStation>();
                var tracking = UnityEngine.Object.FindObjectOfType<SpaceTracking>();
                InGameAssert.IsTrue(host != null && tracking != null, "the Tracking Station hosts are missing");
                Parsek.Patches.GhostTrackingStationSelection.ClearSelectedGhost("evolved-row-test-start");
                GhostMapPresence.CurrentUTNow = () => Planetarium.GetUniversalTime();
                GhostMapPresence.UpdateTrackingStationGhostLifecycle();
                yield return null;
                yield return null;
                uint pid = GhostMapPresence.GetGhostVesselPidForRecording(scope.RecordingIndex);
                Vessel replay = pid != 0 ? FindVesselByPersistentId(pid) : null;
                InGameAssert.IsTrue(replay != null, "the replay has no map vessel");
                if (!MapViewFiltering.CheckAgainstFilter(replay)) InGameAssert.Skip("the map filter hides the replay's type");
                AccessTools.Method(typeof(SpaceTracking), "buildVesselsList").Invoke(tracking, null);

                // While it replays: one row, and each click opens the popup.
                int rowsReplaying = 0;
                yield return WaitForEvolved(() =>
                {
                    rowsReplaying = EvolvedRows(list).Count;
                    return EvolvedListSettled(list) && EvolvedRowsOf(list, replay).Count == 1;
                }, "one row for the replay");
                for (int click = 1; click <= 2; click++)
                {
                    yield return ClickEvolvedRowOf(list, replay, "the replay's row for click " + click);
                    yield return WaitForEvolved(() => host.IsGhostPopupOpenForGhost(pid), "the popup of click " + click);
                    Parsek.Patches.GhostTrackingStationSelection.ClearSelectedGhost("evolved-row-test-click");
                    yield return WaitForEvolved(() => !host.IsGhostPopupOpenForGhost(pid), "the popup's end");
                }

                // The pause between runs: the row goes, the other rows stay. Every rebuild blanks the
                // mod's rows for a frame, so a list rebuilt all the time would flicker.
                FieldInfo groupsField = AccessTools.Field(list.GetType(), "_TrackingGroups");
                object groups = groupsField.GetValue(list);
                int rebuilds = 0, frames = 0, blankFrames = 0;
                double endUT = scope.Recording.EndUT;
                float start = Time.realtimeSinceStartup;
                while (Planetarium.GetUniversalTime() < endUT + 1.0)
                {
                    InGameAssert.IsTrue(Time.realtimeSinceStartup - start < 2f * EvolvedLoopRunSeconds + 20f, "the run did not end");
                    yield return null;
                    frames++;
                    if (!EvolvedListSettled(list)) blankFrames++;
                    object now = groupsField.GetValue(list);
                    if (!ReferenceEquals(now, groups)) rebuilds++;
                    groups = now;
                }
                InGameAssert.IsTrue(rebuilds <= EvolvedRebuildsPerRun, string.Format(CultureInfo.InvariantCulture,
                    "the mod's list was rebuilt {0} times in one run of the loop ({1} frames)", rebuilds, frames));
                int rowsPaused = 0;
                yield return WaitForEvolved(() =>
                {
                    rowsPaused = EvolvedRows(list).Count;
                    return EvolvedListSettled(list) && GhostIconPlacement.IsListHidden(pid)
                        && EvolvedRowsOf(list, replay).Count == 0;
                }, "the replay's row leaving in the pause");
                InGameAssert.AreEqual(rowsReplaying - 1, rowsPaused, "the rows of the other ships changed");

                // A real ship: the click reaches stock's selection, with Fly live.
                Vessel ship = null;
                yield return WaitForEvolved(() =>
                {
                    if (!EvolvedListSettled(list)) return false;
                    foreach (object row in EvolvedRows(list))
                    {
                        var v = (Vessel)EvolvedValue(row, "Vessel");
                        if (!GhostMapPresence.IsGhostOrDroneVessel(v.persistentId) && v.vesselType > VesselType.SpaceObject)
                            ship = v;
                    }
                    return ship != null;
                }, "a real ship in the list");
                yield return ClickEvolvedRowOf(list, ship, "the row of the real ship");
                yield return WaitForEvolved(() => tracking.SelectedVessel == ship && tracking.FlyButton.interactable,
                    "the ship's selection with Fly live");
                AssertNoCapturedTrackingStationErrors(capture, "Tracking Station Evolved's list");
                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "TrackingStationEvolved list: replayPid={0} rowsReplaying={1} rowsPaused={2} popupClicks=2 selectedShip={3} fly=live rebuilds={4} blankFrames={5} frames={6}",
                    pid, rowsReplaying, rowsPaused, ship.persistentId, rebuilds, blankFrames, frames));
            }
        }
    }
}
