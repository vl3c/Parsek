using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Parsek
{
    internal static partial class GhostVisualBuilder
    {
        internal static bool TryFindSelectedVariantNode(
            Part prefab, ConfigNode partNode,
            out ConfigNode selectedVariantNode, out string selectedVariantName)
        {
            return TryFindSelectedVariantNode(prefab, partNode, out selectedVariantNode, out selectedVariantName, out _);
        }

        internal static bool TryFindSelectedVariantNode(
            Part prefab, ConfigNode partNode,
            out ConfigNode selectedVariantNode, out string selectedVariantName,
            out string resolutionPath)
        {
            selectedVariantNode = null;
            selectedVariantName = null;
            resolutionPath = null;

            if (prefab == null || prefab.partInfo == null || prefab.partInfo.partConfig == null)
                return false;

            ConfigNode variantModuleConfig = FindModuleNode(prefab.partInfo.partConfig, "ModulePartVariants");
            if (variantModuleConfig == null)
                return false;

            List<SelectedVariantNode> several = ResolveSeveralVariantModules(prefab.partInfo.partConfig, partNode);
            if (several != null)
            {
                selectedVariantNode = several[0].node;
                selectedVariantName = several[0].name;
                resolutionPath = several[0].path;
                return selectedVariantNode != null;
            }

            string requestedVariantName = null;
            bool variantFromSnapshot = false;

            // Prefer explicit variant saved on the part snapshot when present.
            bool snapshotNameFromModule;
            requestedVariantName = ResolveVariantNameFromSnapshot(partNode, out snapshotNameFromModule);
            variantFromSnapshot = !string.IsNullOrEmpty(requestedVariantName);

            // Fall back to runtime module fields if exposed.
            if (string.IsNullOrEmpty(requestedVariantName))
            {
                var variantModule = prefab.FindModuleImplementing<ModulePartVariants>();
                if (variantModule != null)
                {
                    TryGetModuleStringField(variantModule, "currentVariant", out requestedVariantName);
                    if (string.IsNullOrEmpty(requestedVariantName))
                        TryGetModuleStringField(variantModule, "selectedVariant", out requestedVariantName);
                    if (string.IsNullOrEmpty(requestedVariantName))
                        TryGetModuleStringField(variantModule, "variantName", out requestedVariantName);
                }
            }

            bool matched = MatchVariantNode(variantModuleConfig, requestedVariantName, variantFromSnapshot,
                snapshotNameFromModule, out selectedVariantNode, out selectedVariantName, out resolutionPath);
            if (matched && resolutionPath != null && resolutionPath.StartsWith("snapshot-unknown", System.StringComparison.Ordinal))
            {
                string partName = prefab.partInfo.name;
                ParsekLog.VerboseRateLimited("GhostVisual", $"variant-unknown-{partName}-{requestedVariantName}",
                    $"    Part '{partName}': snapshot variant '{requestedVariantName}' " +
                    $"({(snapshotNameFromModule ? "module selectedVariant" : "PART moduleVariantName")}) " +
                    $"names no VARIANT of this install; using '{selectedVariantName}' via {resolutionPath} " +
                    "(stock flight load: the baseVariant index, or index 0 for an unknown selectedVariant)", 60.0);
            }
            return matched;
        }

        /// <summary>What one <c>ModulePartVariants</c> module of a part shows: the VARIANT node whose
        /// rules apply (null when the prefab's own look stays), its name and how it was found.</summary>
        internal struct SelectedVariantNode
        {
            public ConfigNode node;
            public string name;
            public string path;
        }

        /// <summary>
        /// Pure: the choice of every <c>ModulePartVariants</c> module of a part that has more than
        /// one, in config order; null for a part with one or none. Each such module saves its own
        /// <c>selectedVariant</c>, and only above index 0 (<c>ModulePartVariants.OnSave</c>), so an
        /// absent one is index 0: the first VARIANT when the module has a <c>baseVariant</c> key, else
        /// the implicit base (<c>OnLoad</c> inserts it at 0). The PART-level <c>moduleVariantName</c>
        /// is not read: it is the LAST module's choice (<c>PartLoader</c> assigns
        /// <c>Part.variants</c> per module, <c>ProtoPartSnapshot</c> saves that one's name), KSP
        /// 1.12.5 decompiled. With no part node at all, each module's base.
        /// </summary>
        internal static List<SelectedVariantNode> ResolveSeveralVariantModules(ConfigNode partConfig, ConfigNode partNode)
        {
            if (FindModuleNode(partConfig, "ModulePartVariants", 1) == null)
                return null;
            var found = new List<SelectedVariantNode>();
            for (int k = 0; ; k++)
            {
                ConfigNode config = FindModuleNode(partConfig, "ModulePartVariants", k);
                if (config == null)
                    return found;
                var chosen = new SelectedVariantNode();
                string saved = FirstNonEmptyConfigValue(
                    FindModuleNode(partNode, "ModulePartVariants", k), "selectedVariant");
                if (partNode == null || !string.IsNullOrEmpty(saved))
                {
                    MatchVariantNode(config, saved, partNode != null, true,
                        out chosen.node, out chosen.name, out chosen.path);
                }
                else if (!string.IsNullOrEmpty(FirstNonEmptyConfigValue(config, "baseVariant")))
                {
                    chosen.node = config.GetNode("VARIANT");
                    chosen.name = FirstNonEmptyConfigValue(chosen.node, "name");
                    chosen.path = "index-zero";
                }
                else
                {
                    chosen.name = FirstNonEmptyConfigValue(config, "baseName");
                    chosen.path = "base-implicit";
                }
                found.Add(chosen);
            }
        }

        /// <summary>
        /// Pure matching logic: given the variant MODULE config and a requested variant name,
        /// find the matching VARIANT node. Extracted for unit testability.
        /// </summary>
        internal static bool MatchVariantNode(
            ConfigNode variantModuleConfig,
            string requestedVariantName, bool variantFromSnapshot, bool snapshotNameFromModule,
            out ConfigNode selectedVariantNode, out string selectedVariantName,
            out string resolutionPath)
        {
            selectedVariantNode = null;
            selectedVariantName = null;
            resolutionPath = null;

            string baseVariantName = FirstNonEmptyConfigValue(variantModuleConfig, "baseVariant");
            ConfigNode[] variantNodes = variantModuleConfig.GetNodes("VARIANT");
            if (variantNodes == null || variantNodes.Length == 0)
                return false;

            string selectedLower = !string.IsNullOrEmpty(requestedVariantName)
                ? requestedVariantName.ToLowerInvariant()
                : null;
            string baseLower = !string.IsNullOrEmpty(baseVariantName)
                ? baseVariantName.ToLowerInvariant()
                : null;

            resolutionPath = "first-fallback";

            for (int i = 0; i < variantNodes.Length; i++)
            {
                string name = FirstNonEmptyConfigValue(variantNodes[i], "name");
                if (string.IsNullOrEmpty(name))
                    continue;

                string lower = name.ToLowerInvariant();
                if (!string.IsNullOrEmpty(selectedLower) && lower == selectedLower)
                {
                    selectedVariantNode = variantNodes[i];
                    resolutionPath = variantFromSnapshot ? "snapshot" : "runtime";
                    break;
                }
            }

            // If the snapshot explicitly named a variant that doesn't match any VARIANT
            // node, this is the implicit base variant (e.g., KSP stores "Basic" as the
            // display name for the MODULE-level default appearance). The prefab already
            // has the correct base textures/geometry — return false so callers skip
            // variant rule application rather than falling through to variantNodes[0].
            // A snapshot name no VARIANT carries (a save from an install whose variant set
            // differs, e.g. ReStock's 'TwoBell' Poodle on stock) loads the way stock loads it
            // (ModulePartVariants, KSP 1.12.5 decompiled): in flight PART-level
            // moduleVariantName is not read, an unknown module selectedVariant makes
            // GetVariantIndex return 0, and variantIndex is a private unserialized field, so a
            // part instantiated from the prefab starts at index 0 (OnSave also omits
            // selectedVariant at index 0, which round-trips only if a load defaults to 0).
            // With a baseVariant key the list holds only the VARIANT nodes, so index 0 is the
            // first of them; without one, index 0 is the implicit base.
            if (selectedVariantNode == null && variantFromSnapshot && !string.IsNullOrEmpty(baseLower))
            {
                selectedVariantNode = variantNodes[0];
                resolutionPath = "snapshot-unknown-first";
                selectedVariantName = FirstNonEmptyConfigValue(selectedVariantNode, "name") ?? "<unnamed>";
                return true;
            }

            if (selectedVariantNode == null && variantFromSnapshot)
            {
                selectedVariantName = requestedVariantName;
                resolutionPath = "base-implicit";
                return false;
            }

            if (selectedVariantNode == null && !string.IsNullOrEmpty(baseLower))
            {
                for (int i = 0; i < variantNodes.Length; i++)
                {
                    string name = FirstNonEmptyConfigValue(variantNodes[i], "name");
                    if (string.IsNullOrEmpty(name))
                        continue;

                    if (name.ToLowerInvariant() == baseLower)
                    {
                        selectedVariantNode = variantNodes[i];
                        resolutionPath = "base";
                        break;
                    }
                }
            }

            if (selectedVariantNode == null)
                selectedVariantNode = variantNodes[0];

            selectedVariantName = FirstNonEmptyConfigValue(selectedVariantNode, "name") ?? "<unnamed>";
            return true;
        }

        /// <summary>
        /// Resolves the selected variant name from a snapshot PART ConfigNode.
        /// KSP stores variant info in two places:
        ///   1. Inside the MODULE node as "selectedVariant" or "currentVariant" (rare)
        ///   2. At the PART level as "moduleVariantName" (common: where KSP actually
        ///      persists the selected variant in .craft / .sfs files)
        /// Returns null if no variant name is found. <paramref name="fromModule"/> is true when
        /// the name came from the MODULE node (stock writes selectedVariant there only for a
        /// variant above index 0) rather than the PART-level moduleVariantName.
        /// </summary>
        internal static string ResolveVariantNameFromSnapshot(ConfigNode partNode, out bool fromModule)
        {
            fromModule = false;
            if (partNode == null)
                return null;

            ConfigNode snapshotVariantModule = FindModuleNode(partNode, "ModulePartVariants");
            string name = FirstNonEmptyConfigValue(
                snapshotVariantModule,
                "currentVariant",
                "selectedVariant",
                "variantName",
                "moduleVariantName");
            fromModule = !string.IsNullOrEmpty(name);

            // Also check PART-level moduleVariantName — KSP writes the selected variant
            // here rather than inside the ModulePartVariants MODULE node.
            if (string.IsNullOrEmpty(name))
            {
                name = FirstNonEmptyConfigValue(
                    partNode,
                    "moduleVariantName");
            }

            return name;
        }

        private static bool TryGetSelectedVariantGameObjectStates(
            Part prefab,
            ConfigNode partNode,
            out string selectedVariantName,
            out Dictionary<string, bool> gameObjectStates,
            out string variantResolutionPath,
            out List<SelectedVariantNode> several)
        {
            selectedVariantName = null;
            gameObjectStates = null;
            variantResolutionPath = null;

            bool found = TryFindSelectedVariantNode(prefab, partNode,
                out ConfigNode selectedVariantNode, out selectedVariantName, out variantResolutionPath);
            several = ResolveSeveralVariantModules(prefab?.partInfo?.partConfig, partNode);
            Dictionary<string, bool> states = null;
            if (several != null)
                states = MergeVariantGameObjectRules(several);
            else if (found)
                states = ParseVariantGameObjectRules(selectedVariantNode.GetNode("GAMEOBJECTS"));
            if (states == null || states.Count == 0)
                return false;

            gameObjectStates = states;
            return true;
        }

        /// <summary>
        /// Pure: a variant's GAMEOBJECTS rules by object name. Names keep their case, as in stock's
        /// PartVariant.FindChild: Ven's aerospike has a "fairing" of its own beside the stock
        /// model's "Fairing", and the rule names only the latter.
        /// </summary>
        internal static Dictionary<string, bool> ParseVariantGameObjectRules(ConfigNode gameObjectsNode)
        {
            var states = new Dictionary<string, bool>(System.StringComparer.Ordinal);
            if (gameObjectsNode == null || gameObjectsNode.values == null)
                return states;
            for (int i = 0; i < gameObjectsNode.values.Count; i++)
            {
                var valueNode = gameObjectsNode.values[i];
                if (valueNode == null || string.IsNullOrEmpty(valueNode.name))
                    continue;

                string key = valueNode.name.Trim();
                if (key.Length == 0)
                    continue;

                if (!TryParseLooseBool(valueNode.value, out bool enabled))
                    continue;

                states[key] = enabled;
            }
            return states;
        }

        /// <summary>Pure: the GAMEOBJECTS rules of every variant module of a part, a later module's
        /// over an earlier one's, the order stock applies them in (each module's own OnStart).</summary>
        internal static Dictionary<string, bool> MergeVariantGameObjectRules(List<SelectedVariantNode> several)
        {
            var states = new Dictionary<string, bool>(System.StringComparer.Ordinal);
            foreach (SelectedVariantNode chosen in several)
                foreach (KeyValuePair<string, bool> rule in ParseVariantGameObjectRules(chosen.node?.GetNode("GAMEOBJECTS")))
                    states[rule.Key] = rule.Value;
            return states;
        }

        internal static bool TryGetSelectedVariantTextureRules(
            Part prefab, ConfigNode partNode,
            out string selectedVariantName, out List<VariantTextureRule> textureRules)
        {
            selectedVariantName = null;
            textureRules = null;

            bool found = TryFindSelectedVariantNode(prefab, partNode, out ConfigNode selectedVariantNode, out selectedVariantName);
            List<SelectedVariantNode> several = ResolveSeveralVariantModules(prefab?.partInfo?.partConfig, partNode);
            List<VariantTextureRule> rules = found ? ParseVariantTextureRules(selectedVariantNode) : null;
            for (int k = 1; several != null && k < several.Count; k++)
            {
                List<VariantTextureRule> more = ParseVariantTextureRules(several[k].node);
                if (more == null) continue;
                if (rules == null) rules = more;
                else rules.AddRange(more);
            }
            if (rules == null)
                return false;

            textureRules = rules;
            return true;
        }

        /// <summary>
        /// Parses every TEXTURE node of a selected VARIANT node into the rule list
        /// <see cref="TryGetSelectedVariantTextureRules"/> hands back: material /
        /// shader / transform filters plus the remaining values as properties (the
        /// three wiring keys are never repeated as properties). Returns null when the
        /// variant carries no TEXTURE node or no rule could be built, which is the
        /// false return of the caller. Split out of the caller so the parse can be
        /// driven without a live Part prefab; the caller keeps the prefab-dependent
        /// variant-node resolution.
        /// </summary>
        internal static List<VariantTextureRule> ParseVariantTextureRules(ConfigNode selectedVariantNode)
        {
            if (selectedVariantNode == null)
                return null;

            ConfigNode[] textureNodes = selectedVariantNode.GetNodes("TEXTURE");
            if (textureNodes == null || textureNodes.Length == 0)
                return null;

            var rules = new List<VariantTextureRule>();
            for (int t = 0; t < textureNodes.Length; t++)
            {
                var texNode = textureNodes[t];
                var rule = new VariantTextureRule
                {
                    materialName = texNode.GetValue("materialName"),
                    shaderName = texNode.GetValue("shader"),
                    transformName = texNode.GetValue("transformName"),
                    properties = new List<(string key, string value)>()
                };

                for (int v = 0; v < texNode.values.Count; v++)
                {
                    var val = texNode.values[v];
                    if (val == null || string.IsNullOrEmpty(val.name))
                        continue;

                    string key = val.name.Trim();
                    if (key == "shader" || key == "materialName" || key == "transformName")
                        continue;

                    string value = val.value != null ? val.value.Trim() : "";
                    rule.properties.Add((key, value));
                }

                rules.Add(rule);
            }

            if (rules.Count == 0)
                return null;

            return rules;
        }

        /// <summary>
        /// Transcribes stock <c>PartMaterialInfo.PartMaterialCommand</c> (KSP 1.12.5,
        /// decompiled): the command kind comes from the VALUE, not the key. A value starting
        /// with '#' that parses as an html colour is a colour; else a value that parses as a
        /// float (current culture, Float | AllowThousands; KSP pins "en") is a float; else it is
        /// a texture url, loaded RAW through <c>GetTextureInfo(url).texture</c> (null when
        /// missing, and stock still sets the null). Only four keys are renamed
        /// (<c>PartMaterialInfo.Load</c>): mainTextureURL -> _MainTex, color -> _Color,
        /// backTextureURL -> _BackTex, backColor -> _BackColor; every other key is the shader
        /// property verbatim. <c>shader</c> / <c>materialName</c> / <c>transformName</c> are
        /// rule filters, not commands.
        /// </summary>
        internal static VariantPropertyType ResolveVariantMaterialCommand(
            string key, string value, out string shaderProperty, out Color color, out float number)
        {
            shaderProperty = null;
            color = Color.white;
            number = 0f;
            if (string.IsNullOrEmpty(key))
                return VariantPropertyType.Skip;
            if (key == "shader" || key == "materialName" || key == "transformName")
                return VariantPropertyType.Skip;

            switch (key)
            {
                case "mainTextureURL": shaderProperty = "_MainTex"; break;
                case "color": shaderProperty = "_Color"; break;
                case "backTextureURL": shaderProperty = "_BackTex"; break;
                case "backColor": shaderProperty = "_BackColor"; break;
                default: shaderProperty = key; break;
            }

            string v = value ?? "";
            if (v.StartsWith("#", System.StringComparison.Ordinal) && TryParseHtmlHexColor(v, out color))
                return VariantPropertyType.Color;

            if (float.TryParse(v, NumberStyles.Float | NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture, out number))
                return VariantPropertyType.Float;

            number = 0f;
            return VariantPropertyType.Texture;
        }

        /// <summary>
        /// Managed equivalent of Unity's <c>ColorUtility.TryParseHtmlString</c> for the '#'
        /// forms it accepts (#RGB, #RGBA, #RRGGBB, #RRGGBBAA; a short form doubles each
        /// nibble). Kept free of the Unity internal call so the variant command resolver runs
        /// headless.
        /// </summary>
        internal static bool TryParseHtmlHexColor(string raw, out Color color)
        {
            color = Color.white;
            if (string.IsNullOrEmpty(raw) || raw[0] != '#')
                return false;
            string hex = raw.Substring(1);
            int len = hex.Length;
            if (len != 3 && len != 4 && len != 6 && len != 8)
                return false;
            for (int i = 0; i < len; i++)
            {
                if (!System.Uri.IsHexDigit(hex[i]))
                    return false;
            }

            int[] channel = { 255, 255, 255, 255 };
            if (len == 3 || len == 4)
            {
                for (int i = 0; i < len; i++)
                {
                    int n = System.Convert.ToInt32(hex.Substring(i, 1), 16);
                    channel[i] = n * 17;
                }
            }
            else
            {
                for (int i = 0; i < len / 2; i++)
                    channel[i] = System.Convert.ToInt32(hex.Substring(i * 2, 2), 16);
            }

            color = new Color(channel[0] / 255f, channel[1] / 255f, channel[2] / 255f, channel[3] / 255f);
            return true;
        }

        internal static bool DoesRendererMatchTextureRule(
            string materialName, string transformName, VariantTextureRule rule)
        {
            if (!string.IsNullOrEmpty(rule.materialName))
            {
                if (string.IsNullOrEmpty(materialName))
                    return false;
                // StartsWith because Unity appends " (Instance)" to cloned material names
                if (!materialName.StartsWith(rule.materialName, System.StringComparison.Ordinal))
                    return false;
            }

            if (!string.IsNullOrEmpty(rule.transformName))
            {
                if (string.IsNullOrEmpty(transformName))
                    return false;
                if (transformName != rule.transformName)
                    return false;
            }

            return true;
        }

        /// <summary>Puts a variant's TEXTURE rules on the cloned renderers. <paramref name="outOfReach"/>
        /// holds those whose material a paint mod replaced after stock took hold of it
        /// (<see cref="GhostPaintCopy.MarkReplaced"/>): the rules do not show there.</summary>
        internal static int ApplyVariantTextureRules(
            Transform modelRoot, List<VariantTextureRule> rules,
            string partName, uint persistentId, HashSet<Renderer> outOfReach = null)
        {
            if (modelRoot == null || rules == null || rules.Count == 0)
                return 0;

            var renderers = modelRoot.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0)
                return 0;

            int totalApplied = 0;
            int exemptSkipped = 0;

            for (int ri = 0; ri < renderers.Length; ri++)
            {
                Renderer renderer = renderers[ri];
                if (renderer == null) continue;
                if (outOfReach != null && outOfReach.Contains(renderer)) continue;

                Material[] mats = renderer.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                string rendererTransformName = renderer.transform.name;
                bool anySlotChanged = false;
                // Not in the list stock takes when the part awakes: the shroud is made after that.
                if (IsDecouplerShroud(renderer.transform)) continue;

                for (int mi = 0; mi < mats.Length; mi++)
                {
                    Material mat = mats[mi];
                    if (mat == null) continue;

                    string matName = mat.name;
                    if (IsVariantExemptMaterial(matName))
                    {
                        exemptSkipped++;
                        continue;
                    }

                    for (int ruleIdx = 0; ruleIdx < rules.Count; ruleIdx++)
                    {
                        var rule = rules[ruleIdx];

                        if (!DoesRendererMatchTextureRule(matName, rendererTransformName, rule))
                            continue;

                        Material cloned = GhostAssetOwner.CopyMaterial(mat, renderer);
                        mats[mi] = cloned;
                        mat = cloned;
                        anySlotChanged = true;

                        if (!string.IsNullOrEmpty(rule.shaderName))
                        {
                            Shader shader = Shader.Find(rule.shaderName);
                            // Fallback: some KSP shaders (e.g., "KSP/Emissive Specular") aren't
                            // findable by Shader.Find but exist on prefab materials. Search the
                            // ghost renderers for a material that already has this shader.
                            if (shader == null)
                                shader = FindShaderOnRenderers(renderers, rule.shaderName);
                            if (shader != null)
                            {
                                cloned.shader = shader;
                            }
                            else
                            {
                                ParsekLog.VerboseRateLimited("GhostVisual",
                                    $"shader-notfound-{rule.shaderName}",
                                    $"Part '{partName}' pid={persistentId}: shader not found: '{rule.shaderName}' (not in Shader.Find or any renderer material)");
                            }
                        }

                        if (rule.properties != null)
                        {
                            for (int pi = 0; pi < rule.properties.Count; pi++)
                            {
                                var prop = rule.properties[pi];
                                var propType = ResolveVariantMaterialCommand(
                                    prop.key, prop.value, out string shaderProp,
                                    out Color color, out float floatVal);

                                switch (propType)
                                {
                                    case VariantPropertyType.Texture:
                                    {
                                        // Raw lookup like stock: GetTexture(url, asNormalMap: true)
                                        // would convert a readable non-NRM texture into a Unity
                                        // normal map and overwrite the shared GameDatabase entry.
                                        GameDatabase.TextureInfo info =
                                            GameDatabase.Instance.GetTextureInfo(prop.value);
                                        Texture tex = info != null ? info.texture : null;
                                        cloned.SetTexture(shaderProp, tex);
                                        totalApplied++;
                                        if (tex == null)
                                        {
                                            ParsekLog.VerboseRateLimited("GhostVisual",
                                                $"variant-texture-missing-{partName}-{prop.key}",
                                                $"Part '{partName}' pid={persistentId}: variant value " +
                                                $"{prop.key}='{prop.value}' is no colour, float or loaded " +
                                                $"texture; set {shaderProp}=null as stock does");
                                        }
                                        break;
                                    }
                                    case VariantPropertyType.Color:
                                    {
                                        cloned.SetColor(shaderProp, color);
                                        totalApplied++;
                                        break;
                                    }
                                    case VariantPropertyType.Float:
                                    {
                                        cloned.SetFloat(shaderProp, floatVal);
                                        totalApplied++;
                                        break;
                                    }
                                    case VariantPropertyType.Skip:
                                        break;
                                }
                            }
                        }

                        break;
                    }
                }

                if (anySlotChanged)
                    renderer.sharedMaterials = mats;
            }

            if (exemptSkipped > 0)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"variant-exempt-{partName}",
                    $"Part '{partName}' pid={persistentId}: variant texture rules skipped " +
                    $"{exemptSkipped} flag / auto truss material slot(s), as stock does");
            }

            return totalApplied;
        }

        /// <summary>Whether this is a shell of a Decoupler Shroud (<see cref="ProceduralPartCopy"/>). It has
        /// no colliders on the live part.</summary>
        internal static bool IsDecouplerShroud(Transform segment)
            => segment.parent != null && segment.parent.name == ProceduralPartShape.ShroudObjectName;

        /// <summary>
        /// Stock <c>ModulePartVariants.OnAwake</c> (KSP 1.12.5, decompiled) leaves out of the
        /// variant material list every material whose lowercased name contains "flag" or
        /// "auto truss", so a variant's TEXTURE rules never re-skin a flag decal or the auto
        /// truss.
        /// </summary>
        internal static bool IsVariantExemptMaterial(string materialName)
        {
            if (string.IsNullOrEmpty(materialName))
                return false;
            string lower = materialName.ToLowerInvariant();
            return lower.Contains("flag") || lower.Contains("auto truss");
        }

        /// <summary>
        /// Fallback shader lookup: searches renderer materials for a shader matching by name.
        /// Handles KSP shaders (e.g., "KSP/Emissive Specular") that exist on loaded materials
        /// but aren't findable via Shader.Find().
        /// </summary>
        private static Shader FindShaderOnRenderers(Renderer[] renderers, string shaderName)
        {
            if (renderers == null || string.IsNullOrEmpty(shaderName)) return null;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                var mats = renderers[i].sharedMaterials;
                if (mats == null) continue;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] != null && mats[m].shader != null &&
                        string.Equals(mats[m].shader.name, shaderName, System.StringComparison.Ordinal))
                        return mats[m].shader;
                }
            }
            return null;
        }

        /// <summary>
        /// Checks whether a transform is enabled by the selected variant's GAMEOBJECTS rules.
        /// Walks up from the transform to modelRoot, checking each ancestor against the rules.
        /// Returns true if no rule matches (default include). Used by mesh renderer filtering
        /// and FX transform filtering (#242c). Stock <c>PartVariant.FindChild</c> (KSP 1.12.5, decompiled)
        /// switches only the FIRST transform of a rule's name, so a later one of the same name (the end cap
        /// Tantares adds as a second MODEL, its mesh called mesh1 too) follows no rule, and neither does a
        /// model root whose path ends in a rule's name while an object of the model bears that exact name
        /// (DSEV's landing frame: the model K2LandingFrame holds the objects K2LandingFrame and K2EngineFrame).
        /// </summary>
        internal static bool IsRendererEnabledByVariantRule(
            Transform targetTransform,
            Transform modelRoot,
            Dictionary<string, bool> gameObjectStates,
            out string matchedRuleName,
            out bool matchedRuleEnabled)
        {
            matchedRuleName = null;
            matchedRuleEnabled = true;

            if (targetTransform == null || gameObjectStates == null || gameObjectStates.Count == 0)
                return true;

            // Build ancestor name list from transform up to modelRoot
            var ancestorNames = new List<string>();
            NamesInModel model = ModelNames(modelRoot);
            Transform current = targetTransform;
            while (current != null)
            {
                string name = current.name;
                bool unruled = gameObjectStates.ContainsKey(name) ? model.Later.Contains(current)
                    : IsShortNameTaken(name, gameObjectStates, model.Names);
                ancestorNames.Add(unruled ? null : name);
                if (current == modelRoot)
                    break;
                current = current.parent;
            }

            return IsAncestorChainEnabledByVariantRule(
                ancestorNames, gameObjectStates,
                out matchedRuleName, out matchedRuleEnabled);
        }

        /// <summary>The names a part model holds, and its transforms whose name an earlier one already has.</summary>
        private sealed class NamesInModel
        {
            public readonly HashSet<string> Names = new HashSet<string>(System.StringComparer.Ordinal);
            public readonly HashSet<Transform> Later = new HashSet<Transform>();
        }

        // By the model's instance id (a prefab's hierarchy never changes). Cleared with ClearAnimateHeatCache.
        private static readonly Dictionary<int, NamesInModel> modelNamesCache = new Dictionary<int, NamesInModel>();

        private static NamesInModel ModelNames(Transform modelRoot)
        {
            if (modelRoot == null) return new NamesInModel();
            int id = modelRoot.GetInstanceID();
            if (modelNamesCache.TryGetValue(id, out NamesInModel model)) return model;
            model = new NamesInModel();
            Transform[] all = modelRoot.GetComponentsInChildren<Transform>(true);
            string[] names = System.Array.ConvertAll(all, t => t.name);
            model.Names.UnionWith(names);
            foreach (int i in IndexesOfLaterNamesakes(names)) model.Later.Add(all[i]);
            modelNamesCache[id] = model;
            return model;
        }

        /// <summary>Pure: whether the last part of a model root's path is a rule's name that an object of the
        /// model bears exactly. Stock then switches that object, never the root.</summary>
        internal static bool IsShortNameTaken(
            string name, Dictionary<string, bool> gameObjectStates, ICollection<string> namesInModel)
        {
            string shortName = ExtractShortTransformName(name);
            return shortName != null && gameObjectStates.ContainsKey(shortName) && namesInModel.Contains(shortName);
        }

        /// <summary>Pure: the positions whose name stands earlier in the list too (exact, as stock compares).</summary>
        internal static List<int> IndexesOfLaterNamesakes(IList<string> names)
        {
            var seen = new HashSet<string>(System.StringComparer.Ordinal);
            var later = new List<int>();
            for (int i = 0; i < names.Count; i++)
                if (!seen.Add(names[i])) later.Add(i);
            return later;
        }

        // Per part model, the renderers whose material a variant replaces by its earlier namesake's; null
        // for the usual model without one. Cleared with modelNamesCache.
        private static readonly Dictionary<int, List<KeyValuePair<Transform, Material>>> namesakeMaterialsCache =
            new Dictionary<int, List<KeyValuePair<Transform, Material>>>();

        /// <summary>
        /// Stock <c>PartVariant.TryCopyMaterial</c> keeps one material of each name, the first in the
        /// model's order, and <c>ModulePartVariants.ApplyVariant</c> writes that one's shader and values to
        /// every first material of the name (KSP 1.12.5, decompiled), whichever variant is chosen. A model
        /// with two unlike materials of one name (MOLE's MOBL, both called MOLEWhite) so loses the second
        /// on every live part, and here on its ghost.
        /// </summary>
        private static void ApplyVariantNamesakeMaterials(
            Transform modelRoot, Dictionary<Transform, Transform> cloneMap, string partName, uint persistentId)
        {
            List<KeyValuePair<Transform, Material>> replaced = NamesakeMaterials(modelRoot);
            for (int i = 0; replaced != null && i < replaced.Count; i++)
            {
                Transform source = replaced[i].Key;
                if (!cloneMap.TryGetValue(source, out Transform cloned) || cloned == null) continue;
                Renderer renderer = cloned.GetComponent<Renderer>();
                Material[] mats = renderer != null ? renderer.sharedMaterials : null;
                // A mod's switch has already given it another one.
                if (mats == null || mats.Length == 0
                    || !ReferenceEquals(mats[0], source.GetComponent<Renderer>().sharedMaterial)) continue;
                mats[0] = replaced[i].Value;
                renderer.sharedMaterials = mats;
                ParsekLog.VerboseRateLimited("GhostVisual", $"variant-namesake-{partName}-{source.name}",
                    $"Part '{partName}' pid={persistentId}: '{source.name}' wears the first material named " +
                    $"'{replaced[i].Value.name}' of the model, as stock's variants write it", 60.0);
            }
        }

        private static List<KeyValuePair<Transform, Material>> NamesakeMaterials(Transform modelRoot)
        {
            if (modelRoot == null) return null;
            int id = modelRoot.GetInstanceID();
            if (namesakeMaterialsCache.TryGetValue(id, out List<KeyValuePair<Transform, Material>> replaced)) return replaced;
            // Stock's order: depth first, one renderer an object.
            List<Renderer> all = modelRoot.GetComponentsInChildren<Renderer>(true)
                .Where(r => r.sharedMaterial != null).GroupBy(r => r.transform).Select(g => g.First()).ToList();
            int[] first = FirstOfEachName(all.ConvertAll(r => r.sharedMaterial.name));
            for (int i = 0; i < first.Length; i++)
            {
                Material own = all[i].sharedMaterial, kept = all[first[i]].sharedMaterial;
                if (first[i] == i || ReferenceEquals(own, kept)
                    || (own.shader == kept.shader && own.ComputeCRC() == kept.ComputeCRC())) continue;
                if (replaced == null) replaced = new List<KeyValuePair<Transform, Material>>();
                replaced.Add(new KeyValuePair<Transform, Material>(all[i].transform, kept));
            }
            namesakeMaterialsCache[id] = replaced;
            return replaced;
        }

        /// <summary>Pure: for each material name the position of the first of that name, which a variant
        /// writes to it; its own position where stock leaves it alone
        /// (<see cref="IsVariantExemptMaterial"/>).</summary>
        internal static int[] FirstOfEachName(IList<string> names)
        {
            var seen = new Dictionary<string, int>(System.StringComparer.Ordinal);
            var first = new int[names.Count];
            for (int i = 0; i < names.Count; i++)
            {
                if (!seen.TryGetValue(names[i], out first[i])) seen[names[i]] = first[i] = i;
                if (IsVariantExemptMaterial(names[i])) first[i] = i;
            }
            return first;
        }

        /// <summary>
        /// Pure matching logic: given a list of ancestor names (bottom-up, from transform
        /// to modelRoot) and GAMEOBJECTS rules, returns whether the transform is enabled.
        /// Stock ModulePartVariants applies each rule as GameObject.SetActive, and a
        /// GameObject renders only when every ancestor is active, so ANY matching rule
        /// set to false in the chain disables the transform, even when a deeper rule
        /// enables it (ReStock's LV-T45 Size1 variant enables Frame_Boat under a disabled
        /// LV_T45_Boattail). The out values name the deciding rule: the deepest disabling
        /// rule, else the deepest matching enabling rule. Returns true if no rule matches
        /// (default include). Extracted for unit testability without Unity (#242c).
        /// </summary>
        internal static bool IsAncestorChainEnabledByVariantRule(
            List<string> ancestorNamesBottomUp,
            Dictionary<string, bool> gameObjectStates,
            out string matchedRuleName,
            out bool matchedRuleEnabled)
        {
            matchedRuleName = null;
            matchedRuleEnabled = true;

            if (ancestorNamesBottomUp == null || ancestorNamesBottomUp.Count == 0 ||
                gameObjectStates == null || gameObjectStates.Count == 0)
                return true;

            string firstEnabledRule = null;
            for (int i = 0; i < ancestorNamesBottomUp.Count; i++)
            {
                string name = ancestorNamesBottomUp[i];
                string ruleName = null;
                bool enabled;

                if (name != null && gameObjectStates.TryGetValue(name, out enabled))
                {
                    ruleName = name;
                }
                else
                {
                    // Multi-MODEL parts: KSP names model roots with the full GameDatabase path
                    // plus "(Clone)" suffix (e.g. "SquadExpansion/.../Shroud3x0(Clone)").
                    // Variant GAMEOBJECTS rules use short names (e.g. "Shroud3x0").
                    // Try matching the last path segment after stripping "(Clone)".
                    string shortName = ExtractShortTransformName(name);
                    if (shortName == null || !gameObjectStates.TryGetValue(shortName, out enabled))
                        continue;
                    ruleName = shortName;
                }

                if (!enabled)
                {
                    matchedRuleName = ruleName;
                    matchedRuleEnabled = false;
                    return false;
                }
                if (firstEnabledRule == null)
                    firstEnabledRule = ruleName;
            }

            if (firstEnabledRule != null)
            {
                matchedRuleName = firstEnabledRule;
                matchedRuleEnabled = true;
            }
            return true;
        }
    }
}
