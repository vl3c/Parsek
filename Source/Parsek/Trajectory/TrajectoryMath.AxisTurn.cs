using System;
using UnityEngine;

namespace Parsek
{
    public static partial class TrajectoryMath
    {
        /// <summary>
        /// A rotation about any axis through a body's centre, in the frame stored orbit elements live in
        /// (right-handed, z the pole, longitudes from <c>Planetarium.right</c>; the frame
        /// <see cref="BoundaryFrame"/> names) or in the body's own turning frame, whose longitudes are that
        /// frame's less the body's rotation angle. A turn about the pole alone is a longitude shift and needs
        /// none of this; this is for a turn that tilts. Double precision. Pure.
        /// </summary>
        internal struct AxisTurn
        {
            private const double Deg = Math.PI / 180.0;
            private double w, x, y, z; // a unit quaternion

            /// <summary>Right-handed by <paramref name="degrees"/> about <paramref name="unitAxis"/>.</summary>
            internal static AxisTurn About(Vector3d unitAxis, double degrees)
            {
                double half = degrees % 360.0 * 0.5 * Deg, s = Math.Sin(half);
                return new AxisTurn { w = Math.Cos(half), x = s * unitAxis.x, y = s * unitAxis.y, z = s * unitAxis.z };
            }

            /// <summary>The normal of an orbit from its stored inclination and ascending node.</summary>
            internal static Vector3d OrbitNormal(double inclinationDeg, double lanDeg)
            {
                double s = Math.Sin(inclinationDeg * Deg);
                return new Vector3d(
                    s * Math.Sin(lanDeg * Deg), -s * Math.Cos(lanDeg * Deg), Math.Cos(inclinationDeg * Deg));
            }

            /// <summary>This turn made after <paramref name="first"/>.</summary>
            internal AxisTurn After(in AxisTurn first) => new AxisTurn
            {
                w = w * first.w - x * first.x - y * first.y - z * first.z,
                x = w * first.x + x * first.w + y * first.z - z * first.y,
                y = w * first.y - x * first.z + y * first.w + z * first.x,
                z = w * first.z + x * first.y - y * first.x + z * first.w,
            };

            internal Vector3d Rotate(Vector3d v)
            {
                var u = new Vector3d(x, y, z);
                Vector3d t = 2.0 * Vector3d.Cross(u, v);
                return v + w * t + Vector3d.Cross(u, t);
            }

            /// <summary>The place <paramref name="latDeg"/>, <paramref name="lonDeg"/> turned.</summary>
            internal void TurnPlace(ref double latDeg, ref double lonDeg)
            {
                double c = Math.Cos(latDeg * Deg);
                Vector3d d = Rotate(new Vector3d(
                    c * Math.Cos(lonDeg * Deg), c * Math.Sin(lonDeg * Deg), Math.Sin(latDeg * Deg)));
                latDeg = Math.Atan2(d.z, Math.Sqrt(d.x * d.x + d.y * d.y)) / Deg;
                lonDeg = Math.Atan2(d.y, d.x) / Deg;
            }

            /// <summary>The same turn for a surface-relative attitude, in the body-local frame those live in
            /// (lon 0 on +x, lon 90 on +z, north on +y, so the handedness flips:
            /// <see cref="FrameTransform.ShiftSurfaceRelativeRotation"/>). Premultiply.</summary>
            internal Quaternion BodyLocalRotation() => new Quaternion((float)-x, (float)-z, (float)-y, (float)w);

            /// <summary>The turn as an axis (a latitude and longitude) and a right-handed angle in
            /// (-180, 180]; angle 0 for no turn.</summary>
            internal void ToAxisPlace(out double latDeg, out double lonDeg, out double angleDeg)
            {
                double s = Math.Sqrt(x * x + y * y + z * z);
                latDeg = Math.Atan2(z, Math.Sqrt(x * x + y * y)) / Deg;
                lonDeg = Math.Atan2(y, x) / Deg;
                angleDeg = 2.0 * Math.Atan2(s, w) / Deg;
                if (angleDeg > 180.0)
                    angleDeg -= 360.0;
            }

            /// <summary>
            /// <paramref name="seg"/>'s orbit turned as a whole: its plane, its node and its periapsis; its
            /// shape, timing and body stay, and so does the recorded attitude, which is stored against the
            /// orbit's own velocity and radius.
            /// </summary>
            internal OrbitSegment Turn(OrbitSegment seg)
            {
                TurnElements(ref seg.inclination, ref seg.longitudeOfAscendingNode, ref seg.argumentOfPeriapsis);
                return seg;
            }

            internal void TurnElements(ref double inclinationDeg, ref double lanDeg, ref double argPeDeg)
            {
                Vector3d normal = OrbitNormal(inclinationDeg, lanDeg);
                var node = new Vector3d(Math.Cos(lanDeg * Deg), Math.Sin(lanDeg * Deg), 0.0);
                Vector3d ahead = Vector3d.Cross(normal, node);
                double a = argPeDeg * Deg;
                Vector3d periapsis = Rotate(node * Math.Cos(a) + ahead * Math.Sin(a));
                normal = Rotate(normal);
                double tilt = Math.Sqrt(normal.x * normal.x + normal.y * normal.y);
                // In the reference plane there is no node; stock takes +x.
                node = tilt > 1e-12 ? new Vector3d(-normal.y / tilt, normal.x / tilt, 0.0) : new Vector3d(1.0, 0.0, 0.0);
                ahead = Vector3d.Cross(normal, node);
                inclinationDeg = Math.Atan2(tilt, normal.z) / Deg;
                lanDeg = Wrap360(Math.Atan2(node.y, node.x) / Deg);
                argPeDeg = Wrap360(Math.Atan2(Vector3d.Dot(periapsis, ahead), Vector3d.Dot(periapsis, node)) / Deg);
            }

            private static double Wrap360(double deg)
            {
                double d = deg % 360.0;
                return d < 0.0 ? d + 360.0 : d;
            }
        }
    }
}
