using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// How a KAS part draws its link, from the renderer module in the part's config. Defaults as in KAS
    /// 1.12 (<c>AbstractPipeRenderer</c>, <c>KASRendererPipe.JointConfig</c>). Pure.
    /// </summary>
    internal sealed class KasLinkConfig
    {
        internal const string TelescopeModule = "KASRendererTelescopicPipe";

        /// <summary>Sliding pistons, which the part has in its own model; else a straight tube.</summary>
        internal bool telescope;
        internal float diameter = 0.7f;
        internal string texture = "", normals = "", shader = "KSP/Bumped Specular";
        internal Color color = Color.white;
        internal bool bumpSpecMap;
        internal float shininess = -1f;
        internal float samplesPerMeter = 1f;
        /// <summary>The texture is stretched over the tube, whatever its length.</summary>
        internal bool stretch = true;
        internal bool fromTarget;
        /// <summary>How far before the source node and before the connector the tube begins; metres.</summary>
        internal float sourceOffset, targetOffset;

        /// <param name="partConfig">The PART node.</param>
        /// <returns>Null when the part has no such renderer.</returns>
        internal static KasLinkConfig Read(ConfigNode partConfig, string rendererName)
        {
            foreach (ConfigNode module in partConfig?.GetNodes("MODULE") ?? new ConfigNode[0])
            {
                string name = module.GetValue("name");
                if (name == null || !name.StartsWith("KASRenderer", StringComparison.Ordinal)
                    || (module.GetValue("rendererName") ?? "") != rendererName) continue;
                var c = new KasLinkConfig { telescope = name == TelescopeModule };
                if (c.telescope) return c;
                c.diameter = Number(module, "pipeDiameter", c.diameter);
                c.texture = module.GetValue("pipeTexturePath") ?? c.texture;
                c.normals = module.GetValue("pipeNormalsTexturePath") ?? c.normals;
                c.shader = module.GetValue("shaderName") ?? c.shader;
                c.shininess = Number(module, "materialShininess", c.shininess);
                c.samplesPerMeter = Number(module, "pipeTextureSamplesPerMeter", c.samplesPerMeter);
                bool.TryParse(module.GetValue("isBumpSpecMap") ?? "", out c.bumpSpecMap);
                string rescale = module.GetValue("pipeTextureRescaleMode") ?? "Stretch";
                c.stretch = rescale == "Stretch";
                c.fromTarget = rescale == "TileFromTarget";
                c.sourceOffset = Number(module.GetNode("sourceJoint"), "sphereOffset", 0f);
                c.targetOffset = Number(module.GetNode("targetJoint"), "sphereOffset", 0f);
                string[] rgba = (module.GetValue("materialColor") ?? "").Split(',');
                if (rgba.Length >= 3 && TryNumber(rgba[0], out float r) && TryNumber(rgba[1], out float g) && TryNumber(rgba[2], out float b))
                    c.color = new Color(r, g, b, rgba.Length > 3 && TryNumber(rgba[3], out float a) ? a : 1f);
                return c;
            }
            return null;
        }

        /// <summary>Repeats of the texture for each metre of a tube.</summary>
        internal float TilesPerMeter(float tubeMeters)
            => stretch ? samplesPerMeter / Math.Max(tubeMeters, 0.01f) : samplesPerMeter;

        private static float Number(ConfigNode node, string key, float fallback)
            => node != null && TryNumber(node.GetValue(key), out float v) ? v : fallback;

        private static bool TryNumber(string raw, out float v)
            => float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
