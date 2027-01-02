using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Procedural Parts, Procedural Fairings, B9 Procedural Wings and Decoupler Shroud: what a saved PART node says about
    /// the shape (<see cref="ProceduralPartShape"/>), the reflection lookups that call the mods, and the
    /// shapes the parity sweep authors.
    /// </summary>
    [Collection("Sequential")]
    public class ProceduralPartShapeTests : IDisposable
    {
        public ProceduralPartShapeTests() => ParsekLog.ResetTestOverrides();

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ConfigNode Module(string name, params string[] keysAndValues)
        {
            var m = new ConfigNode("MODULE");
            m.AddValue("name", name);
            m.AddValue("isEnabled", "True");
            for (int i = 0; i < keysAndValues.Length; i += 2) m.SetValue(keysAndValues[i], keysAndValues[i + 1], true);
            return m;
        }

        private static ConfigNode Part(params ConfigNode[] modules)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", "someProceduralPart");
            part.AddNode("MODULE").AddValue("name", "ModuleOther");
            foreach (ConfigNode m in modules) part.AddNode(m);
            return part;
        }

        private static ConfigNode Tank(string length, string moduleCost = "10", string textureSet = "Original")
            => Part(Module("ProceduralPart", "shapeName", "Cylinder", "textureSet", textureSet, "moduleCost", moduleCost),
                Module("ProceduralShapeCylinder", "diameter", "2", "length", length),
                Module("ProceduralShapeCone", "isEnabled", "False", "topDiameter", "40", "bottomDiameter", "40", "length", "40"));

        [Theory]
        [InlineData("ProceduralPart", (int)ProceduralPartKind.ProceduralPart)]
        [InlineData("ProceduralFairingBase", (int)ProceduralPartKind.FairingBase)]
        [InlineData("ProceduralFairingSide", (int)ProceduralPartKind.FairingSide)]
        [InlineData("WingProcedural", (int)ProceduralPartKind.Wing)]
        [InlineData("KSPWheelSidedModel", (int)ProceduralPartKind.SidedModel)]
        [InlineData("WBIModuleProceduralHull", (int)ProceduralPartKind.BoatHull)]
        [InlineData("ProceduralShapeCone", (int)ProceduralPartKind.None)]
        [InlineData("ModuleProceduralFairing", (int)ProceduralPartKind.None)]
        public void KindComesFromTheModsOwnModule(string module, int kind)
            => Assert.Equal((ProceduralPartKind)kind, ProceduralPartShape.KindOf(Part(Module(module))));

        [Fact]
        public void ShapeKey_ChangesWithTheShapeAndNotWithTheBookkeeping()
        {
            string Key(ConfigNode p) => ProceduralPartShape.ShapeKey(ProceduralPartKind.ProceduralPart, "tank", p);
            Assert.Equal(Key(Tank("3")), Key(Tank("3", moduleCost: "99")));
            Assert.NotEqual(Key(Tank("3")), Key(Tank("4")));
            Assert.NotEqual(Key(Tank("3")), Key(Tank("3", textureSet: "Saturn")));
            Assert.NotEqual(Key(Tank("3")), ProceduralPartShape.ShapeKey(ProceduralPartKind.ProceduralPart, "other", Tank("3")));
            Assert.Null(ProceduralPartShape.ShapeKey(ProceduralPartKind.Wing, "tank", Tank("3")));
            Assert.Null(Key(Part(Module("ProceduralShapeCone"))));
        }

        // The hidden copy wears the paint, so two colours are two copies.
        [Fact]
        public void ShapeKey_ChangesWithThePaintOfTexturesUnlimited()
        {
            string Key(string set, string colours)
            {
                ConfigNode tank = Tank("3");
                tank.AddNode(Module("KSPTextureSwitch", "currentTextureSet", set, "persistentData", colours));
                return ProceduralPartShape.ShapeKey(ProceduralPartKind.ProceduralPart, "tank", tank);
            }
            Assert.Equal(Key("Metal", "1,0,0"), Key("Metal", "1,0,0"));
            Assert.NotEqual(Key("Metal", "1,0,0"), Key("Metal", "0,1,0"));
            Assert.NotEqual(Key("Metal", "1,0,0"), Key("Foil", "1,0,0"));
            // Paint alone makes no copy: a bare decoupler is painted like any other part.
            Assert.Null(ProceduralPartShape.ShapeKey(ProceduralPartKind.DecouplerShroud, "decoupler",
                Part(Module(Shroud), Module("KSPTextureSwitch", "currentTextureSet", "Metal"))));
        }

        // ProceduralPart.OnLoad: a part saved without the switch gets it on.
        [Theory]
        [InlineData("True", true)]
        [InlineData("False", false)]
        [InlineData(null, true)]
        public void ATankWithLegacyTexturesShowsNoPaint(string legacy, bool covered)
            => Assert.Equal(covered, ProceduralPartShape.DrawsOverPaint(Part(legacy == null
                ? Module("ProceduralPart") : Module("ProceduralPart", "forceLegacyTextures", legacy))));

        [Fact]
        public void ThePaintedConeShowsItsPaint_AndNeedsThePaintMod()
        {
            ConfigNode config = TankConfig();
            Assert.DoesNotContain(PartParityShapeRules.CasesOf(config), c => c.Label == "painted-cone");
            foreach (string module in new[] { "ProceduralShapeCone", "KSPTextureSwitch" })
                if (GhostPartScale.FindModule(config, module) == null) config.AddNode(Module(module));
            var o = PartParityShapeRules.EnumerateOptions(config, 1).Single(x => x.Value == "painted-cone");
            Assert.True(PartParityShapeRules.Author(config, config.CreateCopy(), o));
            Assert.False(ProceduralPartShape.DrawsOverPaint(config));
        }

        [Fact]
        public void OnlyATankHasLegacyTextures()
            => Assert.False(ProceduralPartShape.DrawsOverPaint(Part(Module("WingProcedural"))));

        [Fact]
        public void APaintedShroudIsOfferedOnlyWithAPaintMod_AndReadsBackInTheModsNumberFormat()
        {
            bool IsIt(PartParityShapeCase c) => c.Label == "painted-shroud";
            ConfigNode bare = TopNode(Part(Module(Shroud), Module(Ring)));
            Assert.DoesNotContain(PartParityShapeRules.CasesOf(bare), IsIt);
            ConfigNode config = TopNode(Part(Module(Shroud), Module(Ring), Module("KSPTextureSwitch"), Module("KSPTextureSwitch")));
            var o = PartParityShapeRules.EnumerateOptions(config, 1).Single(x => IsIt(x.Shape));
            ConfigNode part = config.CreateCopy();
            Assert.True(PartParityShapeRules.Author(part, config, o));
            Assert.Equal("True", GhostPartScale.FindModule(part, Shroud).GetValue("turdRecolor"));
            ConfigNode colours = GhostPartScale.FindModule(part, "KSPTextureSwitch");
            Assert.Equal(PartParityPaintRules.Colours, colours.GetValue("persistentData"));
            PartParitySkinProof proof = PartParitySkinRules.NewProof(o, null, null);
            colours.SetValue("persistentData", "1.0,0,1,0.50,0,1;1,1,0,0.5,0,1;0,1,1,0.5,0,1");
            Assert.Equal("painted-shroud", PartParitySkinRules.SnapshotSkin(part, proof));
            colours.SetValue("persistentData", "1,1,1,0.5,0,1;1,1,0,0.5,0,1;0,1,1,0.5,0,1");
            Assert.NotEqual("painted-shroud", PartParitySkinRules.SnapshotSkin(part, proof));
        }

        [Fact]
        public void ShapeKey_LeavesOutTheWingsShadowFields()
        {
            string Key(string cached) => ProceduralPartShape.ShapeKey(ProceduralPartKind.Wing, "wing",
                Part(Module("WingProcedural", "sharedBaseLength", "4", "sharedBaseLengthCached", cached)));
            Assert.Equal(Key("4"), Key("-1"));
        }

        [Fact]
        public void Reach_IsHalfTheLargestSizeOfTheChosenTankShape()
        {
            Assert.True(ProceduralPartShape.TryReadReach(Tank("9"), out float reach));
            Assert.Equal(4.5f, reach, 1e-3f);
            Assert.True(ProceduralPartShape.TryReadReach(Tank("0.1"), out reach));
            Assert.Equal(1f, reach, 1e-3f);
            Assert.False(ProceduralPartShape.TryReadReach(Part(), out _));
            Assert.False(ProceduralPartShape.TryReadReach(Tank("Infinity"), out _));
        }

        [Fact]
        public void Reach_OfFairingsAndWings()
        {
            float Reach(ConfigNode m) => ProceduralPartShape.TryReadReach(Part(m), out float r) ? r : -1f;
            Assert.Equal(2.5f, Reach(Module("ProceduralFairingBase", "baseSize", "5")), 1e-3f);
            Assert.Equal(8f, Reach(Module("ProceduralFairingSide", "maxRad", "2", "cylEnd", "4", "noseHeightRatio", "2")), 1e-3f);
            Assert.Equal(5f, Reach(Module("ProceduralFairingSide", "maxRad", "1", "cylEnd", "4", "noseHeightRatio", "2", "inlineHeight", "5")), 1e-3f);
            Assert.Equal(6f, Reach(Module("WingProcedural", "sharedBaseLength", "6", "sharedBaseWidthRoot", "4")), 1e-3f);
            Assert.Equal(-1f, Reach(Module("WingProcedural")));
        }

        [Fact]
        public void SpawnBox_GrowsForALargePartAndNeverShrinks()
        {
            float Extent(ConfigNode part) => SpawnCollisionDetector.ResolvePartHalfExtent(part, null, out _);
            Assert.Equal(6f, Extent(Tank("12")), 1e-3f);
            Assert.Equal(Extent(Part()), Extent(Tank("0.5")), 1e-3f);
        }

        // ----- Decoupler Shroud -----

        private const string Shroud = "ModuleDecouplerShroud";
        private const string Ring = "ModuleDecouplerScaler";

        private static ConfigNode ShroudModule(params string[] changes)
        {
            ConfigNode m = Module(Shroud, "shroudEnabled", "True", "topWidth", "1.25", "botWidth", "2.5", "height", "2",
                "segments", "2", "textureName", "Striped", "shroudFlagURL", "", "jettisoned", "False", "invisibleShroud", "False");
            for (int i = 0; i < changes.Length; i += 2) m.SetValue(changes[i], changes[i + 1], true);
            return m;
        }

        private static string DecouplerKey(ConfigNode part)
            => ProceduralPartShape.ShapeKey(ProceduralPartShape.KindOf(part), "decoupler", part);

        [Theory]
        [InlineData("shroudEnabled", "False")]
        [InlineData("jettisoned", "True")]
        [InlineData("invisibleShroud", "True")]
        public void ADecouplerWithNoShroudToDraw_KeepsItsOwnPrefab(string key, string value)
        {
            Assert.NotNull(DecouplerKey(Part(ShroudModule())));
            Assert.True(ProceduralPartShape.ShowsShroud(Part(ShroudModule())));
            Assert.Null(DecouplerKey(Part(ShroudModule(key, value))));
            Assert.False(ProceduralPartShape.ShowsShroud(Part(ShroudModule(key, value))));
        }

        [Fact]
        public void TheShroudsKeyHoldsWhatThePlayerChose()
        {
            string plain = DecouplerKey(Part(ShroudModule()));
            Assert.Equal(plain, DecouplerKey(Part(ShroudModule())));
            foreach (string key in new[] { "topWidth", "botWidth", "height", "segments", "textureName", "shroudFlagURL" })
                Assert.NotEqual(plain, DecouplerKey(Part(ShroudModule(key, "4"))));
            ConfigNode resized = Part(ShroudModule(), Module("TweakScale", "currentScaleFactor", "2"));
            Assert.NotEqual(plain, DecouplerKey(resized));
        }

        // The mod throws the shells a frame after the decoupler let go of the part above.
        [Theory]
        [InlineData("2", "True", "-1", false)]
        [InlineData("2", "True", "4", true)]
        [InlineData("2", "False", "-1", true)]
        [InlineData("1", "True", "-1", true)]
        public void AFiredDecouplerHasLostItsShells(string segments, string decoupled, string above, bool shown)
        {
            ConfigNode part = Part(ShroudModule("segments", segments), Module("ModuleDecouple", "isDecoupled", decoupled));
            part.AddValue("attN", "bottom, 7");
            part.AddValue("attN", "top, " + above);
            Assert.Equal(shown, ProceduralPartShape.ShowsShroud(part));
        }

        [Fact]
        public void ADecouplerOfTheModsOwnHasItsSizeInTheKeyAndInTheReach()
        {
            ConfigNode Sized(string diameter) => Part(ShroudModule("shroudEnabled", "False"), Module(Ring, "diameter", diameter));
            Assert.True(ProceduralPartShape.IsSizedDecoupler(Sized("5")));
            Assert.NotNull(DecouplerKey(Sized("5")));
            Assert.NotEqual(DecouplerKey(Sized("5")), DecouplerKey(Sized("2.5")));
            Assert.DoesNotContain(Shroud, DecouplerKey(Sized("5")));
            Assert.True(ProceduralPartShape.TryReadReach(Sized("5"), out float reach));
            Assert.Equal(2.5f, reach, 1e-3f);
            Assert.False(ProceduralPartShape.TryReadReach(Part(ShroudModule()), out _));
            Assert.False(ProceduralPartShape.IsSizedDecoupler(Part(ShroudModule())));
        }

        [Fact]
        public void AProceduralDecouplerStaysOne_WithTheShroudInItsKey()
        {
            ConfigNode tank = Tank("3");
            ConfigNode With(ConfigNode shroud)
            {
                // The shroud's module first: the order of the modules must not decide the kind.
                ConfigNode part = Part(shroud);
                foreach (ConfigNode m in Tank("3").GetNodes("MODULE")) part.AddNode(m);
                return part;
            }
            Assert.Equal(ProceduralPartKind.ProceduralPart, ProceduralPartShape.KindOf(With(ShroudModule())));
            Assert.Equal(DecouplerKey(tank), DecouplerKey(With(ShroudModule("shroudEnabled", "False"))));
            Assert.NotEqual(DecouplerKey(tank), DecouplerKey(With(ShroudModule())));
            Assert.NotEqual(DecouplerKey(With(ShroudModule())), DecouplerKey(With(ShroudModule("height", "9"))));
        }

        // ----- the calls into the mods -----

        private abstract class ShapeBase
        {
            protected int built;
            internal int Built => built;
            internal abstract void UpdateShape(bool force = true);
            private void Setup() => built += 100;
        }

        private sealed class Shape : ShapeBase
        {
            internal override void UpdateShape(bool force = true) => built += force ? 1 : 10;
        }

        [Fact]
        public void Reflection_FindsOverridesAndPrivateBaseMembers()
        {
            var shape = new Shape();
            ModMembers.MethodOf(typeof(Shape), "UpdateShape", new object[] { true }).Invoke(shape, new object[] { true });
            ModMembers.MethodOf(typeof(Shape), "Setup", new object[0]).Invoke(shape, new object[0]);
            Assert.Equal(101, shape.Built);
            Assert.Null(ModMembers.MethodOf(typeof(Shape), "UpdateShape", new object[0]));
            Assert.Null(ModMembers.MethodOf(typeof(Shape), "Missing", new object[0]));
            FieldInfo f = ModMembers.FieldOf(typeof(Shape), "built");
            Assert.Equal(101, f.GetValue(shape));
            Assert.Null(ModMembers.FieldOf(typeof(Shape), "missing"));
        }

        // ----- the sweep's shapes -----

        private static ConfigNode TankConfig()
            => Part(Module("ProceduralPart", "shapeName", "Cylinder"),
                Module("ProceduralShapeCylinder", "displayName", "Cylinder"),
                Module("ProceduralShapeBezierCone", "displayName", "Smooth Cone"),
                Module("ProceduralSRB"));

        [Fact]
        public void ShapeCases_FollowThePartsModules()
        {
            string[] Labels(ConfigNode c) => PartParityShapeRules.CasesOf(c).Select(s => s.Label).ToArray();
            Assert.Equal(new[] { "cylinder", "smooth-cone", "vacuum-bell" }, Labels(TankConfig()));
            ConfigNode shield = Part(Module("ProceduralPart"), Module("ProceduralShapeBezierCone"), Module("ProceduralHeatshield"));
            Assert.Equal(new[] { "shield" }, Labels(shield));
            Assert.Equal(new[] { "wide", "narrow" }, Labels(Part(Module("ProceduralFairingBase"))));
            Assert.Equal(new[] { "half-shell", "third-interstage" }, Labels(Part(Module("ProceduralFairingSide"))));
            Assert.Equal(new[] { "swept", "mirrored-coloured" }, Labels(Part(Module("WingProcedural"))));
            Assert.Equal(new[] { "longer-tank" }, Labels(Part(Module("ConfigurableTank"))));
            Assert.Equal(new[] { "shroud-shells", "shroud-flag" }, Labels(TopNode(Part(Module(Shroud)))));
            Assert.Equal(new[] { "shroud-shells", "shroud-flag", "wide-ring" }, Labels(TopNode(Part(Module(Shroud), Module(Ring)))));
            Assert.Equal(new[] { "pill", "pill-shroud" },
                Labels(TopNode(Part(Module("ProceduralPart"), Module("ProceduralShapePill"), Module(Shroud)))));
            // A decoupler whose shapes lack the one the shroud case is written with.
            Assert.Equal(new[] { "cylinder" },
                Labels(TopNode(Part(Module("ProceduralPart"), Module("ProceduralShapeCylinder"), Module(Shroud)))));
            Assert.Empty(Labels(Part()));
        }

        private static ConfigNode TopNode(ConfigNode part)
        {
            part.AddValue("node_stack_top", "0,0.1,0,0,1,0,1");
            return part;
        }

        // The mod takes its module off a radial decoupler, so the sweep would ask for a shroud that never is.
        [Fact]
        public void APartTheModTakesItsShroudFromOffersNone()
        {
            Assert.Empty(PartParityShapeRules.CasesOf(Part(Module(Shroud))));
            ConfigNode radial = Part(Module(Shroud));
            radial.AddValue("node_stack_bottom", "0,0,0,0,-1,0,1");
            radial.AddValue("node_attach", "0,0,0,0,-1,0,1");
            radial.AddNode("NODE").AddValue("name", "top01");
            Assert.Empty(PartParityShapeRules.CasesOf(radial));
            ConfigNode inner = Part(Module(Shroud)), named = Part(Module(Shroud));
            inner.AddValue("node_stack_InnerNode", "0,0,0,0,1,0,1");
            named.AddNode("NODE").AddValue("name", "top");
            Assert.Equal(2, PartParityShapeRules.CasesOf(inner).Count);
            Assert.Equal(2, PartParityShapeRules.CasesOf(named).Count);
        }

        // The mod works the shell count out of the choice it saves, so the two must agree.
        [Fact]
        public void EveryShroudShapeIsOneTheGhostDraws()
        {
            int[] shells = { 1, 2, 3, 4, 6 };
            ConfigNode config = Part(Module("ProceduralPart"), Module("ProceduralShapePill"), Module(Shroud), Module(Ring),
                Module("KSPTextureSwitch"));
            int seen = 0;
            foreach (PartParityShapeCase c in PartParityShapeRules.All)
            {
                if (!c.Fields.Any(f => f.StartsWith(Shroud + ".", StringComparison.Ordinal))) continue;
                seen++;
                ConfigNode part = config.CreateCopy();
                Assert.True(PartParityShapeRules.Author(part, config, new PartParitySkinOption { Shape = c }), c.Label);
                Assert.True(ProceduralPartShape.ShowsShroud(part), c.Label);
                ConfigNode m = GhostPartScale.FindModule(part, Shroud);
                Assert.Equal(m.GetValue("segments"), shells[int.Parse(m.GetValue("segmentIndex"))].ToString());
            }
            Assert.Equal(5, seen);
        }

        [Fact]
        public void AShapeIsWrittenWithTheNameThePartGivesItAndReadsBack()
        {
            PartParitySkinOption o = PartParityShapeRules.EnumerateOptions(TankConfig(), 4)[1];
            Assert.Equal("shape=smooth-cone", o.Skin);
            Assert.Equal(5, o.Ordinal);
            ConfigNode part = TankConfig();
            Assert.False(PartParityShapeRules.Author(Part(), TankConfig(), o));
            Assert.False(PartParityShapeRules.Author(part, TankConfig(), new PartParitySkinOption()));
            PartParitySkinProof proof = PartParitySkinRules.NewProof(o, null, null);
            Assert.NotEqual("smooth-cone", PartParitySkinRules.SnapshotSkin(part, proof));
            Assert.True(PartParityShapeRules.Author(part, TankConfig(), o));
            Assert.Equal("Smooth Cone", part.GetNodes("MODULE")[1].GetValue("shapeName"));
            Assert.Equal("smooth-cone", PartParitySkinRules.SnapshotSkin(part, proof));
            proof.Real = proof.Requested;
            proof.Ghost = PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin { proceduralShape = true });
            Assert.Empty(PartParitySkinRules.GhostFlags(proof));
            proof.Ghost = PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin());
            Assert.Equal(new[] { PartParitySkinRules.FlagSkinMismatch }, PartParitySkinRules.GhostFlags(proof));
        }

        [Fact]
        public void ALongerTankIsWrittenAndReadBack()
        {
            ConfigNode config = Part(Module("ConfigurableTank", "segments", "1"));
            PartParitySkinOption o = Assert.Single(PartParityShapeRules.EnumerateOptions(config, 1));
            ConfigNode part = Part(Module("ConfigurableTank", "segments", "1"));
            PartParitySkinProof proof = PartParitySkinRules.NewProof(o, null, null);
            Assert.NotEqual("longer-tank", PartParitySkinRules.SnapshotSkin(part, proof));
            Assert.True(PartParityShapeRules.Author(part, config, o));
            Assert.Equal("5", part.GetNodes("MODULE")[1].GetValue("segments"));
            Assert.Equal("longer-tank", PartParitySkinRules.SnapshotSkin(part, proof));
            Assert.Equal("longer-tank", PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin { proceduralShape = true }));
            Assert.Null(PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin()));
        }

        [Fact]
        public void OnlySkinsShapedSelectsTheShapes()
        {
            var e = new PartParityPartEntry { Name = "tank" };
            e.SkinOptions = PartParityShapeRules.EnumerateOptions(TankConfig(), 1);
            List<PartParityCaseKey> keys = PartParitySkinRules.CaseKeys(e);
            int Count(PartParitySkinSelection s)
                => TestCommandPartParitySweep.SelectCases(keys, new PartParitySweepArgs { Skins = s }).Count;
            Assert.Equal(3, Count(PartParitySkinSelection.Shaped));
            Assert.Equal(1, Count(PartParitySkinSelection.All));
            Assert.Equal(0, Count(PartParitySkinSelection.Scaled));
            Assert.Equal(3, PartParitySkinRules.Count(keys).Shaped);
            Assert.All(keys, k => Assert.True(TestCommandCaptureScreenshot.IsValidLabel(TestCommandPartParitySweep.CaseId(k))));
            Assert.True(TestCommandPartParitySweep.TryParseArgs(
                new Dictionary<string, string> { { "label", "x" }, { "skins", "shaped" } }, out PartParitySweepArgs a, out _, out _));
            Assert.Equal(PartParitySkinSelection.Shaped, a.Skins);
            Assert.Equal("shaped", PartParitySkinRules.SelectionToken(a.Skins));
        }

        /// <summary>A shape that only repeats a part's defaults would pass on a ghost that ignores it.</summary>
        [Fact]
        public void EveryShapeLabelIsUniqueAndSetsAField()
        {
            Assert.Equal(PartParityShapeRules.All.Length, PartParityShapeRules.All.Select(c => c.Label).Distinct().Count());
            Assert.All(PartParityShapeRules.All, c => Assert.True(c.Fields.Length > 0 && c.SizeMeters > 0));
        }

        /// <summary>The clip length is stored under the hidden copy's own name, so a lookup by the plain part
        /// name misses it on a reshaped part and a 10 s petal plays in the 3 s default.</summary>
        [Fact]
        public void NoClipLengthIsLookedUpByThePlainPartName()
        {
            string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                System.AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost"));
            int lookups = 0;
            foreach (string path in System.IO.Directory.GetFiles(dir, "GhostVisualBuilder*.cs"))
            {
                string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
                Assert.DoesNotContain("ResolveDeployableClipSeconds(partName", src);
                lookups += src.Split(new[] { "ResolveDeployableClipSeconds(" }, System.StringSplitOptions.None).Length - 1;
            }
            Assert.True(lookups > 5, "the scan found no clip length lookup to check");
        }
    }
}
