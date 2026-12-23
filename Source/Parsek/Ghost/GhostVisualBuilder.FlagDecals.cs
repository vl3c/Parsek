using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// One flag surface a part's ghost must paint: the transforms whose renderer carries the
    /// flag, the flag texture url, and the persisted display state.
    /// </summary>
    internal sealed class FlagDecalGhostPlan
    {
        internal string moduleName;
        internal List<string> transformNames = new List<string>();
        internal string flagUrl;
        internal bool mirrored;
        internal bool displayed = true;
        internal bool background;
    }

    internal static partial class GhostVisualBuilder
    {
        internal const string FlagDecalModuleName = "FlagDecal";
        internal const string FlagDecalBackgroundModuleName = "FlagDecalBackground";

        /// <summary>Stock FlagDecalBackground sets this render queue on every flag mesh material.</summary>
        internal const int FlagDecalBackgroundRenderQueue = 2500;

        /// <summary>
        /// The flag surfaces stock paints on a part's flight start, transcribed from
        /// <c>FlagDecal.OnStart</c> / <c>UpdateFlagTexture</c> / <c>UpdateDisplay</c> /
        /// <c>FlipTexture</c> and <c>FlagDecalBackground.OnStart</c> / <c>updateFlag</c> /
        /// <c>LoadFlagsTransformAndRenderer</c> (KSP 1.12.5, decompiled). A prefab never runs
        /// OnStart, so its flag quad keeps the model's placeholder material, which renders black.
        /// <list type="bullet">
        /// <item>FlagDecal: the transform named by the config's <c>textureQuadName</c> (none when
        /// empty) takes the PART's flag (<c>flag</c> on the PART node, the vessel's flag), is
        /// hidden when the persisted <c>flagDisplayed</c> is false, and is mirrored when the
        /// persisted <c>isMirrored</c> is true.</item>
        /// <item>FlagDecalBackground (the flag parts; it overrides OnStart and never reads the
        /// part's flag): every config MESH with a name, displayName and meshName takes the
        /// module's own persisted <c>currentflagUrl</c>, mirrored on <c>isMirrored</c>, at
        /// render queue 2500. Which mesh shows is decided by
        /// <see cref="ResolveFlagDecalHiddenMeshNames"/>.</item>
        /// </list>
        /// Snapshot modules pair with config modules of the same name by declaration order; a
        /// persisted field missing from the snapshot falls back to the config, then to stock's
        /// default. Returns an empty list for a part with neither module.
        /// </summary>
        internal static List<FlagDecalGhostPlan> ResolveFlagDecalPlans(ConfigNode partConfig, ConfigNode partNode)
        {
            var plans = new List<FlagDecalGhostPlan>();
            ConfigNode[] modules = partConfig?.GetNodes("MODULE");
            if (modules == null || modules.Length == 0)
                return plans;

            string partFlag = partNode?.GetValue("flag") ?? string.Empty;
            int flagDecalSeen = 0;
            int backgroundSeen = 0;
            for (int i = 0; i < modules.Length; i++)
            {
                ConfigNode config = modules[i];
                string name = config?.GetValue("name");
                if (name == FlagDecalModuleName)
                {
                    ConfigNode saved = FindModuleNode(partNode, FlagDecalModuleName, flagDecalSeen++);
                    string quad = config.GetValue("textureQuadName");
                    if (string.IsNullOrEmpty(quad))
                        continue;
                    var plan = new FlagDecalGhostPlan
                    {
                        moduleName = FlagDecalModuleName,
                        flagUrl = partFlag,
                        mirrored = ReadPersistedBool(saved, config, "isMirrored", false),
                        displayed = ReadPersistedBool(saved, config, "flagDisplayed", true),
                        background = false,
                    };
                    plan.transformNames.Add(quad);
                    plans.Add(plan);
                }
                else if (name == FlagDecalBackgroundModuleName)
                {
                    ConfigNode saved = FindModuleNode(partNode, FlagDecalBackgroundModuleName, backgroundSeen++);
                    var plan = new FlagDecalGhostPlan
                    {
                        moduleName = FlagDecalBackgroundModuleName,
                        flagUrl = saved?.GetValue("currentflagUrl") ?? config.GetValue("currentflagUrl") ?? string.Empty,
                        mirrored = ReadPersistedBool(saved, config, "isMirrored", false),
                        displayed = true,
                        background = true,
                    };
                    ConfigNode[] meshes = config.GetNodes("MESH");
                    for (int m = 0; meshes != null && m < meshes.Length; m++)
                    {
                        ConfigNode mesh = meshes[m];
                        if (mesh == null) continue;
                        string meshName = mesh.GetValue("meshName");
                        if (string.IsNullOrEmpty(mesh.GetValue("name"))
                            || string.IsNullOrEmpty(mesh.GetValue("displayName"))
                            || string.IsNullOrEmpty(meshName))
                            continue;
                        if (!plan.transformNames.Contains(meshName))
                            plan.transformNames.Add(meshName);
                    }
                    if (plan.transformNames.Count > 0)
                        plans.Add(plan);
                }
            }
            return plans;
        }

        private static bool ReadPersistedBool(ConfigNode saved, ConfigNode config, string key, bool fallback)
        {
            bool value;
            string raw = saved?.GetValue(key);
            if (raw != null && bool.TryParse(raw, out value))
                return value;
            raw = config?.GetValue(key);
            if (raw != null && bool.TryParse(raw, out value))
                return value;
            return fallback;
        }

        /// <summary>
        /// Stock <c>FlagDecal.FlipTexture</c>: the _MainTex x scale is negated when the flag is
        /// mirrored and the scale is still positive (an unmirrored flag keeps a positive scale).
        /// </summary>
        internal static bool ShouldFlipFlagTextureScale(bool mirrored, float scaleX)
        {
            return mirrored ? scaleX > 0f : scaleX < 0f;
        }

        /// <summary>
        /// Paints the part's flag surfaces on the ghost the way stock's flight start does:
        /// a per-ghost copy of the flag renderer's first material takes the flag texture (and the
        /// mirror and render queue), and a hidden flag's renderer is disabled. The prefab's own
        /// material is never written. Returns how many renderers were painted.
        /// </summary>
        private static int ApplyFlagDecals(ConfigNode partConfig, ConfigNode partNode,
            Transform packRoot, Transform modelRoot,
            Dictionary<Transform, Transform> cloneMap, string partName, uint persistentId)
        {
            List<FlagDecalGhostPlan> plans = ResolveFlagDecalPlans(partConfig, partNode);
            if (plans.Count == 0 || modelRoot == null || cloneMap == null)
                return 0;

            int painted = 0;
            int hidden = 0;
            int notCloned = 0;
            int noTexture = 0;
            var urls = new List<string>();
            for (int p = 0; p < plans.Count; p++)
            {
                FlagDecalGhostPlan plan = plans[p];
                Texture2D texture = null;
                if (!string.IsNullOrEmpty(plan.flagUrl) && GameDatabase.Instance != null)
                    texture = GameDatabase.Instance.GetTexture(plan.flagUrl, false);
                if (texture == null)
                {
                    noTexture++;
                    if (!string.IsNullOrEmpty(plan.flagUrl))
                        ParsekLog.WarnRateLimited("GhostVisual", "flag-decal-no-texture-" + plan.flagUrl,
                            $"Part '{partName}' pid={persistentId}: {plan.moduleName} flag '{plan.flagUrl}' " +
                            "has no texture in GameDatabase; flag left as the model draws it", 60.0);
                }
                urls.Add(string.IsNullOrEmpty(plan.flagUrl) ? "<none>" : plan.flagUrl);

                for (int t = 0; t < plan.transformNames.Count; t++)
                {
                    Transform prefabTransform = packRoot == null
                        ? null : FindTransformRecursive(packRoot, plan.transformNames[t]);
                    if (prefabTransform == null)
                        prefabTransform = FindTransformRecursive(modelRoot, plan.transformNames[t]);
                    Transform ghostTransform;
                    if (prefabTransform == null || !cloneMap.TryGetValue(prefabTransform, out ghostTransform)
                        || ghostTransform == null)
                    {
                        notCloned++;
                        continue;
                    }
                    Renderer renderer = ghostTransform.GetComponent<Renderer>();
                    if (renderer == null)
                    {
                        notCloned++;
                        continue;
                    }

                    Material[] slots = renderer.sharedMaterials;
                    if (slots != null && slots.Length > 0 && slots[0] != null
                        && (texture != null || plan.mirrored || plan.background))
                    {
                        Material material = GhostAssetOwner.CopyMaterial(slots[0], renderer);
                        if (texture != null)
                            material.mainTexture = texture;
                        if (material.HasProperty("_MainTex"))
                        {
                            Vector2 scale = material.GetTextureScale("_MainTex");
                            if (ShouldFlipFlagTextureScale(plan.mirrored, scale.x))
                                material.SetTextureScale("_MainTex", new Vector2(-scale.x, scale.y));
                        }
                        if (plan.background)
                            material.renderQueue = FlagDecalBackgroundRenderQueue;
                        slots[0] = material;
                        renderer.sharedMaterials = slots;
                        painted++;
                    }
                    if (!plan.displayed)
                    {
                        renderer.enabled = false;
                        hidden++;
                    }
                }
            }

            ParsekLog.VerboseRateLimited("GhostVisual", $"flag-decal-{partName}",
                $"  Part '{partName}' pid={persistentId}: flag decal painted={painted} hidden={hidden} " +
                $"notCloned={notCloned} noTexture={noTexture} flag=[{string.Join(",", urls.ToArray())}]", 60.0);
            return painted;
        }
    }
}
