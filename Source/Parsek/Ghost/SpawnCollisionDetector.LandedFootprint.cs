using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The ground a landed craft covers, seen from above: its spawn box projected on the east /
    /// north plane, in metres about the spot its root part stands on. A turned box projects to a
    /// six-sided shape at most, fully described by its centre and the three projected half edges.
    /// <c>default</c> is "size not known" and covers nothing.
    /// </summary>
    internal struct LandedFootprint
    {
        public bool Known;
        public double CenterEast, CenterNorth;
        public double Edge1East, Edge1North, Edge2East, Edge2North, Edge3East, Edge3North;

        /// <summary>No point of it lies farther than this from the root part's spot.</summary>
        public double Reach => Known
            ? Length(CenterEast, CenterNorth) + Length(Edge1East, Edge1North)
                + Length(Edge2East, Edge2North) + Length(Edge3East, Edge3North)
            : 0.0;

        private static double Length(double east, double north) => Math.Sqrt(east * east + north * north);
    }

    /// <summary>Where an existing landed vessel stands, and the ground it covers when known.</summary>
    internal struct LandedSpot
    {
        public double Lat, Lon;
        public LandedFootprint Footprint;

        /// <summary>
        /// Whether it stands in the recorded place of the ship about to come back, by both ships' own
        /// shapes; null when one of them is not known. Says nothing about any other place.
        /// </summary>
        public bool? TakesPlace;

        /// <summary>
        /// Wreckage or a kerbal of known size: only the ground it covers keeps a ship away, not the
        /// separation between root parts. A field of wreckage would push a ship far off otherwise.
        /// </summary>
        public bool BySizeOnly;

        /// <summary>Its name and pid, for the log.</summary>
        public string Who;

        public LandedSpot(double lat, double lon, LandedFootprint footprint = default, bool? takesPlace = null)
        {
            TakesPlace = takesPlace;
            Lat = lat;
            Lon = lon;
            Footprint = footprint;
            BySizeOnly = false;
            Who = null;
        }
    }

    // The ships' own size in the landed de-overlap (todo SPAWN-AT-SPACE-CENTER-FIXED-GAP): with
    // nothing loaded there is no collider to test, so both ships are taken from their part positions.
    internal static partial class SpawnCollisionDetector
    {
        /// <summary>Clear ground kept between two footprints, the margin the box check in a flight keeps.</summary>
        internal const double LandedFootprintMarginMeters = VesselGhoster.SpawnCollisionPadding;

        /// <summary>
        /// A vessel whose root part is farther than this from the spawn's own reach is never sized:
        /// no stock craft that stands on the ground reaches that far.
        /// </summary>
        internal const double LandedFootprintSearchMeters = 200.0;

        /// <summary>The footprint of the craft a VESSEL node describes; see the bounds overload.</summary>
        internal static LandedFootprint BuildLandedFootprint(
            ConfigNode vesselSnapshot, Quaternion? surfaceRelativeRotation, double lat, double lon)
        {
            return BuildLandedFootprint(ComputeVesselBounds(vesselSnapshot), surfaceRelativeRotation, lat, lon);
        }

        /// <summary>
        /// The footprint of a craft with bounds <paramref name="local"/> (root part's axes) and the
        /// surface-relative attitude <paramref name="surfaceRelativeRotation"/> on the east / north
        /// axes of (<paramref name="lat"/>, <paramref name="lon"/>). A surface-relative rotation is
        /// in the body's own axes, where the spot's up is (cos lat cos lon, sin lat, cos lat sin lon)
        /// (stock <c>CelestialBody.GetRelSurfaceNVector</c>), so no live body is read. Two craft are
        /// compared on the axes of ONE spot. Unknown attitude or spot: unknown footprint. Pure.
        /// </summary>
        internal static LandedFootprint BuildLandedFootprint(
            Bounds local, Quaternion? surfaceRelativeRotation, double lat, double lon)
        {
            if (!surfaceRelativeRotation.HasValue || !TryEastNorthAxes(lat, lon, out Vector3 east, out Vector3 north))
                return default;
            Quaternion rotation = surfaceRelativeRotation.Value;
            Vector3 center = TrajectoryMath.PureRotateVector(rotation, local.center);
            Vector3 e1 = TrajectoryMath.PureRotateVector(rotation, new Vector3(local.extents.x, 0f, 0f));
            Vector3 e2 = TrajectoryMath.PureRotateVector(rotation, new Vector3(0f, local.extents.y, 0f));
            Vector3 e3 = TrajectoryMath.PureRotateVector(rotation, new Vector3(0f, 0f, local.extents.z));
            var footprint = new LandedFootprint
            {
                Known = true,
                CenterEast = Vector3.Dot(center, east), CenterNorth = Vector3.Dot(center, north),
                Edge1East = Vector3.Dot(e1, east), Edge1North = Vector3.Dot(e1, north),
                Edge2East = Vector3.Dot(e2, east), Edge2North = Vector3.Dot(e2, north),
                Edge3East = Vector3.Dot(e3, east), Edge3North = Vector3.Dot(e3, north),
            };
            double reach = footprint.Reach;
            return double.IsNaN(reach) || double.IsInfinity(reach) ? default : footprint;
        }

        private static bool TryEastNorthAxes(double lat, double lon, out Vector3 east, out Vector3 north)
        {
            east = north = Vector3.zero;
            if (double.IsNaN(lat) || double.IsInfinity(lat) || double.IsNaN(lon) || double.IsInfinity(lon))
                return false;
            double phi = lat * Math.PI / 180.0, lambda = lon * Math.PI / 180.0;
            east = new Vector3((float)-Math.Sin(lambda), 0f, (float)Math.Cos(lambda));
            north = new Vector3((float)(-Math.Sin(phi) * Math.Cos(lambda)), (float)Math.Cos(phi),
                (float)(-Math.Sin(phi) * Math.Sin(lambda)));
            return true;
        }

        /// <summary>
        /// Do two footprints, <paramref name="b"/>'s spot lying (<paramref name="eastMeters"/>,
        /// <paramref name="northMeters"/>) from <paramref name="a"/>'s, come closer than
        /// <paramref name="marginMeters"/>? Separating-axis test over the edges of both; an unknown
        /// footprint overlaps nothing. Pure.
        /// </summary>
        internal static bool LandedFootprintsOverlap(
            LandedFootprint a, LandedFootprint b, double eastMeters, double northMeters, double marginMeters)
        {
            if (!a.Known || !b.Known)
                return false;
            double de = eastMeters + b.CenterEast - a.CenterEast;
            double dn = northMeters + b.CenterNorth - a.CenterNorth;
            return !SeparatedAcross(a.Edge1East, a.Edge1North, a, b, de, dn, marginMeters)
                && !SeparatedAcross(a.Edge2East, a.Edge2North, a, b, de, dn, marginMeters)
                && !SeparatedAcross(a.Edge3East, a.Edge3North, a, b, de, dn, marginMeters)
                && !SeparatedAcross(b.Edge1East, b.Edge1North, a, b, de, dn, marginMeters)
                && !SeparatedAcross(b.Edge2East, b.Edge2North, a, b, de, dn, marginMeters)
                && !SeparatedAcross(b.Edge3East, b.Edge3North, a, b, de, dn, marginMeters);
        }

        /// <summary>Are they apart along the normal of one edge? An edge that points up projects to
        /// nothing and decides nothing.</summary>
        private static bool SeparatedAcross(
            double edgeEast, double edgeNorth, LandedFootprint a, LandedFootprint b,
            double de, double dn, double marginMeters)
        {
            double length = Math.Sqrt(edgeEast * edgeEast + edgeNorth * edgeNorth);
            if (length < 1e-3)
                return false;
            double axisEast = -edgeNorth / length, axisNorth = edgeEast / length;
            return Math.Abs(de * axisEast + dn * axisNorth)
                > HalfWidth(a, axisEast, axisNorth) + HalfWidth(b, axisEast, axisNorth) + marginMeters;
        }

        private static double HalfWidth(LandedFootprint f, double axisEast, double axisNorth)
            => Math.Abs(f.Edge1East * axisEast + f.Edge1North * axisNorth)
                + Math.Abs(f.Edge2East * axisEast + f.Edge2North * axisNorth)
                + Math.Abs(f.Edge3East * axisEast + f.Edge3North * axisNorth);

        /// <summary>Does the spawn's footprint at (lat, lon) come too close to one of <paramref name="existing"/>?</summary>
        private static bool OverlapsAnyFootprint(
            double lat, double lon, LandedFootprint spawn, IList<LandedSpot> existing, double bodyRadius)
        {
            for (int i = 0; existing != null && i < existing.Count; i++)
                if (OverlapsFootprint(lat, lon, spawn, existing[i], bodyRadius))
                    return true;
            return false;
        }

        private static bool OverlapsFootprint(
            double lat, double lon, LandedFootprint spawn, LandedSpot ship, double bodyRadius)
        {
            if (!spawn.Known || !ship.Footprint.Known)
                return false;
            double metersPerDegree = Math.PI * bodyRadius / 180.0;
            double dLon = ship.Lon - lon;
            dLon -= 360.0 * Math.Round(dLon / 360.0);
            return LandedFootprintsOverlap(spawn, ship.Footprint,
                dLon * metersPerDegree * Math.Cos(lat * Math.PI / 180.0), (ship.Lat - lat) * metersPerDegree,
                LandedFootprintMarginMeters);
        }
    }
}
