using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The P9 rig's capture fixes after the 2026-11-28 P9-burst-dust flights
    /// (design-part-ghost-parity.md G.7, "Rig capture fixes"): what the burst and dust driver
    /// failed to capture or count, each pinned where it is pure and source-pinned where it lives
    /// in the live driver.
    /// </summary>
    public class PartParityRigCaptureTests
    {
        private static string ReadSource(params string[] parts)
            => PartParityStateRulesTests.StripComments(File.ReadAllText(Path.Combine(
                new[] { SyntheticRecordingTests.ResolveProjectRoot(), "Source", "Parsek" }.Concat(parts).ToArray())));

        private static string Body(string text, string signature)
        {
            string body = PartParityStateRulesTests.MethodBody(text, signature);
            Assert.True(body != null, signature + " moved; this cell is vacuous");
            return body;
        }

        private static string Driver() => ReadSource("TestCommands", "PartParityBurstDriver.cs");

        private static string DustDriver() => ReadSource("TestCommands", "PartParityBurstDriver.Dust.cs");

        // ----- tagging: an effect counts once, whichever pass tagged it -----

        [Fact]
        public void TagOnce_ACountsAnObjectOnce_HoweverManyPassesSeeIt()
        {
            var ghost = new HashSet<object>();
            int count = 0;
            object standIn = new object();
            // the ghost trigger spawns a stand-in and tags it itself ...
            Assert.True(PartParityBurstPlan.TagOnce(ghost, standIn, ref count));
            // ... and the transient-record pass sees the same object next frame
            Assert.False(PartParityBurstPlan.TagOnce(ghost, standIn, ref count));
            Assert.Equal(1, count);
            Assert.True(PartParityBurstPlan.TagOnce(ghost, new object(), ref count));
            Assert.Equal(2, count);
            Assert.False(PartParityBurstPlan.TagOnce(ghost, (object)null, ref count));
            Assert.False(PartParityBurstPlan.TagOnce(null, new object(), ref count));
            Assert.Equal(2, count);
        }

        [Fact]
        public void TheDriver_TagsOnlyThroughTagOnce()
        {
            // A stand-in added straight to GhostObjects was counted by neither pass (the 2026-11-28
            // flights: every custom explosion read ghostTagged=0 while its ghost drew), and the
            // decoupler's emitters were counted for the setup status but not written to the
            // sidecar's trigger.realTagged (29 decouple cases INVALID(parity-instrument)).
            string text = Driver();
            Assert.DoesNotMatch(@"\.(GhostObjects|RealObjects|RealEmitters)\.Add\(", text);
            Assert.DoesNotMatch(@"\b(RealTagged|GhostTagged)\s*(\+\+|\+=)", text);
            Assert.Contains("PartParityBurstPlan.TagOnce(t.RealEmitters, r, ref run.RealTagged)", Body(text, "private static void TriggerReal("));
            Assert.Contains("TagGhost(run, t, go);", Body(text, "private static void TriggerGhost("));
            // The setup status reads the same count the sidecar writes.
            string measure = Body(text, "private static void MeasureBurst(");
            Assert.Contains("int realTagged = run.RealTagged;", measure);
            Assert.DoesNotContain("RealEmitters", measure);
            Assert.Contains("{ \"realTagged\", PartParityJson.Int(run.RealTagged) }", Body(text, "internal static void FillSidecar("));
        }

        [Fact]
        public void TheStructure_NamesTheObjectsThatDraw_NotTheRoots()
        {
            // Stock's decouple effect is the decoupler's emitter object; the ghost's copy sits
            // under a GhostDecoupleBurstFx root with the emitter's own name. Naming roots read
            // missing-burst:fx_gasBurst_white + extra-burst:GhostDecoupleBurstFx on every decouple.
            string text = Driver();
            string note = Body(text, "private static void NoteNames(");
            Assert.Contains("GetComponentsInChildren<Renderer>(true)", note);
            Assert.Contains("r.gameObject.name", note);
            Assert.Contains("NoteNames(go, run.RealNames)", Body(text, "private static void TagReal("));
            Assert.Contains("NoteNames(go, run.GhostNames)", Body(text, "private static void TagGhost("));
            Assert.Equal("fx_gasBurst_white", PartParityBurstPlan.StripClone("fx_gasBurst_white(Clone)"));
        }

        // ----- the decouple framing -----

        [Fact]
        public void TheDecoupleFamily_FramesItsGasBurst_TheOthersKeepTheExplosionFraming()
        {
            foreach (string family in new[] { PartParityFxRules.FamilyExplode, PartParityFxRules.FamilyVesselExplode, PartParityFxRules.FamilyBurstCustom })
                foreach (string view in PartParityFxRules.BurstViews)
                    Assert.Equal(PartParityBurstPlan.BurstOrthoM(view), PartParityBurstPlan.BurstOrthoM(view, family, 1.25));

            string d = PartParityFxRules.FamilyDecouple;
            Assert.Equal(3.0, PartParityBurstPlan.BurstOrthoM(PartParityFxRules.ViewBurstSide, d, 1.25), 9);
            Assert.Equal(3.0, PartParityBurstPlan.BurstOrthoM(PartParityFxRules.ViewBurstTop, d, 0.625), 9);
            Assert.Equal(9.0, PartParityBurstPlan.BurstOrthoM(PartParityFxRules.ViewBurstFar, d, 1.25), 9);
            // a 5 m decoupler's bigger burst stays in the frame
            Assert.Equal(6.0, PartParityBurstPlan.BurstOrthoM(PartParityFxRules.ViewBurstSide, d, 5.0), 9);
            Assert.Equal(18.0, PartParityBurstPlan.BurstOrthoM(PartParityFxRules.ViewBurstFar, d, 5.0), 9);
            Assert.Equal(3.0, PartParityBurstPlan.BurstOrthoM(PartParityFxRules.ViewBurstSide, d, double.NaN), 9);

            // X0 U3 read the gas burst at 256 px over 12 m (21.3 px a metre); the burst tile at the
            // explosion framing gave 4.3 px a metre, the decouple framing gives U3's density back.
            int tile = PartParityBurstPlan.BurstMaxTilePx;
            double explosionPxPerM = PartParityBurstPlan.MetresToPx(1.0, PartParityBurstPlan.BurstOrthoM(PartParityFxRules.ViewBurstSide), tile).Value;
            double decouplePxPerM = PartParityBurstPlan.MetresToPx(1.0, PartParityBurstPlan.BurstOrthoM(PartParityFxRules.ViewBurstSide, d, 1.25), tile).Value;
            Assert.True(explosionPxPerM < 5.0, explosionPxPerM.ToString());
            Assert.True(decouplePxPerM >= 256.0 / 12.0, decouplePxPerM.ToString());
        }

        [Fact]
        public void TheBurstCapture_AndItsMeasure_ReadTheSameFraming()
        {
            string text = Driver();
            Assert.Contains("PartParityBurstPlan.BurstOrthoM(view, run.Option.Family, wc.Entry?.SizeMeters ?? double.NaN)",
                Body(text, "private static void CaptureFrame("));
            Assert.Contains("PartParityBurstPlan.BurstOrthoM(view, o.Family, wc.Entry?.SizeMeters ?? double.NaN)",
                Body(text, "private static void MeasureBurst("));
            Assert.DoesNotMatch(@"BurstOrthoM\(view\)", Body(text, "private static void PoseBurstView("));
        }

        // ----- the dust layer is a matte -----

        [Fact]
        public void EveryLayerButFlame_IsMatted()
        {
            Assert.False(PartParityFxRules.LayerIsMatted(PartParityFxRules.LayerFlame));
            Assert.True(PartParityFxRules.LayerIsMatted(PartParityFxRules.LayerSmoke));
            Assert.True(PartParityFxRules.LayerIsMatted(PartParityFxRules.LayerDust));
        }

        [Fact]
        public void ADustPixel_RenderedOnceOverBlack_CoversNothing_TheMatteCoversIt()
        {
            // An alpha-blended dust particle at 60 % over the clear: a particle shader leaves the
            // target's alpha at the clear's 0, so the over-black render's alpha byte is 0.
            byte[] overBlack = { 120, 110, 90, 0 };
            byte[] overWhite = { 222, 212, 192, 0 };
            Assert.False(PartParityFxRules.SampleCovered(PartParityFxRules.LayerDust,
                overBlack[0], overBlack[1], overBlack[2], overBlack[3]));
            byte[] matte = PartParityMetrics.ComposeMatte(overBlack, overWhite, out _);
            Assert.True(PartParityFxRules.SampleCovered(PartParityFxRules.LayerDust, matte[0], matte[1], matte[2], matte[3]));
        }

        [Fact]
        public void TheDustRound_RendersTheDustLayerAsAMatte()
        {
            string text = DustDriver();
            string round = Body(text, "private static void DustRound(");
            Assert.Contains("RenderLayer(f, PartParityFxRules.LayerDust, fromReal ? realDust : ghostDust)", round);
            Assert.Contains("RenderLayer(f, PartParityFxRules.LayerFlame, fromReal ? realFlame : ghostFlame)", round);
            Assert.DoesNotMatch(@"\.Add\(\s*f\.Render\(", round);
            string layer = Body(text, "private static byte[] RenderLayer(");
            Assert.Contains("PartParityFxRules.LayerIsMatted(layer)", layer);
            Assert.Contains("f.Render(show, Color.white)", layer);
            Assert.Contains("PartParityMetrics.ComposeMatte(over, white, out _)", layer);
        }

        // ----- the burst controls' measures (flight `2026-11-28_1839`) -----

        private static PartParityBurstSideMeasures Side(int[] cores, double[][] centroids = null, double[][] chroma = null)
        {
            var bins = new List<PartParityBurstBinMeasures>();
            for (int b = 0; b < cores.Length; b++)
                bins.Add(new PartParityBurstBinMeasures
                {
                    CorePx = cores[b], EnvelopePx = cores[b],
                    CoreCentroid = cores[b] > 0 ? centroids?[b] : null,
                    Chromaticity = cores[b] > 0 ? chroma?[b] : null,
                });
            return PartParityBurstMetrics.MeasureSide(bins);
        }

        private static readonly PartParityBurstSource Source8 = new PartParityBurstSource
            { RealPx = new[] { 64.0, 64.0 }, GhostPx = new[] { 64.0, 64.0 }, DiameterPx = 8.0 };

        [Fact]
        public void TheCentroid_IsReadWhereTheBlastWasPlaced_NotWhereItsCloudDrifted()
        {
            // ctl-burst-real-vs-real: the same blast, its cloud wandering 9 px apart by the peak
            // bin (over 1.1 part diameters, the 0.3 line), placed alike at the first core bin.
            int[] cores = { 0, 400, 1600, 2800, 2000, 500, 0, 0 };
            double[][] real = { null, new[] { 60.0, 57.0 }, new[] { 60.0, 56.0 }, new[] { 60.0, 58.0 }, new[] { 60.0, 58.0 }, new[] { 60.0, 59.0 }, null, null };
            double[][] ghost = { null, new[] { 60.5, 57.5 }, new[] { 59.0, 52.0 }, new[] { 57.0, 50.0 }, new[] { 57.0, 49.0 }, new[] { 56.0, 50.0 }, null, null };
            PartParityBurstCompare c = PartParityBurstMetrics.Compare(Side(cores, real), Side(cores, ghost), Source8, PartParityFxRules.LayerFlame);
            Assert.True(c.CentroidOffset < PartParityFxRules.BurstCentroidOffsetWarn, c.CentroidOffset.ToString());
            Assert.Empty(PartParityBurstMetrics.FailingMeasures(PartParityFxRules.LayerFlame, Side(cores, real), Side(cores, ghost), c));
            // ctl-burst-shift: a blast placed 12 px (3 m) off still fails, from its first core bin on.
            double[][] shifted = { null, new[] { 60.0, 45.0 }, new[] { 60.0, 44.0 }, new[] { 60.0, 46.0 }, new[] { 60.0, 46.0 }, new[] { 60.0, 47.0 }, null, null };
            c = PartParityBurstMetrics.Compare(Side(cores, real), Side(cores, shifted), Source8, PartParityFxRules.LayerFlame);
            Assert.Equal(1.5, c.CentroidOffset.Value, 9);
            Assert.Contains("centroid-offset", PartParityBurstMetrics.FailingMeasures(PartParityFxRules.LayerFlame, Side(cores, real), Side(cores, shifted), c));
            // A late ghost: each side's own first core bin.
            int[] late = { 0, 0, 0, 400, 1600, 2800, 2000, 500 };
            double[][] lateAt = { null, null, null, new[] { 60.0, 57.0 }, new[] { 59.0, 52.0 }, new[] { 57.0, 50.0 }, new[] { 57.0, 49.0 }, new[] { 56.0, 50.0 } };
            c = PartParityBurstMetrics.Compare(Side(cores, real), Side(late, lateAt), Source8, PartParityFxRules.LayerFlame);
            Assert.Equal(0.0, c.CentroidOffset.Value, 9);
            Assert.Equal(1, PartParityBurstMetrics.FirstCoreBin(Side(cores, real)));
            Assert.Null(PartParityBurstMetrics.FirstCoreBin(Side(new[] { 0, 0 })));
        }

        [Fact]
        public void Colour_IsJudgedApartFromTiming()
        {
            // ctl-burst-late: the same fire 2 bins late. Bin by bin it is a younger, yellower fire
            // (the flight read hue L1 1.23 at the real peak bin); paired by the onset it matches.
            double[] white = { 0.34, 0.33 }, yellow = { 0.45, 0.40 }, orange = { 0.55, 0.35 }, red = { 0.62, 0.30 };
            int[] cores = { 0, 400, 1600, 2800, 2000, 500, 0, 0 };
            int[] late = { 0, 0, 0, 400, 1600, 2800, 2000, 500 };
            double[][] phases = { null, white, yellow, orange, red, red, null, null };
            double[][] latePhases = { null, null, null, white, yellow, orange, red, red };
            PartParityBurstSideMeasures r = Side(cores, null, phases), g = Side(late, null, latePhases);
            PartParityBurstCompare c = PartParityBurstMetrics.Compare(r, g, null, PartParityFxRules.LayerFlame);
            Assert.Equal(2.0, c.OnsetDeltaBins);
            Assert.Equal(0.0, c.ChromaDistance);
            Assert.Equal(0.0, c.ChromaDistanceMean);
            List<string> failing = PartParityBurstMetrics.FailingMeasures(PartParityFxRules.LayerFlame, r, g, c);
            Assert.Contains("onset", failing);
            Assert.DoesNotContain("colour", failing);
            // ctl-burst-hue still fails colour, on time: every phase another hue.
            double[][] wrong = { null, red, red, red, white, white, null, null };
            Assert.Contains("colour", PartParityBurstMetrics.FailingMeasures(PartParityFxRules.LayerFlame, r, Side(cores, null, wrong),
                PartParityBurstMetrics.Compare(r, Side(cores, null, wrong), null, PartParityFxRules.LayerFlame)));
        }

        // ----- the burst controls' measures (flight `2026-11-28_1922`) -----

        private static PartParityBurstSideMeasures RadiusSide(int[] cores, int[] envelopes, double?[] radii)
        {
            var bins = new List<PartParityBurstBinMeasures>();
            for (int b = 0; b < cores.Length; b++)
                bins.Add(new PartParityBurstBinMeasures { Samples = 7, CorePx = cores[b], EnvelopePx = envelopes[b], RadiusPx = radii[b] });
            return PartParityBurstMetrics.MeasureSide(bins);
        }

        [Fact]
        public void AGhostFireOutAtTheRealPeak_IsRadiusZero_NotUnmeasured()
        {
            // ctl-burst-power, burst-side flame of the flight: the prefab one index lower is out
            // (no envelope) at the real peak bin 3; the ratio read null there and the control's
            // radius passed. Peak area alone (2905 / 2964) cannot see it.
            PartParityBurstSideMeasures real = RadiusSide(new[] { 467, 1685, 2964, 2528, 329, 0 },
                new[] { 1696, 4086, 5552, 5933, 3396, 1364 }, new double?[] { 32, 52.5, 60, 59, 64, 69 });
            PartParityBurstSideMeasures ghost = RadiusSide(new[] { 743, 2905, 0, 0, 0, 0 },
                new[] { 2452, 5036, 3361, 0, 0, 0 }, new double?[] { 32, 42, 36, null, null, null });
            Assert.Equal(3, real.PeakBin);
            PartParityBurstCompare c = PartParityBurstMetrics.Compare(real, ghost, Source8, PartParityFxRules.LayerFlame);
            Assert.Equal(0.0, c.RadiusRatio);
            List<string> failing = PartParityBurstMetrics.FailingMeasures(PartParityFxRules.LayerFlame, real, ghost, c);
            Assert.Contains(PartParityFxRules.MeasureRadius, failing);
            Assert.DoesNotContain(PartParityFxRules.MeasurePeakArea, failing);
            // The judge reads it: the schedule's index and the radius.
            var e = new PartParityBurstControlEvidence { RealBlasts = 1, GhostBlasts = 1, ScheduleIndexDiffers = true };
            foreach (string m in failing) e.FailingMeasures.Add(m);
            e.FailingMeasures.Add(PartParityFxRules.MeasureSchedule);
            Assert.Equal(TestCommandPartParitySweep.ControlsOk,
                PartParityFxRules.JudgeBurstControl(TestCommandPartParitySweep.ControlBurstPower, e, out string detail));
            Assert.Null(detail);
        }

        [Fact]
        public void TheRadiusRatio_StaysNullOnlyWhereNothingCanBeRead()
        {
            var realPeak = new PartParityBurstBinMeasures { CorePx = 100, EnvelopePx = 300, RadiusPx = 40.0 };
            Assert.Equal(0.5, PartParityBurstMetrics.RadiusRatio(realPeak, new PartParityBurstBinMeasures { EnvelopePx = 50, RadiusPx = 20.0 }));
            Assert.Equal(0.0, PartParityBurstMetrics.RadiusRatio(realPeak, new PartParityBurstBinMeasures { EnvelopePx = 0 }));
            // A ghost envelope with no radius (no source point) and a real side with none stay null.
            Assert.Null(PartParityBurstMetrics.RadiusRatio(realPeak, new PartParityBurstBinMeasures { EnvelopePx = 50 }));
            Assert.Null(PartParityBurstMetrics.RadiusRatio(new PartParityBurstBinMeasures { EnvelopePx = 300 },
                new PartParityBurstBinMeasures { EnvelopePx = 0 }));
            Assert.Null(PartParityBurstMetrics.RadiusRatio(realPeak, null));
            // A ghost the same size at the real peak still passes.
            PartParityBurstSideMeasures same = RadiusSide(new[] { 400, 2000, 2800, 600 }, new[] { 1500, 4000, 5000, 3000 },
                new double?[] { 30, 50, 58, 60 });
            PartParityBurstCompare c = PartParityBurstMetrics.Compare(same, same, Source8, PartParityFxRules.LayerFlame);
            Assert.Equal(1.0, c.RadiusRatio);
            Assert.Empty(PartParityBurstMetrics.FailingMeasures(PartParityFxRules.LayerFlame, same, same, c));
        }

        [Fact]
        public void TheRealVsRealControl_SpawnsAndSamplesItsOwnTrialCount()
        {
            string text = Driver();
            string spawn = Body(text, "private static void SpawnTrials(");
            Assert.Contains("int trials = PartParityBurstPlan.BurstTrialCount(run.Control);", spawn);
            Assert.Contains("for (int i = 0; i < trials; i++)", spawn);
            Assert.Contains("PartParityBurstPlan.TrialNorthOffsetM(i, trials)", spawn);
            Assert.DoesNotContain("PartParityFxRules.BurstTrials", spawn);
            string capture = Body(text, "private static void CaptureFrame(");
            Assert.Contains("PartParityBurstPlan.TrialOfFrame(frame, run.Trials.Count)", capture);
            Assert.Contains("{ \"trials\", PartParityJson.Int(run.Trials.Count) }", text);
            Assert.DoesNotContain("PartParityFxRules.BurstTrials", text);
        }

        // ----- the dust line -----

        [Fact]
        public void AFaintDustHaze_Covers_WhereTheSmokeLineWouldNot()
        {
            // The LV-T45's dust at 0.2 of its reach: a matte of about 0.1 (alpha byte 26).
            Assert.True(PartParityFxRules.SampleCovered(PartParityFxRules.LayerDust, 120, 110, 90, 26));
            Assert.False(PartParityFxRules.SampleCovered(PartParityFxRules.LayerSmoke, 120, 110, 90, 26));
            Assert.True(PartParityFxRules.SampleCovered(PartParityFxRules.LayerDust, 0, 0, 0, PartParityFxRules.DustAlphaCovered));
            Assert.False(PartParityFxRules.SampleCovered(PartParityFxRules.LayerDust, 255, 255, 255, PartParityFxRules.DustAlphaCovered - 1));
            // Nothing drawn composes to alpha 0 exactly, so the low line adds no noise.
            byte[] empty = PartParityMetrics.ComposeMatte(new byte[] { 0, 0, 0, 0 }, new byte[] { 255, 255, 255, 0 }, out _);
            Assert.False(PartParityFxRules.SampleCovered(PartParityFxRules.LayerDust, empty[0], empty[1], empty[2], empty[3]));
        }

        // ----- the retired puff stand-in -----

        [Fact]
        public void ThePuffStandIn_IsRetired_TheCustomFallbackCoversThePrefabIndices()
        {
            Assert.DoesNotContain("puff", PartParityFxRules.BuiltStates);
            Assert.DoesNotContain("SpawnPartPuffFx", Driver());
            // The custom stand-in photographs SpawnFallbackExplosionFx, the destroyed-part
            // fallback, at every explode bucket's prefab index (potential 0, 0.1, 0.5 -> 0, 0, 3).
            var customIndices = new HashSet<int>(PartParityFxRules.CustomExplosionLengthsM
                .Select(l => PartParityFxRules.FxMongerPrefabIndex(PartParityFxRules.TerminalExplosionPower(l), 7)));
            foreach (double potential in new[] { 0.0, 0.1, 0.5 })
                Assert.Contains(PartParityFxRules.FxMongerPrefabIndex(potential, 7), customIndices);
        }
    }
}
