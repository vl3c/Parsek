using System;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Decal parts on ghosts: what the saved part says, and where the picture lands.</summary>
    public class GhostDecalPlanTests
    {
        private static ConfigNode Module(string name, params string[] keysAndValues)
        {
            var m = new ConfigNode("MODULE");
            m.AddValue("name", name);
            for (int i = 0; i < keysAndValues.Length; i += 2) m.AddValue(keysAndValues[i], keysAndValues[i + 1]);
            return m;
        }

        private static ConfigNode Part(params ConfigNode[] modules)
        {
            var part = new ConfigNode("PART");
            foreach (ConfigNode m in modules) part.AddNode(m);
            return part;
        }

        [Fact]
        public void ADecalPart_IsKnownByItsModule()
        {
            ConfigNode text = Module("ModuleConformalText");
            Assert.Same(text, GhostDecalPlan.FindDecalModule(Part(Module("ModuleB9PartSwitch"), text)));
            Assert.Null(GhostDecalPlan.FindDecalModule(Part(Module("FlagDecal"))));
            Assert.Null(GhostDecalPlan.FindDecalModule(null));
        }

        // catches: the mod's default flag on a ghost at the Space Center, where the mod does not look at the part.
        [Fact]
        public void AFlagDecal_ShowsTheShipsFlag_UnlessThePlayerPickedOne()
        {
            ConfigNode part = Part();
            part.AddValue("flag", "Squad/Flags/ship");
            string Flag(string module, ConfigNode saved, bool installed = true)
                => GhostDecalPlan.ShipFlagFor(module, saved, part, "Squad/Flags/game", _ => installed);
            Assert.Equal("Squad/Flags/ship", Flag("ModuleConformalFlag", Module("ModuleConformalFlag", "useCustomFlag", "False")));
            Assert.Equal("Squad/Flags/ship", Flag("ModuleConformalFlag", null));
            Assert.Equal("Squad/Flags/game", Flag("ModuleConformalFlag", null, installed: false));
            Assert.Null(Flag("ModuleConformalFlag", Module("ModuleConformalFlag", "useCustomFlag", "True")));
            Assert.Null(Flag("ModuleConformalText", null));
        }

        [Fact]
        public void TheCopyKey_ChangesWithWhatThePlayerChose_AndNotWithTheBookkeeping()
        {
            string Key(string text = "ARES", string size = "1", string id = "7", ConfigNode data = null, string flag = null)
                => GhostDecalPlan.CopyKey("decal", Module("ModuleConformalText", "text", text, "scale", size, "persistentId", id), data, flag);
            var subtype = new ConfigNode("DATA");
            subtype.AddValue("tileIndex", "3");
            Assert.Equal(Key(), Key(id: "8"));
            Assert.NotEqual(Key(), Key(text: "ARES II"));
            Assert.NotEqual(Key(), Key(size: "2"));
            Assert.NotEqual(Key(), Key(data: subtype));
            Assert.NotEqual(Key(flag: "a"), Key(flag: "b"));
        }

        [Theory]
        [InlineData("0", 0)]
        [InlineData("2", 2)]
        [InlineData("1", -1)] // itself: a root part names itself or nothing
        [InlineData("3", -1)]
        [InlineData("-1", -1)]
        [InlineData(null, -1)]
        public void TheParent_IsAnotherPartOfTheShip(string saved, int expected)
        {
            ConfigNode part = Part();
            if (saved != null) part.AddValue("parent", saved);
            Assert.Equal(expected, GhostDecalPlan.ParentIndex(part, 1, 3));
        }

        [Fact]
        public void LaterDecals_LieOnTop_WithinTheModsQueues()
        {
            Assert.Equal(2100, GhostDecalPlan.QueueFor(0));
            Assert.Equal(2101, GhostDecalPlan.QueueFor(1));
            Assert.Equal(2400, GhostDecalPlan.QueueFor(300));
            Assert.Equal(2100, GhostDecalPlan.QueueFor(301));
        }

        // A projector 2 m wide, 4 m high and 0.5 m deep, 3 m along x: a pure scale and shift both ways.
        private static readonly Vector3 Size = new Vector3(2f, 4f, 0.5f);
        private static readonly Vector3 At = new Vector3(3f, 0f, 0f);

        private static Matrix4x4 ScaleAndShift(Vector3 scale, Vector3 shift)
        {
            Matrix4x4 m = Matrix4x4.identity;
            for (int i = 0; i < 3; i++) { m[i, i] = scale[i]; m[i, 3] = shift[i]; }
            return m;
        }

        private static readonly Matrix4x4 ProjectorToMesh = ScaleAndShift(Size, At);
        private static readonly Matrix4x4 MeshToProjector = ScaleAndShift(
            new Vector3(1f / Size.x, 1f / Size.y, 1f / Size.z), new Vector3(-At.x / Size.x, 0f, 0f));

        [Fact]
        public void ThePicture_RunsFromZeroToOneAcrossTheProjector()
        {
            Matrix4x4 m = GhostDecalPlan.ProjectionMatrix(MeshToProjector);
            Vector3 middle = m.MultiplyPoint3x4(At);
            Assert.Equal((double)0.5f, middle.x, 5);
            Assert.Equal((double)0.5f, middle.y, 5);
            Assert.Equal((double)0f, middle.z, 5);
            Vector3 corner = m.MultiplyPoint3x4(At + new Vector3(1f, 2f, 0.5f));
            Assert.Equal((double)1f, corner.x, 5);
            Assert.Equal((double)1f, corner.y, 5);
            Assert.Equal((double)1f, corner.z, 5);
        }

        [Theory]
        [InlineData(3f, true)]
        [InlineData(4.9f, true)]   // the mesh, 2 m wide, still reaches the projector's edge at 4 m
        [InlineData(5.1f, false)]
        [InlineData(-3f, false)]
        [InlineData(float.NaN, false)]
        public void OnlyAMeshInReach_IsCovered(float meshX, bool expected)
        {
            var projector = new Bounds(new Vector3(0f, 0f, 0.5f), Vector3.one);
            var mesh = new Bounds(new Vector3(meshX, 0f, 0f), new Vector3(2f, 2f, 2f));
            Assert.Equal(expected, GhostDecalPlan.MayTouch(projector, mesh, MeshToProjector, ProjectorToMesh));
        }

        // catches: the reentry glow or fire taking a decal for hull and swapping its material.
        [Fact]
        public void ADecalObject_IsNoHull()
        {
            Assert.True(GhostNotHull.IsExtraObjectName(GhostNotHull.DecalObjectName));
            Assert.True(GhostNotHull.IsExtraObjectName("Waterfall_FX_beam_0"));
            Assert.False(GhostNotHull.IsExtraObjectName("ghost_part_100000"));
            Assert.False(GhostNotHull.IsExtraObjectName(null));
        }

        // catches: a mesh sweep of a ghost that goes back to asking for Waterfall effects alone.
        [Theory]
        [InlineData("GhostVisualBuilder.HeatAndReentryFx.cs", 3)]
        [InlineData("GhostAeroFxRenderer.Firefly.cs", 1)]
        [InlineData("GhostPlaybackLogic.cs", 1)]
        public void EverySweepOverAGhostsMeshes_LeavesDecalsOut(string file, int expected)
        {
            string code = SourceScanText.ReadCode(System.IO.Path.Combine(
                FixtureCorpus.RepoRoot(), "Source", "Parsek", "Ghost", file));
            int found = code.Split(new[] { "GhostNotHull.IsUnderExtra(", "GhostNotHull.IsExtraObjectName(" },
                StringSplitOptions.None).Length - 1;
            Assert.Equal(expected, found);
            Assert.DoesNotContain("IsUnderWaterfallFx", code);
        }
    }
}
