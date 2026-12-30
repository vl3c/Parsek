using System;
using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // Where the map has one ship of a set of loop units, asked of any set and not only of the one that is drawn.
    internal static partial class GhostMapPresence
    {
        /// <summary>A ship on an orbit, as the map draws it.</summary>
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
            if (hidden || rec.OrbitSegments == null)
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
            ship.HeadUT = head;
            ship.Orbits = ResolveEffectiveMapOrbitSegments(index, rec.RecordingId, rec.OrbitSegments, liveUT, units);
            ship.Circles = GhostPlaybackLogic.TryGetCirclingOrbit(index, rec, liveUT, head, units, out LoopCircling circling);
            string onlyBody = like?.BodyName;
            double aside = like.HasValue ? like.Value.OrbitUT - like.Value.HeadUT : 0.0, ut = head + aside;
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
            own.GetStateAtUT(ut + lead, out ship.Own, out ship.OwnSpeed);
            turned.GetStateAtUT(ut + lead, out ship.Place, out ship.Speed);
            return true;
        }
    }
}
