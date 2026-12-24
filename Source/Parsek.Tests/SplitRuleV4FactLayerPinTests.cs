using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Split rule version 4, build step 2 (design-split-rule-v4.md 1.4, 3.1 ORBIT FACTS, 7.3
    /// step 2): the fact layer is version 4's own frozen copy, and these cells pin it equal to
    /// the version-3 helpers and the Profile readers it copies, on the cases both define. A
    /// later change on either side reds here and is then a deliberate, named change (a reader
    /// fixed for the Profile stays as it was for version 4; a version-4 change is version 5).
    /// The constants and the ephemeris are pinned in SplitRuleV4JudgmentTests.
    /// </summary>
    [Collection("Sequential")]
    public class SplitRuleV4FactLayerPinTests : IDisposable
    {
        public SplitRuleV4FactLayerPinTests()
        {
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

        private static IEnumerable<string> LoadEachFixture()
        {
            using (new EncounterMemo())
                foreach (string fixture in MissionProfileFixtureTests.FixturesWithTrees())
                {
                    string dir = Path.Combine(MissionProfileFixtureTests.FixtureRoot(), fixture);
                    if (!SplitRuleV4Phase0Tests.Load(dir, 0)) continue;
                    yield return fixture;
                }
        }

        // ------------------------------------------------------------------ the fixed tier set

        // catches: the version-4 tier set or variant drifting from the ruled one (8.1 (a)).
        [Fact]
        public void FixedTierSet_IsVariantA_WithTheSnapshotAndTheFrozenMeasuredTier()
        {
            SplitRuleV4.Options o = SplitRuleV4.FixedTierOptions();
            Assert.Equal(SplitRuleV4.Variant.A, o.Variant);
            Assert.True(o.UseSnapshotTier);
            Assert.False(o.IgnoreFences);
            Assert.NotNull(o.Measure);
            Assert.Equal(nameof(SplitRuleV4.MeasureCoast), o.Measure.Method.Name);
            Assert.Equal(typeof(SplitRuleV4), o.Measure.Method.DeclaringType);
        }

        // catches: the frozen ephemeris's rotation period drifting from the stock table the
        // Profile's measured tier reads.
        [Theory]
        [InlineData("Sun")] [InlineData("Kerbol")] [InlineData("Kerbin")] [InlineData("Mun")] [InlineData("Minmus")]
        [InlineData("Duna")] [InlineData("Ike")] [InlineData("Eve")] [InlineData("Gilly")] [InlineData("Jool")]
        [InlineData("Laythe")] [InlineData("Vall")] [InlineData("Tylo")] [InlineData("Bop")] [InlineData("Pol")]
        [InlineData("Moho")] [InlineData("Dres")] [InlineData("Eeloo")]
        public void Ephemeris_RotationPeriodMatchesTheStockBodyFacts(string name)
        {
            SplitRuleV4.Body b = SplitRuleV4.BodyOf(name);
            RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(name);
            Assert.True(b.Known && f.Known);
            Assert.Equal(f.RotationPeriod, b.RotationPeriod);
        }

        // ------------------------------------------------------------------ the measured tier

        // What this pins (review of step 3): the frozen measured tier (MeasuredCopy, LambertCopy
        // and the margin reading) against the LIVE MeasuredOrbit.TryMeasureCoast and
        // MissionPhaseAnalyzer.FromMeasured, both fed the coast the same way
        // (SplitRuleV4Phase0Tests.MeasureCoast: the coast's flown physics points on its body,
        // thrust events of the coast's own recordings within 60 s). It does not run the
        // Profile's private MissionPhaseAnalyzer.MeasureCoast, whose feed differs by design
        // (events within EdgeClearanceSeconds, 2 s, from every piece of the line), so it claims
        // equality with the source measurement and reading, not with the Profile's feed.
        // catches: the frozen copy of MeasuredOrbit, UvLambert or FromMeasured drifting from its
        // source on a real coast.
        // The live UvLambert moved on on 2026-12-18 (todo REAIM-ECCENTRIC-FIXED-VINF-SEARCH step 1,
        // the bracketed fallback after a failed Newton solve) and version 4 keeps the frozen solve,
        // so a coast may differ only where the frozen measurement refused and the live one measured
        // an escaping (hyperbolic) flyby: four fast moon flybys in the Jool fixtures and the Duna
        // arrival coasts of duna-direct-landing-recorded and duna-long-park-landing-recorded, whose pairs Newton never converged on. Any other difference is drift.
        private const int FallbackGainedCoasts = 6;

        [Fact]
        public void MeasuredTier_FrozenCopyEqualsTheLiveMeasurementOnEveryFixtureCoast()
        {
            int fixtures = 0, coasts = 0, measured = 0;
            var diffs = new List<string>();
            var gained = new List<string>();
            foreach (string fixture in LoadEachFixture())
            {
                fixtures++;
                List<RecordingSupersedeRelation> rels =
                    MissionProfileFixtureTests.LoadSupersedes(MissionProfileFixtureTests.ScenarioNode(fixture));
                foreach (RecordingTree tree in SplitRuleV4Phase0Tests.Trees())
                    foreach (SplitRuleV4.LineInput line in SplitRuleV4.BuildLines(tree, rels))
                    {
                        SplitRuleV4.Options opt = SplitRuleV4.FixedTierOptions(log: false);
                        opt.Measure = null;
                        SplitRuleV4.Judgment j = SplitRuleV4.Judge(line, opt);
                        foreach (SplitRuleV4.LineItem c in j.Items)
                        {
                            if (c.Type != SplitRuleV4.LineItemType.Coast) continue;
                            coasts++;
                            bool a = SplitRuleV4Phase0Tests.MeasureCoast(c, out SplitRuleV4.MeasuredFact fa, out SplitRuleV4.MeasuredFact la);
                            bool b = SplitRuleV4.MeasureCoast(c, out SplitRuleV4.MeasuredFact fb, out SplitRuleV4.MeasuredFact lb);
                            if (a) measured++;
                            if (a && !b && fa.Energy == SplitRuleV4.Energy.Escaping
                                && fb.Energy == SplitRuleV4.Energy.Unknown && fa.Sma < 0)
                            {
                                gained.Add(fixture + " " + line.Key + " coast " + c.Start + ".." + c.End);
                                continue;
                            }
                            if (a != b || !Same(fa, fb) || !Same(la, lb))
                                diffs.Add(fixture + " " + line.Key + " coast " + c.Start + ".." + c.End
                                    + ": live " + a + " " + Show(fa) + " " + Show(la)
                                    + ", frozen " + b + " " + Show(fb) + " " + Show(lb));
                        }
                    }
            }
            Assert.True(fixtures >= 50, "fixtures " + fixtures);
            Assert.True(measured >= 10, "the fixtures must exercise the measured tier (measured " + measured + " of " + coasts + ")");
            Assert.True(diffs.Count == 0, diffs.Count + " of " + coasts + " coasts differ: " + string.Join("; ", diffs.Take(5)));
            Assert.True(gained.Count == FallbackGainedCoasts,
                "coasts only the live bracketed Lambert fallback measures: " + gained.Count + " (pinned "
                + FallbackGainedCoasts + "): " + string.Join("; ", gained));
        }

        private static bool Same(SplitRuleV4.MeasuredFact x, SplitRuleV4.MeasuredFact y)
            => x.Sma.Equals(y.Sma) && x.PeriapsisRadius.Equals(y.PeriapsisRadius)
            && x.ApoapsisRadius.Equals(y.ApoapsisRadius) && x.Closed == y.Closed
            && x.Energy == y.Energy && x.Periapsis == y.Periapsis;

        private static string Show(SplitRuleV4.MeasuredFact m)
            => "[a=" + m.Sma.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " " + m.Energy + "/" + m.Periapsis + "]";

        // catches: the frozen solver drifting from UvLambert on any pair, including the
        // refusals (both ways round, long and short flights, near 180 degrees).
        // Since the live solve's bracketed fallback (2026-12-18) the two agree to the bit wherever
        // the live Newton iteration answers; where the live solve took the fallback, the frozen
        // copy either refused or returned a multi-revolution conic (period shorter than the
        // flight), and where the live solve refuses the frozen copy refuses too.
        [Fact]
        public void LambertCopy_EqualsUvLambert_OnSyntheticPairs()
        {
            var rng = new Random(4);
            int solved = 0, newtonSolved = 0;
            for (int k = 0; k < 400; k++)
            {
                double mu = new[] { 3.5316e12, 6.5138398e10, 1.7658e9, 1.1723328e18 }[k % 4];
                double scale = Math.Pow(mu, 1.0 / 3.0) * (2 + 30 * rng.NextDouble());
                var r1 = new Vector3d(scale * (rng.NextDouble() - 0.5), scale * (rng.NextDouble() - 0.5), scale * 0.2 * (rng.NextDouble() - 0.5));
                var r2 = new Vector3d(scale * (rng.NextDouble() - 0.5), scale * (rng.NextDouble() - 0.5), scale * 0.2 * (rng.NextDouble() - 0.5));
                double tof = Math.Sqrt(scale * scale * scale / mu) * (0.05 + 3 * rng.NextDouble());
                bool prograde = k % 3 != 0;
                Vector3d normal = k % 5 == 0 ? Vector3d.zero : new Vector3d(0, 0, 1);
                bool a = UvLambert.Solve(mu, r1, r2, tof, prograde, normal, out Vector3d av1, out Vector3d av2,
                    out UvLambert.SolveRoute route);
                bool b = SplitRuleV4.LambertCopy.Solve(mu, r1, r2, tof, prograde, normal, out Vector3d bv1, out Vector3d bv2);
                if (route == UvLambert.SolveRoute.Bracketed)
                {
                    Assert.True(!b || PeriodShorterThan(mu, r1, bv1, tof),
                        "pair " + k + ": the fallback replaced a single-revolution frozen answer");
                }
                else
                {
                    Assert.Equal(a, b);
                    Assert.True(Bits(av1, bv1) && Bits(av2, bv2), "pair " + k);
                    if (a) newtonSolved++;
                }
                if (a) solved++;
            }
            Assert.True(solved > 100, "solved " + solved);
            Assert.True(newtonSolved > 100, "solved by the live Newton iteration " + newtonSolved);
        }

        private static bool PeriodShorterThan(double mu, Vector3d r, Vector3d v, double tof)
        {
            double energy = 0.5 * v.sqrMagnitude - mu / r.magnitude;
            if (!(energy < 0)) return false;
            double a = -mu / (2 * energy);
            return 2 * Math.PI * Math.Sqrt(a * a * a / mu) < tof;
        }

        private static bool Bits(Vector3d x, Vector3d y)
            => BitConverter.DoubleToInt64Bits(x.x) == BitConverter.DoubleToInt64Bits(y.x)
            && BitConverter.DoubleToInt64Bits(x.y) == BitConverter.DoubleToInt64Bits(y.y)
            && BitConverter.DoubleToInt64Bits(x.z) == BitConverter.DoubleToInt64Bits(y.z);

        // catches: the frozen measurement drifting from MeasuredOrbit on a synthetic coast,
        // refusals and both measurements included.
        [Fact]
        public void MeasuredCopy_EqualsMeasuredOrbit_OnSyntheticCoasts()
        {
            int kinds = 0;
            var refusals = new HashSet<string>(StringComparer.Ordinal);
            foreach (double span in new[] { 30.0, 90.0, 400.0, 1500.0, 4000.0 })
                foreach (double alt in new[] { 15000.0, 90000.0, 2000000.0 })
                    foreach (bool withEvent in new[] { false, true })
                        foreach (double rot in new[] { 138984.38, 1e-3, double.NaN })
                        {
                            var pts = new List<MeasuredOrbit.Sample>();
                            var cpts = new List<SplitRuleV4.MeasuredCopy.Sample>();
                            double r = 200000 + alt, mu = 6.5138398e10, w = Math.Sqrt(mu / (r * r * r));
                            for (double t = 0; t <= span; t += 2.0)
                            {
                                double lon = (w * t) * 180 / Math.PI - 360.0 * t / 138984.38;
                                double lat = 5 * Math.Sin(w * t);
                                pts.Add(new MeasuredOrbit.Sample(1000 + t, lat, lon, alt));
                                cpts.Add(new SplitRuleV4.MeasuredCopy.Sample(1000 + t, lat, lon, alt));
                            }
                            var events = withEvent ? new List<double> { 1000 + span / 2 } : new List<double>();
                            MeasuredOrbit.TryMeasureCoast(pts, 1000, 1000 + span, events,
                                new MeasuredOrbit.BodyConstants(200000, mu, rot), out MeasuredOrbit.CoastMeasurement a);
                            SplitRuleV4.MeasuredCopy.TryMeasureCoast(cpts, 1000, 1000 + span, events,
                                new SplitRuleV4.MeasuredCopy.BodyConstants(200000, mu, rot), out SplitRuleV4.MeasuredCopy.CoastMeasurement b);
                            string at = span + "/" + alt + "/" + withEvent + "/" + rot;
                            Assert.Equal(a.HasFirst, b.HasFirst);
                            Assert.Equal(a.HasLast, b.HasLast);
                            Assert.Equal(a.FirstRefusal, b.FirstRefusal);
                            Assert.Equal(a.LastRefusal, b.LastRefusal);
                            Assert.Equal(a.TwoPairs, b.TwoPairs);
                            Assert.Equal(a.UsablePoints, b.UsablePoints);
                            Assert.True(SameElements(a.First, b.First) && SameElements(a.Last, b.Last), at);
                            if (a.FirstRefusal != null) refusals.Add(a.FirstRefusal);
                            if (a.HasFirst) kinds++;
                        }
            Assert.True(kinds > 0, "no synthetic coast was measured");
            Assert.True(refusals.Count >= 2, "refusals seen: " + string.Join(",", refusals));
        }

        private static bool SameElements(MeasuredOrbit.Elements x, SplitRuleV4.MeasuredCopy.Elements y)
            => x.StartUT.Equals(y.StartUT) && x.EndUT.Equals(y.EndUT) && x.SemiMajorAxis.Equals(y.SemiMajorAxis)
            && x.Eccentricity.Equals(y.Eccentricity) && x.InclinationDeg.Equals(y.InclinationDeg)
            && x.PeriapsisRadius.Equals(y.PeriapsisRadius) && x.ApoapsisRadius.Equals(y.ApoapsisRadius)
            && x.Closed == y.Closed && x.HalfArcRelInvSma.Equals(y.HalfArcRelInvSma) && x.MidUT.Equals(y.MidUT);

        // catches: a constant of the frozen copies drifting from the source it copies.
        [Theory]
        [InlineData(typeof(MeasuredOrbit), typeof(SplitRuleV4.MeasuredCopy))]
        [InlineData(typeof(UvLambert), typeof(SplitRuleV4.LambertCopy))]
        public void FrozenCopies_EveryConstantEqualsItsSource(Type source, Type copy)
        {
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var src = source.GetFields(all).Where(f => f.IsLiteral).ToDictionary(f => f.Name, f => f.GetRawConstantValue());
            var cpy = copy.GetFields(all).Where(f => f.IsLiteral).ToDictionary(f => f.Name, f => f.GetRawConstantValue());
            // Live-only, 2026-12-22 (todo MEASURED-COAST-HOLDS-A-FIRING): version 4 reads no firing spans.
            if (source == typeof(MeasuredOrbit))
            {
                Assert.True(src.Remove(nameof(MeasuredOrbit.MaxTapSecondsBesidePair)));
                Assert.True(src.Remove(nameof(MeasuredOrbit.RefuseAcrossFiring)));
            }
            Assert.True(src.Count >= 2, source.Name + " constants " + src.Count);
            Assert.Equal(src.Keys.OrderBy(k => k, StringComparer.Ordinal), cpy.Keys.OrderBy(k => k, StringComparer.Ordinal));
            foreach (var kv in src) Assert.Equal(kv.Value, cpy[kv.Key]);
        }

        // catches: the frozen margin reading (ReadMeasured over MeasuredCopy.CompareRadius)
        // drifting from the Profile's FromMeasured at and around every threshold it reads.
        // The live reading deliberately moved on on 2026-12-08 (todo
        // PROFILE-STEP3-REVIEW-LEFTOVERS items 1 and 2) and version 4 keeps the old one, so
        // exactly two cells may differ, each asserted on both sides: a periapsis inside the
        // surface's margin and below the floor on a body with air (frozen Unknown, live
        // UnderFloor), and an energy inside the near-parabolic band around 1 / a = 0 (frozen:
        // the margin rule on the apoapsis; live: Escaping only when the band's closed end
        // still puts the apoapsis past the SOI, else Unknown). Every other cell stays equal.
        [Theory]
        [InlineData("Kerbin")] [InlineData("Mun")] [InlineData("Minmus")] [InlineData("Eve")] [InlineData("Jool")]
        [InlineData("Gilly")] [InlineData("Sun")]
        public void MarginReading_EqualsTheProfilesFromMeasured_AroundEveryThreshold(string name)
        {
            SplitRuleV4.Body b = SplitRuleV4.BodyOf(name);
            RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(name);
            var radii = new List<double>();
            foreach (double at in new[] { f.Radius, f.Radius + f.AtmosphereDepth, f.SoiRadius })
            {
                if (double.IsInfinity(at)) continue;
                foreach (double d in new[] { -30000.0, -2600, -2001, -2000, -1999, -500, 0, 500, 1999, 2000, 2001, 2600, 30000 })
                {
                    radii.Add(at + d);
                    radii.Add(at * (1 + d / 100000.0 * 0.01));
                }
            }
            double soi = double.IsNaN(f.SoiRadius) || f.SoiRadius <= 0 ? double.PositiveInfinity : f.SoiRadius;
            double floor = f.Radius + Math.Max(0, f.AtmosphereDepth);
            int compared = 0, underFloorCells = 0, bandCells = 0;
            foreach (double pe in radii)
                foreach (double ap in radii.Concat(new[] { double.PositiveInfinity }))
                    foreach (bool closed in new[] { true, false })
                    {
                        if (ap < pe) continue;
                        var m = new MeasuredOrbit.Elements
                        {
                            SemiMajorAxis = (pe + ap) / 2, PeriapsisRadius = pe, ApoapsisRadius = ap, Closed = closed,
                        };
                        var c = new SplitRuleV4.MeasuredCopy.Elements
                        {
                            SemiMajorAxis = (pe + ap) / 2, PeriapsisRadius = pe, ApoapsisRadius = ap, Closed = closed,
                        };
                        ProfileOrbit o = MissionPhaseAnalyzer.FromMeasured(m, f, name);
                        SplitRuleV4.MeasuredFact v = SplitRuleV4.ReadMeasured(c, b);
                        string cell = name + " pe=" + pe.ToString("R", CultureInfo.InvariantCulture)
                            + " ap=" + ap.ToString("R", CultureInfo.InvariantCulture) + " closed=" + closed;

                        // Divergence 1: under the floor inside the surface's margin on an air body.
                        bool underFloorCell = f.AtmosphereDepth > 0
                            && MeasuredOrbit.CompareRadius(pe, f.Radius) == MeasuredOrbit.MarginReading.Unknown
                            && MeasuredOrbit.CompareRadius(pe, floor) == MeasuredOrbit.MarginReading.Below;
                        if (underFloorCell)
                        {
                            underFloorCells++;
                            Assert.True(v.Periapsis == SplitRuleV4.Periapsis.Unknown, cell + " frozen " + v.Periapsis);
                            Assert.True(o.Periapsis == ProfilePeriapsis.UnderFloor, cell + " live " + o.Periapsis);
                        }
                        else
                        {
                            Assert.True(o.Periapsis.ToString() == v.Periapsis.ToString(),
                                cell + " periapsis live " + o.Periapsis + " frozen " + v.Periapsis);
                        }

                        // Divergence 2: the energy inside the near-parabolic band.
                        double invA = 2.0 / (pe + ap);
                        double band = pe > 0 ? 2 * MeasuredOrbit.MarginFloorMeters / (pe * pe) : 0;
                        if (band > 0 && Math.Abs(invA) <= band)
                        {
                            bandCells++;
                            MeasuredOrbit.MarginReading apVsSoi = MeasuredOrbit.CompareRadius(ap, soi);
                            SplitRuleV4.Energy frozen = !closed || apVsSoi == MeasuredOrbit.MarginReading.Above
                                ? SplitRuleV4.Energy.Escaping
                                : apVsSoi == MeasuredOrbit.MarginReading.Below ? SplitRuleV4.Energy.Bound
                                : SplitRuleV4.Energy.Unknown;
                            double hi = invA + band;
                            double apMin = hi > 0 ? 2.0 / hi - pe : double.PositiveInfinity;
                            ProfileOrbitEnergy live = MeasuredOrbit.CompareRadius(apMin, soi) == MeasuredOrbit.MarginReading.Above
                                ? ProfileOrbitEnergy.Escaping : ProfileOrbitEnergy.Unknown;
                            Assert.True(v.Energy == frozen, cell + " frozen energy " + v.Energy + " expected " + frozen);
                            Assert.True(o.Energy == live, cell + " live energy " + o.Energy + " expected " + live);
                        }
                        else
                        {
                            Assert.True(o.Energy.ToString() == v.Energy.ToString(),
                                cell + " energy live " + o.Energy + " frozen " + v.Energy);
                        }
                        compared++;
                    }
            Assert.True(compared > 500, "compared " + compared);
            // Every cell with a positive periapsis and an apoapsis at infinity has 1 / a = 0,
            // inside the band.
            Assert.True(bandCells > 0, name + " band cells " + bandCells);
            // The Sun's surface margin (a fraction of its radius) swallows its whole
            // atmosphere, so no cell there is under the floor and inside the surface margin.
            if (name == "Kerbin" || name == "Eve" || name == "Jool")
                Assert.True(underFloorCells > 0, name + " under-floor cells " + underFloorCells);
            if (f.AtmosphereDepth <= 0) Assert.Equal(0, underFloorCells);
        }

        // ------------------------------------------------------------------ version-3 helpers

        // catches: the version-4 burn section and run builder drifting from the version-3 ones
        // (IsBurnSection, ExtendBurnRun) where both read one recording's sections with no fence.
        [Fact]
        public void BurnRuns_EqualTheVersion3Helpers_OnEveryFixtureRecording()
        {
            int sections = 0, runs = 0, skipped = 0;
            var diffs = new List<string>();
            foreach (string fixture in LoadEachFixture())
                foreach (Recording rec in RecordingStore.CommittedRecordings)
                {
                    if (rec.TrackSections == null || rec.TrackSections.Count == 0) continue;
                    List<SplitRuleV4.LineSec> secs = SplitRuleV4.BuildSections(
                        new List<SplitRuleV4.LinePiece> { new SplitRuleV4.LinePiece { Rec = rec } });
                    foreach (SplitRuleV4.LineSec s in secs)
                    {
                        sections++;
                        if (SplitRuleV4.IsBurnSec(s) != RecordingOptimizer.IsBurnSection(rec.TrackSections[s.Index]))
                            diffs.Add(fixture + " " + rec.RecordingId + " section " + s.Index + " burn");
                    }
                    // Shared case: the line's sections are the recording's, one for one (no
                    // predicted section left out, none de-duplicated or clipped).
                    bool oneForOne = secs.Count == rec.TrackSections.Count;
                    for (int i = 0; oneForOne && i < secs.Count; i++)
                        oneForOne = secs[i].Index == i && !secs[i].ClippedStart && !secs[i].ClippedEnd;
                    if (!oneForOne) { skipped++; continue; }
                    for (int i = 0; i < secs.Count; i++)
                    {
                        if (!SplitRuleV4.IsBurnSec(secs[i])) continue;
                        runs++;
                        int v4 = SplitRuleV4.ExtendRun(secs, i);
                        int v3 = RecordingOptimizer.ExtendBurnRun(rec.TrackSections, i);
                        if (v4 != v3) diffs.Add(fixture + " " + rec.RecordingId + " run from " + i + ": v4 " + v4 + " v3 " + v3);
                    }
                }
            Assert.True(runs >= 100, "runs compared " + runs + " (sections " + sections + ", recordings skipped " + skipped + ")");
            Assert.True(diffs.Count == 0, diffs.Count + " differences: " + string.Join("; ", diffs.Take(5)));
        }

        // catches: the version-4 stored-conic kind drifting from version 3's ClassifyOrbitKind
        // where both define it: a closed path inside the SOI (in orbit / falling) and an open
        // or SOI-leaving path whose low point clears the floor (leaving). The open path with a
        // low point under the floor is phase-dependent in version 3 and EF in version 4.
        [Fact]
        public void StoredConicKind_EqualsVersion3ClassifyOrbitKind_OnEveryFixtureSegment()
        {
            int compared = 0;
            var diffs = new List<string>();
            foreach (string fixture in LoadEachFixture())
                foreach (Recording rec in RecordingStore.CommittedRecordings)
                    foreach (OrbitSegment seg in Segments(rec))
                    {
                        RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(seg.bodyName);
                        RecordingOptimizer.OrbitKind k3 = RecordingOptimizer.ClassifyOrbitKind(seg, seg.startUT, f);
                        if (k3 == RecordingOptimizer.OrbitKind.Unknown) continue;
                        double floor = f.Radius + Math.Max(0, f.AtmosphereDepth);
                        double soi = double.IsNaN(f.SoiRadius) || f.SoiRadius <= 0 ? double.PositiveInfinity : f.SoiRadius;
                        bool closedInside = seg.eccentricity < 1 && seg.semiMajorAxis > 0
                            && seg.semiMajorAxis * (1 + seg.eccentricity) <= soi;
                        if (!closedInside && seg.semiMajorAxis * (1 - seg.eccentricity) < floor) continue;
                        SplitRuleV4.OrbitFact o = SplitRuleV4.FromConic(
                            SplitRuleV4.Conic.From(seg), SplitRuleV4.Tier.Stored, seg.startUT, seg.startUT);
                        bool same;
                        switch (k3)
                        {
                            case RecordingOptimizer.OrbitKind.InOrbit:
                                same = o.Energy == SplitRuleV4.Energy.Bound && o.Periapsis == SplitRuleV4.Periapsis.Clear; break;
                            case RecordingOptimizer.OrbitKind.Falling:
                                same = o.Energy == SplitRuleV4.Energy.Bound
                                    && (o.Periapsis == SplitRuleV4.Periapsis.InAir || o.Periapsis == SplitRuleV4.Periapsis.SubSurface); break;
                            default:
                                same = o.Energy == SplitRuleV4.Energy.Escaping && o.Periapsis == SplitRuleV4.Periapsis.Clear; break;
                        }
                        compared++;
                        if (!same) diffs.Add(fixture + " " + rec.RecordingId + " " + seg.bodyName + " a=" + seg.semiMajorAxis
                            + " e=" + seg.eccentricity + ": v3 " + k3 + ", v4 " + o.Energy + "/" + o.Periapsis);
                    }
            Assert.True(compared >= 100, "segments compared " + compared);
            Assert.True(diffs.Count == 0, diffs.Count + " differences: " + string.Join("; ", diffs.Take(5)));
        }

        private static IEnumerable<OrbitSegment> Segments(Recording rec)
        {
            if (rec.OrbitSegments != null)
                foreach (OrbitSegment s in rec.OrbitSegments)
                    if (!s.isPredicted) yield return s;
            if (rec.TrackSections != null)
                foreach (TrackSection t in rec.TrackSections)
                    if (t.checkpoints != null)
                        foreach (OrbitSegment s in t.checkpoints)
                            if (!s.isPredicted) yield return s;
        }
    }
}
