using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>The trips of a forged flight from one body to another: when to leave and arrive, and the flight along the solved
    /// way (<see cref="ForgeTransfer"/>).</summary>
    internal sealed partial class FlightForge
    {
        private const int LeaveSteps = 60, FlightSteps = 14, MoonSteps = 16, MoonPlaces = 36, FinerMoonPlaces = 8;

        private void GoTo(int i, int j)
        {
            Stop end = stops[j];
            if (at == At.Ground) { Climb(sky.Radius(body) + LowOrbit(body), double.NaN); least = now + 60.0; }
            var arcs = new List<ForgeTransfer.Arc>();
            ForgeTransfer way = Search(conic, i, j, least, plan, arcs);
            plan = null;
            List<ForgeTransfer.Node> nodes = way.Nodes;
            ForgeTransfer.Node last = nodes[nodes.Count - 1];

            Coast(nodes[0].UT);
            int node = 0;
            for (int k = 0; k < arcs.Count; k++)
            {
                ForgeTransfer.Arc a = arcs[k];
                if (a.Body != body)
                {
                    bool deeper = sky.Parent(a.Body) == body;
                    if (!deeper) AddEvent(ForgedEventKind.SoiExit, now, 0);
                    body = a.Body;
                    conic = a.Conic;
                    if (deeper) AddEvent(ForgedEventKind.SoiEntry, now, 0);
                }
                else
                {
                    if (k > 0 && a.FromNode != node && nodes[a.FromNode].Kind == ForgeTransfer.NodeKind.Pass) AddEvent(ForgedEventKind.Pass, now, 0, 0.0, a.Conic);
                    SetOrbit(a.Conic, nodes[a.FromNode].Burn);
                }
                node = a.FromNode;
                if (k < arcs.Count - 1) Coast(a.EndUT);
            }

            Site(end);
            switch (end.Kind)
            {
                case StopKind.Ground:
                case StopKind.Base: Descend(last.UT, end.Altitude); break;
                case StopKind.AirBrake: Brake(last, end); break;
                default:
                    Coast(last.UT);
                    Vector3d p = conic.Pos(now), along = Vector3d.Cross(last.PlaneNormal, p.normalized);
                    ForgeConic around = ForgeConic.FromState(conic.Mu, p, Math.Sqrt(conic.Mu * (1.0 + last.EndEcc) / p.magnitude) * along, now);
                    SetOrbit(around, (around.Vel(now) - conic.Vel(now)).magnitude);
                    least = now + end.Laps * conic.Period;
                    if (end.Kind != StopKind.Station) break;
                    least = now + 60.0;
                    ForgedStation known = Known(end.Name);
                    if (known == null) Trail(end); else ToStation(known);
                    break;
            }
        }

        // Through the air at the lowest point: from the orbit it came on to one with the same lowest point that rises less far.
        private void Brake(ForgeTransfer.Node last, Stop s)
        {
            ForgeConic came = conic;
            double rp = came.PeR, ra = sky.Radius(body) + s.Ecc, half = came.SecondsToRadius(sky.Radius(body) + sky.Air(body));
            double t0 = last.UT - half, sma = 0.5 * (rp + ra);
            Coast(t0);
            ForgeConic goes = ForgeConic.FromPeriapsis(came.Mu, sma, 1.0 - rp / sma, came.P, came.Q, last.UT);
            double t1 = last.UT + goes.SecondsToRadius(sky.Radius(body) + sky.Air(body));
            Add(new Piece
            {
                Kind = PieceKind.Air, Body = body, StartUT = t0, EndUT = t1, Conic = came,
                Path = ut =>
                {
                    double x = (ut - t0) / (t1 - t0), w = x * x * x * (10.0 - 15.0 * x + 6.0 * x * x);
                    return (1.0 - w) * came.Pos(ut) + w * goes.Pos(ut);
                },
            });
            now = t1;
            conic = goes;
            AddEvent(ForgedEventKind.Pass, last.UT, 0);
            // Up at the far end the ship lifts its lowest point out of the air, so the orbit stays.
            double top = last.UT + 0.5 * goes.Period, low = sky.Radius(body) + LowOrbit(body);
            Burn(top, new ForgeConic { Mu = goes.Mu, Sma = 0.5 * (ra + low) });
            least = now + Math.Max(0.0, s.Laps - 0.5) * conic.Period;
        }

        private List<ForgeTransfer.Node> NodesOf(ForgeConic from, int i, int j)
        {
            var nodes = new List<ForgeTransfer.Node>
            {
                new ForgeTransfer.Node
                {
                    Kind = ForgeTransfer.NodeKind.Start, Body = body, Start = new ForgeTransfer.StartOrbit { Conic = from, Body = body },
                },
            };
            for (int k = i; k < j; k++)
                nodes.Add(stops[k].Kind == StopKind.Burn ? new ForgeTransfer.Node { Kind = ForgeTransfer.NodeKind.Burn, Body = stops[k].Body } : new ForgeTransfer.Node { Kind = ForgeTransfer.NodeKind.Pass, Body = stops[k].Body, Rp = sky.Radius(stops[k].Body) + stops[k].Altitude });
            Stop s = stops[j];
            ForgedStation known = s.Kind == StopKind.Station ? Known(s.Name) : null;
            string b = BodyOf(s);
            var end = new ForgeTransfer.Node { Kind = ForgeTransfer.NodeKind.End, Body = b, IncDeg = s.IncDeg };
            switch (s.Kind)
            {
                case StopKind.Ground:
                case StopKind.Base: end.Lands = true; end.Rp = LandingPeriapsis(b); break;
                case StopKind.AirBrake: end.Lands = true; end.Rp = sky.Radius(b) + s.Altitude; break;
                case StopKind.Station when known != null:
                    end.Rp = sky.Radius(b) + LowOrbit(b);
                    end.IncDeg = ForgeConic.Deg(Math.Acos(Math.Max(-1.0, Math.Min(1.0, known.Conic.W.z))));
                    break;
                default: end.Rp = sky.Radius(b) + s.Altitude; end.EndEcc = s.Ecc; break;
            }
            nodes.Add(end);
            return nodes;
        }

        /// <summary>The cheapest way for the trip to stop <paramref name="j"/> past the stops from <paramref name="i"/>. With
        /// <paramref name="planned"/> the ship leaves on the next lap after <paramref name="from"/> and only the other times
        /// are looked for near the planned ones; without it the whole way is timed, not leaving before
        /// <paramref name="from"/>.</summary>
        private ForgeTransfer Search(ForgeConic orbit, int i, int j, double from, double[] planned, List<ForgeTransfer.Arc> arcs)
        {
            int burns = Array.FindIndex(stops, i, j - i, s => s.Kind == StopKind.Burn);
            if (burns >= 0) return WithABurn(orbit, i, j, burns, from, planned, arcs);
            List<ForgeTransfer.Node> nodes = NodesOf(orbit, i, j);
            int n = nodes.Count;
            var way = new ForgeTransfer(sky, nodes);
            bool pastOnWayOut = n > 2 && sky.CommonParent(body, nodes[1].Body) == body;
            bool[] beside = nodes.Select((x, k) => PassesMoonBeside(nodes, k)).ToArray();
            string common = sky.CommonParent(nodes[0].Body, nodes[beside.Skip(1).TakeWhile(x => x).Count() + 1].Body), lastCommon = sky.CommonParent(nodes[n - 2].Body, nodes[n - 1].Body);
            bool freeStart = common == body && !beside.Any(x => x);
            double lap = orbit.Period;
            var tries = new List<double[]>();
            string why = null;

            double Cost(double[] t)
            {
                for (int k = 0; k < n; k++) nodes[k].UT = t[k];
                if (t[0] < from) return double.PositiveInfinity;
                for (int k = 1; k < n; k++) if (!(t[k] > t[k - 1])) return double.PositiveInfinity;
                if (way.Solve()) return way.Cost;
                why = way.Why;
                return double.PositiveInfinity;
            }

            double[] set = n == 2 ? stops[j].Times : null;
            if (set != null) tries.Add(set);
            else if (beside.Any(x => x))
            {
                tries.Add(planned != null ? (double[])planned.Clone() : PastMoons(orbit, i, j, from, nodes, beside, Cost));
                if (planned != null && pastOnWayOut) LeaveToMoon(orbit, nodes[1].Body, 0.0, tries[0], from);
            }
            else if (freeStart && nodes[n - 1].Body != common)
                tries = planned == null ? Coarse(nodes, common, from, double.NaN, double.NaN)
                    // The same place of the orbit against the other body, on a lap the ship can still use.
                    : Coarse(nodes, common, from, 1.1 * lap, planned[1] - planned[0]);
            else if (planned != null)
            {
                tries.Add((double[])planned.Clone());
                tries[0][0] = from + 0.5 * lap;
            }
            else if (nodes[n - 1].Body == common && n == 2)
                tries.Add(new[] { from + 0.5 * lap, from + lap });
            else if (nodes[n - 1].Body == common)
                // The last way, half a lap round the common body, is timed by where the pass before it is.
                tries = Coarse(nodes.GetRange(0, n - 1), common, from + 0.5 * lap, double.NaN, double.NaN)
                    .Select(t => t.Concat(new[] { t[n - 2] + (t[n - 2] - t[0]) }).ToArray()).ToList();
            else
                tries = Coarse(nodes, common, from + 0.5 * lap, double.NaN, double.NaN);

            double[] best = tries[0];
            double cost = double.PositiveInfinity;
            // Between moons with wide spheres the time from centre to centre says too little: longer and shorter ones too.
            foreach (double stretch in set != null ? new[] { 1.0 } : new[] { 1.0, 1.25, 0.8, 1.6 })
                for (int k = 0; k < tries.Count && double.IsInfinity(cost); k++)
                {
                    best = (double[])tries[k].Clone();
                    for (int m = 1; m < n; m++) best[m] = best[0] + stretch * (best[m] - best[0]);
                    cost = Cost(best);
                }
            // Where a moon stands on its way round decides what its planet's pull is worth: look at one whole lap of it.
            if (planned == null && set == null && !freeStart && sky.Parent(body) != common) Lap(0, sky.OrbitOf(body).Period);
            if (planned == null && set == null && nodes[n - 1].Body != lastCommon && sky.Parent(nodes[n - 1].Body) != lastCommon) Lap(n - 1, sky.OrbitOf(nodes[n - 1].Body).Period);

            void Lap(int which, double period)
            {
                double[] at0 = (double[])best.Clone();
                for (int k = 0; k < MoonSteps; k++)
                {
                    double[] t = (double[])at0.Clone();
                    t[which] += period * k / MoonSteps;
                    double c = Cost(t);
                    if (c < cost) { cost = c; best = t; }
                }
            }

            double[] step = new double[n];
            for (int k = 0; k < n; k++) step[k] = 0.04 * (best[n - 1] - best[0]);
            if (!freeStart && planned != null) step[0] = 0.0;
            if (freeStart || pastOnWayOut) step[0] = 0.02 * lap;
            for (int k = 1; k < n; k++) if (beside[k]) step[k] = 0.01 * sky.OrbitOf(nodes[k].Body).Period;
            if (nodes[n - 1].Body == lastCommon) step[n - 1] = 0.0;
            for (int round = 0; round < 7 && set == null; round++)
            {
                bool better = false;
                for (int k = 0; k < n; k++)
                    for (int side = -1; side <= 1 && step[k] > 0.0; side += 2)
                    {
                        double[] t = (double[])best.Clone();
                        t[k] += side * step[k];
                        double c = Cost(t);
                        if (c < cost + level) { cost = c; best = t; better = true; break; }
                    }
                if (!better) for (int k = 0; k < n; k++) step[k] *= 0.4;
            }
            if (double.IsInfinity(cost)) throw Cannot("no way from " + body + " to " + nodes[n - 1].Body + ": " + why);

            Stop to = stops[j];
            if (arcs != null && Lands(to) && !double.IsNaN(to.Lon)) TurnToSite(way, nodes[n - 1], to, best, Cost);
            // The ship cannot burn before it is there; the same place comes round a lap later.
            if (!freeStart && nodes[0].UT < from)
            {
                double first = nodes[0].UT;
                for (int k = 1; k <= 6; k++)
                {
                    best[0] = first + k * lap;
                    if (!double.IsInfinity(Cost(best)) && nodes[0].UT >= from) break;
                }
            }
            for (int k = 0; k < n; k++) nodes[k].UT = best[k];
            if (!way.Solve(arcs)) throw Cannot(way.Why);
            return way;
        }

        /// <summary>The way without the burn is timed first. At its times the place of the burn is moved off that way until the burn is
        /// as strong as asked.</summary>
        private ForgeTransfer WithABurn(ForgeConic orbit, int i, int j, int at, double from, double[] planned, List<ForgeTransfer.Arc> arcs)
        {
            Stop[] all = stops;
            Stop burn = all[at];
            int node = at - i + 1;
            var times = new List<double>();
            var straight = new List<ForgeTransfer.Arc>();
            try
            {
                stops = all.Where((s, k) => k != at).ToArray();
                ForgeTransfer direct = Search(orbit, i, j - 1, from, planned?.Where((t, k) => k != node).ToArray(), straight);
                times.AddRange(direct.Nodes.Select(n => n.UT));
            }
            finally { stops = all; }
            double burnUT = times[node - 1] + burn.Laps * (times[node] - times[node - 1]);
            times.Insert(node, burnUT);
            Vector3d place = straight.Single(a => a.Body == burn.Body && a.StartUT < burnUT && a.EndUT > burnUT).Conic.Pos(burnUT);
            List<ForgeTransfer.Node> nodes = NodesOf(orbit, i, j);
            var way = new ForgeTransfer(sky, nodes);
            bool Solve(double off, List<ForgeTransfer.Arc> to)
            {
                for (int k = 0; k < nodes.Count; k++) nodes[k].UT = times[k];
                nodes[node].Place = place * (1.0 + off) + place.magnitude * off * burn.Ecc * Up;
                return way.Solve(to);
            }
            double less = 0.0, more = 0.01;
            while (Solve(more, null) && nodes[node].Burn < burn.Altitude) { less = more; more *= 1.5; }
            if (!(nodes[node].Burn >= burn.Altitude)) throw Cannot("no burn as strong as that on the way: " + way.Why);
            for (int k = 0; k < 40; k++)
            {
                double middle = 0.5 * (less + more);
                if (Solve(middle, null) && nodes[node].Burn < burn.Altitude) less = middle; else more = middle;
            }
            if (!Solve(less, arcs)) throw Cannot(way.Why);
            return way;
        }

        // A pass by a moon of the planet the ship is leaving or reaching.
        private bool PassesMoonBeside(List<ForgeTransfer.Node> nodes, int k)
        {
            if (nodes[k].Kind != ForgeTransfer.NodeKind.Pass) return false;
            string planet = sky.Parent(nodes[k].Body);
            return planet != sky.World.Root && (sky.Chain(nodes[k - 1].Body).Contains(planet) || sky.Chain(nodes[k + 1].Body).Contains(planet))
                && sky.CommonParent(nodes[k - 1].Body, nodes[k + 1].Body) != planet;
        }

        /// <summary>The way without those passes is timed first; then each such moon is looked for along the path near its
        /// planet over one of its laps, with the trip's end (or start) moved so that the moon is there.</summary>
        private double[] PastMoons(ForgeConic orbit, int i, int j, double from, List<ForgeTransfer.Node> nodes, bool[] beside, Func<double[], double> cost)
        {
            Stop[] all = stops;
            var plain = new List<Stop>(all);
            int left = j;
            for (int k = nodes.Count - 2; k >= 1; k--)
                if (beside[k]) { plain.RemoveAt(i + k - 1); left--; }
            ForgeTransfer direct;
            try { stops = plain.ToArray(); direct = Search(orbit, i, left, from, null, null); }
            finally { stops = all; }

            var t = new double[nodes.Count];
            for (int k = 0, d = 0; k < t.Length; k++) if (!beside[k]) t[k] = direct.Nodes[d++].UT;
            for (int k = 1; k < t.Length - 1; k++)
            {
                if (!beside[k]) continue;
                bool leaving = sky.Chain(nodes[k - 1].Body).Contains(sky.Parent(nodes[k].Body));
                ForgeConic moon = sky.OrbitOf(nodes[k].Body);
                double best = double.PositiveInfinity, fall = moon.Sma / Math.Sqrt(2.0 * moon.Mu / moon.Sma), first = t[0];
                double fast = leaving ? direct.Nodes[0].VOut.magnitude : 0.0;
                double[] found = null;
                // A light moon bends the path by a few degrees only: where nothing is found it is looked for once more, closer together.
                for (int fine = 1; fine <= FinerMoonPlaces && found == null; fine += FinerMoonPlaces - 1)
                {
                    int places = (leaving ? MoonPlaces : MoonPlaces / 2) * fine, speeds = 2 * fine + 1;
                    for (int s = 0; s < places; s++)
                        for (int f = 0; f < speeds; f++)
                        {
                            double[] u = (double[])t.Clone();
                            double share = f * 2.0 / (speeds - 1);
                            if (leaving)
                            {
                                u[k] = first + moon.Period * s / places;
                                LeaveToMoon(orbit, nodes[k].Body, fast * (0.8 + 0.2 * share), u, from);
                            }
                            else
                            {
                                u[k + 1] += moon.Period * s / places;
                                u[k] = u[k + 1] - fall * (0.35 + 0.3 * share);
                            }
                            double c = cost(u);
                            if (c < best) { best = c; found = u; }
                        }
                }
                if (found == null) throw Cannot("no way past " + nodes[k].Body);
                t = found;
            }
            return t;
        }

        // The burn for the pass of t[1]: where the way up to the moon starts that has its lowest point on the orbit and this speed
        // left at the planet's edge.
        private void LeaveToMoon(ForgeConic orbit, string moonBody, double edgeSpeed, double[] t, double from)
        {
            ForgeConic moon = sky.OrbitOf(moonBody);
            double r = moon.Pos(t[1]).magnitude, edge = sky.Soi(sky.Parent(moonBody));
            ForgeSky.Pass up = ForgeSky.PassOf(orbit.Mu, orbit.Sma, r, Math.Sqrt(edgeSpeed * edgeSpeed + 2.0 * orbit.Mu * (1.0 / r - 1.0 / edge)));
            Vector3d to = ForgeSky.NormalThrough(moon.Pos(t[1]), orbit.W), back = Vector3d.Cross(orbit.W, to);
            double at = TimeAt(orbit, Math.Cos(up.EdgeAnomaly) * to - Math.Sin(up.EdgeAnomaly) * back, t[1] - up.Seconds - 0.5 * orbit.Period);
            t[0] = Math.Max(at, at + orbit.Period * Math.Ceiling((from - at) / orbit.Period));
        }

        // A direct landing at a named place: the body turns it under the way in, so the arrival moves by that turn.
        private void TurnToSite(ForgeTransfer way, ForgeTransfer.Node end, Stop to, double[] t, Func<double[], double> cost)
        {
            double spin = ForgeConic.Deg(sky.SpinRate(end.Body));
            for (int i = 0; i < 12; i++)
            {
                Vector3d g = sky.ToGround(end.Body, end.In.Pos(end.UT), end.UT);
                double off = Math.IEEERemainder(ForgeConic.Deg(Math.Atan2(g.y, g.x)) - to.Lon, 360.0);
                if (Math.Abs(off) < 0.05) return;
                t[t.Length - 1] += off / spin;
                if (double.IsInfinity(cost(t))) throw Cannot(way.Why);
            }
        }

        // ------------------------------------------------------------------ the times, from body centre to body centre

        /// <summary>The best times for the trip for each time to leave, the cheapest first, with every pass taken at the middle of its body. Up to one time the two bodies
        /// need to stand the same way again (or <paramref name="span"/>) is looked through.</summary>
        private List<double[]> Coarse(List<ForgeTransfer.Node> nodes, string common, double from, double span, double flight)
        {
            int n = nodes.Count;
            Func<double, (Vector3d R, Vector3d V)> At(int k)
            {
                string b = sky.Chain(nodes[k].Body).TakeWhile(x => x != common).LastOrDefault();
                ForgeConic c = b == null ? nodes[k].Start.Conic : sky.OrbitOf(b);
                return ut => { c.State(ut, out Vector3d r, out Vector3d v); return (r, v); };
            }
            ForgeConic Of(int k)
            {
                string b = sky.Chain(nodes[k].Body).TakeWhile(x => x != common).LastOrDefault();
                return b == null ? nodes[k].Start.Conic : sky.OrbitOf(b);
            }
            for (int k = 1; k < n; k++)
                if (sky.CommonParent(nodes[k - 1].Body, nodes[k].Body) != common) throw Cannot("a pass under another body needs its times given");

            double mu = sky.Mu(common);
            double[] half = new double[n];
            for (int k = 1; k < n; k++) half[k] = Math.PI * Math.Sqrt(Math.Pow(0.5 * (Of(k - 1).Sma + Of(k).Sma), 3) / mu);
            double p0 = Of(0).Period, p1 = Of(1).Period;
            double together = Math.Min(1.0 / Math.Max(1e-15, Math.Abs(1.0 / p0 - 1.0 / p1)), 20.0 * Math.Max(p0, p1));
            if (double.IsNaN(span)) span = 1.1 * together * (n > 2 ? 3.0 : 1.0);
            int leaves = n > 2 ? 3 * LeaveSteps : LeaveSteps;

            double End(int k, Vector3d v)
            {
                // What the last (or first) body's pull leaves to pay of a speed at its edge.
                string b = sky.Chain(nodes[k].Body).TakeWhile(x => x != common).LastOrDefault();
                if (b == null) return v.magnitude;
                double r = nodes[k].Body == b ? (k == 0 ? nodes[0].Start.Conic.Sma : nodes[k].Rp) : 3.0 * sky.Radius(b);
                if (!ForgeSky.PassOf(sky.Mu(b), r, sky.Soi(b), 0.9 * v.magnitude).Reaches) return double.PositiveInfinity;
                double around = Math.Sqrt(sky.Mu(b) / r), fast = Math.Sqrt(v.sqrMagnitude + 2.0 * sky.Mu(b) * (1.0 / r - 1.0 / sky.Soi(b)));
                return k == n - 1 && nodes[k].Lands ? 0.3 * fast : fast - around;
            }

            var found = new List<(double Cost, double[] Times)>();
            double[] best = null;
            double bestCost = double.PositiveInfinity;
            void Walk(int k, double[] t, Vector3d into, double cost)
            {
                if (cost >= bestCost) return;
                if (k == n - 1) { bestCost = cost; best = (double[])t.Clone(); return; }
                var here = At(k)(t[k]);
                Func<double, (Vector3d R, Vector3d V)> next = At(k + 1);
                for (int s = 0; s < FlightSteps; s++)
                {
                    double tof = !double.IsNaN(flight) ? flight * (0.9 + 0.2 * s / (FlightSteps - 1)) : half[k + 1] * (0.45 + 0.9 * s / (FlightSteps - 1));
                    var there = next(t[k] + tof);
                    Vector3d normal = Vector3d.Cross(here.R, here.V).normalized;
                    if (!UvLambert.Solve(mu, here.R, there.R, tof, true, normal, out Vector3d v1, out Vector3d v2)) continue;
                    Vector3d goes = v1 - here.V;
                    double c = cost;
                    if (k == 0) c += End(0, goes);
                    else
                    {
                        double a = into.magnitude, b = goes.magnitude, edge = sky.Soi(nodes[k].Body), m = sky.Mu(nodes[k].Body);
                        double most = ForgeSky.PassOf(m, nodes[k].Rp, edge, b).OutAngle - ForgeSky.PassOf(m, nodes[k].Rp, edge, a).InAngle;
                        double bend = Math.Acos(Math.Max(-1.0, Math.Min(1.0, Vector3d.Dot(into, goes) / a / b)));
                        c += Math.Abs(a - b) + Math.Max(0.0, bend - 0.9 * most) * 2.0 * b;
                    }
                    if (k + 1 == n - 1) c += End(n - 1, v2 - there.V);
                    t[k + 1] = t[k] + tof;
                    Walk(k + 1, t, v2 - there.V, c);
                }
            }
            for (int s = 0; s < leaves; s++)
            {
                var t = new double[n];
                t[0] = from + span * s / leaves;
                best = null;
                bestCost = double.PositiveInfinity;
                Walk(0, t, Vector3d.zero, 0.0);
                if (best != null) found.Add((bestCost, best));
            }
            if (found.Count == 0) throw Cannot("no window from " + nodes[0].Body + " to " + nodes[n - 1].Body);
            return found.OrderBy(x => x.Cost).Select(x => x.Times).ToList();
        }
    }
}
