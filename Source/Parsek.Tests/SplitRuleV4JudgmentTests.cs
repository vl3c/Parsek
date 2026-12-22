using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Unit cells of the split rule version 4 judgment (docs/dev/design-split-rule-v4.md 3.1
    /// to 3.8): the frozen constants and ephemeris pinned equal to their sources, each row of
    /// the candidate table, the guards under both variants, fences, the snapshot and terminal
    /// tiers, spacing, the line builder, the two reviewer shapes and the two-session shape.
    /// The judgment is called only from tests in Phase 0 (design 7.2).
    /// </summary>
    [Collection("Sequential")]
    public partial class SplitRuleV4JudgmentTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        public SplitRuleV4JudgmentTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ shapes

        internal struct S
        {
            internal SegmentEnvironment Env;
            internal double Duration;
            internal string Body;
            internal bool Rails;
            internal double Sma, Ecc, Mean, ArgPe, Inc, Lan;
        }

        private static S Phys(SegmentEnvironment env, double d, string body) => new S { Env = env, Duration = d, Body = body };
        private static S Burn(double d, string body = "Kerbin") => Phys(SegmentEnvironment.ExoPropulsive, d, body);
        private static S Coast(double d, string body = "Kerbin") => Phys(SegmentEnvironment.ExoBallistic, d, body);
        private static S Atmo(double d, string body = "Kerbin") => Phys(SegmentEnvironment.Atmospheric, d, body);
        private static S Ground(double d, string body = "Kerbin") => Phys(SegmentEnvironment.SurfaceMobile, d, body);

        private static S Rails(double d, string body, double sma, double ecc, double mean = 1.0, double argPe = 0,
            double inc = 0, double lan = 0)
            => new S
            {
                Env = SegmentEnvironment.ExoBallistic, Duration = d, Body = body, Rails = true,
                Sma = sma, Ecc = ecc, Mean = mean, ArgPe = argPe, Inc = inc, Lan = lan,
            };

        private static S Lko(double d) => Rails(d, "Kerbin", 680000, 0.006);
        private static S Suborbital(double d) => Rails(d, "Kerbin", 440890, 0.54, 2.8);
        private static S Falling(double d) => Rails(d, "Kerbin", 500000, 0.3, 2.0);
        private static S MunArrival(double d) => Rails(d, "Mun", -509906, 1.666, -3.6);
        private static S MunDeparture(double d) => Rails(d, "Mun", -509906, 1.666, 0.5);
        private static S MunOrbit(double d) => Rails(d, "Mun", 230000, 0.01);
        private static S MunFalling(double d) => Rails(d, "Mun", 190000, 0.1, 4.0);

        /// <summary>A coast on <paramref name="body"/> that sits inside <paramref name="target"/>'s
        /// SOI at its start (the target's own conic, phase-shifted by <paramref name="shift"/> rad).</summary>
        private static S InsideSoiOf(double d, string target, double startUT, double shift = 0.01)
        {
            SplitRuleV4.Body t = SplitRuleV4.BodyOf(target);
            SplitRuleV4.Body p = SplitRuleV4.BodyOf(t.Parent);
            double n = Math.Sqrt(p.GravParameter / (t.Sma * t.Sma * t.Sma));
            double m = t.MeanAnomalyAtEpoch + n * startUT + shift;
            return Rails(d, t.Parent, t.Sma, t.Ecc, m, t.ArgPe, t.Inc, t.Lan);
        }

        /// <summary>A Kerbin ellipse from a 680 km periapsis (at the coast's start) up to
        /// <paramref name="apoapsis"/>, its apoapsis placed on the Mun (meet) or opposite it.</summary>
        private static S KickToward(double d, double startUT, double apoapsis, bool meetMun)
        {
            const double pe = 680000;
            double a = (pe + apoapsis) / 2, e = (apoapsis - pe) / (apoapsis + pe);
            SplitRuleV4.Body k = SplitRuleV4.BodyOf("Kerbin"), mun = SplitRuleV4.BodyOf("Mun");
            double nV = Math.Sqrt(k.GravParameter / (a * a * a));
            double tApo = startUT + Math.PI / nV;
            double nMun = Math.Sqrt(k.GravParameter / (mun.Sma * mun.Sma * mun.Sma));
            double munAngle = mun.MeanAnomalyAtEpoch + nMun * tApo;
            double argPe = (meetMun ? munAngle - Math.PI : munAngle) * 180 / Math.PI;
            return Rails(d, "Kerbin", a, e, 0.0, argPe);
        }

        internal static Recording Build(string id, double startUT, params S[] sections)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = "V4 " + id, MergeState = MergeState.Immutable,
                VesselPersistentId = 5151, SplitRuleVersion = RecordingOptimizer.SplitRuleVersionBurnCuts,
            };
            double cur = startUT;
            foreach (S s in sections)
            {
                double start = cur, end = cur + s.Duration;
                var section = new TrackSection
                {
                    environment = s.Env,
                    referenceFrame = s.Rails ? ReferenceFrame.OrbitalCheckpoint : ReferenceFrame.Absolute,
                    source = s.Rails ? TrackSectionSource.Checkpoint : TrackSectionSource.Active,
                    startUT = start, endUT = end, sampleRateHz = 10f,
                    frames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>(),
                    minAltitude = float.NaN, maxAltitude = float.NaN,
                };
                if (s.Rails)
                {
                    var seg = new OrbitSegment
                    {
                        startUT = start, endUT = end, bodyName = s.Body, semiMajorAxis = s.Sma, eccentricity = s.Ecc,
                        inclination = s.Inc, longitudeOfAscendingNode = s.Lan, argumentOfPeriapsis = s.ArgPe,
                        meanAnomalyAtEpoch = s.Mean, epoch = start,
                    };
                    section.checkpoints.Add(seg);
                    rec.OrbitSegments.Add(seg);
                }
                else
                {
                    double alt = s.Env == SegmentEnvironment.Atmospheric ? 40000
                        : s.Env == SegmentEnvironment.SurfaceMobile ? 70 : 90000;
                    var a = new TrajectoryPoint { ut = start, altitude = alt, bodyName = s.Body };
                    var b = new TrajectoryPoint { ut = end, altitude = alt, bodyName = s.Body };
                    section.frames.Add(a);
                    section.frames.Add(b);
                    rec.Points.Add(a);
                    rec.Points.Add(b);
                }
                rec.TrackSections.Add(section);
                cur = end;
            }
            return rec;
        }

        private static SplitRuleV4.LineInput Line(Recording rec, bool terminalReadable = false)
        {
            var line = new SplitRuleV4.LineInput { Key = "t/" + rec.RecordingId, TreeId = "t", TerminalReadable = terminalReadable };
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = rec });
            return line;
        }

        private static SplitRuleV4.Judgment Judge(Recording rec, SplitRuleV4.Variant v = SplitRuleV4.Variant.A,
            bool terminalReadable = false)
            => SplitRuleV4.Judge(Line(rec, terminalReadable), new SplitRuleV4.Options { Variant = v });

        private static SplitRuleV4.CutCandidate Only(SplitRuleV4.Judgment j)
        {
            var c = j.Verdicts.Where(x => x.Rule != SplitRuleV4.Rule.None).ToList();
            Assert.True(c.Count == 1, "expected one candidate, got " + string.Join(" | ", j.Verdicts.Select(x => SplitRuleV4.Describe(j, x) + " " + x.Reason)));
            return c[0];
        }

        private static string Dump(SplitRuleV4.Judgment j)
            => string.Join(" | ", j.Verdicts.Select(x => SplitRuleV4.Describe(j, x) + " " + x.Reason));

        // ------------------------------------------------------------------ frozen copies

        // catches: a version-4 constant drifting from the source it copies (design 1.4).
        [Fact]
        public void Constants_AreEqualToTheirSources()
        {
            Assert.Equal(MissionPhaseAnalyzer.ManeuverGapSeconds, SplitRuleV4.ManeuverGapSeconds);
            Assert.Equal(MissionPhaseAnalyzer.RcsTapSeconds, SplitRuleV4.TapSeconds);
            Assert.Equal(MissionPhaseAnalyzer.EngineMatchSeconds, SplitRuleV4.EngineMatchSeconds);
            Assert.Equal(MissionPhaseAnalyzer.HoldTightFraction, SplitRuleV4.HoldTightFraction);
            Assert.Equal(MissionPhaseAnalyzer.HoldTightSeconds, SplitRuleV4.HoldTightSeconds);
            Assert.Equal(MissionPhaseAnalyzer.HoldLooseFraction, SplitRuleV4.HoldLooseFraction);
            Assert.Equal(RecordingOptimizer.BurnMergeGapSeconds, SplitRuleV4.BurnMergeGapSeconds);
            Assert.Equal(RecordingOptimizer.BurnCorrectionRelSma, SplitRuleV4.CorrectionRelSma);
            Assert.Equal(RecordingOptimizer.BurnCutMinRowSeconds, SplitRuleV4.MinRowSeconds);
        }

        // catches: the frozen ephemeris disagreeing with the optimizer's stock table.
        [Theory]
        [InlineData("Kerbin")] [InlineData("Mun")] [InlineData("Minmus")] [InlineData("Duna")] [InlineData("Ike")]
        [InlineData("Eve")] [InlineData("Gilly")] [InlineData("Jool")] [InlineData("Laythe")] [InlineData("Vall")]
        [InlineData("Tylo")] [InlineData("Bop")] [InlineData("Pol")] [InlineData("Moho")] [InlineData("Dres")] [InlineData("Eeloo")]
        public void Ephemeris_MatchesTheStockBodyFacts(string name)
        {
            SplitRuleV4.Body b = SplitRuleV4.BodyOf(name);
            RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(name);
            Assert.True(b.Known && f.Known);
            Assert.Equal(f.Radius, b.Radius, 3);
            Assert.Equal(f.AtmosphereDepth, b.AtmosphereDepth, 3);
            Assert.True(Math.Abs(f.SoiRadius - b.SoiRadius) <= 1e-6 * f.SoiRadius, name + " soi");
            Assert.True(Math.Abs(f.GravParameter - b.GravParameter) <= 1e-6 * f.GravParameter, name + " mu");
            Assert.Equal(f.ParentName == "Kerbol" ? "Sun" : f.ParentName, b.Parent);
            Assert.True(Math.Abs(f.OrbitSma - b.Sma) <= 1e-6 * b.Sma, name + " sma");
        }

        // catches: the encounter test missing a body it sits in, or meeting one it never nears.
        [Fact]
        public void Encounter_MeetsTheBodyItSitsIn_AndNothingFromLowOrbit()
        {
            S inMun = InsideSoiOf(1000, "Mun", 5000);
            var c = new SplitRuleV4.Conic { Sma = inMun.Sma, Ecc = inMun.Ecc, MeanAnomalyAtEpoch = inMun.Mean, Epoch = 5000, Body = "Kerbin" };
            Assert.True(SplitRuleV4.TryEncounter(c, 5000, null, out string met, out _));
            Assert.Equal("Mun", met);
            var lko = new SplitRuleV4.Conic { Sma = 680000, Ecc = 0.006, MeanAnomalyAtEpoch = 1, Epoch = 0, Body = "Kerbin" };
            Assert.True(SplitRuleV4.TryEncounter(lko, 0, null, out met, out _));
            Assert.Null(met);
            var escape = new SplitRuleV4.Conic { Sma = -5000000, Ecc = 1.2, MeanAnomalyAtEpoch = 0.5, Epoch = 0, Body = "Mun" };
            Assert.True(SplitRuleV4.TryEncounter(escape, 0, null, out met, out _));
            Assert.Equal("Kerbin", met);
        }

        // catches: the aimed kick builder (and the encounter test) disagreeing on a hit and a miss.
        [Fact]
        public void Encounter_AKickAimedAtTheMunMeetsIt_TheOppositeKickMissesIt()
        {
            foreach (bool meet in new[] { true, false })
            {
                S k = KickToward(60000, 3000, 12000000, meet);
                var c = new SplitRuleV4.Conic { Sma = k.Sma, Ecc = k.Ecc, ArgPe = k.ArgPe, MeanAnomalyAtEpoch = 0, Epoch = 3000, Body = "Kerbin" };
                Assert.True(SplitRuleV4.TryEncounter(c, 3000, null, out string met, out _));
                Assert.Equal(meet ? "Mun" : null, met);
            }
        }

        // ------------------------------------------------------------------ the candidate table

        // catches: a departure from a clear orbit onto a coast that meets the Mun not cut at the burn start.
        [Fact]
        public void L1_DepartureFromOrbit_CutAtTheBurnStart_RoleTransfer()
        {
            var rec = Build("l1", 0, Lko(3000), Burn(60), KickToward(20000, 3060, 12000000, true));
            var c = Only(Judge(rec));
            Assert.Equal(SplitRuleV4.Rule.L1, c.Rule);
            Assert.Equal(SplitRuleV4.Status.Kept, c.Status);
            Assert.Equal(3000.0, c.CutUT);
            Assert.Equal("transfer", c.Role);
            Assert.Contains(logLines, l => l.Contains("[SplitRuleV4]") && l.Contains("Maneuver cut:") && l.Contains("(L1) cut"));
        }

        // catches: a kick that crosses the Mun's band but meets nothing read as a departure (R-KICKS).
        [Fact]
        public void Kick_ThatMeetsNothing_KeepsTheKind_NoCut()
        {
            var j = Judge(Build("kick", 0, Lko(3000), Burn(60), KickToward(20000, 3060, 12000000, false)));
            Assert.DoesNotContain(j.Verdicts, c => c.Rule != SplitRuleV4.Rule.None);
            Assert.Contains(j.Verdicts, c => c.Status == SplitRuleV4.Status.KeepsKind);
        }

        // catches: a deorbit (orbit -> falling, atmosphere body) not cut at the burn start as deorbit.
        [Fact]
        public void L2_Deorbit_CutAtTheBurnStart_RoleDeorbit()
        {
            var c = Only(Judge(Build("l2", 0, Lko(3000), Burn(30), Falling(1000))));
            Assert.Equal(SplitRuleV4.Rule.L2, c.Rule);
            Assert.Equal(3000.0, c.CutUT);
            Assert.Equal("deorbit", c.Role);
            Assert.Equal(SplitRuleV4.Status.Kept, c.Status);
        }

        // catches: a periapsis lowering on an airless body named deorbit instead of descent.
        [Fact]
        public void L2_OnAnAirlessBody_RoleDescent()
        {
            var c = Only(Judge(Build("l2mun", 0, MunOrbit(3000), Burn(30, "Mun"), MunFalling(1000))));
            Assert.Equal(SplitRuleV4.Rule.L2, c.Rule);
            Assert.Equal("descent", c.Role);
        }

        // catches: a direct descent from an escaping path onto an airless body not cut at its start.
        [Fact]
        public void L4_DirectDescent_FromAnArrivalPath()
        {
            var c = Only(Judge(Build("l4", 0, MunArrival(3000), Burn(60, "Mun"), MunFalling(500))));
            Assert.Equal(SplitRuleV4.Rule.L4, c.Rule);
            Assert.Equal(3000.0, c.CutUT);
            Assert.Equal("descent", c.Role);
        }

        // catches: an insertion (falling -> orbit) not cut at the burn end as orbit.
        [Fact]
        public void A1_Insertion_CutAtTheBurnEnd_RoleOrbit()
        {
            var c = Only(Judge(Build("a1", 0, Suborbital(200), Burn(60), Lko(3000))));
            Assert.Equal(SplitRuleV4.Rule.A1, c.Rule);
            Assert.Equal(260.0, c.CutUT);
            Assert.Equal("orbit", c.Role);
            Assert.Equal(SplitRuleV4.Status.Kept, c.Status);
        }

        // catches: a capture (escaping -> orbit) not cut at the burn end.
        [Fact]
        public void A2_Capture_CutAtTheBurnEnd()
        {
            var c = Only(Judge(Build("a2", 0, MunArrival(3000), Burn(120, "Mun"), MunOrbit(3000))));
            Assert.Equal(SplitRuleV4.Rule.A2, c.Rule);
            Assert.Equal(3120.0, c.CutUT);
            Assert.Equal("orbit", c.Role);
        }

        // catches: a capture into the atmosphere (escaping -> falling, atmosphere body) not named aerobraking.
        [Fact]
        public void A3_CaptureIntoTheAtmosphere_RoleAerobraking()
        {
            var rec = Build("a3", 0, Rails(3000, "Duna", -800000, 1.3, -20.0), Burn(100, "Duna"), Rails(2000, "Duna", 500000, 0.4, 2.0));
            var c = Only(Judge(rec));
            Assert.Equal(SplitRuleV4.Rule.A3, c.Rule);
            Assert.Equal("aerobraking", c.Role);
        }

        // catches: an injection after an ascent (falling -> reaching) cut as an insertion instead.
        [Fact]
        public void A4_InjectionAfterAnAscent_RoleTransfer()
        {
            var rec = Build("a4", 0, Atmo(120), Suborbital(100), Burn(120), KickToward(20000, 340, 12000000, true));
            var c = Only(Judge(rec));
            Assert.Equal(SplitRuleV4.Rule.A4, c.Rule);
            Assert.Equal(340.0, c.CutUT);
            Assert.Equal("transfer", c.Role);
        }

        // The return from the Mun: Mun orbit, escape, the Kerbin leg, then the braking burn.
        private static S[] MunReturn(params S[] afterBraking)
        {
            var list = new List<S> { MunOrbit(2000), Burn(60, "Mun"), MunDeparture(3000),
                Rails(20000, "Kerbin", 5000000, 0.7, 2.0), Burn(200) };
            list.AddRange(afterBraking);
            return list.ToArray();
        }

        private const double BrakingEnd = 25260;

        private static double KerbinPeriod(double sma)
        {
            SplitRuleV4.Body k = SplitRuleV4.BodyOf("Kerbin");
            return 2 * Math.PI * Math.Sqrt(sma * sma * sma / k.GravParameter);
        }

        // Revision 3 (owner ruling: braking into a kept orbit at home ends the return): an A6 whose
        // stay is real is not held by G2a. Here the line ends in the orbit (0.53 revolutions).
        // catches: G2a holding a braking burn into a kept orbit under variant A.
        [Fact]
        public void A6_ReturnFromTheMun_BrakingIntoAKeptOrbit_LineEndsThere_CutUnderBothVariants()
        {
            Func<Recording> make = () => Build("a6", 0, MunReturn(Rails(5000, "Kerbin", 2000000, 0.2)));
            Assert.True(5000 / KerbinPeriod(2000000) < SplitRuleV4.WentAroundRevolutions);
            var w = Judge(make(), SplitRuleV4.Variant.W);
            var a = Judge(make(), SplitRuleV4.Variant.A);
            output.WriteLine("W: " + Dump(w));
            output.WriteLine("A: " + Dump(a));
            foreach (var j in new[] { w, a })
            {
                var c = j.Verdicts.Single(x => x.Rule == SplitRuleV4.Rule.A6);
                Assert.Equal(SplitRuleV4.Status.Kept, c.Status);
                Assert.Equal(BrakingEnd, c.CutUT);
                Assert.Equal("orbit", c.Role);
            }
            Assert.True(a.Verdicts.Single(x => x.Rule == SplitRuleV4.Rule.A6).StayReal);
        }

        // catches: the stay read as not real when the orbit went around before a later fence.
        [Fact]
        public void A6_KeptByGoingAround_BeforeALaterFence_CutUnderA()
        {
            double coast = 0.9 * KerbinPeriod(2000000);
            Recording rec = Build("a6r", 0, MunReturn(Rails(coast, "Kerbin", 2000000, 0.2), Burn(30), Rails(3000, "Kerbin", 2100000, 0.2)));
            var j = SplitRuleV4.Judge(WithFence(rec, BrakingEnd + coast + 100), new SplitRuleV4.Options());
            output.WriteLine(Dump(j));
            var c = j.Verdicts.Single(x => x.Rule == SplitRuleV4.Rule.A6);
            Assert.Equal(SplitRuleV4.Status.Kept, c.Status);
            double realAt = BrakingEnd + SplitRuleV4.WentAroundRevolutions * KerbinPeriod(2000000);
            Assert.True(Math.Abs(c.DecisionUT - realAt) < 1.0, "decided at " + c.DecisionUT + " want " + realAt);
        }

        // catches: the stay read as not real when the orbit took one more burn to leave (Profile
        // 4.8.3 ii: braking into low orbit, a deorbit burn a third of a revolution later).
        [Fact]
        public void A6_KeptByADeorbitBurnAfterIt_CutUnderA_TheDeorbitToo()
        {
            double coast = 0.33 * KerbinPeriod(2000000);
            var j = Judge(Build("a6d", 0, MunReturn(Rails(coast, "Kerbin", 2000000, 0.2), Burn(30), Falling(1000))));
            output.WriteLine(Dump(j));
            var a6 = j.Verdicts.Single(x => x.Rule == SplitRuleV4.Rule.A6);
            Assert.Equal(SplitRuleV4.Status.Kept, a6.Status);
            Assert.Equal(BrakingEnd + coast, a6.DecisionUT, 3);
            var l2 = j.Verdicts.Single(x => x.Rule == SplitRuleV4.Rule.L2);
            Assert.Equal(SplitRuleV4.Status.Kept, l2.Status);
            Assert.Equal("deorbit", l2.Role);
        }

        // catches: a second braking pass cut as a second arrival once the first one was cut (the
        // arrival context ends at an arriving cut, 3.4), or the first one not cut when the stay
        // through the second pass is real.
        [Fact]
        public void A6_SecondBrakingPass_AfterAKeptFirst_IsNoCandidate()
        {
            var j = Judge(Build("a6two", 0, MunReturn(Rails(4000, "Kerbin", 2000000, 0.2), Burn(60),
                Rails(20000, "Kerbin", 1200000, 0.05))));
            output.WriteLine(Dump(j));
            var first = j.Verdicts.Single(x => x.Rule == SplitRuleV4.Rule.A6);
            Assert.Equal(BrakingEnd, first.CutUT);
            Assert.Equal(SplitRuleV4.Status.Kept, first.Status);
            var second = j.Verdicts.Last();
            Assert.Equal(SplitRuleV4.Rule.None, second.Rule);
            Assert.Equal(SplitRuleV4.Status.KeepsKind, second.Status);
        }

        // catches: G2a no longer holding braking passes whose stay is not real before a fence
        // (as revision 2: both passes held).
        [Fact]
        public void G2a_StillHolds_TwoBrakingPassesThatEndAtAFenceBeforeGoingAround()
        {
            double c1 = 0.3 * KerbinPeriod(2000000), c2 = 0.2 * KerbinPeriod(1200000);
            Recording rec = Build("a6f", 0, MunReturn(Rails(c1, "Kerbin", 2000000, 0.2), Burn(60),
                Rails(c2 + 3000, "Kerbin", 1200000, 0.05)));
            var j = SplitRuleV4.Judge(WithFence(rec, BrakingEnd + c1 + 60 + c2), new SplitRuleV4.Options());
            output.WriteLine(Dump(j));
            var a6 = j.Verdicts.Where(x => x.Rule == SplitRuleV4.Rule.A6).ToList();
            Assert.Equal(2, a6.Count);
            Assert.All(a6, x => Assert.Equal("G2a", x.Reason));
            Assert.All(a6, x => Assert.False(x.StayReal));
        }

        // catches: G2a no longer holding the first step of a sibling leg read by hindsight: a large
        // aim step from the return path whose stretch ends at the SOI change into Minmus.
        [Fact]
        public void G2a_StillHolds_AnAimStepWhoseStretchEndsAtAnSoiChange()
        {
            double c1 = 3000;
            double t2 = BrakingEnd + c1 + 60;
            var j = Judge(Build("aim", 0, MunReturn(Rails(c1, "Kerbin", 3000000, 0.1), Burn(60),
                InsideSoiOf(3000, "Minmus", t2), Rails(5000, "Minmus", -300000, 1.4, -2.0))));
            output.WriteLine(Dump(j));
            var a6 = j.Verdicts.Single(x => x.Rule == SplitRuleV4.Rule.A6);
            Assert.Equal("G2a", a6.Reason);
            Assert.False(a6.StayReal);
            Assert.Contains(j.Verdicts, x => x.Reason == "G2:Minmus");
        }

        // Revision 4 (3.6, decision 6): a capture (A2) after arriving from a child into a kept
        // orbit (the Duna capture after Ike) is released like the A6 by default; the one switch
        // ReleaseArrivalsWithARealStay = false restores revision 3, where only A6 is released.
        // catches: the release not reaching every arriving rule, or the switch not restoring
        // revision 3.
        [Fact]
        public void G2a_ACaptureAfterArrivingFromAChild_IntoAKeptOrbit_ReleasedUnlessTheSwitchIsOff()
        {
            Func<bool, SplitRuleV4.CutCandidate> run = release => SplitRuleV4.Judge(Line(Build("a2c", 0, MunOrbit(2000), Burn(60, "Mun"), MunDeparture(3000),
                Rails(20000, "Kerbin", -5000000, 1.3, 0.3), Burn(200), Rails(30000, "Kerbin", 3000000, 0.1))),
                new SplitRuleV4.Options { ReleaseArrivalsWithARealStay = release })
                .Verdicts.Single(x => x.M.Body == "Kerbin");
            var on = run(true);
            Assert.Equal(SplitRuleV4.Rule.A2, on.Rule);
            Assert.Equal(SplitRuleV4.Status.Kept, on.Status);
            Assert.True(on.StayReal);
            var off = run(false);
            Assert.Equal(SplitRuleV4.Rule.A2, off.Rule);
            Assert.Equal("G2a", off.Reason);
            Assert.True(new SplitRuleV4.Options().ReleaseArrivalsWithARealStay);
        }

        // catches: braking that still falls read as an arrival maneuver: from a clear return path
        // it is a deorbit (L2, cut under both variants, G2a never holds a falling coast after); on
        // a return whose periapsis is already in the air it keeps the kind (as revision 2).
        [Fact]
        public void A6_BrakingThatStillFalls_IsNoArrivalManeuver()
        {
            foreach (var v in new[] { SplitRuleV4.Variant.A, SplitRuleV4.Variant.W })
            {
                var l2 = Judge(Build("bf", 0, MunReturn(Falling(3000))), v).Verdicts.Single(x => x.M.Body == "Kerbin");
                Assert.Equal(SplitRuleV4.Rule.L2, l2.Rule);
                Assert.Equal(SplitRuleV4.Status.Kept, l2.Status);
                var ff = Judge(Build("bff", 0, MunOrbit(2000), Burn(60, "Mun"), MunDeparture(3000),
                    Rails(20000, "Kerbin", 5000000, 0.9, 2.0), Burn(200), Falling(3000)), v);
                Assert.DoesNotContain(ff.Verdicts, x => x.M.Body == "Kerbin" && x.Rule != SplitRuleV4.Rule.None);
            }
        }

        // catches: a small trim on a transfer that already meets the target cut as a departure.
        [Fact]
        public void Correction_ASmallTrimOnTheWay_IsNotCut()
        {
            S leg = KickToward(300, 3060, 12000000, true);
            S trim = leg;
            trim.Duration = 20000;
            var rec = Build("corr", 0, Lko(3000), Burn(60), leg, Burn(10), trim);
            var j = Judge(rec);
            output.WriteLine(Dump(j));
            Assert.Equal(SplitRuleV4.Rule.L1, j.Verdicts[0].Rule);
            Assert.Equal(SplitRuleV4.Status.Correction, j.Verdicts[1].Status);
        }

        // catches: burns 120 s apart split into two maneuvers, or a tap read as a burn.
        [Fact]
        public void Maneuver_BurnsWithin120sAreOne_ATapIsCoast()
        {
            var j = Judge(Build("group", 0, Lko(3000), Burn(30), Coast(100), Burn(30), KickToward(20000, 3160, 12000000, true)));
            Assert.Single(j.Maneuvers);
            Assert.Equal(2, j.Maneuvers[0].Burns);
            var tap = Judge(Build("tap", 0, Lko(3000), Burn(0.3), Lko(3000)));
            Assert.Empty(tap.Maneuvers);
        }

        // catches: an unknown side producing a candidate.
        [Fact]
        public void UnknownSide_NoCandidate()
        {
            var j = Judge(Build("unk", 0, Coast(300), Burn(60), Coast(300)));
            Assert.Single(j.Maneuvers);
            Assert.Equal(SplitRuleV4.Status.Unjudged, j.Verdicts[0].Status);
            Assert.Equal("unknown-side", j.Verdicts[0].Reason);
        }

        // ------------------------------------------------------------------ guards

        // catches: an escape from the Mun onto a clear Kerbin path cut under variant A (G1a), or held under W.
        [Fact]
        public void G1a_EscapeBeforeAim_HeldUnderA_CutUnderW()
        {
            Func<Recording> make = () => Build("g1a", 0, MunOrbit(3000), Burn(60, "Mun"), MunDeparture(3000),
                Rails(20000, "Kerbin", 8000000, 0.3, 2.0));
            var a = Only(Judge(make(), SplitRuleV4.Variant.A));
            Assert.Equal(SplitRuleV4.Rule.L1, a.Rule);
            Assert.Equal("G1a", a.Reason);
            var w = Only(Judge(make(), SplitRuleV4.Variant.W));
            Assert.Equal(SplitRuleV4.Status.Kept, w.Status);
        }

        // catches: a Mun departure whose first Kerbin evidence meets Minmus cut (G1, both variants).
        [Fact]
        public void G1_DepartureTowardASibling_HeldUnderBothVariants()
        {
            foreach (var v in new[] { SplitRuleV4.Variant.A, SplitRuleV4.Variant.W })
            {
                var c = Only(Judge(Build("g1", 0, MunOrbit(3000), Burn(60, "Mun"), MunDeparture(3000),
                    InsideSoiOf(20000, "Minmus", 6060)), v));
                Assert.Equal(SplitRuleV4.Rule.L1, c.Rule);
                Assert.Equal("G1:Minmus", c.Reason);
            }
        }

        // catches: a planet departure whose way out passes one of the planet's own moons read as
        // not leaving the planet (the coast after M runs to the next maneuver, 3.1, across SOIs;
        // fixture eve-orbit-recorded, its Mun flyby on the way to Eve).
        [Fact]
        public void G1_DepartureWithAMoonFlybyOnTheWayOut_IsStillADeparture()
        {
            Func<S, Recording> make = sunLeg => Build("fb", 0, Lko(3000), Burn(60),
                Rails(5000, "Kerbin", -2000000, 1.5, 0.3), MunDeparture(3000),
                Rails(20000, "Kerbin", -2000000, 1.5, 1.0), sunLeg);
            S clear = Rails(30000, "Sun", 15000000000, 0.05);
            var a = Judge(make(clear), SplitRuleV4.Variant.A).Verdicts.First(c => c.Rule == SplitRuleV4.Rule.L1);
            Assert.Equal("G1a", a.Reason);
            var w = Judge(make(clear), SplitRuleV4.Variant.W).Verdicts.First(c => c.Rule == SplitRuleV4.Rule.L1);
            Assert.Equal(SplitRuleV4.Status.Kept, w.Status);
            var meets = Judge(make(InsideSoiOf(30000, "Duna", 31060, 0.001)), SplitRuleV4.Variant.W)
                .Verdicts.First(c => c.Rule == SplitRuleV4.Rule.L1);
            Assert.Equal("G1:Duna", meets.Reason);
        }

        // catches: a departure whose Kerbin leg has no orbit evidence cut (G1 missing holds).
        [Fact]
        public void G1_MissingEvidenceInTheParent_Held()
        {
            var c = Only(Judge(Build("g1m", 0, MunOrbit(3000), Burn(60, "Mun"), MunDeparture(3000), Coast(500))));
            Assert.Equal("G1-missing", c.Reason);
        }

        // The second reviewer shape (design 7.3 step 3): Mun orbit, escape onto a clear Kerbin
        // path, an aim burn at Minmus in Kerbin's SOI, arrival and capture at Minmus.
        internal static Recording EscapeThenAim(string id)
            => Build(id, 0, MunOrbit(3000), Burn(60, "Mun"), MunDeparture(3000),
                Rails(20000, "Kerbin", 8000000, 0.3, 2.0), Burn(60), InsideSoiOf(20000, "Minmus", 26120),
                Rails(5000, "Minmus", -300000, 1.4, -2.0), Burn(60, "Minmus"), Rails(5000, "Minmus", 100000, 0.05));

        // catches: the escape-then-aim trip cut anywhere under variant A (one row), or the aim
        // burn / capture cut under W (G2, G3).
        [Fact]
        public void ReviewerShape_EscapeThenAim_OneRowUnderA_EscapeCutUnderW()
        {
            var a = Judge(EscapeThenAim("eta"), SplitRuleV4.Variant.A);
            var w = Judge(EscapeThenAim("eta"), SplitRuleV4.Variant.W);
            output.WriteLine("A: " + Dump(a));
            output.WriteLine("W: " + Dump(w));
            Assert.Empty(a.Kept);
            var cands = a.Verdicts.Where(c => c.Rule != SplitRuleV4.Rule.None).ToList();
            Assert.Equal(new[] { "G1a", "G2:Minmus", "G3:Mun" }, cands.Select(c => c.Reason).ToArray());
            Assert.Single(w.Kept);
            Assert.Equal(SplitRuleV4.Rule.L1, w.Kept.First().Rule);
            Assert.Equal(3000.0, w.Kept.First().CutUT);
        }

        // The first reviewer shape: a multi-kick departure whose early kicks cross the Mun's band
        // and meet nothing; the last kick meets the Mun (R-KICKS: a cut at that kick only).
        internal static Recording MultiKick(string id)
            => Build(id, 0, Lko(3000), Burn(30), KickToward(60000, 3030, 9000000, false), Burn(30),
                KickToward(60000, 63060, 11000000, false), Burn(30), KickToward(30000, 123090, 12000000, true));

        // catches: a cut at an early kick that only crosses a band, or no cut at the kick that meets the target.
        [Fact]
        public void ReviewerShape_MultiKick_CutOnlyAtTheKickThatMeetsTheTarget()
        {
            var j = Judge(MultiKick("mk"));
            output.WriteLine(Dump(j));
            Assert.Equal(3, j.Maneuvers.Count);
            Assert.Equal(SplitRuleV4.Status.KeepsKind, j.Verdicts[0].Status);
            Assert.Equal(SplitRuleV4.Status.KeepsKind, j.Verdicts[1].Status);
            Assert.Equal(SplitRuleV4.Rule.L1, j.Verdicts[2].Rule);
            Assert.Equal(SplitRuleV4.Status.Kept, j.Verdicts[2].Status);
            Assert.Equal(123060.0, j.Verdicts[2].CutUT);
        }

        // Re-aim on the two reviewer shapes: the v2 rows' verdicts against the same rows
        // partitioned at the v4 cuts (report; the escape-then-aim trip must keep its verdict
        // under variant A, which makes no cut there).
        [Fact]
        public void ReviewerShapes_Reaim_VariantAKeepsTheVersionTwoVerdict()
        {
            var bodies = new OptimizerBurnCutsPhase0Tests.StockBodies();
            var sb = new StringBuilder();
            foreach (var make in new Func<string, Recording>[] { EscapeThenAim, MultiKick })
            {
                foreach (var v in new[] { SplitRuleV4.Variant.A, SplitRuleV4.Variant.W })
                {
                    OptimizerRepeatPassSweepTests.Reset();
                    Recording rec = make("rs-" + v);
                    rec.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionPassRules;
                    OptimizerSplitShapes.CommitAlone(rec);
                    CommittedListOptimizer.RunOptimizationPass();
                    var v2 = SplitRuleV4Phase0Tests.ReaimKeys(bodies, null, null);
                    var cuts = new Dictionary<string, List<double>>();
                    foreach (RecordingTree t in SplitRuleV4Phase0Tests.Trees())
                        foreach (var line in CheckedLines(t, null))
                            foreach (var c in SplitRuleV4.Judge(line, new SplitRuleV4.Options { Variant = v, Log = false }).Kept)
                            {
                                if (c.CutRec == null || c.AtPieceEdge) continue;
                                if (!cuts.TryGetValue(c.CutRec.RecordingId, out var l)) cuts[c.CutRec.RecordingId] = l = new List<double>();
                                l.Add(c.CutUT);
                            }
                    var v4 = SplitRuleV4Phase0Tests.ReaimKeys(bodies, cuts, null);
                    foreach (var kv in v2)
                    {
                        v4.TryGetValue(kv.Key, out string x);
                        sb.AppendLine(rec.RecordingId + " " + v + ": v2 " + (kv.Value ?? "faithful") + " | v4 " + (x ?? "faithful")
                            + " cuts=" + cuts.Values.Sum(l => l.Count));
                        if (make == EscapeThenAim && v == SplitRuleV4.Variant.A) Assert.Equal(kv.Value, x);
                    }
                }
            }
            output.WriteLine(sb.ToString());
            SplitRuleV4Phase0Tests.WriteScratch("reaim-reviewer-shapes.md", sb);
        }

        // catches: G3 missing at a capture reached from a sibling.
        [Fact]
        public void G3_CaptureAtABodyReachedFromASibling_Held()
        {
            var j = Judge(EscapeThenAim("g3"), SplitRuleV4.Variant.W);
            var c = j.Verdicts.Single(x => x.Rule == SplitRuleV4.Rule.A2);
            Assert.Equal("G3:Mun", c.Reason);
        }

        // ------------------------------------------------------------------ fences and tiers

        private static SplitRuleV4.LineInput WithFence(Recording rec, double ut, ConfigNode snapshot = null)
        {
            var line = Line(rec);
            var f = new SplitRuleV4.Fence { UT = ut, Kind = SplitRuleV4.FenceKind.Split, RecordingContinues = true };
            if (snapshot != null) f.Snapshots.Add(snapshot);
            line.Fences.Add(f);
            return line;
        }

        private static ConfigNode OrbitSnapshot(double epoch, double sma, double ecc, int refIndex = 1, string sit = "ORBITING")
        {
            var v = new ConfigNode("VESSEL");
            v.AddValue("sit", sit);
            var o = v.AddNode("ORBIT");
            o.AddValue("SMA", sma.ToString("R", Ic));
            o.AddValue("ECC", ecc.ToString("R", Ic));
            o.AddValue("INC", "0");
            o.AddValue("LPE", "0");
            o.AddValue("LAN", "0");
            o.AddValue("MNA", "1");
            o.AddValue("EPH", epoch.ToString("R", Ic));
            o.AddValue("REF", refIndex.ToString(Ic));
            return v;
        }

        // catches: the snapshot tier not deciding an insertion that a separation 1 s later cuts
        // short (2.1), or deciding one without a usable snapshot.
        [Fact]
        public void SnapshotTier_InsertionThenSeparationOneSecondLater()
        {
            Func<Recording> make = () => Build("snap", 0, Suborbital(200), Burn(60), Coast(1), Coast(3000));
            var none = SplitRuleV4.Judge(WithFence(make(), 261), new SplitRuleV4.Options());
            Assert.Equal(SplitRuleV4.Status.Unjudged, none.Verdicts[0].Status);
            var snap = SplitRuleV4.Judge(WithFence(make(), 261, OrbitSnapshot(261.5, 690000, 0.01)), new SplitRuleV4.Options());
            Assert.Equal(SplitRuleV4.Rule.A1, snap.Verdicts[0].Rule);
            Assert.Equal(SplitRuleV4.Tier.Snapshot, snap.Verdicts[0].AfterTier);
            var late = SplitRuleV4.Judge(WithFence(make(), 261, OrbitSnapshot(264, 690000, 0.01)), new SplitRuleV4.Options());
            Assert.Equal(SplitRuleV4.Status.Unjudged, late.Verdicts[0].Status);
            var landed = SplitRuleV4.Judge(WithFence(make(), 261, OrbitSnapshot(261.5, 690000, 0.01, 1, "LANDED")), new SplitRuleV4.Options());
            Assert.Equal(SplitRuleV4.Status.Unjudged, landed.Verdicts[0].Status);
            var off = SplitRuleV4.Judge(WithFence(make(), 261, OrbitSnapshot(261.5, 690000, 0.01)), new SplitRuleV4.Options { UseSnapshotTier = false });
            Assert.Equal(SplitRuleV4.Status.Unjudged, off.Verdicts[0].Status);
        }

        // catches: a fence inside a burn not splitting it, or a maneuver spanning a fence.
        [Fact]
        public void Fence_InsideABurn_SplitsIt_AndAManeuverNeverSpansOne()
        {
            var split = SplitRuleV4.Judge(WithFence(Build("fb", 0, Lko(3000), Burn(60), KickToward(20000, 3060, 12000000, true)), 3010),
                new SplitRuleV4.Options());
            Assert.Equal(2, split.Maneuvers.Count);
            Assert.Equal(3010.0, split.Maneuvers[0].End);
            Assert.Equal(3010.0, split.Maneuvers[1].Start);
            // A burn ending 30 s before a staging and one starting 40 s after it.
            var span = SplitRuleV4.Judge(WithFence(Build("fs", 0, Lko(3000), Burn(60), Coast(70), Burn(60), KickToward(20000, 3190, 12000000, true)), 3090),
                new SplitRuleV4.Options());
            Assert.Equal(2, span.Maneuvers.Count);
            var whole = SplitRuleV4.Judge(Line(Build("fs2", 0, Lko(3000), Burn(60), Coast(70), Burn(60), KickToward(20000, 3190, 12000000, true))),
                new SplitRuleV4.Options());
            Assert.Single(whole.Maneuvers);
        }

        // R4, synthetic (design 3.2): the maneuver before a fence judged on the whole line and on
        // the line a Re-Fly from that fence leaves (the recording cut at the fence by the real
        // SplitAtUT, the fork a different future) gives the same verdict. Report the verdicts.
        [Fact]
        public void R4_FenceSpanningManeuver_TruncatedLineGivesTheSameVerdict()
        {
            // A sample exactly at the fence: the real cut then copies it instead of interpolating
            // (Quaternion.Slerp is an engine call the mono test host cannot run).
            Func<Recording> make = () => WithSampleAt(
                Build("r4", 0, Lko(3000), Burn(60), Coast(70), Burn(60), KickToward(20000, 3190, 12000000, true)), 3090);
            var whole = SplitRuleV4.Judge(WithFence(make(), 3090), new SplitRuleV4.Options());
            Recording head = make();
            Recording tip = RecordingOptimizer.SplitAtUT(head, 3090);
            Assert.NotNull(tip);
            var fork = SplitRuleV4Phase0Tests.DifferentFork("r4fork", head, 3090, "Kerbin");
            var line = new SplitRuleV4.LineInput { Key = "t/r4", TreeId = "t" };
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = head });
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = fork, IsFork = true });
            line.Fences.Add(new SplitRuleV4.Fence { UT = 3090, Kind = SplitRuleV4.FenceKind.Fork });
            var refly = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
            string a = Before(whole, 3090), b = Before(refly, 3090);
            output.WriteLine("whole:  " + a);
            output.WriteLine("re-fly: " + b);
            Assert.Equal(a, b);
        }

        private static Recording WithSampleAt(Recording rec, double ut)
        {
            foreach (TrackSection s in rec.TrackSections)
            {
                if (s.frames == null || s.frames.Count < 2 || ut <= s.startUT || ut >= s.endUT) continue;
                TrajectoryPoint p = s.frames[0];
                p.ut = ut;
                s.frames.Insert(1, p);
                int i = rec.Points.FindIndex(q => q.ut > ut);
                rec.Points.Insert(i < 0 ? rec.Points.Count : i, p);
            }
            return rec;
        }

        private static string Before(SplitRuleV4.Judgment j, double ut)
            => string.Join(";", j.Verdicts.Where(c => c.M.End <= ut + 1e-3).Select(c => c.Rule + ":" + c.Status + ":" + c.Reason));

        // catches: the terminal orbit read when it is older than the last burn or on another
        // body (5.1), or not read when it passes.
        [Fact]
        public void TerminalTier_ChecksOfFivePointOne()
        {
            Func<double, string, Recording> make = (epoch, body) =>
            {
                var r = Build("term", 0, Suborbital(200), Burn(60), Coast(30));
                r.TerminalStateValue = TerminalState.Orbiting;
                r.TerminalOrbitBody = body;
                r.TerminalOrbitSemiMajorAxis = 690000;
                r.TerminalOrbitEccentricity = 0.01;
                r.TerminalOrbitEpoch = epoch;
                return r;
            };
            var ok = Judge(make(290, "Kerbin"), terminalReadable: true);
            Assert.Equal(SplitRuleV4.Rule.A1, ok.Verdicts[0].Rule);
            Assert.Equal(SplitRuleV4.Tier.Terminal, ok.Verdicts[0].AfterTier);
            Assert.Equal(SplitRuleV4.Status.Unjudged, Judge(make(250, "Kerbin"), terminalReadable: true).Verdicts[0].Status);
            Assert.Equal(SplitRuleV4.Status.Unjudged, Judge(make(400, "Kerbin"), terminalReadable: true).Verdicts[0].Status);
            Assert.Equal(SplitRuleV4.Status.Unjudged, Judge(make(290, "Mun"), terminalReadable: true).Verdicts[0].Status);
            Assert.Equal(SplitRuleV4.Status.Unjudged, Judge(make(290, "Kerbin"), terminalReadable: false).Verdicts[0].Status);
        }

        // catches: a candidate within 45 s of the line's end kept.
        [Fact]
        public void Spacing_ACandidateNearTheLineEndIsDropped()
        {
            var c = Only(Judge(Build("sp", 0, Suborbital(200), Burn(60), Lko(30))));
            Assert.Equal(SplitRuleV4.Status.Spacing, c.Status);
        }

        // catches: a held altitude not deciding a physics coast, or one that does not hold deciding it.
        [Fact]
        public void HeldTier_APhysicsCoastWhoseAltitudeHolds()
        {
            var rec = Build("held", 0, Suborbital(200), Burn(60), Coast(3000));
            var s = rec.TrackSections[2];
            s.minAltitude = 100000f;
            s.maxAltitude = 100050f;
            rec.TrackSections[2] = s;
            var c = Only(Judge(rec));
            Assert.Equal(SplitRuleV4.Rule.A1, c.Rule);
            Assert.Equal(SplitRuleV4.Tier.Held, c.AfterTier);
        }

        // ------------------------------------------------------------------ the line

        // catches: the line keeping a superseded TIP, missing the fork, or reading the fork's start as a chain step.
        [Fact]
        public void BuildLines_HeadThenFork_TheOldSideSkipped()
        {
            var tree = new RecordingTree { Id = "tl", TreeName = "tl" };
            Recording head = Build("head", 0, Lko(100));
            head.ChainId = "c"; head.ChainIndex = 0;
            Recording tip = Build("tip", 100, Lko(100));
            tip.ChainId = "c"; tip.ChainIndex = 1;
            Recording fork = Build("fork", 100, Lko(50));
            Recording debris = Build("deb", 50, Lko(10));
            debris.IsDebris = true;
            foreach (var r in new[] { head, tip, fork, debris }) tree.AddOrReplaceRecording(r);
            var rels = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { RelationId = "r", OldRecordingId = "tip", NewRecordingId = "fork", UT = 100 },
            };
            var lines = CheckedLines(tree, rels);
            Assert.Single(lines);
            Assert.Equal(new[] { "head", "fork" }, lines[0].Pieces.Select(p => p.Rec.RecordingId).ToArray());
            Assert.True(lines[0].Pieces[1].IsFork);
            Assert.False(lines[0].Pieces[1].EntersByChain);
            Assert.Contains(lines[0].Fences, f => f.Kind == SplitRuleV4.FenceKind.Fork && f.UT == 100);
        }

        // catches: a stage separation that drops only debris read as a fence, or one that
        // releases a probe not read as one; the continuation's snapshot first.
        [Fact]
        public void BuildLines_FenceOnlyWhereTwoNonDebrisVesselsFollow()
        {
            foreach (bool probe in new[] { false, true })
            {
                var tree = new RecordingTree { Id = "tf" + probe, TreeName = "tf" };
                Recording a = Build("a", 0, Lko(100));
                a.ChildBranchPointId = "bp";
                Recording b = Build("b", 100, Lko(100));
                b.ParentBranchPointId = "bp";
                b.GhostVisualSnapshot = new ConfigNode("VESSEL");
                Recording c = Build("c", 100, Lko(100));
                c.VesselPersistentId = 99;
                c.IsDebris = !probe;
                c.ParentBranchPointId = "bp";
                foreach (var r in new[] { a, b, c }) tree.AddOrReplaceRecording(r);
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "bp", UT = 100, Type = BranchPointType.JointBreak, SplitCause = "DECOUPLE",
                    ParentRecordingIds = new List<string> { "a" }, ChildRecordingIds = new List<string> { "b", "c" },
                });
                var line = CheckedLines(tree, null).Single(l => l.Pieces[0].Rec.RecordingId == "a");
                Assert.Equal(new[] { "a", "b" }, line.Pieces.Select(p => p.Rec.RecordingId).ToArray());
                Assert.Equal(probe ? 1 : 0, line.Fences.Count);
                if (probe) Assert.Same(b.GhostVisualSnapshot, line.Fences[0].Snapshots[0]);
            }
        }

        // ------------------------------------------------------------------ revision 3: the Re-Fly shape

        // The splitter's shape after a Re-Fly at a separation the line flies on through: HEAD
        // (the insertion burn ends at the separation at 260), TIP from the rewind instant, the
        // separation on TIP when the rewind instant is the separation's own
        // (SplitParentLinks.BelongsToTail), else on HEAD, and the fork from the rewind instant.
        private static SplitRuleV4.LineInput ReFlyLine(double forkStart, bool bpOnTip, ConfigNode probeSnapshot,
            out SplitRuleV4.LineInput whole)
        {
            const double splitUT = 260;
            var tree = new RecordingTree { Id = "rf", TreeName = "rf" };
            Recording head = forkStart > splitUT
                ? Build("head", 0, Suborbital(200), Burn(60), Coast(forkStart - splitUT))
                : Build("head", 0, Suborbital(200), Burn(60));
            head.ChainId = "c"; head.ChainIndex = 0;
            Recording tip = Build("tip", forkStart, Coast(3000));
            tip.ChainId = "c"; tip.ChainIndex = 1;
            Recording fork = Build("fork", forkStart, Coast(3000));
            Recording probe = Build("probe", splitUT, Lko(100));
            probe.VesselPersistentId = 77;
            probe.ParentBranchPointId = "bp";
            probe.GhostVisualSnapshot = probeSnapshot;
            foreach (var r in new[] { head, tip, fork, probe }) tree.AddOrReplaceRecording(r);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp", UT = splitUT, Type = BranchPointType.JointBreak, SplitCause = "DECOUPLE",
                ParentRecordingIds = new List<string> { bpOnTip ? "tip" : "head" }, ChildRecordingIds = new List<string> { "probe" },
            });
            var rels = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { RelationId = "r", OldRecordingId = "tip", NewRecordingId = "fork", UT = forkStart },
            };

            var wtree = new RecordingTree { Id = "rfw", TreeName = "rfw" };
            Recording origin = Build("origin", 0, Suborbital(200), Burn(60), Coast(3000 + forkStart - splitUT));
            Recording wprobe = Build("probe", splitUT, Lko(100));
            wprobe.VesselPersistentId = 77;
            wprobe.ParentBranchPointId = "bp";
            wprobe.GhostVisualSnapshot = probeSnapshot;
            wtree.AddOrReplaceRecording(origin);
            wtree.AddOrReplaceRecording(wprobe);
            wtree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp", UT = splitUT, Type = BranchPointType.JointBreak, SplitCause = "DECOUPLE",
                ParentRecordingIds = new List<string> { "origin" }, ChildRecordingIds = new List<string> { "probe" },
            });
            whole = CheckedLines(wtree, null).Single(l => l.Pieces[0].Rec.RecordingId == "origin");
            return CheckedLines(tree, rels).Single(l => l.Pieces[0].Rec.RecordingId == "head");
        }

        // Revision 3, tier 5 at a fork: a Re-Fly at the separation's own instant re-parents the
        // separation to TIP; it stays a fence of HEAD's line (the past the fork shares) and its
        // snapshot decides the insertion as on the whole line. The fork's first coast reads it too.
        // catches: the separation lost from the Re-Fly line (R4 on the real splitter shape), or a
        // fork fence that does not carry its separation's snapshot.
        [Fact]
        public void ReFly_SeparationReparentedToTip_IsStillAFence_AndItsSnapshotDecides()
        {
            ConfigNode snap = OrbitSnapshot(260.2, 690000, 0.01);
            var line = ReFlyLine(260, true, snap, out var whole);
            Assert.Equal(new[] { "head", "fork" }, line.Pieces.Select(p => p.Rec.RecordingId).ToArray());
            Assert.Equal(new[] { SplitRuleV4.FenceKind.Split, SplitRuleV4.FenceKind.Fork }, line.Fences.Select(f => f.Kind).ToArray());
            Assert.Same(snap, line.Fences[0].Snapshots.Single());
            Assert.Same(snap, line.Fences[1].Snapshots.Single());
            Assert.Equal(260.0, line.Fences[1].SnapshotUT);
            var j = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
            var w = SplitRuleV4.Judge(whole, new SplitRuleV4.Options());
            output.WriteLine("whole:  " + Dump(w));
            output.WriteLine("re-fly: " + Dump(j));
            var c = j.Verdicts[0];
            Assert.Equal(SplitRuleV4.Rule.A1, c.Rule);
            Assert.Equal(SplitRuleV4.Tier.Snapshot, c.AfterTier);
            Assert.Equal(SplitRuleV4.Status.Kept, c.Status);
            Assert.Equal(Before(w, 260), Before(j, 260));
            int fi = j.Items.FindIndex(it => it.Type == SplitRuleV4.LineItemType.Fence && it.Fence.Kind == SplitRuleV4.FenceKind.Fork);
            Assert.Equal(SplitRuleV4.Tier.Snapshot, j.Items[fi + 1].StartFact.Tier);
        }

        // The production shape: a foreground breakup's rewind point is authored after the crash
        // coalescer window (0.5 s), so the separation stays on HEAD and the fork starts later.
        // catches: the fork fence not carrying a separation within 2 s before it, carrying one
        // further back, or HEAD's short tail after the cut dropping the cut by the halves test.
        [Fact]
        public void ReFly_AtTheCoalescerRewindPoint_TheSeparationStaysOnHead()
        {
            ConfigNode snap = OrbitSnapshot(260.2, 690000, 0.01);
            var line = ReFlyLine(260 + CrashCoalescer.DefaultCoalesceWindow, false, snap, out var whole);
            Assert.Equal(new[] { SplitRuleV4.FenceKind.Split, SplitRuleV4.FenceKind.Fork }, line.Fences.Select(f => f.Kind).ToArray());
            Assert.Equal(260.0, line.Fences[1].SnapshotUT);
            Assert.Same(snap, line.Fences[1].Snapshots.Single());
            var w = SplitRuleV4.Judge(whole, new SplitRuleV4.Options());
            var old = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
            Production(line, w);
            var j = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
            output.WriteLine("whole:      " + Dump(w));
            output.WriteLine("old (HEAD pending, reported): " + Dump(old));
            output.WriteLine("production: " + Dump(j));
            Assert.Equal(SplitRuleV4.Status.Kept, w.Verdicts[0].Status);
            Assert.Equal(KeptBefore(w, line.OrganizedUntilUT), KeptBefore(j, line.OrganizedUntilUT));
            Assert.Equal("organized", j.Verdicts[0].Reason);

            var late = ReFlyLine(263, false, snap, out _);
            Assert.Empty(late.Fences.Single(f => f.Kind == SplitRuleV4.FenceKind.Fork).Snapshots);
        }

        // catches: a split whose continuation a fork replaced reading another vessel's snapshot
        // (or the fork's), or a debris-only split read as a fence because the replaced
        // continuation counted as a released vessel.
        [Fact]
        public void ReFly_ContinuationSupersededByAFork_ReadsTheOldChildsSnapshot()
        {
            foreach (bool probe in new[] { false, true })
            {
                var tree = new RecordingTree { Id = "rc" + probe, TreeName = "rc" };
                Recording a = Build("a", 0, Suborbital(200), Burn(60));
                a.ChildBranchPointId = "bp";
                Recording b = Build("b", 260, Coast(3000));
                b.ParentBranchPointId = "bp";
                b.GhostVisualSnapshot = OrbitSnapshot(260.1, 690000, 0.01);
                Recording c = Build("c", 260, Lko(100));
                c.VesselPersistentId = 99;
                c.IsDebris = !probe;
                c.ParentBranchPointId = "bp";
                c.GhostVisualSnapshot = OrbitSnapshot(260.1, 700000, 0.02);
                Recording fork = Build("fork", 260, Coast(3000));
                foreach (var r in new[] { a, b, c, fork }) tree.AddOrReplaceRecording(r);
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "bp", UT = 260, Type = BranchPointType.JointBreak, SplitCause = "DECOUPLE",
                    ParentRecordingIds = new List<string> { "a" }, ChildRecordingIds = new List<string> { "c", "b" },
                });
                var rels = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation { RelationId = "r", OldRecordingId = "b", NewRecordingId = "fork", UT = 260 },
                };
                var line = CheckedLines(tree, rels).Single(l => l.Pieces[0].Rec.RecordingId == "a");
                Assert.Equal(new[] { "a", "fork" }, line.Pieces.Select(p => p.Rec.RecordingId).ToArray());
                var split = line.Fences.Where(f => f.Kind == SplitRuleV4.FenceKind.Split).ToList();
                Assert.Equal(probe ? 1 : 0, split.Count);
                if (!probe) continue;
                Assert.False(split[0].RecordingContinues);
                Assert.Same(b.GhostVisualSnapshot, split[0].Snapshots.Single());
            }
        }

        // Revision 4 (decision 5): the revision-3 rule "the Re-Fly cut is a row boundary only
        // after it" is gone. On the production reading HEAD is organized (its commit cut it), so
        // a maneuver before the Re-Fly cut is read from its prior cuts and nothing re-judges it;
        // the Re-Fly cut (the organized end) spaces the fork's cuts like any row boundary.
        // catches: a prior cut 20 s before the Re-Fly cut lost on the production reading, or a
        // cut 30 s after it kept.
        [Fact]
        public void ReFly_ProductionReading_HeadKeepsItsCuts_TheForkIsSpacedFromTheReFlyCut()
        {
            var whole = Judge(Build("w", 0, Suborbital(200), Burn(60), Lko(3000)));
            Recording head = Build("head", 0, Suborbital(200), Burn(60), Lko(20));
            Recording fork = Build("fork", 280, Lko(30), Burn(30), Falling(1000));
            var line = new SplitRuleV4.LineInput { Key = "t/head", TreeId = "t" };
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = head });
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = fork, IsFork = true });
            line.Fences.Add(new SplitRuleV4.Fence { UT = 280, Kind = SplitRuleV4.FenceKind.Fork });
            var old = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
            Production(line, whole);
            var j = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
            output.WriteLine("whole:      " + Dump(whole));
            output.WriteLine("old (HEAD pending, reported): " + Dump(old));
            output.WriteLine("production: " + Dump(j));
            Assert.Equal(SplitRuleV4.Status.Kept, whole.Verdicts[0].Status);
            Assert.Equal(KeptBefore(whole, 280), KeptBefore(j, 280));
            Assert.Equal("organized", j.Verdicts[0].Reason);
            var l2 = j.Verdicts.Single(x => x.Rule == SplitRuleV4.Rule.L2);
            Assert.Equal(310.0, l2.CutUT);
            Assert.Equal(SplitRuleV4.Status.Spacing, l2.Status);
            Assert.Contains("280.0", l2.Reason);
        }

        /// <summary>The production reading of a Re-Fly line whose HEAD is organized (3.2): the
        /// organized rows reach the end of the piece before the fork (or <paramref name="ce"/>),
        /// the whole line's kept cuts before it are the prior cuts. HEAD's end is not a commit
        /// end (revision 5): its commit saw the separation there, not a line end.</summary>
        private static SplitRuleV4.LineInput Production(SplitRuleV4.LineInput line, SplitRuleV4.Judgment whole, double ce = double.NaN)
        {
            if (double.IsNaN(ce))
            {
                int fi = line.Pieces.FindIndex(p => p.IsFork);
                ce = line.Pieces[fi - 1].Rec.EndUT;
            }
            line.OrganizedUntilUT = ce;
            foreach (var c in whole.Kept)
                if (c.CutUT <= ce + 1e-3) line.PriorCuts.Add(new SplitRuleV4.PriorCut { UT = c.CutUT, Rule = c.Rule });
            return line;
        }

        private static string KeptBefore(SplitRuleV4.Judgment j, double ut)
            => string.Join(";", j.Verdicts.Where(c => c.M.End <= ut + 1e-3 && c.Status == SplitRuleV4.Status.Kept)
                .Select(c => c.CutUT.ToString("R", Ic) + ":" + c.Rule));

        private static string From(SplitRuleV4.Judgment j, double ut)
            => string.Join(";", j.Verdicts.Where(c => c.M.Start >= ut - 1e-3)
                .Select(c => c.Rule + ":" + c.Status + ":" + c.Reason + ":" + c.BeforeTier + "/" + c.AfterTier));

        // ------------------------------------------------------------------ revision 4: the review's findings

        // Finding 1 (reproduced): on the production Re-Fly reading the fences at the fork's
        // start are Split, Fork and CommittedEnd at one instant. Revision 3 read tier 5 only from
        // the next item, the CommittedEnd, so the fork's first maneuver read "? -> R
        // unknown-side" (here O -> F, a deorbit). The fences at one instant are now read as one cluster: the fork's first
        // coast reads the separation's snapshot, whatever the order of the fences.
        // catches: a tier that depends on the order of same-instant fences, or the fork's first
        // maneuver reading another verdict than on the whole line.
        [Fact]
        public void F1_ProductionReFly_TheForksFirstManeuverReadsTheSnapshot_WhateverTheFenceOrder()
        {
            ConfigNode snap = OrbitSnapshot(260.2, 690000, 0.01);
            Func<SplitRuleV4.LineInput> make = () =>
            {
                Recording head = Build("head", 0, Suborbital(200), Burn(60));
                Recording fork = Build("fork", 260, Coast(100), Burn(60), Falling(20000));
                var line = new SplitRuleV4.LineInput { Key = "t/head", TreeId = "t" };
                line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = head });
                line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = fork, IsFork = true });
                var sep = new SplitRuleV4.Fence { UT = 260, Kind = SplitRuleV4.FenceKind.Split, RecordingContinues = false };
                sep.Snapshots.Add(snap);
                var ff = new SplitRuleV4.Fence { UT = 260, Kind = SplitRuleV4.FenceKind.Fork, SnapshotUT = 260 };
                ff.Snapshots.Add(snap);
                line.Fences.Add(sep);
                line.Fences.Add(ff);
                return line;
            };
            var wholeLine = WithFence(Build("origin", 0, Suborbital(200), Burn(60), Coast(100), Burn(60), Falling(20000)), 260, snap);
            var w = SplitRuleV4.Judge(wholeLine, new SplitRuleV4.Options());
            var prod = SplitRuleV4.Judge(Production(make(), w), new SplitRuleV4.Options());
            var rev = SplitRuleV4.Judge(Production(make(), w), new SplitRuleV4.Options { ReverseSameInstantFences = true });
            output.WriteLine("whole:      " + Dump(w));
            output.WriteLine("production: " + Dump(prod));
            output.WriteLine("reversed:   " + Dump(rev));
            output.WriteLine("items:      " + string.Join(" ", prod.Items.Select(it => it.Type == SplitRuleV4.LineItemType.Fence
                ? "Fence(" + it.Fence.Kind + "@" + it.Fence.UT.ToString("F0", Ic) + ")" : it.Type + "[" + it.Start.ToString("F0", Ic) + "," + it.End.ToString("F0", Ic) + "]")));
            var l2 = prod.Verdicts.Single(x => x.M.Start == 360);
            Assert.Equal(SplitRuleV4.Rule.L2, l2.Rule);
            Assert.Equal(SplitRuleV4.Status.Kept, l2.Status);
            Assert.Equal(SplitRuleV4.Tier.Snapshot, l2.BeforeTier);
            Assert.Equal(From(w, 260), From(prod, 260));
            Assert.Equal(Dump(prod), Dump(rev));
            Assert.Equal(KeptBefore(w, 260), KeptBefore(prod, 260));

            // The head side judged again (B', revision 5): HEAD's end is not a commit end, its
            // commit saw the separation there. It reads what the whole line read, the
            // separation's snapshot, never HEAD's own terminal fields, in both orders; and a commit
            // end placed at the fork anyway is not read as a line end (a split stands there).
            foreach (bool reverse in new[] { false, true })
                foreach (bool commitEndAtFork in new[] { false, true })
                {
                    var line = make();
                    line.Pieces[0].Rec.TerminalStateValue = TerminalState.Orbiting;
                    line.Pieces[0].Rec.TerminalOrbitBody = "Kerbin";
                    line.Pieces[0].Rec.TerminalOrbitSemiMajorAxis = 700000;
                    line.Pieces[0].Rec.TerminalOrbitEccentricity = 0.01;
                    line.Pieces[0].Rec.TerminalOrbitEpoch = 260;
                    line.Pieces[0].EndReadableAsLineEnd = true;
                    if (commitEndAtFork) line.CommitEnds.Add(260);
                    var b2 = SplitRuleV4.Judge(line, new SplitRuleV4.Options { ReverseSameInstantFences = reverse });
                    output.WriteLine("B' reverse=" + reverse + " commitEndAtFork=" + commitEndAtFork + ": " + Dump(b2));
                    var a1 = b2.Verdicts[0];
                    Assert.Equal(SplitRuleV4.Rule.A1, a1.Rule);
                    Assert.Equal(SplitRuleV4.Tier.Snapshot, a1.AfterTier);
                    // A commit end spaces as the line's end did at that commit (the cut at 260
                    // is dropped there, as a commit that really ended at 260 dropped it).
                    if (!commitEndAtFork) Assert.Equal(Before(w, 260), Before(b2, 260));
                    else Assert.StartsWith("short-row near 260.0", a1.Reason);
                    Assert.Equal(SplitRuleV4.Tier.Snapshot, b2.Verdicts.Single(x => x.M.Start == 360).BeforeTier);
                }
        }

        // Finding 3 (reproduced): the stay after an arrival read as real at the line's end but
        // not at a committed end, so a return committed in two sessions was held by G2a while the
        // first commit alone cut it. A committed end now reads as the line's end did.
        // catches: the A6 at the first commit's end judged differently when a later session
        // continues the line (B' against A).
        [Fact]
        public void F3_TheStayAtACommittedEnd_ReadsAsTheLineEndDid()
        {
            Recording first = Build("f3a", 0, MunReturn(Rails(5000, "Kerbin", 2000000, 0.2)));
            double ce = first.EndUT;
            first.TerminalStateValue = TerminalState.Orbiting;
            first.TerminalOrbitBody = "Kerbin";
            first.TerminalOrbitSemiMajorAxis = 2000000;
            first.TerminalOrbitEccentricity = 0.2;
            first.TerminalOrbitEpoch = ce;
            var a = SplitRuleV4.Judge(Line(first, terminalReadable: true), new SplitRuleV4.Options());
            Recording second = Build("f3b", ce + 30, Rails(500, "Kerbin", 2000000, 0.2), Burn(60),
                Rails(3000, "Kerbin", 5000000, 0.7, 2.0), MunArrival(2000));
            var tree = new RecordingTree { Id = "f3", TreeName = "f3" };
            first.ChildBranchPointId = "bp_sw";
            second.ParentBranchPointId = "bp_sw";
            tree.AddOrReplaceRecording(first);
            tree.AddOrReplaceRecording(second);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_sw", UT = ce + 30, Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { "f3a" }, ChildRecordingIds = new List<string> { "f3b" },
            });
            var b2Line = CheckedLines(tree, null).Single();
            Assert.True(b2Line.Pieces[0].EndReadableAsLineEnd);
            b2Line.CommitEnds.Add(ce);
            var b2 = SplitRuleV4.Judge(b2Line, new SplitRuleV4.Options());
            var c = SplitRuleV4.Judge(CheckedLines(tree, null).Single(), new SplitRuleV4.Options());
            Func<SplitRuleV4.Judgment, string> a6 = j =>
            {
                var x = j.Verdicts.Single(v => v.Rule == SplitRuleV4.Rule.A6);
                return x.Status + ":" + x.Reason + ":stayReal=" + x.StayReal + ":decision=" + x.DecisionUT.ToString("F1", Ic);
            };
            output.WriteLine("commit 1 alone (A)          A6: " + a6(a));
            output.WriteLine("committed end, again (B')   A6: " + a6(b2));
            output.WriteLine("one session (C, reported)   A6: " + a6(c));
            Assert.Equal(a6(a), a6(b2));
            Assert.StartsWith("Kept:cut:stayReal=True", a6(a));
            Assert.Equal(KeptBefore(a, ce), KeptBefore(b2, ce));
            // One session: the stay ends at the SOI change into the Mun, so G2a holds it. The same
            // flight committed in two sessions keeps the row (3.2, stated).
            Assert.StartsWith("Guard:G2a", a6(c));
        }

        // Finding 4 (reproduced): a physics section that straddles a fence carried its stored
        // altitude extremes to the near side, so the held tier read evidence from after the
        // fence. The fence now clips the section and the near side reads only its own samples.
        // catches: the whole line (fence at 270) and the line a Re-Fly from 270 leaves reading
        // different verdicts, or a clipped section with its own two minutes of held samples not
        // read as held.
        [Fact]
        public void F4_HeldTier_ReadsNothingFromAfterAFence()
        {
            Func<Recording> make = () =>
            {
                var rec = Build("held4", 0, Suborbital(200), Burn(60), Coast(3000));
                var s = rec.TrackSections[2];
                s.minAltitude = 100000f;
                s.maxAltitude = 100050f;
                rec.TrackSections[2] = s;
                return rec;
            };
            var noFence = Only(Judge(make()));
            Assert.Equal(SplitRuleV4.Tier.Held, noFence.AfterTier);
            var whole = SplitRuleV4.Judge(WithFence(make(), 270), new SplitRuleV4.Options());
            Recording head = make();
            var hs = head.TrackSections[2];
            hs.endUT = 270;
            head.TrackSections[2] = hs; // SplitAtUT copies the straddling section's extremes to HEAD
            var line = new SplitRuleV4.LineInput { Key = "t/h", TreeId = "t" };
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = head });
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = SplitRuleV4Phase0Tests.DifferentFork("f4", head, 270, "Kerbin"), IsFork = true });
            line.Fences.Add(new SplitRuleV4.Fence { UT = 270, Kind = SplitRuleV4.FenceKind.Split, RecordingContinues = true });
            line.Fences.Add(new SplitRuleV4.Fence { UT = 270, Kind = SplitRuleV4.FenceKind.Fork });
            var refly = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
            output.WriteLine("whole:  " + Dump(whole));
            output.WriteLine("re-fly: " + Dump(refly));
            Assert.Equal(Before(whole, 270), Before(refly, 270));
            Assert.Equal("unknown-side", whole.Verdicts[0].Reason);
            Assert.Equal(SplitRuleV4.Tier.None, whole.Verdicts[0].AfterTier);

            // The near side's own samples, two minutes or more inside the clipped span, decide.
            var sampled = make();
            var ss = sampled.TrackSections[2];
            ss.frames = new List<TrajectoryPoint>();
            for (double t = 260; t <= 3260; t += 10)
                ss.frames.Add(new TrajectoryPoint { ut = t, altitude = t <= 2000 ? 100000 + (t % 20) : 50000, bodyName = "Kerbin" });
            sampled.TrackSections[2] = ss;
            var clipped = SplitRuleV4.Judge(WithFence(sampled, 2000), new SplitRuleV4.Options());
            output.WriteLine("clipped: " + Dump(clipped));
            Assert.Equal(SplitRuleV4.Tier.Held, clipped.Verdicts[0].AfterTier);
        }

        // Finding 4, the splitter's half: `SplitAtUT` copies a straddling section's altitude
        // extremes to HEAD, so HEAD's last section ends at the fork with extremes that cover the
        // flight after it. The section before a fork is read as clipped (its own samples only).
        // catches: HEAD read on its copied extremes (unknown) while the whole line, clipped at
        // the same fence, reads the held tier.
        [Fact]
        public void F4_HeadsLastSection_CopiedExtremes_AreNotRead()
        {
            Func<Recording> make = () =>
            {
                var rec = Build("held5", 0, Suborbital(200), Burn(60), Coast(3000));
                var s = rec.TrackSections[2];
                s.minAltitude = 50000f;
                s.maxAltitude = 100020f;
                s.frames = new List<TrajectoryPoint>();
                for (double t = 260; t <= 3260; t += 10)
                    s.frames.Add(new TrajectoryPoint { ut = t, altitude = t <= 2000 ? 100000 + (t % 20) : 50000, bodyName = "Kerbin" });
                rec.TrackSections[2] = s;
                return rec;
            };
            var whole = SplitRuleV4.Judge(WithFence(make(), 2000), new SplitRuleV4.Options());
            Recording head = make();
            var hs = head.TrackSections[2];
            hs.endUT = 2000;
            hs.frames = hs.frames.Where(p => p.ut <= 2000).ToList();
            head.TrackSections[2] = hs; // extremes kept as SplitAtUT copies them (RecordingOptimizer.cs:2584-2607)
            var line = new SplitRuleV4.LineInput { Key = "t/h5", TreeId = "t" };
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = head });
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = SplitRuleV4Phase0Tests.DifferentFork("f5", head, 2000, "Kerbin"), IsFork = true });
            line.Fences.Add(new SplitRuleV4.Fence { UT = 2000, Kind = SplitRuleV4.FenceKind.Split, RecordingContinues = true });
            line.Fences.Add(new SplitRuleV4.Fence { UT = 2000, Kind = SplitRuleV4.FenceKind.Fork });
            var refly = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
            output.WriteLine("whole:  " + Dump(whole));
            output.WriteLine("re-fly: " + Dump(refly));
            Assert.Equal(SplitRuleV4.Tier.Held, whole.Verdicts[0].AfterTier);
            Assert.Equal(Before(whole, 2000), Before(refly, 2000));
        }

        // Revision 3: a fence in an engine-off gap ends the burn run (the merge would read the
        // engine after the fence). Fixture interbody-route: a staging 4.3 s after the engine cut.
        // catches: the maneuver before the fence reaching up to it on the whole line and stopping
        // at the engine cut on the line a Re-Fly from the fence leaves.
        [Fact]
        public void Fence_InAnEngineOffGap_EndsTheBurnRun()
        {
            var j = SplitRuleV4.Judge(WithFence(Build("gap", 0, Lko(3000), Burn(30), Coast(5), Burn(30),
                KickToward(20000, 3065, 12000000, true)), 3032), new SplitRuleV4.Options());
            Assert.Equal(2, j.Maneuvers.Count);
            Assert.Equal(3030.0, j.Maneuvers[0].End);
            Assert.Equal(3035.0, j.Maneuvers[1].Start);
            var nofence = SplitRuleV4.Judge(Line(Build("gap2", 0, Lko(3000), Burn(30), Coast(5), Burn(30),
                KickToward(20000, 3065, 12000000, true))), new SplitRuleV4.Options());
            Assert.Single(nofence.Maneuvers);
            Recording head = Build("gh", 0, Lko(3000), Burn(30), Coast(2));
            var line = new SplitRuleV4.LineInput { Key = "t/gh", TreeId = "t" };
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = head });
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = SplitRuleV4Phase0Tests.DifferentFork("gf", head, 3032, "Kerbin"), IsFork = true });
            line.Fences.Add(new SplitRuleV4.Fence { UT = 3032, Kind = SplitRuleV4.FenceKind.Split });
            var refly = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
            Assert.Equal(3030.0, refly.Maneuvers[0].End);
        }

        // ------------------------------------------------------------------ revision 5: commit ends

        private static void Orbiting(Recording r, double sma, double ecc)
        {
            r.TerminalStateValue = TerminalState.Orbiting;
            r.TerminalOrbitBody = "Kerbin";
            r.TerminalOrbitSemiMajorAxis = sma;
            r.TerminalOrbitEccentricity = ecc;
            r.TerminalOrbitEpoch = r.EndUT;
        }

        /// <summary>A tree of recordings linked in order by switch continuations 30 s apart.</summary>
        private static RecordingTree SwitchChain(string id, params Recording[] recs)
        {
            var tree = new RecordingTree { Id = id, TreeName = id };
            for (int i = 0; i < recs.Length; i++)
            {
                if (i + 1 < recs.Length)
                {
                    string bp = "bp_" + id + i;
                    recs[i].ChildBranchPointId = bp;
                    recs[i + 1].ParentBranchPointId = bp;
                    tree.BranchPoints.Add(new BranchPoint
                    {
                        Id = bp, UT = recs[i + 1].StartUT, Type = BranchPointType.VesselSwitchContinuation,
                        ParentRecordingIds = new List<string> { recs[i].RecordingId },
                        ChildRecordingIds = new List<string> { recs[i + 1].RecordingId },
                    });
                }
                tree.AddOrReplaceRecording(recs[i]);
            }
            return tree;
        }

        private static string Between(SplitRuleV4.Judgment j, double from, double to)
            => string.Join(";", j.Verdicts.Where(c => c.M.Start >= from - 1e-3 && c.M.End <= to + 1e-3)
                .Select(c => c.Rule + ":" + c.Status + ":" + c.Reason + ":" + c.CutUT.ToString("R", Ic)));

        // Review finding 2 (reproduced): one committed end could not express a line holding the
        // rows of two commits that no pass judged (an in-flight commit skips its pass while a
        // Re-Fly marker or a merge journal is live, ParsekFlightMergeFlow.cs
        // RunInFlightCommitOptimizationPass, and the vessel is flown again before a pass runs).
        // Commit 1 circularizes, commit 2 deorbits and ends falling (its terminal orbit is the
        // only evidence after the burn), commit 3 is back in orbit. Each commit end is read as a
        // line end for what lies before it, separate from the point the organized rows reach.
        // catches: commit 2's maneuver judged on the later flight (one commit end only: O -> O,
        // no cut) instead of as commit 2 alone read it (O -> F, L2), with or without commit 1
        // organized.
        [Fact]
        public void CommitEnds_TwoCommitEnds_PendingRowsBetween_EachReadAsItsCommitAlone()
        {
            Func<Recording> m1 = () => { var r = Build("m1", 0, Atmo(150), Suborbital(100), Burn(60), Coast(240), Coast(100)); Orbiting(r, 690000, 0.01); return r; };
            double ce1 = m1().EndUT;
            Func<Recording> m2 = () => { var r = Build("m2", ce1 + 30, Rails(500, "Kerbin", 690000, 0.01), Burn(60), Coast(240)); Orbiting(r, 500000, 0.3); return r; };
            double ce2 = m2().EndUT;
            Func<Recording> m3 = () => Build("m3", ce2 + 30, Rails(5000, "Kerbin", 690000, 0.01));

            // The rows as the commits leave them (revision 7: every reading below comes from the
            // stored flag and marker through LoadCommitFacts): each commit marks its line's last
            // piece; commit 1 organized means its pass ran (flag and marker cleared).
            Func<Recording, bool, Recording> row = (r, pending) =>
            {
                Stamped(r);
                r.SplitPending = r.SplitCommitEnd = pending;
                return r;
            };
            var commit1 = SplitRuleV4.Judge(Line(m1(), terminalReadable: true), new SplitRuleV4.Options());
            var c2Line = CheckedLines(SwitchChain("cc2", row(m1(), true), row(m2(), true)), null).Single();
            Assert.True(c2Line.TerminalReadable);
            SplitRuleV4.LoadCommitFacts(c2Line);
            Assert.Equal(new[] { ce1 }, c2Line.CommitEnds.ToArray());
            var commit2 = SplitRuleV4.Judge(c2Line, new SplitRuleV4.Options());

            Func<bool, SplitRuleV4.LineInput> all = commit1Pending =>
            {
                var l = CheckedLines(SwitchChain("cc3", row(m1(), commit1Pending), row(m2(), true), row(m3(), true)), null).Single();
                SplitRuleV4.LoadCommitFacts(l);
                return l;
            };
            var both = all(true);
            Assert.Equal(new[] { ce1, ce2 }, both.CommitEnds.ToArray());
            Assert.True(double.IsNaN(both.OrganizedUntilUT));
            var bPrime = SplitRuleV4.Judge(both, new SplitRuleV4.Options());
            var prod = all(false);
            Assert.Equal(new[] { ce2 }, prod.CommitEnds.ToArray());
            Assert.Equal(ce1, prod.OrganizedUntilUT);
            foreach (var c in commit1.Kept) prod.PriorCuts.Add(new SplitRuleV4.PriorCut { UT = c.CutUT, Rule = c.Rule });
            var b = SplitRuleV4.Judge(prod, new SplitRuleV4.Options());
            // A reading no stored state yields (commit 2's end lost), to show it matters.
            var one = CheckedLines(SwitchChain("cc3", m1(), m2(), m3()), null).Single();
            one.CommitEnds.Add(ce1);
            var oneEnd = SplitRuleV4.Judge(one, new SplitRuleV4.Options());
            output.WriteLine("commit 1 alone: " + Dump(commit1));
            output.WriteLine("commit 2 alone: " + Dump(commit2));
            output.WriteLine("both ends (B'): " + Dump(bPrime));
            output.WriteLine("organized (B):  " + Dump(b));
            output.WriteLine("one end only:   " + Dump(oneEnd));

            Assert.Equal(KeptBefore(commit1, ce1), KeptBefore(bPrime, ce1));
            Assert.Equal(KeptBefore(commit1, ce1), KeptBefore(b, ce1));
            string want = Between(commit2, ce1, ce2);
            Assert.StartsWith("L2:Kept:cut", want);
            Assert.Equal(want, Between(bPrime, ce1, ce2));
            Assert.Equal(want, Between(b, ce1, ce2));
            Assert.NotEqual(want, Between(oneEnd, ce1, ce2));
        }

        // Review answer 2b (reproduced): a commit end in one cluster with a split and a fork read
        // as a real end, so the stay of an A6 whose orbit the Re-Fly cut short was real and the
        // A6 kept, where the whole line (the split there) holds it by G2a. Revision 5: a Re-Fly's
        // HEAD end is not a commit end (its commit saw the separation), and a commit end reads as
        // a line end only when no split, undock or fork stands at the same instant.
        // catches: the A6 cut on the Re-Fly line (with or without a commit end at the fork) while
        // the whole line holds it; or a commit end alone (a later session) no longer read as the
        // line's end.
        [Fact]
        public void CommitEnds_ACommitEndBesideASplitAndAFork_ReadsTheSplit()
        {
            double x = BrakingEnd + 1000;
            Func<SplitRuleV4.Judgment, string> a6 = j => j.Verdicts.Single(v => v.Rule == SplitRuleV4.Rule.A6).Status + ":" + j.Verdicts.Single(v => v.Rule == SplitRuleV4.Rule.A6).Reason;
            var whole = SplitRuleV4.Judge(WithFence(Build("b2w", 0, MunReturn(Rails(5000, "Kerbin", 2000000, 0.2))), x), new SplitRuleV4.Options());
            Assert.Equal("Guard:G2a", a6(whole));
            foreach (bool commitEnd in new[] { false, true })
            {
                Recording head = Build("b2h", 0, MunReturn(Rails(1000, "Kerbin", 2000000, 0.2)));
                var line = new SplitRuleV4.LineInput { Key = "t/b2h", TreeId = "t" };
                line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = head, EndReadableAsLineEnd = true });
                line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = SplitRuleV4Phase0Tests.DifferentFork("b2f", head, x, "Kerbin"), IsFork = true });
                line.Fences.Add(new SplitRuleV4.Fence { UT = x, Kind = SplitRuleV4.FenceKind.Split, RecordingContinues = true });
                line.Fences.Add(new SplitRuleV4.Fence { UT = x, Kind = SplitRuleV4.FenceKind.Fork });
                if (commitEnd) line.CommitEnds.Add(x);
                var b2 = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
                output.WriteLine("whole: " + Dump(whole));
                output.WriteLine("B' commitEnd=" + commitEnd + ": " + Dump(b2));
                Assert.Equal(a6(whole), a6(b2));
            }
            // The same instant as a later session's commit end (no split there): the line's end.
            Recording first = Build("b2a", 0, MunReturn(Rails(1000, "Kerbin", 2000000, 0.2)));
            var alone = SplitRuleV4.Judge(Line(first, terminalReadable: true), new SplitRuleV4.Options());
            var later = CheckedLines(SwitchChain("b2s", Build("b2a", 0, MunReturn(Rails(1000, "Kerbin", 2000000, 0.2))),
                Build("b2b", x + 30, Rails(3000, "Kerbin", 2000000, 0.2))), null).Single();
            later.CommitEnds.Add(x);
            var b3 = SplitRuleV4.Judge(later, new SplitRuleV4.Options());
            output.WriteLine("commit alone: " + Dump(alone));
            output.WriteLine("later:        " + Dump(b3));
            Assert.Equal("Kept:cut", a6(alone));
            Assert.Equal(a6(alone), a6(b3));
        }

        // Review gap (after-side terminal at a commit end, and the spacing there): a commit that
        // ends right at the end of a burn. A reads the burn's after-side from the terminal orbit
        // at the line's end and drops the cut there by spacing (a zero-length row). The same
        // commit under a later session's flight reads the terminal at its commit end, and the
        // commit end spaces the cut as the line's end did (revision 5: the interior-boundary
        // exemption does not apply to a commit end; the rows are the same either way).
        // catches: the maneuver's after-side not reading the terminal at a commit end (it reads
        // nothing: unknown-side), or a cut at the commit end kept where A drops it.
        [Fact]
        public void CommitEnds_ABurnThatEndsAtTheCommitEnd_ReadsTheTerminal_AndIsSpacedAsTheLineEnd()
        {
            Func<Recording> m1 = () => { var r = Build("ma1", 0, Suborbital(200), Burn(60)); Orbiting(r, 690000, 0.01); return r; };
            double ce = m1().EndUT;
            var a = SplitRuleV4.Judge(Line(m1(), terminalReadable: true), new SplitRuleV4.Options());
            var line = CheckedLines(SwitchChain("ma", m1(), Build("ma2", ce + 100, Coast(30), Rails(3000, "Kerbin", 900000, 0.05))), null).Single();
            line.CommitEnds.Add(ce);
            var b2 = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
            output.WriteLine("A:  " + Dump(a));
            output.WriteLine("B': " + Dump(b2));
            var c = b2.Verdicts[0];
            Assert.Equal(SplitRuleV4.Rule.A1, c.Rule);
            Assert.Equal(SplitRuleV4.Tier.Terminal, c.AfterTier);
            Assert.Equal(ce, c.CutUT);
            Assert.Equal(SplitRuleV4.Status.Spacing, a.Verdicts[0].Status);
            Assert.Equal(Before(a, ce), Before(b2, ce));
        }

        // Review gap (the checkpoint clip, 3.2): a rails section that a fence clips holds a second
        // checkpoint that starts at the fence (the far side's orbit, here a small one). The
        // near side reads only the checkpoint before the fence, so the stay of the braking burn
        // before the fence is 0.3 revolutions, not real, and G2a holds the A6.
        // catches: the far side's checkpoint read as the near coast's end (1.5 revolutions, the
        // stay real, the A6 kept).
        [Fact]
        public void CheckpointClip_ACheckpointFromTheFenceOn_IsNotTheNearSidesEvidence()
        {
            double f = BrakingEnd + 3000;
            Recording rec = Build("ck", 0, MunReturn(Rails(6000, "Kerbin", 2000000, 0.2)));
            var last = rec.TrackSections[rec.TrackSections.Count - 1];
            OrbitSegment near = last.checkpoints[0], far = last.checkpoints[0];
            near.endUT = f;
            far.startUT = f;
            far.epoch = f;
            far.semiMajorAxis = 700000;
            far.eccentricity = 0.01;
            last.checkpoints = new List<OrbitSegment> { near, far };
            rec.TrackSections[rec.TrackSections.Count - 1] = last;
            Assert.True(3000 / KerbinPeriod(700000) >= SplitRuleV4.WentAroundRevolutions);
            Assert.True(3000 / KerbinPeriod(2000000) < SplitRuleV4.WentAroundRevolutions);
            var j = SplitRuleV4.Judge(WithFence(rec, f), new SplitRuleV4.Options());
            output.WriteLine(Dump(j));
            var a6 = j.Verdicts.Single(x => x.Rule == SplitRuleV4.Rule.A6);
            Assert.Equal("G2a", a6.Reason);
            Assert.False(a6.StayReal);
        }

        // Review gap (the commit's own version-2 view, 3.2): commit 1 is an ascent whose space
        // run (100 s) ends the recording, so version 2 cuts at the atmosphere exit (150) and the
        // circularization at 190 is spaced from it. A later session falls back into the
        // atmosphere 5 s after the commit end, which makes the space run a brief graze on the
        // whole line (no version-2 cut at 150). The version-2 cuts before a commit end are read
        // from that commit's own view, so B' spaces the cut as commit 1 did. One session (C)
        // has no version-2 cut there (reported).
        // catches: the version-2 cut set before a commit end read from the whole line's view.
        [Fact]
        public void CommitView_TheVersion2CutsBeforeACommitEnd_AreTheCommitsOwn()
        {
            Func<Recording> m1 = () => { var r = Build("vc1", 0, Atmo(150), Coast(10), Burn(30), Coast(60)); Orbiting(r, 690000, 0.01); return r; };
            double ce = m1().EndUT;
            var a = SplitRuleV4.Judge(Line(m1(), terminalReadable: true), new SplitRuleV4.Options());
            Func<SplitRuleV4.LineInput> make = () => CheckedLines(SwitchChain("vc", m1(), Build("vc2", ce + 5, Atmo(100))), null).Single();
            var line = make();
            line.CommitEnds.Add(ce);
            var b2 = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
            var c = SplitRuleV4.Judge(make(), new SplitRuleV4.Options());
            output.WriteLine("A:  " + Dump(a) + " v2=" + string.Join(",", a.V2Cuts));
            output.WriteLine("B': " + Dump(b2) + " v2=" + string.Join(",", b2.V2Cuts));
            output.WriteLine("C:  " + Dump(c) + " v2=" + string.Join(",", c.V2Cuts));
            Assert.Contains(150.0, a.V2Cuts);
            Assert.Equal("short-row near 150.0", a.Verdicts[0].Reason);
            Assert.Equal(Before(a, ce), Before(b2, ce));
            Assert.DoesNotContain(150.0, c.V2Cuts);
        }

        // Review gap (BuildLines, the chain-head continuation): a switch continuation whose branch
        // point sits on a chain's head continues the chain's tip when the tip has no successor
        // and the continuation starts at or after the tip's end (fixture
        // interbody-route-recorded); one that starts before the tip's end starts its own line.
        // catches: the continuation left as its own line, or joined when it starts inside the tip.
        [Fact]
        public void BuildLines_ASwitchOnAChainHead_ContinuesTheChainsTip()
        {
            foreach (double childStart in new[] { 1100.0, 900.0 })
            {
                var tree = new RecordingTree { Id = "ch", TreeName = "ch" };
                Recording h = Build("h", 0, Lko(500));
                Recording t = Build("t", 500, Lko(500));
                Recording k = Build("k", childStart, Lko(500));
                h.ChainId = t.ChainId = "c";
                h.ChainIndex = 0;
                t.ChainIndex = 1;
                h.ChildBranchPointId = "sw";
                k.ParentBranchPointId = "sw";
                foreach (var r in new[] { h, t, k }) tree.AddOrReplaceRecording(r);
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "sw", UT = childStart, Type = BranchPointType.VesselSwitchContinuation,
                    ParentRecordingIds = new List<string> { "h" }, ChildRecordingIds = new List<string> { "k" },
                });
                var lines = CheckedLines(tree, null);
                output.WriteLine(childStart + ": " + string.Join(" | ", lines.Select(l => string.Join(",", l.Pieces.Select(p => p.Rec.RecordingId
                    + (p.EntersBySwitch ? "(switch)" : p.EntersByChain ? "(chain)" : ""))))));
                if (childStart >= 1000)
                {
                    var line = lines.Single();
                    Assert.Equal(new[] { "h", "t", "k" }, line.Pieces.Select(p => p.Rec.RecordingId).ToArray());
                    Assert.True(line.Pieces[1].EntersByChain);
                    Assert.True(line.Pieces[2].EntersBySwitch);
                }
                else
                {
                    Assert.Equal(2, lines.Count);
                    Assert.Equal(new[] { "h", "t" }, lines.Single(l => l.Pieces[0].Rec.RecordingId == "h").Pieces.Select(p => p.Rec.RecordingId).ToArray());
                }
            }
        }

        // ------------------------------------------------------------------ revision 6: stored commit facts

        /// <summary>Every verdict of a maneuver that ends at or before <paramref name="until"/>:
        /// rule, status, reason, cut, and the tiers each side was read by.</summary>
        private static string Reading(SplitRuleV4.Judgment j, double until)
            => string.Join(";", j.Verdicts.Where(c => c.M.End <= until + 1e-3).Select(c => c.Rule + ":" + c.Status + ":" + c.Reason
                + ":" + c.CutUT.ToString("R", Ic) + ":" + SplitRuleV4.TierLabel(c.BeforeTier) + "/" + SplitRuleV4.TierLabel(c.AfterTier)));

        /// <summary>
        /// The line invariant (revision 8): no judged row lies on more than one line, every judged
        /// row that is not the Old side of a supersede row lies on exactly one, and no Old side
        /// lies on a line. A row on two lines is judged twice in one pass against one cut set; a
        /// judged row on none is never judged, so it stays pending forever. Returns the
        /// violations; <paramref name="judgedRows"/> counts the judged rows checked.
        /// </summary>
        internal static List<string> LineInvariantViolations(RecordingTree tree, IList<RecordingSupersedeRelation> rels,
            IList<SplitRuleV4.LineInput> lines, out int judgedRows)
        {
            var count = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (SplitRuleV4.LineInput line in lines)
                foreach (SplitRuleV4.LinePiece piece in line.Pieces)
                {
                    count.TryGetValue(piece.Rec.RecordingId, out int c);
                    count[piece.Rec.RecordingId] = c + 1;
                }
            var oldSides = new HashSet<string>(StringComparer.Ordinal);
            if (rels != null)
                foreach (RecordingSupersedeRelation r in rels)
                    if (r?.OldRecordingId != null && r.NewRecordingId != null) oldSides.Add(r.OldRecordingId);
            var violations = new List<string>();
            judgedRows = 0;
            foreach (Recording rec in tree.Recordings.Values)
            {
                count.TryGetValue(rec.RecordingId, out int n);
                if (oldSides.Contains(rec.RecordingId))
                {
                    if (n != 0) violations.Add(tree.Id + "/" + rec.RecordingId + " is an Old side on " + n + " line(s)");
                    continue;
                }
                if (!SplitRuleV4.JudgmentCovers(rec)) continue;
                judgedRows++;
                if (n != 1) violations.Add(tree.Id + "/" + rec.RecordingId + " on " + n + " lines");
            }
            return violations;
        }

        /// <summary><see cref="SplitRuleV4.BuildLines"/> with the line invariant asserted; every
        /// cell of this class builds its lines through it.</summary>
        private static List<SplitRuleV4.LineInput> CheckedLines(RecordingTree tree, IList<RecordingSupersedeRelation> rels)
        {
            List<SplitRuleV4.LineInput> lines = SplitRuleV4.BuildLines(tree, rels);
            List<string> violations = LineInvariantViolations(tree, rels, lines, out _);
            Assert.True(violations.Count == 0, "line invariant: " + string.Join("; ", violations));
            return lines;
        }

        /// <summary>The first stamp of a row (1.6): version 4, and the flag it sets.</summary>
        private static Recording Stamped(Recording r)
        {
            r.SplitRuleVersion = SplitRuleV4.Version;
            r.SplitPending = SplitRuleV4.PendingAtFirstStamp(r, SplitRuleV4.Version);
            return r;
        }

        /// <summary>The tree through the real codecs: the RECORDING_TREE node (tree, branch
        /// points, every RECORDING node) and each recording's trajectory through the text
        /// sidecar codec, each written to text and parsed back.</summary>
        private static RecordingTree ThroughTheCodec(RecordingTree tree)
        {
            var wrapper = new ConfigNode("WRAPPER");
            ConfigNode treeNode = wrapper.AddNode("RECORDING_TREE");
            tree.Save(treeNode);
            var trajectories = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Recording r in tree.Recordings.Values)
            {
                var tw = new ConfigNode("WRAPPER");
                TrajectoryTextSidecarCodec.SerializeTrajectoryInto(tw.AddNode("TRAJECTORY"), r);
                trajectories[r.RecordingId] = tw.ToString();
            }
            RecordingTree read = RecordingTree.Load(ConfigNode.Parse(wrapper.ToString()).GetNode("WRAPPER").GetNode("RECORDING_TREE"));
            foreach (Recording r in read.Recordings.Values)
                TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(
                    ConfigNode.Parse(trajectories[r.RecordingId]).GetNode("WRAPPER").GetNode("TRAJECTORY"), r);
            return read;
        }

        private static SplitRuleV4.Judgment JudgeFromStoredFacts(RecordingTree tree, out SplitRuleV4.LineInput line)
        {
            line = CheckedLines(tree, null).Single();
            SplitRuleV4.LoadCommitFacts(line);
            return SplitRuleV4.Judge(line, new SplitRuleV4.Options());
        }

        // Review blocking gap of revision 5 (the commit-end list had no production source): two
        // commits with no pass between them (the in-flight commit skipped its pass, the vessel
        // flown again before any pass ran). Commit 1 circularizes and commits while still in
        // physics; commit 2 is appended to its chain (5.4) and burns 30 s after the commit end.
        // The rows go through the real codecs (save, load); the commit ends come from the loaded
        // rows alone (LoadCommitFacts over the stored marker and flag), and commit 1 is read as
        // it was read right after commit 1.
        // catches: the commit end lost by a save and load (the marker not written or not read,
        // or derived from anything a load does not keep), which joins commit 2's burn to commit
        // 1's maneuver (the one-session reading, asserted different here).
        [Fact]
        public void StoredCommitFacts_TwoCommitsNoPass_ThroughTheCodec_Commit1ReadsAsRightAfterCommit1()
        {
            RecordingStore.SuppressLogging = true;
            try
            {
                Func<Recording> r1 = () => { var r = Stamped(Build("sc1", 0, Atmo(150), Suborbital(100), Burn(60), Coast(30))); Orbiting(r, 690000, 0.01); return r; };
                double ce = r1().EndUT;

                // Commit 1, then right after it.
                var tree1 = new RecordingTree { Id = "sc", TreeName = "sc" };
                tree1.AddOrReplaceRecording(r1());
                Assert.Equal(1, SplitRuleV4.MarkCommitEnds(tree1, null));
                var after1 = JudgeFromStoredFacts(tree1, out var line1);
                Assert.Empty(line1.CommitEnds);
                Assert.True(double.IsNaN(line1.OrganizedUntilUT));

                // Commit 2, no pass between: the later flight appended to the chain (5.4).
                var tree2 = ThroughTheCodec(tree1);
                Recording old = tree2.Recordings["sc1"];
                Assert.True(old.SplitPending && old.SplitCommitEnd);
                old.ChainId = "scc";
                old.ChainIndex = 0;
                Recording later = Stamped(Build("sc2", ce, Coast(30), Burn(40), Rails(5000, "Kerbin", 900000, 0.05)));
                later.ChainId = "scc";
                later.ChainIndex = 1;
                tree2.AddOrReplaceRecording(later);
                Assert.Equal(1, SplitRuleV4.MarkCommitEnds(tree2, null));

                // The next pass, after a save and a load: the rows alone.
                RecordingTree loaded = ThroughTheCodec(tree2);
                Assert.True(loaded.Recordings["sc1"].SplitCommitEnd && loaded.Recordings["sc2"].SplitCommitEnd);
                Assert.True(loaded.Recordings["sc1"].SplitPending && loaded.Recordings["sc2"].SplitPending);
                var b = JudgeFromStoredFacts(loaded, out var line2);
                Assert.Equal(new[] { ce }, line2.CommitEnds.ToArray());
                Assert.True(double.IsNaN(line2.OrganizedUntilUT));
                Assert.Equal(2, line2.Pieces.Count);

                // One session (the commit end lost): reported to show the marker is load-bearing.
                var lost = CheckedLines(loaded, null).Single();
                var c = SplitRuleV4.Judge(lost, new SplitRuleV4.Options());

                output.WriteLine("right after commit 1: " + Reading(after1, ce));
                output.WriteLine("stored facts:         " + Reading(b, ce));
                output.WriteLine("one session:          " + Reading(c, ce) + " | all " + Dump(c));
                Assert.NotEmpty(Reading(after1, ce));
                Assert.Equal(Reading(after1, ce), Reading(b, ce));
                Assert.NotEqual(Reading(after1, ce), Reading(c, ce));
                Assert.Contains(b.Maneuvers, m => m.Start > ce);
            }
            finally { RecordingStore.SuppressLogging = false; }
        }

        // Review note 1 of revision 5: EVA and debris rows were flagged by both stamps and no
        // line ever judged them, so they stayed pending forever. Revision 6: the stamp flags
        // every version-4 row (the pass must still run the version 1 and 2 rules on EVA and
        // debris once), and the pass clears the flag on an EVA or debris row its merge and split
        // rounds covered, as it clears it on a vessel row it judged. A row the pass skipped keeps
        // the flag and its commit-end marker.
        // catches: an EVA or debris row left pending by a pass that covered it, a vessel row
        // cleared without a judgment, or the marker kept on a cleared row.
        [Fact]
        public void Pending_EvaAndDebris_ClearedByThePassThatCoveredThem_NeverLineStarts()
        {
            Recording ship = Stamped(Build("pv", 0, Lko(500)));
            Recording kerbal = Stamped(Build("pe", 0, Lko(500)));
            kerbal.EvaCrewName = "Jebediah Kerman";
            kerbal.VesselPersistentId = 6161;
            Recording debris = Stamped(Build("pd", 0, Lko(500)));
            debris.IsDebris = true;
            debris.VesselPersistentId = 7171;
            Recording held = Stamped(Build("ph", 0, Lko(500)));
            held.IsDebris = true;
            held.VesselPersistentId = 8181;
            foreach (Recording r in new[] { ship, kerbal, debris, held }) Assert.True(r.SplitPending);
            Assert.False(SplitRuleV4.PendingAtFirstStamp(Build("p3", 0, Lko(10)), RecordingOptimizer.SplitRuleVersionBurnCuts));
            Assert.False(SplitRuleV4.JudgmentCovers(kerbal));
            Assert.False(SplitRuleV4.JudgmentCovers(debris));
            Assert.True(SplitRuleV4.JudgmentCovers(ship));

            var tree = new RecordingTree { Id = "pt", TreeName = "pt" };
            foreach (Recording r in new[] { ship, kerbal, debris, held }) tree.AddOrReplaceRecording(r);
            var lines = CheckedLines(tree, null);
            Assert.Equal(new[] { "pv" }, lines.Select(l => l.Pieces[0].Rec.RecordingId).ToArray());
            // Revision 8: the commit marks every row kind that ends its own path.
            Assert.Equal(4, SplitRuleV4.MarkCommitEnds(tree, null));
            Assert.True(ship.SplitCommitEnd && kerbal.SplitCommitEnd && debris.SplitCommitEnd && held.SplitCommitEnd);

            // A pass that covered everything but did not judge the ship's line: only EVA and
            // debris are done; the held debris row was not covered.
            var covered = new HashSet<string> { "pv", "pe", "pd" };
            Assert.Equal(2, SplitRuleV4.ClearPendingAfterPass(tree.Recordings.Values, new HashSet<string>(), covered));
            Assert.False(kerbal.SplitPending || kerbal.SplitCommitEnd);
            Assert.False(debris.SplitPending || debris.SplitCommitEnd);
            Assert.True(ship.SplitPending && ship.SplitCommitEnd);
            Assert.True(held.SplitPending && held.SplitCommitEnd);

            // The pass that judged the ship's line.
            Assert.Equal(1, SplitRuleV4.ClearPendingAfterPass(tree.Recordings.Values, new HashSet<string> { "pv" }, covered));
            Assert.False(ship.SplitPending || ship.SplitCommitEnd);
            Assert.True(held.SplitPending);
        }

        /// <summary>The "ma" shape of the burn-at-the-commit-end cell: commit 1 ends with a burn
        /// at <paramref name="ce"/> (the terminal orbit decides its after-side), a later flight
        /// 100 s on. <paramref name="extra"/> is added to the fences.</summary>
        private static SplitRuleV4.Judgment CommitEndWith(SplitRuleV4.Fence extra, out double ce)
        {
            Func<Recording> m1 = () => { var r = Build("ma1", 0, Suborbital(200), Burn(60)); Orbiting(r, 690000, 0.01); return r; };
            ce = m1().EndUT;
            var line = CheckedLines(SwitchChain("ma", m1(), Build("ma2", ce + 100, Coast(30), Rails(3000, "Kerbin", 900000, 0.05))), null).Single();
            line.CommitEnds.Add(ce);
            if (extra != null)
            {
                extra.UT = ce;
                line.Fences.Add(extra);
                SplitRuleV4.SortFences(line.Fences);
            }
            return SplitRuleV4.Judge(line, new SplitRuleV4.Options());
        }

        // Review note 2 of revision 5 (Undock and Fork unguarded in the commit-end check): an
        // undock, or a fork, of the commit's own rows at the commit end means the commit read
        // that fence there, not a line end, so the burn's after-side is not the terminal orbit
        // (no snapshot here: unknown). The same fence recorded on a later flight (its recording
        // starts at the commit end) is not one the commit saw: the terminal is read.
        // catches: FenceKind.Undock or FenceKind.Fork removed from TryCommitLineEnd (each kind
        // alone), or a later flight's fence counted against the commit end.
        [Theory]
        [InlineData((int)1)] // Undock
        [InlineData((int)2)] // Fork
        [InlineData((int)0)] // Split
        public void CommitEnds_AnUndockOrAForkAlone_OfTheCommitsRows_IsReadNotTheLineEnd(int kindValue)
        {
            var kind = (SplitRuleV4.FenceKind)kindValue;
            Assert.Equal(new[] { "Split", "Undock", "Fork" }[kindValue], kind.ToString());
            var plain = CommitEndWith(null, out double ce);
            Assert.Equal(SplitRuleV4.Tier.Terminal, plain.Verdicts[0].AfterTier);
            var own = CommitEndWith(new SplitRuleV4.Fence { Kind = kind, RecordedFromUT = 0 }, out _);
            var later = CommitEndWith(new SplitRuleV4.Fence { Kind = kind, RecordedFromUT = ce }, out _);
            var byHand = CommitEndWith(new SplitRuleV4.Fence { Kind = kind }, out _);
            output.WriteLine(kind + " own:   " + Dump(own));
            output.WriteLine(kind + " later: " + Dump(later));
            Assert.NotEqual(SplitRuleV4.Tier.Terminal, own.Verdicts[0].AfterTier);
            Assert.NotEqual(SplitRuleV4.Tier.Terminal, byHand.Verdicts[0].AfterTier);
            Assert.Equal(Reading(plain, ce), Reading(later, ce));
        }

        // Review note 2 of revision 5 (the fence not bound to the commit), through the line
        // builder: the later flight is appended to commit 1's chain at the commit end and
        // releases a probe 0.01 s later, a split fence in the commit end's cluster. Its branch
        // point's parent is the later flight's recording, which starts at the commit end, so
        // commit 1's reading is the one right after commit 1 (the terminal orbit at its end).
        // catches: a later flight's split, undock or fork at a commit end changing what the
        // commit read there.
        [Fact]
        public void CommitEnds_ALaterFlightsSplitAtTheCommitEnd_LeavesCommit1sReadingUnchanged()
        {
            Func<Recording> r1 = () => { var r = Stamped(Build("lf1", 0, Suborbital(200), Burn(60))); Orbiting(r, 690000, 0.01); return r; };
            double ce = r1().EndUT;
            var tree1 = new RecordingTree { Id = "lf", TreeName = "lf" };
            tree1.AddOrReplaceRecording(r1());
            SplitRuleV4.MarkCommitEnds(tree1, null);
            var after1 = JudgeFromStoredFacts(tree1, out _);

            Func<bool, RecordingTree> commit2 = withSplit =>
            {
                var tree = new RecordingTree { Id = "lf", TreeName = "lf" };
                Recording old = r1();
                old.SplitCommitEnd = true;
                old.ChainId = "lfc";
                old.ChainIndex = 0;
                Recording later = Stamped(Build("lf2", ce, Coast(30), Rails(3000, "Kerbin", 900000, 0.05)));
                later.ChainId = "lfc";
                later.ChainIndex = 1;
                tree.AddOrReplaceRecording(old);
                tree.AddOrReplaceRecording(later);
                if (withSplit)
                {
                    Recording probe = Stamped(Build("lfp", ce + 0.01, Coast(30)));
                    probe.VesselPersistentId = 9191;
                    probe.ParentBranchPointId = "lfs";
                    tree.AddOrReplaceRecording(probe);
                    tree.BranchPoints.Add(new BranchPoint
                    {
                        Id = "lfs", UT = ce + 0.01, Type = BranchPointType.JointBreak,
                        ParentRecordingIds = new List<string> { "lf2" }, ChildRecordingIds = new List<string> { "lfp" },
                    });
                }
                SplitRuleV4.MarkCommitEnds(tree, null);
                return tree;
            };
            var withSplitTree = commit2(true);
            var line = CheckedLines(withSplitTree, null).Single(l => l.Pieces[0].Rec.RecordingId == "lf1");
            Assert.Contains(line.Fences, f => f.Kind == SplitRuleV4.FenceKind.Split && f.RecordedFromUT == ce);
            SplitRuleV4.LoadCommitFacts(line);
            Assert.Equal(new[] { ce }, line.CommitEnds.ToArray());
            var b = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
            var noSplit = JudgeFromStoredFacts(commit2(false), out _);
            output.WriteLine("right after commit 1: " + Reading(after1, ce));
            output.WriteLine("later split at ce:    " + Reading(b, ce));
            Assert.Equal(SplitRuleV4.Tier.Terminal, after1.Verdicts[0].AfterTier);
            Assert.Equal(Reading(after1, ce), Reading(b, ce));
            Assert.Equal(Reading(after1, ce), Reading(noSplit, ce));
        }

        // Review note 3 of revision 5: the 5.4 readers (the merge partner finder's "no chain
        // successor", crew end states) act on a linked old tip only for version 4. A version 1
        // to 3 chain piece with a successor is not one, so those readers stay as they are.
        // catches: the old-tip test matching a version 1 to 3 chain middle, or missing a
        // version-4 old tip, or reading a later branch as a successor.
        [Fact]
        public void LinkedOldTip_OnlyAVersion4PieceWithAChainSuccessor()
        {
            Recording a = Stamped(Build("ot1", 0, Lko(100)));
            Recording b = Stamped(Build("ot2", 100, Lko(100)));
            a.ChainId = b.ChainId = "otc";
            a.ChainIndex = 0;
            b.ChainIndex = 1;
            var rows = new[] { a, b };
            Assert.True(SplitRuleV4.IsLinkedOldTip(a, rows));
            Assert.False(SplitRuleV4.IsLinkedOldTip(b, rows));
            b.ChainBranch = 1;
            Assert.False(SplitRuleV4.IsLinkedOldTip(a, rows));
            b.ChainBranch = 0;
            for (int v = RecordingOptimizer.SplitRuleVersionLegacy; v <= RecordingOptimizer.SplitRuleVersionBurnCuts; v++)
            {
                a.SplitRuleVersion = v;
                Assert.False(SplitRuleV4.IsLinkedOldTip(a, rows));
            }
        }

        // ------------------------------------------------------------------ revision 7: the merge guard, Re-Fly HEAD

        // Review blocking gap of revision 6 (the merge guard could glue commit 2's appended row
        // onto commit 1's pending row): commit 1 ends coasting, commit 2 is appended at the
        // commit end and coasts on, so the commit end is no cut of the cut set, only a fixed
        // boundary (the reviewer's probe: kept none, fixed 0,5400,340,150). The version-4 guard refuses it right after commit 2 (the first row carries the commit
        // marker), after the pass that judged both (both organized) and after that pass plus a
        // save and a load (organized is version 4 with no key, which the save keeps).
        // catches: the commit-end refusal or the organized refusal missing, or the appended row
        // starting with the marker a clone of the old tip carries.
        [Fact]
        public void MergeGuard_TwoCommitsCoastingAcrossTheCommitEnd_RefusedAfterCommit2_AfterAPass_AndAfterALoad()
        {
            RecordingStore.SuppressLogging = true;
            try
            {
                Recording r1 = Stamped(Build("mg1", 0, Atmo(150), Suborbital(100), Burn(60), Coast(30)));
                Orbiting(r1, 690000, 0.01);
                double ce = r1.EndUT;
                var tree = new RecordingTree { Id = "mg", TreeName = "mg" };
                tree.AddOrReplaceRecording(r1);
                Assert.Equal(1, SplitRuleV4.MarkCommitEnds(tree, null));

                // Commit 2, appended at the commit end (5.4). It is made from a source that
                // carries the old tip's marker, as a deep clone of the live copy would.
                Recording r2 = Build("mg2", ce, Coast(60), Rails(5000, "Kerbin", 690000, 0.01));
                r2.SplitCommitEnd = true;
                SplitRuleV4.StartAppendedPiece(r2);
                Assert.True(r2.SplitPending);
                Assert.False(r2.SplitCommitEnd);
                Assert.Equal(SplitRuleV4.Version, r2.SplitRuleVersion);
                r1.ChainId = r2.ChainId = "mgc";
                r1.ChainIndex = 0;
                r2.ChainIndex = 1;
                tree.AddOrReplaceRecording(r2);
                Assert.Equal(1, SplitRuleV4.MarkCommitEnds(tree, null));
                Assert.Equal(SegmentEnvironment.ExoBallistic, r1.TrackSections.Last().environment);
                Assert.Equal(SegmentEnvironment.ExoBallistic, r2.TrackSections.First().environment);

                // The pass's merge round, both rows pending: the commit end is not in the cut set.
                var line = CheckedLines(tree, null).Single();
                SplitRuleV4.LoadCommitFacts(line);
                var j = SplitRuleV4.Judge(line, new SplitRuleV4.Options());
                var cuts = j.Kept.Select(c => c.CutUT).ToList();
                output.WriteLine("ce=" + ce.ToString("R", Ic) + " kept=" + string.Join(",", cuts) + " fixed=" + string.Join(",", j.FixedBoundaries));
                Assert.DoesNotContain(cuts, ut => Math.Abs(ut - ce) < 1e-3);
                Assert.Equal("commit-end", SplitRuleV4.MergeRefusal(r1, r2, cuts));

                // The predicate is version 4's alone: on version-3 copies of the rows it says nothing.
                Recording v3a = Recording.DeepClone(r1), v3b = Recording.DeepClone(r2);
                v3a.SplitRuleVersion = v3b.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionBurnCuts;

                // After the pass that judged the line: both organized.
                Assert.Equal(2, SplitRuleV4.ClearPendingAfterPass(tree.Recordings.Values, new HashSet<string> { "mg1", "mg2" }, null));
                Assert.Equal("organized", SplitRuleV4.MergeRefusal(r1, r2, null));

                // After that pass, a save and a load (the next pass, a cold load).
                RecordingTree loaded = ThroughTheCodec(tree);
                Assert.False(loaded.Recordings["mg1"].SplitPending || loaded.Recordings["mg1"].SplitCommitEnd);
                Assert.Equal("organized", SplitRuleV4.MergeRefusal(loaded.Recordings["mg1"], loaded.Recordings["mg2"], null));

                // Inside one pending commit the guard refuses only a cut-set join.
                Recording p1 = Stamped(Build("mp1", 0, Lko(500))), p2 = Stamped(Build("mp2", 500, Lko(500)));
                Assert.Null(SplitRuleV4.MergeRefusal(p1, p2, new List<double>()));
                Assert.Equal("cut-set", SplitRuleV4.MergeRefusal(p1, p2, new List<double> { 500 }));
                Assert.Null(SplitRuleV4.MergeRefusal(v3a, v3b, null));
            }
            finally { RecordingStore.SuppressLogging = false; }
        }

        // Review note 1 of revision 6 (a Re-Fly of a pending HEAD). The Re-Fly merge runs the
        // optimization pass before the splitter (MergeDialog.Commit.cs: the pass after the
        // commit, then TryCommitReFlySupersede, whose journal runs the split), and with no
        // supersede row yet that pass judges the origin's line as its own commit; HEAD is then
        // cut from an organized row, and the fork's line reads HEAD's end as the organized end.
        // When that pass skipped the origin (a route source, a held live copy), the splitter
        // organizes HEAD as it stands. Review note 4: the superseded TIP keeps no flag or marker.
        // catches: a HEAD left pending without a marker (LoadCommitFacts then gives no
        // organized end and HEAD is judged again with the fork), or a superseded row left
        // pending forever.
        [Fact]
        public void ReFlyHead_OrganizedBeforeTheSplit_OrAtTheSplit_AndTheSupersededTipCleared()
        {
            const double rewind = 2000;
            Func<Recording> origin = () =>
            {
                var o = Stamped(Build("ro", 0, Atmo(150), Suborbital(100), Burn(60), Coast(30), Rails(4000, "Kerbin", 690000, 0.01)));
                Orbiting(o, 690000, 0.01);
                return o;
            };
            // The splitter's shape from the origin as it stands: HEAD keeps the flag, TIP gets
            // the flag and the marker (1.5), the fork is new and pending.
            Func<Recording, KeyValuePair<RecordingTree, List<RecordingSupersedeRelation>>> split = o =>
            {
                var tree = new RecordingTree { Id = "rf7", TreeName = "rf7" };
                Recording head = Build("rh", 0, Atmo(150), Suborbital(100), Burn(60), Coast(30), Rails(rewind - 340, "Kerbin", 690000, 0.01));
                Recording tip = Build("rt", rewind, Rails(4340 - rewind, "Kerbin", 690000, 0.01));
                foreach (Recording x in new[] { head, tip }) { x.SplitRuleVersion = o.SplitRuleVersion; x.SplitPending = o.SplitPending; x.ChainId = "rfc"; }
                tip.SplitCommitEnd = o.SplitCommitEnd;
                head.ChainIndex = 0;
                tip.ChainIndex = 1;
                Recording fork = Stamped(Build("rk", rewind, Rails(500, "Kerbin", 690000, 0.01), Burn(40), Rails(3000, "Kerbin", 900000, 0.05)));
                foreach (Recording x in new[] { head, tip, fork }) tree.AddOrReplaceRecording(x);
                var rels = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation { RelationId = "r7", OldRecordingId = "rt", NewRecordingId = "rk", UT = rewind },
                };
                SplitRuleV4.MarkCommitEnds(tree, rels);
                return new KeyValuePair<RecordingTree, List<RecordingSupersedeRelation>>(tree, rels);
            };
            Func<KeyValuePair<RecordingTree, List<RecordingSupersedeRelation>>, SplitRuleV4.LineInput> forkLine = t =>
            {
                var l = CheckedLines(t.Key, t.Value).Single(x => x.Pieces[0].Rec.RecordingId == "rh");
                SplitRuleV4.LoadCommitFacts(l);
                return l;
            };
            Func<SplitRuleV4.Judgment, string> headVerdicts = j => string.Join(";", j.Verdicts.Where(c => c.M.End <= rewind + 1e-3).Select(c => c.Status.ToString()));

            // Production order: commit 1 pending and marked, the merge dialog's pass judges the
            // origin's line (commit 1's own) and organizes it, then the split.
            Recording o1 = origin();
            var t1 = new RecordingTree { Id = "rf7o", TreeName = "rf7o" };
            t1.AddOrReplaceRecording(o1);
            SplitRuleV4.MarkCommitEnds(t1, null);
            var dialogLine = CheckedLines(t1, null).Single();
            SplitRuleV4.LoadCommitFacts(dialogLine);
            Assert.Empty(dialogLine.CommitEnds);
            Assert.Equal(1, SplitRuleV4.ClearPendingAfterPass(t1.Recordings.Values, new HashSet<string> { "ro" }, null));
            var afterSplit = split(o1);
            Assert.False(afterSplit.Key.Recordings["rh"].SplitPending);
            var l1 = forkLine(afterSplit);
            Assert.Equal(rewind, l1.OrganizedUntilUT);
            Assert.Empty(l1.CommitEnds);
            var j1 = SplitRuleV4.Judge(l1, new SplitRuleV4.Options());
            output.WriteLine("organized HEAD: " + Dump(j1));
            Assert.NotEmpty(headVerdicts(j1));
            Assert.All(headVerdicts(j1).Split(';'), st => Assert.Equal("Organized", st));

            // The pass skipped the origin: HEAD would be pending without a marker.
            Recording o2 = origin();
            o2.SplitCommitEnd = true;
            var pendingSplit = split(o2);
            var gap = forkLine(pendingSplit);
            Assert.True(double.IsNaN(gap.OrganizedUntilUT));
            Assert.DoesNotContain("Organized", headVerdicts(SplitRuleV4.Judge(gap, new SplitRuleV4.Options())));
            // Revision 8, review note 2: HEAD is the origin's own object, and a split that
            // copied the marker to TIP without moving it would leave it there too; organizing
            // HEAD drops it, so the key never stays in the save.
            Recording head2 = pendingSplit.Key.Recordings["rh"];
            head2.SplitCommitEnd = true;
            Assert.True(SplitRuleV4.OrganizeHeadAtSplit(head2));
            Assert.False(head2.SplitPending || head2.SplitCommitEnd);
            var l2 = forkLine(pendingSplit);
            Assert.Equal(rewind, l2.OrganizedUntilUT);
            Assert.All(headVerdicts(SplitRuleV4.Judge(l2, new SplitRuleV4.Options())).Split(';'), st => Assert.Equal("Organized", st));

            // Revision 8: the commit marks path ends from the walk the lines read, so the Old
            // side of a supersede row (TIP, replaced on the line by the fork) is never marked,
            // and the fork, the line's end, is.
            Recording o3 = origin();
            var unmarked = split(o3);
            Assert.True(unmarked.Key.Recordings["rt"].SplitPending);
            Assert.False(unmarked.Key.Recordings["rt"].SplitCommitEnd);
            Assert.True(unmarked.Key.Recordings["rk"].SplitCommitEnd);
            Assert.False(unmarked.Key.Recordings["rh"].SplitCommitEnd);

            // The superseded TIP: flag and moved marker cleared by the supersede.
            Recording tip2 = pendingSplit.Key.Recordings["rt"];
            Assert.True(tip2.SplitPending && tip2.SplitCommitEnd);
            Assert.Equal(1, SplitRuleV4.ClearOnSupersede(new[] { tip2 }));
            Assert.False(tip2.SplitPending || tip2.SplitCommitEnd);
            Assert.False(SplitRuleV4.OrganizeHeadAtSplit(afterSplit.Key.Recordings["rh"]));
        }

        // ------------------------------------------------------------------ revision 8: the marker on every row kind

        // Review blocking gap of revision 7: the commit marker was written only on the ends of
        // lines, and no line starts on an EVA kerbal or a debris row, so an EVA or debris tip a
        // live copy held stayed pending with no marker, the 5.4 append after it was pending too,
        // and the guard let commit 2's merge round glue the later walk into commit 1's row
        // (the reviewer's probe: mark1=0 mark2=0 refusal=(null)). The commit now marks every
        // row that ends its own path, whatever its kind. Commit 2 appends two pieces of one
        // flight (review note 1): the join at the commit end is refused, the join after it is
        // not. Right after commit 2, through a save and a load, after the pass, and after the
        // pass plus a save and a load.
        // catches: the marker written only on line ends, the marker read from the second row
        // instead of the first, or either refusal missing.
        [Theory]
        [InlineData(0)] // an EVA kerbal
        [InlineData(1)] // a debris row
        [InlineData(2)] // a vessel
        public void MergeGuard_ARowFlownAgainAcrossTheCommitEnd_EveryRowKind_RefusedAtTheCommitEndOnly(int kindValue)
        {
            RecordingStore.SuppressLogging = true;
            try
            {
                Action<Recording> kind = r =>
                {
                    if (kindValue == 0) r.EvaCrewName = "Valentina Kerman";
                    if (kindValue == 1) r.IsDebris = true;
                    r.VesselPersistentId = 4242;
                    r.ChainId = "fk";
                };
                Recording k1 = Stamped(Build("fk1", 0, Lko(500)));
                kind(k1);
                k1.ChainIndex = 0;
                var tree = new RecordingTree { Id = "fk", TreeName = "fk" };
                tree.AddOrReplaceRecording(k1);
                Assert.Equal(kindValue == 2, SplitRuleV4.JudgmentCovers(k1));
                Assert.Equal(1, SplitRuleV4.MarkCommitEnds(tree, null));
                Assert.True(k1.SplitPending && k1.SplitCommitEnd);

                // Commit 2 (the live copy held commit 1's tree, so no pass ran): the later flight
                // appended at the commit end, in two pieces of its own.
                Recording k2 = Build("fk2", 500, Lko(300));
                Recording k3 = Build("fk3", 800, Lko(200));
                foreach (Recording r in new[] { k2, k3 }) { SplitRuleV4.StartAppendedPiece(r); kind(r); tree.AddOrReplaceRecording(r); }
                k2.ChainIndex = 1;
                k3.ChainIndex = 2;
                Assert.Equal(1, SplitRuleV4.MarkCommitEnds(tree, null));
                Assert.True(k1.SplitCommitEnd && !k2.SplitCommitEnd && k3.SplitCommitEnd);
                var none = new List<double>();
                Func<RecordingTree, string> probe = t =>
                    SplitRuleV4.MergeRefusal(t.Recordings["fk1"], t.Recordings["fk2"], none) + "|"
                    + (SplitRuleV4.MergeRefusal(t.Recordings["fk2"], t.Recordings["fk3"], none) ?? "(null)");
                output.WriteLine("kind=" + kindValue + " after commit 2: " + probe(tree));
                Assert.Equal("commit-end|(null)", probe(tree));
                Assert.Equal("commit-end|(null)", probe(ThroughTheCodec(tree)));

                // The pass: its merge round may join the later flight's own pieces, never across
                // the commit end; at its end the rows are organized.
                var all = new HashSet<string> { "fk1", "fk2", "fk3" };
                Assert.Equal(3, SplitRuleV4.ClearPendingAfterPass(tree.Recordings.Values, all, all));
                Assert.Equal("organized", SplitRuleV4.MergeRefusal(k1, k2, none));
                RecordingTree loaded = ThroughTheCodec(tree);
                Assert.False(loaded.Recordings["fk1"].SplitPending || loaded.Recordings["fk1"].SplitCommitEnd);
                Assert.Equal("organized", SplitRuleV4.MergeRefusal(loaded.Recordings["fk1"], loaded.Recordings["fk2"], none));
            }
            finally { RecordingStore.SuppressLogging = false; }
        }

        // Found while closing the gap above: a debris piece past its lifetime that the player
        // switches to continues as a plain segment (SwitchSegmentBuilder
        // .InheritDebrisIdentityFromParent), a judged row whose only predecessor is debris. It
        // lay on no line (the debris start is skipped, the continuation counted as reached), so
        // no pass judged it and it stayed pending forever. It starts its own line now, and the
        // commit marks the path's end, the plain segment, not the debris piece it continues.
        // catches: a judged row reached only from an EVA or debris row left on no line.
        [Fact]
        public void BuildLines_AJudgedRowReachedOnlyFromDebris_StartsItsOwnLine()
        {
            Recording d = Stamped(Build("dd", 0, Lko(60)));
            d.IsDebris = true;
            d.VesselPersistentId = 5151;
            Recording s = Stamped(Build("ds", 400, Lko(500)));
            s.VesselPersistentId = 5151;
            RecordingTree tree = SwitchChain("dsc", d, s);
            var lines = CheckedLines(tree, null);
            Assert.Equal(new[] { "ds" }, lines.Select(l => string.Join(",", l.Pieces.Select(p => p.Rec.RecordingId))).ToArray());
            Assert.Equal(1, SplitRuleV4.MarkCommitEnds(tree, null));
            Assert.True(s.SplitCommitEnd);
            Assert.False(d.SplitCommitEnd);
        }

        // Revision 8 fix-up (the confirm review's blocking gap): with only a judged row's
        // successor counted as reached, a line that walks through a debris row (a vessel whose
        // continuation is debris, a debris piece past its lifetime then continued as a plain
        // segment) reached the plain segment while the segment, reached only from debris, also
        // started its own line: judged twice in one pass (the reviewer's probe
        // `lines=vv,vd,vs | vs`). A debris or EVA predecessor reaches when it lies on a line
        // itself, so the segment starts its own line only when the debris lies on none.
        // catches: a judged row on two lines, or one on none.
        [Fact]
        public void BuildLines_ARowAfterDebrisOnALine_StaysOnThatLineOnly()
        {
            Recording v = Stamped(Build("vv", 0, Lko(300)));
            Recording d = Stamped(Build("vd", 300, Lko(60)));
            Recording s = Stamped(Build("vs", 700, Lko(500)));
            v.VesselPersistentId = d.VesselPersistentId = s.VesselPersistentId = 6262;
            d.IsDebris = true;
            RecordingTree tree = SwitchChain("vdsc", v, d, s);
            var lines = CheckedLines(tree, null);
            Assert.Equal(new[] { "vv,vd,vs" }, lines.Select(l => string.Join(",", l.Pieces.Select(p => p.Rec.RecordingId))).ToArray());
            Assert.Equal(1, SplitRuleV4.MarkCommitEnds(tree, null));
            Assert.True(s.SplitCommitEnd);
        }

        // Found by the line invariant over the fixtures (refly-autopilot-recorded): a Re-Fly that
        // superseded the whole chain (both pieces Old sides of rows naming one fork) left the
        // fork on no line, because it counted as reached from the line's head, itself an Old
        // side on no line. An Old side never reaches; the fork starts the line, once, however
        // many Old sides resolve to it.
        // catches: a fork on no line, or on one line per Old side.
        [Fact]
        public void BuildLines_AForkThatSupersededTheWholeChain_StartsTheLineOnce()
        {
            Recording h = Stamped(Build("wh", 0, Lko(300)));
            Recording t = Stamped(Build("wt", 300, Lko(300)));
            Recording f = Stamped(Build("wf", 150, Lko(600)));
            h.ChainId = t.ChainId = "wc";
            h.ChainIndex = 0;
            t.ChainIndex = 1;
            var tree = new RecordingTree { Id = "wsc", TreeName = "wsc" };
            foreach (Recording r in new[] { h, t, f }) tree.AddOrReplaceRecording(r);
            var rels = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { RelationId = "w1", OldRecordingId = "wt", NewRecordingId = "wf", UT = 150 },
                new RecordingSupersedeRelation { RelationId = "w2", OldRecordingId = "wh", NewRecordingId = "wf", UT = 150 },
            };
            var lines = CheckedLines(tree, rels);
            Assert.Equal(new[] { "wf" }, lines.Select(l => string.Join(",", l.Pieces.Select(p => p.Rec.RecordingId))).ToArray());
        }

        // Review note 1 of revision 6, kept by a gate (revision 8, review note 3): the Re-Fly
        // merge runs the optimization pass before TryCommitReFlySupersede, whose journal runs
        // the splitter, so the origin's line is organized before HEAD is cut (5.3). Reads the
        // production source: the order inside the merge commit, and no other production caller
        // of the journal merge or of the supersede commit.
        // catches: the pass moved after the supersede commit, or a second production path that
        // runs the journal merge without the pass before it.
        [Fact]
        public void ReFlyMerge_RunsThePassBeforeTheSplit_SourceOrder()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = System.IO.Path.Combine(root, "Source", "Parsek");
            string commitPath = System.IO.Path.Combine(src, "Rewind", "MergeDialog.Commit.cs");
            string commit = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(commitPath));
            int pass = commit.IndexOf("CommittedListOptimizer.RunOptimizationPass();", StringComparison.Ordinal);
            int supersede = commit.IndexOf("TryCommitReFlySupersede(activeReFlyTargetHint", StringComparison.Ordinal);
            Assert.True(pass > 0, "the merge commit's pass not found");
            Assert.True(supersede > pass, "TryCommitReFlySupersede must come after the pass");
            foreach (string path in System.IO.Directory.GetFiles(src, "*.cs", System.IO.SearchOption.AllDirectories))
            {
                string rel = path.Substring(src.Length + 1).Replace('\\', '/');
                if (rel.StartsWith("InGameTests/", StringComparison.Ordinal) || rel == "Rewind/MergeJournalOrchestrator.cs"
                    || rel == "Rewind/MergeDialog.Commit.cs")
                    continue;
                string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
                Assert.True(text.IndexOf("MergeJournalOrchestrator.RunMerge(", StringComparison.Ordinal) < 0, rel + " runs the journal merge");
                Assert.True(text.IndexOf("TryCommitReFlySupersede(", StringComparison.Ordinal) < 0, rel + " commits a supersede");
            }
        }

        // ------------------------------------------------------------------ two sessions (2.2)

        private static string Rows(IEnumerable<Recording> rows)
        {
            var sb = new StringBuilder();
            foreach (Recording r in rows)
            {
                sb.Append(r.RecordingId).Append(':').Append(r.StartUT.ToString("R", Ic)).Append('-').Append(r.EndUT.ToString("R", Ic));
                foreach (TrackSection s in r.TrackSections)
                    sb.Append(" [").Append(s.environment).Append(' ').Append(s.startUT.ToString("R", Ic)).Append(' ')
                        .Append(s.endUT.ToString("R", Ic)).Append(' ').Append(s.checkpoints?.Count ?? 0).Append(']');
                sb.Append(" pts=").Append(r.Points.Count).Append(" segs=").Append(r.OrbitSegments.Count)
                    .Append(" term=").Append(r.TerminalStateValue).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>The first commit's rows: its recording cut at every kept cut before
        /// <paramref name="until"/> (a deep clone, cut with the real SplitAtSection).</summary>
        private static string FirstCommitRows(Recording first, IEnumerable<SplitRuleV4.CutCandidate> kept, double until)
        {
            Recording head = Recording.DeepClone(first);
            var tips = new List<Recording>();
            foreach (var c in kept.Where(c => c.CutUT < until && !c.AtPieceEdge).OrderByDescending(c => c.CutUT))
            {
                int idx = head.TrackSections.FindIndex(s => Math.Abs(s.startUT - c.CutUT) < 1e-6);
                if (idx <= 0) continue;
                Recording tip = RecordingOptimizer.SplitAtSection(head, idx);
                if (tip != null) { tip.RecordingId = first.RecordingId + "@" + c.CutUT.ToString("F1", Ic); tips.Insert(0, tip); }
            }
            var rows = new List<Recording> { head };
            rows.AddRange(tips);
            return Rows(rows);
        }

        // The two-session shape (design 2.2, 7.2 item 6): circularize, commit while still in
        // physics (the terminal orbit decides the insertion), then a later Fly back that burns
        // 60 s after the committed end. Run A: the first commit alone. Run B: both commits, the
        // first commit's rows organized (prior cuts, committed end fence). B' re-judges the
        // first commit's maneuvers with only the committed end. The gate (revision 4): A, B and
        // B' give the first commit byte-equal rows. C judges both commits as one (reported).
        [Fact]
        public void TwoSessions_TheFirstCommitsRowsAreByteEqual()
        {
            Recording first = Build("s1", 0, Atmo(150), Suborbital(100), Burn(60), Coast(240), Coast(100));
            first.TerminalStateValue = TerminalState.Orbiting;
            first.TerminalOrbitBody = "Kerbin";
            first.TerminalOrbitSemiMajorAxis = 690000;
            first.TerminalOrbitEccentricity = 0.01;
            first.TerminalOrbitEpoch = first.EndUT;
            double committedEnd = first.EndUT;

            // Run A: the first commit alone.
            var lineA = Line(first, terminalReadable: true);
            var a = SplitRuleV4.Judge(lineA, new SplitRuleV4.Options());
            string rowsA = FirstCommitRows(first, a.Kept, committedEnd);

            // The later session: a switch continuation 30 s after the committed end, a burn 60 s
            // after the committed end, then a higher orbit.
            Recording second = Build("s2", committedEnd + 30, Coast(30), Burn(40), Rails(5000, "Kerbin", 900000, 0.05));
            var tree = new RecordingTree { Id = "ts", TreeName = "ts" };
            first.ChildBranchPointId = "bp_sw";
            second.ParentBranchPointId = "bp_sw";
            tree.AddOrReplaceRecording(first);
            tree.AddOrReplaceRecording(second);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_sw", UT = committedEnd + 30, Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { "s1" }, ChildRecordingIds = new List<string> { "s2" },
            });
            var built = CheckedLines(tree, null).Single();
            Assert.True(built.Pieces[1].EntersBySwitch);

            // The stored state (revision 7: the readings come from LoadCommitFacts): the second
            // commit's row is pending and marked; the first is organized (B) or still pending
            // and marked (B', no pass between the commits).
            Stamped(first);
            Stamped(second).SplitCommitEnd = true;
            Func<bool, SplitRuleV4.LineInput> stored = firstPending =>
            {
                first.SplitPending = first.SplitCommitEnd = firstPending;
                var l = CheckedLines(tree, null).Single();
                SplitRuleV4.LoadCommitFacts(l);
                return l;
            };

            // Run B: both commits, the first commit organized.
            var lineB = stored(false);
            Assert.Empty(lineB.CommitEnds);
            Assert.Equal(committedEnd, lineB.OrganizedUntilUT);
            foreach (var c in a.Kept) lineB.PriorCuts.Add(new SplitRuleV4.PriorCut { UT = c.CutUT, Rule = c.Rule });
            var b = SplitRuleV4.Judge(lineB, new SplitRuleV4.Options());
            string rowsB = FirstCommitRows(first, b.Kept, committedEnd);

            // B': the same, but the first commit's maneuvers judged again (no prior cuts).
            var lineB2 = stored(true);
            Assert.Equal(new[] { committedEnd }, lineB2.CommitEnds.ToArray());
            Assert.True(double.IsNaN(lineB2.OrganizedUntilUT));
            var b2 = SplitRuleV4.Judge(lineB2, new SplitRuleV4.Options());
            string rowsB2 = FirstCommitRows(first, b2.Kept, committedEnd);

            // C: both commits judged as one.
            var c1 = SplitRuleV4.Judge(CheckedLines(tree, null).Single(), new SplitRuleV4.Options());
            string rowsC = FirstCommitRows(first, c1.Kept, committedEnd);

            string summary = "A:  " + Dump(a) + "\n" + rowsA + "\nB:  " + Dump(b) + "\n" + rowsB + "\nB': " + Dump(b2) + "\n" + rowsB2
                + "\nC:  " + Dump(c1) + "\n" + rowsC
                + "\nA==B " + (rowsA == rowsB) + " A==B' " + (rowsA == rowsB2) + " A==C " + (rowsA == rowsC);
            output.WriteLine(summary);
            SplitRuleV4Phase0Tests.WriteScratch("two-session.md", new StringBuilder(summary));
            Assert.Single(a.Kept);
            Assert.Equal(SplitRuleV4.Rule.A1, a.Kept.First().Rule);
            Assert.Equal(rowsA, rowsB);
            // Finding 2 (reproduced): revision 3's B' read "F -> ? unknown-side". The gate does
            // not lean on the prior cuts: the committed end alone reads what the commit read.
            Assert.Equal(rowsA, rowsB2);
            // One session (C) reads the burn's after-coast through to the later flight and
            // reports it; the design states this difference (3.2).
            // The later burn is its own maneuver after the committed end.
            Assert.Contains(b.Maneuvers, m => m.Start > committedEnd);
        }
    }
}
