using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Parsek
{
    // RCS FX: effect-group model node scan, the pristine RCS FX fallback and RCS FX build.
    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// Scans one RCS effect group for MODEL_MULTI_PARTICLE(_PERSIST) nodes and appends
        /// FX definitions plus the first emission/speed curves found. Shared by the post-MM
        /// scan and the pristine-config Waterfall fallback.
        /// </summary>
        internal static void ScanRcsEffectGroupModelNodes(
            ConfigNode effectGroup,
            List<FxModelDefinition> fxDefinitions,
            ref FloatCurve emissionCurve,
            ref FloatCurve speedCurve)
        {
            ConfigNode[] mmpNodes = effectGroup.GetNodes("MODEL_MULTI_PARTICLE_PERSIST");
            bool stockNodes = mmpNodes.Length == 0;
            if (stockNodes)
                mmpNodes = effectGroup.GetNodes("MODEL_MULTI_PARTICLE");

            for (int mp = 0; mp < mmpNodes.Length; mp++)
            {
                string transformName = mmpNodes[mp].GetValue("transformName");
                string modelName = mmpNodes[mp].GetValue("modelName");
                if (!string.IsNullOrEmpty(transformName))
                {
                    Vector3 localOffset = Vector3.zero;
                    Vector3 localScale = Vector3.one;
                    Quaternion localRotation = Quaternion.identity;
                    Vector3 parsedVector;
                    // Stock ModelMultiParticleFX reads localPosition; it has no localOffset key.
                    string rawOffset = GhostFxCurve.LastValue(mmpNodes[mp], "localPosition");
                    if (string.IsNullOrEmpty(rawOffset) && !stockNodes)
                        rawOffset = mmpNodes[mp].GetValue("localOffset");
                    if (TryParseVector3(rawOffset, out parsedVector))
                        localOffset = parsedVector;
                    if (TryParseVector3(GhostFxCurve.LastValue(mmpNodes[mp], "localScale"), out parsedVector))
                        localScale = parsedVector;
                    TryParseFxLocalRotation(GhostFxCurve.LastValue(mmpNodes[mp], "localRotation"), out localRotation);

                    fxDefinitions.Add(new FxModelDefinition
                    {
                        transformName = transformName,
                        modelName = modelName ?? "",
                        localOffset = localOffset,
                        localRotation = localRotation,
                        localScale = localScale,
                        stockNested = stockNodes,
                        curves = stockNodes
                            ? GhostEngineFxCurves.ForNode("MODEL_MULTI_PARTICLE", mmpNodes[mp])
                            : null
                    });

                    if (emissionCurve == null)
                    {
                        ConfigNode emNode = mmpNodes[mp].GetNode("emission");
                        if (emNode != null)
                        {
                            emissionCurve = new FloatCurve();
                            emissionCurve.Load(emNode);
                        }
                        ConfigNode spNode = mmpNodes[mp].GetNode("speed");
                        if (spNode != null)
                        {
                            speedCurve = new FloatCurve();
                            speedCurve.Load(spNode);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Waterfall fallback for RCS: rebuilds thruster FX definitions from the
        /// ReStock-authored EFFECTS when ReStock authored one for this part (the
        /// install-faithful look; see ReStockPatchFxIndex), else from the pristine
        /// on-disk part config (see PristinePartFxResolver). The running group is
        /// resolved by RCS-module ordinal in both stages.
        /// </summary>
        private static void TryApplyPristineRcsFxFallback(
            Part prefab, int moduleIndex, string partName,
            List<FxModelDefinition> fxDefinitions,
            ref FloatCurve emissionCurve, ref FloatCurve speedCurve)
        {
            string runtimeName = prefab.partInfo?.name ?? partName;
            var pristine = PristinePartFxResolver.GetForPart(runtimeName, prefab.partInfo?.configFileFullName);

            if (ReStockPatchFxIndex.TryGetForPart(runtimeName, out var restock) &&
                restock.EffectsNode != null)
            {
                string restockGroupName = ReStockPatchFxIndex.ResolveRcsRunningGroupName(
                    restock, pristine, moduleIndex);
                ConfigNode restockGroup = restock.EffectsNode.GetNode(restockGroupName);
                if (restockGroup != null)
                {
                    int beforeRestock = fxDefinitions.Count;
                    ScanRcsEffectGroupModelNodes(restockGroup, fxDefinitions,
                        ref emissionCurve, ref speedCurve);
                    if (fxDefinitions.Count > beforeRestock)
                    {
                        ParsekLog.VerboseRateLimited("GhostVisual", $"rcs-restock-fallback-{partName}-{moduleIndex}",
                            $"RCS restock recovery: '{partName}' midx={moduleIndex} added " +
                            $"{fxDefinitions.Count - beforeRestock} FX definitions " +
                            $"(group='{restockGroupName}') from '{restock.SourceFile}'",
                            5.0);
                        return;
                    }
                }

                ParsekLog.VerboseRateLimited("GhostVisual", $"rcs-restock-miss-{partName}-{moduleIndex}",
                    $"RCS restock recovery: '{partName}' midx={moduleIndex} group " +
                    $"'{restockGroupName}' {(restockGroup == null ? "not found" : "yielded nothing")}; " +
                    "falling through to pristine recovery",
                    5.0);
            }

            if (pristine == null || !pristine.Found || pristine.EffectsNode == null)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"rcs-pristine-miss-{partName}-{moduleIndex}",
                    $"RCS waterfall fallback: '{partName}' midx={moduleIndex} pristine EFFECTS unavailable",
                    5.0);
                return;
            }

            string pristineRunning = moduleIndex < pristine.RcsRunningEffectNames.Count
                ? pristine.RcsRunningEffectNames[moduleIndex]
                : "running";
            ConfigNode pristineGroup = pristine.EffectsNode.GetNode(pristineRunning);
            if (pristineGroup == null)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"rcs-pristine-group-miss-{partName}-{moduleIndex}",
                    $"RCS waterfall fallback: '{partName}' midx={moduleIndex} " +
                    $"pristine group '{pristineRunning}' not found",
                    5.0);
                return;
            }

            int before = fxDefinitions.Count;
            ScanRcsEffectGroupModelNodes(pristineGroup, fxDefinitions, ref emissionCurve, ref speedCurve);
            ParsekLog.VerboseRateLimited("GhostVisual", $"rcs-pristine-fallback-{partName}-{moduleIndex}",
                $"RCS waterfall fallback: '{partName}' midx={moduleIndex} pristine recovery added " +
                $"{fxDefinitions.Count - before} FX definitions (group='{pristineRunning}') " +
                $"from '{pristine.SourcePath}'",
                5.0);
        }

        private static List<RcsGhostInfo> TryBuildRcsFX(
            Part prefab, uint persistentId, string partName,
            Transform modelRoot, Transform ghostModelNode,
            Dictionary<Transform, Transform> cloneMap,
            bool raiseRcsVisualOnly,
            Dictionary<string, bool> selectedVariantGameObjects, GhostPartScaleResult partSize,
            HashSet<string> hiddenNames, HashSet<int> waterfallPlumeModules = null, HashSet<int> flamelessModules = null)
        {
            // Find all ModuleRCS on the part (catches both ModuleRCS and ModuleRCSFX)
            int midx = 0;
            var rcsModules = new List<(ModuleRCS rcs, int moduleIndex)>();
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                var rcs = prefab.Modules[m] as ModuleRCS;
                if (rcs != null)
                {
                    rcsModules.Add((rcs, midx));
                    midx++;
                }
            }
            if (rcsModules.Count == 0) return null;

            var result = new List<RcsGhostInfo>();

            for (int r = 0; r < rcsModules.Count; r++)
            {
                var (rcs, moduleIndex) = rcsModules[r];
                var info = new RcsGhostInfo
                {
                    partPersistentId = persistentId,
                    moduleIndex = moduleIndex,
                    emissionScale = raiseRcsVisualOnly ? RcsShowcaseEmissionScale : 1f,
                    speedScale = raiseRcsVisualOnly ? RcsShowcaseSpeedScale : 1f
                };

                ConfigNode partConfig = prefab.partInfo?.partConfig;
                if (partConfig == null)
                {
                    continue;
                }

                ConfigNode effectsNode = PristinePartFxResolver.ReadEffectsNode(partConfig);

                // Determine the running effect name from the module.
                // ModuleRCSFX exposes runningEffectName; base ModuleRCS defaults to "running".
                string runningEffect = "running";
                var rcsFX = rcs as ModuleRCSFX;
                if (rcsFX != null && !string.IsNullOrEmpty(rcsFX.runningEffectName))
                    runningEffect = rcsFX.runningEffectName;

                bool hasPlume = waterfallPlumeModules != null && waterfallPlumeModules.Contains(moduleIndex);
                // Stock's plain ModuleRCS never plays an EFFECTS group: it puffs its own prefab.
                bool ownPuffs = rcsFX == null && !hasPlume;
                if (ownPuffs && BuildPlainRcsPuffs(prefab, rcs, info, partName, modelRoot, ghostModelNode,
                        cloneMap, raiseRcsVisualOnly, selectedVariantGameObjects, hiddenNames, partSize))
                {
                    result.Add(info);
                    continue;
                }

                // Only scan the effect group matching runningEffectName
                // (prevents picking up engine FX on mixed engine+RCS parts)
                ConfigNode effectGroup = effectsNode != null ? effectsNode.GetNode(runningEffect) : null;

                var fxDefinitions = new List<FxModelDefinition>();
                FloatCurve emissionCurve = null;
                FloatCurve speedCurve = null;

                if (effectGroup != null)
                {
                    ScanRcsEffectGroupModelNodes(effectGroup, fxDefinitions,
                        ref emissionCurve, ref speedCurve);
                }

                // Waterfall config packs strip the particle nodes from the RCS running
                // group (the group itself survives, audio-only). Recover the pristine
                // definitions from the on-disk cfg; gate closed on stock installs.
                // Not for a module whose own Waterfall plume the ghost draws, nor for one the game
                // draws nothing for (its Waterfall template is not installed).
                bool flameless = flamelessModules != null && flamelessModules.Contains(moduleIndex);
                if (fxDefinitions.Count == 0 && !hasPlume && !flameless && WaterfallCompat.PartHasWaterfallModule(prefab))
                {
                    TryApplyPristineRcsFxFallback(prefab, moduleIndex, partName, fxDefinitions,
                        ref emissionCurve, ref speedCurve);
                }

                if (fxDefinitions.Count == 0)
                {
                    if (hasPlume)
                    {
                        CountRcsNozzles(prefab, rcs, modelRoot, selectedVariantGameObjects, hiddenNames, info);
                        result.Add(info);
                    }
                    continue;
                }

                info.emissionCurve = emissionCurve;
                info.speedCurve = speedCurve;
                CountRcsNozzles(prefab, rcs, modelRoot, selectedVariantGameObjects, hiddenNames, info);
                // The recorded nozzle mask is usable only when every FX transform of every definition
                // is a stock nozzle's emitter (no mixing of mapped and unmapped puffs in a block).
                bool maskUsable = true;
                int mappedDefinitions = 0;

                for (int f = 0; f < fxDefinitions.Count; f++)
                {
                    string transformName = fxDefinitions[f].transformName;
                    string modelName = fxDefinitions[f].modelName;

                    // Note: RCS discovery uses FindTransformsRecursive (not rcs.thrusterTransforms
                    // directly). If a thrusterTransforms-based path is added in the future,
                    // it would also need variant filtering here.
                    var fxTransforms = FindTransformsRecursive(prefab.transform, transformName);
                    // The unfiltered walk keeps each transform's thruster index (RcsParticleThruster).
                    List<Transform> allFxTransforms = fxTransforms;
                    if (fxTransforms.Count > 0)
                    {
                        mappedDefinitions++;
                        Transform[] modelFxTransforms = prefab.FindModelTransforms(transformName);
                        for (int t = 0; t < fxTransforms.Count; t++)
                        {
                            int modelIndex = modelFxTransforms != null
                                ? System.Array.IndexOf(modelFxTransforms, fxTransforms[t])
                                : -1;
                            if (!GhostEngineFxPower.IsRcsFxNozzleMapped(t, modelIndex, info.recordedNozzles))
                            {
                                maskUsable = false;
                                break;
                            }
                        }
                    }
                    // #242c: exclude transforms under disabled variant GameObjects
                    if (selectedVariantGameObjects != null && selectedVariantGameObjects.Count > 0)
                    {
                        allFxTransforms = new List<Transform>(fxTransforms);
                        int preFilter = fxTransforms.Count;
                        fxTransforms.RemoveAll(t =>
                            !IsRendererEnabledByVariantRule(
                                t, modelRoot, selectedVariantGameObjects, out _, out _));
                        if (fxTransforms.Count < preFilter)
                            ParsekLog.VerboseRateLimited("GhostVisual",
                                $"rcs-variant-filter-{partName}-{moduleIndex}-{transformName}",
                                $"RCS '{partName}' midx={moduleIndex}: " +
                                $"variant filter removed {preFilter - fxTransforms.Count} of {preFilter} " +
                                $"'{transformName}' RCS FX transforms",
                                5.0);
                    }
                    if (fxTransforms.Count == 0)
                    {
                        continue;
                    }

                    for (int t = 0; t < fxTransforms.Count; t++)
                    {
                        Transform srcFxTransform = fxTransforms[t];

                        Transform ghostFxParent = ResolveGhostFxParent(
                            srcFxTransform, prefab.transform, modelRoot, ghostModelNode, cloneMap);
                        if (ghostFxParent == null)
                        {
                            ParsekLog.VerboseRateLimited("GhostVisual",
                                $"rcs-parent-miss-{partName}-{moduleIndex}-{transformName}",
                                $"RCS '{partName}' midx={moduleIndex}: " +
                                $"transform='{transformName}' parent resolution failed",
                                5.0);
                            continue;
                        }
                        LogFxParentAlignmentDiagnostic(
                            partName, moduleIndex, "RCS_MODEL_MULTI_PARTICLE", transformName,
                            prefab.transform, ghostModelNode, srcFxTransform, ghostFxParent);

                        if (!string.IsNullOrEmpty(modelName))
                        {
                            GameObject fxPrefab = GameDatabase.Instance.GetModelPrefab(modelName);
                            if (fxPrefab != null)
                            {
                                GameObject fxInstance = Object.Instantiate(fxPrefab);
                                fxInstance.SetActive(true);
                                fxInstance.transform.SetParent(ghostFxParent, false);
                                fxInstance.transform.localPosition = fxDefinitions[f].localOffset;
                                fxInstance.transform.localRotation = fxDefinitions[f].localRotation;
                                if (fxDefinitions[f].stockNested)
                                {
                                    fxInstance.transform.localScale = NestedModelFxScale(fxPrefab.transform.localScale,
                                        FxMountLossyScale(allFxTransforms[0], modelRoot, partSize.Factor),
                                        FxMountLossyScale(srcFxTransform, modelRoot, partSize.Factor),
                                        srcFxTransform == allFxTransforms[0], fxDefinitions[f].localScale);
                                }
                                else
                                {
                                    fxInstance.transform.localScale = fxDefinitions[f].localScale;
                                    ApplyFxNestScale(fxInstance.transform, ghostFxParent, ghostModelNode,
                                        partSize.Factor, false, false);
                                }
                                ApplyPlumeScale(fxInstance, fxDefinitions[f].stockNested
                                    ? GhostPartScalePlume.ModelMultiParticle : GhostPartScalePlume.SmokeScreen, partSize);

                                int nozzleIndex = allFxTransforms.IndexOf(srcFxTransform);
                                int emittersBefore = info.kspEmitters.Count;
                                StripKspFxControllers(fxInstance, info.kspEmitters);
                                for (int e = emittersBefore; e < info.kspEmitters.Count; e++)
                                    info.kspEmitterNozzles.Add(nozzleIndex);
                                int rulesBefore = info.fxRules.Count;
                                AddRcsFxRule(info, fxInstance, fxDefinitions[f].curves);
                                for (int r2 = rulesBefore; r2 < info.fxRules.Count; r2++)
                                    info.fxRuleNozzles.Add(nozzleIndex);

                                // Configure ALL particle systems in the FX hierarchy (not just the first).
                                // KSP RCS FX models have multiple child systems (plume + glow/smoke).
                                // Using singular GetComponentInChildren only stopped the first one —
                                // the rest kept playOnAwake=true and auto-played on ghost activation.
                                var allPs = fxInstance.GetComponentsInChildren<ParticleSystem>(true);
                                for (int p = 0; p < allPs.Length; p++)
                                {
                                    var ps = allPs[p];
                                    var main = ps.main;
                                    main.playOnAwake = false;
                                    main.prewarm = false;

                                    // Only disable Unity emission when KSPParticleEmitter is present
                                    // (same logic as engine FX — smoke FX need Unity emission).
                                    bool hasKspEmitter = fxInstance.GetComponent("KSPParticleEmitter") != null;
                                    var emission = ps.emission;
                                    if (hasKspEmitter)
                                        emission.enabled = false;
                                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                                    ps.Clear(true);

                                    // Disable renderer at build time (matching engine FX pattern).
                                    // SetRcsEmission re-enables renderers when RCS events fire.
                                    var psRenderer = ps.GetComponent<ParticleSystemRenderer>();
                                    if (psRenderer != null)
                                        psRenderer.enabled = raiseRcsVisualOnly;

                                    info.particleSystems.Add(ps);
                                    info.particleThrusters.Add(new RcsParticleThruster
                                    {
                                        transformName = transformName,
                                        thrusterIndex = allFxTransforms.IndexOf(srcFxTransform),
                                    });
                                    if (nozzleIndex >= 0 && nozzleIndex < RcsNozzleMask.MaxNozzles)
                                        info.mappedNozzleMask |= 1 << nozzleIndex;
                                }
                                if (allPs.Length > 0)
                                {
                                    LogFxInstancePlacementDiagnostic(
                                        partName,
                                        moduleIndex,
                                        "RCS_MODEL_MULTI_PARTICLE",
                                        transformName,
                                        modelName,
                                        prefab.transform,
                                        ghostModelNode,
                                        srcFxTransform,
                                        ghostFxParent,
                                        fxInstance.transform,
                                        fxDefinitions[f].localOffset,
                                        fxDefinitions[f].localRotation,
                                        true);
                                }
                            }
                        }
                    }
                }

                if (info.particleSystems.Count > 0)
                {
                    info.maskUsable = maskUsable && mappedDefinitions > 0
                        && info.kspEmitterNozzles.Count == info.kspEmitters.Count
                        && info.fxRuleNozzles.Count == info.fxRules.Count;
                    ParsekLog.VerboseRateLimited("GhostVisual", $"rcs-nozzle-map-{partName}-{moduleIndex}",
                        $"RCS '{partName}' midx={moduleIndex}: nozzle mask " +
                        (info.maskUsable ? "usable" : "ignored") +
                        $" thrusterTransform='{rcs.thrusterTransformName}' nozzles={info.recordedNozzles} " +
                        $"mapped={FlightRecorder.FormatRcsNozzleMask(info.mappedNozzleMask)} " +
                        $"systems={info.particleSystems.Count} emitters={info.kspEmitters.Count} rules={info.fxRules.Count}",
                        60.0);
                    result.Add(info);
                }
            }

            // S1: one magnitude-baseline capture per finished RCS module — same placement rule as
            // the engine side (after every clone / override branch, so the baseline is the look the
            // ghost actually spawned with).
            for (int i = 0; i < result.Count; i++)
            {
                CaptureFxMagnitudeBaselines(
                    result[i].kspEmitters, result[i].particleSystems, result[i].particleBaselines,
                    partName, result[i].moduleIndex);
                MarkStockRuledRcsFx(result[i], partName);
            }

            return result.Count > 0 ? result : null;
        }

        /// <summary>
        /// The puffs of a plain <c>ModuleRCS</c> (SXT's MEM and X-405): stock's <c>SetupFX</c>
        /// hangs one <c>Effects/fxPrefabName</c> under every thruster at <c>fxOffset</c> /
        /// <c>fxOffsetRot</c>, and <c>FXGroup.SetPower</c> sizes its own system by the nozzle's
        /// power. False (nothing added) when the prefab or the thrusters are missing.
        /// </summary>
        private static bool BuildPlainRcsPuffs(
            Part prefab, ModuleRCS rcs, RcsGhostInfo info, string partName,
            Transform modelRoot, Transform ghostModelNode, Dictionary<Transform, Transform> cloneMap,
            bool raiseRcsVisualOnly, Dictionary<string, bool> selectedVariantGameObjects,
            HashSet<string> hiddenNames, GhostPartScaleResult partSize)
        {
            Transform[] nozzles = prefab.FindModelTransforms(rcs.thrusterTransformName);
            var puff = string.IsNullOrEmpty(rcs.fxPrefabName)
                ? null
                : Resources.Load("Effects/" + rcs.fxPrefabName) as GameObject;
            if (nozzles == null || nozzles.Length == 0 || puff == null)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"rcs-plain-miss-{partName}-{info.moduleIndex}",
                    $"RCS '{partName}' midx={info.moduleIndex}: plain ModuleRCS prefab='{rcs.fxPrefabName}' " +
                    $"found={puff != null} thrusters={(nozzles != null ? nozzles.Length : 0)}, no puffs of its own", 60.0);
                return false;
            }

            CountRcsNozzles(prefab, rcs, modelRoot, selectedVariantGameObjects, hiddenNames, info);
            bool inherits = LegacyPlumeInheritsPartScale(prefab, rcs, partSize);
            for (int n = 0; n < nozzles.Length; n++)
            {
                if (selectedVariantGameObjects != null && selectedVariantGameObjects.Count > 0
                    && !IsRendererEnabledByVariantRule(nozzles[n], modelRoot, selectedVariantGameObjects, out _, out _))
                    continue;
                Transform parent = ResolveGhostFxParent(
                    nozzles[n], prefab.transform, modelRoot, ghostModelNode, cloneMap);
                if (parent == null) continue;

                GameObject fx = Object.Instantiate(puff);
                fx.SetActive(true);
                // Stock assigns transform.parent, which keeps the prefab's world scale.
                fx.transform.SetParent(parent, true);
                fx.transform.localRotation = Quaternion.Euler(rcs.fxOffsetRot);
                fx.transform.localPosition = rcs.fxOffset;
                ApplyFxNestScale(fx.transform, parent, ghostModelNode, partSize.Factor, true, inherits);
                ApplyPlumeScale(fx, GhostPartScalePlume.LegacyGroup, partSize);

                int emittersBefore = info.kspEmitters.Count;
                StripKspFxControllers(fx, info.kspEmitters);
                for (int e = emittersBefore; e < info.kspEmitters.Count; e++) info.kspEmitterNozzles.Add(n);

                int first = info.particleSystems.Count;
                int added = ConfigureGhostEngineParticleSystems(fx, info.particleSystems);
                if (added == 0)
                {
                    Object.Destroy(fx);
                    continue;
                }
                for (int p = first; p < info.particleSystems.Count; p++)
                {
                    info.particleThrusters.Add(new RcsParticleThruster
                        { transformName = rcs.thrusterTransformName, thrusterIndex = n });
                    if (raiseRcsVisualOnly)
                        info.particleSystems[p].GetComponent<ParticleSystemRenderer>().enabled = true;
                }
                if (n < RcsNozzleMask.MaxNozzles) info.mappedNozzleMask |= 1 << n;
                // Stock's group holds the prefab's own system alone.
                info.fxRules.Add(EngineFxBuilder.NewLegacyFxRule(
                    GhostEngineFxRuleKind.LegacyPower, info.particleSystems[first]));
                info.fxRuleNozzles.Add(n);
            }
            if (info.particleSystems.Count == 0) return false;

            info.maskUsable = GhostEngineFxPower.IsRcsFxNozzleMapped(0, 0, info.recordedNozzles)
                && info.kspEmitterNozzles.Count == info.kspEmitters.Count;
            ParsekLog.VerboseRateLimited("GhostVisual", $"rcs-plain-{partName}-{info.moduleIndex}",
                $"RCS '{partName}' midx={info.moduleIndex}: plain ModuleRCS prefab='{rcs.fxPrefabName}' " +
                $"nozzles={info.activeNozzles}/{info.recordedNozzles} systems={info.particleSystems.Count} " +
                $"mask {(info.maskUsable ? "usable" : "ignored")}", 60.0);
            return true;
        }

        /// <summary>
        /// The nozzles the recorded power is the mean over (stock's <c>thrusterTransforms</c> walk,
        /// other part variants' included) and those the selected variant and the shown B9PartSwitch
        /// subtypes (<paramref name="hiddenNames"/>) leave active. Sterling Systems' cluster thruster
        /// keeps 57 nozzles in its model and shows as few as one, so its mean is 1/57 at full power.
        /// </summary>
        private static void CountRcsNozzles(
            Part prefab, ModuleRCS rcs, Transform modelRoot,
            Dictionary<string, bool> selectedVariantGameObjects, HashSet<string> hiddenNames, RcsGhostInfo info)
        {
            Transform[] nozzles = prefab.FindModelTransforms(rcs.thrusterTransformName);
            if (nozzles == null || nozzles.Length == 0) return;
            int active = nozzles.Length;
            bool variants = selectedVariantGameObjects != null && selectedVariantGameObjects.Count > 0;
            for (int i = 0; i < nozzles.Length; i++)
                if (IsRendererOnDamagedTransform(nozzles[i], hiddenNames)
                    || (variants && !IsRendererEnabledByVariantRule(
                            nozzles[i], modelRoot, selectedVariantGameObjects, out _, out _)))
                    active--;
            info.recordedNozzles = nozzles.Length;
            info.activeNozzles = active > 0 ? active : nozzles.Length;
        }

        /// <summary>
        /// The rule of one nozzle's model instance: stock drives the first <c>KSPParticleEmitter</c>
        /// of the model. None without the node's stock curves (a SmokeScreen node).
        /// </summary>
        private static void AddRcsFxRule(RcsGhostInfo info, GameObject fxInstance, GhostEngineFxCurves curves)
        {
            KSPParticleEmitter emitter = curves != null
                ? fxInstance.GetComponentInChildren<KSPParticleEmitter>(true)
                : null;
            if (emitter == null) return;
            info.fxRules.Add(new GhostEngineFxRule
            {
                kind = GhostEngineFxRuleKind.ModelEmitter,
                curves = curves,
                emitter = emitter,
                minEmission = emitter.minEmission,
                maxEmission = emitter.maxEmission,
                minEnergy = emitter.minEnergy,
                maxEnergy = emitter.maxEnergy,
                localVelocity = emitter.localVelocity,
            });
        }

        /// <summary>
        /// Takes every emitter a stock rule drives, and its particle system, out of the S1 ratio,
        /// which would write over it.
        /// </summary>
        private static void MarkStockRuledRcsFx(RcsGhostInfo info, string partName)
        {
            for (int r = 0; r < info.fxRules.Count; r++)
            {
                KSPParticleEmitter emitter = info.fxRules[r].emitter;
                for (int e = 0; e < info.kspEmitters.Count && emitter != null; e++)
                {
                    KspEmitterRef emitterRef = info.kspEmitters[e];
                    if (emitterRef.emitter != emitter) continue;
                    emitterRef.stockRuled = true;
                    info.kspEmitters[e] = emitterRef;
                }
                ParticleSystem ruled = emitter != null
                    ? emitter.GetComponent<ParticleSystem>()
                    : info.fxRules[r].system;
                for (int s = 0; s < info.particleBaselines.Count && s < info.particleSystems.Count; s++)
                {
                    if (ruled == null || info.particleSystems[s] != ruled) continue;
                    GhostFxMagnitudeBaseline baseline = info.particleBaselines[s];
                    baseline.stockRuled = true;
                    info.particleBaselines[s] = baseline;
                }
            }
            ParsekLog.VerboseRateLimited("GhostVisual", $"rcs-stock-rules-{partName}-{info.moduleIndex}",
                $"RCS '{partName}' midx={info.moduleIndex}: {info.fxRules.Count} of {info.particleSystems.Count} " +
                $"particle systems follow stock's power rule, nozzles={info.activeNozzles}/{info.recordedNozzles}", 60.0);
        }
    }
}
