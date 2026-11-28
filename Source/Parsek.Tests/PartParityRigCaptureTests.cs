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
