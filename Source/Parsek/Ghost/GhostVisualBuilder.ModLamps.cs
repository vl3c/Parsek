using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The ghost's lamps that are switched by number (<see cref="ModPartLamps"/>): every module of the
    /// part with a <see cref="ModPartStateFamily.Lamp"/> row. Nothing on a part without one, so a part
    /// whose lamp mod is no longer installed builds as its prefab is now, dark.
    /// </summary>
    internal static partial class GhostVisualBuilder
    {
        /// <summary>The layer Aviation Lights keeps its lights off (<c>cullingMask &amp;= -1025</c>).</summary>
        private const int NavLampHiddenLayer = 10;

        private static void BuildModLamps(
            Part prefab, ConfigNode partNode, Transform partRoot, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName,
            ref SynthesizedMotionGhostInfos synth)
        {
            List<string> names = ModPartModulePoll.ModuleNames(prefab);
            int stockLamp = ModPartLamps.StockLampIndex(prefab);
            List<ModLampGhostInfo> lamps = null;
            ModLampGlow sharedLens = null;
            for (int m = 0; m < names.Count; m++)
            {
                if (!ModPartModuleTable.TryGetRow(names[m], ModPartStateFamily.Lamp, out ModPartModuleRow row)
                    || !row.IsLampOf(partName)) continue;
                PartModule module = prefab.Modules[m];
                ConfigNode saved = FindModuleNode(partNode, names[m], CountNamed(names, names[m], m));
                ModLampGhostInfo info = module is ModuleLight light
                    ? BuildModuleLightLamp(light, saved, modelRoot, modelNode, cloneMap, ref sharedLens)
                    : row.moduleName == ModPartModuleTable.NavLightModuleName
                        ? BuildNavLamp(module, saved, partRoot, modelRoot, cloneMap) : null;
                if (info == null || (info.lights.Count == 0 && info.glow == null))
                {
                    LogModPartMiss(partName, persistentId, row.moduleName, "no light and no lens on the ghost");
                    continue;
                }
                info.partPersistentId = persistentId;
                info.lamp = m == stockLamp ? 0 : ModPartLamps.Number(m);
                info.savedLamp = ModPartLamps.Number(m);
                if (lamps == null) lamps = new List<ModLampGhostInfo>();
                lamps.Add(info);
                ParsekLog.VerboseRateLimited("GhostVisual", $"mod-lamp-{partName}-{m}",
                    string.Format(CultureInfo.InvariantCulture,
                        "    Mod lamp '{0}' pid={1}: module={2} lamp={3} lights={4} lens={5} flashes={6} on={7} off={8} interval={9}",
                        partName, persistentId, row.moduleName, info.lamp, info.lights.Count,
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
                Light light = MirrorTransformChain(source.transform, modelRoot, modelNode, cloneMap)
                    .gameObject.AddComponent<Light>();
                light.type = source.type;
                light.color = color;
                light.range = ResolveLightOverride(saved, LightRangeOverrideKey, source.range);
                light.spotAngle = ResolveLightOverride(saved, SpotAngleOverrideKey, source.spotAngle);
                light.cullingMask = source.cullingMask;
                light.cookie = source.cookie;
                light.cookieSize = source.cookieSize;
                light.renderMode = source.renderMode;
                light.shadows = LightShadows.None;
                light.enabled = false;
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
            Light light = holder.AddComponent<Light>();
            light.type = spot ? LightType.Spot : LightType.Point;
            if (spot) light.spotAngle = spotAngle;
            light.color = color;
            light.range = Mathf.Max(ReadNavFloat(module, saved, "Range", 10f), 0f);
            light.cullingMask &= ~(1 << NavLampHiddenLayer);
            light.shadows = LightShadows.None;
            light.enabled = false;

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
