using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The way of a forged flight from one body to another: patched two-body orbits, one per sphere of influence, that meet in
    /// place, time and speed at every edge. The arcs under the common body are Lambert solves to where the two bodies really
    /// are; the passes near them are hung on the speed each arc has at the edge. Edge places move the arcs and the arcs move
    /// the edge places, so the two are worked out in turn until neither changes (a few turns, since a sphere is small beside
    /// its arc).
    /// </summary>
    internal sealed class ForgeTransfer
    {
        internal enum NodeKind { Start, Pass, End, Burn }

        /// <summary>Where the ship is when it burns to leave: an orbit, or the top of a climb from a turning ground.</summary>
        internal sealed class StartOrbit
        {
            internal ForgeConic Conic;
            /// <summary>Set for a climb that goes straight on: the orbit is turned with the ground, so a later launch leaves in
            /// another direction. The value is the time <see cref="Conic"/> belongs to.</summary>
            internal double TurnsWithGroundFromUT = double.NaN;
            internal string Body;

            internal bool Turns => !double.IsNaN(TurnsWithGroundFromUT);

            internal void At(ForgeSky sky, double ut, out Vector3d r, out Vector3d v)
            {
                if (!Turns) { Conic.State(ut, out r, out v); return; }
                double turn = sky.RotationDeg(Body, ut) - sky.RotationDeg(Body, TurnsWithGroundFromUT);
                Conic.State(TurnsWithGroundFromUT, out r, out v);
                r = ForgeSky.Turn(r, turn);
                v = ForgeSky.Turn(v, turn);
            }

            internal double LapSeconds(ForgeSky sky) => Turns ? 2.0 * Math.PI / Math.Abs(sky.SpinRate(Body)) : Conic.Period;
        }

        internal sealed class Node
        {
            internal NodeKind Kind;
            internal string Body;
            internal StartOrbit Start;
            /// <summary>Radius of the lowest point: the wanted one at the end, the least one of a pass.</summary>
            internal double Rp;
            /// <summary>The wanted tilt of the orbit at the end; NaN for the plane the ship comes in on.</summary>
            internal double IncDeg = double.NaN;
            internal double EndEcc;
            internal bool Lands;
            /// <summary>Of a start: the arc is the one nearest to an orbit with this speed there, and goes round as often.</summary>
            internal Vector3d? NearSpeed;
            /// <summary>When the ship burns, passes or arrives. Of a start inside its own sphere it is the time wanted, and the
            /// nearest time the orbit points the right way is used.</summary>
            internal double UT;

            /// <summary>Of a burn on the way: where, round the common body.</summary>
            internal Vector3d Place;

            internal Vector3d VIn, VOut;
            internal ForgeConic In, Out;
            internal Vector3d PlaneNormal;
            internal double Burn;
            /// <summary>The orbit does not hold the way out: the ship burns at the cheapest place of it, sideways too.</summary>
            internal bool Sideways;
        }

        /// <summary>One orbit of the solved way, in flying order.</summary>
        internal struct Arc { internal string Body; internal ForgeConic Conic; internal double StartUT, EndUT; internal int FromNode; }

        private sealed class Edge { internal string Body; internal Vector3d Pos; internal double UT, NearRp; internal ForgeConic Conic; }

        private readonly ForgeSky sky;
        internal readonly List<Node> Nodes;
        internal string Why;
        internal double Cost;
        internal int Turns;
        // How far an edge moves towards its new place each turn: less than all of it where the spheres are wide beside the
        // arcs (Jool's inner moons) and whole steps would swing round the answer.
        private double ease;
        /// <summary>A rounding error added to every edge place (a part of it), so a test can see whether a flight hangs on one.</summary>
        internal static double ShakeForTesting;

        internal ForgeTransfer(ForgeSky sky, List<Node> nodes) { this.sky = sky; Nodes = nodes; }

        /// <summary>The bodies from the node's own up to just under the common one.</summary>
        private List<string> Below(string body, string common) => sky.Chain(body).TakeWhile(b => b != common).ToList();

        /// <summary>Solves the way for the nodes' times; false with <see cref="Why"/> when there is none.</summary>
        internal bool Solve(List<Arc> arcs = null, int maxTurns = 90)
        {
            int legs = Nodes.Count - 1;
            var common = new string[legs];
            var outs = new List<Edge>[legs];
            var ins = new List<Edge>[legs];
            var mids = new ForgeConic[legs];
            for (int k = 0; k < legs; k++)
            {
                common[k] = sky.CommonParent(Nodes[k].Body, Nodes[k + 1].Body);
                outs[k] = Below(Nodes[k].Body, common[k]).Select(b => new Edge { Body = b, UT = Nodes[k].UT }).ToList();
                ins[k] = Below(Nodes[k + 1].Body, common[k]).Select(b => new Edge { Body = b, UT = Nodes[k + 1].UT }).ToList();
            }

            double last = double.PositiveInfinity;
            ease = 1.0;
            foreach (Node n in Nodes) n.Sideways = false;
            for (Turns = 1; Turns <= maxTurns; Turns++)
            {
                double moved = 0.0;
                for (int k = 0; k < legs; k++)
                {
                    Node a = Nodes[k], b = Nodes[k + 1];
                    if (!SolveMiddle(common[k], a, b, outs[k], ins[k], ref mids[k])) return false;
                    if (outs[k].Count > 0 && !WalkIn(outs[k], a, mids[k], true, ref moved)) return false;
                    if (ins[k].Count > 0 && !WalkIn(ins[k], b, mids[k], false, ref moved)) return false;
                }
                for (int k = 0; k <= legs; k++)
                    if (!SolveNode(Nodes[k], k > 0 && ins[k - 1].Count > 0 ? ins[k - 1][0] : null,
                            k < legs && outs[k].Count > 0 ? outs[k][0] : null, ref moved)) return false;
                if (moved < 1e-4 || (moved < 0.02 && moved >= last) || (Turns == maxTurns && moved < 0.5)) break;
                if (Turns > 3 && moved > 0.75 * last) ease = Math.Max(0.3, 0.7 * ease);
                last = moved;
            }
            if (Turns > maxTurns) { Why = "the arcs and the edges did not settle, still " + last + " m apart"; return false; }

            Cost = Nodes.Sum(n => n.Burn);
            if (arcs != null)
                for (int k = 0; k < legs; k++)
                {
                    double from = Nodes[k].UT;
                    for (int j = 0; j < outs[k].Count; j++)
                    {
                        arcs.Add(new Arc { Body = outs[k][j].Body, Conic = outs[k][j].Conic, StartUT = from, EndUT = outs[k][j].UT, FromNode = k });
                        from = outs[k][j].UT;
                    }
                    double to = ins[k].Count > 0 ? ins[k][ins[k].Count - 1].UT : Nodes[k + 1].UT;
                    arcs.Add(new Arc { Body = common[k], Conic = mids[k], StartUT = from, EndUT = to, FromNode = k });
                    for (int j = ins[k].Count - 1; j >= 0; j--)
                        arcs.Add(new Arc
                        {
                            Body = ins[k][j].Body, Conic = ins[k][j].Conic, StartUT = ins[k][j].UT,
                            EndUT = j > 0 ? ins[k][j - 1].UT : Nodes[k + 1].UT, FromNode = k,
                        });
                }
            return true;
        }

        private bool SolveMiddle(string common, Node a, Node b, List<Edge> outs, List<Edge> ins, ref ForgeConic mid)
        {
            Vector3d r1, v1 = Vector3d.zero, normal;
            double t1 = a.UT;
            if (outs.Count > 0)
            {
                Edge top = outs[outs.Count - 1];
                t1 = top.UT;
                sky.OrbitOf(top.Body).State(t1, out Vector3d p, out Vector3d v);
                r1 = p + top.Pos;
                normal = Vector3d.Cross(p, v).normalized;
            }
            else if (a.Kind == NodeKind.Burn)
            {
                r1 = a.Place;
                v1 = a.VIn;
                normal = Vector3d.Cross(r1, v1).normalized;
            }
            else
            {
                a.Start.At(sky, t1, out r1, out v1);
                normal = Vector3d.Cross(r1, v1).normalized;
            }

            if (b.Kind == NodeKind.Burn)
            {
                if (!ForgeSky.TryArc(sky.Mu(common), r1, t1, b.Place, b.UT, normal, out mid)) { Why = "no arc round " + common; return false; }
                b.In = mid;
                b.VIn = mid.Vel(b.UT);
            }
            else if (ins.Count == 0)
            {
                // To an orbit round the common body: the ship leaves so that this place is the far end of its way and the
                // wanted radius the other end.
                Vector3d n = double.IsNaN(b.IncDeg) ? ForgeSky.NormalThrough(normal, r1)
                    : ForgeSky.TiltedNormalThrough(r1, b.IncDeg, Vector3d.Dot(ForgeSky.TiltedNormalThrough(r1, b.IncDeg, true), normal)
                        >= Vector3d.Dot(ForgeSky.TiltedNormalThrough(r1, b.IncDeg, false), normal));
                double mu = sky.Mu(common), rm = r1.magnitude, speed = Math.Sqrt(2.0 * mu * b.Rp / (rm * (rm + b.Rp)));
                mid = ForgeConic.FromState(mu, r1, speed * Vector3d.Cross(n, r1 / rm), t1);
                b.UT = t1 + 0.5 * mid.Period;
                b.PlaneNormal = n;
                b.In = mid;
                b.VIn = mid.Vel(b.UT);
                b.Burn = b.Lands ? 0.0 : Math.Abs(b.VIn.magnitude - Math.Sqrt(mu * (1.0 + b.EndEcc) / b.Rp));
            }
            else
            {
                Edge top = ins[ins.Count - 1];
                Vector3d r2 = sky.OrbitOf(top.Body).Pos(top.UT) + top.Pos;
                if (!(top.UT > t1)) { Why = "it would arrive before it leaves"; return false; }
                if (!(a.NearSpeed.HasValue ? ForgeSky.TryAim(sky.Mu(common), r1, a.NearSpeed.Value, t1, r2, top.UT, 40, true, out mid)
                    : ForgeSky.TryArc(sky.Mu(common), r1, t1, r2, top.UT, normal, out mid))) { Why = "no arc round " + common; return false; }
            }
            if (outs.Count == 0) a.Burn = (mid.Vel(t1) - v1).magnitude;
            return true;
        }

        // From the common body down to the node: every sphere between is crossed on a pass through the place where the next one is.
        private bool WalkIn(List<Edge> edges, Node node, ForgeConic mid, bool outward, ref double moved)
        {
            Edge top = edges[edges.Count - 1];
            Vector3d w = mid.Vel(top.UT) - sky.OrbitOf(top.Body).Vel(top.UT);
            for (int j = edges.Count - 1; j > 0; j--)
            {
                Edge e = edges[j], inner = edges[j - 1];
                sky.OrbitOf(inner.Body).State(inner.UT, out Vector3d p, out Vector3d v);
                if (!sky.TryPassThrough(e.Body, w, p + inner.Pos, inner.UT, outward, v, e.NearRp, out ForgeConic c))
                { Why = "no way through " + e.Body + " to " + inner.Body; return false; }
                e.NearRp = c.PeR;
                MoveEdge(e, c, outward, ref moved);
                w = c.Vel(inner.UT) - v;
            }
            if (outward) node.VOut = w; else node.VIn = w;
            return true;
        }

        private void MoveEdge(Edge e, ForgeConic c, bool outward, ref double moved)
        {
            double seconds = c.SecondsToRadius(sky.Soi(e.Body)), ut = c.PeriapsisUT + (outward ? seconds : -seconds);
            Vector3d pos = c.Pos(ut) * (1.0 + ShakeForTesting);
            moved = Math.Max(moved, Math.Max((pos - e.Pos).magnitude, Math.Abs(ut - e.UT) * c.Vel(ut).magnitude));
            e.Pos += ease * (pos - e.Pos);
            e.UT += ease * (ut - e.UT);
            e.Conic = c;
        }

        private bool SolveNode(Node n, Edge inEdge, Edge outEdge, ref double moved)
        {
            double mu = sky.Mu(n.Body), edge = sky.Soi(n.Body);
            // A speed too low to cross the edge says nothing about the way before it has nearly settled.
            if (Turns < 40 && n.Kind != NodeKind.Pass && n.Kind != NodeKind.Burn)
            {
                double rp = n.Kind == NodeKind.End ? n.Rp : n.Start.Conic.Pos(n.UT).magnitude, slowest = 1.01 * Math.Sqrt(2.0 * mu * rp / (edge * (edge + rp)));
                if (inEdge != null && n.VIn.magnitude < slowest) n.VIn *= slowest / n.VIn.magnitude;
                if (outEdge != null && n.VOut.magnitude < slowest) n.VOut *= slowest / n.VOut.magnitude;
            }
            switch (n.Kind)
            {
                case NodeKind.Burn: return true;
                case NodeKind.Start:
                    if (outEdge == null) return true;
                    // The place of the burn decides the lowest radius and the plane, and both decide the place.
                    const int LastTry = 39;
                    double speed = n.VOut.magnitude, prior = double.NaN;
                    for (int i = 0; i <= LastTry && !n.Sideways; i++)
                    {
                        double now = n.UT;
                        n.Start.At(sky, n.UT, out Vector3d r, out Vector3d v);
                        Vector3d normal = Vector3d.Cross(r, v).normalized;
                        ForgeSky.Pass pass = ForgeSky.PassOf(mu, r.magnitude, edge, speed);
                        if (!pass.Reaches) { Why = "too slow to leave " + n.Body; return false; }
                        if (!ForgeSky.TryPeriapsisInPlane(normal, n.VOut, pass.OutAngle, out Vector3d p, out Vector3d q))
                        { n.Sideways = true; LeaveSideways(n, 24); break; }
                        double ahead = Math.Atan2(Vector3d.Dot(p, Vector3d.Cross(normal, r.normalized)), Vector3d.Dot(p, r.normalized));
                        double rate = n.Start.Turns ? sky.SpinRate(n.Body) : v.magnitude * Math.Abs(Vector3d.Dot(v.normalized, Vector3d.Cross(normal, r.normalized))) / r.magnitude;
                        n.UT += ahead / rate;
                        if (Math.Abs(ahead) > 1e-13 && i < LastTry)
                        {
                            // A date years ahead has no digits for 1e-13: the time stands still or steps between two neighbours, and
                            // the last try finds the same one without the tries between.
                            if (n.UT == now || n.UT == prior && (LastTry - i) % 2 == 1) i = LastTry - 1;
                            prior = now;
                            continue;
                        }
                        n.Out = pass.Conic(p, q, n.UT);
                        n.Burn = (pass.PeriapsisSpeed * q - v).magnitude;
                        break;
                    }
                    if (n.Sideways && !LeaveFrom(n, n.UT, out n.Out, out n.Burn)) { Why = "no way out of " + n.Body; return false; }
                    MoveEdge(outEdge, n.Out, true, ref moved);
                    return true;

                case NodeKind.End:
                    if (inEdge == null) return true;
                    ForgeSky.Pass arrive = ForgeSky.PassOf(mu, n.Rp, edge, n.VIn.magnitude);
                    if (!arrive.Reaches) { Why = "too slow to reach " + n.Body; return false; }
                    Vector3d wanted = EndPlane(n);
                    if (!ForgeSky.TryPeriapsisInPlane(wanted, n.VIn, arrive.InAngle, out Vector3d pe, out Vector3d along))
                    { Why = "the way in to " + n.Body + " stands too far from the plane of the orbit"; return false; }
                    n.PlaneNormal = wanted;
                    n.In = arrive.Conic(pe, along, n.UT);
                    n.Burn = n.Lands ? 0.0 : (arrive.PeriapsisSpeed * along
                        - Math.Sqrt(mu * (1.0 + n.EndEcc) / n.Rp) * Vector3d.Cross(wanted, pe)).magnitude;
                    MoveEdge(inEdge, n.In, false, ref moved);
                    return true;

                default:
                    return SolvePass(n, inEdge, outEdge, mu, edge, ref moved);
            }
        }

        private bool LeaveFrom(Node n, double ut, out ForgeConic way, out double burn)
        {
            n.Start.At(sky, ut, out Vector3d r, out Vector3d v);
            burn = double.PositiveInfinity;
            if (!sky.TryPassThrough(n.Body, n.VOut, r, ut, true, v, 0.0, out way)) return false;
            burn = (way.Vel(ut) - v).magnitude;
            return true;
        }

        // The cheapest place of one lap round the wanted time; it is kept while the way settles.
        private void LeaveSideways(Node n, int places)
        {
            double lap = n.Start.LapSeconds(sky), from = n.UT - 0.5 * lap, best = double.PositiveInfinity;
            for (int k = 0; k < places; k++)
                if (LeaveFrom(n, from + lap * k / places, out _, out double burn) && burn < best) { best = burn; n.UT = from + lap * k / places; }
        }

        private static Vector3d EndPlane(Node n)
        {
            var up = new Vector3d(0.0, 0.0, 1.0);
            if (double.IsNaN(n.IncDeg)) return ForgeSky.NormalThrough(up, n.VIn);
            Vector3d v = n.VIn.normalized;
            double lat = ForgeConic.Deg(Math.Asin(v.z));
            if (n.IncDeg >= Math.Abs(lat)) return ForgeSky.TiltedNormalThrough(v, n.IncDeg, true);
            // Too level to hold the way in: the plane leans towards it as far as its tilt goes.
            Vector3d flat = new Vector3d(v.x, v.y, 0.0).normalized;
            return ForgeSky.Cos(n.IncDeg) * up - ForgeSky.Sin(n.IncDeg) * Math.Sign(v.z) * flat;
        }

        // A slingshot: one lowest point that both the way in and the way out have, in the plane of the two.
        private bool SolvePass(Node n, Edge inEdge, Edge outEdge, double mu, double edge, ref double moved)
        {
            double vIn = n.VIn.magnitude, vOut = n.VOut.magnitude;
            Vector3d a = n.VIn / vIn, b = n.VOut / vOut, w = Vector3d.Cross(a, b);
            double bend = Math.Atan2(w.magnitude, Vector3d.Dot(a, b));
            w = w.magnitude > 1e-9 ? w.normalized : ForgeSky.NormalThrough(new Vector3d(0, 0, 1), a);
            double Bend(double rp) => ForgeSky.PassOf(mu, rp, edge, vOut).OutAngle - ForgeSky.PassOf(mu, rp, edge, vIn).InAngle;
            double lo = n.Rp, hi = 0.95 * edge;
            if (!ForgeSky.PassOf(mu, lo, edge, vIn).Reaches || !ForgeSky.PassOf(mu, lo, edge, vOut).Reaches)
            { Why = "too slow to pass " + n.Body; return false; }
            if (Bend(lo) < bend) { Why = $"{n.Body} cannot bend the way by {ForgeConic.Deg(bend):F1} degrees, only {ForgeConic.Deg(Bend(lo)):F1}"; return false; }
            if (Bend(hi) > bend) { Why = $"the pass by {n.Body} would be outside its sphere"; return false; }
            for (int i = 0; i < 100 && hi - lo > 1e-14 * hi; i++)
            {
                double mid = Math.Sqrt(lo * hi);
                if (Bend(mid) > bend) lo = mid; else hi = mid;
            }
            double r = Math.Sqrt(lo * hi);
            ForgeSky.Pass pi = ForgeSky.PassOf(mu, r, edge, vIn), po = ForgeSky.PassOf(mu, r, edge, vOut);
            Vector3d p = Math.Cos(pi.InAngle) * a - Math.Sin(pi.InAngle) * Vector3d.Cross(w, a), q = Vector3d.Cross(w, p);
            n.PlaneNormal = w;
            n.In = pi.Conic(p, q, n.UT);
            n.Out = po.Conic(p, q, n.UT);
            n.Burn = Math.Abs(po.PeriapsisSpeed - pi.PeriapsisSpeed);
            MoveEdge(inEdge, n.In, false, ref moved);
            MoveEdge(outEdge, n.Out, true, ref moved);
            return true;
        }
    }
}
