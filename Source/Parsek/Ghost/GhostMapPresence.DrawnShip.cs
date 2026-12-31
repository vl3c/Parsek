using System;
using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // Where the map has one ship of a set of loop units, asked of any set and not only of the one that is drawn.
    internal static partial class GhostMapPresence
    {
        private static readonly LoopTurnBackBodiesCache drawnShipTurnBodies = new LoopTurnBackBodiesCache();

        /// <summary>A ship as the map draws it.</summary>
        internal struct DrawnShip
        {
            internal string BodyName;
            /// <summary>The recorded time it is drawn at, and the one of the orbit it is read off: another one while it burns or
            /// waits off its orbits.</summary>
            internal double HeadUT, OrbitUT;
            /// <summary>The orbits its launch flies, and its state on them: as the list has it, and turned as it is drawn.</summary>
            internal List<OrbitSegment> Orbits;
            internal Vector3d Own, OwnSpeed, Place, Speed;
            /// <summary>It goes round a waiting orbit while its recorded time stands.</summary>
            internal bool Circles;
            /// <summary>How far ahead of its recorded time it is on its orbit.</summary>
            internal double LeadSeconds;
            /// <summary>Drawn from its samples (a climb, a burn, beside another vessel), not on an orbit.</summary>
            internal bool OnSamples;
            /// <summary>In its last minutes before a dock, when the flight scene draws it from the station it comes to.</summary>
            internal bool AtItsStation;
        }

        /// <summary>
        /// Reads row <paramref name="index"/> of <paramref name="rows"/> off <paramref name="units"/>, a view of the runs in the air
        /// (<see cref="GhostPlaybackLogic.LoopUnitSet.TimedAt"/>), in the order the map does. <paramref name="like"/> asks
        /// for the orbit another set had it on (its body, and as far from its head), null for its own. False when it is not drawn or has no orbit.
        /// </summary>
        internal static bool TryReadDrawnShip(
            GhostPlaybackLogic.LoopUnitSet units, IReadOnlyList<Recording> rows, int index, double liveUT, DrawnShip? like,
            IStationGeometrySource bodies, out DrawnShip ship)
        {
            ship = default(DrawnShip);
            Recording rec = rows[index];
            double head = GhostPlaybackLogic.ResolveTrackingStationSampleUT(index, rec.StartUT, rec.EndUT, liveUT, units, out bool hidden);
            if (hidden)
                return false;
            // The flight scene slides a ship along to its station by the moment, the map in steps.
            LoopStationApproachFrame approach = default(LoopStationApproachFrame);
            if (units.TryGetUnitForMember(index, out GhostPlaybackLogic.LoopUnit unit) && unit.StationApproachOf(index) != null
                && !(unit.HasDescentTrigger && unit.IsDescentMember(index))
                && GhostPlaybackLogic.TryComputeUnitLoopUT(unit, liveUT, out double loopUT, out _))
                approach = GhostPlaybackEngine.ResolveStationApproachFrame(unit, index, liveUT, loopUT);
            bool slides = approach.IsActive && approach.Stretch != StationApproachStretch.Docked;
            if (slides)
                head = approach.PositionUT;
            ship.AtItsStation = approach.Stretch == StationApproachStretch.HandOver || approach.Stretch == StationApproachStretch.Final;
            ship.HeadUT = head;
            ship.Orbits = ResolveEffectiveMapOrbitSegments(index, rec.RecordingId, rec.OrbitSegments, liveUT, units);
            ship.Circles = GhostPlaybackLogic.TryGetCirclingOrbit(index, rec, liveUT, head, units, out LoopCircling circling);
            string onlyBody = like?.BodyName;
            double aside = like.HasValue ? like.Value.OrbitUT - like.Value.HeadUT : 0.0, ut = head + aside;
            if (TryReadOnSamples(units, rows, index, rec, liveUT, head, onlyBody, bodies, ref ship))
                return true;
            if (rec.OrbitSegments == null)
                return false;
            OrbitSegment? on = TrajectoryMath.FindOrbitSegmentForMapDisplay(ship.Orbits, ut);
            if (!on.HasValue || (onlyBody != null && !string.Equals(on.Value.bodyName, onlyBody, StringComparison.Ordinal)))
            {
                if (!PathCrossOver.TryNearestOrbit(ship.Orbits, onlyBody, ut, out OrbitSegment nearest, out double at))
                    return false;
                on = nearest;
                ut = like.HasValue ? ut : at;
            }
            CelestialBody body = FindBodyByName(on.Value.bodyName);
            TrajectoryMath.BoundaryFrame.BodyRotation? rotation = bodies.BodyRotationOf(on.Value.bodyName);
            if (ReferenceEquals(body, null) || !rotation.HasValue)
                return false;
            OrbitSegment drawn = GhostPlaybackLogic.TurnMapTailSegment(
                rec, on.Value, liveUT - head, body, "path-cross-over",
                ResolveMapConicTurnBack(index, on.Value, liveUT - head, units, rows, liveUT));
            double lead = slides ? approach.CoastLeadSeconds : ship.Circles ? circling.LeadSeconds
                : GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(index, liveUT, head, units, rec);
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(on.Value, rotation.Value.GravParameter, out TwoBodyOrbit own)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(drawn, rotation.Value.GravParameter, out TwoBodyOrbit turned))
                return false;
            ship.BodyName = on.Value.bodyName;
            ship.OrbitUT = ut;
            ship.LeadSeconds = lead;
            own.GetStateAtUT(ut + lead, out ship.Own, out ship.OwnSpeed);
            turned.GetStateAtUT(ut + lead, out ship.Place, out ship.Speed);
            return true;
        }

        // The samples at the head as the map's plain marker and the flight scene read them. An orbit is flown wherever the list has one.
        private static bool TryReadOnSamples(
            GhostPlaybackLogic.LoopUnitSet units, IReadOnlyList<Recording> rows, int index, Recording rec, double liveUT, double head,
            string onlyBody, IStationGeometrySource bodies, ref DrawnShip ship)
        {
            foreach (OrbitSegment s in ship.Orbits ?? new List<OrbitSegment>())
                if (head >= s.startUT && head <= s.endUT)
                    return false;
            Recording drawn = GhostPlaybackLogic.DrawnRecording(units, index, rec, liveUT, headUT: head);
            int cached = -1;
            GhostMapPlacementResolver.PlacementPlan plan = GhostMapPlacementResolver.Plan(drawn, head, ref cached);
            if (plan.Refusal != GhostMapPlacementResolver.PlacementRefusal.None || plan.Source != GhostMapPlacementResolver.PlacementSource.Samples
                || (onlyBody != null && !string.Equals(plan.BodyName, onlyBody, StringComparison.Ordinal)))
                return false;
            CelestialBody body = FindBodyByName(plan.BodyName);
            TrajectoryMath.BoundaryFrame.BodyRotation? rotation = bodies.BodyRotationOf(plan.BodyName);
            if (ReferenceEquals(body, null) || !rotation.HasValue || !TrajectoryMath.BoundaryFrame.IsUsable(rotation.Value))
                return false;
            BodyFixedTurn turn = GhostMapPlacementResolver.ResolvePlacementShiftSeconds(
                plan, GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(index, liveUT, head, units),
                GhostPlaybackLogic.ResolveSampleLoopTurnBack(index, liveUT, head, rows, units, drawnShipTurnBodies));
            TrajectoryPoint at = plan.Sampled, next = plan.Sampled;
            at.ut = head;
            next.ut = head;
            // Any second place tells how the drawn one is turned against the recorded one.
            next.longitude += 1.0;
            next.latitude *= 0.5;
            Vector3d Live(TrajectoryPoint p)
            {
                double lat = p.latitude, lon = p.longitude;
                turn.TurnPlace(ref lat, ref lon, body);
                p.latitude = lat;
                p.longitude = lon;
                p.ut = liveUT;
                return StationLeaveCoast.Lift(p, rotation.Value);
            }
            ship.BodyName = plan.BodyName;
            ship.OrbitUT = head;
            ship.OnSamples = true;
            ship.Own = StationLeaveCoast.Lift(at, rotation.Value);
            ship.OwnSpeed = StationLeaveCoast.Lift(next, rotation.Value) - ship.Own;
            ship.Place = Live(at);
            ship.Speed = Live(next) - ship.Place;
            return true;
        }
    }
}
