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
    /// offers (packs list the paintable one last) and the last stock variant that names a skin, in three
    /// colours no pack uses, so a ghost in the default look cannot match.
    /// </summary>
    internal static class PartParityPaintRules
    {
        internal const string SkinLabel = "paint";
        internal const string Label = "loud";

        /// <summary>Magenta, green and blue: red, green, blue, specular, metallic, detail of the main, second
        /// and detail colour, as the mod saves them.</summary>
        internal const string Colours = "1,0,1,0.5,0,1;0,1,0,0.5,0,1;0,0,1,0.5,0,1";

        internal static bool Paints(string moduleName)
            => moduleName == TexturesUnlimitedPaint.SwitchModule || moduleName == TexturesUnlimitedPaint.VariantModule;

        /// <summary>What the painted case saves on a part; empty when no module of it can be painted.
        /// <paramref name="variant"/> is the variant the case flies: a <c>TUPartVariant</c> keeps its colours
        /// only on the variant they were saved for.</summary>
        internal static List<PartParityPaintField> FieldsOf(ConfigNode partConfig, string variant)
        {
            var fields = new List<PartParityPaintField>();
            List<ConfigNode> switches = PartParitySkinRules.ModuleNodes(partConfig, TexturesUnlimitedPaint.SwitchModule);
            for (int i = 0; i < switches.Count; i++)
            {
                string set = LastSet(switches[i]);
                if (set == null) continue;
                Add(fields, TexturesUnlimitedPaint.SwitchModule, i, TexturesUnlimitedPaint.SwitchSetKey, set);
                Add(fields, TexturesUnlimitedPaint.SwitchModule, i, TexturesUnlimitedPaint.ColoursKey, Colours);
            }
            if (variant == null) return fields;
            int variants = PartParitySkinRules.ModuleNodes(partConfig, TexturesUnlimitedPaint.VariantModule).Count;
            for (int i = 0; i < variants; i++)
            {
                Add(fields, TexturesUnlimitedPaint.VariantModule, i, TexturesUnlimitedPaint.VariantNameKey, variant);
                Add(fields, TexturesUnlimitedPaint.VariantModule, i, TexturesUnlimitedPaint.ColoursKey, Colours);
            }
            return fields;
        }

        // The mod lists named sets first, then the ones written out in the module.
        private static string LastSet(ConfigNode module)
        {
            ConfigNode[] own = module.GetNodes("KSP_TEXTURE_SET");
            if (own.Length > 0) return own[own.Length - 1].GetValue("name");
            string[] named = module.GetValues("textureSet");
            return named.Length > 0 ? named[named.Length - 1] : null;
        }

        /// <summary>The last VARIANT of a part with a <c>TUPartVariant</c> that names a texture set; null when
        /// there is none.</summary>
        internal static string PaintedVariantOf(ConfigNode partConfig)
        {
            if (PartParitySkinRules.ModuleNodes(partConfig, TexturesUnlimitedPaint.VariantModule).Count == 0) return null;
            string last = null;
            foreach (ConfigNode module in PartParitySkinRules.ModuleNodes(partConfig, PartParityCaseRules.VariantModuleName))
                foreach (ConfigNode v in module.GetNodes("VARIANT"))
                    foreach (ConfigNode info in v.GetNodes("EXTRA_INFO"))
                        foreach (ConfigNode.Value value in info.values)
                            if (value.name.StartsWith("textureSet", StringComparison.Ordinal)) last = v.GetValue("name");
            return last;
        }

        private static void Add(List<PartParityPaintField> fields, string module, int occurrence, string key, string value)
            => fields.Add(new PartParityPaintField { Module = module, Occurrence = occurrence, Key = key, Value = value });

        /// <summary>The painted case of a part, or none.</summary>
        internal static List<PartParitySkinOption> EnumerateOptions(ConfigNode partConfig, int ordinal)
        {
            var options = new List<PartParitySkinOption>();
            string variant = PaintedVariantOf(partConfig);
            List<PartParityPaintField> fields = FieldsOf(partConfig, variant);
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

        // The mod writes the colours out again with its own number format.
        private static bool Same(string wanted, string got)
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
