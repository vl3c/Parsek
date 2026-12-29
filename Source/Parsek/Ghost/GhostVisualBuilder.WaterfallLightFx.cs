using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    // The Waterfall light effects (a lamp's flare and beam) on a ghost lamp
    // (todo GHOST-WATERFALL-LIGHT-FX-MISSING). Waterfall builds them only in a FLIGHT part's
    // Start, so the part prefab the ghost is cloned from carries none: the ghost rebuilds them
    // from the part's own ModuleWaterfallFX config, the way WaterfallEffect.InitializeEffect does.
    // Inert on a part without that module (every stock install). No compile-time Waterfall
    // reference: the shader is looked up by name through reflection.
    internal static partial class GhostVisualBuilder
    {
        /// <summary>The object name Waterfall gives an effect instance: <c>Waterfall_FX_{name}_{i}</c>.</summary>
        internal const string WaterfallFxObjectPrefix = GhostNotHull.WaterfallFxObjectPrefix;

        // Waterfall's shared template nodes by templateName and its effect models by path. The game's
        // own lookups walk every config and every model, once an effect of every part of every ghost
        // built. The node itself is kept, so a parent another part rewrites in it is still read.
        private static readonly Dictionary<string, ConfigNode> waterfallTemplateCache =
            new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
        private static readonly Dictionary<string, GameObject> waterfallModelCache =
            new Dictionary<string, GameObject>(StringComparer.Ordinal);

        // The light effect plan of each part, parsed once per part name (prefab config never
        // changes after the game loads). Cleared with ClearAnimateHeatCache.
        private static readonly Dictionary<string, WaterfallLightFxPartPlan> waterfallLightFxPlanCache =
            new Dictionary<string, WaterfallLightFxPartPlan>(StringComparer.Ordinal);

        internal const string WaterfallShaderLoaderType = "Waterfall.ShaderLoader";
        internal const string WaterfallGetShaderMethod = "GetShader";
        private static MethodInfo waterfallShaderLookup;
        private static bool waterfallShaderLookupResolved;

        /// <summary>Pure: the name of an object a Waterfall effect instance roots.</summary>
        internal static string WaterfallFxObjectName(string effectName, int index)
            => WaterfallFxObjectPrefix + (effectName ?? "") + "_" + index.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// Pure: the name of an effect's model object. Waterfall leaves the one Unity gives a copy
        /// (<c>WaterfallModel.Initialize</c>), and the configs name the model's root by it: a material,
        /// a size, a position or a brightness of <c>Waterfall/FX/fx-cylinder(Clone)</c>.
        /// </summary>
        internal static string WaterfallModelInstanceName(string prefabName) => prefabName + "(Clone)";

        /// <summary>Pure: whether an object name is a Waterfall effect instance root.</summary>
        internal static bool IsWaterfallFxObjectName(string name)
            => GhostNotHull.IsWaterfallFxObjectName(name);

        /// <summary>
        /// Whether a transform sits under a Waterfall effect instance (below <paramref name="stopAt"/>).
        /// The reentry glow, sheath and ghost length leave those meshes out: a lamp's beam is light,
        /// not hull.
        /// </summary>
        internal static bool IsUnderWaterfallFx(Transform t, Transform stopAt)
            => GhostNotHull.IsUnderWaterfallFx(t, stopAt);

        /// <summary>
        /// Pure: the scale an effect object Waterfall parents with <c>SetParent(parent, true)</c>
        /// keeps (the inverse of its parent's scale, so it is world-unit), or one with
        /// <c>useRelativeScaling</c>. A zero parent axis keeps one.
        /// </summary>
        internal static Vector3 WaterfallEffectBaseScale(Vector3 parentScale, bool useRelativeScaling)
        {
            if (useRelativeScaling) return Vector3.one;
            return new Vector3(
                parentScale.x != 0f ? 1f / parentScale.x : 1f,
                parentScale.y != 0f ? 1f / parentScale.y : 1f,
                parentScale.z != 0f ? 1f / parentScale.z : 1f);
        }

        /// <summary>One transform between the part's root and an effect's parent.</summary>
        internal struct ScaledStep
        {
            public Quaternion rotation;
            public Vector3 scale;
        }

        /// <summary>
        /// Pure: the same scale under parents of which one or more are stretched unevenly
        /// (<paramref name="chain"/> from the part's root down). Unity's
        /// <c>SetParent(parent, true)</c> undoes the parents' whole matrix, turns included, so three
        /// uneven scales that cancel out (KIU's CZ-6A second stage) leave an even one. Where they do
        /// not, it reads the inverse along the WORLD axes and Waterfall resets the rotation
        /// afterwards: the same engine shows another plume shape after each load, by how the part
        /// was turned then. A ghost cannot know that turn and takes the mean over all of them, a
        /// third of the trace of the inverse in world axes, which is exact where they cancel out.
        /// False where every step is even or one is mirrored or flat: the plain inverse stands.
        /// </summary>
        internal static bool TryWaterfallUnevenBaseScale(List<ScaledStep> chain, out float scale)
        {
            scale = 1f;
            bool uneven = false;
            for (int k = 0; k < chain.Count; k++)
            {
                Vector3 s = chain[k].scale;
                if (s.x <= 0f || s.y <= 0f || s.z <= 0f) return false;
                float high = Math.Max(s.x, Math.Max(s.y, s.z));
                uneven |= high - Math.Min(s.x, Math.Min(s.y, s.z)) > high * 1e-3f;
            }
            if (!uneven) return false;

            float trace = 0f;
            for (int axis = 0; axis < 3; axis++)
            {
                // The world axis as the parents' turns alone, and as their whole matrix, lower it.
                Vector3 turned = axis == 0 ? new Vector3(1f, 0f, 0f)
                    : axis == 1 ? new Vector3(0f, 1f, 0f) : new Vector3(0f, 0f, 1f);
                Vector3 lowered = turned;
                for (int k = 0; k < chain.Count; k++)
                {
                    Quaternion q = chain[k].rotation;
                    var back = new Quaternion(-q.x, -q.y, -q.z, q.w);
                    Vector3 s = chain[k].scale;
                    turned = back * turned;
                    lowered = back * lowered;
                    lowered = new Vector3(lowered.x / s.x, lowered.y / s.y, lowered.z / s.z);
                }
                trace += turned.x * lowered.x + turned.y * lowered.y + turned.z * lowered.z;
            }
            scale = trace / 3f;
            return scale > 0f;
        }

        /// <summary>
        /// Pure: a fixed shader seed per ghost lamp effect instance in [-1, 1) (Waterfall draws
        /// one at random; a fixed one keeps a ghost the same every time it is built).
        /// </summary>
        internal static float WaterfallSeed(uint persistentId, int instance)
        {
            uint h = unchecked(persistentId * 2654435761u + (uint)instance * 40503u + 12345u);
            return (h % 20000u) / 10000f - 1f;
        }

        /// <summary>
        /// The light effect plan of a Waterfall-patched part, parsed once per part name from its
        /// ModuleWaterfallFX nodes and the EFFECTTEMPLATE library (first template of a name
        /// wins, as in Waterfall's <c>WaterfallTemplates.LoadTemplates</c>).
        /// </summary>
        private static WaterfallLightFxPartPlan GetWaterfallLightFxPlan(Part prefab, string partName)
        {
            string key = prefab.partInfo?.name ?? partName ?? "";
            WaterfallLightFxPartPlan plan;
            if (waterfallLightFxPlanCache.TryGetValue(key, out plan)) return plan;

            plan = new WaterfallLightFxPartPlan();
            ConfigNode partConfig = prefab.partInfo?.partConfig;
            int modules = 0;
            if (partConfig != null)
            {
                foreach (ConfigNode module in partConfig.GetNodes("MODULE"))
                {
                    if (module.GetValue("name") != WaterfallLightFxPlan.ModuleName) continue;
                    modules++;
                    WaterfallLightFxPartPlan one = WaterfallLightFxPlan.ParseModule(module, FindWaterfallTemplate);
                    plan.effects.AddRange(one.effects);
                    plan.skipped.AddRange(one.skipped);
                    if (string.IsNullOrEmpty(plan.lightControllerLightName) && one.effects.Count > 0)
                        plan.lightControllerLightName = one.lightControllerLightName;
                }
            }
            waterfallLightFxPlanCache[key] = plan;
            ParsekLog.Info("GhostWaterfallLight",
                $"Waterfall light FX plan '{key}': modules={modules} effects={plan.effects.Count} " +
                $"lightController='{plan.lightControllerLightName}' skipped={plan.skipped.Count}" +
                (plan.skipped.Count > 0 ? " [" + string.Join("; ", plan.skipped.ToArray()) + "]" : ""));
            return plan;
        }

        private static ConfigNode FindWaterfallTemplate(string templateName)
        {
            if (GameDatabase.Instance == null || string.IsNullOrEmpty(templateName)) return null;
            if (waterfallTemplateCache.TryGetValue(templateName, out ConfigNode known)) return known;
            ConfigNode[] nodes = GameDatabase.Instance.GetConfigNodes(WaterfallLightFxPlan.TemplateLibraryNodeName);
            if (nodes == null) return null;
            for (int i = 0; i < nodes.Length; i++)
                if (nodes[i] != null && nodes[i].GetValue("templateName") == templateName)
                {
                    waterfallTemplateCache[templateName] = nodes[i];
                    return nodes[i];
                }
            return null;
        }

        private static GameObject FindWaterfallModel(string modelPath)
        {
            if (GameDatabase.Instance == null || string.IsNullOrEmpty(modelPath)) return null;
            if (waterfallModelCache.TryGetValue(modelPath, out GameObject known) && known != null) return known;
            GameObject model = GameDatabase.Instance.GetModelPrefab(modelPath);
            if (model != null) waterfallModelCache[modelPath] = model;
            return model;
        }

        /// <summary>
        /// Waterfall's <c>ShaderLoader.GetShader</c> (its shaders come from its own asset
        /// bundles, so <c>Shader.Find</c> alone misses them), else <c>Shader.Find</c>.
        /// </summary>
        private static Shader ResolveWaterfallShader(string shaderName)
        {
            if (string.IsNullOrEmpty(shaderName)) return null;
            if (!waterfallShaderLookupResolved)
            {
                waterfallShaderLookupResolved = true;
                try
                {
                    Type loader = LoadedMods.Find(WaterfallCompat.AssemblyName)?.assembly.GetType(WaterfallShaderLoaderType);
                    waterfallShaderLookup = loader?.GetMethod(WaterfallGetShaderMethod,
                        BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                }
                catch (Exception e)
                {
                    ParsekLog.Warn("GhostWaterfallLight", "Waterfall ShaderLoader lookup failed: " + e.Message);
                }
                ParsekLog.Info("GhostWaterfallLight",
                    "Waterfall ShaderLoader.GetShader " + (waterfallShaderLookup != null ? "found" : "not found, Shader.Find only"));
            }
            Shader shader = null;
            if (waterfallShaderLookup != null)
            {
                try { shader = waterfallShaderLookup.Invoke(null, new object[] { shaderName }) as Shader; }
                catch (Exception e)
                {
                    ParsekLog.VerboseRateLimited("GhostWaterfallLight", "shader-invoke-" + shaderName,
                        $"Waterfall GetShader('{shaderName}') threw: {e.Message}", 60.0);
                }
            }
            return shader != null ? shader : Shader.Find(shaderName);
        }

        /// <summary>
        /// Builds a ghost lamp's Waterfall light effects, dark (light and air input 0). Null on a
        /// part without ModuleWaterfallFX, or when no light effect could be built.
        /// </summary>
        private static WaterfallLightFxSet TryBuildWaterfallLightFx(
            Part prefab, ModuleLight lightModule, Transform modelRoot, Transform modelNodeTransform,
            Dictionary<Transform, Transform> cloneMap, LightGhostInfo info,
            uint persistentId, string partName, GhostPartScaleResult partSize)
        {
            if (!WaterfallCompat.PartHasWaterfallModule(prefab)) return null;
            WaterfallLightFxPartPlan plan = GetWaterfallLightFxPlan(prefab, partName);
            if (plan.effects.Count == 0) return null;

            var set = new WaterfallLightFxSet();
            ResolveWaterfallControllerLight(modelRoot, prefab.transform, plan.lightControllerLightName,
                lightModule.lightName, out set.controllerLightDriven, out set.controllerLightAuthoredIntensity);

            bool hdr = ReadFlightCameraAllowHdr();
            Transform[] prefabTransforms = modelRoot.GetComponentsInChildren<Transform>(true);
            int instances = 0, colorWrites = 0, missingModels = 0, missingShaders = 0, noParent = 0;
            var materialSeen = new HashSet<Material>();
            for (int e = 0; e < plan.effects.Count; e++)
            {
                WaterfallEffectPlan effect = plan.effects[e];
                GameObject modelPrefab = FindWaterfallModel(effect.modelPath);
                if (modelPrefab == null)
                {
                    missingModels++;
                    ParsekLog.VerboseRateLimited("GhostWaterfallLight", $"no-model-{partName}-{effect.name}",
                        $"  Waterfall light FX '{partName}' effect '{effect.name}': model '{effect.modelPath}' not loaded, skipped", 60.0);
                    continue;
                }

                // The parent a real part starting now gets (Waterfall's shared template node,
                // which another part's overrideParentTransform may have rewritten).
                string parentName = WaterfallLightFxPlan.ResolveLiveParentName(effect, FindWaterfallTemplate);
                if (parentName != effect.parentName)
                    ParsekLog.VerboseRateLimited("GhostWaterfallLight", $"live-parent-{partName}-{effect.name}",
                        $"  Waterfall light FX '{partName}' effect '{effect.name}': template '{effect.templateName}' " +
                        $"parent is now '{parentName}' (planned '{effect.parentName}'): another part's " +
                        "overrideParentTransform rewrote Waterfall's shared template, as the real part reads it", 60.0);

                int index = 0;
                for (int t = 0; t < prefabTransforms.Length; t++)
                {
                    Transform src = prefabTransforms[t];
                    if (src == null || src.name != parentName) continue;
                    if (!IsActiveBelow(src, prefab.transform)) continue;
                    Transform ghostParent = MirrorTransformChain(src, modelRoot, modelNodeTransform, cloneMap);
                    if (ghostParent == null) continue;
                    if (BuildWaterfallEffectInstance(set, effect, index, ghostParent, modelNodeTransform,
                        modelPrefab, info, persistentId, hdr, materialSeen, partSize, ref colorWrites, ref missingShaders))
                    {
                        index++;
                        instances++;
                    }
                }
                if (index == 0) noParent++;
                if (index > 0 && effect.usesAir) set.usesAir = true;
            }

            if (set.roots.Count == 0)
            {
                ParsekLog.VerboseRateLimited("GhostWaterfallLight", "none-" + partName,
                    $"  Waterfall light FX '{partName}' pid={persistentId}: none built " +
                    $"(effects={plan.effects.Count} missingModels={missingModels} noActiveParent={noParent})", 60.0);
                return null;
            }

            int written = GhostPlaybackLogic.ApplyWaterfallLightFxInputs(set, 0f, 0f);
            ParsekLog.VerboseRateLimited("GhostWaterfallLight", "built-" + partName,
                $"  Waterfall light FX built '{partName}' pid={persistentId}: effects={plan.effects.Count} " +
                $"instances={instances} drives={set.drives.Count} materials={set.materials.Count} " +
                $"air={set.usesAir} colorLights={colorWrites} hdr={hdr} " +
                $"controllerLight driven={set.controllerLightDriven} authored=" +
                set.controllerLightAuthoredIntensity.ToString("0.###", CultureInfo.InvariantCulture) +
                $" missingModels={missingModels} missingShaders={missingShaders} noActiveParent={noParent} " +
                $"initialWrites={written}", 60.0);
            return set;
        }

        // Waterfall attaches only to parents active in the live part (a part variant deactivates
        // the others); the prefab is inactive as a whole, so its own flags are read below its root.
        private static bool IsActiveBelow(Transform t, Transform stopAt)
        {
            Transform cur = t;
            while (cur != null && cur != stopAt)
            {
                if (!cur.gameObject.activeSelf) return false;
                cur = cur.parent;
            }
            return true;
        }

        // Waterfall LightController: the light named lightName, else the first light of the part.
        private static void ResolveWaterfallControllerLight(
            Transform modelRoot, Transform prefabRoot, string controllerLightName, string moduleLightName,
            out bool driven, out float authoredIntensity)
        {
            driven = true;
            authoredIntensity = 0f;
            Light[] lights = modelRoot.GetComponentsInChildren<Light>(true);
            Light chosen = null, first = null;
            for (int i = 0; i < lights.Length; i++)
            {
                Light l = lights[i];
                if (l == null || !IsActiveBelow(l.transform, prefabRoot)) continue;
                if (first == null) first = l;
                if (chosen == null && l.gameObject.name == controllerLightName) chosen = l;
            }
            if (chosen == null) chosen = first;
            if (chosen == null) return;
            driven = IsModuleLightDriven(chosen.gameObject.name, moduleLightName);
            authoredIntensity = chosen.intensity;
        }

        private static bool ReadFlightCameraAllowHdr()
        {
            try
            {
                FlightCamera fc = FlightCamera.fetch;
                Camera cam = fc != null && fc.cameras != null && fc.cameras.Length > 0 ? fc.cameras[0] : null;
                return cam != null && cam.allowHDR;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// One effect instance under one ghost parent, the way Waterfall's
        /// <c>WaterfallEffect.InitializeEffect</c> and <c>WaterfallModel.Initialize</c> build it.
        /// </summary>
        private static bool BuildWaterfallEffectInstance(
            WaterfallLightFxSet set, WaterfallEffectPlan effect, int index,
            Transform ghostParent, Transform modelNodeTransform, GameObject modelPrefab,
            LightGhostInfo info, uint persistentId, bool hdr, HashSet<Material> materialSeen, GhostPartScaleResult partSize,
            ref int colorWrites, ref int missingShaders)
        {
            GameObject effectGo = InstantiateWaterfallEffect(effect, index, ghostParent, modelNodeTransform,
                modelPrefab, persistentId, hdr, set.materials, materialSeen, partSize, ref missingShaders,
                out Transform modelTransform);
            AddWaterfallFloatDrives(set, effect, modelTransform);
            colorWrites += ApplyWaterfallColorFromLight(effect, modelTransform, info, index);
            set.roots.Add(effectGo);
            return true;
        }

        /// <summary>One effect's object, model and materials under one ghost parent, for a lamp and
        /// for an engine plume.</summary>
        private static GameObject InstantiateWaterfallEffect(
            WaterfallEffectPlan effect, int index, Transform ghostParent, Transform modelNodeTransform,
            GameObject modelPrefab, uint persistentId, bool hdr, List<Material> materials,
            HashSet<Material> materialSeen, GhostPartScaleResult partSize, ref int missingShaders,
            out Transform modelTransform)
        {
            var effectGo = new GameObject(WaterfallFxObjectName(effect.name, index));
            Transform effectTransform = effectGo.transform;
            effectTransform.SetParent(ghostParent, false);
            effectTransform.localPosition = Vector3.zero;
            effectTransform.localEulerAngles = Vector3.zero;
            Vector3 baseScale = WaterfallEffectBaseScale(
                ScaleBelowPartRoot(ghostParent, modelNodeTransform, out List<ScaledStep> chain),
                effect.useRelativeScaling);
            if (!effect.useRelativeScaling && TryWaterfallUnevenBaseScale(chain, out float even))
            {
                ParsekLog.VerboseRateLimited("GhostWaterfallPlume", "uneven-" + ghostParent.name + "-" + effect.name,
                    $"Waterfall effect '{effect.name}' under unevenly scaled '{ghostParent.name}': scale " +
                    $"{even.ToString("R", CultureInfo.InvariantCulture)} on every axis, not " +
                    $"({baseScale.x.ToString("R", CultureInfo.InvariantCulture)}, " +
                    $"{baseScale.y.ToString("R", CultureInfo.InvariantCulture)}, " +
                    $"{baseScale.z.ToString("R", CultureInfo.InvariantCulture)})", 30.0);
                baseScale = new Vector3(even, even, even);
            }
            // The scale read above includes a resized part's factor.
            baseScale *= GhostPartScaleFields.WaterfallScale(partSize.Fork, partSize.Factor);

            GameObject inst = UnityEngine.Object.Instantiate(modelPrefab);
            inst.name = WaterfallModelInstanceName(modelPrefab.name);
            SetLayerRecursively(inst.transform, 1);
            inst.SetActive(true);
            modelTransform = inst.transform;
            modelTransform.SetParent(effectTransform, false);
            modelTransform.localPosition = effect.modelPosition;
            modelTransform.localScale = effect.modelScale;
            if (effect.modelRotation == Vector3.zero) modelTransform.localRotation = Quaternion.identity;
            else modelTransform.localEulerAngles = effect.modelRotation;

            for (int m = 0; m < effect.materials.Count; m++)
                if (!ApplyWaterfallMaterial(materials, effect.materials[m], modelTransform, persistentId, index,
                    hdr, materialSeen))
                    missingShaders++;

            effectTransform.localPosition = effect.templatePosition;
            effectTransform.localEulerAngles = effect.templateRotation;
            effectTransform.localScale = Vector3.Scale(baseScale, effect.templateScale);
            return effectGo;
        }

        // The scale the live part's parent carries in the world: the product of local scales
        // from the ghost parent up to and including the model node (a live part's own root is
        // unscaled; the ghost's root may not be).
        private static Vector3 ScaleBelowPartRoot(
            Transform ghostParent, Transform modelNodeTransform, out List<ScaledStep> chain)
        {
            chain = new List<ScaledStep>();
            Vector3 s = Vector3.one;
            Transform cur = ghostParent;
            while (cur != null)
            {
                s = Vector3.Scale(s, cur.localScale);
                chain.Insert(0, new ScaledStep { rotation = cur.localRotation, scale = cur.localScale });
                if (cur == modelNodeTransform) break;
                cur = cur.parent;
            }
            return s;
        }

        private static void SetLayerRecursively(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayerRecursively(t.GetChild(i), layer);
        }

        /// <summary>Waterfall <c>Utils.FindDeepChild</c>: breadth first, the root itself included.</summary>
        private static Transform FindWaterfallDeepChild(Transform root, string name)
        {
            var queue = new Queue<Transform>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                Transform c = queue.Dequeue();
                if (c.name == name) return c;
                for (int i = 0; i < c.childCount; i++) queue.Enqueue(c.GetChild(i));
            }
            return null;
        }

        // Waterfall WaterfallMaterial.Initialize: the shader, then TEXTURE / COLOR / FLOAT, then
        // a seed; plus SetHDR when the flight camera draws HDR. False when the shader is missing
        // (the model keeps its own material).
        private static bool ApplyWaterfallMaterial(
            List<Material> materials, WaterfallMaterialPlan plan, Transform modelTransform,
            uint persistentId, int index, bool hdr, HashSet<Material> materialSeen)
        {
            if (string.IsNullOrEmpty(plan.shaderName)) return true;
            var targets = new List<Renderer>();
            if (plan.baseTransformName.Length > 0)
            {
                foreach (Renderer r in modelTransform.GetComponentsInChildren<Renderer>(true))
                    if (r != null) targets.Add(r);
            }
            else
            {
                Transform target = FindWaterfallDeepChild(modelTransform, plan.transformName);
                Renderer r = target != null ? target.GetComponent<Renderer>() : null;
                if (r != null) targets.Add(r);
            }
            Shader shader = ResolveWaterfallShader(plan);
            if (shader == null)
            {
                ParsekLog.VerboseRateLimited("GhostWaterfallLight", "no-shader-" + plan.shaderName,
                    $"  Waterfall light FX: shader '{plan.shaderName}' not found, material left as the model's", 60.0);
                return false;
            }
            for (int i = 0; i < targets.Count; i++)
            {
                Material mat = GhostAssetOwner.InstanceMaterial(targets[i]);
                if (mat == null) continue;
                mat.shader = shader;
                for (int t = 0; t < plan.textures.Count; t++)
                {
                    WaterfallTexturePlan tex = plan.textures[t];
                    if (string.IsNullOrEmpty(tex.slotName)) continue;
                    // The game database finds a texture by walking its whole list, so the plan keeps it.
                    if (tex.loaded == null && !string.IsNullOrEmpty(tex.texturePath) && GameDatabase.Instance != null)
                        tex.loaded = GameDatabase.Instance.GetTexture(tex.texturePath, false);
                    mat.SetTexture(tex.slotName, tex.loaded);
                    mat.SetTextureScale(tex.slotName, tex.scale);
                    mat.SetTextureOffset(tex.slotName, tex.offset);
                }
                for (int c = 0; c < plan.colors.Count; c++)
                    if (!string.IsNullOrEmpty(plan.colors[c].Key)) mat.SetColor(plan.colors[c].Key, plan.colors[c].Value);
                for (int f = 0; f < plan.floats.Count; f++)
                    if (!string.IsNullOrEmpty(plan.floats[f].Key)) mat.SetFloat(plan.floats[f].Key, plan.floats[f].Value);
                if (mat.HasProperty("_Seed")) mat.SetFloat("_Seed", WaterfallSeed(persistentId, index));
                if (hdr) SetWaterfallHdr(mat, true);
                if (materialSeen.Add(mat)) materials.Add(mat);
            }
            return true;
        }

        /// <summary>Waterfall <c>WaterfallEffect.SetHDR</c> with its default blend mode.</summary>
        internal static void SetWaterfallHdr(Material mat, bool hdr)
        {
            if (mat == null || !mat.HasProperty("_DestMode")) return;
            mat.SetFloat("_DestMode", 1f);
            mat.SetFloat("_ClipBrightness", hdr ? 50f : 1f);
        }

        // The shader of a material plan, looked up once and kept on it.
        private static Shader ResolveWaterfallShader(WaterfallMaterialPlan plan)
        {
            if (plan.shader == null) plan.shader = ResolveWaterfallShader(plan.shaderName);
            return plan.shader;
        }

        // Waterfall's float integrators: one per (transform, float), starting from the
        // material's value after its initialization.
        private static void AddWaterfallFloatDrives(
            WaterfallLightFxSet set, WaterfallEffectPlan effect, Transform modelTransform)
        {
            for (int d = 0; d < effect.floatDrives.Count; d++)
            {
                WaterfallFloatDrivePlan plan = effect.floatDrives[d];
                Transform target = FindWaterfallDeepChild(modelTransform, plan.transformName);
                Renderer r = target != null ? target.GetComponent<Renderer>() : null;
                Material mat = GhostAssetOwner.InstanceMaterial(r);
                if (mat == null || !mat.HasProperty(plan.floatName)) continue;
                set.drives.Add(new WaterfallLightFxDrive
                {
                    renderer = r,
                    material = mat,
                    property = plan.floatName,
                    testIntensity = plan.testIntensity,
                    initial = mat.GetFloat(plan.floatName),
                    steps = plan.steps,
                });
            }
        }

        // Waterfall EffectColorFromLightModifier: the colour of the part's lights named after the
        // effect's parent (instance i, else the first), blended toward white. The ghost lamp's
        // colour does not change after the build, so it is written once.
        private static int ApplyWaterfallColorFromLight(
            WaterfallEffectPlan effect, Transform modelTransform, LightGhostInfo info, int index)
        {
            if (effect.colorLights.Count == 0 || info?.lights == null) return 0;
            var named = new List<Light>();
            for (int i = 0; i < info.lights.Count; i++)
                if (info.lights[i] != null && info.lights[i].transform.name == effect.parentName)
                    named.Add(info.lights[i]);
            if (named.Count == 0) return 0;
            Light light = index < named.Count ? named[index] : named[0];
            int writes = 0;
            for (int c = 0; c < effect.colorLights.Count; c++)
            {
                WaterfallColorLightPlan plan = effect.colorLights[c];
                if (string.IsNullOrEmpty(plan.colorName)) continue;
                Transform target = FindWaterfallDeepChild(modelTransform, plan.transformName);
                Renderer r = target != null ? target.GetComponent<Renderer>() : null;
                Material mat = GhostAssetOwner.InstanceMaterial(r);
                if (mat == null) continue;
                mat.SetColor(plan.colorName, WaterfallLightFxPlan.BlendLightColor(light.color, plan.colorBlend));
                writes++;
            }
            return writes;
        }
    }
}
