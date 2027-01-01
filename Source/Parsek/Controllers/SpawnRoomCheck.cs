using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Does the player's group have room beside the ship that becomes real (design 4.4)? Part against
    /// part, as both will stand at that moment, so that the air between two arms of a station is air. A
    /// member or a ship whose parts are not known is taken as the cube that holds it at any attitude.
    /// Everything is in the world axes of the tick it is built on, about the ship's centre of mass.
    /// </summary>
    internal sealed class SpawnRoomCheck
    {
        /// <summary>Air between the real parts of two ships that is enough to leave the player where they are.</summary>
        internal const float ShapeMarginMeters = 2f;

        /// <summary>More air once the group has to move at all.</summary>
        internal const double ShapeExtraMeters = 3.0;

        private struct Pair
        {
            internal int Member;
            internal ShapeBox Own;
            internal ShapeBox Other;
        }

        private readonly IList<SpawnRoomMember> members;
        private readonly double spawnHalfExtent;
        private readonly float cubePadding;
        private readonly Vector3 alongTrack;
        private readonly List<Pair> pairs = new List<Pair>();
        private readonly List<SpawnRoomMember> asCubes = new List<SpawnRoomMember>();

        /// <summary>Every member is tested part by part.</summary>
        internal bool ByParts => asCubes.Count == 0;
        internal int StationParts { get; }

        /// <param name="station">The ship's boxes as it will stand, null when not known.</param>
        /// <param name="alongTrack">Unit direction of a slide of +1 m.</param>
        internal SpawnRoomCheck(
            IList<SpawnRoomMember> members, double spawnHalfExtent, float cubePadding,
            List<ShapeBox> station, Vector3 alongTrack)
        {
            this.members = members;
            this.spawnHalfExtent = spawnHalfExtent;
            this.cubePadding = cubePadding;
            this.alongTrack = alongTrack;
            StationParts = station?.Count ?? 0;
            for (int m = 0; m < members.Count; m++)
            {
                if (station == null || members[m].Boxes == null)
                {
                    asCubes.Add(members[m]);
                    continue;
                }
                foreach (ShapeBox own in members[m].Boxes)
                    foreach (ShapeBox other in station)
                        if (CanMeetOnTheWay(own, other))
                            pairs.Add(new Pair { Member = m, Own = own, Other = other });
            }
        }

        // A slide changes only the distance along the track, so two parts that pass each other at a
        // distance never meet.
        private bool CanMeetOnTheWay(ShapeBox own, ShapeBox other)
        {
            Vector3 between = own.Center - other.Center;
            Vector3 aside = between - alongTrack * Vector3.Dot(between, alongTrack);
            float reach = own.HalfExtents.magnitude + other.HalfExtents.magnitude + ShapeMarginMeters;
            return aside.sqrMagnitude <= reach * reach;
        }

        /// <summary>Is any member too close to the ship when the group is slid this far? Names the first.</summary>
        internal bool Overlaps(double shiftMeters, out string first)
        {
            Vector3 shift = alongTrack * (float)shiftMeters;
            for (int i = 0; i < pairs.Count; i++)
            {
                ShapeBox own = pairs[i].Own;
                own.Center += shift;
                if (!SpawnCollisionDetector.BoxesMeet(own, pairs[i].Other, ShapeMarginMeters))
                    continue;
                first = members[pairs[i].Member].Name;
                return true;
            }
            return TimeJumpPlacement.OverlapsSpawnAtShift(
                spawnHalfExtent, asCubes, shiftMeters, cubePadding, out first);
        }

        internal SlideResult Slide(double alongTrackOffset) => TimeJumpPlacement.ComputeSpawnRoomSlide(
            alongTrackOffset, shift => Overlaps(shift, out _),
            ByParts ? ShapeExtraMeters : TimeJumpPlacement.SlideMarginMeters);

        /// <summary>
        /// The attitude of a ship that becomes real <paramref name="secondsAhead"/> from now, in the world
        /// axes of now. Stock puts it into the world with its saved attitude over the body's axes
        /// (<c>ProtoVessel.Load</c>), and the body turns east until then, which
        /// <c>ShiftSurfaceRelativeRotation</c> undoes for a positive shift and so does for a negative one.
        /// </summary>
        internal static Quaternion AttitudeAhead(
            Quaternion bodyRotationNow, Quaternion overTheBody, double secondsAhead, CelestialBody body)
            => TrajectoryMath.PureMultiply(bodyRotationNow,
                TrajectoryMath.FrameTransform.ShiftSurfaceRelativeRotation(overTheBody, -secondsAhead, body));

        /// <summary>
        /// Where the ships stand at the spawn, from the reference's state at the click and at the spawn
        /// (body-relative, Zup): everything in the world axes of now, about the reference.
        /// </summary>
        internal sealed class Stand
        {
            private readonly Vector3d refPos0, refVel0, refPos1, refVel1;
            private readonly double clickUT, spawnUT;
            private readonly LocalFrame atSpawn;

            internal Stand(
                Vector3d refPos0, Vector3d refVel0, double clickUT, Vector3d refPos1, Vector3d refVel1, double spawnUT)
            {
                this.refPos0 = refPos0;
                this.refVel0 = refVel0;
                this.clickUT = clickUT;
                this.refPos1 = refPos1;
                this.refVel1 = refVel1;
                this.spawnUT = spawnUT;
                TimeJumpPlacement.TryBuildFrame(refPos1, refVel1, out atSpawn);
            }

            /// <summary>Unit direction of a slide of +1 m.</summary>
            internal Vector3 AlongTrack => (Vector3)TrajectoryMath.SwizzleZupBodyRelativeToWorld(atSpawn.ut);

            internal List<ShapeBox> Station(
                StandingShape shape, Quaternion bodyRotationNow, Quaternion overTheBody, CelestialBody body)
                => Place(shape, AttitudeAhead(bodyRotationNow, overTheBody, spawnUT - clickUT, body), Vector3.zero);

            /// <summary>A ship of the group: at its offset, turned with the orbit as the placement turns it.</summary>
            internal List<ShapeBox> Member(StandingShape shape, Quaternion attitudeNow, Vector3d offset)
            {
                TimeJumpPlacement.Place(atSpawn, Vector3d.zero, Vector3d.zero,
                    new RelativeState { Offset = offset }, out Vector3d at, out _);
                Quaternion attitude = TimeJumpPlacement.DecodeAttitude(
                    TimeJumpPlacement.EncodeAttitude(attitudeNow, refPos0, refVel0), refPos1, refVel1);
                return Place(shape, attitude, (Vector3)TrajectoryMath.SwizzleZupBodyRelativeToWorld(at));
            }
        }

        /// <summary>A ship's boxes where its centre of mass is at <paramref name="at"/> with this attitude.</summary>
        internal static List<ShapeBox> Place(StandingShape shape, Quaternion attitude, Vector3 at)
        {
            if (shape == null)
                return null;
            var placed = new List<ShapeBox>(shape.Boxes.Count);
            foreach (ShapeBox box in shape.Boxes)
                placed.Add(SpawnCollisionDetector.PlaceBox(box, attitude, at));
            return placed;
        }
    }
}
