using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The ghost's lamps that are switched by number (<see cref="ModPartLamps"/>): every module of the
    /// part with a <see cref="ModPartStateFamily.Lamp"/> row, and the lamp behind Kerbetrotter's
    /// choice of lamp looks. Nothing on a part without one, so a part
    /// whose lamp mod is no longer installed builds as its prefab is now, dark.
    /// </summary>
    internal static partial class GhostVisualBuilder
    {
        /// <summary>The layer of the planets as seen from afar, which the light mods keep their lights off.</summary>
        private const int ScaledSceneryLayer = 10;

        private static void BuildModLamps(
            Part prefab, ConfigNode partNode, Transform partRoot, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName,
            List<ColorChangerGhostInfo> colorChangers, ref SynthesizedMotionGhostInfos synth)
        {
            List<string> names = ModPartModulePoll.ModuleNames(prefab);
            int stockLamp = ModPartLamps.StockLampIndex(prefab);
            int lookModule = names.IndexOf(ModPartModuleTable.KerbetrotterMultiLight);
            int lookLamp = lookModule < 0 ? -1 : LightGroupChangerIndex(prefab);
            List<ModLampGhostInfo> lamps = null;
            ModLampGlow sharedLens = null;
            for (int m = 0; m < names.Count; m++)
            {
                // A lamp with a look to choose is recorded as the stock lamp it is; its lights are built here.
                bool numbered = ModPartLamps.IsLampModule(names[m], partName);
                if (!numbered && (m != lookLamp || m != stockLamp)) continue;
                PartModule module = prefab.Modules[m];
                int sameBefore = CountNamed(names, names[m], m);
                ConfigNode saved = FindModuleNode(partNode, names[m], sameBefore);
                ModPartModuleTable.TryGetRow(names[m], ModPartStateFamily.Lamp, out ModPartModuleRow row);
                ModLampGhostInfo info = module is ModuleLight light
                    ? BuildModuleLightLamp(light, saved, modelRoot, modelNode, cloneMap, ref sharedLens)
                    : names[m] == ModPartModuleTable.NavLightModuleName
                        ? BuildNavLamp(module, saved, partRoot, modelRoot, cloneMap)
                        : row?.clipField != null
                        ? BuildClipLamp(prefab, module, row, saved, FindModuleNode(prefab.partInfo?.partConfig, names[m], sameBefore),
                            modelRoot, modelNode, cloneMap)
                        : names[m] == ModPartModuleTable.StatusLight
                        ? BuildStatusLamp(module, modelRoot, cloneMap)
                        : IsColorChangerName(names[m])
                            ? BuildColorChangerLamp(module, names.Take(m + 1).Count(IsColorChangerName),
                                m == lookLamp ? prefab.Modules[lookModule] : null, modelRoot, modelNode, cloneMap, colorChangers)
                            : null;
                if (info == null || (info.lights.Count == 0 && info.glow == null))
                {
                    LogModPartMiss(partName, persistentId, names[m], "no light and no lens on the ghost");
                    continue;
                }
                info.partPersistentId = persistentId;
                info.lamp = m == stockLamp ? 0 : ModPartLamps.Number(m);
                info.savedLamp = numbered ? ModPartLamps.Number(m) : 0;
                if (lamps == null) lamps = new List<ModLampGhostInfo>();
                lamps.Add(info);
                ParsekLog.VerboseRateLimited("GhostVisual", $"mod-lamp-{partName}-{m}",
                    string.Format(CultureInfo.InvariantCulture,
                        "    Mod lamp '{0}' pid={1}: module={2} lamp={3} lights={4} lens={5} flashes={6} on={7} off={8} interval={9}",
                        partName, persistentId, names[m], info.lamp, info.lights.Count,
                        info.glow?.materials?.Count ?? 0, info.flashes, info.flashOn, info.flashOff, info.interval), 60.0);
            }
            if (lamps == null) return;
            GhostPlaybackLogic.ResetModLamps(lamps);
            if (synth == null) synth = new SynthesizedMotionGhostInfos();
            synth.modLamps = lamps;
        }

        /// <summary>One ModuleLight of a part with several: its own lights by name, and the lens all of
        /// them write.</summary>
        private static ModLampGhostInfo BuildModuleLightLamp(
            ModuleLight module, ConfigNode saved, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, ref ModLampGlow lens)
        {
            Color color = ResolveLightOnColor(saved, module.lightR, module.lightG, module.lightB);
            var info = new ModLampGhostInfo
            {
                lights = new List<Light>(), onIntensities = new List<float>(),
                brightenSpeed = module.lightBrightenSpeed, dimSpeed = module.lightDimSpeed,
                animationDim = module.useAnimationDim,
            };
            foreach (Light source in modelRoot.GetComponentsInChildren<Light>(true))
            {
                if (!IsModuleLightDriven(source.gameObject.name, module.lightName)) continue;
                Light light = CopyLampLight(source, modelRoot, modelNode, cloneMap);
                light.color = color;
                light.range = ResolveLightOverride(saved, LightRangeOverrideKey, source.range);
                light.spotAngle = ResolveLightOverride(saved, SpotAngleOverrideKey, source.spotAngle);
                info.lights.Add(light);
                info.onIntensities.Add(ModuleLightSettledIntensity);
            }
            if (lens == null)
            {
                List<Material> materials = CloneFirstMaterialOfNamedRenderer(
                    modelRoot, cloneMap, module.lightMeshRendererName, "_EmissiveColor", fallbackToFirstRenderer: true);
                if (materials != null)
                    lens = new ModLampGlow { materials = materials.ConvertAll(material => new ColorChangerMaterialState
                    {
                        material = material, offColor = Color.black, onColor = color,
                    }) };
            }
            info.glow = lens;
            return info;
        }

        /// <summary>
        /// A lamp a clip lights (Wild Blue's <c>WBILight</c> and <c>MOLEModuleLight</c>, or a stock
        /// animation). A Wild Blue module gives every light of the part the player's colour and strength;
        /// its clip then runs and leaves the lights it brightens at its own end.
        /// </summary>
        private static ModLampGhostInfo BuildClipLamp(
            Part prefab, PartModule module, ModPartModuleRow row, ConfigNode saved, ConfigNode config, Transform modelRoot,
            Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            ModClipSamples clip = GetModClipSamples(modelRoot, ProceduralPartCopy.CacheName(prefab),
                ModPartMember.ReadText(module, row.clipField));
            bool chosen = TryReadLampChoice(module, saved, config, out Color color, out float strength);
            var info = new ModLampGhostInfo
            {
                lights = new List<Light>(), onIntensities = new List<float>(), clipSeconds = clip?.seconds ?? 0f,
            };
            Light[] sources = modelRoot.GetComponentsInChildren<Light>(true);
            for (int i = 0; i < sources.Length; i++)
            {
                float lit = strength;
                if (clip != null && clip.lights.TryGetValue(i, out float atEnd)) lit = atEnd;
                else if (!chosen) continue;
                if (lit <= 0f) continue;
                Light light = CopyLampLight(sources[i], modelRoot, modelNode, cloneMap);
                if (chosen) light.color = color;
                info.lights.Add(light);
                info.onIntensities.Add(lit);
            }
            info.glow = BuildClipGlow(clip, chosen ? ModPartMember.ReadText(module, "colorPanelName") : null, color,
                modelRoot, modelNode, cloneMap);
            return info;
        }

        /// <summary>Pure over the module and its nodes: the colour and the strength of a Wild Blue lamp. False
        /// for a module that has no colour to choose.</summary>
        internal static bool TryReadLampChoice(
            object module, ConfigNode saved, ConfigNode config, out Color color, out float strength)
        {
            color = Color.white;
            strength = 0f;
            if (!TryReadSaved(saved, module, "red", out float red) || !TryReadSaved(saved, module, "green", out float green)
                || !TryReadSaved(saved, module, "blue", out float blue)) return false;
            color = new Color(red, green, blue, 1f);
            // WBILight keeps the config's intensity in a field it does not save, and has no light without one.
            TryReadSaved(config, module, "intensity", out float intensity);
            // -1: a level nobody has set.
            bool levelSet = TryReadSaved(saved, module, "level", out float level) && level >= 0f;
            strength = intensity * (levelSet ? level : 1f);
            return true;
        }

        /// <summary>The surfaces a lamp's clip lights, from the clip's start to its end. The panel the module
        /// names takes the lamp's colour.</summary>
        private static ModLampGlow BuildClipGlow(
            ModClipSamples clip, string colorPanel, Color color, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap)
        {
            var materials = new List<ColorChangerMaterialState>();
            var owned = new HashSet<Material>();
            Renderer[] renderers = modelRoot.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; clip != null && i < clip.colors.Count; i++)
            {
                ModClipTrack track = clip.colors[i];
                Color dark = track.colors[0], lit = track.colors[track.colors.Length - 1];
                if (track.property != "_EmissiveColor" || !IsAnimatedColor(dark, lit)) continue;
                Material material = OwnModClipMaterial(track, modelRoot, modelNode, cloneMap, owned, ref renderers);
                if (material == null) continue;
                if (!string.IsNullOrEmpty(colorPanel) && renderers[track.index].name == colorPanel)
                {
                    dark = new Color(color.r, color.g, color.b, dark.a);
                    lit = new Color(color.r, color.g, color.b, lit.a);
                }
                materials.Add(new ColorChangerMaterialState { material = material, offColor = dark, onColor = lit });
            }
            return materials.Count > 0 ? new ModLampGlow { materials = materials } : null;
        }

        /// <summary>A stock status light (<c>ModuleStatusLight.OnStart</c>, decompiled): the lens it names,
        /// in its two colours. The parts of its row have no Unity light.</summary>
        private static ModLampGhostInfo BuildStatusLamp(
            PartModule module, Transform modelRoot, Dictionary<Transform, Transform> cloneMap)
        {
            string property = ModPartMember.ReadText(module, "lightMatPropertyName");
            Color off = HtmlColor(ModPartMember.ReadText(module, "colorOff")), on = HtmlColor(ModPartMember.ReadText(module, "colorOn"));
            List<Material> materials = CloneFirstMaterialOfNamedRenderer(modelRoot, cloneMap,
                ModPartMember.ReadText(module, "lightMeshRendererName"), property, fallbackToFirstRenderer: false);
            return new ModLampGhostInfo
            {
                lights = new List<Light>(), onIntensities = new List<float>(),
                glow = materials == null ? null : new ModLampGlow
                {
                    property = property, materials = materials.ConvertAll(material => new ColorChangerMaterialState
                    {
                        material = material, offColor = off, onColor = on,
                    }),
                },
            };
        }

        private static Color HtmlColor(string text)
            => ColorUtility.TryParseHtmlString(text, out Color color) ? color : default(Color);

        /// <summary>The ghost's copy of a model's light, off.</summary>
        private static Light CopyLampLight(
            Light source, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            Light light = MirrorTransformChain(source.transform, modelRoot, modelNode, cloneMap)
                .gameObject.AddComponent<Light>();
            light.type = source.type;
            light.color = source.color;
            light.range = source.range;
            light.spotAngle = source.spotAngle;
            light.cullingMask = source.cullingMask;
            light.cookie = source.cookie;
            light.cookieSize = source.cookieSize;
            light.renderMode = source.renderMode;
            light.shadows = LightShadows.None;
            light.enabled = false;
            return light;
        }

        /// <summary>Pure: whether a module of this name writes colours as stock's ModuleColorChanger does.</summary>
        internal static bool IsColorChangerName(string moduleName)
            => moduleName == ModPartModuleTable.ColorChangerModuleName || moduleName == ModPartModuleTable.KerbetrotterLight;

        /// <summary>The colour changer whose brightness Kerbetrotter's lamp looks follow: the part's first in
        /// the Light action group (<c>ModuleKerbetrotterMultiLight.OnStart</c>, decompiled); -1 for none.</summary>
        private static int LightGroupChangerIndex(Part prefab)
        {
            for (int m = 0; m < prefab.Modules.Count; m++)
                if (prefab.Modules[m] is ModuleColorChanger changer && changer.defaultActionGroup == KSPActionGroup.Light)
                    return m;
            return -1;
        }

        /// <summary>
        /// One colour changer of a part with several lamps: the glow <see cref="BuildColorChangerInfos"/>
        /// made for it, taken over so that only its own switch lights it, and the model's lights that follow
        /// it. Those of every look are built: the look's own pose hides the objects of the others.
        /// </summary>
        private static ModLampGhostInfo BuildColorChangerLamp(
            PartModule module, int changerNumber, PartModule looks, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, List<ColorChangerGhostInfo> colorChangers)
        {
            var info = new ModLampGhostInfo { lights = new List<Light>(), onIntensities = new List<float>() };
            var holders = new List<string>();
            if (module.moduleName == ModPartModuleTable.KerbetrotterLight)
                holders.AddRange((ModPartMember.ReadText(module, "lightTransforms") ?? string.Empty).Split(','));
            if (looks != null)
                holders.AddRange((ModPartMember.ReadText(looks, "transforms") ?? string.Empty).Split(',').Select(n => n.Trim()));
            foreach (Light source in holders.Where(n => n.Length > 0).Distinct()
                .SelectMany(n => SwitchedTransforms(modelRoot, n, true))
                .SelectMany(t => t.GetComponentsInChildren<Light>(true)).Distinct())
            {
                info.lights.Add(CopyLampLight(source, modelRoot, modelNode, cloneMap));
                info.onIntensities.Add(source.intensity);
            }
            int own = colorChangers == null ? -1
                : colorChangers.FindIndex(c => c.isCabinLight && c.changerNumber == changerNumber);
            if (own < 0) return info;
            info.glow = new ModLampGlow { property = colorChangers[own].shaderProperty, materials = colorChangers[own].materials };
            colorChangers.RemoveAt(own);
            return info;
        }

        /// <summary>
        /// An Aviation Lights lamp (<c>ModuleNavLight.Start</c>, decompiled): one light the module makes
        /// itself, at an offset from the part, and the lenses it names. The player sets its colour,
        /// strength, range and rhythm in the editor, and the ship saves them.
        /// </summary>
        private static ModLampGhostInfo BuildNavLamp(
            PartModule module, ConfigNode saved, Transform partRoot, Transform modelRoot,
            Dictionary<Transform, Transform> cloneMap)
        {
            Vector3 rgb = ReadNavVector(module, saved, "Color", Vector3.one);
            var color = new Color(Mathf.Clamp01(rgb.x), Mathf.Clamp01(rgb.y), Mathf.Clamp01(rgb.z));
            float spotAngle = Mathf.Clamp(ReadNavFloat(module, null, "SpotAngle", 0f), 0f, 179f);
            bool spot = spotAngle > 0f && !string.Equals(
                saved?.GetValue("spotLight") ?? ModPartMember.ReadText(module, "spotLight"), "False",
                StringComparison.OrdinalIgnoreCase);

            var holder = new GameObject("parsek_nav_lamp");
            holder.transform.SetParent(partRoot, false);
            holder.transform.localPosition = ReadNavVector(module, null, "LightOffset", Vector3.zero);
            holder.transform.localRotation = Quaternion.Euler(ReadNavVector(module, null, "LightRotation", Vector3.zero));
            Light light = AddModPointLight(holder, color);
            if (spot)
            {
                light.type = LightType.Spot;
                light.spotAngle = spotAngle;
            }
            light.range = Mathf.Max(ReadNavFloat(module, saved, "Range", 10f), 0f);

            List<ColorChangerMaterialState> lenses = null;
            string lensNames = ModPartMember.ReadText(module, "LensTransform") ?? string.Empty;
            foreach (string name in lensNames.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                List<Material> materials = CloneFirstMaterialOfNamedRenderer(
                    modelRoot, cloneMap, name.Trim(), "_EmissiveColor", fallbackToFirstRenderer: false);
                for (int i = 0; materials != null && i < materials.Count; i++)
                {
                    if (materials[i].HasProperty("_Color")) materials[i].SetColor("_Color", color);
                    materials[i].SetColor("_EmissiveColor", Color.black);
                    if (lenses == null) lenses = new List<ColorChangerMaterialState>();
                    lenses.Add(new ColorChangerMaterialState
                    {
                        material = materials[i], offColor = Color.black, onColor = color,
                    });
                }
            }
            return new ModLampGhostInfo
            {
                lights = new List<Light> { light },
                onIntensities = new List<float> { Mathf.Clamp(ReadNavFloat(module, saved, "Intensity", 0.5f), 0f, 8f) },
                glow = lenses != null ? new ModLampGlow { materials = lenses } : null,
                flashes = true,
                flashOn = ReadNavFloat(module, saved, "FlashOn", 0.5f),
                flashOff = ReadNavFloat(module, saved, "FlashOff", 1.5f),
                interval = ReadNavFloat(module, saved, "Interval", 1f),
            };
        }

        /// <summary>Pure over the module: a number the ship saved, else the part's own.</summary>
        internal static float ReadNavFloat(object module, ConfigNode saved, string field, float fallback)
        {
            if (!ModPartMember.TryReadFloat(module, field, out float own)) own = fallback;
            float value = ReadFloatOr(saved, field, own);
            return float.IsNaN(value) || float.IsInfinity(value) ? own : value;
        }

        /// <summary>The same for a vector.</summary>
        internal static Vector3 ReadNavVector(object module, ConfigNode saved, string field, Vector3 fallback)
        {
            if (TryParseVector3(saved?.GetValue(field), out Vector3 value)) return value;
            return ModPartMember.TryReadVector(module, field, out value) ? value : fallback;
        }

        /// <summary>Surface Mounted Lights' <c>ModuleLightEva</c> saves the range and the beam angle the
        /// player gave a lamp; -1 is none.</summary>
        internal const string LightRangeOverrideKey = "lightRangeOverride";
        internal const string SpotAngleOverrideKey = "spotAngleOverride";

        /// <summary>Pure: a lamp's saved override above 0, else the model's own value.</summary>
        internal static float ResolveLightOverride(ConfigNode savedLight, string key, float authored)
        {
            float value = ReadFloatOr(savedLight, key, -1f);
            return value > 0f && !float.IsInfinity(value) ? value : authored;
        }
    }
}
