using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;

namespace Parsek.Tests.LoopRules
{
    /// <summary>A flight <see cref="FlightForge"/> made: its committed rows, the stations it docks with, and what truly happens
    /// in it.</summary>
    internal sealed class ForgedFlight
    {
        private readonly List<FlightForge.Piece> pieces;
        private readonly ForgeSky sky;

        internal string Name = "forged flight";
        /// <summary>The row in which the ship waits for the lander it let go (<see cref="MotherShip"/>); null with one ship.</summary>
        internal string WaitingRowId;
        internal readonly RecordingTree Tree;
        internal readonly List<Recording> Committed;
        internal readonly List<ForgedStation> Stations;
        internal readonly List<ForgedEvent> Itinerary;

        internal ForgedFlight(RecordingTree tree, List<Recording> committed, List<ForgedStation> stations, List<ForgedEvent> itinerary,
            List<FlightForge.Piece> pieces, ForgeSky sky)
        {
            Tree = tree;
            Committed = committed;
            Stations = stations;
            Itinerary = itinerary;
            this.pieces = pieces;
            this.sky = sky;
        }

        internal double StartUT => pieces[0].StartUT;
        /// <summary>Of a flight of several ships: when the last of them ends; the pieces are those of the first.</summary>
        internal double OtherShipsEndUT;
        internal double EndUT => Math.Max(pieces[pieces.Count - 1].EndUT, OtherShipsEndUT);
        internal IReadOnlyList<FlightForge.Piece> Pieces => pieces;

        /// <summary>Where the ship truly is at a time of the flight: the body, and the place relative to it in the stored frame
        /// (<see cref="ForgeConic"/>), which is what <c>LoopWorld.OrbitPos</c> gives in a world whose Zup angle is 0.</summary>
        internal Vector3d TruePlace(double ut, out string body)
        {
            FlightForge.Piece p = pieces.LastOrDefault(x => x.StartUT <= ut) ?? pieces[0];
            body = p.Body;
            if (p.Kind == FlightForge.PieceKind.Ground)
                return sky.ToSky(p.Body, ForgeSky.Dir(p.Lat, p.Lon), ut) * (sky.Radius(p.Body) + p.Alt);
            return p.Path != null ? p.Path(ut) : p.Conic.Pos(ut);
        }

        internal void AddStationsTo(LoopWorld world)
        {
            foreach (ForgedStation s in Stations.Where(s => !s.Gone))
                if (s.OnGround) world.AddBase(s.Pid, s.LaunchGuid, s.Name, s.Body, s.Lat, s.Lon, s.Alt);
                else world.AddStation(s.Pid, s.LaunchGuid, s.Name, s.Orbit);
        }

        /// <summary>Puts the flight in the <see cref="RecordingStore"/>, beside what is there, as committed.</summary>
        internal void PutInStore()
        {
            RecordingStore.AddCommittedTreeForTesting(Tree);
            foreach (Recording r in Committed) RecordingStore.AddRecordingWithTreeForTesting(r);
        }

        /// <summary>The flight looped as the player loops it: as often as it can, on true transfer windows, switched on at the
        /// recording's end. A flight that starts at a station has the dock before it left out, so it starts at the undock.
        /// </summary>
        internal Mission AsLoopMission()
        {
            var m = new Mission("m-" + Tree.Id, Tree.Id, Name)
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0, LoopAnchorUT = EndUT, LoopTrueWindowsFromUT = EndUT,
            };
            if (Itinerary[0].Kind == ForgedEventKind.Dock)
                LeaveOutBefore(MissionCompositionBuilder.Build(MissionStructureBuilder.Build(Tree)), Itinerary.First(e => e.Kind == ForgedEventKind.Undock).UT, m);
            return m;
        }

        // What the player unticks in the mission: every part that ends at the first undock, and the station's own seconds after it.
        private void LeaveOutBefore(IEnumerable<MissionCompositionNode> nodes, double undock, Mission m)
        {
            foreach (MissionCompositionNode n in nodes)
            {
                bool stationAfter = Math.Abs(n.StartUT - undock) < 0.01 && Tree.Recordings.TryGetValue(n.HeadLegId ?? "", out Recording r)
                    && r.VesselPersistentId == Stations[0].Pid;
                if (n.IsSelectable && (n.EndUT <= undock + 0.01 || stationAfter)) m.ExcludedIntervalKeys.Add(n.HeadLegId);
                LeaveOutBefore(n.Children, undock, m);
            }
        }

        /// <summary>The supply route the route window would offer for the flight, switched on at the recording's end; null with
        /// the product's own reason when it offers none.</summary>
        internal Route AsRoute(out string refusal)
        {
            refusal = null;
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(Tree);
            if (!analysis.IsEligible)
            {
                refusal = analysis.Status + " " + analysis.RejectDetail;
                return null;
            }
            Route route = RouteBuilder.BuildRoute(analysis, Tree, new RouteBuilder.RouteCreationInputs { Name = Name, DispatchIntervalSeconds = 1.0 },
                Game.Modes.SANDBOX, () => "route-" + Tree.Id, RouteStatus.Paused, allowIntervalBelowTransit: true).Route;
            if (route == null) { refusal = "no route built"; return null; }
            route.DispatchInterval = route.TransitDuration;
            route.LoopAnchorUT = EndUT;
            route.Status = RouteStatus.Active;
            return route;
        }
    }
}
