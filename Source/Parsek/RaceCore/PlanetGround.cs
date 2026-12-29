using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// What shapes each planet's ground, read from the finished config of Kopernicus, which every planet pack is written
    /// for. Measuring the ground instead would load the height maps of all planets at the main menu.
    /// <para>Only what moves the ground counts: colours, textures, trees and stones are looks, and a visual mod may change
    /// them. A height map is known by its path.</para>
    /// </summary>
    internal static class PlanetGround
    {
        private const int HashLength = 16;
        private const string Land = "LandControl";
        private static readonly string[] LandHeights = { "alterRealHeight", "minimumRealHeight" };

        // Parts of the names of the terrain mods Kopernicus can add or remove that leave the ground as it is: decompiled, the class
        // behind each never writes PQS.VertexBuildData.vertHeight. A name that is not known counts as one that does.
        private static readonly string[] Looks =
        {
            "Color", "AltitudeAlpha", "AerialPerspective", "Material", "QuadEnhance", "RemoveQuadMap", "TextureAtlas",
            "TangentTexture", "OceanFX", "Billboard", "CreateSphereCollider", "SimplexMultiChromatic", "City", "GnomonicTest",
        };

        /// <summary>
        /// By planet, the <see cref="RacePlanetPlace.Terrain"/> of each one a mod reshaped or added. One that is not in it
        /// has KSP's own.
        /// </summary>
        /// <param name="kopernicus">The first config of that name, the one Kopernicus reads; null without the mod.</param>
        internal static Dictionary<string, string> Read(ConfigNode kopernicus)
        {
            var grounds = new Dictionary<string, string>(StringComparer.Ordinal);
            if (kopernicus == null)
                return grounds;
            foreach (ConfigNode body in kopernicus.GetNodes("Body"))
            {
                string name = body.GetValue("name") ?? "";
                var text = new StringBuilder();
                ConfigNode template = body.GetNode("Template");
                string from = template?.GetValue("name") ?? "";
                if (from != name)
                    text.Append("from ").Append(from).Append('\n');
                if (GameplayFingerprint.Normalize(template?.GetValue("removeAllPQSMods") ?? "") == "True")
                    text.Append("remove all\n");
                foreach (string removed in (template?.GetValue("removePQSMods") ?? "").Split(',').Select(m => m.Trim()).Where(m => m.Length > 0 && !IsLook(m)))
                    text.Append("remove ").Append(removed).Append('\n');
                foreach (ConfigNode mods in body.GetNodes("PQS").SelectMany(p => p.GetNodes("Mods")))
                {
                    foreach (ConfigNode mod in mods.GetNodes().Where(m => !IsLook(m.name)))
                    {
                        if (mod.name.StartsWith(Land, StringComparison.OrdinalIgnoreCase))
                            AddLand(text, mod);
                        else
                            Add(text, mod);
                    }
                }
                if (text.Length > 0)
                    grounds[GameplayFingerprint.Clean(body.GetValue("cbNameLater") ?? name)] =
                        RaceHash.Proof256(Encoding.UTF8.GetBytes(text.ToString())).Substring(0, HashLength);
            }
            return grounds;
        }

        private static bool IsLook(string mod) => Array.Exists(Looks, l => mod.IndexOf(l, StringComparison.OrdinalIgnoreCase) >= 0);

        /// <summary>
        /// The trees, stones and colours of a planet, by kind of land. A kind may lift the ground too (<c>PQSLandControl
        /// .OnVertexBuildHeight</c>), which no pack read so far does.
        /// </summary>
        private static void AddLand(StringBuilder text, ConfigNode land)
        {
            foreach (ConfigNode kind in land.GetNodes("LandClasses").SelectMany(l => l.GetNodes()))
            {
                if (LandHeights.Any(h => GameplayFingerprint.Normalize(kind.GetValue(h) ?? "0") != "0"))
                    Add(text, kind);
            }
        }

        private static void Add(StringBuilder text, ConfigNode node)
        {
            text.Append(node.name).Append("{\n");
            foreach (ConfigNode.Value value in node.values)
            {
                if (value.name.IndexOf("color", StringComparison.OrdinalIgnoreCase) < 0)
                    text.Append(value.name).Append('=').Append(GameplayFingerprint.Normalize(value.value)).Append('\n');
            }
            foreach (ConfigNode child in node.GetNodes().Where(c => c.name.IndexOf("scatter", StringComparison.OrdinalIgnoreCase) < 0))
                Add(text, child);
            text.Append("}\n");
        }
    }
}
