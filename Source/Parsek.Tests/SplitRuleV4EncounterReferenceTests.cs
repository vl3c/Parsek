using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The encounter test against the plain form it was first written in: every step, every child,
    /// every term computed again. Committed rows were cut by those answers, so the shorter form must
    /// give the same body, the same time and the same positions to the last bit.
    /// </summary>
    public class SplitRuleV4EncounterReferenceTests
    {
        private static readonly string[] Bodies = { "Sun", "Kerbin", "Mun", "Eve", "Duna", "Jool", "Laythe" };

        // catches: a precomputed term that rounds differently from the expression it replaced.
        [Fact]
        public void ConicMotion_IsTheReferencePosition_BitForBit()
        {
            var random = new Random(20261222);
            for (int i = 0; i < 20000; i++)
            {
                SplitRuleV4.Conic c = RandomConic(random, Bodies[i % Bodies.Length], i);
                double mu = SplitRuleV4.BodyOf(c.Body).GravParameter;
                double ut = c.Epoch + (random.NextDouble() - 0.3) * 1e7;
                bool expected = ReferencePositionAt(c, ut, mu, out double rx, out double ry, out double rz);
                bool actual = new SplitRuleV4.ConicMotion(c, mu).At(ut, out double x, out double y, out double z);
                Assert.True(expected == actual && Same(rx, x) && Same(ry, y) && Same(rz, z), "case " + i);
            }
        }

        // catches: a skipped step or child that would have been met, or met at another step.
        [Fact]
        public void TryEncounter_IsTheReferenceAnswer_BitForBit()
        {
            var random = new Random(1222);
            int met = 0, none = 0, refused = 0;
            for (int i = 0; i < 70; i++)
            {
                SplitRuleV4.Conic c = i % 3 == 0
                    ? ConicAtAChildsBand(random, i)
                    : RandomConic(random, Bodies[i % Bodies.Length], i);
                double from = c.Epoch + random.NextDouble() * 5000;
                string exclude = i % 5 == 0 ? "Mun" : null;
                bool expected = ReferenceTryEncounter(c, from, exclude, out string refMet, out double refUT);
                bool actual = SplitRuleV4.TryEncounter(c, from, exclude, out string gotMet, out double gotUT);
                Assert.True(expected == actual && refMet == gotMet && Same(refUT, gotUT),
                    $"case {i}: {expected}/{refMet}/{refUT:R} became {actual}/{gotMet}/{gotUT:R}");
                if (!expected) refused++; else if (refMet == null) none++; else met++;
            }
            Assert.True(met >= 10 && none >= 10, $"met={met} none={none} refused={refused}");
        }

        // catches: an odd element (a boundary eccentricity, zero, NaN, infinity) taking another way out.
        [Fact]
        public void TryEncounter_OddElements_AreTheReferenceAnswer()
        {
            var odd = new[] { 0, 0.8, 0.8000000000000002, 0.9999999999999999, 1, double.NaN, double.PositiveInfinity };
            foreach (string parent in new[] { "Kerbin", "Mun", "Sun" })
                foreach (double ecc in odd)
                    foreach (double sma in new[] { 0, 7e5, 1.2e7, -7e5, double.NaN, double.PositiveInfinity })
                        foreach (double mean in new[] { 0, double.NaN, double.NegativeInfinity })
                        {
                            var c = new SplitRuleV4.Conic { Sma = sma, Ecc = ecc, MeanAnomalyAtEpoch = mean, Epoch = 5000, Body = parent };
                            bool expected = ReferenceTryEncounter(c, 6000, null, out string refMet, out double refUT);
                            bool actual = SplitRuleV4.TryEncounter(c, 6000, null, out string gotMet, out double gotUT);
                            Assert.True(expected == actual && refMet == gotMet && Same(refUT, gotUT),
                                $"{parent} ecc={ecc:R} sma={sma:R} mean={mean:R}: {expected}/{refMet} became {actual}/{gotMet}");
                        }
        }

        // catches: a reach band drawn too tight, which would lose a coast that only just meets the child.
        [Fact]
        public void TryEncounter_AGrazingMeeting_IsTheReferenceAnswer()
        {
            int met = 0, missed = 0;
            foreach (string child in new[] { "Mun", "Minmus", "Ike", "Gilly", "Laythe", "Bop" })
                foreach (bool outside in new[] { false, true })
                    foreach (double depth in new[] { 0.4, 0.01, 1e-3, 1e-6, -1e-6, -1e-3 })
                    {
                        SplitRuleV4.Conic c = Grazing(SplitRuleV4.BodyOf(child), outside, depth, out double from);
                        bool expected = ReferenceTryEncounter(c, from, null, out string refMet, out double refUT);
                        bool actual = SplitRuleV4.TryEncounter(c, from, null, out string gotMet, out double gotUT);
                        Assert.True(expected == actual && refMet == gotMet && Same(refUT, gotUT),
                            $"{child} outside={outside} depth={depth}: {refMet}/{refUT:R} became {gotMet}/{gotUT:R}");
                        if (refMet == child) met++; else missed++;
                    }
            Assert.True(met >= 30 && missed >= 12, $"met={met} missed={missed}");
        }

        /// <summary>A coast in the child's own plane whose far end (or near end, from outside) stands
        /// <paramref name="depth"/> SOI radii inside the child's reach, at a step of the test and with
        /// the child at its own nearest (farthest) point there.</summary>
        private static SplitRuleV4.Conic Grazing(SplitRuleV4.Body child, bool outside, double depth, out double from)
        {
            SplitRuleV4.Body parent = SplitRuleV4.BodyOf(child.Parent);
            double mean = Math.Sqrt(parent.GravParameter / (child.Sma * child.Sma * child.Sma));
            double meet = ((outside ? Math.PI : 0) + 2 * Math.PI * 20 - child.MeanAnomalyAtEpoch) / mean;
            double turn = outside ? child.Sma * (1 + child.Ecc) + (1 - depth) * child.SoiRadius
                : child.Sma * (1 - child.Ecc) - (1 - depth) * child.SoiRadius;
            double other = outside ? turn * 1.05 : parent.Radius * 1.2;
            var c = new SplitRuleV4.Conic
            {
                Sma = (turn + other) / 2, Ecc = Math.Abs(turn - other) / (turn + other), Inc = child.Inc, Lan = child.Lan,
                ArgPe = child.ArgPe + 180, MeanAnomalyAtEpoch = outside ? 0 : Math.PI, Epoch = meet, Body = child.Parent,
            };
            from = meet - SplitRuleV4.EncounterSteps / 2 * (SplitRuleV4.Period(c, parent.GravParameter) / SplitRuleV4.EncounterSteps);
            return c;
        }

        private static bool Same(double a, double b)
            => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b) || (double.IsNaN(a) && double.IsNaN(b));

        private static SplitRuleV4.Conic RandomConic(Random random, string bodyName, int i)
        {
            SplitRuleV4.Body body = SplitRuleV4.BodyOf(bodyName);
            double top = double.IsInfinity(body.SoiRadius) ? 1e11 : body.SoiRadius;
            double near = body.Radius + random.NextDouble() * random.NextDouble() * top;
            double ecc = i % 4 == 0 ? 1.01 + random.NextDouble() * 2 : i % 4 == 1 ? 0.8 + random.NextDouble() * 0.199 : random.NextDouble() * 0.8;
            return new SplitRuleV4.Conic
            {
                Sma = near / (1 - ecc), Ecc = ecc, Inc = random.NextDouble() * 180, Lan = random.NextDouble() * 360,
                ArgPe = random.NextDouble() * 360, MeanAnomalyAtEpoch = (random.NextDouble() - 0.5) * 2 * Math.PI,
                Epoch = random.NextDouble() * 1e8, Body = bodyName,
            };
        }

        /// <summary>A coast whose far end stands at the inner edge of a child's reach, a few parts in
        /// ten million to either side: where a band drawn too tight would lose a meeting.</summary>
        private static SplitRuleV4.Conic ConicAtAChildsBand(Random random, int i)
        {
            string childName = new[] { "Mun", "Minmus", "Ike", "Gilly", "Laythe", "Bop" }[i / 3 % 6];
            SplitRuleV4.Body child = SplitRuleV4.BodyOf(childName);
            double edge = child.Sma * (1 - child.Ecc) - child.SoiRadius;
            double far = edge * (1 + (random.NextDouble() - 0.5) * 1e-6) + (i % 2 == 0 ? 0 : child.SoiRadius * random.NextDouble());
            double near = SplitRuleV4.BodyOf(child.Parent).Radius * 1.2;
            return new SplitRuleV4.Conic
            {
                Sma = (near + far) / 2, Ecc = (far - near) / (far + near), Inc = child.Inc, Lan = child.Lan,
                ArgPe = random.NextDouble() * 360, MeanAnomalyAtEpoch = random.NextDouble() * 6, Epoch = 1000, Body = child.Parent,
            };
        }

        private static bool ReferenceTryEncounter(SplitRuleV4.Conic c, double fromUT, string exclude, out string met, out double metUT)
        {
            met = null;
            metUT = double.NaN;
            SplitRuleV4.Body body = SplitRuleV4.BodyOf(c.Body);
            if (!body.Known || !c.Valid) return false;
            double mu = body.GravParameter;
            bool closed = c.Closed && c.ApoapsisRadius <= body.SoiRadius;
            double horizon = closed ? SplitRuleV4.Period(c, mu)
                : SplitRuleV4.EscapeHorizonSeconds * (body.Name == "Sun" ? SplitRuleV4.SunHorizonFactor : 1.0);
            if (double.IsNaN(horizon) || horizon <= 0) return false;
            var children = new List<SplitRuleV4.Body>();
            foreach (SplitRuleV4.Body k in SplitRuleV4.ChildrenOf(body.Name))
                if (!string.Equals(k.Name, exclude, StringComparison.Ordinal)) children.Add(k);
            double step = horizon / SplitRuleV4.EncounterSteps;
            for (int i = 0; i <= SplitRuleV4.EncounterSteps; i++)
            {
                double t = fromUT + i * step;
                if (!ReferencePositionAt(c, t, mu, out double x, out double y, out double z)) return false;
                double r = Math.Sqrt(x * x + y * y + z * z);
                if (r > body.SoiRadius) break;
                foreach (SplitRuleV4.Body k in children)
                {
                    if (!ReferencePositionAt(SplitRuleV4.BodyConic(k), t, mu, out double kx, out double ky, out double kz)) continue;
                    double dx = x - kx, dy = y - ky, dz = z - kz;
                    if (Math.Sqrt(dx * dx + dy * dy + dz * dz) < k.SoiRadius)
                    {
                        met = k.Name;
                        metUT = t;
                        return true;
                    }
                }
            }
            if (!string.IsNullOrEmpty(body.Parent) && !string.Equals(body.Parent, exclude, StringComparison.Ordinal)
                && (!closed || c.ApoapsisRadius >= SplitRuleV4.ParentReachFraction * body.SoiRadius))
            {
                met = body.Parent;
                metUT = fromUT;
            }
            return true;
        }

        private static bool ReferencePositionAt(SplitRuleV4.Conic c, double ut, double mu, out double x, out double y, out double z)
        {
            x = y = z = double.NaN;
            if (!c.Valid || double.IsNaN(mu) || mu <= 0) return false;
            double a = c.Sma, e = c.Ecc;
            double absA = Math.Abs(a);
            double n = Math.Sqrt(mu / (absA * absA * absA));
            double m = c.MeanAnomalyAtEpoch + n * (ut - c.Epoch);
            if (double.IsNaN(m) || double.IsInfinity(m)) return false;
            double px, py;
            if (e < 1)
            {
                m %= 2 * Math.PI;
                double E = e > 0.8 ? Math.PI : m;
                for (int k = 0; k < 50; k++)
                {
                    double d = (E - e * Math.Sin(E) - m) / (1 - e * Math.Cos(E));
                    E -= d;
                    if (Math.Abs(d) < 1e-12) break;
                }
                px = a * (Math.Cos(E) - e);
                py = a * Math.Sqrt(1 - e * e) * Math.Sin(E);
            }
            else
            {
                double H = Math.Log(2 * Math.Abs(m) / e + 1.8) * Math.Sign(m == 0 ? 1 : m);
                for (int k = 0; k < 80; k++)
                {
                    double d = (e * Math.Sinh(H) - H - m) / (e * Math.Cosh(H) - 1);
                    H -= d;
                    if (Math.Abs(d) < 1e-12) break;
                }
                px = absA * (e - Math.Cosh(H));
                py = absA * Math.Sqrt(e * e - 1) * Math.Sinh(H);
            }
            double deg = Math.PI / 180.0;
            double O = c.Lan * deg, w = c.ArgPe * deg, inc = c.Inc * deg;
            double cO = Math.Cos(O), sO = Math.Sin(O), cw = Math.Cos(w), sw = Math.Sin(w), ci = Math.Cos(inc), si = Math.Sin(inc);
            x = (cO * cw - sO * sw * ci) * px + (-cO * sw - sO * cw * ci) * py;
            y = (sO * cw + cO * sw * ci) * px + (-sO * sw + cO * cw * ci) * py;
            z = (sw * si) * px + (cw * si) * py;
            return !double.IsNaN(x) && !double.IsNaN(y) && !double.IsNaN(z);
        }
    }
}
