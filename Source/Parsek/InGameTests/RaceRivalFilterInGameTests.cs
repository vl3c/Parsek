using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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
                if (bar.panel != null && !bar.panel.expanded)
                    bar.panel.Expand();
                MapViewFiltering.SetFilter(MapViewFiltering.VesselTypeFilter.All);
                yield return new WaitForSecondsRealtime(1f);

                // ---- where they stand and what they say
                IReadOnlyDictionary<string, TrackingStationObjectButton> buttons = filters.Buttons;
                InGameAssert.AreEqual(race.Seats.Count, buttons.Count, "One button per rival");
                var commNet = (RectTransform)AccessTools.Field(typeof(MapViewFiltering), "commNetRect").GetValue(bar);
                List<Rect> stock = bar.FilterButtons.Where(f => f.button.isActiveAndEnabled).Select(f => OnScreen((RectTransform)f.button.transform)).ToList();
                Rect commNetAt = commNet != null && commNet.gameObject.activeInHierarchy ? OnScreen(commNet) : default(Rect);
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "RaceRivalFilter layout {0}: last stock button x={1:F0} commNet x={2:F0}..{3:F0} rivals x={4}",
                    where, stock.Max(r => r.xMax), commNetAt.xMin, commNetAt.xMax,
                    string.Join(",", race.Seats.Select(s => OnScreen((RectTransform)buttons[s.PlayerId].transform).center.x.ToString("F0", CultureInfo.InvariantCulture)))));
                float left = Mathf.Max(stock.Max(r => r.center.x), commNetAt.center.x);
                foreach (RivalSeat seat in race.Seats)
                {
                    TrackingStationObjectButton button = buttons[seat.PlayerId];
                    Rect at = OnScreen((RectTransform)button.transform);
                    InGameAssert.IsTrue(at.center.x > left + 1f && at.xMax <= Screen.width, "It stands behind the one before it and on the screen, at " + at);
                    InGameAssert.IsTrue(stock.All(r => Mathf.Abs(r.center.x - at.center.x) > 0.6f * at.width), "It covers no stock button");
                    left = at.center.x;
                    InGameAssert.IsTrue(button.state, "It is on at first");
                    InGameAssert.AreEqual(seat.Name, button.GetComponent<TooltipController_Text>().textString, "Its hover is the name");
                    InGameAssert.AreEqual(map.CountOf(seat.PlayerId).ToString(CultureInfo.InvariantCulture), button.textCount.text, "Its number");
                }
                InGameAssert.IsTrue(ShipsOfRivals().All(v => v.connection == null || v.connection.Comm == null), "No rival's ship is in the CommNet");
                int rowsOfOne = Rows(station, one), rowsOfOther = Rows(station, other), own = OwnShown();
                if (station != null)
                    InGameAssert.IsTrue(rowsOfOne > 0 && rowsOfOther > 0, "Both have rows");
                IEnumerator shot = Shot("rival-filter-" + where + "-1-all");
                while (shot.MoveNext()) yield return shot.Current;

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
                UIMasterController.Instance.SpawnTooltip(buttons[one].GetComponent<TooltipController_Text>());
                shot = Shot("rival-filter-" + where + "-2-one-off");
                while (shot.MoveNext()) yield return shot.Current;
                UIMasterController.Instance.DestroyCurrentTooltip();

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
        private static IEnumerator Shot(string label)
        {
            string dir = Path.Combine(KSPUtil.ApplicationRootPath, TestCommandCaptureScreenshot.ScreenshotsDirName);
            string path = Path.Combine(dir, TestCommandCaptureScreenshot.FileNameFor(label));
            Directory.CreateDirectory(dir);
            if (File.Exists(path))
                File.Delete(path);
            yield return null;
            ScreenCapture.CaptureScreenshot(path, TestCommandCaptureScreenshot.DefaultSuperSize);
            float giveUp = Time.realtimeSinceStartup + 10f;
            long length = -1;
            while (Time.realtimeSinceStartup < giveUp)
            {
                yield return new WaitForSecondsRealtime(0.1f);
                long now = File.Exists(path) ? new FileInfo(path).Length : -1;
                if (now > 0 && now == length)
                    yield break;
                length = now;
            }
            ParsekLog.Warn(Tag, "RaceRivalFilter: no picture " + label);
        }
    }
}
