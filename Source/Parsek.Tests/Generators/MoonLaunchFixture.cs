using System;
using System.Collections.Generic;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// Synthetic flights that leave a moon of Kerbin for another planet (track S step S5, weakness
    /// W3a, <c>docs/dev/plans/plan-reaim-moon-launch.md</c>). No committed recording has the shape,
    /// so the chain is computed: stock KSP 1.12.5 bodies (<see cref="SplitRuleV4.BodyOf"/>, the one
    /// element table that carries the moons' mean anomalies), a Lambert transfer, and patched
    /// conics whose state vectors agree at every SOI edge
    /// (<c>ReaimMoonLaunchTests.Fixture_IsContinuousAtEverySoiEdge</c> pins that).
    ///
    /// <para>Frame: every state is in the STORED element frame (pole on +Z, LAN from the common
    /// reference direction), the frame of <c>TwoBodyOrbit.TryCreateFromSegmentStoredFrame</c>.</para>
    /// </summary>
    internal static class MoonLaunchFixture
    {
        internal const double PadDwellSeconds = 60.0;
        internal const double AscentSeconds = 300.0;
        internal const double BurnHalfSeconds = 20.0;
        /// <summary>Below this a flight over a body with no air that is not in orbit is recorded as Approach
        /// (Dres: 15% of its radius).</summary>
        internal const double ApproachAltitude = 20000.0;
        internal const double KerbinParkRadius = 700000.0;
        internal const double SunMu = 1.1723328e18;

        internal enum Start { Surface, MoonOrbit }

        internal enum Arrival { Orbit, Aerocapture, DirectEntry }

        internal sealed class Options
        {
            internal string Moon = "Minmus";
            internal string Target = "Duna";
            internal Start StartFrom = Start.Surface;
            /// <summary>Null: leave Kerbin straight from the moon. Set: brake into a low Kerbin
            /// orbit first and wait there for this many revolutions. Zero: fall to a low periapsis and
            /// burn for the planet there, never circling Kerbin (the cheapest way out).</summary>
            internal double? KerbinParkRevs;
            internal double MoonParkRevs = 3.4;
            internal Arrival ArriveBy = Arrival.Orbit;
            internal double SearchFromUT = 5.0e6;
            /// <summary>Aerocapture: how often the ship flies through the air before it stays out of it. 0 with
            /// <see cref="ParkFirstRevs"/>: it lands from its parking orbit (<see cref="LandInTheEnd"/>), or raises
            /// that orbit's periapsis at an apoapsis and stays in orbit.</summary>
            internal int AirPasses = 1;
            /// <summary>Aerocapture: above zero, the ship brakes into orbit with its engine first (periapsis
            /// 80 km at Duna, 10 km at a body with no air), goes round this many times, and lowers its periapsis into the air at an
            /// apoapsis for the first pass.</summary>
            internal double ParkFirstRevs;
            /// <summary>Aerocapture: above zero, the periapsis is raised out of the air at the first apoapsis
            /// after the last pass, and the ship goes round this many times on that orbit.</summary>
            internal double RaisedParkRevs;
            /// <summary>Aerocapture with a raised orbit (or no air pass): come down in the end and land.</summary>
            internal bool LandInTheEnd;
            /// <summary>A capture burn low over a body with no air: the engine still runs when the ship is in
            /// orbit, so the second half of the burn is not Approach.</summary>
            internal bool BurnsOnInOrbit;
            /// <summary>With <see cref="LandInTheEnd"/>: from the top of the descent on the ship brakes to a slow drop
            /// over one place and stands there, instead of falling to the ground on its orbit.</summary>
            internal bool BrakesOverTheSite;
            /// <summary>The trip's flight time as a fraction of the Hohmann time; NaN: the cheapest.</summary>
            internal double FlightTimeOfHohmann = double.NaN;
            /// <summary>Stock's rotation angle of the target at UT 0, which puts the air samples over the
            /// ground they were flown over.</summary>
            internal double TargetGroundAtZeroDeg = 90.0;
        }

        internal sealed class Chain
        {
            internal Options Opt;
            internal List<OrbitSegment> Segments = new List<OrbitSegment>();
            internal double LaunchUT, MoonParkStartUT, MoonBurnUT, MoonExitUT, KerbinParkStartUT, KerbinExitUT,
                ArrivalUT, EndUT;
            internal double MoonParkPeriod, KerbinParkPeriod;
            /// <summary>Set: the recording also holds a minute on the moon's ground from here.</summary>
            internal double GroundPartAtUT = double.NaN;
            /// <summary>Aerocapture: every conic flown at the target, end to end, the air passes included.</summary>
            internal List<Arc> TargetArcs;
            /// <summary>The start and end of each stretch in the target's air.</summary>
            internal List<double> AirStartUTs = new List<double>(), AirEndUTs = new List<double>();
            /// <summary>Set: from here on the ship is on no orbit but brakes to its landing place
            /// (<see cref="Options.BrakesOverTheSite"/>).</summary>
            internal double BrakesFromUT = double.NaN;
            /// <summary>The body the recording starts at; the launch moon unless a test cut the start off.</summary>
            internal string StartBody;
            /// <summary>Kerbin-relative hyperbolic excess velocity of the recorded departure (m/s).</summary>
            internal Vector3d DepartureVinf;
        }

        internal struct Arc
        {
            internal BallisticExtrapolator.TwoBodyOrbit Orbit;
            internal double FromUT;
        }

        // ------------------------------------------------------------------ bodies

        internal static double MuOf(string body) => SplitRuleV4.BodyOf(body).GravParameter;

        internal static BallisticExtrapolator.TwoBodyOrbit OrbitOf(string body)
        {
            SplitRuleV4.Body b = SplitRuleV4.BodyOf(body);
            var seg = new OrbitSegment
            {
                bodyName = b.Parent, inclination = b.Inc, eccentricity = b.Ecc, semiMajorAxis = b.Sma,
                longitudeOfAscendingNode = b.Lan, argumentOfPeriapsis = b.ArgPe,
                meanAnomalyAtEpoch = b.MeanAnomalyAtEpoch, epoch = 0.0,
            };
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, MuOf(b.Parent), out var o))
                throw new InvalidOperationException(body);
            return o;
        }

        internal static double Period(string body) => OrbitOf(body).Period;

        internal static void State(string body, double ut, out Vector3d r, out Vector3d v)
            => OrbitOf(body).GetStateAtUT(ut, out r, out v);

        internal static double Synodic(string a, string b)
            => Math.Abs(1.0 / (1.0 / Period(a) - 1.0 / Period(b)));

        internal static double HohmannTof(string launch, string target)
        {
            double a = 0.5 * (SplitRuleV4.BodyOf(launch).Sma + SplitRuleV4.BodyOf(target).Sma);
            return Math.PI * Math.Sqrt(a * a * a / SunMu);
        }

        /// <summary>The product's Lambert solve in this file's frame (prograde, the launch planet's
        /// plane as the handedness axis).</summary>
        internal static bool Lambert(Vector3d r1, Vector3d vLaunch, Vector3d r2, double tof, out Vector3d v1, out Vector3d v2)
            => UvLambert.Solve(SunMu, r1, r2, tof, true, Vector3d.Cross(r1, vLaunch), out v1, out v2);

        /// <summary>Centre-to-centre transfer, as re-aim solves it: the excess speeds at both ends.</summary>
        internal static bool Transfer(string launch, string target, double dep, double tof,
            out Vector3d vinfDep, out Vector3d vinfArr)
        {
            State(launch, dep, out Vector3d r1, out Vector3d vL);
            State(target, dep + tof, out Vector3d r2, out Vector3d vT);
            vinfDep = vinfArr = Vector3d.zero;
            if (!Lambert(r1, vL, r2, tof, out Vector3d v1, out Vector3d v2)) return false;
            vinfDep = v1 - vL;
            vinfArr = v2 - vT;
            return true;
        }

        // ------------------------------------------------------------------ conics

        internal static Vector3d Unit(Vector3d v) => v / Math.Sqrt(Vector3d.Dot(v, v));

        internal static double Len(Vector3d v) => Math.Sqrt(Vector3d.Dot(v, v));

        /// <summary>The velocity at <paramref name="r"/> of the conic whose outgoing excess velocity
        /// is <paramref name="vinf"/> (closed form, Battin).</summary>
        private static Vector3d VelocityForOutgoingAsymptote(Vector3d r, Vector3d vinf, double mu)
        {
            double w = Len(vinf);
            Vector3d s = vinf / w, u = Unit(r);
            double d = Math.Sqrt(1.0 + 4.0 * mu / (Len(r) * w * w * (1.0 + Vector3d.Dot(s, u))));
            return 0.5 * w * ((d + 1.0) * s + (d - 1.0) * u);
        }

        /// <summary>Periapsis state of the escape with excess <paramref name="vinf"/> and periapsis
        /// radius <paramref name="rp"/>, prograde about the pole as far as the asymptote allows.</summary>
        private static void EscapePeriapsis(Vector3d vinf, double rp, double mu, out Vector3d r, out Vector3d v)
        {
            double w2 = Vector3d.Dot(vinf, vinf);
            Vector3d s = Unit(vinf);
            var pole = new Vector3d(0, 0, 1);
            Vector3d n = Unit(pole - Vector3d.Dot(pole, s) * s);
            double e = 1.0 + rp * w2 / mu;
            double nuInf = Math.Acos(-1.0 / e);
            Vector3d t = Vector3d.Cross(n, s);
            // s = cos(nuInf) p + sin(nuInf) q, q = n x p.
            Vector3d p = Math.Cos(nuInf) * s - Math.Sin(nuInf) * t;
            Vector3d q = Vector3d.Cross(n, p);
            r = rp * p;
            v = Math.Sqrt(w2 + 2.0 * mu / rp) * q;
        }

        /// <summary>The time after periapsis at which <paramref name="o"/> is at <paramref name="radius"/>
        /// on its way out (<paramref name="periUT"/> = its periapsis passage).</summary>
        private static double OutboundUT(BallisticExtrapolator.TwoBodyOrbit o, double periUT, double radius)
        {
            double lo = periUT, hi = periUT + 100.0;
            while (Len(o.GetPositionAtUT(hi)) < radius) hi = periUT + 2.0 * (hi - periUT);
            for (int i = 0; i < 80; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (Len(o.GetPositionAtUT(mid)) < radius) lo = mid; else hi = mid;
            }
            return 0.5 * (lo + hi);
        }

        /// <summary>The escape with periapsis radius <paramref name="rp"/> (at time 0) whose velocity
        /// where it leaves the SOI is <paramref name="edgeVel"/>; <paramref name="span"/> = periapsis to
        /// SOI edge. The asymptote is corrected by the bend that is left between edge and infinity.</summary>
        private static BallisticExtrapolator.TwoBodyOrbit EscapeWithEdgeVelocity(
            Vector3d edgeVel, double rp, double soi, double mu, out double span)
        {
            double w = Math.Sqrt(Math.Max(Vector3d.Dot(edgeVel, edgeVel) - 2.0 * mu / soi, 25.0));
            Vector3d s = Unit(edgeVel);
            var o = default(BallisticExtrapolator.TwoBodyOrbit);
            span = 0.0;
            for (int i = 0; i < 30; i++)
            {
                EscapePeriapsis(s * w, rp, mu, out Vector3d r, out Vector3d v);
                o = Conic(r, v, mu, 0.0);
                span = OutboundUT(o, 0.0, soi);
                s = Unit(s + Unit(edgeVel) - Unit(StateVel(o, span)));
            }
            return o;
        }

        /// <summary>The conic through <paramref name="start"/> at <paramref name="ut"/> that leaves the
        /// SOI with velocity <paramref name="edgeVel"/>.</summary>
        private static BallisticExtrapolator.TwoBodyOrbit EscapeFrom(
            Vector3d start, double ut, Vector3d edgeVel, double soi, double mu, out double exitUT)
        {
            double w = Math.Sqrt(Vector3d.Dot(edgeVel, edgeVel) - 2.0 * mu / soi);
            Vector3d s = Unit(edgeVel);
            var o = default(BallisticExtrapolator.TwoBodyOrbit);
            exitUT = ut;
            for (int i = 0; i < 30; i++)
            {
                o = Conic(start, VelocityForOutgoingAsymptote(start, s * w, mu), mu, ut);
                exitUT = OutboundUT(o, ut, soi);
                s = Unit(s + Unit(edgeVel) - Unit(StateVel(o, exitUT)));
            }
            return o;
        }

        private static BallisticExtrapolator.TwoBodyOrbit Conic(Vector3d r, Vector3d v, double mu, double epoch)
        {
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreate(r, v, mu, epoch, out var o))
                throw new InvalidOperationException("degenerate conic");
            return o;
        }

        private static OrbitSegment Seg(BallisticExtrapolator.TwoBodyOrbit o, string body, double start, double end)
            => BallisticExtrapolator.CreateSegmentStoredFrame(o, body, start, end);

        private static BallisticExtrapolator.TwoBodyOrbit CircularThrough(Vector3d r, Vector3d v, double mu, double ut)
        {
            // A degenerate zero eccentricity has no periapsis direction; 1e-4 off circular keeps it.
            Vector3d t = Unit(v - Vector3d.Dot(v, Unit(r)) * Unit(r));
            return Conic(r, t * Math.Sqrt(mu / Len(r)) * (1.0 + 5e-5), mu, ut);
        }

        // ------------------------------------------------------------------ the chain

        /// <summary>The departure instant and flight time: the cheapest centre-to-centre transfer within
        /// a synodic period, then (leaving straight from the moon) the instant within half a moon orbit
        /// of it at which the escape costs least from the moon, whose own motion then helps.</summary>
        private static double PickDeparture(Options opt, out double tof)
        {
            double best = double.NaN, bestCost = double.MaxValue, hohmann = HohmannTof("Kerbin", opt.Target);
            double syn = Synodic("Kerbin", opt.Target);
            tof = hohmann;
            bool fixedTime = !double.IsNaN(opt.FlightTimeOfHohmann);
            for (double f = fixedTime ? opt.FlightTimeOfHohmann : 0.70; f <= 1.31; f += fixedTime ? 1.0 : 0.05)
                for (double t = opt.SearchFromUT; t < opt.SearchFromUT + syn; t += syn / 360.0)
                {
                    if (!Transfer("Kerbin", opt.Target, t, f * hohmann, out Vector3d a, out Vector3d b)) continue;
                    double cost = Len(a) + Len(b);
                    if (cost < bestCost) { bestCost = cost; best = t; tof = f * hohmann; }
                }
            if (opt.KerbinParkRevs == 0.0) return PickPeriapsisDeparture(opt, best, tof);
            if (opt.KerbinParkRevs.HasValue) return best;
            double p = Period(opt.Moon), pick = best, bestSpeed = double.MaxValue;
            double climb = SplitRuleV4.BodyOf("Kerbin").SoiRadius - SplitRuleV4.BodyOf(opt.Moon).Sma;
            for (double t = best - p / 2; t < best + p / 2; t += p / 360.0)
            {
                if (!Transfer("Kerbin", opt.Target, t, tof, out Vector3d vinf, out _)) continue;
                State(opt.Moon, t - climb / (1.05 * Len(vinf)), out Vector3d rm, out Vector3d vm);
                if (Vector3d.Dot(Unit(rm), Unit(vinf)) < -0.7) continue;   // through Kerbin
                double speed = Len(VelocityForOutgoingAsymptote(rm, vinf, MuOf("Kerbin")) - vm);
                if (speed < bestSpeed) { bestSpeed = speed; pick = t; }
            }
            return pick;
        }

        /// <summary>The departure nearest the window at which the moon stood opposite the escape's
        /// periapsis one fall earlier.</summary>
        private static double PickPeriapsisDeparture(Options opt, double best, double tof)
        {
            double muK = MuOf("Kerbin"), p = Period(opt.Moon), pick = best, bestAngle = double.MaxValue;
            double a = 0.5 * (SplitRuleV4.BodyOf(opt.Moon).Sma + KerbinParkRadius), fall = Math.PI * Math.Sqrt(a * a * a / muK);
            for (double t = best - p / 2; t < best + p / 2; t += p / 7200.0)
            {
                if (!Transfer("Kerbin", opt.Target, t, tof, out Vector3d vinf, out _)) continue;
                EscapePeriapsis(vinf, KerbinParkRadius, muK, out Vector3d peri, out _);
                double w2 = Vector3d.Dot(vinf, vinf);
                double climb = SplitRuleV4.BodyOf("Kerbin").SoiRadius / Math.Sqrt(w2 + 2.0 * muK / SplitRuleV4.BodyOf("Kerbin").SoiRadius);
                State(opt.Moon, t - climb - fall, out Vector3d rm, out _);
                double angle = Math.Acos(Math.Max(-1.0, Math.Min(1.0, Vector3d.Dot(Unit(rm), -1.0 * Unit(peri)))));
                if (angle < bestAngle) { bestAngle = angle; pick = t; }
            }
            return pick;
        }

        internal static Chain BuildChain(Options opt)
        {
            var c = new Chain { Opt = opt, StartBody = opt.Moon };
            string moon = opt.Moon, target = opt.Target;
            SplitRuleV4.Body mb = SplitRuleV4.BodyOf(moon), kb = SplitRuleV4.BodyOf("Kerbin"), tb = SplitRuleV4.BodyOf(target);
            double muK = kb.GravParameter, muM = mb.GravParameter, muT = tb.GravParameter;
            double dep = PickDeparture(opt, out double tof), arr = dep + tof;
            State("Kerbin", dep, out Vector3d rK, out Vector3d vK);
            State(target, arr, out Vector3d rT, out Vector3d vT);

            // Fixed-point passes: the transfer runs from the Kerbin SOI exit point to the target SOI
            // entry point, and both points follow from the transfer's own edge velocities.
            Vector3d exitPos = Vector3d.zero, entryPos = Vector3d.zero, v1 = Vector3d.zero, moonExitRel = Vector3d.zero;
            double kPeriUT = double.NaN, arrPeriUT = double.NaN, moonSpan = 0.0, mx = dep - 40000.0;
            var escape = default(BallisticExtrapolator.TwoBodyOrbit);
            var arrival = default(BallisticExtrapolator.TwoBodyOrbit);
            var moonEscape = default(BallisticExtrapolator.TwoBodyOrbit);
            double moonParkR = mb.Radius + 15000.0;
            double targetPe = opt.ArriveBy == Arrival.Orbit ? tb.Radius + tb.AtmosphereDepth + 50000.0
                : opt.ArriveBy != Arrival.Aerocapture ? tb.Radius - 20000.0
                : opt.ParkFirstRevs > 0.0 ? tb.Radius + tb.AtmosphereDepth + (tb.AtmosphereDepth > 0.0 ? 30000.0 : 10000.0)
                : AirPassRadius(tb);
            for (int pass = 0; pass < 12; pass++)
            {
                if (!Lambert(rK + exitPos, vK, rT + entryPos, tof, out v1, out Vector3d v2))
                    throw new InvalidOperationException("lambert");
                Vector3d edge = v1 - vK;
                c.DepartureVinf = edge;
                if (opt.KerbinParkRevs.HasValue)
                {
                    EscapeWithEdgeVelocity(edge, KerbinParkRadius, kb.SoiRadius, muK, out double span)
                        .GetStateAtUT(0.0, out Vector3d r, out Vector3d v);
                    kPeriUT = dep - span;
                    escape = Conic(r, v, muK, kPeriUT);
                }
                else
                {
                    for (int k = 0; k < 25; k++)
                    {
                        State(moon, mx, out Vector3d rm, out Vector3d vm);
                        escape = EscapeFrom(rm + moonExitRel, mx, edge, kb.SoiRadius, muK, out double outUT);
                        moonEscape = EscapeWithEdgeVelocity(
                            StateVel(escape, mx) - vm, moonParkR, mb.SoiRadius, muM, out moonSpan);
                        moonExitRel = moonEscape.GetPositionAtUT(moonSpan);
                        c.MoonExitUT = mx;
                        mx += dep - outUT;
                    }
                }
                exitPos = escape.GetPositionAtUT(dep);
                // The arrival hyperbola is an escape run backwards.
                EscapeWithEdgeVelocity(vT - v2, targetPe, tb.SoiRadius, muT, out double inSpan)
                    .GetStateAtUT(0.0, out Vector3d tr, out Vector3d tv);
                arrPeriUT = arr + inSpan;
                arrival = Conic(tr, -1.0 * tv, muT, arrPeriUT);
                entryPos = arrival.GetPositionAtUT(arr);
            }

            c.KerbinExitUT = dep;
            c.ArrivalUT = arr;
            double transferStart;
            BallisticExtrapolator.TwoBodyOrbit? descent = null;
            if (opt.KerbinParkRevs.HasValue)
            {
                c.KerbinParkPeriod = 2.0 * Math.PI * Math.Sqrt(Math.Pow(KerbinParkRadius, 3) / muK);
                double parkStart = kPeriUT - opt.KerbinParkRevs.Value * c.KerbinParkPeriod;
                escape.GetStateAtUT(kPeriUT, out Vector3d kPeriR, out Vector3d kPeriV);
                var park = CircularThrough(kPeriR, kPeriV, muK, kPeriUT);
                // Down from the moon: the ellipse whose periapsis is the park's first instant. The
                // moon meets its high end once per moon orbit, so the park start slides to it.
                State(moon, parkStart, out Vector3d rm0, out _);
                double ra = Len(rm0), a = 0.5 * (ra + KerbinParkRadius);
                double half = Math.PI * Math.Sqrt(a * a * a / muK);
                double bestAngle = double.MaxValue, revs = opt.KerbinParkRevs.Value;
                double turns = revs == 0.0 ? 0.0 : Period(moon) / c.KerbinParkPeriod;
                for (int k = 0; revs > 0.0 && k < (int)Math.Ceiling(turns) + 1; k++)
                    for (int f = 0; f < 40; f++)
                    {
                        double r = opt.KerbinParkRevs.Value + k + f / 40.0;
                        double ps = kPeriUT - r * c.KerbinParkPeriod;
                        State(moon, ps - half, out Vector3d rmA, out _);
                        double ang = Math.Acos(Math.Max(-1, Math.Min(1, Vector3d.Dot(Unit(rmA), -1.0 * Unit(park.GetPositionAtUT(ps))))));
                        if (ang < bestAngle) { bestAngle = ang; revs = r; }
                    }
                parkStart = kPeriUT - revs * c.KerbinParkPeriod;
                c.KerbinParkStartUT = parkStart;
                double mxe = parkStart - half;
                Vector3d rel0 = Vector3d.zero;
                for (int k = 0; k < 12; k++)
                {
                    State(moon, mxe, out Vector3d rm, out Vector3d vm);
                    Vector3d high = rm + rel0;
                    // Tangential speed at the high end that puts the low end at the park radius.
                    double rh = Len(high), am = 0.5 * (rh + KerbinParkRadius);
                    Vector3d tang = Unit(vm - Vector3d.Dot(vm, Unit(high)) * Unit(high));
                    Vector3d vh = tang * Math.Sqrt(muK * (2.0 / rh - 1.0 / am));
                    descent = Conic(high, vh, muK, mxe);
                    Vector3d rel = vh - vm;
                    c.MoonExitUT = mxe;
                    moonEscape = EscapeWithEdgeVelocity(rel, moonParkR, mb.SoiRadius, muM, out moonSpan);
                    rel0 = moonEscape.GetPositionAtUT(moonSpan);
                    mxe = parkStart - Math.PI * Math.Sqrt(am * am * am / muK);
                }
                transferStart = kPeriUT;
                AddMoonSide(c, moon, moonEscape, moonSpan, muM, moonParkR);
                c.Segments.Add(Seg(descent.Value, "Kerbin", c.MoonExitUT, parkStart));
                if (revs > 0.0) c.Segments.Add(Seg(park, "Kerbin", parkStart, kPeriUT));
            }
            else
            {
                transferStart = c.MoonExitUT;
                AddMoonSide(c, moon, moonEscape, moonSpan, muM, moonParkR);
            }
            c.Segments.Add(Seg(escape, "Kerbin", transferStart, dep));
            c.Segments.Add(Seg(Conic(rK + exitPos, v1, SunMu, dep), "Sun", dep, arr));

            if (opt.ArriveBy == Arrival.Orbit)
            {
                c.Segments.Add(Seg(arrival, target, arr, arrPeriUT));
                arrival.GetStateAtUT(arrPeriUT, out Vector3d cr, out Vector3d cv);
                double tp = 2.0 * Math.PI * Math.Sqrt(Math.Pow(targetPe, 3) / muT);
                c.EndUT = arrPeriUT + 0.6 * tp;
                c.Segments.Add(Seg(CircularThrough(cr, cv, muT, arrPeriUT), target, arrPeriUT, c.EndUT));
            }
            else
            {
                // On rails to the top of the air, then flown.
                double topR = tb.Radius + (tb.AtmosphereDepth > 0.0 ? tb.AtmosphereDepth : ApproachAltitude);
                if (opt.ArriveBy == Arrival.Aerocapture)
                    c.TargetArcs = new List<Arc> { new Arc { Orbit = arrival, FromUT = arr } };
                if (opt.ArriveBy == Arrival.Aerocapture && opt.ParkFirstRevs > 0.0)
                {
                    AddParkBeforeThePass(c, arrival, arrPeriUT, targetPe, topR, muT, tb);
                    return c;
                }
                var mirror = Conic(arrival.GetPositionAtUT(arrPeriUT), -1.0 * StateVel(arrival, arrPeriUT), muT, 0.0);
                double topSpan = OutboundUT(mirror, 0.0, topR);
                c.Segments.Add(Seg(arrival, target, arr, arrPeriUT - topSpan));
                c.EndUT = arrPeriUT + 600.0;
                if (opt.ArriveBy == Arrival.Aerocapture)
                    AddAerocapture(c, arrival, arrPeriUT, arrPeriUT - topSpan, targetPe, topR, muT);
            }
            return c;
        }

        private static double AirPassRadius(SplitRuleV4.Body target) => target.Radius + 0.25 * target.AtmosphereDepth;

        // A capture burn over the air into an ellipse (apoapsis 1.5 Mm), the parking orbit, and a burn at an
        // apoapsis that drops the periapsis into the air.
        private static void AddParkBeforeThePass(Chain c, BallisticExtrapolator.TwoBodyOrbit arrival, double periUT,
            double rp, double topR, double mu, SplitRuleV4.Body body)
        {
            string target = c.Opt.Target;
            c.Segments.Add(Seg(arrival, target, c.ArrivalUT, periUT));
            double ra = 1.5e6, a = 0.5 * (ra + rp);
            var park = Conic(arrival.GetPositionAtUT(periUT),
                Unit(StateVel(arrival, periUT)) * Math.Sqrt(mu * (2.0 / rp - 1.0 / a)), mu, periUT);
            double lower = periUT + (Math.Floor(c.Opt.ParkFirstRevs) + 0.5) * 2.0 * Math.PI * Math.Sqrt(a * a * a / mu);
            c.TargetArcs.Add(new Arc { Orbit = park, FromUT = periUT });
            c.Segments.Add(Seg(park, target, periUT, lower));
            if (c.Opt.AirPasses == 0 && c.Opt.LandInTheEnd)
            {
                AddLanding(c, park, lower, topR, mu);
                return;
            }
            if (c.Opt.AirPasses == 0)
            {
                park.GetStateAtUT(lower, out Vector3d top, out Vector3d along);
                double r0 = Len(top), aHigh = 0.5 * (r0 + topR + 50000.0);
                var high0 = Conic(top, Unit(along) * Math.Sqrt(mu * (2.0 / r0 - 1.0 / aHigh)), mu, lower);
                c.EndUT = lower + 0.4 * 2.0 * Math.PI * Math.Sqrt(aHigh * aHigh * aHigh / mu);
                c.TargetArcs.Add(new Arc { Orbit = high0, FromUT = lower });
                c.Segments.Add(Seg(high0, target, lower, c.EndUT));
                return;
            }
            park.GetStateAtUT(lower, out Vector3d high, out Vector3d slow);
            double low = AirPassRadius(body), aDip = 0.5 * (ra + low);
            var dip = Conic(high, Unit(slow) * Math.Sqrt(mu * (2.0 / ra - 1.0 / aDip)), mu, lower);
            double halfDip = Math.PI * Math.Sqrt(aDip * aDip * aDip / mu);
            double air = lower + InboundOffset(dip, lower, halfDip, topR);
            c.TargetArcs.Add(new Arc { Orbit = dip, FromUT = lower });
            c.Segments.Add(Seg(dip, target, lower, air));
            AddAerocapture(c, dip, lower + halfDip, air, low, topR, mu);
        }

        // Out of the air into an ellipse (apoapsis 2 Mm, periapsis in the air until raised), each further pass
        // taking the apoapsis down by a quarter.
        private static void AddAerocapture(Chain c, BallisticExtrapolator.TwoBodyOrbit arrival, double periUT,
            double airUT, double rp, double topR, double mu)
        {
            string target = c.Opt.Target;
            c.AirStartUTs.Add(airUT);
            Vector3d pr = arrival.GetPositionAtUT(periUT), along = Unit(StateVel(arrival, periUT));
            double ra = 2.0e6;
            for (int pass = 0; ; pass++)
            {
                double a = 0.5 * (ra + rp), per = 2.0 * Math.PI * Math.Sqrt(a * a * a / mu);
                var captured = Conic(pr, along * Math.Sqrt(mu * (2.0 / rp - 1.0 / a)), mu, periUT);
                c.TargetArcs.Add(new Arc { Orbit = captured, FromUT = periUT });
                double up = OutboundUT(captured, periUT, topR);
                c.AirEndUTs.Add(up);
                if (pass + 1 < c.Opt.AirPasses)
                {
                    double down = periUT + per - (up - periUT);
                    c.Segments.Add(Seg(captured, target, up, down));
                    c.AirStartUTs.Add(down);
                    periUT += per;
                    ra *= 0.75;
                    continue;
                }
                if (c.Opt.RaisedParkRevs <= 0.0)
                {
                    c.EndUT = periUT + 0.45 * per;
                    c.Segments.Add(Seg(captured, target, up, c.EndUT));
                    return;
                }
                double apoUT = periUT + 0.5 * per;
                c.Segments.Add(Seg(captured, target, up, apoUT));
                captured.GetStateAtUT(apoUT, out Vector3d high, out Vector3d slow);
                double raisedPe = topR + 50000.0, aRaised = 0.5 * (ra + raisedPe);
                var raised = Conic(high, Unit(slow) * Math.Sqrt(mu * (2.0 / ra - 1.0 / aRaised)), mu, apoUT);
                double leave = apoUT + c.Opt.RaisedParkRevs * 2.0 * Math.PI * Math.Sqrt(aRaised * aRaised * aRaised / mu);
                c.TargetArcs.Add(new Arc { Orbit = raised, FromUT = apoUT });
                c.Segments.Add(Seg(raised, target, apoUT, leave));
                c.EndUT = leave;
                if (!c.Opt.LandInTheEnd)
                    return;
                AddLanding(c, raised, leave, topR, mu);
                return;
            }
        }

        // A burn at leave that drops the periapsis under the ground, the fall, and the descent.
        private static void AddLanding(Chain c, BallisticExtrapolator.TwoBodyOrbit orbit, double leave, double topR, double mu)
        {
            string target = c.Opt.Target;
            orbit.GetStateAtUT(leave, out Vector3d dr, out Vector3d dv);
            double r0 = Len(dr), low = SplitRuleV4.BodyOf(target).Radius - 20000.0;
            var fall = Conic(dr, Unit(dv) * Math.Sqrt(mu * (2.0 / r0 - 2.0 / (r0 + low))), mu, leave);
            double halfFall = Math.PI * Math.Sqrt(Math.Pow(0.5 * (r0 + low), 3) / mu);
            double air = leave + InboundOffset(fall, leave, halfFall, topR);
            c.TargetArcs.Add(new Arc { Orbit = fall, FromUT = leave });
            c.Segments.Add(Seg(fall, target, leave, air));
            c.AirStartUTs.Add(air);
            c.AirEndUTs.Add(leave + InboundOffset(fall, leave, halfFall, low + 20000.0));
            if (c.Opt.BrakesOverTheSite)
            {
                c.BrakesFromUT = air;
                c.AirEndUTs[c.AirEndUTs.Count - 1] = air + BrakeSeconds + SiteDropFrom / SiteDropSpeed;
            }
            c.EndUT = c.AirEndUTs[c.AirEndUTs.Count - 1] + 30.0;
        }

        /// <summary>The braking descent: this long from the top of it to <see cref="SiteDropFrom"/> metres over the
        /// landing place, then straight down at <see cref="SiteDropSpeed"/> to altitude 0.</summary>
        internal const double BrakeSeconds = 120.0, SiteDropFrom = 8000.0, SiteDropSpeed = 50.0;

        // Metres on the axes fixed to the target's ground.
        private static Vector3d OnGroundAxes(TrajectoryPoint p, double bodyRadius)
        {
            double la = p.latitude * Math.PI / 180.0, lo = p.longitude * Math.PI / 180.0, r = bodyRadius + p.altitude;
            return new Vector3d(r * Math.Cos(la) * Math.Cos(lo), r * Math.Cos(la) * Math.Sin(lo), r * Math.Sin(la));
        }

        // Over the ground: a cubic from the orbit's place and speed at the top of the descent to the drop, then down.
        // The landing place lies where an even braking to a stop ends.
        private static TrajectoryPoint Braking(Chain c, double ut)
        {
            double body = SplitRuleV4.BodyOf(c.Opt.Target).Radius, top = c.BrakesFromUT, t = ut - top;
            Vector3d p0 = OnGroundAxes(OnTheArcs(c, top), body);
            Vector3d v0 = OnGroundAxes(OnTheArcs(c, top + 0.05), body) - OnGroundAxes(OnTheArcs(c, top - 0.05), body);
            v0 = v0 / 0.1;
            Vector3d up = Unit(p0 + v0 * (0.5 * BrakeSeconds)), p1 = up * (body + SiteDropFrom), v1 = up * -SiteDropSpeed, r;
            if (t >= BrakeSeconds)
                r = up * (body + Math.Max(0.0, SiteDropFrom - SiteDropSpeed * (t - BrakeSeconds)));
            else
            {
                double s = t / BrakeSeconds, s2 = s * s, s3 = s2 * s;
                r = p0 * (2 * s3 - 3 * s2 + 1) + v0 * (BrakeSeconds * (s3 - 2 * s2 + s))
                    + p1 * (3 * s2 - 2 * s3) + v1 * (BrakeSeconds * (s3 - s2));
            }
            double radius = Len(r);
            return new TrajectoryPoint
            {
                ut = ut, latitude = Math.Asin(r.z / radius) * 180.0 / Math.PI, longitude = Math.Atan2(r.y, r.x) * 180.0 / Math.PI,
                altitude = radius - body, bodyName = c.Opt.Target, rotation = UnityEngine.Quaternion.identity,
                recordedGroundClearance = double.NaN,
            };
        }

        // Seconds after fromUT at which the falling conic is down at radius, before its low point.
        private static double InboundOffset(BallisticExtrapolator.TwoBodyOrbit o, double fromUT, double toLowPoint, double radius)
        {
            double lo = 0.0, hi = toLowPoint;
            for (int i = 0; i < 80; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (Len(o.GetPositionAtUT(fromUT + mid)) > radius) lo = mid; else hi = mid;
            }
            return 0.5 * (lo + hi);
        }

        private static Vector3d StateVel(BallisticExtrapolator.TwoBodyOrbit o, double ut)
        {
            o.GetStateAtUT(ut, out _, out Vector3d v);
            return v;
        }

        private static void AddMoonSide(Chain c, string moon, BallisticExtrapolator.TwoBodyOrbit moonEscape,
            double moonSpan, double muM, double parkR)
        {
            moonEscape.GetStateAtUT(0.0, out Vector3d periR, out Vector3d periV);
            c.MoonBurnUT = c.MoonExitUT - moonSpan;
            c.MoonParkPeriod = 2.0 * Math.PI * Math.Sqrt(parkR * parkR * parkR / muM);
            c.MoonParkStartUT = c.MoonBurnUT - c.Opt.MoonParkRevs * c.MoonParkPeriod;
            c.LaunchUT = c.Opt.StartFrom == Start.Surface
                ? c.MoonParkStartUT - AscentSeconds - PadDwellSeconds
                : c.MoonParkStartUT;
            c.Segments.Add(Seg(CircularThrough(periR, periV, muM, c.MoonBurnUT), moon, c.MoonParkStartUT, c.MoonBurnUT));
            c.Segments.Add(Seg(Conic(periR, periV, muM, c.MoonBurnUT), moon, c.MoonBurnUT, c.MoonExitUT));
        }

        // ------------------------------------------------------------------ the recording

        /// <summary>The chain as ONE recording through the real builder and codec path (sections as
        /// the recorder writes them: the pad and the ascent body-fixed, every coast a checkpoint,
        /// an entry body-fixed).</summary>
        internal static Recording BuildRecording(Chain c, string id)
        {
            RecordingBuilder b = Record(c, id, "Moon Launch " + c.Opt.Moon + " " + c.Opt.Target);
            b.AddPoint(c.LaunchUT, 0.0, 0.0, 10.0, c.StartBody);
            b.AddPoint(c.EndUT, 0.0, 0.0, 100.0, c.Opt.Target);
            var rec = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(b.BuildV3Metadata(), rec);
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(b.BuildTrajectoryNode(), rec);
            return rec;
        }

        /// <summary>The chain's sections, orbits and ending on a builder, without its two end points.</summary>
        internal static RecordingBuilder Record(Chain c, string id, string vesselName)
        {
            string moon = c.Opt.Moon, target = c.Opt.Target;
            bool airless = !(SplitRuleV4.BodyOf(target).AtmosphereDepth > 0.0);
            var b = new RecordingBuilder(vesselName)
                .WithRecordingId(id)
                .WithSegmentBodyName(c.StartBody)
                .WithTerminalState((int)(c.Opt.ArriveBy == Arrival.DirectEntry || c.Opt.LandInTheEnd
                    ? TerminalState.Landed : TerminalState.Orbiting));
            if (c.Opt.StartFrom == Start.Surface)
            {
                Fixed(b, SegmentEnvironment.SurfaceStationary, moon, c.LaunchUT, c.LaunchUT + PadDwellSeconds, 10.0);
                Fixed(b, SegmentEnvironment.Approach, moon, c.LaunchUT + PadDwellSeconds, c.MoonParkStartUT, 9000.0);
            }
            for (int i = 0; i < c.Segments.Count; i++)
            {
                OrbitSegment s = c.Segments[i];
                if (i > 0 && s.bodyName == moon && s.startUT - c.Segments[i - 1].endUT > 1.0)
                    Fixed(b, SegmentEnvironment.ExoBallistic, moon, c.Segments[i - 1].endUT, s.startUT, 100000.0);
                else if (i > 0 && c.TargetArcs != null && s.startUT - c.Segments[i - 1].endUT > 1.0)
                    Flown(b, SegmentEnvironment.Atmospheric, c, c.Segments[i - 1].endUT, s.startUT, 5.0);
                else if (i > 0 && s.startUT - c.Segments[i - 1].endUT > 1.0)
                    Fixed(b, SegmentEnvironment.Atmospheric, target, c.Segments[i - 1].endUT, s.startUT, 20000.0);
                // Two conics at one body meet at a burn: a short flown stretch between the coasts.
                if (BurnBetween(c, i - 1))
                {
                    if (c.TargetArcs != null && s.bodyName == target)
                    {
                        // A capture burn low over a body with no air is Approach until the ship is in orbit.
                        double burnEnd = s.startUT + BurnHalfSeconds, from = s.startUT - BurnHalfSeconds;
                        if (airless && OverTheGround(c, s.startUT).altitude < ApproachAltitude)
                        {
                            double inOrbit = c.Opt.BurnsOnInOrbit ? s.startUT : burnEnd;
                            Flown(b, SegmentEnvironment.Approach, c, from, inOrbit, 5.0);
                            from = inOrbit;
                        }
                        if (from < burnEnd)
                            Flown(b, SegmentEnvironment.ExoPropulsive, c, from, burnEnd, 5.0);
                    }
                    else
                        Fixed(b, SegmentEnvironment.ExoPropulsive, s.bodyName, s.startUT - BurnHalfSeconds,
                            s.startUT + BurnHalfSeconds, 100000.0);
                    s.startUT += BurnHalfSeconds;
                }
                if (BurnBetween(c, i)) s.endUT -= BurnHalfSeconds;
                b.AddOrbitSegment(s.startUT, s.endUT, s.inclination, s.eccentricity, s.semiMajorAxis,
                    s.longitudeOfAscendingNode, s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, s.bodyName);
                b.AddOrbitalCheckpointSection(s.startUT, s.endUT, s);
            }
            double lastEnd = c.Segments[c.Segments.Count - 1].endUT;
            if (c.Opt.ArriveBy == Arrival.DirectEntry)
            {
                Fixed(b, SegmentEnvironment.Atmospheric, target, lastEnd, c.EndUT - 30.0, 20000.0);
                Fixed(b, SegmentEnvironment.SurfaceStationary, target, c.EndUT - 30.0, c.EndUT, 10.0);
            }
            if (c.Opt.LandInTheEnd)
            {
                Flown(b, airless ? SegmentEnvironment.Approach : SegmentEnvironment.Atmospheric, c, lastEnd, c.EndUT - 30.0, 5.0);
                TrajectoryPoint down = OverTheGround(c, c.EndUT - 30.0);
                down.recordedGroundClearance = 0.0;
                TrajectoryPoint still = down;
                still.ut = c.EndUT;
                b.AddTrackSection(SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute, TrackSectionSource.Active,
                    down.ut, still.ut, new List<TrajectoryPoint> { down, still }, sampleRateHz: 10f);
            }
            if (!double.IsNaN(c.GroundPartAtUT))
                Fixed(b, SegmentEnvironment.SurfaceStationary, moon, c.GroundPartAtUT, c.GroundPartAtUT + 60.0, 10.0);
            return b;
        }

        private static bool BurnBetween(Chain c, int i)
            => i >= 0 && i + 1 < c.Segments.Count && c.Segments[i].bodyName == c.Segments[i + 1].bodyName
               && c.Segments[i + 1].startUT == c.Segments[i].endUT;

        /// <summary>Where the flight at the target was at <paramref name="ut"/>, over the ground it was over.</summary>
        internal static TrajectoryPoint OverTheGround(Chain c, double ut)
            => ut > c.BrakesFromUT ? Braking(c, ut) : OnTheArcs(c, ut);

        private static TrajectoryPoint OnTheArcs(Chain c, double ut)
        {
            Arc arc = c.TargetArcs[0];
            foreach (Arc a in c.TargetArcs)
                if (a.FromUT <= ut) arc = a;
            Vector3d r = arc.Orbit.GetPositionAtUT(ut);
            SplitRuleV4.Body t = SplitRuleV4.BodyOf(c.Opt.Target);
            double radius = Len(r), ground = c.Opt.TargetGroundAtZeroDeg + 360.0 * (ut / t.RotationPeriod % 1.0);
            double lon = Math.Atan2(r.y, r.x) * 180.0 / Math.PI - ground;
            return new TrajectoryPoint
            {
                ut = ut, latitude = Math.Asin(r.z / radius) * 180.0 / Math.PI,
                longitude = lon - 360.0 * Math.Round(lon / 360.0), altitude = radius - t.Radius,
                bodyName = c.Opt.Target, rotation = UnityEngine.Quaternion.identity,
                recordedGroundClearance = double.NaN,
            };
        }

        private static void Flown(RecordingBuilder b, SegmentEnvironment env, Chain c, double start, double end, double step)
        {
            var frames = new List<TrajectoryPoint>();
            int n = Math.Max(1, (int)Math.Ceiling((end - start) / step));
            for (int i = 0; i <= n; i++)
                frames.Add(OverTheGround(c, i == n ? end : start + i * (end - start) / n));
            b.AddTrackSection(env, ReferenceFrame.Absolute, TrackSectionSource.Active, start, end, frames, sampleRateHz: 10f);
        }

        private static void Fixed(RecordingBuilder b, SegmentEnvironment env, string body, double start, double end, double alt)
        {
            // Only a sample on the ground has a clearance: the game draws one that has it at the ground plus that much.
            double clearance = env == SegmentEnvironment.SurfaceStationary ? 0.0 : double.NaN;
            b.AddTrackSection(env, ReferenceFrame.Absolute, TrackSectionSource.Active, start, end,
                new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = start, altitude = alt, bodyName = body, rotation = UnityEngine.Quaternion.identity, recordedGroundClearance = clearance },
                    new TrajectoryPoint { ut = end, altitude = alt, bodyName = body, rotation = UnityEngine.Quaternion.identity, recordedGroundClearance = clearance },
                }, sampleRateHz: 10f);
        }
    }

    /// <summary>The stock system as the re-aim builder reads it, moons included: parents, periods,
    /// GM, SOI and radii from the one stock element table; a tidally locked moon turns once per
    /// orbit (stock <c>CelestialBody.CBUpdate</c> sets <c>rotationPeriod = orbit.period</c>).</summary>
    internal sealed class MoonLaunchBodies : IBodyInfo
    {
        public double RotationPeriod(string b)
        {
            SplitRuleV4.Body f = SplitRuleV4.BodyOf(b);
            if (!f.Known) return double.NaN;
            return b == "Mun" || b == "Ike" ? OrbitPeriod(b) : f.RotationPeriod;
        }
        public double OrbitPeriod(string b)
            => SplitRuleV4.BodyOf(b).Known && SplitRuleV4.BodyOf(b).Parent != null ? MoonLaunchFixture.Period(b) : double.NaN;
        public string ReferenceBodyName(string b) => SplitRuleV4.BodyOf(b).Known ? SplitRuleV4.BodyOf(b).Parent : null;
        public double SoiRadius(string b) => SplitRuleV4.BodyOf(b).Known ? SplitRuleV4.BodyOf(b).SoiRadius : double.NaN;
        public double OrbitalVelocity(string b)
            => SplitRuleV4.BodyOf(b).Known && SplitRuleV4.BodyOf(b).Parent != null
                ? 2.0 * Math.PI * SplitRuleV4.BodyOf(b).Sma / OrbitPeriod(b) : double.NaN;
        public double GravParameter(string b) => SplitRuleV4.BodyOf(b).Known ? SplitRuleV4.BodyOf(b).GravParameter : double.NaN;
        public double Radius(string b) => SplitRuleV4.BodyOf(b).Known ? SplitRuleV4.BodyOf(b).Radius : double.NaN;
        public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
        { periodSeconds = double.NaN; orbitBodyName = null; return false; }
    }
}
