using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using CommNet;
using HarmonyLib;
using KSP.UI.Screens;
using Parsek.Display;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    // The map's vessel type filters hide a replayed ship whole, as they hide a real one (todo
    // MAP-FILTER-LEAVES-REPLAY-LINES): the stock orbit line, which Parsek switches on again every
    // frame, and the lines Parsek draws itself. Read off the lines, in the flight map and in the
    // Tracking Station, where nothing is let through as a target. Needs a replay with both kinds of
    // line on the map: lane MTF-1 puts a looped Mun mission there.
    public class MapTypeFilterInGameTests
    {
        private const float WaitForLinesSeconds = 20f;
        private const int SettleFrames = 5;
        private const int WatchedFrames = 10;

        [InGameTest(Category = "MapTypeFilter", Scene = GameScenes.FLIGHT,
            Description = "With its vessel type off in the map's filters a replayed ship has no orbit line and no flight path on the flight map; as the target it has its orbit line back")]
        public IEnumerator FilteredReplay_HasNoLines_FlightMap() => Run(inFlight: true);

        [InGameTest(Category = "MapTypeFilter", Scene = GameScenes.TRACKSTATION,
            Description = "With its vessel type off in the filters a replayed ship has no orbit line and no flight path in the Tracking Station; the row of a selected replay stays lit when the list is built again")]
        public IEnumerator FilteredReplay_HasNoLines_TrackingStation() => Run(inFlight: false);

        private struct Lines
        {
            internal int Stock;
            internal int Drawn;
            internal Vessel StockShip;
        }

        private static IEnumerator Run(bool inFlight)
        {
            if (MapViewFiltering.Instance == null)
            {
                InGameAssert.Skip("the map's filter bar is not up");
                yield break;
            }
            MapViewFiltering.VesselTypeFilter filterBefore = MapViewFiltering.vesselTypeFilter;
            ITargetable targetBefore = inFlight ? FlightGlobals.fetch.VesselTarget : null;
            bool mapWasOn = MapView.MapIsEnabled;
            Lines before = default(Lines), hidden = default(Lines), targeted = default(Lines);
            int rowsLit = -1;
            CommNetUI.DisplayMode viewBefore = CommNetUI.ModeTrackingStation, viewAfter = viewBefore;
            bool commNet = CommNetUI.Instance != null && CommNetNetwork.Instance != null;
            try
            {
                if (inFlight)
                {
                    FlightGlobals.fetch.SetVesselTarget(null, true);
                    if (!mapWasOn)
                        MapView.EnterMapView();
                }
                float deadline = Time.realtimeSinceStartup + WaitForLinesSeconds;
                do
                {
                    yield return new WaitForEndOfFrame();
                    before = ReadLines();
                }
                while ((before.Stock == 0 || before.Drawn == 0) && Time.realtimeSinceStartup < deadline);
                if (before.Stock == 0 || before.Drawn == 0)
                    InGameAssert.Skip(string.Format(CultureInfo.InvariantCulture,
                        "needs a replay with an orbit line and a flight path on the map: orbitLines={0} drawnLines={1}",
                        before.Stock, before.Drawn));

                MapViewFiltering.SetFilter(WithoutReplayTypes());
                for (int f = 0; f < SettleFrames; f++)
                    yield return null;
                for (int f = 0; f < WatchedFrames; f++)
                {
                    yield return new WaitForEndOfFrame();
                    Lines now = ReadLines();
                    hidden.Stock = Mathf.Max(hidden.Stock, now.Stock);
                    hidden.Drawn = Mathf.Max(hidden.Drawn, now.Drawn);
                }

                if (inFlight && before.StockShip != null)
                {
                    FlightGlobals.fetch.SetVesselTarget(before.StockShip, true);
                    for (int f = 0; f < SettleFrames; f++)
                        yield return null;
                    yield return new WaitForEndOfFrame();
                    targeted = ReadLines();
                    FlightGlobals.fetch.SetVesselTarget(null, true);
                }

                MapViewFiltering.SetFilter(filterBefore);
                for (int f = 0; f < SettleFrames; f++)
                    yield return null;
                yield return new WaitForEndOfFrame();
                Lines after = ReadLines();

                if (!inFlight)
                    rowsLit = RowsLitAfterARebuild(before.StockShip, filterBefore);
                if (!inFlight && commNet)
                {
                    // What a click on the replay does to the CommNet view.
                    CommNetUI.ModeTrackingStation = CommNetUI.DisplayMode.Path;
                    CommNetUI.Instance.SetDisplayVessel(before.StockShip);
                    for (int f = 0; f < SettleFrames; f++)
                        yield return null;
                    viewAfter = CommNetUI.ModeTrackingStation;
                }

                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "MapTypeFilter scene={0} shown={1}+{2} hidden={3}+{4} asTarget={5}+{6} shownAgain={7}+{8} rowsLit={9} commNetView={10} (orbit lines + Parsek's own)",
                    HighLogic.LoadedScene, before.Stock, before.Drawn, hidden.Stock, hidden.Drawn,
                    targeted.Stock, targeted.Drawn, after.Stock, after.Drawn, rowsLit,
                    inFlight || !commNet ? "-" : viewAfter.ToString()));
                InGameAssert.AreEqual(0, hidden.Stock, "orbit lines of replays the filter hides");
                InGameAssert.AreEqual(0, hidden.Drawn, "flight paths of replays the filter hides");
                InGameAssert.IsTrue(after.Stock > 0 && after.Drawn > 0, "the lines are back with the filter");
                if (inFlight)
                    InGameAssert.AreEqual(1, targeted.Stock, "the target's orbit line shows whatever its type");
                else
                {
                    InGameAssert.AreEqual(1, rowsLit, "the selected replay's row after the list was built again");
                    if (commNet)
                        InGameAssert.AreEqual(CommNetUI.DisplayMode.Path, viewAfter, "the CommNet view with a replay selected");
                }
            }
            finally
            {
                MapViewFiltering.SetFilter(filterBefore);
                if (inFlight)
                {
                    FlightGlobals.fetch.SetVesselTarget(targetBefore, true);
                    if (!mapWasOn && MapView.MapIsEnabled)
                        MapView.ExitMapView();
                }
                else
                {
                    GhostTrackingStationSelection.ClearSelectedGhost("ingame-test");
                    CommNetUI.ModeTrackingStation = viewBefore;
                    if (CommNetUI.Instance != null)
                        CommNetUI.Instance.SetDisplayVessel();
                }
            }
        }

        // Every type but those a replay shows, also one that has no map vessel now.
        private static MapViewFiltering.VesselTypeFilter WithoutReplayTypes()
        {
            int replays = 0;
            foreach (uint pid in GhostMapPresence.ghostMapVesselPids)
                if (FlightGlobals.FindVessel(pid, out Vessel v) && v != null)
                    replays |= GhostIconCarrier.ResolveFilterBucket((int)v.vesselType, true);
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            for (int i = 0; i < rows.Count; i++)
                replays |= GhostIconCarrier.ResolveFilterBucket((int)GhostMapPresence.ResolveShownType(rows[i]), true);
            return (MapViewFiltering.VesselTypeFilter)((int)MapViewFiltering.VesselTypeFilter.All & ~replays);
        }

        private static Lines ReadLines()
        {
            var read = new Lines();
            foreach (uint pid in GhostMapPresence.ghostMapVesselPids)
            {
                if (!FlightGlobals.FindVessel(pid, out Vessel v) || v == null
                    || v.orbitRenderer == null || v.orbitRenderer.OrbitLine == null || !v.orbitRenderer.OrbitLine.active)
                    continue;
                read.Stock++;
                if (read.StockShip == null)
                    read.StockShip = v;
            }
            int drawn = 0;
            GhostTrajectoryPolylineRenderer.VisitCachedLegs((id, index, leg) => { if (leg.vectorLine.active) drawn++; });
            GhostTrajectoryPolylineRenderer.VisitCachedForwardArcs((id, secondary, index, arc) => { if (arc.vectorLine.active) drawn++; });
            GhostTrajectoryPolylineRenderer.VisitCachedBridgeLines(bridge => { if (bridge.Line.active) drawn++; });
            read.Drawn = drawn;
            return read;
        }

        // A click on a filter button builds the list again. Selecting goes through stock's own method,
        // as a click on the row does.
        private static int RowsLitAfterARebuild(Vessel replay, MapViewFiltering.VesselTypeFilter filter)
        {
            SpaceTracking tracking = Object.FindObjectOfType<SpaceTracking>();
            InGameAssert.IsNotNull(tracking, "no SpaceTracking in the Tracking Station");
            InGameAssert.IsTrue(replay != null, "no replay to select");
            AccessTools.Method(typeof(SpaceTracking), "SetVessel").Invoke(tracking, new object[] { replay, true });
            MapViewFiltering.SetFilter(filter ^ MapViewFiltering.VesselTypeFilter.Flags);
            MapViewFiltering.SetFilter(filter);
            var rows = (List<TrackingStationWidget>)AccessTools.Field(typeof(SpaceTracking), "vesselWidgets").GetValue(tracking);
            int lit = 0;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] != null && rows[i].toggle != null && rows[i].toggle.isOn)
                {
                    lit++;
                    InGameAssert.IsTrue(rows[i].vessel == replay, "another ship's row is lit: " + rows[i].vessel?.vesselName);
                }
            return lit;
        }
    }
}
