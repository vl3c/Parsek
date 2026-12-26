using System;
using System.Collections.Generic;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// One two-body orbit of a forged flight, as its shape, its two axes in the plane (towards the lowest point, and the way
    /// the ship moves there) and the time it passes that point. The axes stand in the STORED element frame, the one an
    /// <see cref="OrbitSegment"/> is written in: z is north, longitudes run from <c>Planetarium.right</c>, and no Zup angle
    /// enters, so a forged flight is the same whatever way the world frame stands (contract on
    /// <c>TwoBodyOrbit.TryCreateFromSegmentStoredFrame</c>). Angles are never taken from an arc cosine: near a node or a lowest
    /// point that loses half the digits, which is 100 m on an orbit round the Sun.
    /// </summary>
    internal struct ForgeConic
    {
        internal double Mu, Sma, Ecc, PeriapsisUT;
        internal Vector3d P, Q;

        internal Vector3d W => Vector3d.Cross(P, Q);
        internal double PeR => Sma * (1.0 - Ecc);
        internal double Rate => Math.Sqrt(Mu / Math.Abs(Sma * Sma * Sma));
        internal double Period => Ecc < 1.0 ? 2.0 * Math.PI / Rate : double.PositiveInfinity;

        internal static ForgeConic FromPeriapsis(double mu, double sma, double ecc, Vector3d p, Vector3d q, double periapsisUT)
            => new ForgeConic { Mu = mu, Sma = sma, Ecc = ecc, P = p, Q = q, PeriapsisUT = periapsisUT };

        /// <summary>Angles in degrees, the mean anomaly in radians, as an <see cref="OrbitSegment"/> has them.</summary>
        internal static ForgeConic FromElements(double mu, double sma, double ecc, double inc, double lan, double argPe, double meanAnomaly, double epoch)
        {
            Vector3d node = new Vector3d(ForgeSky.Cos(lan), ForgeSky.Sin(lan), 0.0);
            Vector3d w = new Vector3d(ForgeSky.Sin(inc) * ForgeSky.Sin(lan), -ForgeSky.Sin(inc) * ForgeSky.Cos(lan), ForgeSky.Cos(inc));
            Vector3d ahead = Vector3d.Cross(w, node);
            ForgeConic c = FromPeriapsis(mu, sma, ecc, ForgeSky.Cos(argPe) * node + ForgeSky.Sin(argPe) * ahead,
                ForgeSky.Cos(argPe) * ahead - ForgeSky.Sin(argPe) * node, 0.0);
            c.PeriapsisUT = epoch - meanAnomaly / c.Rate;
            return c;
        }

        internal static ForgeConic Circle(double mu, double radius, Vector3d dir, Vector3d normal, double ut)
            => FromPeriapsis(mu, radius, 0.0, dir, Vector3d.Cross(normal, dir), ut);

        internal static ForgeConic FromState(double mu, Vector3d r, Vector3d v, double ut)
        {
            double rm = r.magnitude;
            Vector3d h = Vector3d.Cross(r, v), w = h / h.magnitude;
            double sma = 1.0 / (2.0 / rm - v.sqrMagnitude / mu);
            var c = new ForgeConic { Mu = mu, Sma = sma };
            double rv = Vector3d.Dot(r, v), m;
            if (sma > 0.0)
            {
                double ce = 1.0 - rm / sma, se = rv / Math.Sqrt(mu * sma);
                double ea = Math.Atan2(se, ce);
                c.Ecc = Math.Sqrt(ce * ce + se * se);
                m = ea - se;
                c.P = Math.Cos(ea) / rm * r - Math.Sqrt(sma / mu) * Math.Sin(ea) * v;
            }
            else
            {
                c.Ecc = Math.Sqrt(1.0 - h.sqrMagnitude / mu / sma);
                double sh = rv / Math.Sqrt(-mu * sma) / c.Ecc;
                m = c.Ecc * sh - Asinh(sh);
                c.P = Vector3d.Cross(v, h) / mu - r / rm;
            }
            c.P -= Vector3d.Dot(c.P, w) * w;
            c.P /= c.P.magnitude;
            c.Q = Vector3d.Cross(w, c.P);
            c.PeriapsisUT = ut - m / c.Rate;
            return c;
        }

        internal void State(double ut, out Vector3d r, out Vector3d v)
        {
            double m = Rate * (ut - PeriapsisUT), x, y, vx, vy;
            if (Ecc < 1.0)
            {
                m = Math.IEEERemainder(m, 2.0 * Math.PI);
                double e = Ecc, ea = Ecc < 0.8 ? m + e * Math.Sin(m) : Math.PI * Math.Sign(m);
                for (int i = 0; i < 60; i++)
                {
                    double step = (ea - e * Math.Sin(ea) - m) / (1.0 - e * Math.Cos(ea));
                    ea -= step;
                    if (Math.Abs(step) < 1e-15) break;
                }
                double b = Math.Sqrt(1.0 - e * e), rate = Rate / (1.0 - e * Math.Cos(ea));
                x = Sma * (Math.Cos(ea) - e); y = Sma * b * Math.Sin(ea);
                vx = -Sma * Math.Sin(ea) * rate; vy = Sma * b * Math.Cos(ea) * rate;
            }
            else
            {
                double e = Ecc, ha = Asinh(m / e);
                if (Math.Abs(m) > 6.0 * e) ha = Math.Sign(m) * Math.Log(2.0 * Math.Abs(m) / e + 1.8);
                for (int i = 0; i < 100; i++)
                {
                    double step = (e * Math.Sinh(ha) - ha - m) / (e * Math.Cosh(ha) - 1.0);
                    ha -= step;
                    if (Math.Abs(step) < 1e-15 * Math.Max(1.0, Math.Abs(ha))) break;
                }
                double a = -Sma, b = Math.Sqrt(e * e - 1.0), rate = Rate / (e * Math.Cosh(ha) - 1.0);
                x = a * (e - Math.Cosh(ha)); y = a * b * Math.Sinh(ha);
                vx = -a * Math.Sinh(ha) * rate; vy = a * b * Math.Cosh(ha) * rate;
            }
            r = x * P + y * Q;
            v = vx * P + vy * Q;
        }

        internal Vector3d Pos(double ut) { State(ut, out Vector3d r, out _); return r; }
        internal Vector3d Vel(double ut) { State(ut, out _, out Vector3d v); return v; }

        /// <summary>Seconds from the lowest point to the first time the orbit is at a radius on its way up.</summary>
        internal double SecondsToRadius(double radius)
        {
            if (Ecc < 1.0)
            {
                double ea = Math.Acos(Math.Max(-1.0, Math.Min(1.0, (1.0 - radius / Sma) / Ecc)));
                return (ea - Ecc * Math.Sin(ea)) / Rate;
            }
            double ch = Math.Max(1.0, (1.0 - radius / Sma) / Ecc), ha = Math.Log(ch + Math.Sqrt(ch * ch - 1.0));
            return (Ecc * Math.Sinh(ha) - ha) / Rate;
        }

        /// <summary>The same orbit as a recorded segment: degrees, mean anomaly in radians at the segment's own start.</summary>
        internal OrbitSegment ToSegment(string body, double startUT, double endUT)
        {
            Vector3d w = W;
            double nodeX = -w.y, nodeY = w.x, sinInc = Math.Sqrt(nodeX * nodeX + nodeY * nodeY);
            // A level orbit has no node: its longitude of the node is 0 and the angle runs along the motion, as stock's.
            Vector3d node = sinInc > 1e-13 ? new Vector3d(nodeX / sinInc, nodeY / sinInc, 0.0) : new Vector3d(1.0, 0.0, 0.0);
            Vector3d ahead = Vector3d.Cross(w, node);
            double m = Rate * (startUT - PeriapsisUT);
            return new OrbitSegment
            {
                bodyName = body, startUT = startUT, endUT = endUT, epoch = startUT,
                inclination = Deg(Math.Atan2(sinInc, w.z)), longitudeOfAscendingNode = Wrap360(Deg(Math.Atan2(node.y, node.x))),
                argumentOfPeriapsis = Wrap360(Deg(Math.Atan2(Vector3d.Dot(P, ahead), Vector3d.Dot(P, node)))),
                eccentricity = Ecc, semiMajorAxis = Sma,
                meanAnomalyAtEpoch = Ecc < 1.0 ? m - 2.0 * Math.PI * Math.Floor(m / (2.0 * Math.PI)) : m,
                orbitalFrameRotation = new UnityEngine.Quaternion(0f, 0f, 0f, 1f),
            };
        }

        internal static double Asinh(double x) => Math.Sign(x) * Math.Log(Math.Abs(x) + Math.Sqrt(x * x + 1.0));
        internal static double Deg(double rad) => rad * 180.0 / Math.PI;
        internal static double Wrap360(double deg) => deg - 360.0 * Math.Floor(deg / 360.0);
    }

    /// <summary>The bodies of a <see cref="LoopWorld"/> in the stored frame of <see cref="ForgeConic"/>, and the geometry of a
    /// pass through a sphere of influence.</summary>
    internal sealed class ForgeSky
    {
        internal readonly LoopWorld World;
        private readonly Dictionary<string, ForgeConic> orbits = new Dictionary<string, ForgeConic>(StringComparer.Ordinal);

        internal ForgeSky(LoopWorld world)
        {
            World = world;
            foreach (string name in world.Names)
            {
                LoopWorldBody b = world.Row(name);
                if (b.Parent == null) continue;
                orbits[name] = ForgeConic.FromElements(world.Row(b.Parent).Mu, b.Sma, b.Ecc, b.IncDeg, b.LanDeg, b.ArgPeDeg, b.MeanAnomalyAtEpoch, b.Epoch);
            }
        }

        internal static double Cos(double deg) => Math.Cos(deg * Math.PI / 180.0);
        internal static double Sin(double deg) => Math.Sin(deg * Math.PI / 180.0);

        internal string Parent(string body) => World.ParentOf(body);
        internal double Mu(string body) => World.Row(body).Mu;
        internal double Radius(string body) => World.Row(body).Radius;
        internal double Soi(string body) => World.Row(body).Soi;
        internal double Air(string body) => World.Row(body).AtmosphereDepth;
        internal ForgeConic OrbitOf(string body) => orbits[body];

        /// <summary>The body and every body it goes round, the root last.</summary>
        internal List<string> Chain(string body)
        {
            var chain = new List<string>();
            for (string b = body; b != null; b = Parent(b)) chain.Add(b);
            return chain;
        }

        internal string CommonParent(string a, string b)
        {
            List<string> other = Chain(b);
            return Chain(a).Find(other.Contains);
        }

        // ------------------------------------------------------------------ the ground

        internal double RotationDeg(string body, double ut)
        {
            CelestialBody b = World[body];
            return b.initialRotation + (b.rotates ? 360.0 * (ut / b.rotationPeriod % 1.0) : 0.0);
        }

        internal double SpinRate(string body) => World[body].rotates ? 2.0 * Math.PI / World[body].rotationPeriod : 0.0;

        internal static Vector3d Turn(Vector3d v, double deg)
            => new Vector3d(Cos(deg) * v.x - Sin(deg) * v.y, Sin(deg) * v.x + Cos(deg) * v.y, v.z);

        internal static Vector3d Dir(double lat, double lon) => new Vector3d(Cos(lat) * Cos(lon), Cos(lat) * Sin(lon), Sin(lat));

        internal Vector3d ToGround(string body, Vector3d r, double ut) => Turn(r, -RotationDeg(body, ut));
        internal Vector3d ToSky(string body, Vector3d r, double ut) => Turn(r, RotationDeg(body, ut));

        /// <summary>The ground's own velocity at a place, in the sky's frame.</summary>
        internal Vector3d SpinVelocity(string body, Vector3d r)
            => Vector3d.Cross(new Vector3d(0.0, 0.0, SpinRate(body)), r);

        // ------------------------------------------------------------------ passes

        /// <summary>The shape of an orbit that has its lowest point at <c>rp</c> and the speed <c>vEdge</c> at radius
        /// <c>rEdge</c>, and the angle from the lowest point forward to the velocity there: on the way out
        /// (<see cref="OutAngle"/>) and on the way in (<see cref="InAngle"/>).</summary>
        internal struct Pass
        {
            internal double Mu, Sma, Ecc, Rp, REdge, EdgeAnomaly, OutAngle, PeriapsisSpeed;
            internal double InAngle => Math.PI - OutAngle;
            /// <summary>From the lowest point to the edge.</summary>
            internal double Seconds => Conic(new Vector3d(1, 0, 0), new Vector3d(0, 1, 0), 0.0).SecondsToRadius(REdge);
            /// <summary>False for an orbit that turns back before the edge: near a moon with a small sphere a ship can be too
            /// slow at the edge to have come from this low.</summary>
            internal bool Reaches => Ecc >= 1.0 || Sma * (1.0 + Ecc) >= REdge;

            internal ForgeConic Conic(Vector3d p, Vector3d q, double periapsisUT)
                => ForgeConic.FromPeriapsis(Mu, Sma, Ecc, p, q, periapsisUT);
        }

        internal static Pass PassOf(double mu, double rp, double rEdge, double vEdge)
        {
            double sma = 1.0 / (2.0 / rEdge - vEdge * vEdge / mu);
            var s = new Pass { Mu = mu, Sma = sma, Ecc = 1.0 - rp / sma, Rp = rp, REdge = rEdge };
            double p = rp * (1.0 + s.Ecc), cos = Math.Max(-1.0, Math.Min(1.0, (p / rEdge - 1.0) / s.Ecc)), sin = Math.Sqrt(1.0 - cos * cos);
            s.EdgeAnomaly = Math.Atan2(sin, cos);
            s.OutAngle = Math.Atan2(s.Ecc + cos, -sin);
            if (s.OutAngle < 0.0) s.OutAngle += 2.0 * Math.PI;
            s.PeriapsisSpeed = Math.Sqrt(mu * (2.0 / rp - 1.0 / sma));
            return s;
        }

        /// <summary>The direction of the lowest point of a pass whose velocity at the edge points along
        /// <paramref name="edgeVelocity"/>, <paramref name="angle"/> ahead of it, and that lies in the plane with this normal, so
        /// that one burn there joins the pass and an orbit in that plane. False when the edge velocity stands too far out of the
        /// plane.</summary>
        internal static bool TryPeriapsisInPlane(Vector3d normal, Vector3d edgeVelocity, double angle, out Vector3d p, out Vector3d q)
        {
            Vector3d v = edgeVelocity.normalized, flat = v - Vector3d.Dot(v, normal) * normal;
            double cosOut = flat.magnitude, cos = Math.Cos(angle) / cosOut;
            p = q = Vector3d.zero;
            if (!(cosOut > 1e-9) || Math.Abs(cos) > 1.0) return false;
            flat /= cosOut;
            p = cos * flat - Math.Sign(Math.Sin(angle)) * Math.Sqrt(1.0 - cos * cos) * Vector3d.Cross(normal, flat);
            q = (v - Math.Cos(angle) * p) / Math.Sin(angle);
            return true;
        }

        /// <summary>The plane nearest to the wanted one that holds a direction.</summary>
        internal static Vector3d NormalThrough(Vector3d wanted, Vector3d direction)
        {
            Vector3d d = direction.normalized, n = wanted - Vector3d.Dot(wanted, d) * d;
            return n.normalized;
        }

        /// <summary>The normal of a plane with this inclination that holds a direction, on its northbound pass there
        /// (<paramref name="north"/>) or its southbound one; the least tilted plane that holds it when it cannot be that level.
        /// </summary>
        internal static Vector3d TiltedNormalThrough(Vector3d direction, double incDeg, bool north)
        {
            Vector3d d = direction.normalized;
            var up = new Vector3d(0.0, 0.0, 1.0);
            Vector3d east = Vector3d.Cross(up, d);
            if (east.magnitude < 1e-9) return new Vector3d(1.0, 0.0, 0.0);
            east /= east.magnitude;
            Vector3d northDir = Vector3d.Cross(d, east);
            double k = Cos(incDeg) / Math.Max(1e-12, northDir.z);
            k = Math.Max(-1.0, Math.Min(1.0, k));
            // The normal is k * northDir + s * east; the ship moves along normal x d.
            double s = Math.Sqrt(1.0 - k * k);
            return k * northDir + (north ? -s : s) * east;
        }

        /// <summary>
        /// A pass that comes in over the edge with the given velocity and goes through a point inside (or, with
        /// <paramref name="outward"/>, that starts at the point and leaves with that velocity). Of the ways that do not cross the
        /// ground it takes the one whose lowest point is nearest to <paramref name="nearRp"/>, or without it the one that is
        /// slowest at the point relative to <paramref name="pointVelocity"/>.
        /// </summary>
        internal bool TryPassThrough(string body, Vector3d edgeVelocity, Vector3d point, double pointUT, bool outward,
            Vector3d pointVelocity, double nearRp, out ForgeConic best)
        {
            best = default(ForgeConic);
            double mu = Mu(body), edge = Soi(body), floor = Radius(body) + Air(body), rm = point.magnitude;
            Vector3d v = outward ? -1.0 * edgeVelocity : edgeVelocity;
            double speed = v.magnitude, bestScore = double.PositiveInfinity;
            Vector3d x = v / speed, y = point - Vector3d.Dot(point, x) * x;
            y = y.magnitude < 1e-6 * rm ? NormalThrough(new Vector3d(0, 0, 1), x) : y.normalized;
            const int steps = 48;
            double sma = 1.0 / (2.0 / edge - speed * speed / mu), px = Vector3d.Dot(point, x), py = Vector3d.Dot(point, y);
            var tried = new double[steps + 1];
            for (int i = 0; i <= steps; i++)
                tried[i] = i == steps ? rm * (1.0 - 1e-12) : Math.Exp(Math.Log(rm) * i / steps);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3d across = side * y;
                double Missed(double rp) => TryMiss(sma, edge, px, side * py, rm, rp, out double quick) ? quick
                    : Miss(mu, edge, speed, x, across, point, rp, out _, out _, out _, out _);
                double priorRp = 0.0, prior = double.NaN;
                for (int i = 0; i <= steps; i++)
                {
                    double rp = tried[i], f = Missed(rp);
                    if (!double.IsNaN(f) && !double.IsNaN(prior) && f * prior <= 0.0)
                    {
                        double a = priorRp, b = rp, fa = prior;
                        for (int k = 0; k < 80 && b - a > 1e-15 * b; k++)
                        {
                            double mid = 0.5 * (a + b), fm = Missed(mid);
                            if (double.IsNaN(fm)) { b = mid; continue; }
                            if (fm * fa <= 0.0) b = mid; else { a = mid; fa = fm; }
                        }
                        double root = 0.5 * (a + b);
                        double off = Miss(mu, edge, speed, x, side * y, point, root, out Pass pass, out Vector3d p, out Vector3d q, out double anomaly);
                        // A sign change where the orbit runs away to infinity is no root.
                        if (!(Math.Abs(off) < 1e-6 * rm)) { priorRp = rp; prior = f; continue; }
                        if (anomaly <= 0.0 || root >= floor)
                        {
                            double secs = SecondsAt(pass, anomaly);
                            ForgeConic c = pass.Conic(p, q, pointUT - secs);
                            if (outward)
                                c = pass.Conic(p, -1.0 * q, pointUT + secs);
                            double score = nearRp > 0.0 ? Math.Abs(root - nearRp) : (c.Vel(pointUT) - pointVelocity).magnitude;
                            if (score < bestScore) { bestScore = score; best = c; }
                        }
                    }
                    priorRp = rp; prior = f;
                }
            }
            return !double.IsInfinity(bestScore);
        }

        // The miss alone, which the search for a root asks for a hundred times a pass: every angle left as its sine and cosine, and
        // (px, py) the point in the plane of x and y. False near a root or a limit, where the last digits decide which way the
        // search goes on: there the full one answers, so a flight does not depend on this shortcut.
        private static bool TryMiss(double sma, double edge, double px, double py, double rm, double rp, out double miss)
        {
            const double Near = 1e-10;
            miss = double.NaN;
            double ecc = 1.0 - rp / sma, p = rp * (1.0 + ecc), far = sma * (1.0 + ecc) / edge - 1.0;
            if (ecc < 1.0 && Math.Abs(far) < Near || Math.Abs(ecc - 1.0) < Near || ecc < 1e-3) return false;
            if (ecc < 1.0 && far < 0.0) return true;
            double cosEdge = Math.Max(-1.0, Math.Min(1.0, (p / edge - 1.0) / ecc)), sinEdge = Math.Sqrt(1.0 - cosEdge * cosEdge);
            double up = ecc + cosEdge, h = Math.Sqrt(up * up + sinEdge * sinEdge), cosHere = (sinEdge * px - up * py) / h / rm, den = 1.0 + ecc * cosHere;
            if (Math.Abs(den) < 1e-6 || Math.Abs(cosHere - cosEdge) < Near || h < 1e-6) return false;
            if (den < 0.0 || cosHere < cosEdge) return true;
            miss = p / den - rm;
            return Math.Abs(miss) > Near * rm;
        }

        private static double Miss(double mu, double edge, double speed, Vector3d x, Vector3d y, Vector3d point, double rp,
            out Pass pass, out Vector3d p, out Vector3d q, out double anomaly)
        {
            pass = PassOf(mu, rp, edge, speed);
            if (!pass.Reaches) { p = q = Vector3d.zero; anomaly = 0.0; return double.NaN; }
            double c = Math.Cos(pass.InAngle), s = Math.Sin(pass.InAngle);
            p = c * x - s * y;
            q = s * x + c * y;
            anomaly = Math.Atan2(Vector3d.Dot(point, q), Vector3d.Dot(point, p));
            double den = 1.0 + pass.Ecc * Math.Cos(anomaly);
            if (!(den > 0.0) || Math.Abs(anomaly) >= pass.EdgeAnomaly) return double.NaN;
            return rp * (1.0 + pass.Ecc) / den - point.magnitude;
        }

        private static double SecondsAt(in Pass pass, double anomaly)
        {
            double rate = Math.Sqrt(pass.Mu / Math.Abs(pass.Sma * pass.Sma * pass.Sma));
            if (pass.Ecc < 1.0)
            {
                double ea = 2.0 * Math.Atan(Math.Sqrt((1.0 - pass.Ecc) / (1.0 + pass.Ecc)) * Math.Tan(anomaly * 0.5));
                return (ea - pass.Ecc * Math.Sin(ea)) / rate;
            }
            double half = Math.Sqrt((pass.Ecc - 1.0) / (pass.Ecc + 1.0)) * Math.Tan(anomaly * 0.5);
            double ha = Math.Log((1.0 + half) / (1.0 - half));
            return (pass.Ecc * Math.Sinh(ha) - ha) / rate;
        }

        // ------------------------------------------------------------------ arcs

        /// <summary>The orbit from one place to another in a given time (the product's own Lambert solver, sharpened by
        /// shooting until its end is within a millimetre or as near as the numbers go).</summary>
        internal static bool TryArc(double mu, Vector3d r1, double t1, Vector3d r2, double t2, Vector3d normal, out ForgeConic arc)
        {
            arc = default(ForgeConic);
            if (!UvLambert.Solve(mu, r1, r2, t2 - t1, true, normal, out Vector3d v1, out _)) return false;
            return TryAim(mu, r1, v1, t1, r2, t2, 4, false, out arc);
        }

        /// <summary>The orbit from one place to another in a given time that is nearest to the one with the speed
        /// <paramref name="v1"/>, found by shooting: it goes round as often as that one. <paramref name="shorten"/>: a step that
        /// would overshoot is halved, which a way that goes round more than once needs.</summary>
        internal static bool TryAim(double mu, Vector3d r1, Vector3d v1, double t1, Vector3d r2, double t2, int shots, bool shorten, out ForgeConic arc)
        {
            arc = ForgeConic.FromState(mu, r1, v1, t1);
            for (int i = 0; i < shots; i++)
            {
                Vector3d miss = r2 - arc.Pos(t2);
                if (!(miss.magnitude > 1e-3)) return !double.IsNaN(miss.magnitude);
                double h = Math.Max(1e-6, 1e-7 * v1.magnitude);
                Vector3d at = arc.Pos(t2);
                Vector3d jx = (ForgeConic.FromState(mu, r1, v1 + new Vector3d(h, 0, 0), t1).Pos(t2) - at) / h;
                Vector3d jy = (ForgeConic.FromState(mu, r1, v1 + new Vector3d(0, h, 0), t1).Pos(t2) - at) / h;
                Vector3d jz = (ForgeConic.FromState(mu, r1, v1 + new Vector3d(0, 0, h), t1).Pos(t2) - at) / h;
                double det = Vector3d.Dot(jx, Vector3d.Cross(jy, jz));
                if (det == 0.0 || double.IsNaN(det)) return false;
                Vector3d step = new Vector3d(Vector3d.Dot(miss, Vector3d.Cross(jy, jz)), Vector3d.Dot(jx, Vector3d.Cross(miss, jz)),
                    Vector3d.Dot(jx, Vector3d.Cross(jy, miss))) / det;
                double share = 1.0;
                while (shorten && share > 1e-3 && !((r2 - ForgeConic.FromState(mu, r1, v1 + share * step, t1).Pos(t2)).magnitude < miss.magnitude)) share *= 0.5;
                v1 += (share > 1e-3 ? share : 1.0) * step;
                arc = ForgeConic.FromState(mu, r1, v1, t1);
            }
            return (r2 - arc.Pos(t2)).magnitude < 1.0;
        }
    }
}
