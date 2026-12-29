using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>One saved part and what it hangs on, by index into the ship's PART nodes.</summary>
    internal struct GhostTileLink
    {
        internal int Parent;            // -1 for the root part
        internal bool OnSurface;        // attached by its surface node
        internal List<KeyValuePair<string, int>> Nodes; // stack node id, the part on it
        internal bool IsShield;
    }

    /// <summary>
    /// What a saved ship says about its tiled heat shields (Procedural Tiled Heatshield, folder
    /// AblatorDecals), and the arithmetic of their glow. Pure: the mod's module and member names live
    /// here, its calls in <see cref="GhostTileMod"/>. Read from version 2.0.0. Everything the player chose
    /// is saved on the shield part, so a recording made before this support carries all of it.
    /// </summary>
    internal static class GhostTilePlan
    {
        internal const string ShieldModuleName = "ModuleAblativeDecal";
        internal const string FinishModuleName = "ModuleAblativeDecalFinish";
        internal const string HostTypeName = "AblatorDecals.TileHost";
        internal const string WeatheringTypeName = "AblatorDecals.ReentryWeathering";

        /// <summary>How many joints away from a tiled hull a part can still shape the tiles: what is glued
        /// to it, its stack neighbours, and the wing beside it on the same fuselage.</summary>
        internal const int Reach = 2;

        // Temperatures of the mod's own glow ramp: nothing below 720 K, nearly full at 1000 K.
        internal const float ColdKelvin = 300f;
        internal const float FirstHeatKelvin = 650f;
        internal const float FullHeatKelvin = 1250f;
        internal const float WarmSeconds = 2f;
        internal const float CoolSeconds = 5f;
        internal const int GlowSteps = 32;

        /// <summary>The shield module of a part config or a saved part, null for any other part.</summary>
        internal static ConfigNode FindShieldModule(ConfigNode part) => FindModule(part, ShieldModuleName);

        internal static ConfigNode FindModule(ConfigNode part, string moduleName)
        {
            ConfigNode[] modules = part?.GetNodes("MODULE");
            for (int i = 0; modules != null && i < modules.Length; i++)
                if (modules[i].GetValue("name") == moduleName) return modules[i];
            return null;
        }

        internal static GhostTileLink ReadLink(ConfigNode part, int index, int count)
        {
            var link = new GhostTileLink
            {
                Parent = -1,
                OnSurface = part.GetValue("attm") == "1",
                Nodes = new List<KeyValuePair<string, int>>(),
                IsShield = FindShieldModule(part) != null,
            };
            if (TryIndex(part.GetValue("parent"), count, out int parent) && parent != index) link.Parent = parent;
            foreach (string saved in part.GetValues("attN"))
            {
                string[] fields = saved.Split(',');
                if (fields.Length > 1 && TryIndex(fields[1], count, out int on) && on != index)
                    link.Nodes.Add(new KeyValuePair<string, int>(fields[0].Trim(), on));
            }
            return link;
        }

        /// <summary>The saved ship's root part: the one it names, else the first that hangs on nothing.</summary>
        internal static int RootIndex(ConfigNode ship, GhostTileLink[] links)
        {
            if (TryIndex(ship?.GetValue("root"), links.Length, out int named)) return named;
            for (int i = 0; i < links.Length; i++)
                if (links[i].Parent < 0) return i;
            return 0;
        }

        private static bool TryIndex(string text, int count, out int index)
            => int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out index)
                && index >= 0 && index < count;

        /// <summary>The parts the tiles are worked out from: every shield, the hull below it and what is
        /// at most <see cref="Reach"/> joints from that hull. Null for a ship without a shield on a hull.</summary>
        internal static bool[] PartsNeeded(GhostTileLink[] links, int root)
        {
            var joined = new List<int>[links.Length];
            for (int i = 0; i < links.Length; i++) joined[i] = new List<int>();
            for (int i = 0; i < links.Length; i++)
            {
                if (links[i].Parent < 0) continue;
                joined[i].Add(links[i].Parent);
                joined[links[i].Parent].Add(i);
            }

            bool[] needed = null;
            for (int s = 0; s < links.Length; s++)
            {
                if (!links[s].IsShield || links[s].Parent < 0) continue;
                if (needed == null) needed = new bool[links.Length];
                needed[s] = true;
                var ring = new List<int> { links[s].Parent };
                var seen = new HashSet<int>(ring);
                for (int step = 0; ; step++)
                {
                    foreach (int p in ring) needed[p] = true;
                    if (step == Reach) break;
                    var next = new List<int>();
                    foreach (int p in ring)
                        foreach (int q in joined[p])
                            if (seen.Add(q)) next.Add(q);
                    ring = next;
                }
            }
            // The soot of a ship runs along its root part's axis.
            if (needed != null && root >= 0 && root < needed.Length) needed[root] = true;
            return needed;
        }

        /// <summary>Whether a shield has to wait for another one: a younger shield (higher id) leaves the
        /// area of an older one on the same hull free, so the older one's tiles come first.</summary>
        internal static bool WaitsFor(int parent, uint id, int otherParent, uint otherId)
            => parent == otherParent && otherId < id;

        // ----- the key of a finished set of tiles -----

        internal const ulong HashStart = 14695981039346656037UL;

        internal static ulong Hash(ulong hash, string text)
        {
            for (int i = 0; text != null && i < text.Length; i++) hash = (hash ^ text[i]) * 1099511628211UL;
            return (hash ^ '\n') * 1099511628211UL;
        }

        internal static ulong Hash(ulong hash, int number) => (hash ^ (uint)number) * 1099511628211UL;

        /// <summary>Folds in what a saved part contributes to the tiles: where it is, what it hangs on and,
        /// for a shield, everything the player chose for it.</summary>
        internal static ulong HashPart(ulong hash, ConfigNode part)
        {
            foreach (string field in new[] { "name", "part", "position", "pos", "rotation", "rot", "parent", "attm" })
                hash = Hash(hash, part.GetValue(field));
            foreach (string node in part.GetValues("attN")) hash = Hash(hash, node);
            if (FindShieldModule(part) == null) return hash;
            foreach (ConfigNode child in part.GetNodes())
            {
                string name = child.GetValue("name");
                if (name != ShieldModuleName && name != FinishModuleName && child.name != "RESOURCE") continue;
                foreach (ConfigNode.Value v in child.values) hash = Hash(Hash(hash, v.name), v.value);
            }
            return hash;
        }

        // ----- glow and soot -----

        /// <summary>The temperature tiles tend to under a ghost's reentry heat (0 to 1).</summary>
        internal static float TargetKelvin(float heat)
            => heat <= 0f ? ColdKelvin : Mathf.Lerp(FirstHeatKelvin, FullHeatKelvin, heat);

        internal static float StepKelvin(float kelvin, float target, float seconds)
            => target + (kelvin - target) * (float)Math.Exp(-seconds / (target > kelvin ? WarmSeconds : CoolSeconds));

        internal static float KelvinOfStep(int step)
            => Mathf.Lerp(FirstHeatKelvin, FullHeatKelvin, step / (float)(GlowSteps - 1));

        internal static int StepOf(float kelvin)
            => Mathf.Clamp(Mathf.RoundToInt((kelvin - FirstHeatKelvin) / (FullHeatKelvin - FirstHeatKelvin)
                * (GlowSteps - 1)), 0, GlowSteps - 1);

        /// <summary>How much of the glow a tile shows whose side leans by this cosine into the airstream:
        /// all of it from 0.3 on, a soft fade over the flanks, none behind.</summary>
        internal static float FacingShare(float cosine)
        {
            float x = Mathf.Clamp01((cosine + 0.1f) / 0.4f);
            return x * x * (3f - 2f * x);
        }
    }
}
