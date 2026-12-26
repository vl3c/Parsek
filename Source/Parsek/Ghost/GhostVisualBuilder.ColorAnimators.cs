using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    internal static partial class GhostVisualBuilder
    {
        /// <summary>Far Future Technologies' own colour changer (decompiled 1.4.2): every frame it moves
        /// a level towards the one it was last given by <c>animRate</c> a second and writes its curves at
        /// that level, times <c>colorScale</c>, to the first material of the objects it names.</summary>
        internal const string ColorAnimatorModule = "ModuleColorAnimator";
        internal const string AntimatterTankModule = "ModuleAntimatterTank";

        /// <summary>
        /// Colours every ModuleColorAnimator of the part. One an FXModuleThrottleEffects names becomes
        /// a glow of the engine; the others start at their rest colour and are returned by module id,
        /// for <see cref="BuildPulseEngines"/>. Null for a part with none.
        /// </summary>
        private static Dictionary<string, GhostAnimatedColor> BuildColorAnimators(
            ConfigNode partConfig, ConfigNode partNode, Transform ghostModelNode, List<ThrottleGlowDriver> drivers,
            ref HeatGhostInfo heatInfo, LightGhostInfo lightInfo, List<ColorChangerGhostInfo> colorChangerInfos,
            uint persistentId, string partName)
        {
            if (partConfig == null || ghostModelNode == null) return null;
            Dictionary<string, GhostAnimatedColor> undriven = null;
            Dictionary<string, float> lamps = null;
            Renderer[] renderers = null;
            HashSet<Material> perGhost = null;
            int modules = 0, glows = 0, empty = 0;
            foreach (ConfigNode module in partConfig.GetNodes("MODULE"))
            {
                if (module.GetValue("name") != ColorAnimatorModule) continue;
                if (modules++ == 0)
                {
                    lamps = AntimatterLampLevels(partConfig, partNode);
                    renderers = ghostModelNode.GetComponentsInChildren<Renderer>(true);
                    perGhost = new HashSet<Material>(
                        CollectPartOwnedMaterialProperties(heatInfo, lightInfo, colorChangerInfos).Keys);
                }
                var animated = new GhostAnimatedColor
                {
                    moduleId = module.GetValue("moduleID") ?? "",
                    colors = BindAnimatedColors(module, renderers, perGhost),
                };
                if (animated.colors.Count == 0) empty++;
                lamps.TryGetValue(animated.moduleId, out float level);
                GhostPlaybackLogic.WriteAnimatedColor(animated, level);
                ThrottleGlowDriver driver = FindThrottleGlowDriver(drivers, animated.moduleId);
                if (driver == null)
                {
                    if (undriven == null) undriven = new Dictionary<string, GhostAnimatedColor>(StringComparer.Ordinal);
                    if (!undriven.ContainsKey(animated.moduleId)) undriven.Add(animated.moduleId, animated);
                    continue;
                }
                if (animated.colors.Count == 0) continue;
                NozzleGlowInfo glow = NewColorAnimatorGlow(persistentId, driver, module,
                    ReadPersistedGlowLevel(partNode, nameof(FXModuleThrottleEffects), driver.ordinal, "state", false));
                glow.colors = animated.colors;
                AddNozzleGlow(ref heatInfo, glow, persistentId);
                glows++;
            }
            if (modules > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", $"color-animator-{partName}",
                    $"    Colour animators '{partName}' pid={persistentId}: modules={modules} engineGlows={glows} " +
                    $"lamps={lamps.Count} noMaterial={empty}", 60.0);
            return undriven;
        }

        /// <summary>Pure: the glow of a ModuleColorAnimator an FXModuleThrottleEffects drives. Only the
        /// animator writes the colour, whatever the order of the two modules in the part.</summary>
        internal static NozzleGlowInfo NewColorAnimatorGlow(
            uint persistentId, ThrottleGlowDriver driver, ConfigNode module, float persistedState)
        {
            NozzleGlowInfo glow = NewThrottleGlow(persistentId, driver, new ThrottleGlowCurve
            {
                moduleId = module.GetValue("moduleID") ?? "",
                animRate = ParseFloatOr(module.GetValue("animRate"), 0f),
                useRate = true,
                samples = SampleColorAnimator(module),
            }, persistedState, false);
            glow.moduleName = ColorAnimatorModule;
            glow.rampsToLevel = true;
            glow.setterOrder = 0;
            glow.rampOrder = int.MaxValue;
            return glow;
        }

        /// <summary>Pure: the module's four curves times its scale, evenly sampled from 0 to 1.</summary>
        internal static Color[] SampleColorAnimator(ConfigNode module)
        {
            float scale = ParseFloatOr(module.GetValue("colorScale"), 1f);
            List<WaterfallCurveKey> r = WaterfallLightFxPlan.ParseStockCurve(module.GetNode("redCurve"));
            List<WaterfallCurveKey> g = WaterfallLightFxPlan.ParseStockCurve(module.GetNode("greenCurve"));
            List<WaterfallCurveKey> b = WaterfallLightFxPlan.ParseStockCurve(module.GetNode("blueCurve"));
            List<WaterfallCurveKey> a = WaterfallLightFxPlan.ParseStockCurve(module.GetNode("alphaCurve"));
            var samples = new Color[NozzleGlowSampleCount];
            for (int n = 0; n < samples.Length; n++)
            {
                float t = n / (float)(samples.Length - 1);
                samples[n] = new Color(
                    WaterfallLightFxPlan.EvaluateCurve(r, t) * scale, WaterfallLightFxPlan.EvaluateCurve(g, t) * scale,
                    WaterfallLightFxPlan.EvaluateCurve(b, t) * scale, WaterfallLightFxPlan.EvaluateCurve(a, t) * scale);
            }
            return samples;
        }

        private static List<NozzleGlowColor> BindAnimatedColors(
            ConfigNode module, Renderer[] renderers, HashSet<Material> perGhost)
        {
            var colors = new List<NozzleGlowColor>();
            string property = module.GetValue("shaderProperty");
            string[] names = (module.GetValue("includedTransformList") ?? "")
                .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (string.IsNullOrEmpty(property) || names.Length == 0) return colors;
            Color[] samples = SampleColorAnimator(module);
            for (int r = 0; r < renderers.Length; r++)
            {
                if (renderers[r] == null || Array.IndexOf(names, renderers[r].name) < 0) continue;
                // Renderer.material, which the module writes, is the first slot.
                Material[] slots = renderers[r].sharedMaterials;
                if (slots.Length == 0 || slots[0] == null || !slots[0].HasProperty(property)) continue;
                if (!perGhost.Contains(slots[0]))
                {
                    slots[0] = GhostAssetOwner.CopyMaterial(slots[0], renderers[r]);
                    renderers[r].sharedMaterials = slots;
                    perGhost.Add(slots[0]);
                }
                colors.Add(new NozzleGlowColor { material = slots[0], property = property, samples = samples });
            }
            return colors;
        }

        /// <summary>
        /// Pure: the level of each lamp of an antimatter tank from the snapshot, by animator id; empty
        /// for another part. <c>ModuleAntimatterTank.FixedUpdate</c>: the green lamp while the tank holds
        /// fuel and its containment is on, else the red one. The alert lamp only blinks in a tank that
        /// is blowing up.
        /// </summary>
        internal static Dictionary<string, float> AntimatterLampLevels(ConfigNode partConfig, ConfigNode partNode)
        {
            var levels = new Dictionary<string, float>(StringComparer.Ordinal);
            ConfigNode tank = FindModuleNode(partConfig, AntimatterTankModule, 0);
            if (tank == null) return levels;
            bool contained = ParseFloatOr(tank.GetValue("ContainmentCost"), 0f) > 0f
                && ParseBoolOr(FindModuleNode(partNode, AntimatterTankModule, 0)?.GetValue("ContainmentEnabled"), true)
                && ResourceFill(partNode, tank.GetValue("FuelName")) > 0f;
            levels[tank.GetValue("OnLightAnimatorName") ?? ""] = contained ? 1f : 0f;
            levels[tank.GetValue("OffLightAnimatorName") ?? ""] = contained ? 0f : 1f;
            return levels;
        }

        /// <summary>
        /// The lamps of a fusion reactor, alone or in an engine (<c>FusionReactor.HandleUI</c> and
        /// <c>RechargeCapacitors</c>, decompiled): green while it runs, else red with one blue lamp more
        /// a step of its charge, which starting it uses up. The recorded reactor state switches them; the
        /// charge and the lamp of the fuel mode are those of the snapshot.
        /// </summary>
        private static void AppendFusionReactorLamps(
            Part prefab, ConfigNode partNode, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName,
            ref List<ColorChangerGhostInfo> infos)
        {
            if (!TryFindModPartModule(prefab, ModPartStateFamily.Light, out _, out ModPartModuleRow row)
                || !ModPartModuleTable.IsFusionReactor(row.moduleName)) return;
            ConfigNode config = FindModuleNode(prefab.partInfo?.partConfig, row.moduleName, 0);
            if (config == null) return;
            ConfigNode saved = FindModuleNode(partNode, row.moduleName, 0);

            var materials = new List<ColorChangerMaterialState>();
            void Lamp(Transform ghost, Color off, Color on)
            {
                Renderer renderer = ghost != null ? ghost.GetComponent<Renderer>() : null;
                Material[] slots = renderer != null ? renderer.sharedMaterials : null;
                if (slots == null || slots.Length == 0 || slots[0] == null || !slots[0].HasProperty(FusionLampProperty)) return;
                slots[0] = GhostAssetOwner.CopyMaterial(slots[0], renderer);
                slots[0].SetColor(FusionLampProperty, off);
                renderer.sharedMaterials = slots;
                materials.Add(new ColorChangerMaterialState { material = slots[0], offColor = off, onColor = on });
            }
            Transform Named(string field, string fallback) => ResolveModPartTransform(
                config.GetValue(field) ?? fallback, modelRoot, modelNode, cloneMap, out _);

            Lamp(Named("OnLightTransformName", "Lights_On"), Color.black, new Color(0f, 1f, 0f, 0.4f));
            Lamp(Named("OffLightTransformName", "Lights_Off"), new Color(1f, 0f, 0f, 0.4f), Color.black);
            Color mode = FusionModeColor(config, saved);
            Lamp(Named("ModeLightTransformName", "Lights_Mode"), mode, mode);
            Transform charge = Named("ChargingLightRootTransformName", null);
            float share = FusionChargeShare(config, saved);
            for (int i = 0; charge != null && i < charge.childCount; i++)
                Lamp(charge.GetChild(i), FusionChargeColor(share, i, charge.childCount), FusionChargeColor(0f, i, 1));

            ParsekLog.VerboseRateLimited("GhostVisual", $"fusion-lamps-{partName}",
                string.Format(CultureInfo.InvariantCulture,
                    "    Fusion reactor lamps '{0}' pid={1}: module={2} lamps={3} charge={4:F2} chargeLamps={5}",
                    partName, persistentId, row.moduleName, materials.Count, share,
                    charge != null ? charge.childCount : 0), 60.0);
            if (materials.Count == 0) return;
            if (infos == null) infos = new List<ColorChangerGhostInfo>();
            infos.Add(new ColorChangerGhostInfo
            {
                partPersistentId = persistentId, shaderProperty = FusionLampProperty,
                isCabinLight = true, materials = materials,
            });
        }

        private const string FusionLampProperty = "_TintColor";

        /// <summary>Pure: the colour of the saved fuel mode, transparent (the mod's unset Color) without one.</summary>
        internal static Color FusionModeColor(ConfigNode config, ConfigNode saved)
        {
            ConfigNode[] modes = config.GetNodes("FUSIONMODE");
            int index = (int)ParseFloatOr(saved?.GetValue("currentModeIndex") ?? config.GetValue("currentModeIndex"), 0f);
            return index >= 0 && index < modes.Length
                ? WaterfallLightFxPlan.ParseColor(modes[index].GetValue("ModeColor"), Color.clear) : Color.clear;
        }

        /// <summary>Pure: the saved charge as a share of the start charge, 0 to 1.</summary>
        internal static float FusionChargeShare(ConfigNode config, ConfigNode saved)
        {
            float goal = ParseFloatOr(config.GetValue("ChargeGoal"), 500000f);
            float share = goal > 0f ? ParseFloatOr(saved?.GetValue("CurrentCharge"), 0f) / goal : 0f;
            return Math.Min(Math.Max(share, 0f), 1f);
        }

        /// <summary>Pure: <c>RechargeCapacitors</c>' colour of charge lamp <paramref name="index"/>.</summary>
        internal static Color FusionChargeColor(float share, int index, int count)
        {
            float lit = share * (float)Math.Round(share * count) - index;
            return new Color(0f, 0.29803923f, 0.5137255f, 0.5f * Math.Min(Math.Max(lit, 0f), 1f));
        }
    }
}
