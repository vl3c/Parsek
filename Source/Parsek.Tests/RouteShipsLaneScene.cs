using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Parsek.Logistics;
using Parsek.MapRender;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;

namespace Parsek.Tests
{
    /// <summary>
    /// What the scenes draw of the routes in the store while a lane is flown dry (<see cref="RouteLaneDryFlight"/>): the
    /// production selection, unit build and live view of every look, in the order the three scenes run them, and the real
    /// crossing census over the orbits the map draws of every ship.
    /// </summary>
    internal sealed class RouteShipsLaneScene
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ReplayLaneModel m;
        private readonly List<string> log;
        private readonly Dictionary<int, KeyValuePair<ReplayLaneModel, SeamCrossingTracker>> ships =
            new Dictionary<int, KeyValuePair<ReplayLaneModel, SeamCrossingTracker>>();
        private string signature;
        private GhostPlaybackLogic.LoopUnitSet built, live;

        internal RouteShipsLaneScene(ReplayLaneModel model, List<string> log)
        {
            m = model;
            this.log = log;
            PlaybackRows.Publish(null); // the model's own loop published its ships
        }

        /// <summary>A scene load: nothing of the last scene stays.</summary>
        internal void NewScene()
        {
            signature = null;
            built = live = null;
            ships.Clear();
            PlaybackRows.Clear();
        }

        /// <summary>One frame of <paramref name="scene"/>.</summary>
        internal void Look(double ut, string scene)
        {
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            List<Mission> missions = RouteGhostDriverSelector.SelectGhostDrivingBackingMissions(RouteStore.CommittedRoutes, ut).ToList();
            string now = MissionLoopUnitBuilder.BuildSignature(missions, trees, committed, 30.0, m.World.Bodies, TransitedBodyRotationMode.Loose);
            if (now != signature)
            {
                signature = now;
                built = MissionLoopUnitBuilder.Build(missions, trees, committed, 30.0, m.World.Bodies, TransitedBodyRotationMode.Loose).WithFallCopies();
                ReaimPlaybackResolver.Shared.OnLoopUnitsRebuilt();
                ships.Clear();
            }
            PlaybackRows.Publish(built.Ships?.Rows);
            PlaybackRows.Refresh();
            live = MissionLoopUnitBuilder.ResolveLiveUnits(scene, built, live, ut, PlaybackRows.All, missions);
            GhostMapPresence.NoteMapLoopUnits(live);
            foreach (GhostPlaybackLogic.LoopUnit unit in live.UnitsByOwner.Values)
            {
                if (!ships.TryGetValue(unit.OwnerIndex, out KeyValuePair<ReplayLaneModel, SeamCrossingTracker> ship))
                {
                    ReplayLaneModel model = m.PlayedBy(unit.OwnerIndex, unit);
                    ships[unit.OwnerIndex] = ship = new KeyValuePair<ReplayLaneModel, SeamCrossingTracker>(model, model.NewCensus());
                }
                foreach (SeamCrossingTracker.Crossing c in ship.Key.ObserveAt(ship.Value, ut))
                    log.Add("[Parsek][VERBOSE][MapRender] " + SeamCrossingTracker.FormatCrossing(c));
            }
        }

        /// <summary>When the ships that are drawn left.</summary>
        internal double[] LaunchesDrawn(double ut) => live.UnitsByOwner.Values.Select(u => GhostPlaybackLogic.LastLoopLaunchUT(u, ut)).OrderBy(x => x).ToArray();

        /// <summary>The rows the Tracking Station makes a map vessel of when it opens (<c>CreateGhostVesselsFromCommittedRecordings</c>):
        /// in their window on the loop's clock, on an orbit there.</summary>
        internal int OnTheMap(double ut)
        {
            int n = 0;
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            for (int i = 0; i < rows.Count; i++)
            {
                double at = GhostPlaybackLogic.ResolveTrackingStationSampleUT(i, rows[i].StartUT, rows[i].EndUT, ut, live, out bool hidden);
                if (!hidden && live.TryGetUnitForMember(i, out _) && rows[i].OrbitSegments.Any(s => s.startUT <= at && at < s.endUT)) n++;
            }
            return n;
        }

        /// <summary>When each of the first launches leaves, crosses every edge and docks, to write a lane's stops from.</summary>
        internal string Where(Route route, int launches)
        {
            var o = new StringBuilder();
            if (built?.Ships == null || !built.Ships.TryGet(built.UnitsByOwner.Keys.Min(), out GhostPlaybackLogic.FlightShips flight)) return "one ship\n";
            for (long launch = 0; launch < launches; launch++)
            {
                if (!flight.TryGetShip(launch, out int ship, out long cycle)) continue;
                ReplayLaneModel of = m.PlayedBy(flight[ship].OwnerIndex, flight[ship]);
                o.Append("launch ").Append(launch).Append(" ship ").Append(ship).Append("/u").Append(cycle).Append(" leaves ")
                    .Append(flight[ship].Launches.LaunchUT(cycle).ToString("F2", IC));
                foreach (ReplayLaneModel.Edge e in of.Edges())
                    o.Append(", ").Append(e.From).Append('>').Append(e.To).Append(' ').Append(of.LiveAt(cycle, e.UT).ToString("F2", IC))
                        .Append(' ').Append(of.Cross(e, cycle).Verdict);
                o.Append(", docks ").Append(of.LiveAt(cycle, route.RecordedDockUT).ToString("F2", IC)).Append('\n');
            }
            return o.ToString();
        }
    }
}
