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

        public void Dispose() => ClosestSample.ReadsAllForTesting = BrokenPlaneTransfer.SolvesAllForTesting = false;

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

        // catches: a sample left out that was the first inside, so a path that meets its planet is taken for one that
        // misses it, or comes in later than it does.
        [Fact]
        public void TheFirstSampleInside_IsTheOneOverEverySample()
        {
            using (LoopRules.LoopWorld world = LoopRules.LoopWorld.Stock())
            {
                var rng = new Random(23);
                int met = 0, missed = 0, open = 0;
                string[] planets = { "Moho", "Eve", "Kerbin", "Duna", "Dres", "Jool", "Eeloo" };
                for (int n = 0; n < 1500; n++)
                {
                    CelestialBody target = ReaimPlaybackResolver.BodyLookupForTesting(planets[n % planets.Length]);
                    double leaves = 1e6 + 1e8 * rng.NextDouble(), arrives = leaves + 1e6 * Math.Pow(60.0, rng.NextDouble());
                    // Through the planet, or past it, somewhere on the way.
                    double near = leaves + (arrives - leaves) * rng.NextDouble();
                    Vector3d at = target.orbit.getRelativePositionAtUT(near) + Any(rng, target.sphereOfInfluence * 2.0 * rng.NextDouble());
                    Vector3d v = target.orbit.getOrbitalVelocityAtUT(near) + Any(rng, 300.0 * Math.Pow(50.0, rng.NextDouble()));
                    var leg = new Orbit();
                    leg.UpdateFromStateVectors(at, v, target.referenceBody, near);
                    if (leg.eccentricity > 1.0)
                        open++;
                    ClosestSample.ReadsAllForTesting = true;
                    double all = ReaimTransferSynthesizer.FirstSampleInTargetSoi(leg, target, leaves, arrives);
                    ClosestSample.ReadsAllForTesting = false;
                    double fast = ReaimTransferSynthesizer.FirstSampleInTargetSoi(leg, target, leaves, arrives);
                    Assert.True(all.Equals(fast), n + ": " + all.ToString("R") + " against " + fast.ToString("R"));
                    if (double.IsNaN(all)) missed++;
                    else met++;
                }
                Assert.True(met > 200 && missed > 200 && open > 50, met + " " + missed + " " + open);
            }
        }

        // catches: every sample read again on a path that is far from its planet almost to the end.
        [Fact]
        public void FarFromThePlanet_FewSamplesAreRead()
        {
            int Reads(double topSpeed, out double ut)
            {
                int reads = 0;
                ut = ClosestSample.FirstInside(t => { reads++; return 1000.0 * (1.0 - t); }, topSpeed, 10.0, 0.0, 1.0, 96);
                return reads;
            }
            Assert.InRange(Reads(1000.0, out double first), 2, 6);
            Assert.Equal(96, Reads(double.PositiveInfinity, out double every)); // the edge of an open orbit
            Assert.Equal(every, first);
            Assert.Equal(96, Reads(double.NaN, out _));
            Assert.True(double.IsNaN(ClosestSample.FirstInside(t => 1000.0, 1.0, 10.0, 0.0, 1.0, 96)));
        }

        // Ways round the Sun as a launch plan asks for them: near and far, in and out of one plane, close to half a lap,
        // too short for a closed orbit.
        private static void AnyTrip(Random rng, int n, out Vector3d r1, out Vector3d r2, out double tof, out Vector3d normal,
            out Vector3d vT, out bool mayLeave)
        {
            double a = 5e9 * Math.Pow(18.0, rng.NextDouble()), b = 5e9 * Math.Pow(18.0, rng.NextDouble());
            double angle = n % 5 == 0 ? Math.PI + (rng.NextDouble() - 0.5) * 0.01 : 2.0 * Math.PI * rng.NextDouble();
            double tilt = n % 7 == 0 ? 0.0 : (rng.NextDouble() - 0.5) * 0.3;
            r1 = new Vector3d(a, n % 11 == 0 ? a * 0.01 : 0.0, 0.0);
            r2 = new Vector3d(Math.Cos(angle), tilt, Math.Sin(angle)) * b;
            normal = new Vector3d(0.0, n % 2 == 0 ? -1.0 : 1.0, 0.0);
            double sma = 0.5 * (a + b);
            tof = Math.PI * Math.Sqrt(sma * sma * sma / Mu) * (0.15 + 1.6 * rng.NextDouble());
            vT = Any(rng, Math.Sqrt(Mu / b));
            mayLeave = n % 3 == 0;
        }

        // catches: a direction left out that was the best one, or a better one's equal that stands before it: the path bends
        // elsewhere, and the launch moves with it.
        [Fact]
        public void TheDirectionsNotSolved_HoldNoneThatIsAsGood()
        {
            var rng = new Random(31);
            int found = 0, none = 0, solved = 0;
            for (int n = 0; n < 3000; n++)
            {
                AnyTrip(rng, n, out Vector3d r1, out Vector3d r2, out double tof, out Vector3d normal, out Vector3d vT, out bool mayLeave);
                double latitude = (rng.NextDouble() - 0.5) * 80.0;
                double latest = n % 4 == 0 ? tof * rng.NextDouble() : double.PositiveInfinity;
                int before = BrokenPlaneTransfer.DirectionsSolved;
                bool few = BrokenPlaneTransfer.TryChooseHinge(UvLambertTransferSolver.Default, Mu, r1, r2, tof, normal, vT, latitude,
                    out BrokenPlaneTransfer.Choice c, latest, mayLeave);
                solved += BrokenPlaneTransfer.DirectionsSolved - before;
                BrokenPlaneTransfer.SolvesAllForTesting = true;
                bool all = BrokenPlaneTransfer.TryChooseHinge(UvLambertTransferSolver.Default, Mu, r1, r2, tof, normal, vT, latitude,
                    out BrokenPlaneTransfer.Choice whole, latest, mayLeave);
                BrokenPlaneTransfer.SolvesAllForTesting = false;
                bool afresh = ChooseAfresh(UvLambertTransferSolver.Default, Mu, mayLeave, r1, r2, tof, normal, vT, latitude, latest,
                    out Vector3d hinge, out double kink);
                Assert.True(few == afresh && all == afresh, "trip " + n + ": " + afresh + " " + all + " " + few);
                if (!afresh)
                {
                    none++;
                    continue;
                }
                found++;
                Assert.True(Same(hinge, c.HingeDir) && kink.Equals(c.ArrivalKinkDeg), "trip " + n);
                BrokenPlaneTransfer.Legs l = c.Legs, w = whole.Legs;
                Assert.True(Same(w.V1, l.V1) && Same(w.V2, l.V2) && Same(w.HingePos, l.HingePos) && Same(w.HingeVelIn, l.HingeVelIn)
                    && Same(w.HingeVelOut, l.HingeVelOut) && w.HingeSeconds.Equals(l.HingeSeconds) && w.BendDeg.Equals(l.BendDeg), "trip " + n);
            }
            Assert.True(found > 1000 && none > 50, found + " " + none);
            Assert.True(solved < 3000 * 30, "directions solved: " + solved);
        }

        private static bool Same(Vector3d a, Vector3d b) => a.x.Equals(b.x) && a.y.Equals(b.y) && a.z.Equals(b.z);

        // catches: a start beside the lowest z an arc under half a lap has, where the flight time goes to nothing and Newton's
        // step with it, taken for the root: the direction is then ruled out, or judged by a path nobody flies.
        [Fact]
        public void ARoot_IsOnlyWhereTheFlightTakesItsTime()
        {
            int found = 0, besideTheEnd = 0;
            foreach (double A in new[] { 0.3, 1.0, 1.3, -0.5, -1.2 })
                foreach (double wanted in new[] { 0.5, 1.0, 3.0, 10.0 })
                {
                    var starts = new System.Collections.Generic.List<double> { -50.0, -5.0, -1.0, 0.0, 1.0, 10.0, 30.0 };
                    // Where the time begins: nothing below, and next to nothing just above.
                    double lo = -400.0, hi = 30.0;
                    if (UvLambert.TimeAndSlope(lo, 1.0, 1.0, A, out _) == 0.0)
                    {
                        for (int i = 0; i < 100; i++)
                        {
                            double mid = 0.5 * (lo + hi);
                            if (UvLambert.TimeAndSlope(mid, 1.0, 1.0, A, out _) > 0.0) hi = mid;
                            else lo = mid;
                        }
                        starts.AddRange(new[] { hi, hi + 1e-12, hi + 1e-10, hi + 1e-8 });
                        besideTheEnd++;
                    }
                    foreach (double start in starts)
                    {
                        double z = start;
                        if (!BrokenPlaneTransfer.TryRoot(ref z, 1.0, 1.0, A, wanted))
                        {
                            Assert.Equal(0.0, z);
                            continue;
                        }
                        found++;
                        double off = UvLambert.TimeAndSlope(z, 1.0, 1.0, A, out _) / wanted - 1.0;
                        Assert.True(Math.Abs(off) < 1e-6, "A=" + A + " wanted=" + wanted + " from " + start.ToString("R") + ": z=" + z.ToString("R") + " off " + off.ToString("R"));
                    }
                }
            Assert.True(found > 60 && besideTheEnd > 5, found + " " + besideTheEnd);
        }

        private sealed class AnotherSolver : ITransferSolver
        {
            public bool Solve(double mu, Vector3d r1, Vector3d r2, double tof, bool prograde, Vector3d planeNormal, out Vector3d v1, out Vector3d v2)
                => UvLambert.Solve(mu, r1, r2, tof, prograde, planeNormal, out v1, out v2);
        }

        // catches: directions ruled out by what the product's solver would answer, for one that may answer otherwise.
        [Fact]
        public void ForAnotherSolver_EveryDirectionIsSolved()
        {
            int before = BrokenPlaneTransfer.DirectionsSolved;
            BrokenPlaneTransfer.TryChooseHinge(new AnotherSolver(), Mu, new Vector3d(5e9, 0.0, 0.0), new Vector3d(-4e10, 2e9, -5e10), 2.6e7,
                new Vector3d(0.0, 1.0, 0.0), new Vector3d(2000.0, 0.0, -2000.0), 0.0, out _);
            Assert.Equal(171, BrokenPlaneTransfer.DirectionsSolved - before);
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
