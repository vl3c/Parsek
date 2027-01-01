using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>One shape of a procedural part, or one length of a tank the player lengthens
    /// (<see cref="GhostConfigurableTank"/>, kind None): what the player's own edits would have saved on it.</summary>
    internal sealed class PartParityShapeCase
    {
        /// <summary>The skin label after <c>shape=</c>.</summary>
        internal string Label;

        internal ProceduralPartKind Kind;

        /// <summary>The module of a part that is resized and not reshaped (then <see cref="Kind"/> is
        /// None); null when the kind names the module.</summary>
        internal string ResizeModule;

        internal string Module => ResizeModule ?? PartParityShapeRules.ModuleOf(Kind);

        /// <summary>The module the part config must also have (a tank's shape module, the booster's bell
        /// module); null when the kind's own module is enough.</summary>
        internal string NeedsModule;

        /// <summary><c>module.field=value</c> per authored field.</summary>
        internal string[] Fields;

        /// <summary>The shape's largest dimension in metres, for the spacing of a wave.</summary>
        internal double SizeMeters;
    }

    /// <summary>
    /// The pure rules of the <c>skins=shaped</c> cases: which shapes of a procedural part
    /// (<see cref="ProceduralPartShape"/>) and sizes of a test weight (<see cref="GhostTestWeightSize"/>) the sweep photographs, how one is written into the authored PART
    /// node, and how it is read back from the live part and from the snapshot. No shape here is a part's
    /// default, so a ghost drawn from the plain prefab cannot match.
    /// </summary>
    internal static class PartParityShapeRules
    {
        internal const string SkinLabel = "shape";

        private const string Tank = ProceduralPartShape.PartModuleName;
        private const string Booster = ProceduralPartShape.BoosterModuleName;
        private const string Shield = ProceduralPartShape.HeatShieldModuleName;
        private const string Base = ProceduralPartShape.FairingBaseModuleName;
        private const string Side = ProceduralPartShape.FairingSideModuleName;
        private const string Wing = ProceduralPartShape.WingModuleName;
        private const string Shroud = ProceduralPartShape.ShroudModuleName;
        private const string Ring = ProceduralPartShape.DecouplerSizeModuleName;
        private const string Hull = ProceduralPartShape.HullModuleName;
        private const string Prefix = ProceduralPartShape.ShapeModulePrefix;
        private const string LongTank = GhostConfigurableTank.ModuleName;

        private const string MirrorKey = "mirrorTexturing";

        // The booster works its bell's size out of its thrust (sqrt(thrust / 500), the thrust at most
        // 500 * attachedEndSize^2), and a fairing petal whose hinge is off never opens.
        internal static readonly PartParityShapeCase[] All =
        {
            TankCase("cylinder", "Cylinder", 4.5, Tank + ".textureSet=Saturn", "diameter=2", "length=4.5"),
            TankCase("cone", "Cone", 3.0, Tank + ".capTextureIndex=1", "topDiameter=0.8", "bottomDiameter=2.2", "length=3"),
            TankCase("pill", "Pill", 2.5, null, "diameter=2", "length=2.5", "fillet=0.8"),
            TankCase("smooth-cone", "BezierCone", 2.5, null, "selectedShape=Round2", "topDiameter=0.7", "bottomDiameter=2.2", "length=2.5"),
            TankCase("polygon", "Polygon", 2.5, null, "cornerCount=6", "diameter=2", "length=2.5"),
            TankCase("hollow-cylinder", "HollowCylinder", 2.5, null, "innerDiameter=1.4", "outerDiameter=2.4", "length=2"),
            TankCase("hollow-cone", "HollowCone", 2.5, null, "topInnerDiameter=0.6", "topOuterDiameter=1.2",
                "bottomInnerDiameter=1.6", "bottomOuterDiameter=2.4", "length=2"),
            TankCase("hollow-pill", "HollowPill", 2.5, null, "innerDiameter=1.2", "outerDiameter=2.4", "length=2", "fillet=0.3"),
            TankCase("truss", "HollowTruss", 3.0, null, "topDiameter=1.2", "bottomDiameter=2.2", "length=3", "rodDiameter=0.1", "nbRods=8"),
            // Procedural Parts' own textures give way to the paint; offered only with Textures Unlimited.
            Case("painted-cone", ProceduralPartKind.ProceduralPart, Prefix + "Cone", 3.0,
                Tank + "." + ProceduralPartShape.LegacyTexturesKey + "=False",
                TexturesUnlimitedPaint.SwitchModule + "." + TexturesUnlimitedPaint.ColoursKey + "=" + PartParityPaintRules.Colours,
                Prefix + "Cone.topDiameter=0.8", Prefix + "Cone.bottomDiameter=2.2", Prefix + "Cone.length=3"),
            Case("vacuum-bell", ProceduralPartKind.ProceduralPart, Booster, 6.0,
                Prefix + "Cylinder.diameter=1.5", Prefix + "Cylinder.length=5",
                Booster + ".selectedBellName=Vacuum", Booster + ".attachedEndSize=1.5", Booster + ".thrust=980", Booster + ".bellScale=1.4", Booster + ".thrustDeflection=8"),
            Case("shield", ProceduralPartKind.ProceduralPart, Shield, 3.0,
                Prefix + "BezierCone.topDiameter=3", Prefix + "BezierCone.length=0.4"),
            Case("wide", ProceduralPartKind.FairingBase, null, 6.0, Base + ".baseSize=3"),
            Case("narrow", ProceduralPartKind.FairingBase, null, 2.0, Base + ".baseSize=0.7"),
            Case("half-shell", ProceduralPartKind.FairingSide, null, 9.0,
                Side + ".usePreset=False", Side + ".numSideParts=2", Side + ".numSegs=12", Side + ".baseRad=1.25",
                Side + ".maxRad=2", Side + ".hingeEnabled=True", Side + ".cylStart=1.5", Side + ".cylEnd=4", Side + ".inlineHeight=0"),
            Case("third-interstage", ProceduralPartKind.FairingSide, null, 6.0,
                Side + ".usePreset=False", Side + ".numSideParts=3", Side + ".numSegs=8", Side + ".baseRad=1.25",
                Side + ".maxRad=1.6", Side + ".hingeEnabled=True", Side + ".topRad=0.6", Side + ".cylStart=1", Side + ".cylEnd=3", Side + ".inlineHeight=4.5"),
            WingCase("swept", 7.0, MirrorKey + "=False", "sharedBaseLength=6", "sharedBaseWidthRoot=4", "sharedBaseWidthTip=1.5",
                "sharedBaseOffsetTip=2", "sharedBaseThicknessRoot=0.4", "sharedBaseThicknessTip=0.15",
                "sharedEdgeTypeLeading=2", "sharedEdgeTypeTrailing=3"),
            WingCase("mirrored-coloured", 4.0, MirrorKey + "=True", "sharedBaseLength=3", "sharedBaseWidthRoot=1.2", "sharedBaseWidthTip=0.8",
                "sharedEdgeTypeLeading=3", "sharedEdgeTypeTrailing=2", "sharedEdgeWidthTrailingRoot=0.6",
                "sharedMaterialST=2", "sharedColorSTOpacity=1", "sharedColorSTHue=0.6", "sharedColorSTSaturation=1", "sharedColorSTBrightness=0.9",
                "sharedColorSBOpacity=1", "sharedColorSBHue=0.05", "sharedColorSBSaturation=1", "sharedColorSBBrightness=0.9"),
            WeightCase("wide-low", 5.0, 5.0, 0.5),
            WeightCase("narrow-tall", 9.0, 1.25, 2.5),
            // Decoupler Shroud. The mod works the shell count out of segmentIndex (0 = one that stays).
            Case("shroud-shells", ProceduralPartKind.DecouplerShroud, Shroud, 3.0, ShroudFields(
                "topWidth=1.25", "botWidth=2.5", "height=2", "segmentIndex=2", "segments=3", "textureName=Striped")),
            Case("shroud-flag", ProceduralPartKind.DecouplerShroud, Shroud, 3.0, ShroudFields(
                "topWidth=2.5", "botWidth=2.5", "height=2.5", "vertOffset=0.2", "thickness=0.2", "segmentIndex=0",
                "segments=1", "textureName=LogoHawk7", "shroudFlagURL=Squad/Flags/default")),
            Case("wide-ring", ProceduralPartKind.DecouplerShroud, Ring, 4.0, With(Ring + ".diameter=3.75", ShroudFields(
                "topWidth=3.75", "botWidth=3.75", "height=1", "segmentIndex=1", "segments=2", "textureName=Orange"))),
            // The recolour of a shroud texture, offered only with Textures Unlimited: its colours sit in the
            // first texture switch of the part.
            Case("painted-shroud", ProceduralPartKind.DecouplerShroud, Ring, 3.0, With(Ring + ".diameter=2.5", With(
                TexturesUnlimitedPaint.SwitchModule + "." + TexturesUnlimitedPaint.ColoursKey + "=" + PartParityPaintRules.Colours,
                ShroudFields("topWidth=2.5", "botWidth=2.5", "height=2", "segmentIndex=1", "segments=2",
                    "textureName=Striped", "turdRecolor=True")))),
            // Procedural Parts' decoupler has the two pill shapes and no other. A length of 1 m keeps its top
            // node where the part config has it: on a part loaded from a save the mod hangs the shroud on that
            // node before Procedural Parts moves it, so a shorter one floats on the live part.
            Case("pill-shroud", ProceduralPartKind.ProceduralPart, Shroud, 3.0, With(Prefix + "Pill.diameter=2.5",
                With(Prefix + "Pill.length=1", ShroudFields(
                    "topWidth=1.5", "botWidth=2.5", "height=1.5", "segmentIndex=1", "segments=2", "textureName=Saturn")))),
            // Sunk Works Maritime's boat hull.
            HullCase("pointed-hull", 11.0, "hullLength=8", "beam=2.4", "hullDepth=1.2", "chineRadius=0.3", "sideFlare=20",
                "bowLength=3", "bowRake=1.5", "sternTaperLength=2", "aftRunLength=2", "aftRise=0.5", "railingsEnabled=False"),
            HullCase("round-hull", 20.0, "hullLength=18", "beam=6", "hullDepth=2.5", "roundedBow=True", "bowLength=4", "bowRake=0.5",
                "sternTaperLength=3", "sternBeamRatio=0.5", "railingHeight=0.8", "transomRailing=False", "portRailings=False"),
            // KIU Pack's adjustable tanks. An odd number: three segments below the body, two above.
            new PartParityShapeCase
            {
                Label = "longer-tank", ResizeModule = LongTank, SizeMeters = 32.0,
                Fields = new[] { LongTank + "." + GhostConfigurableTank.SegmentsKey + "=5" },
            },
        };

        // Without autoDetectSize the mod keeps the sizes as authored.
        private static string[] ShroudFields(params string[] fields)
        {
            var all = new List<string> { Shroud + ".shroudEnabled=True", Shroud + ".autoDetectSize=False" };
            foreach (string f in fields) all.Add(Shroud + "." + f);
            return all.ToArray();
        }

        private static string[] With(string first, string[] rest)
        {
            var all = new List<string> { first };
            all.AddRange(rest);
            return all.ToArray();
        }

        private static PartParityShapeCase Case(string label, ProceduralPartKind kind, string needs, double size, params string[] fields)
            => new PartParityShapeCase { Label = label, Kind = kind, NeedsModule = needs, SizeMeters = size, Fields = fields };

        private static PartParityShapeCase TankCase(string label, string shape, double size, string tankField, params string[] fields)
        {
            var all = new List<string>();
            if (tankField != null) all.Add(tankField);
            foreach (string f in fields) all.Add(Prefix + shape + "." + f);
            return Case(label, ProceduralPartKind.ProceduralPart, Prefix + shape, size, all.ToArray());
        }

        // Without isSetToDefaultValues the wing's first start writes its defaults over the saved fields.
        private static PartParityShapeCase WingCase(string label, double size, params string[] fields)
        {
            var all = new List<string> { Wing + ".isSetToDefaultValues=True" };
            foreach (string f in fields) all.Add(Wing + "." + f);
            return Case(label, ProceduralPartKind.Wing, null, size, all.ToArray());
        }

        private static PartParityShapeCase HullCase(string label, double size, params string[] fields)
            => Case(label, ProceduralPartKind.BoatHull, null, size, Array.ConvertAll(fields, f => Hull + "." + f));

        private static PartParityShapeCase WeightCase(string label, double size, double diameter, double height)
            => new PartParityShapeCase
            {
                Label = label, ResizeModule = GhostTestWeightSize.ModuleName, SizeMeters = size,
                Fields = new[]
                {
                    GhostTestWeightSize.ModuleName + "." + GhostTestWeightSize.DiameterKey + "=" + diameter.ToString("R", CultureInfo.InvariantCulture),
                    GhostTestWeightSize.ModuleName + "." + GhostTestWeightSize.HeightKey + "=" + height.ToString("R", CultureInfo.InvariantCulture),
                },
            };

        /// <summary>The live member a saved key is read back from: the wing saves its plain field
        /// <c>isMirrored</c> under another name.</summary>
        internal static string LiveMember(string savedKey) => savedKey == MirrorKey ? "isMirrored" : savedKey;

        /// <summary>The shapes a part offers: its config has every module the shape writes to. The heat shield
        /// and the booster each take their own case and leave out the tank ones that would only repeat it.</summary>
        internal static List<PartParityShapeCase> CasesOf(ConfigNode partConfig)
        {
            var cases = new List<PartParityShapeCase>();
            ProceduralPartKind kind = ProceduralPartShape.KindOf(partConfig);
            if (kind == ProceduralPartKind.None)
            {
                foreach (PartParityShapeCase c in All)
                    if (c.ResizeModule != null && GhostPartScale.FindModule(partConfig, c.ResizeModule) != null) cases.Add(c);
                return cases;
            }
            bool shield = GhostPartScale.FindModule(partConfig, Shield) != null;
            foreach (PartParityShapeCase c in All)
            {
                if (c.Kind != kind) continue;
                if (shield && c.NeedsModule != Shield) continue;
                if (c.NeedsModule != null && GhostPartScale.FindModule(partConfig, c.NeedsModule) == null) continue;
                if (HasEveryModule(partConfig, c)) cases.Add(c);
            }
            return cases;
        }

        private static bool HasEveryModule(ConfigNode partConfig, PartParityShapeCase c)
        {
            foreach (string f in c.Fields)
            {
                Split(f, out string module, out _, out _);
                if (GhostPartScale.FindModule(partConfig, module) == null) return false;
                if (module == Shroud && !KeepsShroudModule(partConfig)) return false;
            }
            return true;
        }

        /// <summary>Decoupler Shroud's patch gives its module to every part with a ModuleDecouple, and the
        /// module takes itself off when the part starts without one of these two nodes
        /// (<c>destroyShroudIfNoTopNode</c>, 0.9.2): a radial decoupler never has a shroud.</summary>
        private static bool KeepsShroudModule(ConfigNode partConfig)
        {
            if (partConfig.HasValue("node_stack_top") || partConfig.HasValue("node_stack_InnerNode")) return true;
            foreach (ConfigNode node in partConfig.GetNodes("NODE"))
            {
                string id = node.GetValue("name");
                if (id == "top" || id == "InnerNode") return true;
            }
            return false;
        }

        internal static List<PartParitySkinOption> EnumerateOptions(ConfigNode partConfig, int firstOrdinal)
        {
            var options = new List<PartParitySkinOption>();
            foreach (PartParityShapeCase c in CasesOf(partConfig))
                options.Add(new PartParitySkinOption
                {
                    Module = c.Module, Value = c.Label, Shape = c,
                    Skin = SkinLabel + PartParitySkinRules.B9SkinSeparator + c.Label, Ordinal = firstOrdinal + options.Count,
                });
            return options;
        }

        /// <summary>Whether a proof's module is one a shape or size case is written into.</summary>
        internal static bool IsShapeModule(string module)
            => module == GhostTestWeightSize.ModuleName || module == LongTank || ProceduralPartShape.KindOfModule(module) != ProceduralPartKind.None;

        internal static string ModuleOf(ProceduralPartKind kind)
            => kind == ProceduralPartKind.ProceduralPart ? Tank
                : kind == ProceduralPartKind.FairingBase ? Base
                : kind == ProceduralPartKind.FairingSide ? Side
                : kind == ProceduralPartKind.Wing ? Wing
                : kind == ProceduralPartKind.DecouplerShroud ? Shroud
                : kind == ProceduralPartKind.BoatHull ? Hull : null;

        /// <summary>
        /// Writes a shape option into the authored PART node, and for a tank the name its shape goes by in
        /// <paramref name="partConfig"/>. False, with nothing written, for any other option and when the node
        /// lacks a module the shape names.
        /// </summary>
        internal static bool Author(ConfigNode partNode, ConfigNode partConfig, PartParitySkinOption option)
        {
            if (partNode == null || option?.Shape == null) return false;
            foreach (string f in option.Shape.Fields)
            {
                Split(f, out string module, out _, out _);
                if (GhostPartScale.FindModule(partNode, module) == null) return false;
            }
            foreach (string f in option.Shape.Fields)
            {
                Split(f, out string module, out string key, out string value);
                GhostPartScale.FindModule(partNode, module).SetValue(key, value, true);
                if (!module.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                string name = GhostPartScale.FindModule(partConfig, module)?.GetValue("displayName");
                if (!string.IsNullOrEmpty(name))
                    GhostPartScale.FindModule(partNode, Tank).SetValue(ProceduralPartShape.ShapeNameKey, name, true);
            }
            return true;
        }

        /// <summary>The proof's value: the requested label when every field of that shape reads back as
        /// authored through <paramref name="read"/> (module, field), else the first one that differs.</summary>
        internal static string ReadBack(string module, string label, Func<string, string, string> read)
        {
            foreach (PartParityShapeCase c in All)
            {
                if (c.Label != label || c.Module != module) continue;
                foreach (string f in c.Fields)
                {
                    Split(f, out string m, out string key, out string value);
                    string got = read(m, key);
                    if (!Same(value, got)) return m + "." + key + "=" + (got ?? "null");
                }
                return label;
            }
            return null;
        }

        private static bool Same(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            if (a == PartParityPaintRules.Colours) return PartParityPaintRules.Same(a, b);
            return double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out double y) && Math.Abs(x - y) < 1e-3;
        }

        private static void Split(string field, out string module, out string key, out string value)
        {
            int dot = field.IndexOf('.'), eq = field.IndexOf('=');
            module = field.Substring(0, dot);
            key = field.Substring(dot + 1, eq - dot - 1);
            value = field.Substring(eq + 1);
        }
    }
}
