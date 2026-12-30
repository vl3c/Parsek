using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Which Textures Unlimited skin and colours a ghost part gets (todo TEXTURES-UNLIMITED-SUPPORT), and the
    /// painted cases of the part parity sweep. Drawing them needs a running game: lanes PP-142 and PP-143.
    /// </summary>
    public class TexturesUnlimitedPaintTests
    {
        private static ConfigNode Node(string name, params string[] pairs)
        {
            var node = new ConfigNode(name);
            for (int i = 0; i < pairs.Length; i += 2) node.AddValue(pairs[i], pairs[i + 1]);
            return node;
        }

        private static ConfigNode Module(string name, params string[] pairs)
        {
            ConfigNode node = Node("MODULE", pairs);
            node.AddValue("name", name);
            return node;
        }

        private static ConfigNode With(ConfigNode parent, params ConfigNode[] children)
        {
            foreach (ConfigNode child in children) parent.AddNode(child);
            return parent;
        }

        private static ConfigNode Part(params ConfigNode[] modules) => With(new ConfigNode("PART"), modules);

        private static TexturesUnlimitedChoice Variant(ConfigNode saved, int moduleIndex, string variant,
            params string[] extraInfo)
        {
            ConfigNode info = Node("EXTRA_INFO", extraInfo);
            // Stock answers a missing key with an empty string (decompiled PartVariant.GetExtraInfoValue).
            return TexturesUnlimitedPaint.VariantChoice(saved, 0, moduleIndex, variant,
                key => info.GetValue(key) ?? string.Empty);
        }

        [Fact]
        public void ASwitchShowsItsSavedSetAndColours_ElseWhatThePartLoadsWith()
        {
            TexturesUnlimitedChoice saved = TexturesUnlimitedPaint.SwitchChoice(
                Module("KSPTextureSwitch", "currentTextureSet", "Paint", "persistentData", "1,0,0,0,0,1"), 2, "Plain", "9");
            Assert.Equal(new[] { "Paint", "1,0,0,0,0,1" }, new[] { saved.SetName, saved.Colours });
            Assert.Equal(2, saved.Occurrence);

            // No saved colours: the set's own, never the ones of the skin the part loads with.
            Assert.Null(TexturesUnlimitedPaint.SwitchChoice(
                Module("KSPTextureSwitch", "currentTextureSet", "Paint"), 0, "Plain", "9").Colours);

            // Recorded before the mod was installed.
            TexturesUnlimitedChoice old = TexturesUnlimitedPaint.SwitchChoice(null, 0, "Plain", "9");
            Assert.Equal(new[] { "Plain", "9" }, new[] { old.SetName, old.Colours });
            Assert.Null(TexturesUnlimitedPaint.SwitchChoice(null, 0, "", "").SetName);
        }

        [Fact]
        public void AVariantsSet_ComesFromItsExtraInfo()
        {
            Assert.Equal("A", Variant(null, 0, "White", "textureSet", "A", "textureSet0", "B").SetName);
            Assert.Equal("B", Variant(null, 0, "White", "textureSet0", "B").SetName);
            Assert.Equal("C", Variant(null, 1, "White", "textureSet", "A", "textureSet1", "C").SetName);
            // A second module does not take the first one's set.
            Assert.Null(Variant(null, 1, "White", "textureSet", "A").SetName);

            TexturesUnlimitedChoice shader = Variant(null, 0, "White", "modelShader", "Metal");
            Assert.Equal("Metal", shader.SetName);
            Assert.True(shader.ModelShader);
            Assert.False(Variant(null, 0, "White", "textureSet", "A", "modelShader", "Metal").ModelShader);
        }

        [Theory]
        [InlineData("White", "1,0,0,0,0,1")]
        [InlineData("Dark", null)] // the variant was changed after the paint: the set's own colours
        public void AVariantKeepsItsColours_OnlyOnTheVariantTheyWereSavedOn(string savedOn, string colours)
        {
            ConfigNode saved = Module("TUPartVariant", "variantName", savedOn, "persistentData", "1,0,0,0,0,1");
            Assert.Equal(colours, Variant(saved, 0, "White", "textureSet", "A").Colours);
        }

        private static string Key(string variant, TexturesUnlimitedChoice s, TexturesUnlimitedChoice v)
            => TexturesUnlimitedPaint.KeyOf(new[] { s }, new[] { v }, variant);

        /// <summary>Two parts with one key share their materials, so everything that changes the look is in it.</summary>
        [Fact]
        public void TheLookKey_TellsEveryLookApart_AndNothingElse()
        {
            TexturesUnlimitedChoice C(string set, string colours = null, bool shader = false, int occurrence = 0)
                => new TexturesUnlimitedChoice { SetName = set, Colours = colours, ModelShader = shader, Occurrence = occurrence };
            string[] keys =
            {
                Key("White", C("A"), C(null)), Key("White", C("B"), C(null)), Key("White", C("A", "1"), C(null)),
                Key("White", C("A", null, false, 1), C(null)), Key("White", C(null), C("A")),
                Key("Dark", C(null), C("A")), Key("White", C(null), C("A", null, true)), Key("White", C("A"), C("A")),
            };
            Assert.Equal(keys.Length, keys.Distinct().Count());

            // Without a set that follows the variant, the variant does not matter to the paint.
            Assert.Equal(keys[0], Key("Dark", C("A"), C(null)));
            Assert.Null(Key("White", C(null), C(null)));

            // With one, the meshes the paint leaves alone take its materials.
            string Worn(string variant, TexturesUnlimitedChoice s)
                => TexturesUnlimitedPaint.KeyOf(new[] { s }, new TexturesUnlimitedChoice[0], variant, true);
            Assert.NotEqual(Worn("White", C("A")), Worn("Dark", C("A")));
            Assert.Null(Worn("White", C(null)));
            Assert.NotEqual(GhostPaintStore.StoreKey("tank", 1, keys[0]), GhostPaintStore.StoreKey("tank", 2, keys[0]));
        }

        // The base of a Procedural Fairing: the copy wears the skin of its decoupler shroud, the variant names the paint.
        [Fact]
        public void AHiddenCopysSkinsAndItsVariantsPaint_ReadAsOneLook()
        {
            var none = new TexturesUnlimitedChoice[0];
            var paint = new TexturesUnlimitedChoice { SetName = "Ribbed", Colours = "1" };
            var shroud = new TexturesUnlimitedChoice { SetName = "Shroud" };
            string skins = TexturesUnlimitedPaint.KeyOf(new[] { shroud }, none, null);
            string byVariant = TexturesUnlimitedPaint.KeyOf(none, new[] { paint }, "White");

            Assert.Equal(Key("White", shroud, paint), TexturesUnlimitedPaint.JoinLooks(skins, byVariant));
            Assert.Equal(skins, TexturesUnlimitedPaint.JoinLooks(skins, null));
            Assert.Equal(byVariant, TexturesUnlimitedPaint.JoinLooks(null, byVariant));
            Assert.Null(TexturesUnlimitedPaint.JoinLooks(null, null));
        }

        // ModulePartVariants.ApplyVariant: every held material whose name the part's starts with, in order.
        [Theory]
        [InlineData("boar (Instance)", 1)]
        [InlineData("boar (Instance) (Instance)", 1)]
        [InlineData("shroud (Instance)", 3)] // two match, the last one is written last
        [InlineData("Shroud (Instance)", -1)]
        [InlineData("other (Instance)", -1)]
        [InlineData("flagDecal (Instance)", -1)]
        [InlineData("Auto Truss (Instance)", -1)]
        public void AnUnpaintedMeshTakesTheVariantsOwnMaterial(string material, int held)
        {
            string[] variant = { null, "boar (Instance)", "shroud", "shroud (Instance)", "flagDecal (Instance)", "Auto Truss (Instance)" };
            Assert.Equal(held, GhostPaintCopy.VariantMaterialFor(material, variant));
        }

        // Wiring, for the calls that need a running game: after the skins and before the sets that follow the
        // variant, and never on a hidden copy, whose painted meshes the paint copy cannot tell from plain ones.
        [Fact]
        public void TheVariantsMaterialsGoOnBetweenTheSkinsAndTheSetsThatFollowIt()
        {
            string code = SourceScanText.ReadCode(System.IO.Path.Combine(
                System.AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost", "TexturesUnlimitedPaint.cs"));
            string paint = code.Substring(code.IndexOf("public void Paint(", System.StringComparison.Ordinal));
            int skins = paint.IndexOf("in switches", System.StringComparison.Ordinal);
            int worn = paint.IndexOf("if (wearsStockVariant) copy.WearVariantMaterials(", System.StringComparison.Ordinal);
            Assert.InRange(worn, skins, paint.IndexOf("in variants", System.StringComparison.Ordinal));
            string shaped = code.Substring(code.IndexOf("private bool KeepVariantsOnly()", System.StringComparison.Ordinal), 200);
            Assert.Contains("wearsStockVariant = false;", shaped);
        }

        // Stock starts a part's modules in order: the fairing spawns its panels, the variant is applied, and
        // the mod paints the panels it then finds.
        [Fact]
        public void FairingPanelsArePainted_OnlyWhenTheVariantIsAppliedAfterThem()
        {
            bool Painted(params string[] modules) => TexturesUnlimitedPaint.PanelsStandBeforeTheVariant(modules.ToList());
            Assert.True(Painted("ModuleProceduralFairing", null, "ModulePartVariants", "TUPartVariant"));
            Assert.False(Painted("ModulePartVariants", "ModuleProceduralFairing", "TUPartVariant"));
            Assert.False(Painted("ModuleProceduralFairing", "TUPartVariant"));
            Assert.False(Painted("ModulePartVariants", "TUPartVariant"));
        }

        // ----- the sweep's painted cases -----

        private static bool Any(string set) => true;

        private static ConfigNode PaintableConfig() => Part(
            Module("KSPTextureSwitch", "textureSet", "Hatch_Default", "textureSet", "Hatch_Paint"),
            Module("ModuleLight"),
            Module("KSPTextureSwitch", "textureSet", "Core_Default", "textureSet", "Core_Paint"));

        private static ConfigNode PanelConfig() => Part(
            With(Module("ModulePartVariants", "baseVariant", "White"),
                With(Node("VARIANT", "name", "White"), Node("EXTRA_INFO", "textureSet", "Panel_White")),
                With(Node("VARIANT", "name", "Recolour"), Node("EXTRA_INFO", "textureSet", "Panel_Paint")),
                Node("VARIANT", "name", "Bare")),
            Module("TUPartVariant"));

        [Fact]
        public void APaintedCase_PaintsEveryModuleOfThePart_AndReadsBack()
        {
            PartParitySkinOption o = Assert.Single(PartParityPaintRules.EnumerateOptions(PaintableConfig(), 3, Any));
            Assert.Equal("paint=loud", o.Skin);
            Assert.Equal(3, o.Ordinal);
            Assert.Null(o.PaintedVariant);

            ConfigNode part = Part(Module("KSPTextureSwitch"), Module("ModuleLight"), Module("KSPTextureSwitch"));
            Assert.False(PartParityPaintRules.Author(Part(Module("KSPTextureSwitch")), o));
            Assert.False(PartParityPaintRules.Author(part, new PartParitySkinOption()));
            PartParitySkinProof proof = PartParitySkinRules.NewProof(o, null, null);
            Assert.NotEqual("loud", PartParitySkinRules.SnapshotSkin(part, proof));
            Assert.True(PartParityPaintRules.Author(part, o));
            Assert.Equal(new[] { "Hatch_Paint", null, "Core_Paint" },
                part.GetNodes("MODULE").Select(m => m.GetValue("currentTextureSet")));
            Assert.Equal("loud", PartParitySkinRules.SnapshotSkin(part, proof));

            // The mod's own number format reads the same; another colour does not.
            ConfigNode second = part.GetNodes("MODULE")[2];
            second.SetValue("persistentData", "1.0,0,1,0.50,0,1;1,1,0,0.5,0,1;0,1,1,0.5,0,1");
            Assert.Equal("loud", PartParitySkinRules.SnapshotSkin(part, proof));
            second.SetValue("persistentData", "1,1,1,0.5,0,1;1,1,0,0.5,0,1;0,1,1,0.5,0,1");
            Assert.StartsWith("KSPTextureSwitch#1.persistentData=1,1,1", PartParitySkinRules.SnapshotSkin(part, proof));

            proof.Real = proof.Requested;
            string hatch = "tu;set0=Hatch_Paint[" + PartParityPaintRules.Colours + "]", core = ";set1=Core_Paint[" + PartParityPaintRules.Colours + "]";
            proof.Ghost = PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin { paint = hatch + core });
            Assert.Empty(PartParitySkinRules.GhostFlags(proof));
            // One module in its plain skin, or in the skin's own colours, is not the paint.
            foreach (string other in new[] { "", ";set1=Core_Default[" + PartParityPaintRules.Colours + "]", ";set1=Core_Paint[]" })
                Assert.Equal(hatch + other, PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin { paint = hatch + other }));
            proof.Ghost = PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin());
            Assert.Equal(new[] { PartParitySkinRules.FlagSkinMismatch }, PartParitySkinRules.GhostFlags(proof));
        }

        // The sweep's part nodes hold the module names alone, and Procedural Parts reads a missing switch as on.
        [Fact]
        public void APaintedTank_IsFlownWithItsLegacyTexturesOff()
        {
            ConfigNode config = Part(Module("ProceduralPart"), Module("KSPTextureSwitch", "textureSet", "Metal"));
            PartParitySkinOption o = Assert.Single(PartParityPaintRules.EnumerateOptions(config, 1, Any));
            ConfigNode part = Part(Module("ProceduralPart"), Module("KSPTextureSwitch"));
            Assert.True(ProceduralPartShape.DrawsOverPaint(part));
            Assert.True(PartParityPaintRules.Author(part, o));
            Assert.False(ProceduralPartShape.DrawsOverPaint(part));
            PartParitySkinProof proof = PartParitySkinRules.NewProof(o, null, null);
            Assert.Equal("loud", PartParitySkinRules.SnapshotSkin(part, proof));
            Assert.Equal("loud", PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin
                { proceduralShape = true, paint = "tu;set0=Metal[" + PartParityPaintRules.Colours + "]" }));
            part.GetNodes("MODULE")[0].SetValue("forceLegacyTextures", "True");
            Assert.Equal("ProceduralPart#0.forceLegacyTextures=True", PartParitySkinRules.SnapshotSkin(part, proof));
            Assert.Empty(PartParityPaintRules.EnumerateOptions(Part(Module("ProceduralPart")), 1, Any));
        }

        [Fact]
        public void APanel_IsPaintedOnTheLastVariantThatNamesASet()
        {
            PartParitySkinOption o = Assert.Single(PartParityPaintRules.EnumerateOptions(PanelConfig(), 1, Any));
            Assert.Equal("Recolour", PartParitySkinRules.RealVariant(o, "White"));
            Assert.Equal(new[] { "variantName=Recolour", "persistentData=" + PartParityPaintRules.Colours },
                o.Paint.Select(f => f.Key + "=" + f.Value));
            PartParitySkinProof proof = PartParitySkinRules.NewProof(o, null, null);
            Assert.Equal("loud", PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin
                { paint = "tu;variant=Recolour;variantSet0=Panel_Paint[" + PartParityPaintRules.Colours + "]" }));
            Assert.Empty(PartParityPaintRules.EnumerateOptions(Part(Module("ModuleLight")), 1, Any));
            Assert.Empty(PartParityPaintRules.EnumerateOptions(Part(Module("TUPartVariant")), 1, Any));
        }

        [Fact]
        public void ASkinTheInstallDoesNotDefine_IsNotFlown()
        {
            PartParitySkinOption o = Assert.Single(PartParityPaintRules.EnumerateOptions(PanelConfig(), 1, s => s != "Panel_Paint"));
            Assert.Equal("White", o.PaintedVariant);
            Assert.Empty(PartParityPaintRules.EnumerateOptions(PanelConfig(), 1, s => false));
            // One undefined name stops the whole switch, also when it is not the one flown.
            o = Assert.Single(PartParityPaintRules.EnumerateOptions(PaintableConfig(), 1, s => s != "Hatch_Default"));
            Assert.All(o.Paint, f => Assert.Equal(1, f.Occurrence));
        }

        [Fact]
        public void OnlySkinsPaintedSelectsThePaintedCases()
        {
            var e = new PartParityPartEntry { Name = "pod", SkinOptions = PartParityPaintRules.EnumerateOptions(PaintableConfig(), 1, Any) };
            List<PartParityCaseKey> keys = PartParitySkinRules.CaseKeys(e);
            int Count(PartParitySkinSelection s)
                => TestCommandPartParitySweep.SelectCases(keys, new PartParitySweepArgs { Skins = s }).Count;
            Assert.Equal(1, Count(PartParitySkinSelection.Painted));
            Assert.Equal(1, Count(PartParitySkinSelection.All));
            Assert.Equal(0, Count(PartParitySkinSelection.Shaped));
            Assert.Equal(1, PartParitySkinRules.Count(keys).Painted);
            Assert.All(keys, k => Assert.True(TestCommandCaptureScreenshot.IsValidLabel(TestCommandPartParitySweep.CaseId(k))));
            Assert.True(TestCommandPartParitySweep.TryParseArgs(
                new Dictionary<string, string> { { "label", "x" }, { "skins", "painted" } }, out PartParitySweepArgs a, out _, out _));
            Assert.Equal(PartParitySkinSelection.Painted, a.Skins);
            Assert.Equal("painted", PartParitySkinRules.SelectionToken(a.Skins));

            // The state, FX and motion cases of a painted run are flown in the paint, on its variant.
            PartParityCaseKey stowed = keys[0];
            Assert.Equal("paint=loud", Assert.Single(PartParitySkinRules.AtSelectedSkins(
                new[] { stowed }, name => e, PartParitySkinSelection.Painted)).Skin);
        }
    }
}
