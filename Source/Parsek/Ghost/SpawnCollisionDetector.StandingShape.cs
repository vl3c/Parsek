using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>One part's box, about the root part (or, for a ship an orbit holds, its centre of mass) and
    /// in the root part's axes.</summary>
    internal struct ShapeBox
    {
        public Vector3 Center;
        public Vector3 HalfExtents;
        public Quaternion Rotation;
    }

    /// <summary>
    /// A ship's own shape: a box per part. The one box around all parts
    /// (<see cref="SpawnBox.Local"/>) also covers the empty air beside a mast or between two arms.
    /// </summary>
    internal sealed class StandingShape
    {
        internal readonly List<ShapeBox> Boxes = new List<ShapeBox>();

        /// <summary>No point of any box lies farther than this from the point the boxes are about.</summary>
        internal float Reach;
    }

    /// <summary>
    /// A ship's shape where it stands: the place of its root part and its attitude in the body's own
    /// axes (stock <c>srfRelRotation</c>). <c>default</c> is "not known".
    /// </summary>
    internal struct PlacedShape
    {
        public StandingShape Shape;
        public Quaternion Rotation;
        public double Lat, Lon, Alt;

        public bool Known => Shape != null && Shape.Boxes.Count > 0
            && !double.IsNaN(Lat + Lon + Alt) && !double.IsInfinity(Lat + Lon + Alt);
    }

    // Is a ship's recorded place taken? (owner ruling 2026-12-29: a ship comes back exactly where it
    // stood, and beside it only when something stands in that very place)
    internal static partial class SpawnCollisionDetector
    {
        /// <summary>
        /// Air kept around a ship's own shape at the place it was recorded, for a leg or a panel
        /// that reaches a little out of its box. The distance at which two ships count as touching,
        /// so a ship is either noted as touching or clear.
        /// </summary>
        internal const float OwnShapeMarginMeters = StandingShipCapture.TouchMeters;

        /// <summary>
        /// The shape a VESSEL node describes. A part is as large as its prefab's drag cube (stock
        /// <c>DragCube.Center</c> / <c>Size</c>, the box of its rendered model), at its place and
        /// attitude on the ship. A boat hull has the size its player gave it. An asteroid, a comet and any
        /// other procedural part keep the cube of
        /// <see cref="ResolvePartHalfExtent"/>, because their prefab does not say their size, and so
        /// does a part without a drag cube. Null without a readable part.
        /// </summary>
        internal static StandingShape ReadStandingShape(
            ConfigNode vesselSnapshot, GhostPlaybackLogic.SplashBoxLookup lookup = null)
            => ReadShape(vesselSnapshot, part => GhostPlaybackLogic.ResolveSplashPartBox(part.GetValue("name"), lookup));

        /// <summary>A box per part, sized by <paramref name="boxOf"/> (a PART node's box in the part's axes).</summary>
        private static StandingShape ReadShape(
            ConfigNode vesselSnapshot, Func<ConfigNode, GhostPlaybackLogic.GhostSplashBox> boxOf)
        {
            ConfigNode[] parts = vesselSnapshot?.GetNodes("PART");
            if (parts == null)
                return null;
            var shape = new StandingShape();
            int bySize = 0;
            foreach (ConfigNode part in parts)
            {
                if (!TryParsePartPosition(part, out Vector3 position))
                    continue;
                ShapeBox box = ReadPartBox(part, vesselSnapshot, position, boxOf, out bool sized);
                if (sized) bySize++;
                shape.Boxes.Add(box);
                shape.Reach = Math.Max(shape.Reach, box.Center.magnitude + box.HalfExtents.magnitude);
            }
            ParsekLog.VerboseRateLimited(Tag,
                "standing-shape|" + shape.Boxes.Count.ToString(IC) + "|" + bySize.ToString(IC),
                $"ReadStandingShape: {shape.Boxes.Count.ToString(IC)}/{parts.Length.ToString(IC)} parts, " +
                $"{bySize.ToString(IC)} by their own size, reach={shape.Reach.ToString("F1", IC)}m");
            return shape.Boxes.Count > 0 ? shape : null;
        }

        private static ShapeBox ReadPartBox(
            ConfigNode part, ConfigNode vesselSnapshot, Vector3 position,
            Func<ConfigNode, GhostPlaybackLogic.GhostSplashBox> boxOf, out bool sized)
        {
            sized = false;
            if (ProceduralPartShape.TryReadHullHalfSize(part, out float halfWidth, out float halfLength, out float depth))
            {
                sized = true;
                float factor = GhostPartScale.ResolveFactor(part);
                Quaternion turned = ReadPartRotation(part);
                // The deck is the part's origin and its +Z looks down at the keel.
                return new ShapeBox
                {
                    Center = position + TrajectoryMath.PureRotateVector(turned, new Vector3(0f, 0f, depth * factor / 2f)),
                    HalfExtents = new Vector3(halfWidth, halfLength, depth / 2f) * factor,
                    Rotation = turned,
                };
            }
            bool ownSize = !VesselSnapshotOps.IsRockPartNode(part) && !ProceduralPartShape.TryReadReach(part, out _);
            GhostPlaybackLogic.GhostSplashBox cube = ownSize ? boxOf(part) : default;
            if (!cube.found)
                return new ShapeBox
                {
                    Center = position,
                    HalfExtents = Vector3.one * ResolvePartHalfExtent(part, vesselSnapshot, out _),
                    Rotation = Quaternion.identity,
                };
            sized = true;
            float scale = GhostPartScale.ResolveFactor(part)
                * GhostTestWeightSize.LargestFactor(GhostTestWeightSize.Resolve(part));
            Quaternion rotation = ReadPartRotation(part);
            return new ShapeBox
            {
                Center = position + TrajectoryMath.PureRotateVector(rotation, cube.center * scale),
                HalfExtents = cube.size * (0.5f * scale),
                Rotation = rotation,
            };
        }

        private static Quaternion ReadPartRotation(ConfigNode part)
            => GhostVisualBuilder.TryParseQuaternion(part.GetValue("rot") ?? part.GetValue("rotation"), out Quaternion stored)
                ? TrajectoryMath.SanitizeQuaternion(stored)
                : Quaternion.identity;

        /// <summary>
        /// Do two standing ships come closer than <paramref name="marginMeters"/> anywhere? Part box
        /// against part box, in the body's own axes, so no live body is read and a ship on another's
        /// deck is over it, not in it. Null when a shape or a place is not known. Pure.
        /// </summary>
        internal static bool? StandingShapesMeet(
            PlacedShape a, PlacedShape b, double bodyRadius, float marginMeters)
        {
            if (!a.Known || !b.Known)
                return null;
            Vector3d apart = SurfacePoint(b, bodyRadius) - SurfacePoint(a, bodyRadius);
            if (apart.magnitude > a.Shape.Reach + b.Shape.Reach + marginMeters)
                return false;
            var offset = new Vector3((float)apart.x, (float)apart.y, (float)apart.z);
            List<ShapeBox> boxesB = PlaceBoxes(b, offset);
            foreach (ShapeBox boxA in PlaceBoxes(a, Vector3.zero))
                for (int i = 0; i < boxesB.Count; i++)
                    if (BoxesMeet(boxA, boxesB[i], marginMeters))
                        return true;
            return false;
        }

        /// <summary>A surface place in the body's own axes (stock <c>CelestialBody.GetRelSurfacePosition</c>).</summary>
        private static Vector3d SurfacePoint(PlacedShape ship, double bodyRadius)
        {
            double phi = ship.Lat * Math.PI / 180.0, lambda = ship.Lon * Math.PI / 180.0;
            return new Vector3d(Math.Cos(phi) * Math.Cos(lambda), Math.Sin(phi), Math.Cos(phi) * Math.Sin(lambda))
                * (bodyRadius + ship.Alt);
        }

        private static List<ShapeBox> PlaceBoxes(PlacedShape ship, Vector3 at)
        {
            var placed = new List<ShapeBox>(ship.Shape.Boxes.Count);
            foreach (ShapeBox box in ship.Shape.Boxes)
                placed.Add(PlaceBox(box, ship.Rotation, at));
            return placed;
        }

        /// <summary>A part's box where a ship's root part is at <paramref name="at"/> with this attitude. Pure.</summary>
        internal static ShapeBox PlaceBox(ShapeBox box, Quaternion shipRotation, Vector3 at) => new ShapeBox
        {
            Center = at + TrajectoryMath.PureRotateVector(shipRotation, box.Center),
            HalfExtents = box.HalfExtents,
            Rotation = TrajectoryMath.PureMultiply(shipRotation, box.Rotation),
        };

        /// <summary>
        /// Separating-axis test of two turned boxes: apart when some axis (a face normal of either,
        /// or a normal to an edge of each) shows more than <paramref name="margin"/> between them. Pure.
        /// </summary>
        internal static bool BoxesMeet(ShapeBox a, ShapeBox b, float margin)
        {
            Vector3 between = b.Center - a.Center;
            float reach = a.HalfExtents.magnitude + b.HalfExtents.magnitude + margin;
            if (between.sqrMagnitude > reach * reach)
                return false;
            Vector3[] axesA = Axes(a.Rotation), axesB = Axes(b.Rotation);
            for (int i = 0; i < 3; i++)
                if (ApartAlong(axesA[i], between, a, axesA, b, axesB, margin)
                    || ApartAlong(axesB[i], between, a, axesA, b, axesB, margin))
                    return false;
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    Vector3 cross = Vector3.Cross(axesA[i], axesB[j]);
                    float length = cross.magnitude;
                    // Parallel edges: the face normals have decided it.
                    if (length > 1e-3f && ApartAlong(cross / length, between, a, axesA, b, axesB, margin))
                        return false;
                }
            return true;
        }

        private static Vector3[] Axes(Quaternion rotation) => new[]
        {
            TrajectoryMath.PureRotateVector(rotation, new Vector3(1f, 0f, 0f)),
            TrajectoryMath.PureRotateVector(rotation, new Vector3(0f, 1f, 0f)),
            TrajectoryMath.PureRotateVector(rotation, new Vector3(0f, 0f, 1f)),
        };

        private static bool ApartAlong(
            Vector3 axis, Vector3 between, ShapeBox a, Vector3[] axesA, ShapeBox b, Vector3[] axesB, float margin)
            => Math.Abs(Vector3.Dot(between, axis))
                > HalfLength(axis, a.HalfExtents, axesA) + HalfLength(axis, b.HalfExtents, axesB) + margin;

        private static float HalfLength(Vector3 axis, Vector3 half, Vector3[] axes)
            => Math.Abs(Vector3.Dot(axes[0], axis)) * half.x
                + Math.Abs(Vector3.Dot(axes[1], axis)) * half.y
                + Math.Abs(Vector3.Dot(axes[2], axis)) * half.z;

        /// <summary>
        /// The loaded ships' side of the same question: does the ship, put at <paramref name="placeWorldPos"/>
        /// where it was recorded, meet a collider of a loaded one? By its own shape when that and its
        /// attitude are known; else the box around it with the 5 m of every other spawn check.
        /// A ship placed by its orbit is tested by its own shape too
        /// (<see cref="SpawnBox.OrbitShapeKnown"/>); any other end that is not on the surface
        /// (<paramref name="standing"/> false) takes the 5 m. Both are asked against the ships that are not
        /// loaded at once (<see cref="CheckOverlapOffTheGround"/>); for one on the surface the caller reads
        /// those by their saved parts.
        /// </summary>
        internal static (bool overlap, float closestDistance, string blockerName, Vessel blockerVessel) CheckRecordedPlace(
            Vector3d placeWorldPos, SpawnBox spawnBox, bool standing, uint exemptVesselPid,
            Recording spawningRecording, string site, CelestialBody body, double ut)
        {
            if (!standing || spawnBox.PlacedByOrbit)
                return CheckOverlapOffTheGround(placeWorldPos, spawnBox,
                    RecordedSpotMargin(spawnBox, VesselGhoster.SpawnCollisionPadding),
                    exemptVesselPid, spawningRecording, site, body, ut);
            bool ownShape = spawnBox.Shape != null && spawnBox.WorldRotation.HasValue;
            return CheckOverlapAgainstLoadedVessels(placeWorldPos, spawnBox,
                ownShape ? OwnShapeMarginMeters : VesselGhoster.SpawnCollisionPadding,
                exemptVesselPid, spawningRecording, site, byOwnShape: ownShape, surfaceReturn: true);
        }

        /// <summary>The colliders within <paramref name="margin"/> of any part box of the ship.</summary>
        private static Collider[] PartCollidersInShape(
            Vector3d placeWorldPos, SpawnBox spawnBox, float margin)
        {
            var hits = new HashSet<Collider>();
            Quaternion ship = spawnBox.WorldRotation.Value;
            foreach (ShapeBox box in spawnBox.Shape.Boxes)
            {
                ShapeBox placed = PlaceBox(box, ship, (Vector3)placeWorldPos);
                Collider[] found = PartCollidersIn(
                    placed.Center, placed.HalfExtents + Vector3.one * margin, placed.Rotation);
                if (found != null)
                    hits.UnionWith(found);
            }
            var all = new Collider[hits.Count];
            hits.CopyTo(all);
            return all;
        }
    }
}
