using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The sweep's real-side colour-changer leak repair (design-part-ghost-parity.md D.3,
    /// "Colour-changer leak on the real part"; todo PARTPARITY-STACKED-SHROUD-TOP-COLOR).
    ///
    /// Stock <c>ModuleColorChanger.UpdateColor</c> writes its colour into the PART's shared
    /// <c>Part.mpb</c> and applies that block to its own renderer list only, the list its
    /// <c>excludedRenderer</c> / <c>includedRenderer</c> keys filter. But <c>Part.SetOpacity</c>
    /// and the part highlight (<c>SetHighlightColor</c> / <c>SetHighlightDefault</c>) apply the
    /// same block to EVERY renderer of the part (decompiled KSP 1.12.5), so an excluded renderer
    /// shows the colour too once one of those writes runs after the colour changer's first
    /// write, and not before. Which came last differs run to run: ReStock's heat shields
    /// exclude their jettison fairing from the ablation char (<c>excludedRenderer =
    /// HeatShield25Fairing</c>), and the stacked stowed case photographed the real fairing at
    /// the char colour (0.85 of its texture, the full-ablator char) in some runs and plain in
    /// others, while the ghost honours the exclusion every time.
    ///
    /// The repair runs inside the sweep capture only (never on a production path), on the
    /// live real part before its renderers are read: each of the case's real renderers whose
    /// property block carries exactly the colour <c>Part.mpb</c> holds gets the colour it is
    /// due: its material's own when no colour changer lists it, the listing module's own when
    /// one does (a part with two lamps: the block holds the colour of the module that wrote
    /// last, which is the other lamp's own glow, no leak, on that lamp's surfaces). A renderer
    /// two modules list is left as it is. One summary line per case that repaired, the flag
    /// <c>colorchanger-leak-repaired:&lt;count&gt;</c> (report-only).
    /// </summary>
    internal static class PartParityColorChangerLeakRepair
    {
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        /// <summary>The sidecar flag counting the renderers the repair reset:
        /// <c>colorchanger-leak-repaired:&lt;count&gt;</c>.</summary>
        internal const string FlagRepairedPrefix = "colorchanger-leak-repaired:";

        /// <summary><c>ModuleColorChanger</c>'s protected renderer list and last written colour (decompiled).</summary>
        internal const string FieldRenderers = "renderers";
        internal const string FieldColour = "color";

        /// <summary>Two colours this close per channel are the same colour (the block holds the
        /// float the module wrote, so a leak matches exactly; the slack only absorbs a
        /// round-trip).</summary>
        internal const double SameColourEpsilon = 1e-4;

        /// <summary>
        /// Pure: a renderer's block value <paramref name="block"/> is a leak of the part's shared
        /// colour <paramref name="shared"/> when the two are the same colour and the one the
        /// renderer is due (<see cref="Due"/>) is another. Each is [r, g, b, a].
        /// </summary>
        internal static bool IsLeak(double[] block, double[] shared, double[] due)
            => SameColour(block, shared) && due != null && !SameColour(block, due);

        /// <summary>
        /// Pure: the colour a renderer is due from the colours last written by the modules that
        /// list it: its material's own with none (or one that never wrote: all zero), that
        /// module's with one, unknown (null) with more. The only module of its part
        /// (<paramref name="modules"/> is 1) leaks nothing onto its own surfaces: another colour
        /// there is something else the game wrote, such as heat, and stays.
        /// </summary>
        internal static double[] Due(IList<double[]> owners, int modules, double[] material)
        {
            if (owners.Count == 0) return material;
            if (owners.Count > 1 || modules < 2) return null;
            foreach (double channel in owners[0]) if (channel != 0.0) return owners[0];
            return material;
        }

        internal static bool SameColour(double[] a, double[] b)
        {
            if (a == null || b == null || a.Length != 4 || b.Length != 4) return false;
            for (int i = 0; i < 4; i++)
            {
                if (double.IsNaN(a[i]) || double.IsNaN(b[i])) return false;
                if (Math.Abs(a[i] - b[i]) > SameColourEpsilon) return false;
            }
            return true;
        }

        internal static string Flag(int repaired) => FlagRepairedPrefix + repaired.ToString(Ic);

        /// <summary>
        /// Resets every leaked colour on <paramref name="candidates"/> (the case's real
        /// renderers: the part's own and its jettison transforms' wherever they live). Returns
        /// how many renderer x property pairs it reset; <paramref name="detail"/> names them.
        /// </summary>
        internal static int Repair(Part part, IList<Renderer> candidates, out string detail)
        {
            detail = null;
            if (part == null || candidates == null || candidates.Count == 0) return 0;
            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            FieldInfo listField = typeof(ModuleColorChanger).GetField(FieldRenderers, any);
            FieldInfo colourField = typeof(ModuleColorChanger).GetField(FieldColour, any);
            if (listField == null || colourField == null) return 0;
            var changers = new List<(string property, List<Renderer> kept, double[] colour)>();
            foreach (PartModule pm in part.Modules)
                if (pm is ModuleColorChanger cc && !string.IsNullOrEmpty(cc.shaderProperty)
                    && listField.GetValue(cc) is List<Renderer> kept)
                    changers.Add((cc.shaderProperty, kept, Rgba((Color)colourField.GetValue(cc))));
            MaterialPropertyBlock partBlock = part.mpb;
            var block = new MaterialPropertyBlock();
            var names = new List<string>();
            int repaired = 0;
            foreach (string property in changers.Select(c => c.property).Distinct())
            {
                int id = Shader.PropertyToID(property);
                double[] shared = Rgba(partBlock.GetColor(id));
                foreach (Renderer r in candidates)
                {
                    if (r == null) continue;
                    Material mat = FirstWithProperty(r, id);
                    if (mat == null) continue;
                    r.GetPropertyBlock(block);
                    if (block.isEmpty) continue;
                    double[] due = Due(changers.Where(c => c.property == property && c.kept.Contains(r))
                        .Select(c => c.colour).ToList(), changers.Count(c => c.property == property), Rgba(mat.GetColor(id)));
                    if (!IsLeak(Rgba(block.GetColor(id)), shared, due)) continue;
                    block.SetColor(id, new Color((float)due[0], (float)due[1], (float)due[2], (float)due[3]));
                    r.SetPropertyBlock(block);
                    repaired++;
                    names.Add(r.name + "." + property);
                }
            }
            if (repaired > 0) detail = string.Join(",", names.ToArray());
            return repaired;
        }

        private static Material FirstWithProperty(Renderer r, int id)
        {
            Material[] mats = r.sharedMaterials;
            if (mats == null) return null;
            foreach (Material m in mats)
                if (m != null && m.HasProperty(id)) return m;
            return null;
        }

        private static double[] Rgba(Color c) => new double[] { c.r, c.g, c.b, c.a };
    }
}
