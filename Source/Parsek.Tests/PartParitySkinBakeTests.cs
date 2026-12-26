using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The motion render's skinned pieces (design-part-ghost-parity.md H.2, triage M10): the
    /// pure linear blend skinning <see cref="PartParitySkinMath"/> the per-pose bake runs, and
    /// the colour-only animate generic clip the motion enumeration leaves out as no-pose (todo
    /// PARTPARITY-P7-SURFACESCANNER-NO-PROGRESS).
    /// </summary>
    public class PartParitySkinBakeTests
    {
        private static Matrix4x4 Translate(float x, float y, float z)
        {
            Matrix4x4 m = Matrix4x4.identity;
            m.m03 = x; m.m13 = y; m.m23 = z;
            return m;
        }

        /// <summary>A rotation of 90 degrees about +z: x -> y, y -> -x.</summary>
        private static Matrix4x4 RotZ90()
        {
            Matrix4x4 m = Matrix4x4.identity;
            m.m00 = 0f; m.m01 = -1f;
            m.m10 = 1f; m.m11 = 0f;
            return m;
        }

        private static Matrix4x4 Scale(float s)
        {
            Matrix4x4 m = Matrix4x4.identity;
            m.m00 = s; m.m11 = s; m.m22 = s;
            return m;
        }

        private static void Near(Vector3 expected, Vector3 actual)
        {
            Assert.InRange(actual.x, expected.x - 1e-5f, expected.x + 1e-5f);
            Assert.InRange(actual.y, expected.y - 1e-5f, expected.y + 1e-5f);
            Assert.InRange(actual.z, expected.z - 1e-5f, expected.z + 1e-5f);
        }

        [Fact]
        public void Skin_OneBoneFullWeight_FollowsTheBoneAwayFromTheBindPose()
        {
            // The frozen-picture defect: a bone that moved 2 m must move its vertex 2 m.
            var bind = new List<Matrix4x4> { Matrix4x4.identity };
            Matrix4x4[] skin = PartParitySkinMath.SkinMatrices(new List<Matrix4x4> { Translate(0f, 2f, 0f) }, bind, Matrix4x4.identity);
            var verts = new List<Vector3> { new Vector3(1f, 0f, 0f) };
            var weights = new List<BoneWeight> { new BoneWeight { boneIndex0 = 0, weight0 = 1f } };
            var outV = new Vector3[1];
            PartParitySkinMath.Skin(verts, null, null, weights, skin, outV, null, null);
            Near(new Vector3(1f, 2f, 0f), outV[0]);
        }

        [Fact]
        public void Skin_TwoBonesHalfWeight_BlendsPositionsAndRenormalisesTheNormal()
        {
            var skin = new[] { Matrix4x4.identity, RotZ90() };
            var verts = new List<Vector3> { new Vector3(1f, 0f, 0f) };
            var normals = new List<Vector3> { new Vector3(1f, 0f, 0f) };
            var tangents = new List<Vector4> { new Vector4(0f, 1f, 0f, -1f) };
            var weights = new List<BoneWeight> { new BoneWeight { boneIndex0 = 0, weight0 = 0.5f, boneIndex1 = 1, weight1 = 0.5f } };
            var outV = new Vector3[1];
            var outN = new Vector3[1];
            var outT = new Vector4[1];
            PartParitySkinMath.Skin(verts, normals, tangents, weights, skin, outV, outN, outT);
            Near(new Vector3(0.5f, 0.5f, 0f), outV[0]);
            float h = 0.70710678f;
            Near(new Vector3(h, h, 0f), outN[0]);
            Near(new Vector3(-h, h, 0f), (Vector3)outT[0]);
            Assert.Equal(-1f, outT[0].w);
        }

        [Fact]
        public void SkinMatrices_BoneTimesBindpose_UndoesTheBindTransform()
        {
            // Bound at x = 3 (bindpose = inverse of the bone's bind transform), the bone now at
            // x = 3 rotated: a vertex at the bone's origin stays at x = 3.
            Matrix4x4[] skin = PartParitySkinMath.SkinMatrices(
                new List<Matrix4x4> { Translate(3f, 0f, 0f) * RotZ90() },
                new List<Matrix4x4> { Translate(-3f, 0f, 0f) }, Matrix4x4.identity);
            var outV = new Vector3[2];
            PartParitySkinMath.Skin(new List<Vector3> { new Vector3(3f, 0f, 0f), new Vector3(4f, 0f, 0f) }, null, null,
                new List<BoneWeight> { new BoneWeight { weight0 = 1f }, new BoneWeight { weight0 = 1f } }, skin, outV, null, null);
            Near(new Vector3(3f, 0f, 0f), outV[0]);
            Near(new Vector3(3f, 1f, 0f), outV[1]);
        }

        [Fact]
        public void SkinMatrices_NoBones_IsTheRenderersOwnTransformAndKeepsItsScale()
        {
            Matrix4x4[] skin = PartParitySkinMath.SkinMatrices(new List<Matrix4x4>(), null, Translate(0f, 0f, 5f) * Scale(1.25f));
            Assert.Single(skin);
            var outV = new Vector3[1];
            PartParitySkinMath.Skin(new List<Vector3> { new Vector3(2f, 0f, 0f) }, null, null, null, skin, outV, null, null);
            Near(new Vector3(2.5f, 0f, 5f), outV[0]);
        }

        [Fact]
        public void Skin_NoWeightOrBadIndex_FallsBackToTheFirstMatrix_AndPartialWeightsRenormalise()
        {
            var skin = new[] { Translate(1f, 0f, 0f), Translate(0f, 1f, 0f) };
            var verts = new List<Vector3> { Vector3.zero, Vector3.zero, Vector3.zero };
            var weights = new List<BoneWeight>
            {
                new BoneWeight(),
                new BoneWeight { boneIndex0 = 7, weight0 = 1f },
                new BoneWeight { boneIndex0 = 1, weight0 = 0.25f },
            };
            var outV = new Vector3[3];
            PartParitySkinMath.Skin(verts, null, null, weights, skin, outV, null, null);
            Near(new Vector3(1f, 0f, 0f), outV[0]);
            Near(new Vector3(1f, 0f, 0f), outV[1]);
            Near(new Vector3(0f, 1f, 0f), outV[2]);
        }

        // ----- M9: a colour-only animate generic clip is no-pose -----

        private static PartParityStatePart SurfaceScanner(bool colourOnly)
        {
            PartParityStatePart part = PartParityStateRulesTests.LoadPartsFixture("motion-parts-modded-compat.txt")
                .Single(p => p.Name == "SurfaceScanner");
            foreach (PartParityStateModule m in part.Modules)
                if (m != null && m.Name == PartParityStateRules.TypeAnimateGeneric) m.ClipMovesNoTransform = colourOnly;
            return part;
        }

        private static PartParityCaseKey Base(string part)
            => new PartParityCaseKey { Part = part, Source = "ReStock", Skin = "default" };

        [Fact]
        public void Enumerate_ColourOnlyAnimateGenericClip_IsNoPose_NotACase()
        {
            PartParityMotionEnumeration r = PartParityMotionRules.Enumerate(SurfaceScanner(true), Base("SurfaceScanner"));
            Assert.DoesNotContain(r.Cases, k => k.MotionOption?.Family == PartParityMotionRules.FamilyAnimateGeneric);
            PartParityMotionExclusion x = Assert.Single(r.Exclusions, e => e.Family == PartParityMotionRules.FamilyAnimateGeneric);
            Assert.Equal(PartParityStateRules.ExcludeNoPose, x.Reason);
            Assert.Equal(7, x.ModuleIndex);
            Assert.Contains(PartParityStateRules.ExcludeNoPose, PartParityMotionRules.ExclusionReasons);
        }

        [Fact]
        public void Enumerate_PosedAnimateGenericClip_KeepsItsCase()
        {
            // The negative control: the same part with a clip that moves a transform (stock's
            // surface scanner) still times its motion.
            PartParityMotionEnumeration r = PartParityMotionRules.Enumerate(SurfaceScanner(false), Base("SurfaceScanner"));
            Assert.Single(r.Cases, k => k.MotionOption?.Family == PartParityMotionRules.FamilyAnimateGeneric);
            Assert.DoesNotContain(r.Exclusions, e => e.Reason == PartParityStateRules.ExcludeNoPose);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Enumerate_ADeployableWhoseClipMovesNothing_IsNoPose(bool movesNothing)
        {
            // HabTech2's P3 array: the first of its trackers only unlocks the joint.
            var part = new PartParityStatePart { Name = "array" };
            var module = new PartParityStateModule { Name = "ModuleDeployableSolarPanel", ClipMovesNoTransform = movesNothing,
                Config = new ConfigNode("MODULE") };
            module.TypeChain.AddRange(new[] { "ModuleDeployableSolarPanel", "ModuleDeployablePart", "PartModule" });
            module.Config.AddValue("animationName", "SARJ_unlock");
            part.Modules.Add(module);
            PartParityMotionEnumeration r = PartParityMotionRules.Enumerate(part, Base("array"));
            Assert.Equal(movesNothing ? 0 : 1, r.Cases.Count);
            Assert.Equal(movesNothing, r.Exclusions.Any(e => e.Reason == PartParityStateRules.ExcludeNoPose));
        }

        [Fact]
        public void SurfaceSideUndecided_OnlyLevelWithTheCentreOfMass()
        {
            Assert.True(PartParityMotionRules.SurfaceSideUndecided(new Vector3(0f, 0.625f, 0f)));
            Assert.False(PartParityMotionRules.SurfaceSideUndecided(new Vector3(-0.625f, 0f, 0f)));
        }

        [Fact]
        public void IsColourOnlyClip_ReadsTheModulesProbe()
        {
            Assert.False(PartParityMotionRules.IsColourOnlyClip(null));
            Assert.False(PartParityMotionRules.IsColourOnlyClip(new PartParityStateModule()));
            Assert.True(PartParityMotionRules.IsColourOnlyClip(new PartParityStateModule { ClipMovesNoTransform = true }));
        }
    }
}
