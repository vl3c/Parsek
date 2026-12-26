using System;
using System.Collections.Generic;
using Parsek.Reaim;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>The stock bodies of the frozen table (<see cref="SplitRuleV4.BodyOf"/>) as a tour asks for
    /// them, with any more a test adds.</summary>
    internal sealed class StockTourBodies : ITourBodies
    {
        private readonly Dictionary<string, TourBody> known = new Dictionary<string, TourBody>();

        /// <summary>Every orbit as a circle in one plane, as the simulator and the rules' own counts have them.</summary>
        internal bool Flat;

        // Radius and lowest safe height of a body that is not a stock one.
        private readonly Dictionary<string, double> radii = new Dictionary<string, double>();

        internal double RadiusOf(string name) => radii.TryGetValue(name, out double r) ? r : SplitRuleV4.BodyOf(name).Radius;
        internal double FloorOf(string name) => radii.TryGetValue(name, out double r) ? 1.1 * r : SplitRuleV4.BodyOf(name).Floor;

        /// <summary>A planet past Jool of a planet pack: an orbit and a size like those of Sarnus, the first one of
        /// Outer Planets Mod (rounded).</summary>
        internal StockTourBodies WithOuterPlanet()
        {
            radii["Sarnus"] = 5.3e6;
            return Add("Sarnus", "Sun", 8.2e12, 2.74e9, 28500.0, 1.258e11, 0.053, 2.0, 184.0, 0.0, 2.88);
        }

        internal StockTourBodies Add(string name, string parent, double mu, double soi, double day,
            double sma = 0, double ecc = 0, double inc = 0, double lan = 0, double argPe = 0, double m0 = 0)
        {
            if (Flat)
                ecc = inc = 0.0;
            var body = new TourBody { Name = name, Parent = parent, Mu = mu, SoiRadius = soi, DaySeconds = day, InitialRotationDeg = 40.0,
                ClearRadius = FloorOf(name) };
            if (parent != null)
                Xunit.Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(new OrbitSegment
                {
                    bodyName = parent, semiMajorAxis = sma, eccentricity = ecc, inclination = inc,
                    longitudeOfAscendingNode = lan, argumentOfPeriapsis = argPe, meanAnomalyAtEpoch = m0,
                }, Find(parent).Mu, out body.Orbit));
            known[name] = body;
            return this;
        }

        public string HomeName => "Kerbin";

        public TourBody Find(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            if (known.TryGetValue(name, out TourBody body))
                return body;
            SplitRuleV4.Body b = SplitRuleV4.BodyOf(name);
            if (!b.Known)
                return null;
            Add(name, b.Parent, b.GravParameter, b.SoiRadius, b.RotationPeriod, b.Sma, b.Ecc, b.Inc, b.Lan, b.ArgPe, b.MeanAnomalyAtEpoch);
            return known[name];
        }
    }

    /// <summary>
    /// Makes the recorded orbits of a flight that passes planets on real conics: out of a low orbit, round the
    /// Sun from edge to edge, past each planet on the hyperbola that joins the arcs, and into an orbit at the
    /// last one. The times are the test's; the arcs join the edges, so what a pass bends is what the two arcs
    /// next to it ask for.
    /// </summary>
    internal static class TourForge
    {
        internal const double Day = 21600.0;

        /// <summary>Kerbin, past Eve without a burn, and into an orbit round Duna.</summary>
        internal static List<OrbitSegment> EveThenDuna(StockTourBodies bodies)
            => Fly(bodies, new[] { "Kerbin", "Eve", "Duna" }, new[] { 1892.74 * Day, 2030.54 * Day, 2396.61 * Day });

        internal static List<OrbitSegment> StraightToDuna(StockTourBodies bodies, double stay = 3 * Day)
            => Fly(bodies, new[] { "Kerbin", "Duna" }, new[] { 229.74 * Day, 498.13 * Day }, stay);

        /// <summary>The best times for a flight with these planets in this order that needs no burn at any of
        /// them, near the given start and arc lengths: what a player would plan.</summary>
        internal static double[] PlanTimes(StockTourBodies bodies, string[] planets, double leave, double[] arcs)
        {
            var t = new double[planets.Length];
            t[0] = leave;
            for (int i = 1; i < t.Length; i++)
                t[i] = t[i - 1] + arcs[i - 1];
            double cost = Burnt(bodies, planets, t);
            for (double s = 20 * Day; s > 60.0; s *= 0.5)
                for (int again = 0; again < 30; again++)
                {
                    double before = cost;
                    for (int i = 0; i < t.Length; i++)
                        for (int sign = -1; sign <= 1; sign += 2)
                        {
                            t[i] += sign * s;
                            double c = Burnt(bodies, planets, t);
                            if (c < cost) cost = c; else t[i] -= sign * s;
                        }
                    if (!(cost < before)) break;
                }
            return t;
        }

        // Speed out of the first planet, a little of that into the last, and what a pass cannot give.
        internal static double Burnt(StockTourBodies bodies, string[] planets, double[] t)
        {
            double sum = 0.0;
            Vector3d arriving = Vector3d.zero;
            for (int a = 0; a + 1 < t.Length; a++)
            {
                if (!Arc(bodies, planets, t, a, out Vector3d leaving, out Vector3d next))
                    return 1e9;
                if (a == 0)
                    sum += leaving.magnitude;
                else
                {
                    TourBody b = bodies.Find(planets[a]);
                    double v = Math.Min(arriving.magnitude, leaving.magnitude);
                    double low = 1.15 * bodies.FloorOf(planets[a]);
                    double most = 2.0 * Math.Asin(1.0 / (1.0 + low * v * v / b.Mu));
                    double bend = KeptFirstLeg.BendDegrees(arriving, leaving) * Math.PI / 180.0;
                    sum += 3.0 * Math.Abs(arriving.magnitude - leaving.magnitude) + 60.0 * v * Math.Max(bend - most, 0.0);
                }
                arriving = next;
            }
            return sum + 0.3 * arriving.magnitude;
        }

        internal static bool Arc(StockTourBodies bodies, string[] planets, double[] t, int a, out Vector3d leaving, out Vector3d arriving)
        {
            TourBody from = bodies.Find(planets[a]), to = bodies.Find(planets[a + 1]);
            leaving = arriving = Vector3d.zero;
            if (!(t[a + 1] > t[a])) return false;
            from.StateAt(t[a], out Vector3d r1, out Vector3d v1);
            to.StateAt(t[a + 1], out Vector3d r2, out Vector3d v2);
            if (!UvLambert.Solve(bodies.Find(from.Parent).Mu, r1, r2, t[a + 1] - t[a], true, out leaving, out arriving))
                return false;
            leaving -= v1;
            arriving -= v2;
            return true;
        }

        /// <summary>The recorded orbits. <paramref name="t"/>: when the ship is nearest to each planet's
        /// centre, but the edge for the first and the last.</summary>
        internal static List<OrbitSegment> Fly(StockTourBodies bodies, string[] planets, double[] t, double stayInLastOrbit = 3 * Day)
        {
            int arcs = planets.Length - 1;
            var leaving = new Vector3d[arcs];
            var arriving = new Vector3d[arcs];
            for (int a = 0; a < arcs; a++)
                Xunit.Assert.True(Arc(bodies, planets, t, a, out leaving[a], out arriving[a]));
            // The arcs run from edge to edge, so their speeds are those of the edges, a little off the centres'.
            for (int pass = 0; pass < 8; pass++)
                Fly(bodies, planets, t, stayInLastOrbit, leaving, arriving);
            return Fly(bodies, planets, t, stayInLastOrbit, leaving, arriving);
        }

        private static List<OrbitSegment> Fly(StockTourBodies bodies, string[] planets, double[] t, double stayInLastOrbit,
            Vector3d[] leaving, Vector3d[] arriving)
        {
            int arcs = planets.Length - 1;
            var list = new List<OrbitSegment>();
            TourBody home = bodies.Find(planets[0]);
            string sun = home.Parent;
            double homeRadius = bodies.RadiusOf(planets[0]);

            // Out of a low orbit in the plane of the way out.
            OneWay(home, leaving[0], false, 1.3 * homeRadius, 0.0, out double toEdge);
            double edge = t[0], burn = edge - toEdge;
            TwoBodyOrbit escape = OneWay(home, leaving[0], false, 1.3 * homeRadius, burn, out _);
            escape.GetStateAtUT(burn, out Vector3d low, out Vector3d fast);
            Xunit.Assert.True(TwoBodyOrbit.TryCreate(low, fast * (Math.Sqrt(home.Mu / low.magnitude) / fast.magnitude), home.Mu, burn, out TwoBodyOrbit parking));
            list.Add(Segment(parking, home.Name, burn - 0.7 * parking.Period, burn));
            list.Add(Segment(escape, home.Name, burn, edge));

            var nextLeaving = new Vector3d[arcs];
            var nextArriving = new Vector3d[arcs];
            TwoBodyOrbit exitOrbit = escape;
            TourBody at = home;
            for (int a = 0; a < arcs; a++)
            {
                TourBody next = bodies.Find(planets[a + 1]);
                bool last = a + 1 == arcs;
                double periapsis = 1.5 * bodies.FloorOf(planets[a + 1]), down, up = 0.0;
                TwoBodyOrbit wayIn, wayOut = default;
                if (last)
                {
                    OneWay(next, arriving[a], true, periapsis, 0.0, out down);
                    wayIn = OneWay(next, arriving[a], true, periapsis, t[a + 1] + down, out _);
                }
                else
                {
                    PassBy(next, arriving[a], leaving[a + 1], t[a + 1], out wayIn, out wayOut, out down, out up);
                }
                double lowest = last ? t[a + 1] + down : t[a + 1];
                OrbitSegment sunArc = SunArc(bodies.Find(sun), at, exitOrbit, edge, next, wayIn, lowest - down);
                list.Add(sunArc);
                Speeds(bodies.Find(sun), sunArc, at, next, out nextLeaving[a], out nextArriving[a]);
                list.Add(Segment(wayIn, next.Name, lowest - down, lowest));
                if (last)
                {
                    wayIn.GetStateAtUT(lowest, out Vector3d r, out Vector3d v);
                    Xunit.Assert.True(TwoBodyOrbit.TryCreate(r, v * (Math.Sqrt(1.2 * next.Mu / r.magnitude) / v.magnitude), next.Mu, lowest, out wayOut));
                    up = stayInLastOrbit;
                }
                list.Add(Segment(wayOut, next.Name, lowest, lowest + up));
                exitOrbit = wayOut;
                at = next;
                edge = lowest + up;
            }
            nextLeaving.CopyTo(leaving, 0);
            nextArriving.CopyTo(arriving, 0);
            return list;
        }

        private static void Speeds(TourBody sun, OrbitSegment arc, TourBody from, TourBody to, out Vector3d leaving, out Vector3d arriving)
        {
            Xunit.Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(arc, sun.Mu, out TwoBodyOrbit orbit));
            orbit.GetStateAtUT(arc.startUT, out _, out Vector3d v1);
            from.StateAt(arc.startUT, out _, out Vector3d p1);
            orbit.GetStateAtUT(arc.endUT, out _, out Vector3d v2);
            to.StateAt(arc.endUT, out _, out Vector3d p2);
            leaving = v1 - p1;
            arriving = v2 - p2;
        }

        private static OrbitSegment SunArc(TourBody sun, TourBody from, TwoBodyOrbit exitOrbit, double exitUT,
            TourBody to, TwoBodyOrbit entryOrbit, double entryUT)
        {
            from.StateAt(exitUT, out Vector3d r1, out _);
            to.StateAt(entryUT, out Vector3d r2, out _);
            exitOrbit.GetStateAtUT(exitUT, out Vector3d d1, out _);
            entryOrbit.GetStateAtUT(entryUT, out Vector3d d2, out _);
            Xunit.Assert.True(UvLambert.Solve(sun.Mu, r1 + d1, r2 + d2, entryUT - exitUT, true, out Vector3d v1, out _));
            Xunit.Assert.True(TwoBodyOrbit.TryCreate(r1 + d1, v1, sun.Mu, exitUT, out TwoBodyOrbit arc));
            return Segment(arc, sun.Name, exitUT, entryUT);
        }

        // The way past a body with these speeds at the edge: the same hyperbola twice when they are as fast as each
        // other, else two that meet at their lowest point, where the ship burned.
        private static void PassBy(TourBody body, Vector3d arriving, Vector3d leaving, double lowest,
            out TwoBodyOrbit wayIn, out TwoBodyOrbit wayOut, out double down, out double up)
        {
            Vector3d u = arriving.normalized, w = leaving.normalized;
            double a1 = HalfAxis(body, arriving.magnitude), a2 = HalfAxis(body, leaving.magnitude);
            double bend = KeptFirstLeg.BendDegrees(u, w) * Math.PI / 180.0, low = 1.0, high = body.SoiRadius * 0.9;
            for (int i = 0; i < 200; i++)
            {
                double q = Math.Sqrt(low * high);
                if (EdgeAngle(a1, 1.0 + q / a1, body.SoiRadius, out _) + EdgeAngle(a2, 1.0 + q / a2, body.SoiRadius, out _) > bend)
                    low = q;
                else
                    high = q;
            }
            double half = EdgeAngle(a1, 1.0 + high / a1, body.SoiRadius, out _);
            Vector3d side = (w - u * Vector3d.Dot(u, w)).normalized;
            Vector3d along = u * Math.Cos(half) + side * Math.Sin(half), away = u * Math.Sin(half) - side * Math.Cos(half);
            wayIn = Hyperbola(body, a1, high, along, away, lowest, out down);
            wayOut = Hyperbola(body, a2, high, along, away, lowest, out up);
        }

        // The way in from the edge, or out to it, with this speed there and this lowest point.
        private static TwoBodyOrbit OneWay(TourBody body, Vector3d speed, bool goesIn, double periapsis, double lowest,
            out double toEdge)
        {
            double a = HalfAxis(body, speed.magnitude), half = EdgeAngle(a, 1.0 + periapsis / a, body.SoiRadius, out _);
            Vector3d u = speed.normalized, side = Vector3d.Cross(new Vector3d(0, 0, 1), u).normalized;
            // Round the way planets go: on by the bend from the way in, back by it from the way out.
            double sign = goesIn ? 1.0 : -1.0;
            return Hyperbola(body, a, periapsis, u * Math.Cos(half) + side * (sign * Math.Sin(half)),
                u * (sign * Math.Sin(half)) - side * Math.Cos(half), lowest, out toEdge);
        }

        private static double HalfAxis(TourBody body, double speed)
        {
            double excess2 = speed * speed - 2.0 * body.Mu / body.SoiRadius;
            Xunit.Assert.True(excess2 > 0.0, "too slow to leave " + body.Name);
            return body.Mu / excess2;
        }

        private static TwoBodyOrbit Hyperbola(TourBody body, double a, double q, Vector3d along, Vector3d away, double lowest,
            out double toEdge)
        {
            double e = 1.0 + q / a, fast = Math.Sqrt(body.Mu * (1.0 + e) / q);
            Xunit.Assert.True(TwoBodyOrbit.TryCreate(away * q, along * fast, body.Mu, lowest, out TwoBodyOrbit orbit));
            EdgeAngle(a, e, body.SoiRadius, out double f);
            toEdge = (e * Math.Sinh(f) - f) * Math.Sqrt(a * a * a / body.Mu);
            return orbit;
        }

        // The angle between the speed at the edge and that at the lowest point.
        private static double EdgeAngle(double a, double e, double edge, out double hyperbolic)
        {
            hyperbolic = Math.Acosh((edge / a + 1.0) / e);
            double cos = (a * (e * e - 1.0) / edge - 1.0) / e;
            return Math.Atan2(Math.Sqrt(Math.Max(1.0 - cos * cos, 0.0)), e + cos);
        }

        private static class Math
        {
            internal const double PI = System.Math.PI;
            internal static double Sqrt(double x) => System.Math.Sqrt(x);
            internal static double Max(double a, double b) => System.Math.Max(a, b);
            internal static double Min(double a, double b) => System.Math.Min(a, b);
            internal static double Abs(double x) => System.Math.Abs(x);
            internal static double Sin(double x) => System.Math.Sin(x);
            internal static double Cos(double x) => System.Math.Cos(x);
            internal static double Asin(double x) => System.Math.Asin(x);
            internal static double Atan2(double y, double x) => System.Math.Atan2(y, x);
            internal static double Sinh(double x) => System.Math.Sinh(x);
            internal static double Acosh(double x) => System.Math.Log(x + System.Math.Sqrt(x * x - 1.0));
        }

        private static OrbitSegment Segment(TwoBodyOrbit orbit, string body, double from, double until)
            => BallisticExtrapolator.CreateSegmentStoredFrame(orbit, body, from, until);
    }
}
