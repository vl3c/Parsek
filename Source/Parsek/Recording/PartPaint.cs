using System;
using System.Collections.Generic;
using System.Text;

namespace Parsek
{
    /// <summary>One part module that saves a mod's paint, and the values that are the paint.</summary>
    internal sealed class PartPaintRow
    {
        internal string Mod;
        internal string Module;
        internal string[] Keys;

        /// <summary>The paint hangs on the stock variant too, which the mod can then change in flight.</summary>
        internal bool WithVariant;
    }

    /// <summary>
    /// The paint of one part as text, the payload of a <see cref="PartEventType.PartRepainted"/> event (it
    /// stands in the event's name field: the part itself is named by its pid). The text says which mod's
    /// paint it is and which values go into which of the part's saved modules, so a replay puts it on by
    /// writing the values into the part's snapshot and painting that. Another paint mod is another row.
    /// <para>Form: <c>mod|variant=name|module number key=value|...</c>, the special characters escaped.</para>
    /// </summary>
    internal static class PartPaint
    {
        internal const string TexturesUnlimited = "TexturesUnlimited";
        private const string VariantEntry = "variant";
        private const string VariantModule = "ModulePartVariants";
        private const string PartVariantKey = "moduleVariantName";
        private const string ModuleVariantKey = "selectedVariant";

        internal static readonly PartPaintRow[] Rows =
        {
            new PartPaintRow
            {
                Mod = TexturesUnlimited, Module = "KSPTextureSwitch",
                Keys = new[] { "currentTextureSet", "persistentData" },
            },
            new PartPaintRow
            {
                Mod = TexturesUnlimited, Module = "TUPartVariant",
                Keys = new[] { "variantName", "persistentData" }, WithVariant = true,
            },
        };

        internal static PartPaintRow RowOf(string moduleName)
        {
            foreach (PartPaintRow row in Rows)
                if (row.Module == moduleName) return row;
            return null;
        }

        /// <summary>The paint of a part from its modules in their order; null for a part without a paint
        /// module. <paramref name="read"/> gives a module's value by its number and key.</summary>
        internal static string TextOf(IList<string> moduleNames, Func<int, string, string> read, string variant)
        {
            StringBuilder text = null;
            var counts = new Dictionary<string, int>();
            bool withVariant = false;
            for (int m = 0; m < moduleNames.Count; m++)
            {
                PartPaintRow row = RowOf(moduleNames[m]);
                if (row == null) continue;
                counts.TryGetValue(row.Module, out int number);
                counts[row.Module] = number + 1;
                if (text == null) text = new StringBuilder(row.Mod);
                withVariant |= row.WithVariant;
                foreach (string key in row.Keys)
                    text.Append('|').Append(row.Module).Append(' ')
                        .Append(number.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(' ')
                        .Append(key).Append('=').Append(Escape(read(m, key)));
            }
            if (text == null) return null;
            if (withVariant && !string.IsNullOrEmpty(variant))
                text.Append('|').Append(VariantEntry).Append('=').Append(Escape(variant));
            return text.ToString();
        }

        /// <summary>The paint a saved PART node holds; null for one without a paint module.</summary>
        internal static string TextOf(ConfigNode partNode)
        {
            if (partNode == null) return null;
            ConfigNode[] modules = partNode.GetNodes("MODULE");
            var names = new List<string>(modules.Length);
            foreach (ConfigNode module in modules) names.Add(module.GetValue("name"));
            return TextOf(names, (m, key) => modules[m].GetValue(key), SavedVariant(partNode));
        }

        private static string SavedVariant(ConfigNode partNode)
        {
            foreach (ConfigNode module in partNode.GetNodes("MODULE"))
                if (module.GetValue("name") == VariantModule && !string.IsNullOrEmpty(module.GetValue(ModuleVariantKey)))
                    return module.GetValue(ModuleVariantKey);
            return partNode.GetValue(PartVariantKey);
        }

        /// <summary>Whether two texts are the same paint. A variant only one of them names says nothing.</summary>
        internal static bool Same(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.Ordinal)) return true;
            if (a == null || b == null) return false;
            string aRest = WithoutVariant(a, out string aVariant), bRest = WithoutVariant(b, out string bVariant);
            return aRest == bRest && (aVariant == null || bVariant == null || aVariant == bVariant);
        }

        // The variant stands last.
        private static string WithoutVariant(string text, out string variant)
        {
            int at = text.LastIndexOf("|" + VariantEntry + "=", StringComparison.Ordinal);
            variant = at < 0 ? null : text.Substring(at);
            return at < 0 ? text : text.Substring(0, at);
        }

        /// <summary>A copy of a saved PART node with the paint of <paramref name="text"/>; null when the text
        /// cannot be read or names no module the part has.</summary>
        internal static ConfigNode Painted(ConfigNode partNode, string text)
        {
            if (partNode == null || string.IsNullOrEmpty(text)) return null;
            string[] entries = text.Split('|');
            ConfigNode painted = partNode.CreateCopy();
            int written = 0;
            for (int i = 1; i < entries.Length; i++)
            {
                int equals = entries[i].IndexOf('=');
                if (equals < 0) return null;
                string value = Unescape(entries[i].Substring(equals + 1));
                string[] place = entries[i].Substring(0, equals).Split(' ');
                if (place.Length == 1 && place[0] == VariantEntry)
                {
                    painted.SetValue(PartVariantKey, value, true);
                    ModuleOf(painted, VariantModule, 0)?.SetValue(ModuleVariantKey, value, true);
                    continue;
                }
                if (place.Length != 3 || !int.TryParse(place[1], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out int number)) return null;
                // The text can come from a rival's file, whose craft was looked through before: nothing but paint.
                PartPaintRow row = RowOf(place[0]);
                ConfigNode module = row != null && Array.IndexOf(row.Keys, place[2]) >= 0
                    ? ModuleOf(painted, place[0], number) : null;
                if (module == null) continue;
                module.SetValue(place[2], value, true);
                written++;
            }
            return written > 0 ? painted : null;
        }

        private static ConfigNode ModuleOf(ConfigNode partNode, string moduleName, int number)
        {
            foreach (ConfigNode module in partNode.GetNodes("MODULE"))
                if (module.GetValue("name") == moduleName && number-- == 0) return module;
            return null;
        }

        // '/' and the braces too: a text sidecar would read "//" as a comment and a brace as a node.
        private const string Special = "%|=/{}\r\n\t";

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var text = new StringBuilder(value.Length);
            foreach (char c in value)
            {
                if (Special.IndexOf(c) < 0) text.Append(c);
                else text.Append('%').Append(((int)c).ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }

        private static string Unescape(string value) => Uri.UnescapeDataString(value);
    }
}
