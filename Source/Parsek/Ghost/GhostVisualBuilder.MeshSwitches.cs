using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    internal static partial class GhostVisualBuilder
    {
        // The mesh and texture switch modules of Firespitter, Interstellar Fuel Switch and Bluedog on
        // a part's ghost (rules: GhostMeshSwitches). The prefab the ghost clones shows every variant, so
        // the snapshot's choice is applied to the clone.

        /// <summary>Shows the chosen objects and textures of the part's switch modules; one Verbose line
        /// per part name. Nothing on a part without one.</summary>
        internal static void ApplyMeshSwitches(
            ConfigNode partConfig, ConfigNode partNode, Transform modelRoot,
            Dictionary<Transform, Transform> cloneMap, string partName, uint persistentId)
        {
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(partConfig, partNode);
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
            int textures = ApplySwitchedTextures(plan.Textures, modelRoot, cloneMap, ref missing);
            ParsekLog.VerboseRateLimited("GhostVisual", $"mesh-switches-{partName}",
                $"  Part '{partName}' pid={persistentId}: switch modules meshes={plan.Meshes.Count} " +
                $"hidden={hiddenCount} shown={shownCount} textures={textures} textures not found={missing}", 60.0);
        }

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

        private static int ApplySwitchedTextures(
            List<TextureSwitchRule> rules, Transform modelRoot, Dictionary<Transform, Transform> cloneMap,
            ref int missing)
        {
            int written = 0;
            Dictionary<Renderer, Material> own = null;
            foreach (TextureSwitchRule rule in rules)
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
                    if (!cloneMap.TryGetValue(source, out Transform clone) || clone == null) continue;
                    Renderer ghost = clone.GetComponent<Renderer>();
                    Material[] slots = ghost != null ? ghost.sharedMaterials : null;
                    if (slots == null || slots.Length == 0 || slots[0] == null
                        || !slots[0].HasProperty(rule.ShaderProperty)) continue;
                    if (own == null) own = new Dictionary<Renderer, Material>();
                    if (!own.TryGetValue(ghost, out Material material))
                    {
                        own[ghost] = material = GhostAssetOwner.CopyMaterial(slots[0], ghost);
                        slots[0] = material;
                        ghost.sharedMaterials = slots;
                    }
                    material.SetTexture(rule.ShaderProperty, texture);
                    written++;
                }
            }
            return written;
        }
    }
}
