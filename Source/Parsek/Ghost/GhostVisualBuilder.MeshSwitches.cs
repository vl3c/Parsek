using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    internal static partial class GhostVisualBuilder
    {
        // The mesh and texture switch modules of Firespitter, Interstellar Fuel Switch, Bluedog, Tundra,
        // Universal Storage 2 and HabTech2 on
        // a part's ghost (rules: GhostMeshSwitches). The prefab the ghost clones shows every variant, so
        // the snapshot's choice is applied to the clone.

        /// <summary>Shows the chosen objects and textures of the part's switch modules; one Verbose line
        /// per part name. Nothing on a part without one.</summary>
        internal static void ApplyMeshSwitches(
            ConfigNode partConfig, ConfigNode partNode, Transform modelRoot,
            Dictionary<Transform, Transform> cloneMap, string partName, uint persistentId)
        {
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(partConfig, partNode, StoredPartConfig);
            if (plan == null || modelRoot == null || cloneMap == null) return;
            int hiddenCount = 0, shownCount = 0;
            foreach (MeshSwitchRule rule in plan.Meshes)
            {
                rule.Split(name => FindTransformRecursive(modelRoot, name) != null,
                    out List<string> hidden, out List<string> shown);
                // An object may be in several groups: the shown one goes last.
                hiddenCount += SetSwitchedObjects(hidden, false, rule.EveryMatch, modelRoot, cloneMap);
                shownCount += SetSwitchedObjects(shown, true, rule.EveryMatch, modelRoot, cloneMap);
            }
            int missing = 0;
            int textures = ApplySwitchedMaterials(plan, modelRoot, cloneMap, ref missing);
            ParsekLog.VerboseRateLimited("GhostVisual", $"mesh-switches-{partName}",
                $"  Part '{partName}' pid={persistentId}: switch modules meshes={plan.Meshes.Count} " +
                $"hidden={hiddenCount} shown={shownCount} textures={textures} textures not found={missing}", 60.0);
        }

        /// <summary>The model's objects the part's mesh switches hide; null for a part without one.</summary>
        private static HashSet<Transform> SwitchedOffObjects(ConfigNode partConfig, ConfigNode partNode, Transform modelRoot)
        {
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(partConfig, partNode, StoredPartConfig);
            if (plan == null || modelRoot == null) return null;
            var off = new HashSet<Transform>();
            foreach (MeshSwitchRule rule in plan.Meshes)
            {
                rule.Split(name => FindTransformRecursive(modelRoot, name) != null,
                    out List<string> hidden, out List<string> shown);
                foreach (string name in hidden) off.UnionWith(SwitchedTransforms(modelRoot, name, rule.EveryMatch));
                foreach (string name in shown) off.ExceptWith(SwitchedTransforms(modelRoot, name, rule.EveryMatch));
            }
            return off;
        }

        private static ConfigNode StoredPartConfig(string partName)
            => string.IsNullOrEmpty(partName) ? null
                : PartLoader.getPartInfoByName(partName.Replace('_', '.'))?.partConfig;

        private static int SetSwitchedObjects(
            List<string> names, bool active, bool everyMatch, Transform modelRoot,
            Dictionary<Transform, Transform> cloneMap)
        {
            int count = 0;
            foreach (string name in names)
                foreach (Transform source in SwitchedTransforms(modelRoot, name, everyMatch))
                {
                    if (!cloneMap.TryGetValue(source, out Transform clone) || clone == null) continue;
                    clone.gameObject.SetActive(active);
                    count++;
                }
            return count;
        }

        private static List<Transform> SwitchedTransforms(Transform modelRoot, string name, bool everyMatch)
        {
            if (string.IsNullOrEmpty(name)) return new List<Transform>();
            if (everyMatch) return FindTransformsRecursive(modelRoot, name);
            Transform first = FindTransformRecursive(modelRoot, name);
            return first != null ? new List<Transform> { first } : new List<Transform>();
        }

        private static int ApplySwitchedMaterials(
            GhostSwitchPlan plan, Transform modelRoot, Dictionary<Transform, Transform> cloneMap,
            ref int missing)
        {
            int written = 0;
            var own = new Dictionary<Renderer, Material>();
            foreach (TextureSwitchRule rule in plan.Textures)
            {
                Texture texture = GameDatabase.Instance.ExistsTexture(rule.TexturePath)
                    ? GameDatabase.Instance.GetTexture(rule.TexturePath, rule.IsNormalMap) : null;
                if (texture == null)
                {
                    missing++;
                    continue;
                }
                foreach (Transform source in SwitchedTransforms(modelRoot, rule.ObjectName, rule.EveryMatch))
                {
                    Material material = OwnSwitchedMaterial(source, cloneMap, rule.ShaderProperty, own);
                    if (material == null) continue;
                    material.SetTexture(rule.ShaderProperty, texture);
                    written++;
                }
            }
            foreach (MaterialNumberRule rule in plan.Numbers)
                foreach (Transform source in SwitchedTransforms(modelRoot, rule.ObjectName, true))
                {
                    // A shader does not list a texture's _ST among its properties, but takes it.
                    float[] v = rule.Values;
                    Material material = OwnSwitchedMaterial(source, cloneMap, v.Length == 4 ? null : rule.ShaderProperty, own);
                    if (material == null) continue;
                    if (v.Length == 4) material.SetColor(rule.ShaderProperty, new Color(v[0], v[1], v[2], v[3]));
                    else material.SetFloat(rule.ShaderProperty, v[0]);
                }
            return written;
        }

        /// <summary>The ghost object's own copy of its first material; null when there is none or it lacks
        /// <paramref name="property"/>.</summary>
        private static Material OwnSwitchedMaterial(
            Transform source, Dictionary<Transform, Transform> cloneMap, string property,
            Dictionary<Renderer, Material> own)
        {
            if (!cloneMap.TryGetValue(source, out Transform clone) || clone == null) return null;
            Renderer ghost = clone.GetComponent<Renderer>();
            Material[] slots = ghost != null ? ghost.sharedMaterials : null;
            if (slots == null || slots.Length == 0 || slots[0] == null
                || (property != null && !slots[0].HasProperty(property))) return null;
            if (!own.TryGetValue(ghost, out Material material))
            {
                own[ghost] = material = GhostAssetOwner.CopyMaterial(slots[0], ghost);
                slots[0] = material;
                ghost.sharedMaterials = slots;
            }
            return material;
        }
    }
}
