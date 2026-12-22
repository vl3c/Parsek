using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>A lamp whose colour says how full a resource of its part is.</summary>
    internal struct ResourceLamp
    {
        public string resource;
        public string shaderProperty;
        /// <summary>The module with the colour curves.</summary>
        public ConfigNode colorModule;
        /// <summary>The names of the objects whose renderers it colours.</summary>
        public string[] rendererNames;
        public float colorScale;
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// Colours the fuel and waste lamps of Near Future Electrical's nuclear fuel containers by the
        /// amounts in the snapshot, as the mod does each frame. The prefab's own tint is red for both.
        /// The amounts are those of the snapshot; a transfer during the recording is not followed.
        /// </summary>
        private static void ApplyResourceLamps(
            ConfigNode partConfig, ConfigNode partNode, Transform ghostModelNode, uint persistentId, string partName)
        {
            List<ResourceLamp> lamps = FindResourceLamps(partConfig);
            if (lamps == null || ghostModelNode == null) return;
            Renderer[] renderers = ghostModelNode.GetComponentsInChildren<Renderer>(true);
            foreach (ResourceLamp lamp in lamps)
            {
                float fill = ResourceFill(partNode, lamp.resource);
                Color color = EvaluateColorCurves(lamp.colorModule, fill) * lamp.colorScale;
                int written = 0;
                for (int r = 0; r < renderers.Length; r++)
                {
                    if (renderers[r] == null || Array.IndexOf(lamp.rendererNames, renderers[r].name) < 0) continue;
                    Material[] slots = renderers[r].sharedMaterials;
                    bool wrote = false;
                    for (int s = 0; s < slots.Length; s++)
                    {
                        if (slots[s] == null || !slots[s].HasProperty(lamp.shaderProperty)) continue;
                        slots[s] = GhostAssetOwner.CopyMaterial(slots[s], renderers[r]);
                        slots[s].SetColor(lamp.shaderProperty, color);
                        wrote = true;
                    }
                    if (!wrote) continue;
                    renderers[r].sharedMaterials = slots;
                    written++;
                }
                ParsekLog.VerboseRateLimited("GhostVisual", $"resource-lamp-{partName}-{lamp.resource}",
                    string.Format(CultureInfo.InvariantCulture,
                        "    Resource lamp '{0}' pid={1}: {2} fill={3:F2} renderers={4}",
                        partName, persistentId, lamp.resource, fill, written), 60.0);
            }
        }

        /// <summary>
        /// Pure: the resource lamps of a part config; null for none. Two shapes (decompiled SystemHeat
        /// 0.9.1 and Near Future Electrical 2.0.1): ModuleSystemHeatResourceAnimator sets the scalar of
        /// the ModuleSystemHeatColorAnimator it names, and the older RadioactiveStorageContainer those
        /// of two stock ModuleColorChanger modules. Both scalars are amount / maxAmount.
        /// </summary>
        internal static List<ResourceLamp> FindResourceLamps(ConfigNode partConfig)
        {
            if (partConfig == null) return null;
            List<ResourceLamp> lamps = null;
            ConfigNode[] modules = partConfig.GetNodes("MODULE");
            for (int m = 0; m < modules.Length; m++)
            {
                switch (modules[m].GetValue("name"))
                {
                    case "ModuleSystemHeatResourceAnimator":
                        AddResourceLamp(ref lamps, modules, ModPartModuleTable.SystemHeatColorAnimatorModuleName,
                            modules[m].GetValue("ScalarModuleID") ?? "DepletedFuel",
                            modules[m].GetValue("ResourceName") ?? "DepletedFuel");
                        break;
                    case "RadioactiveStorageContainer":
                        AddResourceLamp(ref lamps, modules, "ModuleColorChanger",
                            modules[m].GetValue("fuelModuleID"),
                            modules[m].GetValue("SafeFuel") ?? "EnrichedUranium");
                        AddResourceLamp(ref lamps, modules, "ModuleColorChanger",
                            modules[m].GetValue("wasteModuleID"),
                            modules[m].GetValue("DangerousFuel") ?? "DepletedFuel");
                        break;
                }
            }
            return lamps;
        }

        private static void AddResourceLamp(
            ref List<ResourceLamp> lamps, ConfigNode[] modules, string colorModuleName, string moduleId, string resource)
        {
            if (string.IsNullOrEmpty(moduleId)) return;
            ConfigNode color = Array.Find(modules, n =>
                n.GetValue("name") == colorModuleName && n.GetValue("moduleID") == moduleId);
            string property = color?.GetValue("shaderProperty");
            if (string.IsNullOrEmpty(property)) return;
            string list = color.GetValue("includedTransformList");
            string[] names = list != null
                ? list.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                : color.GetValues("includedRenderer");
            // No list means every renderer of the part, which no lamp does.
            if (names.Length == 0) return;
            if (lamps == null) lamps = new List<ResourceLamp>();
            lamps.Add(new ResourceLamp
            {
                resource = resource, shaderProperty = property, colorModule = color, rendererNames = names,
                colorScale = ParseFloatOr(color.GetValue("colorScale"), 1f),
            });
        }

        /// <summary>Pure: amount over maxAmount of a resource in a snapshot PART node, 0 to 1; 0 when it
        /// has none.</summary>
        internal static float ResourceFill(ConfigNode partNode, string resource)
        {
            ConfigNode[] nodes = partNode != null ? partNode.GetNodes("RESOURCE") : new ConfigNode[0];
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].GetValue("name") != resource) continue;
                float max = ParseFloatOr(nodes[i].GetValue("maxAmount"), 0f);
                float amount = ParseFloatOr(nodes[i].GetValue("amount"), 0f);
                return max > 0f ? Math.Min(Math.Max(amount / max, 0f), 1f) : 0f;
            }
            return 0f;
        }
    }
}
