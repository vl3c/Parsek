using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REALCHUTE-VAB-LOOKS: a RealChute part's ghost draws the case texture, each canopy's
    /// texture and the library canopy model the craft picked, resolved the way RealChute's
    /// flight start does (v1.4.10.1 ProceduralChute / ChuteTemplate / TextureConfig) from the
    /// TEXTURE_LIBRARY config and the snapshot's persisted ids. Pure halves only; the Unity
    /// half is the in-game RealChuteGhostVisual category.
    /// </summary>
    public class RealChuteLibraryLooksTests
    {
        private static void Near(float expected, float actual)
            => Assert.True(Math.Abs(expected - actual) < 1e-3f, $"expected {expected} got {actual}");

        /// <summary>RealChute's own TEXTURE_LIBRARY (Materials/TextureLibrary.cfg), as shipped.</summary>
        private static ConfigNode RealChuteLibraryNode()
        {
            var lib = new ConfigNode("TEXTURE_LIBRARY");
            lib.AddValue("name", "RealChute");
            AddCase(lib, "Main", "Cone, Stack, Radial", "RealChute/Parts/RC_common_main");
            AddCase(lib, "Drogue", "Cone, Stack, Radial", "RealChute/Parts/RC_common_drogue");
            AddCase(lib, "Drag", "Cone, Stack, Radial", "RealChute/Parts/RC_common_drag");
            AddCase(lib, "Combo", "Cone, Stack", "RealChute/Parts/RC_common_dual");
            AddCanopy(lib, "Main chute", "RealChute/Parts/RC_canopy_main");
            AddCanopy(lib, "Drogue chute", "RealChute/Parts/RC_canopy_drogue");
            ConfigNode single = AddModel(lib, "Single chute", "9.893", "1");
            AddParameters(single, "RealChute/Parts/model_RC_canopy", "RC_canopy", "RC_chute_semi_deploy", "RC_chute_full_deploy");
            AddParameters(single, "RealChute/Parts/model_RC_canopy2", "RC_canopy2", "RC_chute2_semi_deploy", "RC_chute2_full_deploy");
            ConfigNode triple = AddModel(lib, "Triple chute", "9.893", "3");
            AddParameters(triple, "RealChute/Parts/model_RC_triple_canopy", "RC_triple_canopy",
                "RC_triple_chute_semi_deploy", "RC_triple_chute_full_deploy");
            AddParameters(triple, "RealChute/Parts/model_RC_triple_canopy2", "RC_triple_canopy2",
                "RC_triple_chute2_semi_deploy", "RC_triple_chute2_full_deploy");
            return lib;
        }

        private static void AddCase(ConfigNode lib, string name, string types, string url)
        {
            ConfigNode n = lib.AddNode("CASE_TEXTURE");
            n.AddValue("name", name);
            n.AddValue("types", types);
            n.AddValue("textureURL", url);
        }

        private static void AddCanopy(ConfigNode lib, string name, string url)
        {
            ConfigNode n = lib.AddNode("CANOPY_TEXTURE");
            n.AddValue("name", name);
            n.AddValue("textureURL", url);
        }

        private static ConfigNode AddModel(ConfigNode lib, string name, string diameter, string count)
        {
            ConfigNode n = lib.AddNode("CANOPY_MODEL");
            n.AddValue("name", name);
            if (diameter != null) n.AddValue("diameter", diameter);
            if (count != null) n.AddValue("count", count);
            return n;
        }

        private static void AddParameters(ConfigNode model, string url, string transform, string pre, string dep)
        {
            ConfigNode p = model.AddNode("PARAMETERS");
            p.AddValue("modelURL", url);
            p.AddValue("transformName", transform);
            p.AddValue("preDepAnim", pre);
            p.AddValue("depAnim", dep);
        }

        /// <summary>RC_cone_double's config (two canopies, ProceduralChute type Cone) and a
        /// snapshot whose ProceduralChute carries the given case and CHUTE ids.</summary>
        private static RealChuteGhostSpec ConeDoubleSpec(int caseId, params int[] chuteAndModelIds)
        {
            var cfg = new ConfigNode("PART");
            ConfigNode rc = cfg.AddNode("MODULE");
            rc.AddValue("name", "RealChuteModule");
            ConfigNode c0 = rc.AddNode("PARACHUTE");
            c0.AddValue("parachuteName", "RC_triple_canopy");
            c0.AddValue("deployedDiameter", "50");
            ConfigNode c1 = rc.AddNode("PARACHUTE");
            c1.AddValue("parachuteName", "RC_canopy2");
            c1.AddValue("deployedDiameter", "6");
            ConfigNode pc = cfg.AddNode("MODULE");
            pc.AddValue("name", "ProceduralChute");
            pc.AddValue("textureLibrary", "RealChute");
            pc.AddValue("type", "Cone");
            pc.AddValue("currentCase", "Combo");

            var snap = new ConfigNode("PART");
            ConfigNode srcm = snap.AddNode("MODULE");
            srcm.AddValue("name", "RealChuteModule");
            srcm.AddNode("PARACHUTE").AddValue("deployedDiameter", "30");
            srcm.AddNode("PARACHUTE");
            ConfigNode spc = snap.AddNode("MODULE");
            spc.AddValue("name", "ProceduralChute");
            spc.AddValue("caseId", caseId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            for (int i = 0; i + 1 < chuteAndModelIds.Length; i += 2)
            {
                ConfigNode chute = spc.AddNode("CHUTE");
                chute.AddValue("chuteID", chuteAndModelIds[i].ToString(System.Globalization.CultureInfo.InvariantCulture));
                chute.AddValue("modelID", chuteAndModelIds[i + 1].ToString(System.Globalization.CultureInfo.InvariantCulture));
                chute.AddValue("typeID", "0");
            }
            return RealChuteGhostSpecReader.Read(cfg, snap);
        }

        [Fact]
        public void ParseLibrary_ReadsEveryListInOrder_WithRealChuteDefaults()
        {
            ConfigNode node = RealChuteLibraryNode();
            ConfigNode bare = AddModel(node, "Bare", null, null);
            AddParameters(bare, "u", "t", "a", "b");
            AddCase(node, "Main", "Radial", "dup"); // a repeated name keeps the first entry

            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(node);

            Assert.Equal("RealChute", lib.name);
            Assert.Equal(new[] { "Main", "Drogue", "Drag", "Combo" }, lib.cases.ConvertAll(c => c.name).ToArray());
            Assert.Equal(new[] { "Cone", "Stack", "Radial" }, lib.cases[0].types);
            Assert.Equal("RealChute/Parts/RC_common_main", lib.cases[0].textureURL);
            Assert.Equal(2, lib.canopies.Count);
            Assert.Equal(3, lib.models.Count);
            Near(9.893f, lib.models[1].diameter);
            Assert.Equal(3, lib.models[1].count);
            Assert.Equal("RC_triple_canopy2", lib.models[1].parameters[1].transformName);
            Assert.Equal("RC_triple_chute2_semi_deploy", lib.models[1].parameters[1].preDepAnim);
            Near(10f, lib.models[2].diameter);
            Assert.Equal(1, lib.models[2].count);
        }

        [Fact]
        public void FindLibrary_ByName_NullWhenAbsent()
        {
            var stock = new ConfigNode("TEXTURE_LIBRARY");
            stock.AddValue("name", "StockReplacement");
            var nodes = new List<ConfigNode> { stock, RealChuteLibraryNode() };
            Assert.Equal("RealChute", RealChuteLibraryLooks.FindLibrary(nodes, "RealChute").name);
            Assert.Equal("StockReplacement", RealChuteLibraryLooks.FindLibrary(nodes, "StockReplacement").name);
            Assert.Null(RealChuteLibraryLooks.FindLibrary(nodes, "Other"));
            Assert.Null(RealChuteLibraryLooks.FindLibrary(nodes, ""));
            Assert.Null(RealChuteLibraryLooks.FindLibrary(null, "RealChute"));
        }

        [Theory]
        [InlineData("Cone", 3, "Combo")]
        [InlineData("Cone", 1, "Drogue")]
        [InlineData("Radial", 2, "Drag")]
        [InlineData("Radial", 3, null)]  // Combo is not a Radial case: index 3 is past the three
        [InlineData("Cone", -1, null)]   // never picked in the VAB: the prefab's own texture
        [InlineData("Pod", 0, null)]     // a type no case lists
        public void ResolveCase_IndexesTheCasesOfThePartsType(string type, int caseId, string expected)
        {
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(RealChuteLibraryNode());
            RealChuteCaseTexture c = RealChuteLibraryLooks.ResolveCase(lib, type, caseId, out string outcome);
            Assert.Equal(expected, c?.name);
            Assert.False(string.IsNullOrEmpty(outcome));
        }

        [Fact]
        public void ResolveCase_NoTextureUrl_LeavesTheCase()
        {
            ConfigNode node = RealChuteLibraryNode();
            ConfigNode empty = node.AddNode("CASE_TEXTURE");
            empty.AddValue("name", "Blank");
            empty.AddValue("types", "Cone");
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(node);
            Assert.Null(RealChuteLibraryLooks.ResolveCase(lib, "Cone", 4, out string outcome));
            Assert.Contains("no textureURL", outcome);
        }

        [Fact]
        public void ResolveCanopyTexture_IndexesEveryCanopyTexture()
        {
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(RealChuteLibraryNode());
            Assert.Equal("Drogue chute", RealChuteLibraryLooks.ResolveCanopyTexture(lib, 1, out _).name);
            Assert.Null(RealChuteLibraryLooks.ResolveCanopyTexture(lib, 2, out _));
            Assert.Null(RealChuteLibraryLooks.ResolveCanopyTexture(lib, -1, out _));
        }

        [Fact]
        public void LibraryModelScale_IsDeployedDiameterOverSqrtCountOverModelDiameter()
        {
            var single = new RealChuteCanopyModel { diameter = 9.893f, count = 1 };
            var triple = new RealChuteCanopyModel { diameter = 9.893f, count = 3 };
            Near(30f / 9.893f, RealChuteLibraryLooks.LibraryModelScale(30f, single));
            Near(50f / (float)Math.Sqrt(3.0) / 9.893f, RealChuteLibraryLooks.LibraryModelScale(50f, triple));
            Assert.True(float.IsNaN(RealChuteLibraryLooks.LibraryModelScale(30f, new RealChuteCanopyModel { count = 0 })));
            Assert.True(float.IsNaN(RealChuteLibraryLooks.LibraryModelScale(30f, null)));
        }

        // -90 degrees about X, as RealChute's .mu files turn each canopy inside its model root
        // (model_RC_triple_canopy.mu: RC_triple_canopy rot = (-0.7071, 0, 0, 0.7071)).
        private static readonly Quaternion CanopyTurn = new Quaternion(-0.70710678f, 0f, 0f, 0.70710678f);
        private static readonly Quaternion NoTurn = new Quaternion(0f, 0f, 0f, 1f);

        private static void AssertRootAxes(float expected, Vector3 px, Vector3 py, Vector3 pz, Quaternion turn, Vector3 local)
        {
            RealChuteLibraryLooks.LibraryRootAxesInPart(px, py, pz, turn, local, out Vector3 ax, out Vector3 ay, out Vector3 az);
            Near(expected, ax.magnitude);
            Near(expected, ay.magnitude);
            Near(expected, az.magnitude);
            Assert.True(Math.Abs(Vector3.Dot(ax, ay)) < 1e-3f * expected * expected, "x and y axes are square");
            Assert.True(Math.Abs(Vector3.Dot(ay, az)) < 1e-3f * expected * expected, "y and z axes are square");
            Assert.True(Math.Abs(Vector3.Dot(az, ax)) < 1e-3f * expected * expected, "z and x axes are square");
        }

        [Fact]
        public void TryLibraryRootLocalScale_TurnedCanopyUnderAnUnevenParent_GetsEvenAxes()
        {
            // RC_cone_double's main canopy: MODEL scale 3.03, 2.8, 3.03, canopy turned -90 about X.
            float s = 30f / 9.893f;
            Vector3 px = new Vector3(3.03f, 0f, 0f), py = new Vector3(0f, 2.8f, 0f), pz = new Vector3(0f, 0f, 3.03f);
            Assert.True(RealChuteLibraryLooks.TryLibraryRootLocalScale(s, px, py, pz, NoTurn, CanopyTurn, out Vector3 local));
            // The root's Y lies along the parent's Z and its Z along the parent's Y.
            Near(s / 3.03f, local.x);
            Near(s / 3.03f, local.y);
            Near(s / 2.8f, local.z);
            AssertRootAxes(s, px, py, pz, CanopyTurn, local);
        }

        [Fact]
        public void PerAxisDivision_UnderATurnedCanopy_StretchesTheRoot()
        {
            // The defect PP-16 measured (rootScale 3.0, 3.3, 2.8 for s = 3.03): dividing by the
            // parent's own axis scales trades its Y and Z under the canopy's turn.
            float s = 30f / 9.893f;
            Vector3 px = new Vector3(3.03f, 0f, 0f), py = new Vector3(0f, 2.8f, 0f), pz = new Vector3(0f, 0f, 3.03f);
            Vector3 perAxis = new Vector3(s / 3.03f, s / 2.8f, s / 3.03f);
            RealChuteLibraryLooks.LibraryRootAxesInPart(px, py, pz, CanopyTurn, perAxis, out Vector3 ax, out Vector3 ay, out Vector3 az);
            Near(s, ax.magnitude);
            Near(s * 3.03f / 2.8f, ay.magnitude);
            Near(s * 2.8f / 3.03f, az.magnitude);
        }

        [Fact]
        public void TryLibraryRootLocalScale_UnturnedCanopy_DividesByTheParentAxes()
        {
            float s = 2f;
            Vector3 px = new Vector3(0.61f, 0f, 0f), py = new Vector3(0f, 0.7f, 0f), pz = new Vector3(0f, 0f, 0.61f);
            Assert.True(RealChuteLibraryLooks.TryLibraryRootLocalScale(s, px, py, pz, NoTurn, NoTurn, out Vector3 local));
            Near(s / 0.61f, local.x);
            Near(s / 0.7f, local.y);
            Near(s / 0.61f, local.z);
            AssertRootAxes(s, px, py, pz, NoTurn, local);
        }

        [Fact]
        public void TryLibraryRootLocalScale_DrogueUnderItsUnevenParent_GetsEvenAxes()
        {
            // RC_cone_double's drogue: MODEL scale 0.61, 0.7, 0.61.
            float s = 4f / 9.893f;
            Vector3 px = new Vector3(0.61f, 0f, 0f), py = new Vector3(0f, 0.7f, 0f), pz = new Vector3(0f, 0f, 0.61f);
            Assert.True(RealChuteLibraryLooks.TryLibraryRootLocalScale(s, px, py, pz, NoTurn, CanopyTurn, out Vector3 local));
            Near(s / 0.61f, local.x);
            Near(s / 0.61f, local.y);
            Near(s / 0.7f, local.z);
            AssertRootAxes(s, px, py, pz, CanopyTurn, local);
        }

        [Fact]
        public void TryLibraryRootLocalScale_TurnedParent_StillGetsEvenAxes()
        {
            // A parent turned 90 degrees about the part's Y: its scaled axes, in the part's frame,
            // are its rotation applied to (3.03, 0, 0), (0, 2.8, 0), (0, 0, 3.03).
            float s = 1.5f;
            Quaternion parentTurn = new Quaternion(0f, 0.70710678f, 0f, 0.70710678f);
            Vector3 px = new Vector3(0f, 0f, -3.03f), py = new Vector3(0f, 2.8f, 0f), pz = new Vector3(3.03f, 0f, 0f);
            Assert.True(RealChuteLibraryLooks.TryLibraryRootLocalScale(s, px, py, pz, parentTurn, CanopyTurn, out Vector3 local));
            AssertRootAxes(s, px, py, pz, CanopyTurn, local);
        }

        [Fact]
        public void TryLibraryRootLocalScale_EvenParent_AnyTurn_IsTheScaleOverTheParent()
        {
            float s = 3f;
            float n = (float)Math.Sqrt(0.2 * 0.2 + 0.5 * 0.5 + 0.3 * 0.3 + 0.78 * 0.78);
            Quaternion odd = new Quaternion(0.2f / n, 0.5f / n, -0.3f / n, 0.78f / n);
            Vector3 px = new Vector3(2f, 0f, 0f), py = new Vector3(0f, 2f, 0f), pz = new Vector3(0f, 0f, 2f);
            Assert.True(RealChuteLibraryLooks.TryLibraryRootLocalScale(s, px, py, pz, NoTurn, odd, out Vector3 local));
            Near(1.5f, local.x);
            Near(1.5f, local.y);
            Near(1.5f, local.z);
            AssertRootAxes(s, px, py, pz, odd, local);
        }

        [Fact]
        public void TryLibraryRootLocalScale_RefusesWhatHasNoAnswer()
        {
            Vector3 px = new Vector3(1f, 0f, 0f), py = new Vector3(0f, 1f, 0f), pz = new Vector3(0f, 0f, 1f);
            Assert.False(RealChuteLibraryLooks.TryLibraryRootLocalScale(3f, px, Vector3.zero, pz, NoTurn, CanopyTurn, out _));
            Assert.False(RealChuteLibraryLooks.TryLibraryRootLocalScale(float.NaN, px, py, pz, NoTurn, NoTurn, out _));
            Assert.False(RealChuteLibraryLooks.TryLibraryRootLocalScale(0f, px, py, pz, NoTurn, NoTurn, out _));
            Assert.False(RealChuteLibraryLooks.TryLibraryRootLocalScale(float.PositiveInfinity, px, py, pz, NoTurn, NoTurn, out _));
            Assert.False(RealChuteLibraryLooks.TryLibraryRootLocalScale(3f, px, py, pz, NoTurn,
                new Quaternion(0f, 0f, 0f, 0f), out _));
            Assert.False(RealChuteLibraryLooks.TryLibraryRootLocalScale(3f, new Vector3(float.NaN, 0f, 0f), py, pz,
                NoTurn, NoTurn, out _));
        }

        [Fact]
        public void Read_TakesTypeFromConfig_IdsFromTheSnapshot()
        {
            RealChuteGhostSpec spec = ConeDoubleSpec(1, 1, 0, 0, 1);
            Assert.Equal("Cone", spec.chuteType);
            Assert.Equal(1, spec.caseId);
            Assert.Equal(2, spec.chuteSelections.Count);
            Assert.Equal(1, spec.chuteSelections[0].chuteId);
            Assert.Equal(0, spec.chuteSelections[0].modelId);
            Assert.Equal(1, spec.chuteSelections[1].modelId);
            Near(30f, spec.canopies[0].deployedDiameter);
        }

        [Fact]
        public void Read_NoProceduralChuteInSnapshot_KeepsTheUnsetIds()
        {
            var cfg = new ConfigNode("PART");
            cfg.AddNode("MODULE").AddValue("name", "RealChuteModule");
            RealChuteGhostSpec spec = RealChuteGhostSpecReader.Read(cfg, null);
            Assert.Equal("Cone", spec.chuteType);
            Assert.Equal(-1, spec.caseId);
            Assert.Empty(spec.chuteSelections);
        }

        [Fact]
        public void Plan_NonDefaultIds_PicksCaseTexturesModelAndScale()
        {
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(RealChuteLibraryNode());
            // Case Drogue; canopy 0: Drogue texture on the Single chute model; canopy 1: Main
            // texture on the Triple chute model.
            RealChuteLookPlan plan = RealChuteLibraryLooks.Plan(ConeDoubleSpec(1, 1, 0, 0, 1), lib);

            Assert.Equal(-1, plan.abortedAtCanopy);
            Assert.Equal("Drogue", plan.caseTexture.name);
            Assert.Equal(2, plan.canopies.Count);
            RealChuteCanopyLook c0 = RealChuteLibraryLooks.LookFor(plan, 0);
            Assert.Equal("Drogue chute", c0.texture.name);
            Assert.Equal("Single chute", c0.model.name);
            Assert.Equal("RC_canopy", c0.parameters.transformName);
            Assert.Equal("RealChute/Parts/model_RC_canopy", c0.parameters.modelURL);
            Near(30f / 9.893f, c0.modelScale);
            RealChuteCanopyLook c1 = RealChuteLibraryLooks.LookFor(plan, 1);
            Assert.Equal("Main chute", c1.texture.name);
            // Canopy 1 takes the model's second PARAMETERS.
            Assert.Equal("RC_triple_canopy2", c1.parameters.transformName);
            Near(6f / (float)Math.Sqrt(3.0) / 9.893f, c1.modelScale);
        }

        [Fact]
        public void Plan_UnsetIds_KeepThePrefabLooks()
        {
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(RealChuteLibraryNode());
            RealChuteLookPlan plan = RealChuteLibraryLooks.Plan(ConeDoubleSpec(-1, -1, -1), lib);
            Assert.Null(plan.caseTexture);
            RealChuteCanopyLook c0 = RealChuteLibraryLooks.LookFor(plan, 0);
            Assert.Null(c0.texture);
            Assert.Null(c0.parameters);
            Assert.True(float.IsNaN(c0.modelScale));
            // No CHUTE node for canopy 1: RealChute builds a template with both ids -1.
            Assert.Null(RealChuteLibraryLooks.LookFor(plan, 1));
        }

        [Fact]
        public void Plan_TextureWithoutModel_StillTexturesThePrefabCanopy()
        {
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(RealChuteLibraryNode());
            RealChuteLookPlan plan = RealChuteLibraryLooks.Plan(ConeDoubleSpec(0, 1, -1), lib);
            RealChuteCanopyLook c0 = RealChuteLibraryLooks.LookFor(plan, 0);
            Assert.Null(c0.parameters);
            Assert.Equal("Drogue chute", c0.texture.name);
            Assert.Equal("Main", plan.caseTexture.name);
        }

        [Fact]
        public void Plan_ModelWithNoUrl_SkipsTheTextureToo()
        {
            ConfigNode node = RealChuteLibraryNode();
            ConfigNode blank = AddModel(node, "Blank", "10", "1");
            AddParameters(blank, "", "x", "a", "b");
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(node);
            RealChuteLookPlan plan = RealChuteLibraryLooks.Plan(ConeDoubleSpec(0, 1, 2), lib);
            RealChuteCanopyLook c0 = RealChuteLibraryLooks.LookFor(plan, 0);
            Assert.Null(c0.parameters);
            Assert.Null(c0.texture);
            Assert.Contains("no modelURL", c0.modelOutcome);
            Assert.NotNull(plan.caseTexture);
        }

        [Fact]
        public void Plan_ModelWithTooFewParameters_StopsLikeRealChutesThrow()
        {
            ConfigNode node = RealChuteLibraryNode();
            ConfigNode one = AddModel(node, "OneOnly", "10", "1");
            AddParameters(one, "u", "t", "a", "b");
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(node);
            // Canopy 1 picks a model with one PARAMETERS: RealChute throws at canopy 1.
            RealChuteLookPlan plan = RealChuteLibraryLooks.Plan(ConeDoubleSpec(1, 0, 0, 1, 2), lib);
            Assert.Equal(1, plan.abortedAtCanopy);
            Assert.NotNull(RealChuteLibraryLooks.LookFor(plan, 0).parameters);
            Assert.Null(RealChuteLibraryLooks.LookFor(plan, 1).parameters);
            Assert.Null(RealChuteLibraryLooks.LookFor(plan, 1).texture);
            Assert.Null(plan.caseTexture);
            Assert.Contains("stops at canopy 1", plan.caseOutcome);
        }

        [Fact]
        public void Plan_MoreChuteNodesThanCanopies_StopsAtTheExtraOne()
        {
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(RealChuteLibraryNode());
            RealChuteLookPlan plan = RealChuteLibraryLooks.Plan(ConeDoubleSpec(1, 0, 0, 0, 0, 0, 0), lib);
            Assert.Equal(2, plan.abortedAtCanopy);
            Assert.Equal(2, plan.canopies.Count);
            Assert.Null(plan.caseTexture);
        }

        [Fact]
        public void Plan_NoLibrary_IsNull()
        {
            Assert.Null(RealChuteLibraryLooks.Plan(ConeDoubleSpec(1, 0, 0), null));
        }

        // ---- the editor's first state (the parity rig authors a RealChute part with it) ----

        /// <summary>A RealChute part config as shipped: RealChuteModule canopies named
        /// <paramref name="parachuteNames"/>, ProceduralChute with the given values and
        /// <paramref name="sizes"/> SIZE nodes.</summary>
        private static ConfigNode PartConfig(string[] parachuteNames, int sizes, params string[] proceduralKeyValues)
        {
            var cfg = new ConfigNode("PART");
            ConfigNode rc = cfg.AddNode("MODULE");
            rc.AddValue("name", "RealChuteModule");
            for (int i = 0; i < parachuteNames.Length; i++)
            {
                ConfigNode c = rc.AddNode("PARACHUTE");
                if (parachuteNames[i] != null) c.AddValue("parachuteName", parachuteNames[i]);
                c.AddValue("deployedDiameter", "20");
            }
            ConfigNode pc = cfg.AddNode("MODULE");
            pc.AddValue("name", "ProceduralChute");
            for (int i = 0; i + 1 < proceduralKeyValues.Length; i += 2)
                pc.AddValue(proceduralKeyValues[i], proceduralKeyValues[i + 1]);
            for (int i = 0; i < sizes; i++)
                pc.AddNode("SIZE").AddValue("size", i == 0 ? "1, 1, 1" : "2, 2, 2");
            return cfg;
        }

        private static ConfigNode Module(ConfigNode part, string name)
        {
            foreach (ConfigNode m in part.GetNodes("MODULE"))
                if (m.GetValue("name") == name) return m;
            return null;
        }

        [Fact]
        public void EditorDefaults_ConeDouble_TakesTheConfigNamesAndTheTransformModels()
        {
            // RC_cone_double: currentCase Combo is the 4th case of the whole library (index 3, the
            // index RealChute's GetCaseIndex gives); no currentCanopyModels, so each model is the
            // one whose PARAMETERS name the canopy's transform; "Main" / "Drogue" never match the
            // enum names MAIN / DROGUE (an ordinal match), so both types stay 0.
            ConfigNode cfg = PartConfig(new[] { "RC_triple_canopy", "RC_canopy2" }, 5,
                "textureLibrary", "RealChute", "type", "Cone", "currentCase", "Combo",
                "currentCanopies", "Main chute, Drogue chute", "currentTypes", "Main, Drogue");
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(RealChuteLibraryNode());

            RealChuteEditorState state = RealChuteEditorDefaults.Resolve(
                Module(cfg, "ProceduralChute"), Module(cfg, "RealChuteModule"), lib);

            Assert.Equal(3, state.caseId);
            Assert.Equal(0, state.sizeIndex);
            Assert.Equal(2, state.chutes.Count);
            Assert.Equal(0, state.chutes[0].chuteId);   // Main chute
            Assert.Equal(1, state.chutes[0].modelId);   // Triple chute (RC_triple_canopy)
            Assert.Equal(1, state.chutes[1].chuteId);   // Drogue chute
            Assert.Equal(0, state.chutes[1].modelId);   // Single chute (RC_canopy2)
            Assert.Equal(0, state.chutes[0].typeId);
            Assert.Equal(0, state.chutes[1].typeId);
        }

        [Fact]
        public void EditorDefaults_NamedModelWinsAndUnknownNamesFallToZero()
        {
            ConfigNode cfg = PartConfig(new[] { "RC_triple_canopy", null }, 2,
                "textureLibrary", "RealChute", "type", "Radial", "currentCase", "Nope", "caseId", "-1",
                "currentCanopies", "Nope", "currentCanopyModels", "Single chute", "currentTypes", "DRAG, DROGUE",
                "size", "1");
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(RealChuteLibraryNode());

            RealChuteEditorState state = RealChuteEditorDefaults.Resolve(
                Module(cfg, "ProceduralChute"), Module(cfg, "RealChuteModule"), lib);

            Assert.Equal(-1, state.caseId);            // an unknown currentCase leaves -1
            Assert.Equal(1, state.sizeIndex);          // the config's own size
            Assert.Equal(0, state.chutes[0].chuteId);  // an unknown canopy name: 0
            Assert.Equal(0, state.chutes[0].modelId);  // the named model, not the transform's
            Assert.Equal(2, state.chutes[0].typeId);   // DRAG
            Assert.Equal(0, state.chutes[1].chuteId);  // past currentCanopies: 0
            Assert.Equal(0, state.chutes[1].modelId);  // default transform 'parachute' matches nothing: 0
            Assert.Equal(1, state.chutes[1].typeId);   // DROGUE
        }

        [Fact]
        public void EditorDefaults_ConfigCaseIdIsKept_AndNoLibraryLeavesEveryIdUnset()
        {
            ConfigNode cfg = PartConfig(new[] { "RC_canopy" }, 3,
                "textureLibrary", "RealChute", "type", "Radial", "currentCase", "Main", "caseId", "2",
                "currentCanopies", "Drogue chute");
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(RealChuteLibraryNode());
            RealChuteEditorState kept = RealChuteEditorDefaults.Resolve(
                Module(cfg, "ProceduralChute"), Module(cfg, "RealChuteModule"), lib);
            Assert.Equal(2, kept.caseId);

            RealChuteEditorState none = RealChuteEditorDefaults.Resolve(
                Module(cfg, "ProceduralChute"), Module(cfg, "RealChuteModule"), null);
            Assert.Equal(2, none.caseId);
            Assert.Single(none.chutes);
            Assert.Equal(-1, none.chutes[0].chuteId);
            Assert.Equal(-1, none.chutes[0].modelId);
            Assert.Equal(0, none.chutes[0].typeId);
        }

        [Fact]
        public void RigAuthorsEditorState_ForACaseWithSizesOrALibrary()
        {
            ConfigNode own = PartConfig(new[] { "RC_canopy" }, 3, "textureLibrary", "RealChute");
            ConfigNode patchedStock = PartConfig(new[] { "canopy" }, 0, "textureLibrary", "StockReplacement",
                "currentCanopies", "Drogue chute", "currentCanopyModels", "Single chute");
            Assert.True(RealChuteEditorDefaults.RigAuthorsEditorState(Module(own, "ProceduralChute")));
            Assert.True(RealChuteEditorDefaults.RigAuthorsEditorState(Module(patchedStock, "ProceduralChute")));
            ConfigNode bare = PartConfig(new[] { "canopy" }, 0);
            Assert.False(RealChuteEditorDefaults.RigAuthorsEditorState(Module(bare, "ProceduralChute")));
            Assert.False(RealChuteEditorDefaults.RigAuthorsEditorState(null));
        }

        [Fact]
        public void AuthorModuleNode_WritesTheVabState_AndTheGhostReadsTheSameLooks()
        {
            ConfigNode cfg = PartConfig(new[] { "RC_triple_canopy", "RC_canopy2" }, 5,
                "textureLibrary", "RealChute", "type", "Cone", "currentCase", "Combo",
                "currentCanopies", "Main chute, Drogue chute", "currentTypes", "Main, Drogue");
            RealChuteTextureLibrary lib = RealChuteLibraryLooks.ParseLibrary(RealChuteLibraryNode());
            RealChuteEditorState state = RealChuteEditorDefaults.Resolve(
                Module(cfg, "ProceduralChute"), Module(cfg, "RealChuteModule"), lib);

            var snap = new ConfigNode("PART");
            ConfigNode rcm = snap.AddNode("MODULE");
            rcm.AddValue("name", "RealChuteModule");
            rcm.AddNode("PARACHUTE");
            rcm.AddNode("PARACHUTE");
            ConfigNode pcm = snap.AddNode("MODULE");
            pcm.AddValue("name", "ProceduralChute");
            pcm.AddValue("isEnabled", "True");
            pcm.AddNode("CHUTE").AddValue("chuteID", "-1"); // a stale node is replaced

            Assert.Equal(2, RealChuteEditorDefaults.AuthorModuleNode(pcm, state, new Vector3(1f, 0.5f, 1f)));

            Assert.Equal("True", pcm.GetValue("initiated"));
            Assert.Equal("(1, 0.5, 1)", pcm.GetValue("originalSize"));
            Assert.Equal("0", pcm.GetValue("size"));
            Assert.Equal("0", pcm.GetValue("lastSize"));
            Assert.Equal("3", pcm.GetValue("caseId"));
            Assert.Equal("3", pcm.GetValue("lastCaseId"));
            ConfigNode[] chutes = pcm.GetNodes("CHUTE");
            Assert.Equal(2, chutes.Length);
            Assert.Equal("0", chutes[0].GetValue("chuteID"));
            Assert.Equal("1", chutes[0].GetValue("modelID"));
            Assert.Equal("0", chutes[0].GetValue("typeID"));
            Assert.Equal("0", chutes[0].GetValue("lastTypeID"));
            Assert.Equal("1", chutes[1].GetValue("chuteID"));
            Assert.Equal("0", chutes[1].GetValue("modelID"));

            // The ghost's reader takes the same snapshot to the case and canopy looks the VAB shows.
            RealChuteGhostSpec spec = RealChuteGhostSpecReader.Read(cfg, snap);
            Assert.True(spec.originalSizeRead);
            Assert.Equal(new Vector3(1f, 0.5f, 1f), spec.originalSize);
            RealChuteLookPlan plan = RealChuteLibraryLooks.Plan(spec, lib);
            Assert.Equal("Combo", plan.caseTexture.name);
            Assert.Equal("Main chute", RealChuteLibraryLooks.LookFor(plan, 0).texture.name);
            Assert.Equal("RC_triple_canopy", RealChuteLibraryLooks.LookFor(plan, 0).parameters.transformName);
            Assert.Equal("Drogue chute", RealChuteLibraryLooks.LookFor(plan, 1).texture.name);
            Assert.Equal("RC_canopy2", RealChuteLibraryLooks.LookFor(plan, 1).parameters.transformName);
            Assert.Equal(RealChuteCaseScaleSource.OriginalSize,
                RealChuteGhostSpecReader.ResolveCaseScale(spec, Vector3.one, out Vector3 scale));
            Assert.Equal(new Vector3(1f, 0.5f, 1f), scale);
        }

        [Fact]
        public void ParseArray_SplitsAndTrims()
        {
            Assert.Equal(new[] { "Cone", "Stack", "" }, RealChuteLibraryLooks.ParseArray(" Cone ,Stack, "));
        }
    }
}
