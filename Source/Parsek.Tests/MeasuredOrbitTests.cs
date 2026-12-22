using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// The measured orbit tier's accuracy gate (design-mission-profile.md 4.8.1), written before
    /// the tier is wired into the analyzer: known conics sampled as body-fixed points and solved
    /// back, the refusals one by one, the pair rules, the margins, and every committed fixture's
    /// physics coast beside a stored checkpoint compared against that checkpoint. Apsis radii
    /// must agree within the larger of 2 km and 0.5 %, inclination within 0.05 deg.
    /// </summary>
    [Collection("Sequential")]
    public class MeasuredOrbitTests : IDisposable
    {
        private readonly ITestOutputHelper output;

        internal const double ApsisToleranceMeters = 2000.0;
        internal const double ApsisToleranceFraction = 0.005;
        internal const double InclinationToleranceDeg = 0.05;

        public MeasuredOrbitTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // Stock KSP 1.12 sidereal rotation periods (CelestialBody.rotationPeriod; a tidally
        // locked moon's is its orbital period).
        internal static readonly Dictionary<string, double> StockRotationPeriods =
            new Dictionary<string, double>(StringComparer.Ordinal)
            {
                { "Sun", 432000 }, { "Kerbol", 432000 }, { "Moho", 1210000 }, { "Eve", 80500 },
                { "Gilly", 28255 }, { "Kerbin", 21549.425 }, { "Mun", 138984.38 }, { "Minmus", 40400 },
                { "Duna", 65517.859 }, { "Ike", 65517.862 }, { "Dres", 34800 }, { "Jool", 36000 },
                { "Laythe", 52980.879 }, { "Vall", 105962.09 }, { "Tylo", 211926.36 },
                { "Bop", 544507.43 }, { "Pol", 901902.62 }, { "Eeloo", 19460 },
            };

        internal static MeasuredOrbit.BodyConstants Stock(string body)
        {
            RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(body);
            double period = StockRotationPeriods.TryGetValue(body ?? "", out double p) ? p : double.NaN;
            return f.Known
                ? new MeasuredOrbit.BodyConstants(f.Radius, f.GravParameter, period)
                : new MeasuredOrbit.BodyConstants(double.NaN, double.NaN, period);
        }

        // ------------------------------------------------------------------ synthetic conics

        internal sealed class Family
        {
            public string Name;
            public string Body;
            public OrbitSegment Seg;
        }

        private static OrbitSegment Seg(string body, double sma, double ecc, double incDeg,
            double lanDeg, double argPeDeg, double meanAnomalyRad, double epoch)
        {
            return new OrbitSegment
            {
                bodyName = body,
                semiMajorAxis = sma,
                eccentricity = ecc,
                inclination = incDeg,
                longitudeOfAscendingNode = lanDeg,
                argumentOfPeriapsis = argPeDeg,
                meanAnomalyAtEpoch = meanAnomalyRad,
                epoch = epoch,
                startUT = epoch - 1e6,
                endUT = epoch + 1e6,
            };
        }

        private static OrbitSegment FromApsides(string body, double peAltKm, double apAltKm, double incDeg,
            double meanAnomalyRad)
        {
            double r = RecordingOptimizer.StockBodyFacts(body).Radius;
            double rp = r + peAltKm * 1000.0, ra = r + apAltKm * 1000.0;
            return Seg(body, 0.5 * (rp + ra), (ra - rp) / (ra + rp), incDeg, 37.0, 21.0, meanAnomalyRad, Epoch);
        }

        // Far from UT 0, so the body has turned many times since.
        private const double Epoch = 4500000.0;

        internal static List<Family> Families()
        {
            return new List<Family>
            {
                new Family { Name = "kerbin-lko-80", Body = "Kerbin", Seg = FromApsides("Kerbin", 80, 82, 0.2, 1.0) },
                new Family { Name = "kerbin-80x1500", Body = "Kerbin", Seg = FromApsides("Kerbin", 80, 1500, 6.0, 0.4) },
                new Family { Name = "kerbin-incl-45", Body = "Kerbin", Seg = FromApsides("Kerbin", 100, 300, 45.0, 2.0) },
                new Family { Name = "kerbin-polar-90", Body = "Kerbin", Seg = FromApsides("Kerbin", 100, 300, 90.0, 4.0) },
                new Family { Name = "kerbin-retro-170", Body = "Kerbin", Seg = FromApsides("Kerbin", 100, 300, 170.0, 5.5) },
                // The review's worst case: a Minmus transfer (e = 0.97) read near its periapsis.
                new Family { Name = "minmus-transfer-pe", Body = "Kerbin", Seg = FromApsides("Kerbin", 80, 46400, 1.0, -0.0004) },
                new Family { Name = "mun-transfer-pe", Body = "Kerbin", Seg = FromApsides("Kerbin", 80, 11400, 0.5, -0.002) },
                new Family { Name = "mun-low-15", Body = "Mun", Seg = FromApsides("Mun", 15, 40, 5.0, 1.0) },
                new Family { Name = "minmus-low-20", Body = "Minmus", Seg = FromApsides("Minmus", 20, 35, 3.0, 2.5) },
                new Family { Name = "mun-escape-hyp", Body = "Mun", Seg = Seg("Mun", -766666.67, 1.3, 12.0, 80.0, 30.0, 0.05, Epoch) },
                new Family { Name = "duna-low-60", Body = "Duna", Seg = FromApsides("Duna", 60, 70, 2.0, 0.7) },
                new Family { Name = "eve-100x400", Body = "Eve", Seg = FromApsides("Eve", 100, 400, 10.0, 3.0) },
            };
        }

        // The body as the recorder sees it, with a non-zero initial rotation, which the
        // measurement drops (it moves the node only).
        private static BodyRotation Rotation(string body, double initialRotationDeg = 123.4)
        {
            RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(body);
            return new BodyRotation
            {
                BodyName = body,
                Radius = f.Radius,
                GravParameter = f.GravParameter,
                RotationPeriod = StockRotationPeriods[body],
                InitialRotationDeg = initialRotationDeg,
                Rotates = true,
            };
        }

        /// <summary>
        /// Body-fixed samples of <paramref name="seg"/> every <paramref name="step"/> seconds over
        /// <paramref name="span"/> from <paramref name="startUT"/>, as the recorder writes them:
        /// lat / lon / alt of the position's own instant. <paramref name="skew"/> moves every
        /// position's instant off its stamp (one physics frame between a point and its UT),
        /// <paramref name="endSkew"/> only the last one's; <paramref name="altNoise"/> moves each
        /// altitude by a fixed -1 / 0 / +1 pattern.
        /// </summary>
        internal static List<MeasuredOrbit.Sample> SampleConic(OrbitSegment seg, BodyRotation rot,
            double startUT, double span, double step,
            double altNoise = 0.0, double skew = 0.0, double endSkew = 0.0)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, rot.GravParameter, out TwoBodyOrbit orbit));
            var samples = new List<MeasuredOrbit.Sample>();
            int n = (int)Math.Round(span / step);
            for (int i = 0; i <= n; i++)
            {
                double ut = startUT + i * step;
                double posUT = ut + skew + (i == n ? endSkew : 0.0);
                Vector3d rel = orbit.GetPositionAtUT(posUT);
                Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(rel, rot, posUT,
                    out double lat, out double lon, out double alt));
                double pattern = (i % 3) - 1;
                samples.Add(new MeasuredOrbit.Sample(ut, lat, lon, alt + altNoise * pattern));
            }
            return samples;
        }

        internal static List<MeasuredOrbit.Sample> SampleConic(Family fam, double span, double step,
            double altNoise = 0.0, double skew = 0.0, double endSkew = 0.0)
            => SampleConic(fam.Seg, Rotation(fam.Body), Epoch, span, step, altNoise, skew, endSkew);

        internal struct Errors
        {
            public double Pe, Ap, PeRel, ApRel, Inc;
            public bool Within;
        }

        /// <summary>The measurement against known elements: apsis radii within the larger of
        /// 2 km and 0.5 %, inclination within 0.05 deg, and the same closed / open class.</summary>
        internal static Errors Compare(MeasuredOrbit.Elements m, OrbitSegment truth)
        {
            double a = truth.semiMajorAxis, e = truth.eccentricity;
            double pe = a * (1.0 - e);
            bool closed = e < 1.0 && a > 0.0;
            double ap = closed ? a * (1.0 + e) : double.PositiveInfinity;
            var err = new Errors
            {
                Pe = Math.Abs(m.PeriapsisRadius - pe),
                Inc = Math.Abs(m.InclinationDeg - truth.inclination),
            };
            err.PeRel = err.Pe / pe;
            if (closed)
            {
                err.Ap = m.Closed ? Math.Abs(m.ApoapsisRadius - ap) : double.PositiveInfinity;
                err.ApRel = err.Ap / ap;
            }
            err.Within = WithinApsis(err.Pe, pe) && (!closed || WithinApsis(err.Ap, ap))
                && closed == m.Closed && err.Inc <= InclinationToleranceDeg;
            return err;
        }

        internal static bool WithinApsis(double error, double radius)
            => error <= Math.Max(ApsisToleranceMeters, ApsisToleranceFraction * radius);

        private static string Row(string label, double span, Errors e)
            => string.Format(CultureInfo.InvariantCulture,
                "{0,-22} span={1,3:F0}s  pe={2,10:F1} m ({3:E2})  ap={4,12:F1} m ({5:E2})  inc={6:F5} deg  {7}",
                label, span, e.Pe, e.PeRel, e.Ap, e.ApRel, e.Inc, e.Within ? "ok" : "OUT");

        private static readonly double[] Spans = { 60.0, 120.0, 180.0, 300.0 };

        // Runs every family at every span through the pair solve; the refusal reasons a
        // family may answer with instead of a measurement are passed in.
        private void RunFamilies(string label, double altNoise, double skew, double endSkew,
            ICollection<string> allowedRefusals, bool assertGate = true)
        {
            int measured = 0, refused = 0;
            double worstApsis = 0, worstInc = 0;
            output.WriteLine("== " + label);
            foreach (Family fam in Families())
                foreach (double span in Spans)
                {
                    var samples = SampleConic(fam, span, 1.0, altNoise, skew, endSkew);
                    bool ok = MeasuredOrbit.TryMeasurePair(samples, 0, samples.Count - 1, Stock(fam.Body),
                        out MeasuredOrbit.Elements m, out string reason);
                    if (!ok)
                    {
                        refused++;
                        output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                            "{0,-22} span={1,3:F0}s  refused {2}", fam.Name, span, reason));
                        Assert.True(allowedRefusals != null && allowedRefusals.Contains(reason),
                            fam.Name + " span " + span + " refused: " + reason);
                        continue;
                    }
                    measured++;
                    Errors e = Compare(m, fam.Seg);
                    output.WriteLine(Row(fam.Name, span, e) + string.Format(CultureInfo.InvariantCulture,
                        "  halfArcs={0:E2}", m.HalfArcRelInvSma));
                    worstApsis = Math.Max(worstApsis, Math.Max(e.PeRel, double.IsNaN(e.ApRel) ? 0 : e.ApRel));
                    worstInc = Math.Max(worstInc, e.Inc);
                    if (assertGate) Assert.True(e.Within, label + ": " + Row(fam.Name, span, e));
                }
            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0}: measured={1} refused={2} worstApsisRel={3:E2} worstIncDeg={4:E2}",
                label, measured, refused, worstApsis, worstInc));
        }

        [Fact]
        public void Synthetic_ExactPositions_RecoverTheConic_AtEverySpan()
        {
            RunFamilies("exact", 0.0, 0.0, 0.0, null);
            foreach (Family fam in Families())
                foreach (double span in Spans)
                {
                    var samples = SampleConic(fam, span, 1.0);
                    Assert.True(MeasuredOrbit.TryMeasurePair(samples, 0, samples.Count - 1, Stock(fam.Body),
                        out MeasuredOrbit.Elements m, out _));
                    Errors e = Compare(m, fam.Seg);
                    Assert.True(e.Pe < 0.01, fam.Name + " exact pe off by " + e.Pe);
                    Assert.True(double.IsNaN(e.ApRel) || e.ApRel < 1e-8, fam.Name + " exact ap off by " + e.Ap);
                    Assert.True(e.Inc < 1e-6, fam.Name + " exact inc off by " + e.Inc);
                    Assert.Equal(fam.Seg.eccentricity, m.Eccentricity, 6);
                }
        }

        [Fact]
        public void Synthetic_AltitudeNoise_StaysInsideTheGate_AtEverySpan()
        {
            RunFamilies("altitude noise 5 m", 5.0, 0.0, 0.0, null);
        }

        [Fact]
        public void Synthetic_OneFrameSkewOnEveryPoint_StaysInsideTheGate_AtEverySpan()
        {
            RunFamilies("skew 0.02 s on every point", 0.0, 0.02, 0.0, null);
            RunFamilies("altitude noise 5 m + skew 0.02 s", 5.0, 0.02, 0.0, null);
        }

        [Fact]
        public void Synthetic_OneFrameSkewOnOneEnd_IsInsideTheGate_OrRefusedByTheHalfArcs()
        {
            // A skew on one point only bends the arc; the eccentric transfers near periapsis
            // (3 km/s) then fail the half-arc check, which is the safe answer.
            RunFamilies("skew 0.02 s on the last point", 0.0, 0.0, 0.02,
                new[] { MeasuredOrbit.RefuseHalfArcsDisagree });
        }

        [Fact]
        public void InitialRotation_IsDropped_TheElementsDoNotMove()
        {
            Family fam = Families().First(f => f.Name == "kerbin-incl-45");
            var a = SampleConic(fam.Seg, Rotation("Kerbin", 0.0), Epoch, 180, 2.0);
            var b = SampleConic(fam.Seg, Rotation("Kerbin", 271.0), Epoch, 180, 2.0);
            Assert.True(MeasuredOrbit.TryMeasurePair(a, 0, a.Count - 1, Stock("Kerbin"), out var ma, out _));
            Assert.True(MeasuredOrbit.TryMeasurePair(b, 0, b.Count - 1, Stock("Kerbin"), out var mb, out _));
            Assert.Equal(ma.SemiMajorAxis, mb.SemiMajorAxis, 3);
            Assert.Equal(ma.Eccentricity, mb.Eccentricity, 9);
            Assert.Equal(ma.InclinationDeg, mb.InclinationDeg, 9);
        }

        // ------------------------------------------------------------------ refusals

        [Theory]
        [InlineData(10.0)]
        [InlineData(20.0)]
        [InlineData(59.0)]
        public void ShortChord_IsRefused(double span)
        {
            // The first form of 4.8.1 read a 10 s chord: 336 km off at 10 s even on exact points.
            Family fam = Families().First(f => f.Name == "minmus-transfer-pe");
            var samples = SampleConic(fam, span, 1.0);
            Assert.False(MeasuredOrbit.TryMeasurePair(samples, 0, samples.Count - 1, Stock("Kerbin"),
                out _, out string reason));
            Assert.Equal(MeasuredOrbit.RefuseSpanTooShort, reason);
            Assert.False(MeasuredOrbit.TryMeasureCoast(samples, Epoch - 10, Epoch + span + 10, null,
                Stock("Kerbin"), out var coast));
            Assert.Equal(MeasuredOrbit.RefuseSpanTooShort, coast.LastRefusal);
        }

        [Fact]
        public void PairLongerThanTheMaximum_IsRefused()
        {
            Family fam = Families().First(f => f.Name == "kerbin-lko-80");
            var samples = SampleConic(fam, 301, 1.0);
            Assert.False(MeasuredOrbit.TryMeasurePair(samples, 0, samples.Count - 1, Stock("Kerbin"),
                out _, out string reason));
            Assert.Equal(MeasuredOrbit.RefuseSpanTooLong, reason);
        }

        [Fact]
        public void FarFromJool_TheFrameSpeedGuardRefuses()
        {
            // 585,000 km from Jool the body-fixed frame moves at about 103 km/s.
            var jool = Stock("Jool");
            double r = 585000000.0;
            double frameSpeed = 2 * Math.PI * r / jool.RotationPeriod;
            Assert.InRange(frameSpeed, 100000.0, 105000.0);
            Assert.True(MeasuredOrbit.FrameSpeedGuardRefuses(r, 300.0, jool));

            OrbitSegment seg = Seg("Jool", 6.0e8, 0.05, 1.0, 10.0, 20.0, 0.3, Epoch);
            var samples = SampleConic(seg, Rotation("Jool"), Epoch, 300, 5.0);
            Assert.False(MeasuredOrbit.TryMeasurePair(samples, 0, samples.Count - 1, jool, out _, out string reason));
            Assert.Equal(MeasuredOrbit.RefuseFrameSpeed, reason);
        }

        [Fact]
        public void LowKerbinOrbit_TheFrameSpeedGuardPasses_WithTheDesignsNumbers()
        {
            // 4.8.1: low Kerbin orbit, 120 s baseline, 0.17 m/s against 2.3 m/s.
            var kerbin = Stock("Kerbin");
            double r = 680000.0;
            double lhs = 2 * Math.PI * r / kerbin.RotationPeriod * MeasuredOrbit.TimeStampSkewSeconds / 120.0;
            double rhs = MeasuredOrbit.FrameSpeedFraction * Math.Sqrt(kerbin.GravParameter / r);
            Assert.InRange(lhs, 0.16, 0.18);
            Assert.InRange(rhs, 2.2, 2.4);
            Assert.False(MeasuredOrbit.FrameSpeedGuardRefuses(r, 120.0, kerbin));
            // High in Kerbin's SOI the same guard bites.
            Assert.True(MeasuredOrbit.FrameSpeedGuardRefuses(40000000.0, 300.0, kerbin));
        }

        [Fact]
        public void PointUnderTheSurface_IsRefused()
        {
            Family fam = Families().First(f => f.Name == "kerbin-lko-80");
            var samples = SampleConic(fam, 120, 1.0);
            var s = samples[40];
            samples[40] = new MeasuredOrbit.Sample(s.UT, s.LatDeg, s.LonDeg, -5.0);
            Assert.False(MeasuredOrbit.TryMeasurePair(samples, 0, samples.Count - 1, Stock("Kerbin"), out _, out string reason));
            Assert.Equal(MeasuredOrbit.RefuseUnderSurface, reason);
        }

        [Fact]
        public void UnknownBodyOrRotation_IsRefused()
        {
            Family fam = Families().First(f => f.Name == "kerbin-lko-80");
            var samples = SampleConic(fam, 120, 1.0);
            var noRotation = new MeasuredOrbit.BodyConstants(600000, 3.5316e12, double.NaN);
            Assert.False(MeasuredOrbit.TryMeasurePair(samples, 0, samples.Count - 1, noRotation, out _, out string r1));
            Assert.Equal(MeasuredOrbit.RefuseRotationUnknown, r1);
            var zeroRotation = new MeasuredOrbit.BodyConstants(600000, 3.5316e12, 0.0);
            Assert.False(MeasuredOrbit.TryMeasureCoast(samples, Epoch - 5, Epoch + 125, null, zeroRotation, out var c));
            Assert.Equal(MeasuredOrbit.RefuseRotationUnknown, c.LastRefusal);
            Assert.Equal(MeasuredOrbit.RefuseRotationUnknown, c.FirstRefusal);
            var noBody = Stock("NotABody");
            Assert.False(MeasuredOrbit.TryMeasurePair(samples, 0, samples.Count - 1, noBody, out _, out string r2));
            Assert.Equal(MeasuredOrbit.RefuseBodyUnknown, r2);
        }

        [Fact]
        public void HalfARevolutionOrMore_IsRefused()
        {
            // A small dense body whose low orbit takes 400 s: 300 s sweep 270 degrees, which the
            // short-way solve between the two ends would read as 90.
            const double radius = 1000.0, r = 1100.0, period = 400.0;
            double mu = 4 * Math.PI * Math.PI * r * r * r / (period * period);
            var rot = new BodyRotation
            {
                BodyName = "Tiny", Radius = radius, GravParameter = mu, RotationPeriod = 100000.0,
                InitialRotationDeg = 0.0, Rotates = true,
            };
            var body = new MeasuredOrbit.BodyConstants(radius, mu, 100000.0);
            OrbitSegment seg = Seg("Tiny", r, 0.0, 10.0, 0.0, 0.0, 0.0, Epoch);
            var samples = SampleConic(seg, rot, Epoch, 300, 5.0);
            Assert.False(MeasuredOrbit.TryMeasurePair(samples, 0, samples.Count - 1, body, out _, out string reason));
            Assert.Equal(MeasuredOrbit.RefuseTransferAngle, reason);
            // A quarter of the way round is fine.
            var shortArc = SampleConic(seg, rot, Epoch, 100, 5.0);
            Assert.True(MeasuredOrbit.TryMeasurePair(shortArc, 0, shortArc.Count - 1, body, out var m, out string why), why);
            Assert.Equal(r, m.SemiMajorAxis, 3);
        }

        [Fact]
        public void AFiringInTheMiddle_FailsTheHalfArcCheck()
        {
            // The second half comes from another orbit: the coast was not thrust-free.
            Family before = Families().First(f => f.Name == "kerbin-80x1500");
            OrbitSegment after = before.Seg;
            after.semiMajorAxis *= 1.03;
            var first = SampleConic(before, 200, 2.0);
            var second = SampleConic(after, Rotation("Kerbin"), Epoch, 200, 2.0);
            var mixed = new List<MeasuredOrbit.Sample>();
            for (int i = 0; i < first.Count; i++) mixed.Add(i <= first.Count / 2 ? first[i] : second[i]);
            Assert.False(MeasuredOrbit.TryMeasurePair(mixed, 0, mixed.Count - 1, Stock("Kerbin"), out var m, out string reason));
            Assert.Equal(MeasuredOrbit.RefuseHalfArcsDisagree, reason);
        }

        [Fact]
        public void NoPointFarFromBothEnds_SkipsTheHalfArcCheck()
        {
            Family fam = Families().First(f => f.Name == "kerbin-lko-80");
            var samples = SampleConic(fam, 120, 1.0);
            var ends = new List<MeasuredOrbit.Sample> { samples[0], samples[10], samples[110], samples[120] };
            Assert.True(MeasuredOrbit.TryMeasurePair(ends, 0, ends.Count - 1, Stock("Kerbin"), out var m, out _));
            Assert.True(double.IsNaN(m.HalfArcRelInvSma));
            Assert.True(MeasuredOrbit.TryMeasurePair(samples, 0, samples.Count - 1, Stock("Kerbin"), out var full, out _));
            Assert.Equal(Epoch + 60.0, full.MidUT, 6);
            Assert.False(double.IsNaN(full.HalfArcRelInvSma));
        }

        // ------------------------------------------------------------------ the pair rules

        [Fact]
        public void Usable_KeepsClearOfTheEndsAndTheEvents_AndDeduplicatesByUT()
        {
            var pts = new List<MeasuredOrbit.Sample>();
            for (int t = 0; t <= 100; t++) pts.Add(new MeasuredOrbit.Sample(1000 + t, 0, t, 80000));
            // A duplicate UT from a later piece wins.
            pts.Add(new MeasuredOrbit.Sample(1050, 1, 99, 80001));
            var usable = MeasuredOrbit.SelectUsable(pts, 1000, 1100, new[] { 1030.0 });
            Assert.Equal(1002, usable.First().UT);
            Assert.Equal(1098, usable.Last().UT);
            Assert.DoesNotContain(usable, s => Math.Abs(s.UT - 1030) < 2.0);
            Assert.Contains(usable, s => s.UT == 1028);
            Assert.Contains(usable, s => s.UT == 1032);
            Assert.Single(usable, s => s.UT == 1050);
            Assert.Equal(80001, usable.Single(s => s.UT == 1050).AltM);
            for (int i = 1; i < usable.Count; i++) Assert.True(usable[i].UT > usable[i - 1].UT);
        }

        [Fact]
        public void Usable_SortedInput_TakesTheLinearPath_LaterDuplicateWins()
        {
            var pts = new List<MeasuredOrbit.Sample>();
            for (int t = 0; t <= 100; t++)
            {
                pts.Add(new MeasuredOrbit.Sample(1000 + t, 0, t, 80000));
                if (t == 50) pts.Add(new MeasuredOrbit.Sample(1050, 1, 99, 80001));
            }
            var usable = MeasuredOrbit.SelectUsable(pts, 1000, 1100, null);
            Assert.Equal(97, usable.Count);
            Assert.Equal(80001, usable.Single(s => s.UT == 1050).AltM);
            for (int i = 1; i < usable.Count; i++) Assert.True(usable[i].UT > usable[i - 1].UT);
        }

        [Fact]
        public void Pairs_OverSixHundredSeconds_LastPairTooShort_TheFirstPairIsStillTried()
        {
            // Usable from 0 to 300 s, then two points 30 s apart after a gap: the span is over
            // 600 s, the last pair (650 / 680) is under 60 s and dropped, the first pair stays.
            var usable = new List<MeasuredOrbit.Sample>();
            for (int t = 0; t <= 300; t += 5) usable.Add(new MeasuredOrbit.Sample(t, 0, 0, 0));
            usable.Add(new MeasuredOrbit.Sample(650, 0, 0, 0));
            usable.Add(new MeasuredOrbit.Sample(680, 0, 0, 0));
            Assert.True(MeasuredOrbit.TrySelectPairs(usable, out int lf, out int lt,
                out bool two, out int ff, out int ft, out string reason));
            Assert.Null(reason);
            Assert.True(two);
            Assert.Equal(-1, lf);
            Assert.Equal(-1, lt);
            Assert.Equal(0, usable[ff].UT);
            Assert.Equal(300, usable[ft].UT);
        }

        [Fact]
        public void Pairs_OverSixHundredSeconds_BothPairsTooShort_AreRefused()
        {
            var usable = new List<MeasuredOrbit.Sample>
            {
                new MeasuredOrbit.Sample(0, 0, 0, 0), new MeasuredOrbit.Sample(30, 0, 0, 0),
                new MeasuredOrbit.Sample(650, 0, 0, 0), new MeasuredOrbit.Sample(680, 0, 0, 0),
            };
            Assert.False(MeasuredOrbit.TrySelectPairs(usable, out _, out _, out _, out _, out _, out string reason));
            Assert.Equal(MeasuredOrbit.RefuseSpanTooShort, reason);
        }

        [Fact]
        public void Coast_LastPairTooShort_FirstSlotMeasured_LastSlotRefused()
        {
            Family fam = Families().First(f => f.Name == "kerbin-80x1500");
            var all = SampleConic(fam, 900, 3.0);
            // Keep the first 320 s and the last 40 s: span over 600 s, last pair under 60 s.
            var samples = all.Where(p => p.UT <= Epoch + 320 || p.UT >= Epoch + 860).ToList();
            Assert.True(MeasuredOrbit.TryMeasureCoast(samples, Epoch, Epoch + 900, null, Stock("Kerbin"), out var coast));
            Assert.True(coast.TwoPairs);
            Assert.True(coast.HasFirst);
            Assert.False(coast.HasLast);
            Assert.Equal(MeasuredOrbit.RefuseSpanTooShort, coast.LastRefusal);
            Assert.True(Compare(coast.First, fam.Seg).Within);
        }

        [Fact]
        public void Pairs_OneCoastUpTo600s_LastPointAndEarliestWithin300()
        {
            var usable = new List<MeasuredOrbit.Sample>();
            for (int t = 0; t <= 400; t += 4) usable.Add(new MeasuredOrbit.Sample(t, 0, 0, 0));
            Assert.True(MeasuredOrbit.TrySelectPairs(usable, out int lf, out int lt,
                out bool two, out _, out _, out _));
            Assert.False(two);
            Assert.Equal(400, usable[lt].UT);
            Assert.Equal(100, usable[lf].UT);
        }

        [Fact]
        public void Pairs_OverSixHundredSeconds_ASecondPairFromTheStart()
        {
            var usable = new List<MeasuredOrbit.Sample>();
            for (int t = 0; t <= 900; t += 7) usable.Add(new MeasuredOrbit.Sample(t, 0, 0, 0));
            Assert.True(MeasuredOrbit.TrySelectPairs(usable, out int lf, out int lt,
                out bool two, out int ff, out int ft, out _));
            Assert.True(two);
            Assert.Equal(usable.Last().UT, usable[lt].UT);
            Assert.True(usable[lt].UT - usable[lf].UT <= 300);
            Assert.True(usable[lt].UT - usable[lf - 1].UT > 300);
            Assert.Equal(0, usable[ff].UT);
            Assert.True(usable[ft].UT <= 300 && usable[ft + 1].UT > 300);
        }

        [Fact]
        public void Pairs_UnderSixtySeconds_AreRefused()
        {
            var usable = new List<MeasuredOrbit.Sample>();
            for (int t = 0; t <= 50; t += 5) usable.Add(new MeasuredOrbit.Sample(t, 0, 0, 0));
            Assert.False(MeasuredOrbit.TrySelectPairs(usable, out _, out _, out _, out _, out _, out string reason));
            Assert.Equal(MeasuredOrbit.RefuseSpanTooShort, reason);
        }

        [Fact]
        public void Coast_LongerThan600s_FillsBothSlots_EachMatchingTheConic()
        {
            Family fam = Families().First(f => f.Name == "kerbin-80x1500");
            var samples = SampleConic(fam, 900, 3.0);
            Assert.True(MeasuredOrbit.TryMeasureCoast(samples, Epoch, Epoch + 900, new[] { Epoch + 450.0 },
                Stock("Kerbin"), out var coast));
            Assert.True(coast.TwoPairs);
            Assert.True(coast.HasFirst && coast.HasLast);
            // Usable points start at Epoch + 3 and end at Epoch + 897 (2 s clear of the ends).
            Assert.Equal(Epoch + 3, coast.First.StartUT, 6);
            Assert.Equal(Epoch + 303, coast.First.EndUT, 6);
            Assert.Equal(Epoch + 897, coast.Last.EndUT, 6);
            Assert.Equal(Epoch + 597, coast.Last.StartUT, 6);
            Assert.True(Compare(coast.First, fam.Seg).Within);
            Assert.True(Compare(coast.Last, fam.Seg).Within);
        }

        [Fact]
        public void Coast_UpTo600s_OneMeasurementServesBothSlots()
        {
            Family fam = Families().First(f => f.Name == "mun-low-15");
            var samples = SampleConic(fam, 400, 2.0);
            Assert.True(MeasuredOrbit.TryMeasureCoast(samples, Epoch, Epoch + 400, null, Stock("Mun"), out var coast));
            Assert.False(coast.TwoPairs);
            Assert.True(coast.HasFirst && coast.HasLast);
            Assert.Equal(coast.Last.SemiMajorAxis, coast.First.SemiMajorAxis);
            Assert.Equal(Epoch + 398, coast.Last.EndUT, 6);
            Assert.Equal(Epoch + 98, coast.Last.StartUT, 6);
            Assert.True(Compare(coast.Last, fam.Seg).Within);
        }

        [Fact]
        public void Coast_EventsEatTheSpan_IsRefusedAsTooShort()
        {
            Family fam = Families().First(f => f.Name == "kerbin-lko-80");
            var samples = SampleConic(fam, 120, 1.0);
            // A tap every 3 s from 50 s on leaves no usable point after the first 48 s.
            var events = new List<double>();
            for (double t = 50; t <= 120; t += 3) events.Add(Epoch + t);
            Assert.False(MeasuredOrbit.TryMeasureCoast(samples, Epoch, Epoch + 120, events, Stock("Kerbin"), out var coast));
            Assert.Equal(MeasuredOrbit.RefuseSpanTooShort, coast.LastRefusal);
        }

        // ------------------------------------------------------------------ firing spans

        private static PartEvent Ev(double ut, PartEventType type, uint pid = 7, int midx = 0, float value = 0f)
            => new PartEvent { ut = ut, eventType = type, partPersistentId = pid, moduleIndex = midx, value = value };

        private static List<MeasuredOrbit.Sample> EverySecond(double t0, double t1)
        {
            var pts = new List<MeasuredOrbit.Sample>();
            for (double t = t0; t <= t1 + 1e-9; t += 1.0) pts.Add(new MeasuredOrbit.Sample(t, 0, t * 0.01, 80000));
            return pts;
        }

        private static List<double> UTs(params PartEvent[] events) => events.Select(e => e.ut).ToList();

        // catches: a steady RCS firing measured as coast between its events (todo
        // MEASURED-ORBIT-COUNTS-STEADY-RCS-BURN): only the points within 2 s of an event were
        // dropped, so the middle of a 40 s firing at one power was used.
        [Fact]
        public void SteadyRcsSpan_EveryPointInsideIsDropped_NotOnlyNearItsEvents()
        {
            var events = new[]
            {
                Ev(1020, PartEventType.RCSActivated, value: 0.05f),
                Ev(1060, PartEventType.RCSStopped),
            };
            var spans = MeasuredOrbit.BuildFiringSpans(events);
            Assert.Single(spans);
            Assert.Equal(1020.0, spans[0].StartUT);
            Assert.Equal(1060.0, spans[0].EndUT);

            var old = MeasuredOrbit.SelectUsable(EverySecond(1000, 1100), 1000, 1100, UTs(events));
            Assert.Contains(old, s => s.UT == 1040);
            var usable = MeasuredOrbit.SelectUsable(EverySecond(1000, 1100), 1000, 1100, UTs(events), spans);
            // The 2 s event clearance is strict: a point exactly 2 s from an event stays.
            Assert.DoesNotContain(usable, s => s.UT > 1018 && s.UT < 1062);
            Assert.Contains(usable, s => s.UT == 1018);
            Assert.Contains(usable, s => s.UT == 1062);
        }

        // catches: an engine span read from the RCS events only, or an ignition at zero throttle
        // taken as firing (it pushes nothing until the throttle opens).
        [Fact]
        public void EngineSpan_IgnitionOrPositiveThrottleToShutdownOrZeroThrottle()
        {
            var events = new[]
            {
                Ev(1010, PartEventType.EngineIgnited, pid: 3, value: 0f),
                Ev(1020, PartEventType.EngineThrottle, pid: 3, value: 0.7f),
                Ev(1030, PartEventType.EngineThrottle, pid: 3, value: 0.4f),
                Ev(1040, PartEventType.EngineThrottle, pid: 3, value: 0f),
                Ev(1060, PartEventType.EngineIgnited, pid: 3, value: 1f),
                Ev(1080, PartEventType.EngineShutdown, pid: 3),
            };
            var spans = MeasuredOrbit.BuildFiringSpans(events);
            Assert.Equal(new[] { 1020.0, 1060.0 }, spans.Select(s => s.StartUT));
            Assert.Equal(new[] { 1040.0, 1080.0 }, spans.Select(s => s.EndUT));

            var usable = MeasuredOrbit.SelectUsable(EverySecond(1000, 1100), 1000, 1100, UTs(events), spans);
            Assert.Contains(usable, s => s.UT == 1015);
            Assert.DoesNotContain(usable, s => s.UT > 1018 && s.UT < 1042);
            Assert.Contains(usable, s => s.UT == 1050);
            Assert.DoesNotContain(usable, s => s.UT > 1058 && s.UT < 1082);
        }

        // catches: spans keyed by part alone (an engine's shutdown closing the RCS module on the
        // same part and index, or one part's stop closing another's), or overlapping spans not
        // read as one stretch.
        [Fact]
        public void OverlappingSpans_AcrossPartsAndKinds_DropTheirUnion()
        {
            var events = new[]
            {
                Ev(1010, PartEventType.RCSActivated, pid: 1, value: 0.1f),
                Ev(1015, PartEventType.EngineIgnited, pid: 1, value: 1f),
                Ev(1025, PartEventType.RCSActivated, pid: 2, value: 0.1f),
                Ev(1030, PartEventType.RCSActivated, pid: 1, midx: 1, value: 0.1f),
                Ev(1035, PartEventType.EngineShutdown, pid: 1),
                Ev(1040, PartEventType.RCSStopped, pid: 1),
                Ev(1050, PartEventType.RCSThrottle, pid: 1, midx: 1, value: 0f),
                Ev(1070, PartEventType.RCSStopped, pid: 2),
            };
            var spans = MeasuredOrbit.BuildFiringSpans(events);
            Assert.Equal(4, spans.Count);
            Assert.Contains(spans, s => s.StartUT == 1010 && s.EndUT == 1040);
            Assert.Contains(spans, s => s.StartUT == 1015 && s.EndUT == 1035);
            Assert.Contains(spans, s => s.StartUT == 1025 && s.EndUT == 1070);
            Assert.Contains(spans, s => s.StartUT == 1030 && s.EndUT == 1050);

            var usable = MeasuredOrbit.SelectUsable(EverySecond(1000, 1100), 1000, 1100, UTs(events), spans);
            Assert.DoesNotContain(usable, s => s.UT > 1008 && s.UT < 1072);
            Assert.Contains(usable, s => s.UT == 1008);
            Assert.Contains(usable, s => s.UT == 1072);
        }

        // catches: a firing with no stop event dropped (its middle measured as coast again), or
        // read as firing to the end of the line: a part that leaves the vessel while firing gets
        // no stop event (FlightRecorder.PruneDepartedTrackingKeys), and every coast after it
        // would be lost.
        [Fact]
        public void SpanWithNoStopEvent_EndsAtItsLastEvent()
        {
            var events = new[]
            {
                Ev(1030, PartEventType.RCSActivated, value: 0.2f),
                Ev(1060, PartEventType.RCSThrottle, value: 0.013f),
            };
            var spans = MeasuredOrbit.BuildFiringSpans(events);
            Assert.Single(spans);
            Assert.Equal(1030.0, spans[0].StartUT);
            Assert.Equal(1060.0, spans[0].EndUT);

            var usable = MeasuredOrbit.SelectUsable(EverySecond(1000, 1100), 1000, 1100, UTs(events), spans);
            Assert.DoesNotContain(usable, s => s.UT > 1028 && s.UT < 1062);
            Assert.Contains(usable, s => s.UT == 1062);
            Assert.Equal(1098, usable.Last().UT);
        }

        // catches: an older recording's RCS events read as firing spans. Its RCSActivated came at
        // power 0 when the RCS action group went on, and its RCSThrottle powers moved in 0.05
        // steps with no event when the power fell to nothing (fixture mun-landing-recorded's
        // pod: activated at 0, 0.424 down to 0.013, silent for 1,350 s, never stopped), so a span
        // opened by either would cover the deorbit fall the profile measures. Only an
        // RCSActivated with power opens an RCS span; the current recorder writes RCSThrottle only
        // inside one.
        [Fact]
        public void OlderRecordingsRcsToggle_OpensNoSpan_OnlyAnActivationWithPowerDoes()
        {
            var old = new[]
            {
                Ev(1010, PartEventType.RCSActivated, value: 0f),
                Ev(1050, PartEventType.RCSThrottle, value: 0.4f),
                Ev(1051, PartEventType.RCSThrottle, value: 0.013f),
                Ev(1090, PartEventType.RCSThrottle, value: 0.07f),
            };
            Assert.Empty(MeasuredOrbit.BuildFiringSpans(old));

            var current = new[]
            {
                Ev(1010, PartEventType.RCSActivated, value: 0.4f),
                Ev(1030, PartEventType.RCSThrottle, value: 0.013f),
                Ev(1060, PartEventType.RCSStopped),
            };
            var spans = MeasuredOrbit.BuildFiringSpans(current);
            Assert.Single(spans);
            Assert.Equal(1010.0, spans[0].StartUT);
            Assert.Equal(1060.0, spans[0].EndUT);
        }

        // catches: an optimizer cut read as firing. RecordingOptimizer.BuildTransientStateSeeds
        // writes the activation of every module left on again at each cut, so a stage dropped
        // while burning (no shutdown is ever written) spanned from its ignition to the line's
        // last cut, and an older recording's silent RCS opened a span at the cut. A real firing
        // across a cut still runs to its stop, and a stopped module opens again.
        [Fact]
        public void ActivationOfAModuleLeftOn_OnlyRestatesIt()
        {
            var events = new[]
            {
                // The dropped stage: one real event, then the seeds of two cuts.
                Ev(1001, PartEventType.EngineIgnited, pid: 1, value: 1f),
                Ev(1200, PartEventType.EngineIgnited, pid: 1, value: 1f),
                Ev(1900, PartEventType.EngineIgnited, pid: 1, value: 1f),
                // The older recorder's RCS toggle, then a cut.
                Ev(1010, PartEventType.RCSActivated, pid: 2, value: 0f),
                Ev(1050, PartEventType.RCSThrottle, pid: 2, value: 0.013f),
                Ev(1200, PartEventType.RCSActivated, pid: 2, value: 0.013f),
                Ev(1900, PartEventType.RCSActivated, pid: 2, value: 0.013f),
                // Burning across the first cut, stopped, lit again.
                Ev(1190, PartEventType.EngineIgnited, pid: 3, value: 1f),
                Ev(1200, PartEventType.EngineIgnited, pid: 3, value: 1f),
                Ev(1220, PartEventType.EngineShutdown, pid: 3),
                Ev(1300, PartEventType.EngineIgnited, pid: 3, value: 1f),
                Ev(1310, PartEventType.EngineThrottle, pid: 3, value: 0f),
                Ev(1320, PartEventType.EngineThrottle, pid: 3, value: 0.5f),
                Ev(1330, PartEventType.EngineShutdown, pid: 3),
            };
            Assert.Equal(new[] { "1001-1001", "1190-1220", "1300-1310", "1320-1330" },
                MeasuredOrbit.BuildFiringSpans(events).Select(s => string.Format(
                    CultureInfo.InvariantCulture, "{0:F0}-{1:F0}", s.StartUT, s.EndUT)));
        }

        // catches: a stop with no start opening a span, a positive RCS throttle opening one or
        // moving a firing's start, a non-thrust event read, or the input taken in list order
        // instead of UT order (ties keep the order given: an activation and a stop at one UT make
        // a span of no length).
        [Fact]
        public void BuildFiringSpans_StartsOnlyOnFiring_ReadsInUtOrder()
        {
            var events = new[]
            {
                Ev(1090, PartEventType.RCSStopped, pid: 5),
                Ev(1005, PartEventType.RCSStopped, pid: 4),
                Ev(1080, PartEventType.RCSThrottle, pid: 5, value: 0.2f),
                Ev(1020, PartEventType.RCSActivated, pid: 6, value: 0.1f),
                Ev(1020, PartEventType.RCSStopped, pid: 6),
                Ev(1081, PartEventType.RCSActivated, pid: 5, value: 0.2f),
                Ev(1010, PartEventType.LightOn, pid: 5),
                Ev(1030, PartEventType.RCSNozzles, pid: 5, value: 3f),
            };
            var spans = MeasuredOrbit.BuildFiringSpans(events);
            Assert.Equal(2, spans.Count);
            Assert.Equal(1020.0, spans[0].StartUT);
            Assert.Equal(1020.0, spans[0].EndUT);
            Assert.Equal(1081.0, spans[1].StartUT);
            Assert.Equal(1090.0, spans[1].EndUT);
            Assert.Empty(MeasuredOrbit.BuildFiringSpans(null));
        }

        // catches: the span spared to the measurement (the old path with events only): the
        // burning points (moved 1 degree along the track here, about 12 km) put the consistency
        // midpoint off the conic, so the half arcs disagree and the pair is refused; with the
        // span dropped, the clean points around it measure the conic.
        [Fact]
        public void Coast_BurningMiddleInsideASpan_IsMeasuredFromTheCleanPointsOnly()
        {
            Family fam = Families().First(f => f.Name == "kerbin-lko-80");
            var samples = SampleConic(fam, 300, 10.0)
                .Select(s => s.UT > Epoch + 100 && s.UT < Epoch + 200
                    ? new MeasuredOrbit.Sample(s.UT, s.LatDeg, s.LonDeg + 1.0, s.AltM) : s)
                .ToList();
            var events = new[]
            {
                Ev(Epoch + 100, PartEventType.RCSActivated, value: 0.05f),
                Ev(Epoch + 200, PartEventType.RCSStopped),
            };

            Assert.False(MeasuredOrbit.TryMeasureCoast(samples, Epoch, Epoch + 300, UTs(events),
                Stock("Kerbin"), out var old));
            Assert.Equal(MeasuredOrbit.RefuseHalfArcsDisagree, old.LastRefusal);

            Assert.True(MeasuredOrbit.TryMeasureCoast(samples, Epoch, Epoch + 300, UTs(events),
                Stock("Kerbin"), out var coast, MeasuredOrbit.BuildFiringSpans(events)));
            Assert.True(Compare(coast.Last, fam.Seg).Within);
            Assert.False(coast.Last.MidUT > Epoch + 100 && coast.Last.MidUT < Epoch + 200);
        }

        // Two orbits joined by a firing from burnStart to burnEnd: the points before it lie on
        // the first conic, the points after it on the second.
        private static bool MeasureAcrossAFiring(double length, double burnStart, double burnEnd, bool engine,
            out MeasuredOrbit.CoastMeasurement coast, out OrbitSegment before, out OrbitSegment after)
        {
            Family fam = Families().First(f => f.Name == "kerbin-lko-80");
            before = fam.Seg;
            after = fam.Seg;
            after.semiMajorAxis *= 1.05;
            var raised = new Family { Name = "raised", Body = fam.Body, Seg = after };
            var samples = SampleConic(fam, length, 10.0).Where(s => s.UT <= Epoch + burnStart)
                .Concat(SampleConic(raised, length, 10.0).Where(s => s.UT > Epoch + burnStart)).ToList();
            var events = engine
                ? new[] { Ev(Epoch + burnStart, PartEventType.EngineIgnited, value: 1f), Ev(Epoch + burnEnd, PartEventType.EngineShutdown) }
                : new[] { Ev(Epoch + burnStart, PartEventType.RCSActivated, value: 1f), Ev(Epoch + burnEnd, PartEventType.RCSStopped) };
            return MeasuredOrbit.TryMeasureCoast(samples, Epoch, Epoch + length, UTs(events),
                Stock("Kerbin"), out coast, MeasuredOrbit.BuildFiringSpans(events));
        }

        // catches (todo MEASURED-COAST-HOLDS-A-FIRING): a firing right after the coast begins
        // leaves no room to measure the orbit before it, and the orbit after it was given as the
        // coast's start orbit. The mirror: a firing right before the coast ends.
        [Theory]
        [InlineData(10.0, 60.0, true)]
        [InlineData(340.0, 390.0, false)]
        public void Coast_FiringNearOneEnd_ThatSideIsUnknownAndTheOtherMeasured(double from, double to, bool atStart)
        {
            Assert.True(MeasureAcrossAFiring(400, from, to, false, out var coast, out var before, out var after));
            Assert.Equal(!atStart, coast.HasFirst);
            Assert.Equal(atStart, coast.HasLast);
            Assert.True(coast.CutByFiring);
            Assert.Equal(MeasuredOrbit.RefuseAcrossFiring, atStart ? coast.FirstRefusal : coast.LastRefusal);
            Assert.True(atStart ? Compare(coast.Last, after).Within : Compare(coast.First, before).Within);
        }

        // catches: one pair read for the whole coast, or the two sides swapped.
        [Fact]
        public void Coast_FiringInTheMiddle_EachSideReadsItsOwnOrbit()
        {
            Assert.True(MeasureAcrossAFiring(400, 180, 220, false, out var coast, out var before, out var after));
            Assert.True(coast.HasFirst && coast.HasLast && coast.TwoPairs && coast.CutByFiring);
            Assert.True(Compare(coast.First, before).Within, "start orbit");
            Assert.True(Compare(coast.Last, after).Within, "end orbit");
        }

        // A short tap 3 s into the coast leaves no point before it, so the pair of the whole coast
        // starts after it. RCS taps worth at most MaxTapSecondsBesidePair at full power do not make that pair the far
        // side of a burn; a longer firing or an engine does.
        [Theory]
        [InlineData(4.0, 0.3f, false, true)]
        [InlineData(4.0, 1f, false, false)]
        [InlineData(20.0, 0.02f, false, true)]
        [InlineData(4.0, 0.3f, true, false)]
        public void Coast_FiringBetweenItsStartAndThePair_OnlyAnRcsTapIsPassedOver(
            double seconds, float power, bool engine, bool measured)
        {
            Family fam = Families().First(f => f.Name == "kerbin-lko-80");
            var events = engine
                ? new[] { Ev(Epoch + 3, PartEventType.EngineIgnited, value: power), Ev(Epoch + 3 + seconds, PartEventType.EngineShutdown) }
                : new[] { Ev(Epoch + 3, PartEventType.RCSActivated, value: power), Ev(Epoch + 3 + seconds, PartEventType.RCSStopped) };
            Assert.True(MeasuredOrbit.TryMeasureCoast(SampleConic(fam, 300, 5.0), Epoch, Epoch + 300, UTs(events),
                Stock("Kerbin"), out var coast, MeasuredOrbit.BuildFiringSpans(events)));
            Assert.True(coast.HasLast);
            Assert.Equal(measured, coast.HasFirst);
            if (measured) Assert.True(Compare(coast.First, fam.Seg).Within);
            else Assert.Equal(MeasuredOrbit.RefuseAcrossFiring, coast.FirstRefusal);
        }

        // catches: a coast with taps all along it (a docking approach) losing its orbit because no
        // stretch between two taps is long enough. The pair across them passes its half-arc check.
        [Fact]
        public void Coast_TapsAllAlong_StillMeasuredAcrossThem()
        {
            Family fam = Families().First(f => f.Name == "kerbin-lko-80");
            var events = new List<PartEvent>();
            for (double t = 40; t < 300; t += 40)
            {
                events.Add(Ev(Epoch + t, PartEventType.RCSActivated, value: 0.05f));
                events.Add(Ev(Epoch + t + 2, PartEventType.RCSStopped));
            }
            Assert.True(MeasuredOrbit.TryMeasureCoast(SampleConic(fam, 300, 5.0), Epoch, Epoch + 300,
                events.Select(e => e.ut).ToList(), Stock("Kerbin"), out var coast, MeasuredOrbit.BuildFiringSpans(events)));
            Assert.True(coast.HasFirst && coast.HasLast);
            Assert.True(Compare(coast.First, fam.Seg).Within);
        }

        // catches: a firing under way at the coast's own start or end read as cutting it.
        [Fact]
        public void Coast_FiringAcrossItsStart_StillOneOrbitForBothSides()
        {
            Family fam = Families().First(f => f.Name == "kerbin-lko-80");
            var events = new[] { Ev(Epoch - 20, PartEventType.RCSActivated, value: 0.05f), Ev(Epoch + 20, PartEventType.RCSStopped) };
            Assert.True(MeasuredOrbit.TryMeasureCoast(SampleConic(fam, 300, 5.0), Epoch, Epoch + 300, UTs(events),
                Stock("Kerbin"), out var coast, MeasuredOrbit.BuildFiringSpans(events)));
            Assert.True(coast.HasFirst && coast.HasLast);
            Assert.Equal(coast.First.StartUT, coast.Last.StartUT);
        }

        // catches (fixture, todo MEASURED-ORBIT-COUNTS-STEADY-RCS-BURN): the tug of
        // station-phasing-recorded undocks from Station A and coasts, then fires its RCS for its
        // first transfer burn (UT 3023.85 to 3066.11). Its coast's pair used to run into that
        // burn; with the span dropped, the pair reads the orbit before it, which must be Station
        // A's (the orbit the tug undocked into): periapsis within 1 km of the station's terminal
        // orbit (1.8 km off before the fix), the semi-major axis within 0.05 %.
        [Fact]
        public void Fixture_TugBeforeItsFirstRcsBurn_ReadsTheOrbitOfTheStationItLeft()
        {
            string saveDir = OptimizerRepeatPassSweepTests.FixtureSaveDirs()
                .Single(d => System.IO.Path.GetFileName(d) == "station-phasing-recorded");
            try
            {
                OptimizerRepeatPassSweepTests.Reset();
                Assert.True(OptimizerRepeatPassSweepTests.LoadFixture(saveDir) > 0);
                Recording tug = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == "bb1348c6f8c54dc48471d47b4fe550af");
                Recording station = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == "9bd8f7a13d60415b9f63111f67b77ce3");

                var points = new List<MeasuredOrbit.Sample>();
                foreach (TrackSection s in tug.TrackSections)
                {
                    if (!IsPhysicsCoast(s) || s.endUT > 3067.2) continue;
                    foreach (TrajectoryPoint p in PhysicsPoints(s))
                        points.Add(new MeasuredOrbit.Sample(p.ut, p.latitude, p.longitude, p.altitude));
                }
                var events = tug.PartEvents.Where(e => IsThrustEvent(e.eventType)).Select(e => e.ut).ToList();
                Assert.True(MeasuredOrbit.TryMeasureCoast(points, 2952.59, 3067.13, events,
                    Stock("Kerbin"), out var coast, MeasuredOrbit.BuildFiringSpans(tug.PartEvents)));
                // The burn leaves 4 s before the coast's end: the orbit it made is not measured.
                Assert.False(coast.HasLast);
                Assert.True(coast.First.EndUT < 3023.85, "the pair runs into the burn: ends at " + coast.First.EndUT);

                double stationPe = station.TerminalOrbitSemiMajorAxis * (1 - station.TerminalOrbitEccentricity);
                output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "tug before the burn: a={0:F0} pe={1:F0}; Station A: a={2:F0} pe={3:F0}",
                    coast.First.SemiMajorAxis, coast.First.PeriapsisRadius, station.TerminalOrbitSemiMajorAxis, stationPe));
                Assert.True(Math.Abs(coast.First.PeriapsisRadius - stationPe) < 1000.0);
                Assert.True(Math.Abs(coast.First.SemiMajorAxis / station.TerminalOrbitSemiMajorAxis - 1.0) < 0.0005);
            }
            finally
            {
                OptimizerRepeatPassSweepTests.Reset();
            }
        }

        // ------------------------------------------------------------------ margins

        [Fact]
        public void CompareRadius_HoldsOnlyWithTheOnePercentMargin()
        {
            // Above 200 km the 1 % margin is the larger: 2,000 km against 1,000 km.
            Assert.Equal(MeasuredOrbit.MarginReading.Above, MeasuredOrbit.CompareRadius(1.0201e6 * 1000, 1e9));
            Assert.Equal(MeasuredOrbit.MarginReading.Unknown, MeasuredOrbit.CompareRadius(1.0099e6 * 1000, 1e9));
            Assert.Equal(MeasuredOrbit.MarginReading.Unknown, MeasuredOrbit.CompareRadius(0.9901e6 * 1000, 1e9));
            Assert.Equal(MeasuredOrbit.MarginReading.Below, MeasuredOrbit.CompareRadius(0.9899e6 * 1000, 1e9));
            Assert.Equal(MeasuredOrbit.MarginReading.Above, MeasuredOrbit.CompareRadius(double.PositiveInfinity, 1e9));
            Assert.Equal(MeasuredOrbit.MarginReading.Below, MeasuredOrbit.CompareRadius(1e9, double.PositiveInfinity));
            Assert.Equal(MeasuredOrbit.MarginReading.Unknown, MeasuredOrbit.CompareRadius(double.NaN, 100.0));
        }

        [Fact]
        public void CompareRadius_BelowTwoHundredKm_TheTwoKmFloorHolds()
        {
            // A 670 km radius (low Kerbin orbit): 1 % is 6.7 km. A 100 km radius: 1 % is 1 km,
            // the 2 km floor wins.
            Assert.Equal(6700.0, MeasuredOrbit.RadiusMargin(670000.0), 6);
            Assert.Equal(2000.0, MeasuredOrbit.RadiusMargin(100000.0), 6);
            Assert.Equal(MeasuredOrbit.MarginReading.Above, MeasuredOrbit.CompareRadius(102001.0, 100000.0));
            Assert.Equal(MeasuredOrbit.MarginReading.Unknown, MeasuredOrbit.CompareRadius(101999.0, 100000.0));
            Assert.Equal(MeasuredOrbit.MarginReading.Unknown, MeasuredOrbit.CompareRadius(98001.0, 100000.0));
            Assert.Equal(MeasuredOrbit.MarginReading.Below, MeasuredOrbit.CompareRadius(97999.0, 100000.0));
        }

        [Fact]
        public void PeriodBounds_MoveTheSemiMajorAxisOnePercent()
        {
            double mu = 3.5316e12, a = 700000.0;
            Assert.True(MeasuredOrbit.TryPeriodBounds(a, mu, out double lo, out double hi));
            double p = 2 * Math.PI * Math.Sqrt(a * a * a / mu);
            Assert.Equal(p * Math.Pow(0.99, 1.5), lo, 6);
            Assert.Equal(p * Math.Pow(1.01, 1.5), hi, 6);
            Assert.False(MeasuredOrbit.TryPeriodBounds(-a, mu, out _, out _));
        }

        [Fact]
        public void RelativeChangeBounds_CoverEveryCorner()
        {
            Assert.True(MeasuredOrbit.TryRelativeChangeBounds(1000.0, true, 1100.0, true, out double lo, out double hi));
            Assert.Equal(1111.0 / 990.0 - 1.0, hi, 9);
            Assert.Equal(1089.0 / 1010.0 - 1.0, lo, 9);
            // Within 2 % of each other the moved values can meet: the ratio can be zero.
            Assert.True(MeasuredOrbit.TryRelativeChangeBounds(1000.0, true, 1015.0, true, out double lo2, out _));
            Assert.Equal(0.0, lo2);
            Assert.False(MeasuredOrbit.TryRelativeChangeBounds(1000.0, true, -1000.0, true, out _, out _));
        }

        [Fact]
        public void RelativeChangeBounds_OnlyTheMeasuredSideMoves()
        {
            // a0 stored (fixed), a1 measured: 1100 moved to 1089 / 1111.
            Assert.True(MeasuredOrbit.TryRelativeChangeBounds(1000.0, false, 1100.0, true, out double lo, out double hi));
            Assert.Equal(0.089, lo, 9);
            Assert.Equal(0.111, hi, 9);
            // a0 measured, a1 stored: 1000 moved to 990 / 1010.
            Assert.True(MeasuredOrbit.TryRelativeChangeBounds(1000.0, true, 1100.0, false, out double lo2, out double hi2));
            Assert.Equal(1100.0 / 1010.0 - 1.0, lo2, 9);
            Assert.Equal(1100.0 / 990.0 - 1.0, hi2, 9);
            // Neither moves: the exact ratio.
            Assert.True(MeasuredOrbit.TryRelativeChangeBounds(1000.0, false, 1100.0, false, out double lo3, out double hi3));
            Assert.Equal(0.1, lo3, 9);
            Assert.Equal(0.1, hi3, 9);
            // One side moving 1 % can reach the other: zero.
            Assert.True(MeasuredOrbit.TryRelativeChangeBounds(1000.0, false, 1008.0, true, out double lo4, out _));
            Assert.Equal(0.0, lo4);
        }

        // ------------------------------------------------------------------ the fixture gate

        private static bool IsThrustEvent(PartEventType t)
            => t == PartEventType.EngineIgnited || t == PartEventType.EngineShutdown
               || t == PartEventType.EngineThrottle || t == PartEventType.RCSActivated
               || t == PartEventType.RCSStopped || t == PartEventType.RCSThrottle;

        private static List<TrajectoryPoint> PhysicsPoints(TrackSection s)
        {
            if (s.referenceFrame == ReferenceFrame.Absolute) return s.frames;
            if (s.referenceFrame == ReferenceFrame.Relative) return s.bodyFixedFrames;
            return null;
        }

        private static bool IsPhysicsCoast(TrackSection s)
            => s.environment == SegmentEnvironment.ExoBallistic
               && s.source != TrackSectionSource.Predicted
               && s.referenceFrame != ReferenceFrame.OrbitalCheckpoint
               && PhysicsPoints(s) != null && PhysicsPoints(s).Count > 0;

        private static bool TryCheckpointBeside(TrackSection s, string body, bool takeLast, out OrbitSegment seg)
        {
            seg = default(OrbitSegment);
            if (s.referenceFrame != ReferenceFrame.OrbitalCheckpoint || s.checkpoints == null) return false;
            var good = s.checkpoints.Where(c => !c.isPredicted && c.semiMajorAxis != 0
                && !double.IsNaN(c.semiMajorAxis) && string.Equals(c.bodyName, body, StringComparison.Ordinal)).ToList();
            if (good.Count == 0) return false;
            seg = takeLast ? good.Last() : good.First();
            return true;
        }

        private sealed class GateTally
        {
            public int Coasts, Comparisons, Outside;
            public readonly Dictionary<string, int> ByBody = new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly Dictionary<string, int> Refusals = new Dictionary<string, int>(StringComparer.Ordinal);
            public double WorstApsisRel, WorstInc;
            public string WorstApsisWhere, WorstIncWhere;
            public readonly List<string> Failures = new List<string>();
            public readonly List<string> BurnBetween = new List<string>();
        }

        // The gate measures each coast as the analyzer does: clear of the engine and RCS events
        // and outside every firing span (MeasuredOrbit.BuildFiringSpans), so the middle of a
        // steady RCS burn is never read as coast (todo MEASURED-ORBIT-COUNTS-STEADY-RCS-BURN, the
        // tug's two transfer burns in station-phasing-recorded, lane PHC-0). Every pair is
        // compared. A pair may read outside only when a firing span lies between it and its
        // checkpoint: across a burn the two describe different orbits. Those rows are pinned
        // exactly, both the todo's: the 7788 "before" row still reads the orbit after the burns as
        // the coast's start orbit (todo MEASURED-COAST-HOLDS-A-FIRING).
        private static readonly string[] KnownBurnBetweenRows = { };

        [Fact]
        public void FixtureGate_EveryMeasuredCoastAgreesWithTheCheckpointBesideIt()
        {
            var tally = new GateTally();
            foreach (string saveDir in OptimizerRepeatPassSweepTests.FixtureSaveDirs())
            {
                OptimizerRepeatPassSweepTests.Reset();
                if (OptimizerRepeatPassSweepTests.LoadFixture(saveDir) == 0) continue;
                string fixture = System.IO.Path.GetFileName(saveDir);
                foreach (Recording rec in RecordingStore.CommittedRecordings)
                    GateRecording(fixture, rec, tally);
            }
            OptimizerRepeatPassSweepTests.Reset();

            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "fixture gate: coasts={0} comparisons={1} outside={2} worstApsisRel={3:P3} ({4}) worstInc={5:F4} deg ({6})",
                tally.Coasts, tally.Comparisons, tally.Outside, tally.WorstApsisRel, tally.WorstApsisWhere,
                tally.WorstInc, tally.WorstIncWhere));
            output.WriteLine("by body: " + string.Join(", ",
                tally.ByBody.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + " " + k.Value)));
            output.WriteLine("refusals: " + string.Join(", ",
                tally.Refusals.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + " " + k.Value)));
            foreach (string f in tally.Failures) output.WriteLine("OUT " + f);
            foreach (string f in tally.BurnBetween) output.WriteLine("OUT ACROSS A BURN " + f);

            Assert.True(tally.Comparisons >= 30, "the gate compared only " + tally.Comparisons + " coasts");
            Assert.True(tally.Outside == 0, string.Join("\n", tally.Failures));
            Assert.Equal(KnownBurnBetweenRows.OrderBy(k => k, StringComparer.Ordinal),
                tally.BurnBetween.OrderBy(k => k, StringComparer.Ordinal));
            // The design's script run read 0.15 % worst; a worst case far from that order means
            // the measurement is not understood and the tier must not be wired in.
            Assert.True(tally.WorstApsisRel < 0.005, "worst apsis " + tally.WorstApsisRel);
            Assert.True(tally.WorstInc < InclinationToleranceDeg, "worst inclination " + tally.WorstInc);
        }

        private static void GateRecording(string fixture, Recording rec, GateTally tally)
        {
            List<TrackSection> secs = rec.TrackSections;
            if (secs == null || secs.Count < 2) return;
            var events = (rec.PartEvents ?? new List<PartEvent>())
                .Where(e => IsThrustEvent(e.eventType)).Select(e => e.ut).ToList();
            List<MeasuredOrbit.FiringSpan> spans = MeasuredOrbit.BuildFiringSpans(rec.PartEvents);
            int i = 0;
            while (i < secs.Count)
            {
                if (!IsPhysicsCoast(secs[i])) { i++; continue; }
                int first = i, last = i;
                while (last + 1 < secs.Count && IsPhysicsCoast(secs[last + 1])) last++;
                i = last + 1;

                string body = PhysicsPoints(secs[first])[0].bodyName;
                RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(body);
                if (!f.Known) continue;
                // Outside the atmosphere and the low band: ExoBallistic already says so.
                var points = new List<MeasuredOrbit.Sample>();
                for (int k = first; k <= last; k++)
                    foreach (TrajectoryPoint p in PhysicsPoints(secs[k]))
                        if (string.Equals(p.bodyName, body, StringComparison.Ordinal))
                            points.Add(new MeasuredOrbit.Sample(p.ut, p.latitude, p.longitude, p.altitude));

                bool hasBefore = first > 0 && TryCheckpointBeside(secs[first - 1], body, true, out _);
                bool hasAfter = last + 1 < secs.Count && TryCheckpointBeside(secs[last + 1], body, false, out _);
                if (!hasBefore && !hasAfter) continue;

                tally.Coasts++;
                double start = secs[first].startUT, end = secs[last].endUT;
                MeasuredOrbit.TryMeasureCoast(points, start, end, events, Stock(body), out var coast, spans);
                string where = string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} {3:F1}-{4:F1}",
                    fixture, rec.RecordingId, body, start, end);
                if (hasBefore)
                {
                    TryCheckpointBeside(secs[first - 1], body, true, out OrbitSegment cp);
                    Judge(coast.HasFirst, coast.First, coast.FirstRefusal, cp, where + " before", body, tally,
                        coast.HasFirst && FiresBetween(spans, start, coast.First.StartUT));
                }
                if (hasAfter)
                {
                    TryCheckpointBeside(secs[last + 1], body, false, out OrbitSegment cp);
                    Judge(coast.HasLast, coast.Last, coast.LastRefusal, cp, where + " after", body, tally,
                        coast.HasLast && FiresBetween(spans, coast.Last.EndUT, end));
                }
            }
        }

        // True when an engine or RCS module fires at any time in the open interval (a, b).
        private static bool FiresBetween(List<MeasuredOrbit.FiringSpan> spans, double a, double b)
            => spans.Any(s => s.StartUT < b && s.EndUT > a);

        private static void Judge(bool has, MeasuredOrbit.Elements m, string refusal, OrbitSegment cp,
            string where, string body, GateTally tally, bool burnBetween)
        {
            if (!has)
            {
                string key = refusal ?? "?";
                tally.Refusals[key] = tally.Refusals.TryGetValue(key, out int n) ? n + 1 : 1;
                return;
            }
            tally.Comparisons++;
            tally.ByBody[body] = tally.ByBody.TryGetValue(body, out int c) ? c + 1 : 1;
            Errors e = Compare(m, cp);
            if (!e.Within && burnBetween)
            {
                tally.BurnBetween.Add(where);
                return;
            }
            double apsisRel = Math.Max(e.PeRel, double.IsNaN(e.ApRel) ? 0.0 : e.ApRel);
            if (apsisRel > tally.WorstApsisRel) { tally.WorstApsisRel = apsisRel; tally.WorstApsisWhere = where; }
            if (e.Inc > tally.WorstInc) { tally.WorstInc = e.Inc; tally.WorstIncWhere = where; }
            if (!e.Within)
            {
                tally.Outside++;
                tally.Failures.Add(where + ": " + Row("", m.EndUT - m.StartUT, e)
                    + string.Format(CultureInfo.InvariantCulture, " cp a={0:F0} e={1:F5} i={2:F3}; measured a={3:F0} e={4:F5} i={5:F3}",
                        cp.semiMajorAxis, cp.eccentricity, cp.inclination, m.SemiMajorAxis, m.Eccentricity, m.InclinationDeg));
            }
        }
    }
}
