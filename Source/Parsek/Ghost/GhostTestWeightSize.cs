using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The size a player gave an NRAP test weight: a width and a height, so not one of the uniform
    /// factors <see cref="GhostPartScale"/> reads. Read from the part's snapshot node. The mod's own
    /// names live here alone, read from the source of NRAP 1.6.1.1 (<c>ModuleTestWeight.UpdateSize</c>):
    /// in the editor and in flight it sets the part's <c>model</c> child to the prefab's scale times
    /// (diameter / 2.5, height, diameter / 2.5).
    ///
    /// <para>The mod also moves what is attached to a resized weight, and stock saves every part where
    /// it stands, so no neighbour is moved here.</para>
    /// </summary>
    internal static class GhostTestWeightSize
    {
        internal const string ModuleName = "ModuleTestWeight";
        internal const string DiameterKey = "baseDiameter";
        internal const string HeightKey = "height";

        /// <summary>The diameter, in metres, at which the mod draws the model unscaled.</summary>
        internal const float ModelDiameterMeters = 2.5f;

        /// <summary>Longer than any session: one line per part.</summary>
        private const double OncePerSessionSeconds = 1e9;

        /// <summary>The multiplier for each axis of the part's model node; one for a part without the
        /// module, and for a size no weight can have, which is logged once per part.</summary>
        internal static Vector3 Resolve(ConfigNode snapshotPart)
        {
            ConfigNode module = GhostPartScale.FindModule(snapshotPart, ModuleName);
            if (module == null) return Vector3.one;
            string diameterText = module.GetValue(DiameterKey), heightText = module.GetValue(HeightKey);
            if (TryReadSize(diameterText, ModelDiameterMeters, out float diameter) && TryReadSize(heightText, 1f, out float height))
            {
                float width = diameter / ModelDiameterMeters;
                if (width > 0f) return new Vector3(width, height, width);
            }
            string pid = snapshotPart.GetValue("persistentId");
            string partName = snapshotPart.GetValue("name") ?? snapshotPart.GetValue("part");
            ParsekLog.WarnRateLimited("GhostVisual", "test-weight-size-rejected|" + partName + "|" + pid,
                $"Part '{partName}' pid={pid}: saved {ModuleName} size rejected ({DiameterKey}='{diameterText}' " +
                $"{HeightKey}='{heightText}'); the ghost keeps the prefab size", OncePerSessionSeconds);
            return Vector3.one;
        }

        /// <summary>The largest of the three multipliers, for a check that needs one number.</summary>
        internal static float LargestFactor(Vector3 size) => Math.Max(size.x, Math.Max(size.y, size.z));

        // A key that is not saved reads as the mod's own default.
        private static bool TryReadSize(string text, float unsaved, out float value)
        {
            value = unsaved;
            return text == null
                || (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                    && value > 0f && !float.IsInfinity(value));
        }
    }
}
