using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The lights Engine Lighting Relit adds to engines and decouplers. Its two modules sit on the part
    /// prefab (a ModuleManager patch), so a ghost built without the mod has none of this.
    /// </summary>
    internal static partial class GhostVisualBuilder
    {
        internal const string EngineLightModuleName = "EngineLightEffect";
        internal const string DecouplerLightModuleName = "tjs_DecouplerLight";
        /// <summary>The mod's difficulty settings.</summary>
        internal const string EngineLightSettingsTypeName = "EngineLightRelit.EL";
        /// <summary>The mod's upper limits (<c>initEngineLights</c>).</summary>
        private const float EngineLightMaxRange = 12f;

        /// <summary>The light of an engine part, made as the mod makes it: one point light on the part.</summary>
        private static void BuildEngineLight(
            Part prefab, Transform partRoot, uint persistentId, string partName, ref SynthesizedMotionGhostInfos synth)
        {
            if (!HighLogic.LoadedSceneIsFlight || !prefab.Modules.Contains(EngineLightModuleName)) return;
            List<ModuleEngines> engines = prefab.FindModulesImplementing<ModuleEngines>();
            if (engines.Count == 0) return;
            float maxThrust = 0f;
            bool burnsFuel = false;
            for (int i = 0; i < engines.Count; i++)
            {
                maxThrust = Math.Max(maxThrust, engines[i].maxThrust);
                foreach (Propellant propellant in engines[i].propellants) burnsFuel |= IsGlowPropellant(propellant.name);
            }
            PartModule module = prefab.Modules[EngineLightModuleName];
            ReadEngineLightSettings(module.GetType(), out float powerSetting, out float rangeSetting);
            EngineLightPlan plan = ReadEngineLightPlan(module, maxThrust, powerSetting, rangeSetting);
            plan.emissive &= burnsFuel && prefab.FindModuleImplementing<FXModuleAnimateThrottle>() != null;

            var holder = new GameObject("parsek_engine_light");
            holder.transform.SetParent(partRoot, false);
            holder.transform.localPosition = new Vector3(plan.sideX, -plan.exhaustOffset, plan.sideZ);
            Light light = AddModPointLight(holder, plan.exhaust);
            if (synth == null) synth = new SynthesizedMotionGhostInfos();
            if (synth.engineLights == null) synth.engineLights = new List<EngineLightGhostInfo>();
            synth.engineLights.Add(new EngineLightGhostInfo { partPersistentId = persistentId, plan = plan, light = light });
            ParsekLog.VerboseRateLimited("GhostVisual", "engine-light-" + partName,
                string.Format(CultureInfo.InvariantCulture,
                    "    Engine light '{0}' pid={1}: thrust={2:0.#} power={3:0.###} range={4:0.#} glow={5}",
                    partName, persistentId, maxThrust, plan.power, plan.range, plan.emissive), 60.0);
        }

        /// <summary>Pure: a nozzle whose engine burns only these gives no glow light.</summary>
        internal static bool IsGlowPropellant(string name)
            => name != "ElectricCharge" && name != "Xenon" && name != "FSCoolant" && name != "IntakeLqd";

        /// <summary>
        /// Pure over the module: its fields and the player's settings. The keys its configs write without
        /// the leading underscore (<c>lightRange</c>, <c>lightPower</c>) are read by nothing, in the mod too.
        /// </summary>
        internal static EngineLightPlan ReadEngineLightPlan(
            object module, float maxThrust, float powerSetting, float rangeSetting)
        {
            float Read(string field, float fallback) => ReadNavFloat(module, null, field, fallback);
            Color ReadColor(string prefix) => new Color(
                Read(prefix + "Red", 0f), Read(prefix + "Green", 0f), Read(prefix + "Blue", 0f), 1f);
            return new EngineLightPlan
            {
                power = GhostPlaybackLogic.EngineLightPower(Read("_lightPower", 1f), maxThrust, powerSetting),
                range = Mathf.Clamp(Read("_lightRange", 9f), 0f, EngineLightMaxRange) * rangeSetting,
                flicker = Mathf.Clamp(Read("jitterMultiplier", 0.1f), 0f, EngineLightMaxRange),
                exhaustOffset = Read("exhaustOffsetZ", 0f), emissiveOffset = Read("emissiveOffsetZ", 0f),
                sideX = Read("lightOffsetX", 0f), sideZ = Read("lightOffsetY", 0f),
                emissiveMultiplier = Read("engineEmissiveMultiplier", 1.33f),
                emissive = !string.Equals(
                    ModPartMember.ReadText(module, "enableEmissiveLight"), "False", StringComparison.OrdinalIgnoreCase),
                exhaust = ReadColor("exhaust"), emissiveBase = ReadColor("emissive"),
                emissiveLog = ReadColor("emissiveLog"), emissiveQuad = ReadColor("emissiveQuad"),
            };
        }

        private static void ReadEngineLightSettings(Type moduleType, out float power, out float range)
        {
            power = range = 1f;
            Type type = moduleType.Assembly.GetType(EngineLightSettingsTypeName);
            object settings = type != null ? HighLogic.CurrentGame?.Parameters?.CustomParams(type) : null;
            if (settings == null) return;
            power = ReadNavFloat(settings, null, "lightPower", 1f);
            range = ReadNavFloat(settings, null, "lightRange", 1f);
        }

        /// <summary>
        /// The flash of a decoupler that fires, as the mod's <c>tjs_DecouplerLight</c> gives it. It hangs in
        /// the world by itself, since the ghost part is hidden or moves on. False when the part has none.
        /// </summary>
        internal static bool SpawnDecouplerFlash(Transform ghostPart, string partName)
        {
            Part prefab = ResolveAvailablePart(partName)?.partPrefab;
            if (prefab == null || !prefab.Modules.Contains(DecouplerLightModuleName)) return false;
            PartModule module = prefab.Modules[DecouplerLightModuleName];
            float force;
            if (prefab.FindModuleImplementing<ModuleDecouple>() is ModuleDecouple stack)
                force = stack.ejectionForce * ReadNavFloat(module, null, "lightMultiplier", 1f);
            else if (prefab.FindModuleImplementing<ModuleAnchoredDecoupler>() is ModuleAnchoredDecoupler radial)
                force = radial.ejectionForce;
            else return false;
            var root = new GameObject("GhostDecouplerFlash");
            root.transform.position = ghostPart.position;
            Light light = AddModPointLight(root, new Color(ReadNavFloat(module, null, "lightRed", 1f),
                ReadNavFloat(module, null, "lightGreen", 1f), ReadNavFloat(module, null, "lightBlue", 1f)));
            light.range = ReadNavFloat(module, null, "lightRange", 15f);
            light.intensity = force / DecouplerFlashForce;
            light.enabled = true;
            GhostWorldSpaceEmitter.AttachOwn(root);
            UnityEngine.Object.Destroy(root, ReadNavFloat(module, null, "lightDuration", 0.1f));
            return true;
        }

        /// <summary>Ejection force that lights with intensity 1.</summary>
        private const float DecouplerFlashForce = 30f;

        /// <summary>A point light as both light mods make theirs, off, and without shadows.</summary>
        private static Light AddModPointLight(GameObject holder, Color color)
        {
            Light light = holder.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.cullingMask &= ~(1 << ScaledSceneryLayer);
            light.shadows = LightShadows.None;
            light.enabled = false;
            return light;
        }
    }
}
