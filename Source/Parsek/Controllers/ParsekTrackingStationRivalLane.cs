using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The rivals' flights in the Tracking Station (multiplayer design 7.7): the map vessels of the flight
    /// scene (<see cref="RivalMapPresence"/>) and stock's rows for them, over a <see cref="RivalStore"/> of
    /// this scene. There are no ghost meshes here, so it has no engine; it still opens the flights, because
    /// an icon between pad and orbit stands at a recorded point. A fault stops the rivals for the scene and
    /// nothing else.
    /// </summary>
    internal sealed class ParsekTrackingStationRivalLane
    {
        private readonly RaceRuntime race;
        private readonly RivalStore store;
        private readonly RivalPlaces places;
        private readonly Action<int, RivalFlight> replaced;
        private readonly RivalOpenQueue opens;
        private readonly RivalMapPresence map;
        private readonly RivalFilterButtons filters;
        private readonly Func<string, bool> isShown;
        private readonly ParsekLog.Lane log = new ParsekLog.Lane("rival");
        private bool stopped;

        /// <summary>Once a frame. As in flight, the race can come or go after the scene has begun, so the
        /// lane follows it; with no race this is one null check.</summary>
        internal static void Drive(ref ParsekTrackingStationRivalLane current)
        {
            RaceRuntime race = RaceRuntime.Current;
            if (race != null || current != null)
                Drive(ref current, race, Planetarium.GetUniversalTime());
        }

        /// <summary>The same over a race and at a moment of the caller's choice.</summary>
        internal static void Drive(ref ParsekTrackingStationRivalLane current, RaceRuntime race, double ut)
        {
            if (current != null && !ReferenceEquals(current.race, race))
            {
                current.Dispose(sceneEnds: false);
                current = null;
            }
            if (race == null)
                return;
            if (current == null)
                current = new ParsekTrackingStationRivalLane(race);
            current.Tick(ut);
        }

        private ParsekTrackingStationRivalLane(RaceRuntime race)
        {
            this.race = race;
            isShown = race.IsRivalShown;
            opens = new RivalOpenQueue(Open);
            replaced = (slot, before) => map.Replace(places.Flights[slot]);
            ParsekLog.Lane before = ParsekLog.EnterLane(log);
            try
            {
                race.SceneReady(GameScenes.TRACKSTATION, CoastBridgePlayback.LiveBodies);
                store = race.Rivals;
                places = new RivalPlaces(store, CoastBridgePlayback.LiveBodies);
                map = new RivalMapPresence(places.Flights, new RivalStyleSource(store.Looks), isShown, race.IsRivalOnMap);
                filters = new RivalFilterButtons(race, map.CountOf);
                ParsekLog.Info(RivalFlight.LogTag, "station lane built flights="
                    + store.Flights.Count.ToString(CultureInfo.InvariantCulture)
                    + (store.LoopShips.Count > 0 ? " loopShips=" + store.LoopShips.Count.ToString(CultureInfo.InvariantCulture) : ""));
            }
            catch (Exception ex)
            {
                // Kept as a stopped lane: thrown on, it would be built again in every frame.
                Stop("station build", ex);
            }
            finally
            {
                ParsekLog.ExitLane(before);
            }
        }

        internal bool IsStopped => stopped;

        /// <summary>Null when the lane could not be built.</summary>
        internal RivalMapPresence Map => map;

        /// <summary>Null when the lane could not be built.</summary>
        internal RivalFilterButtons Filters => filters;

        private void Tick(double ut)
        {
            if (stopped)
                return;
            ParsekLog.Lane before = ParsekLog.EnterLane(log);
            try
            {
                double lead = RivalLaneFrame.OpenLeadSeconds(TimeWarp.CurrentRate);
                places.Tick(ut, lead, replaced);
                opens.Tick(places.Flights, ut, lead, isShown);
                // Stock builds its list again for a vessel that goes, not for one that is loaded.
                if (map.Tick(ut, Time.realtimeSinceStartup))
                    GhostMapPresence.TryRefreshLiveTrackingStationVesselList("rival-map");
                filters.Tick(Time.realtimeSinceStartup);
            }
            catch (Exception ex)
            {
                Stop("station tick", ex);
            }
            finally
            {
                ParsekLog.ExitLane(before);
            }
        }

        private Func<bool> Open(RivalFlight flight)
        {
            return new RivalFlightLoader.PayloadLoad(flight, store.PathsOf(flight),
                CoastBridgePlayback.LiveBodies, GhostVisualBuilder.IsPartInstalled).Step;
        }

        private void Stop(string where, Exception ex)
        {
            stopped = true;
            ParsekLog.Error(RivalFlight.LogTag, "stopped for this scene: " + where + " threw " + ParsekLog.DescribeException(ex));
            Teardown(sceneEnds: false);
        }

        /// <param name="sceneEnds">Stock's own objects are going too.</param>
        internal void Dispose(bool sceneEnds)
        {
            ParsekLog.Lane before = ParsekLog.EnterLane(log);
            try
            {
                if (!stopped)
                    Teardown(sceneEnds);
                stopped = true;
            }
            finally
            {
                ParsekLog.ExitLane(before);
            }
            race.SceneExit();
        }

        private void Teardown(bool sceneEnds)
        {
            try
            {
                filters?.Dispose();
                map?.Dispose(sceneEnds);
            }
            catch (Exception ex)
            {
                // The caller goes on with the player's own scene end.
                ParsekLog.Error(RivalFlight.LogTag, "station teardown threw " + ParsekLog.DescribeException(ex));
            }
        }
    }
}
