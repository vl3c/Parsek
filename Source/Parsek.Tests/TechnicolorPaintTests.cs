using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Which colours of Technicolor a ghost part gets (todo TECHNICOLOR-PAINT-ON-REPLAYS), and the painted cases
    /// of the part parity sweep. Drawing them needs a running game: lanes PP-113 and PP-114.
    /// </summary>
    public class TechnicolorPaintTests
    {
        private static ConfigNode Node(string name, params string[] pairs)
        {
            var node = new ConfigNode(name);
            for (int i = 0; i < pairs.Length; i += 2)
                if (pairs[i + 1] != null) node.AddValue(pairs[i], pairs[i + 1]);
            return node;
        }

        private static ConfigNode With(ConfigNode parent, params ConfigNode[] children)
        {
            foreach (ConfigNode child in children) parent.AddNode(child);
            return parent;
        }

        private static ConfigNode Swatch(string name, string colour) => Node("PRESET_SWATCH", "Name", name, "Color", colour);

        private static TechnicolorLibrary Library() => new TechnicolorLibrary(
            new[] { With(new ConfigNode("TECHNICOLOR_SWATCHES"),
                With(Node("PRESET_SWATCH", "Name", "gold", "Color", ".9, .7, .1, 1.0", "Metalness", "1", "Smoothness", "0.8",
                    "MetalBlend", "0.5", "SmoothBlend", "0.25")),
                Swatch("white", ".9, .9, .9, 1.0"), Swatch("black", ".1, .1, .1, 1.0"), Swatch("red", ".9, .1, .1, 1.0"),
                Swatch("intensePurple", ".5, 0, .9, 1.0"), Swatch("intenseYellow", ".9, .9, 0, 1.0"),
                Swatch("intenseCyan", ".1, .9, .9, 1.0"), Swatch("intenseRed", ".9, 0, 0, 1.0"),
                Swatch("intenseGreen", ".1, .9, .1, 1.0"), Swatch("intenseBlue", ".1, 0, .9, 1.0"),
                Swatch("white", "0.0, 0, 0, 1.0"), Node("PRESET_SWATCH", "Name", "colourless")) },
            new[] { With(new ConfigNode("TECHNICOLOR_ZONES"),
                // As Technicolor 1.3's own file writes the defaults, and as the mod reads them.
                Node("EDITOR_COLOR_ZONE", "Name", "main", "DefaultPrimarySwatch", "red"),
                Node("EDITOR_COLOR_ZONE", "Name", "details", "DefaultPrimarySwatchName", "red", "DefaultSecondarySwatchName", "gone"),
                Node("EDITOR_COLOR_ZONE", "Name", "shrouds")) });

        private static ConfigNode Zone(string name, string primary, string secondary, params string[] meshes)
        {
            ConfigNode zone = Node("COLORZONE", "name", name, "swatchPrimary", primary, "swatchSecondary", secondary);
            foreach (string mesh in meshes) zone.AddValue("transform", mesh);
            return zone;
        }

        private static ConfigNode Saved(string name, string primary, string secondary)
            => Node("COLORZONE_DATA", "Name", name, "PrimarySwatch", primary, "SecondarySwatch", secondary);

        private static ConfigNode Module(params ConfigNode[] zones)
            => With(Node("MODULE", "name", "ModuleTechnicolor"), zones);

        private static string Look(ConfigNode config, ConfigNode saved)
            => TechnicolorPaint.KeyOf(TechnicolorPaint.Zones(config, saved, Library()));

        [Fact]
        public void AZoneWearsTheSavedColours_ElseTheOnesOfThePartsConfig()
        {
            ConfigNode config = Module(Zone("main", "white", "black"), Zone("details", "gold", "gold"));
            Assert.Equal("tc;main=red/gold;details=gold/gold",
                Look(config, Module(Saved("main", "red", "gold"), Saved("a zone the part lost", "red", "red"))));
            // Recorded before the mod was installed.
            Assert.Equal("tc;main=white/black;details=gold/gold", Look(config, null));
        }

        [Fact]
        public void NamesTheInstallDoesNotHave_AreReadAsTheModReadsThem()
        {
            // A config's unknown colour: the zone's default. "White" is not "white".
            Assert.Equal("tc;details=red/default", Look(Module(Zone("details", "White", "nope")), null));
            Assert.Equal("tc;main=default/black", Look(Module(Zone("main", "nope", "black")), null));
            // A saved one: the plain white, never the config's or the zone's.
            Assert.Equal("tc;details=default/default",
                Look(Module(Zone("details", "gold", "gold")), Module(Saved("details", "nope", null))));
            // An unknown zone is left out; a part without any zone is one zone.
            Assert.Equal("tc;main=white/white", Look(Module(Zone("shroud", "red", "red"), Zone("main", "white", "white")), null));
            Assert.Equal("tc;main=default/default", Look(Module(Zone("shroud", "red", "red")), null));
            Assert.Equal("tc;main=red/red", Look(Module(), Module(Saved("main", "red", "red"))));
        }

        [Fact]
        public void AMeshShowsTheLastZoneThatPaintsIt()
        {
            List<TechnicolorZone> zones = TechnicolorPaint.Zones(Module(
                Zone("main", "white", "white", "Dish", "Body"), Zone("details", "red", "red", "Dish")), null, Library());
            string At(string mesh) => TechnicolorPaint.ZoneOf(zones, mesh)?.Name;
            Assert.Equal(new[] { "details", "main", null, null }, new[] { At("Dish"), At("Body"), At("body"), At("Other") });

            // A zone without meshes paints them all, over what stands before it.
            zones = TechnicolorPaint.Zones(Module(Zone("details", "red", "red", "Dish"), Zone("main", "white", "white")),
                null, Library());
            Assert.Equal(new[] { "main", "main" }, new[] { At("Dish"), At("Other") });

            // One name twice: the later zone, at the first one's place.
            zones = TechnicolorPaint.Zones(Module(Zone("main", "white", "white", "A"), Zone("details", "red", "red", "B"),
                Zone("main", "black", "black", "B")), null, Library());
            Assert.Equal("tc;main=black/black;details=red/red", TechnicolorPaint.KeyOf(zones));
            Assert.Equal(new[] { null, "details" }, new[] { At("A"), At("B") });
        }

        [Fact]
        public void AColourKeepsItsValues_AndTheModsOwnWhereTheConfigIsSilent()
        {
            TechnicolorSwatch gold = Library().Swatch("gold"), red = Library().Swatch("red"), plain = Library().Swatch("nope");
            Assert.Equal(new[] { 1f, 0.8f, 0.5f, 0.25f }, new[] { gold.Metalness, gold.Smoothness, gold.MetalBlend, gold.SmoothBlend });
            Assert.Equal(new[] { 0f, 0.2f, 1f, 1f }, new[] { red.Metalness, red.Smoothness, red.MetalBlend, red.SmoothBlend });
            Assert.Equal(Color.white, plain.Colour);
            // The first of two with one name stands, and one without a colour is dropped.
            Assert.Equal(0.9f, Library().Swatch("white").Colour.r);
            Assert.False(Library().HasSwatch("colourless"));
        }

        [Theory]
        [InlineData(".5, 0, 1, 0.25", 0.5f, 0f, 1f, 0.25f)]
        [InlineData("0.5,0.25,1", 0.5f, 0.25f, 1f, 1f)]
        [InlineData("255, 0, 51, 255", 1f, 0f, 0.2f, 1f)]
        [InlineData("255, 0, 51", 1f, 0f, 0.2f, 1f)]
        // The first number decides: a whole one makes them all 0 to 255, and "0.5" is then no number.
        [InlineData("0, 0.5, 255, 255", 0f, 0f, 1f, 1f)]
        [InlineData("1, 1, 1, 1", 1f / 255f, 1f / 255f, 1f / 255f, 1f / 255f)]
        // The mod drops what it reads from a hex text.
        [InlineData("#00FF00", 1f, 0f, 1f, 1f)]
        [InlineData("green", 0f, 1f, 0f, 1f)]
        [InlineData("noColour", 1f, 0f, 1f, 1f)]
        [InlineData("1.5, 0, 0, 1", 1f, 0f, 1f, 1f)]
        [InlineData("0.5, 0.5", 1f, 0f, 1f, 1f)]
        public void AColourIsReadAsTheModReadsIt(string text, float r, float g, float b, float a)
        {
            Assert.True(TechnicolorLibrary.TryParseColour(text, out Color colour));
            Assert.Equal(new[] { r, g, b, a }, new[] { colour.r, colour.g, colour.b, colour.a });
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(",")]
        public void AColourTheModThrowsOnIsDropped(string text)
            => Assert.False(TechnicolorLibrary.TryParseColour(text, out _));

        // ----- the sweep's painted cases -----

        private static ConfigNode Part(params ConfigNode[] modules) => With(new ConfigNode("PART"), modules);

        private static PartParitySkinOption Loud(ConfigNode partConfig, TechnicolorLibrary palette)
            => PartParityPaintRules.EnumerateOptions(partConfig, 1, set => true, palette).SingleOrDefault();

        [Fact]
        public void ThePaintedCase_WearsAnotherPairOfColoursInEachZone_AndIsReadBack()
        {
            ConfigNode config = Part(Node("MODULE", "name", "ModuleLight"),
                Module(Zone("main", "white", "black", "A"), Zone("shroud", "red", "red"), Zone("details", "red", "red", "B")));
            PartParitySkinOption o = Loud(config, Library());
            Assert.Equal(new[] { "main=intensePurple/intenseYellow", "details=intenseCyan/intenseRed" },
                o.Paint.Select(f => f.Key + "=" + f.Value));
            Assert.Null(o.PaintedVariant);
            // Without the mod, or without its own palette, there is nothing to author.
            Assert.Null(Loud(config, null));
            Assert.Null(Loud(config, new TechnicolorLibrary(new ConfigNode[0], new ConfigNode[0])));
            Assert.Null(Loud(Part(Node("MODULE", "name", "ModuleLight")), Library()));

            // The part as it comes has one zone saved and one not.
            ConfigNode part = Part(Node("MODULE", "name", "ModuleLight"), Module(Saved("main", "white", "black")));
            PartParitySkinProof proof = PartParitySkinRules.NewProof(o, null, null);
            Assert.NotEqual(PartParityPaintRules.Label, PartParitySkinRules.SnapshotSkin(part, proof));
            Assert.False(PartParityPaintRules.Author(Part(Node("MODULE", "name", "ModuleLight")), o));
            Assert.True(PartParityPaintRules.Author(part, o));
            Assert.Equal(PartParityPaintRules.Label, PartParitySkinRules.SnapshotSkin(part, proof));
            ConfigNode module = part.GetNodes("MODULE")[1];
            Assert.Equal(2, module.GetNodes("COLORZONE_DATA").Length);

            // What the ghost builder reads from that part is what the proof asks of the ghost.
            string look = TechnicolorPaint.KeyOf(TechnicolorPaint.Zones(config.GetNodes("MODULE")[1], module, Library()));
            Assert.Equal(PartParityPaintRules.Label,
                PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin { technicolor = look }));
            string swapped = "tc;main=intenseCyan/intenseRed;details=intensePurple/intenseYellow";
            Assert.Equal(swapped, PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin { technicolor = swapped }));
            Assert.Null(PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin()));
        }

        private sealed class LiveSwatch { public readonly string Name; public LiveSwatch(string name) { Name = name; } }

        private sealed class LiveZoneData
        {
            public LiveSwatch PrimarySwatch => new LiveSwatch("red");
            public LiveSwatch SecondarySwatch => new LiveSwatch("gold");
        }

        private sealed class LiveModule
        {
            public readonly Dictionary<string, LiveZoneData> ZoneData
                = new Dictionary<string, LiveZoneData> { { "main", new LiveZoneData() } };
        }

        [Fact]
        public void TheLivePartsColours_AreReadFromTheModsZones()
        {
            Assert.Equal("red/gold", PartParityPaintRules.LiveZone(new LiveModule(), "main"));
            Assert.Null(PartParityPaintRules.LiveZone(new LiveModule(), "details"));
            Assert.Null(PartParityPaintRules.LiveZone(null, "main"));
        }
    }
}
