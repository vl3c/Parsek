using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>One value the painted case writes into one module of the part.</summary>
    internal sealed class PartParityPaintField
    {
        internal string Module;

        /// <summary>The module's position among the part's modules of its name.</summary>
        internal int Occurrence;
        internal string Key;
        internal string Value;
    }

    /// <summary>
    /// The pure rules of the <c>skins=painted</c> cases (<see cref="TexturesUnlimitedPaint"/>): which parts
    /// have one, what a player's repaint would have saved on it, and how that is read back from the live
    /// part and from the snapshot. A part has one painted case: every texture switch on the last skin it
    /// offers (packs list the paintable one last) and the last stock variant that names a skin, in magenta,
    /// yellow and cyan. ReStock Recolour's own colours are red, green and blue, so a ghost that lost the
    /// player's colours cannot match either. Skins the install does not define are left out: a pack may
    /// name some that only another pack brings.
    /// </summary>
    internal static class PartParityPaintRules
    {
        internal const string SkinLabel = "paint";
        internal const string Label = "loud";

        /// <summary>Magenta, yellow and cyan: red, green, blue, specular, metallic, detail of the main, second
        /// and detail colour, as the mod saves them.</summary>
        internal const string Colours = "1,0,1,0.5,0,1;1,1,0,0.5,0,1;0,1,1,0.5,0,1";

        internal static bool Paints(string moduleName)
            => moduleName == TexturesUnlimitedPaint.SwitchModule || moduleName == TexturesUnlimitedPaint.VariantModule;

        /// <summary>What the painted case saves on a part; empty when no module of it can be painted.
        /// <paramref name="variant"/> is the variant the case flies: a <c>TUPartVariant</c> keeps its colours
        /// only on the variant they were saved for. <paramref name="defined"/> says whether the install has a
        /// texture set.</summary>
        internal static List<PartParityPaintField> FieldsOf(ConfigNode partConfig, string variant,
            Func<string, bool> defined)
        {
            var fields = new List<PartParityPaintField>();
            List<ConfigNode> switches = PartParitySkinRules.ModuleNodes(partConfig, TexturesUnlimitedPaint.SwitchModule);
            for (int i = 0; i < switches.Count; i++)
            {
                string set = LastSet(switches[i], defined);
                if (set == null) continue;
                Add(fields, TexturesUnlimitedPaint.SwitchModule, i, TexturesUnlimitedPaint.SwitchSetKey, set);
                Add(fields, TexturesUnlimitedPaint.SwitchModule, i, TexturesUnlimitedPaint.ColoursKey, Colours);
            }
            AddTankSwitch(partConfig, fields);
            if (variant == null) return fields;
            int variants = PartParitySkinRules.ModuleNodes(partConfig, TexturesUnlimitedPaint.VariantModule).Count;
            for (int i = 0; i < variants; i++)
            {
                Add(fields, TexturesUnlimitedPaint.VariantModule, i, TexturesUnlimitedPaint.VariantNameKey, variant);
                Add(fields, TexturesUnlimitedPaint.VariantModule, i, TexturesUnlimitedPaint.ColoursKey, Colours);
            }
            return fields;
        }

        // Procedural Parts draws its own textures over the paint of a part saved without this switch.
        private static void AddTankSwitch(ConfigNode partConfig, List<PartParityPaintField> fields)
        {
            if (fields.Count > 0 && GhostPartScale.FindModule(partConfig, ProceduralPartShape.PartModuleName) != null)
                Add(fields, ProceduralPartShape.PartModuleName, 0, ProceduralPartShape.LegacyTexturesKey, "False");
        }

        // The mod lists named sets first, then the ones written out in the module. One undefined name stops
        // the whole module (TexturesUnlimitedPaint.SetOfSwitch).
        private static string LastSet(ConfigNode module, Func<string, bool> defined)
        {
            string[] named = module.GetValues("textureSet");
            foreach (string name in named)
                if (!defined(name)) return null;
            ConfigNode[] own = module.GetNodes("KSP_TEXTURE_SET");
            if (own.Length > 0) return own[own.Length - 1].GetValue("name");
            return named.Length > 0 ? named[named.Length - 1] : null;
        }

        /// <summary>The last VARIANT of a part with a <c>TUPartVariant</c> that names a texture set the
        /// install has; null when there is none.</summary>
        internal static string PaintedVariantOf(ConfigNode partConfig, Func<string, bool> defined)
        {
            if (PartParitySkinRules.ModuleNodes(partConfig, TexturesUnlimitedPaint.VariantModule).Count == 0) return null;
            string last = null;
            foreach (ConfigNode module in PartParitySkinRules.ModuleNodes(partConfig, PartParityCaseRules.VariantModuleName))
                foreach (ConfigNode v in module.GetNodes("VARIANT"))
                    foreach (ConfigNode info in v.GetNodes("EXTRA_INFO"))
                        foreach (ConfigNode.Value value in info.values)
                            if (value.name.StartsWith("textureSet", StringComparison.Ordinal) && defined(value.value)) last = v.GetValue("name");
            return last;
        }

        private static void Add(List<PartParityPaintField> fields, string module, int occurrence, string key, string value)
            => fields.Add(new PartParityPaintField { Module = module, Occurrence = occurrence, Key = key, Value = value });

        /// <summary>The painted case of a part, or none.</summary>
        internal static List<PartParitySkinOption> EnumerateOptions(ConfigNode partConfig, int ordinal,
            Func<string, bool> defined)
        {
            var options = new List<PartParitySkinOption>();
            string variant = PaintedVariantOf(partConfig, defined);
            List<PartParityPaintField> fields = FieldsOf(partConfig, variant, defined);
            if (fields.Count > 0)
                options.Add(new PartParitySkinOption
                {
                    Module = fields[0].Module, Value = Label, Paint = fields, PaintedVariant = variant,
                    Skin = SkinLabel + PartParitySkinRules.B9SkinSeparator + Label, Ordinal = ordinal,
                });
            return options;
        }

        /// <summary>Writes a paint option into the authored PART node. False, with nothing written, for any
        /// other option and when the node lacks a module it names.</summary>
        internal static bool Author(ConfigNode partNode, PartParitySkinOption option)
        {
            if (partNode == null || option?.Paint == null) return false;
            foreach (PartParityPaintField f in option.Paint)
                if (ProceduralPartShape.SavedModule(partNode, f.Module, f.Occurrence) == null) return false;
            foreach (PartParityPaintField f in option.Paint)
                ProceduralPartShape.SavedModule(partNode, f.Module, f.Occurrence).SetValue(f.Key, f.Value, true);
            return true;
        }

        /// <summary>The proof's value: <see cref="Label"/> when every value reads back as authored through
        /// <paramref name="read"/> (module, occurrence, key), else the first one that differs.</summary>
        internal static string ReadBack(IList<PartParityPaintField> fields, Func<string, int, string, string> read)
        {
            if (fields == null) return null;
            foreach (PartParityPaintField f in fields)
            {
                string got = read(f.Module, f.Occurrence, f.Key);
                if (!Same(f.Value, got))
                    return f.Module + "#" + f.Occurrence.ToString(CultureInfo.InvariantCulture) + "." + f.Key + "="
                        + (got ?? "null");
            }
            return Label;
        }

        /// <summary>The proof's value on the ghost: <see cref="Label"/> when the look it wears
        /// (<see cref="GhostAppliedSkin.paint"/>, null when the paint missed the ghost) holds every authored set
        /// and colour, else that look.</summary>
        internal static string GhostReads(IList<PartParityPaintField> fields, string look)
        {
            if (fields == null || look == null) return null;
            foreach (PartParityPaintField f in fields)
            {
                if (!Paints(f.Module)) continue;
                string label = (f.Module == TexturesUnlimitedPaint.SwitchModule ? ";set" : ";variantSet")
                    + f.Occurrence.ToString(CultureInfo.InvariantCulture) + "=";
                int at = look.IndexOf(label, StringComparison.Ordinal);
                int open = at < 0 ? -1 : look.IndexOf('[', at), close = open < 0 ? -1 : look.IndexOf(']', open);
                if (close < 0) return look;
                at += label.Length;
                if (f.Key == TexturesUnlimitedPaint.SwitchSetKey && f.Value != look.Substring(at, open - at)) return look;
                if (f.Key == TexturesUnlimitedPaint.ColoursKey && !Same(f.Value, look.Substring(open + 1, close - open - 1)))
                    return look;
            }
            return Label;
        }

        // The mod writes the colours out again with its own number format.
        internal static bool Same(string wanted, string got)
        {
            if (got == null) return false;
            if (wanted != Colours) return string.Equals(wanted, got, StringComparison.OrdinalIgnoreCase);
            string[] a = wanted.Split(',', ';'), b = got.Split(',', ';');
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (!double.TryParse(b[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
                    || Math.Abs(double.Parse(a[i], CultureInfo.InvariantCulture) - y) > 1e-3) return false;
            return true;
        }
    }
}
