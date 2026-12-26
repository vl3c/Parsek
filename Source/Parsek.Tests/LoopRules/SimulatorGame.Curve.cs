using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>The page's curve through the points of <see cref="Way"/>, and how far it runs from the way the game flies.</summary>
    internal static partial class SimulatorGame
    {
        /// <summary>One place where the page draws the ship away from where the game has it.</summary>
        internal struct CurveOff
        {
            internal string Kind, Body;
            internal double At, Meters, Radius;
        }

        // As onGame in tools/route-simulator/src/game.js: smooth through the points, share in thousandths of the stretch.
        internal static bool Curve(double[] points, double share, out double r, out double rad)
        {
            r = rad = 0.0;
            double[] w = PieceAt(points, share);
            int n = w.Length / 3;
            if (n == 0)
                return false;
            share = Math.Min(w[3 * n - 3], Math.Max(w[0], share));
            int i = 0;
            while (i < n - 2 && w[3 * i + 3] < share) i++;
            double S(int j) => w[3 * j];
            double Step(int j, int d) => (w[3 * j + 3 + d] - w[3 * j + d]) / Math.Max(1e-9, S(j + 1) - S(j));
            double Slope(int j, int d)
            {
                if (j == 0) return Step(0, d);
                if (j == n - 1) return Step(n - 2, d);
                double a = S(j) - S(j - 1), b = S(j + 1) - S(j);
                return (Step(j - 1, d) * b + Step(j, d) * a) / Math.Max(1e-9, a + b);
            }
            double V(int d)
            {
                if (n < 2) return w[d];
                double h = S(i + 1) - S(i), f = h > 0.0 ? (share - S(i)) / h : 0.0;
                return w[3 * i + d] * (1 + 2 * f) * (1 - f) * (1 - f) + Slope(i, d) * h * f * (1 - f) * (1 - f)
                    + w[3 * i + 3 + d] * f * f * (3 - 2 * f) + Slope(i + 1, d) * h * f * f * (f - 1);
            }
            r = Math.Max(0.0, V(1)) * 1e3;
            rad = V(2) / 1e3;
            return true;
        }

        // The points of the curve that a share is on: a height of -1 ends one. None between two.
        private static double[] PieceAt(double[] w, double share)
        {
            for (int from = 0, i = 1; i < w.Length; i += 3)
                if (w[i] < 0.0)
                {
                    if (share < w[i - 1])
                        return share >= w[from] || from == 0 ? w.Skip(from).Take(i - 1 - from).ToArray() : new double[0];
                    from = i + 2;
                    if (from >= w.Length)
                        return new double[0];
                }
                else if (i + 2 >= w.Length)
                    return share >= w[from] || from == 0 ? w.Skip(from).ToArray() : new double[0];
            return new double[0];
        }

        internal static List<CurveOff> CurveOffs(Example e, bool route, int looks)
        {
            var offs = new List<CurveOff>();
            LoopFlight.ResetProduct();
            using (LoopWorld world = e.OuterPlanets ? OuterPlanetsTable.World() : LoopWorld.Stock())
            {
                ForgedFlight f = Forge(world, e);
                LoopFlight l = ForgedFlights.Play(world, f, route);
                if (l.Refusal != null)
                    return offs;
                foreach (Flown t in Launches(l, 1, true))
                    foreach (Phase p in Phases(world, f, t.Leaves, t.When, t.Launch.Waits))
                    {
                        string way = Way(world, t, p);
                        double[] w = way == "[]" ? new double[0] : way.Trim('[', ']').Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                        for (int k = 0; k <= looks; k++)
                        {
                            double live = Math.Min(p.To - 0.3, p.From + 0.3 + (p.To - p.From) * k / looks), share = 1000.0 * (live - p.From) / (p.To - p.From);
                            bool drawn = t.Film.Where(t.Launch.Cycle, live, out ProbeGhost g), page = Curve(w, share, out double r, out double rad);
                            double x = r * Math.Cos(rad), y = r * Math.Sin(rad);
                            if (!drawn && !page)
                                continue;
                            Vector3d at = drawn ? g.Pos - world.BodyPos(p.Body, live) : Vector3d.zero;
                            offs.Add(new CurveOff
                            {
                                Kind = p.Kind, Body = p.Body, At = live - t.Leaves, Radius = Math.Sqrt(at.x * at.x + at.y * at.y),
                                Meters = drawn && page ? Math.Sqrt((at.x - x) * (at.x - x) + (at.y - y) * (at.y - y)) : drawn ? -1.0 : -2.0,
                            });
                        }
                    }
            }
            return offs;
        }
    }
}
