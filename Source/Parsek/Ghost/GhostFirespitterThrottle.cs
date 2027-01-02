using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Firespitter's <c>FSanimateThrottle</c> (Firespitter.dll, decompiled): nozzle petals that follow
    /// the throttle. Every drawn frame the clip's time is <c>Lerp(time, throttle, responseSpeed)</c>, on
    /// the first Animation that holds the clip, from 0 at every load; nothing is saved. With
    /// <c>dependOnEngineState</c> off, the default, it reads the vessel's throttle and nothing of the engine.
    /// </summary>
    internal static class GhostFirespitterThrottle
    {
        internal const string ModuleName = "FSanimateThrottle";
        /// <summary>The clip's live time, for the picture check's log.</summary>
        internal const string StateField = "animTime";

        internal static bool IsModule(string moduleName)
            => string.Equals(moduleName, ModuleName, StringComparison.Ordinal);

        /// <summary>
        /// Pure: a lerp share per drawn frame as the <c>responseSpeed</c> of stock's own approach
        /// (<see cref="GhostPlaybackLogic.ComputeNozzleGlowRate"/>: a share of half of it per 0.02 s),
        /// at <see cref="ModPartModuleTable.WingFramesPerSecond"/> frames a second.
        /// </summary>
        internal static float StockResponseSpeed(float sharePerFrame)
        {
            if (!(sharePerFrame > 0f)) return 0f;
            double kept = 1.0 - Math.Min(1.0, sharePerFrame);
            double framesPerStep = ModPartModuleTable.WingFramesPerSecond * (double)GhostPlaybackLogic.NozzleGlowPhysicsStepSeconds;
            double perStep = 1.0 - Math.Pow(kept, framesPerStep);
            return (float)(perStep / (GhostPlaybackLogic.NozzleGlowResponseScale * (double)GhostPlaybackLogic.NozzleGlowPhysicsStepSeconds));
        }

        /// <summary>
        /// Pure: whether the module silences the part's ModuleAnimateHeat. That one plays its clip once,
        /// at OnStart, and from then on only sets its time; this one's first frame calls
        /// <c>Animation.Play</c>, which stops every other clip of the same Animation and layer. The
        /// heat clip is never played again, so the real part never glows.
        /// </summary>
        internal static bool StopsHeatClip(bool sameAnimation, int heatAnimations, int heatLayer, int throttleLayer)
            => sameAnimation && heatAnimations == 1 && heatLayer == throttleLayer;
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>Adds the part's Firespitter throttle clips to its nozzle glow plans.</summary>
        private static List<NozzleGlowPlan> AddFirespitterThrottlePlans(
            Part prefab, ConfigNode partNode, List<NozzleGlowPlan> plans)
        {
            PartEngineList engines = null;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null || !GhostFirespitterThrottle.IsModule(module.moduleName)) continue;
                if (engines == null) engines = CollectPartEngines(prefab, partNode);
                var plan = new NozzleGlowPlan
                {
                    moduleName = module.moduleName,
                    animationName = ModPartMember.ReadText(module, "animationName")?.Trim(),
                    responseSpeed = GhostFirespitterThrottle.StockResponseSpeed(ReadB9Float(module, "responseSpeed", 0.5f)),
                    layer = (int)ReadB9Float(module, "animationLayer", 1f),
                    moduleIndices = ResolveNozzleGlowEngineIndices(
                        false, false, null, 0, engines.engineIds, engines.hasMultiMode),
                };
                bool ranged = ModPartMember.TryReadRange(module, "primaryModeRange", out Vector2 range);
                if (string.IsNullOrEmpty(plan.animationName) || plan.moduleIndices.Length == 0
                    || (ranged && range != new Vector2(0f, 1f)))
                {
                    LogModPartMiss(prefab.name, 0u, module.moduleName,
                        $"clip '{plan.animationName ?? "<none>"}' engines={plan.moduleIndices.Length} range={(ranged ? range.x : 0f).ToString(CultureInfo.InvariantCulture)}.." +
                        $"{(ranged ? range.y : 1f).ToString(CultureInfo.InvariantCulture)} not followed");
                    continue;
                }
                ResolveVesselThrottleSource(true, plan.moduleIndices, engines.throttles,
                    out plan.powerScale, out plan.vesselThrottleUnrecorded);
                if (plans == null) plans = new List<NozzleGlowPlan>();
                plans.Add(plan);
            }
            return plans;
        }

        /// <summary>
        /// Keeps the part's heat clip cold when its Firespitter throttle clip stops it
        /// (<see cref="GhostFirespitterThrottle.StopsHeatClip"/>).
        /// </summary>
        private static void SilenceStoppedHeatClip(
            Part prefab, Transform modelRoot, string heatAnimName, HeatGhostInfo heatInfo, uint persistentId, string partName)
        {
            if (heatInfo == null || heatInfo.heatClipMissing) return;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null || !GhostFirespitterThrottle.IsModule(module.moduleName)) continue;
                string clip = ModPartMember.ReadText(module, "animationName")?.Trim();
                var heat = prefab.FindModuleImplementing<ModuleAnimateHeat>();
                if (string.IsNullOrEmpty(clip) || heat == null) return;
                Animation throttleAnimation = null;
                bool same = false;
                int heatAnimations = 0;
                foreach (Animation animation in modelRoot.GetComponentsInChildren<Animation>(true))
                {
                    if (throttleAnimation == null && animation[clip] != null) throttleAnimation = animation;
                    if (animation[heatAnimName] == null) continue;
                    heatAnimations++;
                    same = ReferenceEquals(animation, throttleAnimation);
                }
                if (!GhostFirespitterThrottle.StopsHeatClip(
                        same, heatAnimations, heat.layer, (int)ReadB9Float(module, "animationLayer", 1f))) return;
                HoldHeatCold(heatInfo);
                ParsekLog.VerboseRateLimited("GhostVisual", $"heat-clip-stopped-{partName}",
                    $"Part '{partName}' pid={persistentId}: {module.moduleName} '{clip}' stops the heat clip " +
                    $"'{heatAnimName}' of its layer; heat events draw nothing, as in the game", 60.0);
                return;
            }
        }

        /// <summary>Pure: every heat level shows the cold state.</summary>
        internal static void HoldHeatCold(HeatGhostInfo heatInfo)
        {
            for (int i = 0; heatInfo.transforms != null && i < heatInfo.transforms.Count; i++)
            {
                HeatTransformState s = heatInfo.transforms[i];
                s.mediumPos = s.hotPos = s.coldPos;
                s.mediumRot = s.hotRot = s.coldRot;
                s.mediumScale = s.hotScale = s.coldScale;
                heatInfo.transforms[i] = s;
            }
            for (int i = 0; heatInfo.materialStates != null && i < heatInfo.materialStates.Count; i++)
            {
                HeatMaterialState s = heatInfo.materialStates[i];
                s.mediumColor = s.hotColor = s.coldColor;
                s.mediumEmission = s.hotEmission = s.coldEmission;
                heatInfo.materialStates[i] = s;
            }
        }
    }
}
