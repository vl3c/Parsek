using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests.Spikes
{
    // R0 spike branch only. Pure geometry of moving the KSC: sites, the rigid rotation that
    // carries the stock footprint to a site, and the two authored angles that go with it.
    //
    // Frames. PQS-local axes: Y is the north pole, and a direction is
    // (cos lat cos lon, sin lat, cos lat sin lon). That is LatLon.GetRelSurfaceNVector's
    // convention, and it is what PQSCity.repositionRadial and PQSMod_MapDecalTangent.position
    // hold (stock KSC: about (157, -1, -570) km, longitude atan2(-570, 157) = -74.6).
    //
    // The two angles have opposite signs, from the decompiled KSP 1.12.5 bodies:
    //   PQSCity.Orientate:       R   = FromTo(reorientInitialUp, p) * AngleAxis(a, up)
    //   MapDecalTangent.OnSetup: rot = AngleAxis(b, up) * FromTo(p, up)   (planet -> decal)
    // With Q the rigid move, R' = Q R, and rot' (Q d) = rot d for every direction d. For a move
    // along a parallel, Q = AngleAxis(-dLon, up), so a' = a - dLon and b' = b + dLon.

    /// <summary>3x3 rotation in doubles (Unity's own quaternions are single precision).</summary>
    internal struct SpikeMat3
    {
        internal double M00, M01, M02, M10, M11, M12, M20, M21, M22;

        internal static SpikeMat3 Columns(Vector3d a, Vector3d b, Vector3d c) => new SpikeMat3
        {
            M00 = a.x, M01 = b.x, M02 = c.x,
            M10 = a.y, M11 = b.y, M12 = c.y,
            M20 = a.z, M21 = b.z, M22 = c.z,
        };

        internal SpikeMat3 Transposed() => new SpikeMat3
        {
            M00 = M00, M01 = M10, M02 = M20,
            M10 = M01, M11 = M11, M12 = M21,
            M20 = M02, M21 = M12, M22 = M22,
        };

        public static SpikeMat3 operator *(SpikeMat3 a, SpikeMat3 b) => new SpikeMat3
        {
            M00 = a.M00 * b.M00 + a.M01 * b.M10 + a.M02 * b.M20,
            M01 = a.M00 * b.M01 + a.M01 * b.M11 + a.M02 * b.M21,
            M02 = a.M00 * b.M02 + a.M01 * b.M12 + a.M02 * b.M22,
            M10 = a.M10 * b.M00 + a.M11 * b.M10 + a.M12 * b.M20,
            M11 = a.M10 * b.M01 + a.M11 * b.M11 + a.M12 * b.M21,
            M12 = a.M10 * b.M02 + a.M11 * b.M12 + a.M12 * b.M22,
            M20 = a.M20 * b.M00 + a.M21 * b.M10 + a.M22 * b.M20,
            M21 = a.M20 * b.M01 + a.M21 * b.M11 + a.M22 * b.M21,
            M22 = a.M20 * b.M02 + a.M21 * b.M12 + a.M22 * b.M22,
        };

        internal Vector3d Mul(Vector3d v) => new Vector3d(
            M00 * v.x + M01 * v.y + M02 * v.z,
            M10 * v.x + M11 * v.y + M12 * v.z,
            M20 * v.x + M21 * v.y + M22 * v.z);

        /// <summary>Rotation about +Y, same matrix as Unity's AngleAxis(deg, up).</summary>
        internal static SpikeMat3 Yaw(double degrees)
        {
            double r = degrees * Math.PI / 180.0, c = Math.Cos(r), s = Math.Sin(r);
            return new SpikeMat3 { M00 = c, M02 = s, M11 = 1.0, M20 = -s, M22 = c };
        }

        /// <summary>The smallest rotation taking a to b (Unity's FromToRotation), in doubles.</summary>
        internal static SpikeMat3 FromTo(Vector3d a, Vector3d b)
        {
            Vector3d u = SpikeS4Math.Unit(a), v = SpikeS4Math.Unit(b);
            double c = SpikeS4Math.Dot(u, v);
            if (c < -0.999999) throw new ArgumentException("opposite directions have no unique smallest rotation");
            Vector3d k = SpikeS4Math.CrossOf(u, v);
            double f = 1.0 / (1.0 + c);
            return new SpikeMat3
            {
                M00 = c + k.x * k.x * f, M01 = k.x * k.y * f - k.z, M02 = k.x * k.z * f + k.y,
                M10 = k.y * k.x * f + k.z, M11 = c + k.y * k.y * f, M12 = k.y * k.z * f - k.x,
                M20 = k.z * k.x * f - k.y, M21 = k.z * k.y * f + k.x, M22 = c + k.z * k.z * f,
            };
        }

        /// <summary>
        /// The angle of a rotation about +Y, and how far it tilts that axis (0 = a pure yaw).
        /// </summary>
        internal double YawDegrees(out double tiltDegrees)
        {
            tiltDegrees = Math.Acos(Math.Max(-1.0, Math.Min(1.0, M11))) * 180.0 / Math.PI;
            return Math.Atan2(M02, M00) * 180.0 / Math.PI;
        }

        internal double[] ToQuaternion()
        {
            double w = Math.Sqrt(Math.Max(0, 1 + M00 + M11 + M22)) / 2;
            double x = Math.Sqrt(Math.Max(0, 1 + M00 - M11 - M22)) / 2;
            double y = Math.Sqrt(Math.Max(0, 1 - M00 + M11 - M22)) / 2;
            double z = Math.Sqrt(Math.Max(0, 1 - M00 - M11 + M22)) / 2;
            // The largest component is exact; the others take their sign from it.
            if (w >= x && w >= y && w >= z)
                return new[] { (M21 - M12) / (4 * w), (M02 - M20) / (4 * w), (M10 - M01) / (4 * w), w };
            if (x >= y && x >= z)
                return new[] { x, (M01 + M10) / (4 * x), (M02 + M20) / (4 * x), (M21 - M12) / (4 * x) };
            if (y >= z)
                return new[] { (M01 + M10) / (4 * y), y, (M12 + M21) / (4 * y), (M02 - M20) / (4 * y) };
            return new[] { (M02 + M20) / (4 * z), (M12 + M21) / (4 * z), z, (M10 - M01) / (4 * z) };
        }
    }

    /// <summary>One site: where the centre of the KSC footprint goes, and its ground height.</summary>
    internal sealed class SpikeSite
    {
        internal readonly int Index;
        internal readonly double Latitude, Longitude, GroundHeight;

        internal SpikeSite(int index, double latitude, double longitude, double groundHeight)
        {
            Index = index;
            Latitude = latitude;
            Longitude = longitude;
            GroundHeight = groundHeight;
        }

        internal string Label => Index == 0 ? "stock" : "site" + Index.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The authored fields of the KSC that a move changes.</summary>
    internal struct SpikePlacement
    {
        internal Vector3d CityRadial;
        internal double CityRadiusOffset;
        internal double CityFinalAngle;
        internal double CityTilt;
    }

    internal struct SpikeDecalPlacement
    {
        internal Vector3d Position;
        internal double Angle;
        internal double AbsoluteOffset;
        internal double Tilt;
    }

    internal static class SpikeS4Math
    {
        /// <summary>"lat,lon,height;lat,lon,height;..." replaces sites 1.. when set (S1b's numbers).</summary>
        internal const string SitesEnvVar = "PARSEK_SPIKE_SITES";

        // Site 0 is the stock KSC footprint centre and the ground its decal flattens to. Sites 1
        // to 3 are the survey's provisional coordinates, at the stock latitude.
        internal const double AnchorLatitude = -0.074;
        internal const double AnchorLongitude = -74.64;
        internal const double AnchorGround = 66.0;

        internal static readonly SpikeSite Stock = new SpikeSite(0, AnchorLatitude, AnchorLongitude, AnchorGround);

        internal static readonly SpikeSite[] ProvisionalSites =
        {
            new SpikeSite(1, AnchorLatitude, 106.7, 135.0),
            new SpikeSite(2, AnchorLatitude, 18.8, 520.0),
            new SpikeSite(3, AnchorLatitude, -162.3, 676.0),
        };

        /// <summary>The provisional sites, or the ones the env var names. Throws on a bad list.</summary>
        internal static SpikeSite[] ParseSites(string raw)
        {
            if (string.IsNullOrEmpty(raw) || raw.Trim().Length == 0) return ProvisionalSites;
            var sites = new List<SpikeSite>();
            foreach (string entry in raw.Split(';'))
            {
                if (entry.Trim().Length == 0) continue;
                string[] parts = entry.Split(',');
                if (parts.Length != 3) throw new FormatException("a site is lat,lon,height: '" + entry + "'");
                double lat = Num(parts[0]), lon = Num(parts[1]), h = Num(parts[2]);
                if (Math.Abs(lat) > 85.0 || Math.Abs(lon) > 180.0)
                    throw new FormatException("site out of range: '" + entry + "'");
                sites.Add(new SpikeSite(sites.Count + 1, lat, lon, h));
            }
            if (sites.Count == 0) throw new FormatException("no site in '" + raw + "'");
            return sites.ToArray();
        }

        private static double Num(string s)
            => double.Parse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);

        internal static double Dot(Vector3d a, Vector3d b) => a.x * b.x + a.y * b.y + a.z * b.z;

        internal static Vector3d CrossOf(Vector3d a, Vector3d b)
            => new Vector3d(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        internal static double Length(Vector3d a) => Math.Sqrt(Dot(a, a));

        internal static Vector3d Unit(Vector3d a)
        {
            double l = Length(a);
            if (!(l > 0)) throw new ArgumentException("zero vector has no direction");
            return new Vector3d(a.x / l, a.y / l, a.z / l);
        }

        internal static Vector3d Direction(double latitude, double longitude)
        {
            double la = latitude * Math.PI / 180.0, lo = longitude * Math.PI / 180.0;
            return new Vector3d(Math.Cos(la) * Math.Cos(lo), Math.Sin(la), Math.Cos(la) * Math.Sin(lo));
        }

        internal static void LatLon(Vector3d direction, out double latitude, out double longitude)
        {
            Vector3d u = Unit(direction);
            latitude = Math.Asin(Math.Max(-1.0, Math.Min(1.0, u.y))) * 180.0 / Math.PI;
            longitude = Math.Atan2(u.z, u.x) * 180.0 / Math.PI;
        }

        /// <summary>The rigid rotation about the planet centre that keeps compass headings.</summary>
        internal static SpikeMat3 SiteRotation(SpikeSite from, SpikeSite to)
            => Frame(to.Latitude, to.Longitude) * Frame(from.Latitude, from.Longitude).Transposed();

        private static SpikeMat3 Frame(double latitude, double longitude)
        {
            double la = latitude * Math.PI / 180.0, lo = longitude * Math.PI / 180.0;
            var east = new Vector3d(-Math.Sin(lo), 0.0, Math.Cos(lo));
            var north = new Vector3d(-Math.Sin(la) * Math.Cos(lo), Math.Cos(la), -Math.Sin(la) * Math.Sin(lo));
            return SpikeMat3.Columns(east, Direction(latitude, longitude), north);
        }

        internal static void MovePoint(SpikeMat3 q, double latitude, double longitude, out double outLat, out double outLon)
            => LatLon(q.Mul(Direction(latitude, longitude)), out outLat, out outLon);

        internal static SpikePlacement PlaceCity(SpikeMat3 q, double dHeight, Vector3d radial, double radiusOffset,
            double finalAngle, Vector3d initialUp)
        {
            Vector3d newRadial = q.Mul(radial);
            SpikeMat3 stock = SpikeMat3.FromTo(initialUp, radial) * SpikeMat3.Yaw(finalAngle);
            SpikeMat3 residual = SpikeMat3.FromTo(initialUp, newRadial).Transposed() * (q * stock);
            double yaw = residual.YawDegrees(out double tilt);
            return new SpikePlacement
            {
                CityRadial = newRadial,
                CityRadiusOffset = radiusOffset + dHeight,
                CityFinalAngle = yaw,
                CityTilt = tilt,
            };
        }

        internal static SpikeDecalPlacement PlaceDecal(SpikeMat3 q, double dHeight, Vector3d position, double angle,
            double absoluteOffset)
        {
            Vector3d up = new Vector3d(0, 1, 0);
            Vector3d newPosition = q.Mul(position);
            SpikeMat3 stock = SpikeMat3.Yaw(angle) * SpikeMat3.FromTo(position, up);
            SpikeMat3 residual = stock * q.Transposed() * SpikeMat3.FromTo(newPosition, up).Transposed();
            double yaw = residual.YawDegrees(out double tilt);
            return new SpikeDecalPlacement
            {
                Position = newPosition,
                Angle = yaw,
                AbsoluteOffset = absoluteOffset + dHeight,
                Tilt = tilt,
            };
        }

        /// <summary>Great-circle distance in metres between two lat / lon points.</summary>
        internal static double SurfaceDistance(double lat1, double lon1, double lat2, double lon2, double radius)
        {
            Vector3d a = Direction(lat1, lon1), b = Direction(lat2, lon2);
            return radius * Math.Atan2(Length(CrossOf(a, b)), Dot(a, b));
        }

        /// <summary>
        /// Stock recovery fraction by distance (VesselRecovery.OnVesselRecovered, no strategy):
        /// Lerp(0.98, 0.1, distance / (pi R)).
        /// </summary>
        internal static double RecoveryFactor(double distance, double radius)
        {
            double t = Math.Max(0.0, Math.Min(1.0, distance / (Math.PI * radius)));
            return 0.98 + (0.1 - 0.98) * t;
        }

        /// <summary>An n x n grid of (lat, lon) around a site, half-size in metres.</summary>
        internal static List<double[]> Grid(double latitude, double longitude, double halfMetres, int n, double radius)
        {
            var points = new List<double[]>();
            double degPerMetre = 180.0 / (Math.PI * radius);
            double cos = Math.Cos(latitude * Math.PI / 180.0);
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    double north = -halfMetres + 2 * halfMetres * i / (n - 1);
                    double east = -halfMetres + 2 * halfMetres * j / (n - 1);
                    points.Add(new[] { latitude + north * degPerMetre, WrapLon(longitude + east * degPerMetre / cos) });
                }
            return points;
        }

        internal static double WrapLon(double lon)
        {
            while (lon > 180.0) lon -= 360.0;
            while (lon <= -180.0) lon += 360.0;
            return lon;
        }

        /// <summary>
        /// The 20 fixed points of the restore check: five on the stock KSC, three at each site,
        /// the antipodes of the stock KSC and of site 1 (a decal also answers height queries at
        /// its antipode: OnVertexBuildHeight has no hemisphere test), and four far from all.
        /// </summary>
        internal static List<double[]> FixedPoints(IList<SpikeSite> sites)
        {
            var p = new List<double[]>
            {
                new[] { -0.0972, -74.5575 }, new[] { -0.0502, -74.7300 }, new[] { -0.0486, -74.7245 },
                new[] { AnchorLatitude, AnchorLongitude }, new[] { -0.30, -74.90 },
            };
            for (int i = 0; i < 3; i++)
            {
                SpikeSite s = sites[Math.Min(i, sites.Count - 1)];
                double k = i < sites.Count ? 0.0 : 0.5 + i;
                p.Add(new[] { s.Latitude + k, s.Longitude });
                p.Add(new[] { s.Latitude + k + 0.12, WrapLon(s.Longitude + 0.08) });
                p.Add(new[] { s.Latitude + k - 0.55, WrapLon(s.Longitude - 0.45) });
            }
            p.Add(new[] { -AnchorLatitude, WrapLon(AnchorLongitude + 180.0) });
            p.Add(new[] { -sites[0].Latitude, WrapLon(sites[0].Longitude + 180.0) });
            p.Add(new[] { 20.6709, -146.4968 });
            p.Add(new[] { 45.29, 136.11 });
            p.Add(new[] { -45.0, 60.0 });
            p.Add(new[] { 80.0, -30.0 });
            return p;
        }

        internal static double Median(List<double> values)
        {
            if (values == null || values.Count == 0) return double.NaN;
            var s = new List<double>(values);
            s.Sort();
            int m = s.Count / 2;
            return s.Count % 2 == 1 ? s[m] : (s[m - 1] + s[m]) / 2.0;
        }
    }
}
