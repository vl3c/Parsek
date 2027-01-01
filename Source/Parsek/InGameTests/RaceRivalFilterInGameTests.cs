using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CommNet;
using HarmonyLib;
using KSP.UI;
using KSP.UI.Screens;
using KSP.UI.Screens.Mapview;
using KSP.UI.TooltipTypes;
using Parsek.TestCommands;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The rivals' filter buttons behind stock's own (multiplayer design 7.7), over the running game's rivals and
    /// its own lane. Its host is a game with rivals in orbit (lane RACE-65); elsewhere it skips.
    /// </summary>
    public class RaceRivalFilterInGameTests
    {
        internal const string Category = "RaceRivalFilter";
        internal const string CategoryTrackingStation = "RaceRivalFilterTrackingStation";
        private const string Tag = "TestRunner";
        private const string NeedsRivals = "Needs a multiplayer game with two or more rivals whose ships are on the map now, at least one in orbit";

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Map view: one button per rival stands behind the CommNet button, in the rival's color, with the name as its hover and the number of ships under it; a click takes that rival's icons and orbit lines off the map and leaves everybody else's, a right click leaves one rival alone, stock's type buttons hide rivals' ships too, and no rival is in the CommNet")]
        public IEnumerator MapButtonsFilterRivals()
        {
            bool entered = !MapView.MapIsEnabled;
            if (entered)
                MapView.EnterMapView();
            yield return new WaitForSecondsRealtime(1.5f);
            ParsekFlightRivalLane lane = ParsekFlight.Instance != null ? ParsekFlight.Instance.RivalLane : null;
            IEnumerator check = Check(lane != null ? lane.Filters : null, lane != null ? lane.Map : null, "map", null);
            while (check.MoveNext())
                yield return check.Current;
            if (entered)
                MapView.ExitMapView();
        }

        [InGameTest(Category = CategoryTrackingStation, Scene = GameScenes.TRACKSTATION,
            Description = "Tracking Station: the same buttons and clicks, and the rows of the list go and come back with the rival")]
        public IEnumerator StationButtonsFilterRivals()
        {
            yield return new WaitForSecondsRealtime(1.5f);
            var addon = UnityEngine.Object.FindObjectOfType<ParsekTrackingStation>();
            ParsekTrackingStationRivalLane lane = addon != null ? addon.RivalLane : null;
            IEnumerator check = Check(lane != null ? lane.Filters : null, lane != null ? lane.Map : null, "station",
                UnityEngine.Object.FindObjectOfType<SpaceTracking>());
            while (check.MoveNext())
                yield return check.Current;
        }

        private static IEnumerator Check(RivalFilterButtons filters, RivalMapPresence map, string where, SpaceTracking station)
        {
            // The lane builds a few map vessels a tick, and the station makes its list again every three seconds meanwhile.
            int seen = -1;
            float still = Time.realtimeSinceStartup, giveUp = still + 40f;
            while (map != null && Time.realtimeSinceStartup - still < 4f && Time.realtimeSinceStartup < giveUp)
            {
                if (map.Count != seen)
                {
                    seen = map.Count;
                    still = Time.realtimeSinceStartup;
                }
                yield return null;
            }
            RaceRuntime race = RaceRuntime.Current;
            MapViewFiltering bar = MapViewFiltering.Instance;
            List<Vessel> lit = ShipsOfRivals().Where(v => HasLine(v)).ToList();
            List<string> players = ShipsOfRivals().Select(PlayerOf).Distinct().ToList();
            if (race == null || filters == null || map == null || bar == null || players.Count < 2 || lit.Count == 0)
            {
                InGameAssert.Skip(NeedsRivals);
                yield break;
            }
            MapViewFiltering.VesselTypeFilter before = MapViewFiltering.vesselTypeFilter;
            string one = PlayerOf(lit[0]), other = players.First(p => p != one);
            try
            {
                IEnumerator open = Open(bar, where);
                while (open.MoveNext()) yield return open.Current;
                MapViewFiltering.SetFilter(MapViewFiltering.VesselTypeFilter.All);
                yield return new WaitForSecondsRealtime(1f);

                IReadOnlyDictionary<string, TrackingStationObjectButton> buttons = filters.Buttons;
                var commNet = (RectTransform)AccessTools.Field(typeof(MapViewFiltering), "commNetRect").GetValue(bar);
                WriteBar(bar, commNet, where);
                IEnumerator shot = Shot("rival-filter-" + where + "-1-all");
                while (shot.MoveNext()) yield return shot.Current;

                // ---- where they stand and what they say; a wrong place is told at the end, after the pictures
                var wrong = new List<string>();
                InGameAssert.AreEqual(race.Seats.Count, buttons.Count, "One button per rival");
                CheckPlaces(wrong, race, bar, buttons, where);
                foreach (RivalSeat seat in race.Seats)
                {
                    TrackingStationObjectButton button = buttons[seat.PlayerId];
                    InGameAssert.IsTrue(button.state, "It is on at first");
                    InGameAssert.IsTrue(button.image.sprite == button.spriteTrue, "It shows its color at first");
                    InGameAssert.AreEqual(seat.Name, button.GetComponent<TooltipController_Text>().textString, "Its hover is the name");
                    InGameAssert.AreEqual(map.CountOf(seat.PlayerId).ToString(CultureInfo.InvariantCulture), button.textCount.text, "Its number");
                }
                InGameAssert.IsTrue(ShipsOfRivals().All(v => v.connection == null || v.connection.Comm == null), "No rival's ship is in the CommNet");
                int rowsOfOne = Rows(station, one), rowsOfOther = Rows(station, other), own = OwnShown();
                if (station != null)
                    InGameAssert.IsTrue(rowsOfOne > 0 && rowsOfOther > 0, "Both have rows");

                // ---- one rival off
                Click(buttons[one], left: true);
                yield return new WaitForSecondsRealtime(0.5f);
                InGameAssert.IsFalse(race.IsRivalOnMap(one) || buttons[one].state, "The click turns it off");
                CheckShown(one, false);
                CheckShown(other, true);
                InGameAssert.AreEqual(own, OwnShown(), "The own ships stay");
                if (station != null)
                {
                    InGameAssert.AreEqual(0, Rows(station, one), "Its rows are gone");
                    InGameAssert.AreEqual(rowsOfOther, Rows(station, other), "The other's rows stay");
                }
                InGameAssert.IsTrue(RaceManifestCodec.ReadRivalsOffMap(race.Session.Local.Show).Contains(one), "It is kept for the next scene");
                InGameAssert.IsTrue(buttons[one].image.sprite == buttons[one].spriteFalse, "It shows its frame");
                shot = Shot("rival-filter-" + where + "-2-one-off", buttons[one]);
                while (shot.MoveNext()) yield return shot.Current;

                // ---- a right click: that one alone, and again all
                Click(buttons[other], left: false);
                yield return new WaitForSecondsRealtime(0.5f);
                foreach (string player in players)
                    CheckShown(player, player == other);
                Click(buttons[other], left: false);
                yield return new WaitForSecondsRealtime(0.5f);
                foreach (string player in players)
                    CheckShown(player, true);
                if (station != null)
                    InGameAssert.AreEqual(rowsOfOne, Rows(station, one), "Its rows are back");

                // ---- stock's own type buttons hide a rival's ship, line and all
                Vessel ship = lit.Find(v => v != null && HasLine(v));
                InGameAssert.IsTrue(ship != null, "A rival's ship is still in orbit");
                var type = (MapViewFiltering.VesselTypeFilter)GhostIconCarrier.ResolveFilterBucket((int)ship.vesselType, true);
                MapViewFiltering.SetFilter(MapViewFiltering.VesselTypeFilter.All & ~type);
                yield return new WaitForSecondsRealtime(0.5f);
                InGameAssert.IsFalse(HasLine(ship) || HasIcon(ship), "Its type's button hides its line and its icon");
                shot = Shot("rival-filter-" + where + "-3-type-off");
                while (shot.MoveNext()) yield return shot.Current;
                MapViewFiltering.SetFilter(MapViewFiltering.VesselTypeFilter.All);
                yield return new WaitForSecondsRealtime(0.5f);
                InGameAssert.IsTrue(HasLine(ship), "And gives them back");

                // ---- a rival hidden in the Space Race window has a grey button that does nothing
                var folder = RaceFolder.ForCurrentSave();
                InGameAssert.IsTrue(RacePlayerSettings.TrySetShown(race.Session, one, false, folder, out string reason), reason);
                yield return new WaitForSecondsRealtime(0.6f);
                InGameAssert.IsFalse(buttons[one].state || buttons[one].GetComponent<Button>().interactable, "It is grey");
                InGameAssert.IsTrue(buttons[one].GetComponent<TooltipController_Text>().textString.EndsWith(RivalMapFilter.HiddenInWindow, StringComparison.Ordinal), "It says why");
                Click(buttons[one], left: true);
                InGameAssert.IsTrue(race.IsRivalOnMap(one) && !buttons[one].state, "A click changes nothing");
                InGameAssert.IsTrue(RacePlayerSettings.TrySetShown(race.Session, one, true, folder, out reason), reason);
                yield return new WaitForSecondsRealtime(0.6f);
                InGameAssert.IsTrue(buttons[one].state, "It is on again with the switch");

                // ---- a game without CommNet has the row end one button earlier
                CommNetUIModeButton mode = UnityEngine.Object.FindObjectOfType<CommNetUIModeButton>();
                InGameAssert.IsTrue(mode != null, "This game has the CommNet button");
                mode.gameObject.SetActive(false);
                try
                {
                    yield return new WaitForSecondsRealtime(0.6f);
                    CheckPlaces(wrong, race, bar, buttons, where + " without commNet");
                }
                finally
                {
                    mode.gameObject.SetActive(true);
                }

                // ---- and a larger window
                int width = Screen.width, height = Screen.height;
                bool full = Screen.fullScreen;
                Screen.SetResolution(1920, 1080, false);
                try
                {
                    yield return new WaitForSecondsRealtime(2f);
                    CheckPlaces(wrong, race, bar, buttons, where + " " + Screen.width.ToString(CultureInfo.InvariantCulture) + "x" + Screen.height.ToString(CultureInfo.InvariantCulture));
                    shot = Shot("rival-filter-" + where + "-4-large", buttons[race.Seats[race.Seats.Count - 1].PlayerId]);
                    while (shot.MoveNext()) yield return shot.Current;
                }
                finally
                {
                    Screen.SetResolution(width, height, full);
                }
                yield return new WaitForSecondsRealtime(1f);
                InGameAssert.IsTrue(wrong.Count == 0, "Where the buttons stand: " + string.Join("; ", wrong));

                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "RaceRivalFilter {0} OK: rivals={1} ships={2} lines={3} rows={4} type={5}",
                    where, buttons.Count, ShipsOfRivals().Count(), lit.Count, rowsOfOne, type));
            }
            finally
            {
                UIMasterController.Instance.DestroyCurrentTooltip();
                race.FilterMap(new HashSet<string>(StringComparer.Ordinal));
                MapViewFiltering.SetFilter(before);
            }
        }

        /// <summary>Each is as large as a stock button, one step behind the button before it, and on the screen.</summary>
        private static void CheckPlaces(List<string> wrong, RaceRuntime race, MapViewFiltering bar, IReadOnlyDictionary<string, TrackingStationObjectButton> buttons, string where)
        {
            CommNetUIModeButton mode = UnityEngine.Object.FindObjectOfType<CommNetUIModeButton>();
            List<Rect> stock = bar.FilterButtons.Where(f => f.button.isActiveAndEnabled).Select(f => OnScreen((RectTransform)f.button.transform)).OrderBy(r => r.center.x).ToList();
            Rect last = stock[stock.Count - 1], commNet = mode != null ? OnScreen((RectTransform)mode.transform) : default(Rect);
            float step = last.center.x - stock[stock.Count - 2].center.x;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "RaceRivalFilter layout {0}: last stock button {1} step={2:F1} commNet {3} rivals {4} screen={5}x{6}",
                where, last, step, mode != null ? commNet.ToString() : "none", string.Join(" ", race.Seats.Select(s => OnScreen((RectTransform)buttons[s.PlayerId].transform).ToString())), Screen.width, Screen.height));
            float before = mode != null ? Mathf.Max(last.center.x, commNet.center.x) : last.center.x;
            foreach (RivalSeat seat in race.Seats)
            {
                Rect at = OnScreen((RectTransform)buttons[seat.PlayerId].transform);
                void Want(bool right, string what)
                {
                    if (!right)
                        wrong.Add(where + ": " + seat.Name + "'s button " + what + ", at " + at);
                }
                Want(buttons[seat.PlayerId].isActiveAndEnabled, "is off");
                Want(Mathf.Abs(at.width - last.width) < 1f && Mathf.Abs(at.height - last.height) < 1f, "is not as large as a stock button");
                Want(Mathf.Abs(at.center.x - before - step) < 1.5f && Mathf.Abs(at.center.y - last.center.y) < 1.5f, "is not one step behind the one before it");
                // Stock's own stick out at the top by a few pixels.
                Want(at.xMin >= 0f && at.xMax <= Screen.width && at.yMin >= 0f && at.center.y < Screen.height - 8f, "is not on the screen");
                before = at.center.x;
            }
        }

        /// <summary>Map view's bar is folded up at first. Its own tab opens it, as a player does.</summary>
        private static IEnumerator Open(MapViewFiltering bar, string where)
        {
            for (int clicks = 0; ; clicks++)
            {
                foreach (UIPanelTransitionToggle toggle in bar.GetComponentsInChildren<UIPanelTransitionToggle>(true))
                    ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "RaceRivalFilter {0}: {1} isPanel={2} index={3} expanded={4} at={5} states={6}", where, toggle.name, toggle == bar.panel,
                        toggle.StateIndex, toggle.expanded, ((RectTransform)toggle.transform).anchoredPosition, string.Join(" ", toggle.states.Select(s => s.name + s.position))));
                Rect last = OnScreen((RectTransform)bar.FilterButtons.Last(f => f.button.isActiveAndEnabled).button.transform);
                if (last.center.y < Screen.height - 8f || clicks == 3 || bar.showHideButton == null)
                    yield break;
                bar.showHideButton.onClick.Invoke();
                yield return new WaitForSecondsRealtime(1.5f);
            }
        }

        /// <summary>What stock's bar is made of, which its code does not say.</summary>
        private static void WriteBar(MapViewFiltering bar, RectTransform commNet, string where)
        {
            ParsekLog.Info(Tag, "RaceRivalFilter bar " + where + ": commNetRect=" + (commNet != null ? commNet.name : "none"));
            var todo = new Stack<KeyValuePair<Transform, int>>();
            todo.Push(new KeyValuePair<Transform, int>(bar.transform, 0));
            for (int lines = 0; todo.Count > 0 && lines < 150; lines++)
            {
                KeyValuePair<Transform, int> next = todo.Pop();
                var rect = next.Key as RectTransform;
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "RaceRivalFilter bar {0}: {1}{2} on={3} {4} [{5}]", where, new string('.', next.Value), next.Key.name,
                    next.Key.gameObject.activeSelf, rect != null ? OnScreen(rect).ToString() + " size=" + rect.sizeDelta : "", string.Join(",", next.Key.GetComponents<Component>().Where(c => c != null).Select(c => c.GetType().Name))));
                if (next.Value < 5)
                    for (int i = next.Key.childCount - 1; i >= 0; i--)
                        todo.Push(new KeyValuePair<Transform, int>(next.Key.GetChild(i), next.Value + 1));
            }
        }

        // As stock's button does it with the mouse over it (TrackingStationObjectButton.Update, decompiled KSP 1.12.5).
        private static void Click(TrackingStationObjectButton button, bool left)
        {
            button.SetState(!button.state);
            (left ? button.OnClickLeft : button.OnClickRight).Invoke();
        }

        private static void CheckShown(string player, bool shown)
        {
            List<Vessel> ships = ShipsOfRivals().Where(v => PlayerOf(v) == player).ToList();
            InGameAssert.IsTrue(ships.Count > 0, "The ships themselves stay, whatever is shown");
            foreach (Vessel ship in ships)
            {
                InGameAssert.AreEqual(shown, MapViewFiltering.CheckAgainstFilter(ship), "Stock's filter of " + ship.vesselName);
                if (!shown)
                    InGameAssert.IsFalse(HasLine(ship) || HasIcon(ship), ship.vesselName + " has neither line nor icon");
            }
            if (shown)
                InGameAssert.IsTrue(ships.Any(HasIcon), "A ship of theirs has its icon");
        }

        private static IEnumerable<Vessel> ShipsOfRivals() =>
            FlightGlobals.Vessels.Where(v => v != null && GhostMapVessels.TryGetForeignOwner(v.persistentId, out _));

        private static string PlayerOf(Vessel v) =>
            GhostMapVessels.TryGetForeignOwner(v.persistentId, out GhostMapVesselOwner owner) ? owner.LaneId : null;

        private static int OwnShown() => FlightGlobals.Vessels.Count(v => v != null
            && !GhostMapVessels.TryGetForeignOwner(v.persistentId, out _) && MapViewFiltering.CheckAgainstFilter(v));

        private static bool HasLine(Vessel v) => v.orbitRenderer != null && v.orbitRenderer.OrbitLine != null && v.orbitRenderer.OrbitLine.active;

        private static bool HasIcon(Vessel v)
        {
            var node = v.orbitRenderer != null ? AccessTools.Field(typeof(OrbitRendererBase), "objectNode").GetValue(v.orbitRenderer) as MapNode : null;
            return node != null && node.VisualIconData.visible;
        }

        private static int Rows(SpaceTracking station, string player) => station == null ? 0
            : Traverse.Create(station).Field("vesselWidgets").GetValue<List<TrackingStationWidget>>().Count(w => w.vessel != null && PlayerOf(w.vessel) == player);

        private static Rect OnScreen(RectTransform of)
        {
            Canvas canvas = of.GetComponentInParent<Canvas>();
            Camera camera = canvas != null ? canvas.worldCamera : null;
            var corners = new Vector3[4];
            of.GetWorldCorners(corners);
            Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]), max = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        // Where the harness looks for the pictures of a run.
        private static IEnumerator Shot(string label, TrackingStationObjectButton hovered = null)
        {
            string dir = Path.Combine(KSPUtil.ApplicationRootPath, TestCommandCaptureScreenshot.ScreenshotsDirName);
            string path = Path.Combine(dir, TestCommandCaptureScreenshot.FileNameFor(label));
            Directory.CreateDirectory(dir);
            if (File.Exists(path))
                File.Delete(path);
            if (hovered != null)
                UIMasterController.Instance.SpawnTooltip(hovered.GetComponent<TooltipController_Text>());
            yield return null;
            // Stock puts the hover beside the mouse in every Update, and no mouse is there.
            ITooltipController hover = UIMasterController.Instance.CurrentTooltip;
            if (hovered != null && hover != null && hover.TooltipPrefabInstanceTransform != null)
            {
                RectTransform tip = hover.TooltipPrefabInstanceTransform;
                Rect of = OnScreen((RectTransform)hovered.transform);
                tip.pivot = Vector2.zero;
                tip.anchoredPosition = new Vector2(of.xMin, of.yMin - 6f) / UIMasterController.Instance.uiScale - new Vector2(0f, tip.rect.height);
            }
            ScreenCapture.CaptureScreenshot(path, TestCommandCaptureScreenshot.DefaultSuperSize);
            float giveUp = Time.realtimeSinceStartup + 10f;
            long length = -1;
            while (Time.realtimeSinceStartup < giveUp)
            {
                yield return new WaitForSecondsRealtime(0.1f);
                long now = File.Exists(path) ? new FileInfo(path).Length : -1;
                if (now > 0 && now == length)
                {
                    UIMasterController.Instance.DestroyCurrentTooltip();
                    yield break;
                }
                length = now;
            }
            ParsekLog.Warn(Tag, "RaceRivalFilter: no picture " + label);
        }
    }
}
