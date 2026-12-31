using System;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What the plan of a loop's launches leaves out of its work changes no answer, to the last bit: the instants of
    /// <see cref="ClosestSample"/> and the kept scans of <see cref="BrokenPlaneTransfer"/> (todo LOOPED-FLIGHTS-LONG-FRAMES).</summary>
    [Collection("Sequential")]
    public class ClosestSampleTests : IDisposable
    {
        private const double Mu = OrbitArrivalTurnFixtureTests.SunMu;
        private const int Samples = 192;

        public void Dispose() => ClosestSample.ReadsAllForTesting = false;

        private static Vector3d Any(Random rng, double size)
            => new Vector3d(rng.NextDouble() - 0.5, (rng.NextDouble() - 0.5) * 0.2, rng.NextDouble() - 0.5).normalized * size;

        // A leg round the Sun and a planet it comes near to at one end or in the middle, or not at all.
        private static bool Make(Random rng, out BallisticExtrapolator.TwoBodyOrbit leg,
            out BallisticExtrapolator.TwoBodyOrbit planet, out Vector3d pos, out Vector3d vel, double meetsUT)
        {
            planet = default;
            double r = 5e9 * Math.Pow(20.0, rng.NextDouble()), circular = Math.Sqrt(Mu / r);
            Vector3d at = Any(rng, r), up = new Vector3d(0.0, 1.0, 0.0);
            Vector3d along = Vector3d.Cross(at, up).normalized;
            pos = at + Any(rng, r * 0.02);
            vel = along * circular * (0.85 + 0.3 * rng.NextDouble()) + Any(rng, circular * 0.1);
            Vector3d ship = along * circular * (0.4 + 1.2 * rng.NextDouble()) + Any(rng, circular * 0.8);
            return BallisticExtrapolator.TwoBodyOrbit.TryCreate(at.xzy, ship.xzy, Mu, meetsUT, out leg)
                && BallisticExtrapolator.TwoBodyOrbit.TryCreate(pos.xzy, vel.xzy, Mu, meetsUT, out planet);
        }

        // catches: an instant left out that was the nearest one, so a leg that passes too near a planet is flown, or one
        // that keeps clear of it refused.
        [Fact]
        public void TheSmallestDistance_IsTheOneOverEveryInstant()
        {
            var rng = new Random(11);
            int asked = 0, left = 0, open = 0, folded = 0;
            for (int n = 0; n < 4000; n++)
            {
                double span = 1e5 * Math.Pow(200.0, rng.NextDouble()), fromUT = 1e7;
                double meets = fromUT + span * (n % 4 == 0 ? 0.0 : n % 4 == 1 ? 1.0 : rng.NextDouble());
                if (!Make(rng, out var leg, out var planet, out Vector3d pos, out Vector3d vel, meets))
                    continue;
                var second = leg;
                double foldUT = double.NaN;
                if (n % 3 == 0)
                {
                    // The leg goes on from the fold with its velocity turned.
                    foldUT = fromUT + span * rng.NextDouble();
                    leg.GetStateAtUT(foldUT, out Vector3d p, out Vector3d v);
                    if (!BallisticExtrapolator.TwoBodyOrbit.TryCreate(p, v + Any(rng, v.magnitude * 0.3), Mu, foldUT, out second))
                        continue;
                    folded++;
                }
                if (!leg.IsElliptic)
                    open++;
                int reads = 0;
                double Min(int first)
                {
                    reads = 0;
                    return ClosestSample.MinRatio(leg, second, foldUT, t => { reads++; return planet.GetPositionAtUT(t).xzy; },
                        Mu, pos, vel, fromUT, span, first, Samples, 5e7);
                }
                ClosestSample.ReadsAllForTesting = true;
                double all = Min(n % 2);
                Assert.Equal(Samples, reads);
                ClosestSample.ReadsAllForTesting = false;
                double fast = Min(n % 2);
                Assert.True(all.Equals(fast), n + ": " + all.ToString("R") + " against " + fast.ToString("R"));
                asked++;
                left += Samples - reads;
            }
            Assert.True(asked > 3000 && open > 200 && folded > 800, asked + " " + open + " " + folded);
            Assert.True(left > asked * Samples / 2, "left out only " + left);
        }

        // catches: instants left out on a leg so close to an open orbit that its computed places are mostly rounding.
        [Fact]
        public void ALegAtTheEdgeOfAnOpenOrbit_IsReadWhole()
        {
            var at = new Vector3d(1e10, 0.0, 0.0);
            double open = Math.Sqrt(2.0 * Mu / 1e10);
            foreach (double off in new[] { -1e-7, 1e-7 })
            {
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(at.xzy,
                    new Vector3d(0.0, 0.0, open * (1.0 + off)).xzy, Mu, 1e7, out var leg));
                int reads = 0;
                ClosestSample.MinRatio(leg, leg, double.NaN, t => { reads++; return new Vector3d(5e10, 0.0, 0.0); },
                    Mu, new Vector3d(5e10, 0.0, 0.0), new Vector3d(0.0, 0.0, 4000.0), 1e7, 1e6, 0, Samples, 5e7);
                Assert.Equal(Samples, reads);
            }
        }

        [Fact]
        public void WithNoSpeedToGoBy_EveryInstantIsRead_AndWithNoPlanetNone()
        {
            Assert.True(Make(new Random(3), out var leg, out var planet, out Vector3d pos, out Vector3d vel, 1e7));
            int reads = 0;
            Func<double, Vector3d> at = t => { reads++; return planet.GetPositionAtUT(t).xzy; };
            ClosestSample.MinRatio(leg, leg, double.NaN, at, 0.0, pos, vel, 1e7, 1e6, 0, Samples, 5e7);
            Assert.Equal(Samples, reads);
            Assert.True(double.IsPositiveInfinity(
                ClosestSample.MinRatio(leg, leg, double.NaN, null, Mu, pos, vel, 1e7, 1e6, 0, Samples, 5e7)));
        }

        // The scan as it was before its legs were kept.
        private static bool ChooseAfresh(ITransferSolver solver, double mu, bool mayLeave, Vector3d r1, Vector3d r2, double tof, Vector3d normal, Vector3d targetVel,
            double latitude, double latest, out Vector3d hinge, out double kink)
        {
            hinge = default;
            kink = 0.0;
            double best = double.PositiveInfinity, margin = BrokenPlaneTransfer.EndMarginFraction * tof;
            Vector3d axis = normal / normal.magnitude, start = r1 - axis * Vector3d.Dot(r1, axis);
            start = start / start.magnitude;
            for (double deg = BrokenPlaneTransfer.MinArcDeg; deg <= BrokenPlaneTransfer.MaxArcDeg; deg += BrokenPlaneTransfer.ScanStepDeg)
            {
                double rad = deg * Math.PI / 180.0, cos = Math.Cos(rad), sin = Math.Sin(rad);
                Vector3d p = start * cos + Vector3d.Cross(axis, start) * sin + axis * (Vector3d.Dot(axis, start) * (1.0 - cos));
                double arc = Math.Atan2(Vector3d.Cross(p, r2).magnitude, Vector3d.Dot(p, r2)) * 180.0 / Math.PI;
                if (arc < BrokenPlaneTransfer.MinArcDeg || arc > BrokenPlaneTransfer.MaxArcDeg
                    || !BrokenPlaneTransfer.TrySolve(solver, mu, r1, r2, tof, normal, p, out var legs, mayLeave)
                    || legs.HingeSeconds < margin || legs.HingeSeconds > Math.Min(tof, latest) - margin)
                    continue;
                Vector3d comesIn = legs.V2 - targetVel;
                double up = Math.Abs(Math.Asin(comesIn.y / comesIn.magnitude) * 180.0 / Math.PI - latitude);
                double worst = Math.Max(legs.BendDeg, up);
                if (!(worst < best))
                    continue;
                best = worst;
                hinge = p;
                kink = up;
            }
            return best < double.PositiveInfinity;
        }

        // catches: a kept scan taken for another window's (one of its terms left out of what it is found by), or one that
        // already left out what the next question would have allowed.
        [Fact]
        public void AKeptScan_GivesWhatASolvedOneDoes()
        {
            var rng = new Random(5);
            Vector3d normal = new Vector3d(0.0, 1.0, 0.0);
            int found = 0, solvedBefore = BrokenPlaneTransfer.ScansSolved, asked = 0;
            for (int w = 0; w < 12; w++)
            {
                Vector3d r1 = new Vector3d(5e9, 1e7, 0.0);
                double angle = 2.4 + 0.1 * w;
                var r2 = new Vector3d(9e10 * Math.Cos(angle), 9e9, -9e10 * Math.Sin(angle));
                Vector3d vT = new Vector3d(Math.Sin(angle), 0.02, Math.Cos(angle)) * 3500.0;
                double tof = 2.6e7 + 1e5 * w;
                Vector3d sweep = Vector3d.Cross(r1, r2).y > 0.0 ? normal : -1.0 * normal;
                // Every second question is the plain one again; each other one differs in one term.
                for (int q = 0; q < 16; q++)
                {
                    double latitude = (rng.NextDouble() - 0.5) * 60.0;
                    double latest = q % 3 == 0 ? double.PositiveInfinity : tof * rng.NextDouble();
                    int other = q % 2 == 0 ? 0 : (q + 1) / 2;
                    ITransferSolver solver = other == 1 ? FastTransferSolver.Default : (ITransferSolver)UvLambertTransferSolver.Default;
                    double mu = other == 2 ? Mu * 1.01 : Mu, seconds = other == 3 ? tof + 1.0 : other == 4 || other == 8 ? tof * 0.15 : tof;
                    bool mayLeave = other == 4; // a trip so short that its legs leave the Sun, and 8 the same without leave
                    Vector3d from = other == 5 ? r1 + new Vector3d(0.0, 1e-6, 0.0) : r1;
                    Vector3d to = other == 6 ? r2 * 1.001 : r2, plane = other == 7 ? -1.0 * sweep : sweep;
                    bool kept = BrokenPlaneTransfer.TryChooseHinge(solver, mu, from, to, seconds,
                        plane, vT, latitude, out BrokenPlaneTransfer.Choice c, latest, mayLeave);
                    bool afresh = ChooseAfresh(solver, mu, mayLeave, from, to, seconds, plane, vT, latitude, latest,
                        out Vector3d hinge, out double kink);
                    Assert.Equal(afresh, kept);
                    asked++;
                    if (!kept)
                        continue;
                    found++;
                    Assert.True(hinge.x.Equals(c.HingeDir.x) && hinge.y.Equals(c.HingeDir.y) && hinge.z.Equals(c.HingeDir.z));
                    Assert.True(kink.Equals(c.ArrivalKinkDeg));
                }
            }
            Assert.True(found > asked / 3, "only " + found + " of " + asked);
            Assert.InRange(BrokenPlaneTransfer.ScansSolved - solvedBefore, 12, 12 * 9); // nine sets of terms a window at most, of sixteen questions
        }
    }
}
