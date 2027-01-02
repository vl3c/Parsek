using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The ghost half of <see cref="ModPartModuleTable"/>: what a supported mod module moves,
    /// hides or lights, resolved from the part prefab by the names the table gives. Every builder
    /// answers "nothing" on a part without one of the modules, and a name the model lacks costs
    /// that one visual and one log line.
    /// </summary>
    internal static partial class GhostVisualBuilder
    {
        /// <summary>Whether any builder of this file has something to do on the part.</summary>
        internal static bool HasModPartVisualModule(Part prefab)
        {
            for (int i = 0; prefab != null && prefab.Modules != null && i < prefab.Modules.Count; i++)
            {
                string name = prefab.Modules[i] != null ? prefab.Modules[i].moduleName : null;
                if (IsModPartVisualModuleName(name) || ModPartModuleTable.Covers(name, prefab.partInfo?.name)) return true;
            }
            return false;
        }

        internal static bool IsModPartVisualModuleName(string name)
            => ModPartModuleTable.Covers(name)
                || ModPartModuleTable.TryGetEngineClipRow(name, out _)
                || string.Equals(name, ModPartModuleTable.PropSpinnerModuleName, StringComparison.Ordinal)
                || string.Equals(name, ModPartModuleTable.FirespitterPropellerModuleName, StringComparison.Ordinal)
                || string.Equals(name, ModPartModuleTable.KerbetrotterRotor, StringComparison.Ordinal)
                || string.Equals(name, ModPartModuleTable.FirespitterTweakModuleName, StringComparison.Ordinal)
                || string.Equals(name, ModPartModuleTable.FirespitterSwivelModuleName, StringComparison.Ordinal)
                || Array.IndexOf(ModPartModuleTable.FillClipModuleNames, name) >= 0
                || string.Equals(name, ModPartModuleTable.AdjustableLegModuleName, StringComparison.Ordinal)
                || string.Equals(name, ModPartModuleTable.AquaticRcsModuleName, StringComparison.Ordinal)
                || string.Equals(name, GhostAttachedMeshes.ModuleName, StringComparison.Ordinal)
                || string.Equals(name, ColorAnimatorModule, StringComparison.Ordinal)
                || string.Equals(name, PulseEnginePlan.ModuleName, StringComparison.Ordinal);

        /// <summary>The owning row of a family on the prefab, with its module.</summary>
        private static bool TryFindModPartModule(
            Part prefab, ModPartStateFamily family, out PartModule module, out ModPartModuleRow row)
        {
            module = null;
            row = null;
            List<string> names = ModPartModulePoll.ModuleNames(prefab);
            bool stockDeploy = family == ModPartStateFamily.Deploy && FlightRecorder.StockPosesDeploy(prefab);
            for (int m = 0; m < names.Count; m++)
            {
                if (!ModPartModuleTable.TryGetOwningRow(names, m, family, stockDeploy, out row)) continue;
                module = prefab.Modules[m];
                return true;
            }
            row = null;
            return false;
        }

        /// <summary>
        /// A deploy row's clip, sampled at the row's own two ends (a Station Parts habitat is
        /// DEPLOYED at time 0). The recorder writes the event when the module says the motion is
        /// over, so the event marks the end of it, but a <see cref="ModPartModuleRow.startMarked"/>
        /// row's marks its start.
        /// </summary>
        private static DeployableGhostInfo TryBuildModPartDeploy(
            Part prefab, ConfigNode partNode, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            uint persistentId, string partName)
        {
            if (!TryFindModPartModule(prefab, ModPartStateFamily.Deploy, out PartModule module, out ModPartModuleRow row))
                return null;
            if (row.clipsOnly) return null;
            if (row.moduleName == KspWheelModule.BaseModuleName)
                return BuildKspWheelFold(prefab, modelNode, persistentId, partName);
            List<DeployClipModule> several = CollectSeveralDeployModules(prefab);
            if (several != null)
            {
                DeployableGhostInfo grouped = BuildDeployClips(
                    prefab, partNode, several, FindModelRoot(prefab), modelNode, cloneMap, persistentId, partName);
                if (grouped == null)
                    LogModPartMiss(partName, persistentId, row.moduleName, "none of its deploy clips moves anything");
                return grouped;
            }
            if (ModPartModulePoll.IsOneWay(row, module)) return null;
            string clip = ResolveModPartClipName(row, module);
            float share = DeployLimitShare(partNode, prefab, module, row);
            DeployableGhostInfo info = ResolveSampledStatesToDeployableInfo(
                prefab, SampleDeployRowStates(prefab, partNode, row, clip, row.deployedTime * share),
                modelNode, persistentId, partName, row.moduleName, logUnresolved: true);
            info = AddSecondDeployClip(info, prefab, module, row, clip, modelNode, persistentId, partName);
            // An own clip may be all colour (a base module's light), which BuildModPartClips adds, and a
            // turbine without a clip still breaks.
            if (info == null && (row.ownClip || row.breakObjectField != null))
                info = new DeployableGhostInfo
                {
                    partPersistentId = persistentId, transforms = new List<DeployableTransformState>(),
                    clipLengthSeconds = ResolveDeployableClipSeconds(
                        ClipLengthKey(ProceduralPartCopy.CacheName(prefab), clip)),
                };
            if (info != null && row.startMarked)
                StampStartMarkedDeploy(info, row, module, share);
            else if (info != null)
                StampEndMarkedDeployMotion(info, partName, persistentId, row.moduleName, 1f, 1f, 1f);
            else
                LogModPartMiss(partName, persistentId, row.moduleName, $"clip '{clip ?? "<none>"}' moves nothing");
            if (info != null && row.breakObjectField != null)
                info.breakSubtreeRoot = ResolveModPartTransform(
                    ModPartMember.ReadText(module, row.breakObjectField), FindModelRoot(prefab), modelNode, cloneMap, out _);
            return info;
        }

        /// <summary>The share of its clip a placed part opens to (<see cref="ModPartModuleRow.limitField"/>),
        /// by the percent its own snapshot module saved.</summary>
        private static float DeployLimitShare(ConfigNode partNode, Part prefab, PartModule module, ModPartModuleRow row)
        {
            if (row.limitField == null) return 1f;
            int ordinal = 0;
            for (int m = 0; m < prefab.Modules.Count && !ReferenceEquals(prefab.Modules[m], module); m++)
                if (prefab.Modules[m] != null && prefab.Modules[m].moduleName == row.moduleName) ordinal++;
            return ModPartModulePoll.ResolvePercent(
                FindModuleNode(partNode, row.moduleName, ordinal)?.GetValue(row.limitField));
        }

        /// <summary>The clip a deploy row plays: the module's own config field, else the row's name.</summary>
        internal static string ResolveModPartClipName(ModPartModuleRow row, object module)
            => ModPartModulePoll.DeployClipOf(row, module);

        /// <summary>
        /// An engine row's clip (<see cref="ModEngineClipRow"/>): the ghost plays it from the
        /// recorded engine events, from the event on. A mode clip needs a second engine module.
        /// </summary>
        private static DeployableGhostInfo TryBuildModEngineClip(
            Part prefab, ConfigNode partNode, Transform modelRoot, Transform modelNode, uint persistentId,
            string partName)
            => TryBuildModEngineClip(prefab, partNode, modelRoot, modelNode, persistentId, partName, out _);

        private static DeployableGhostInfo TryBuildModEngineClip(
            Part prefab, ConfigNode partNode, Transform modelRoot, Transform modelNode, uint persistentId,
            string partName, out PartModule module)
        {
            module = null;
            List<B9ModuleSelection> subtypes = null;
            for (int m = 0; prefab.Modules != null && m < prefab.Modules.Count; m++)
            {
                PartModule candidate = prefab.Modules[m];
                string name = candidate != null ? candidate.moduleName : null;
                if (!ModPartModuleTable.TryGetEngineClipRow(name, out ModEngineClipRow row)) continue;
                // An engine with a nozzle per subtype has a module for each, and B9 switches off the others.
                if (subtypes == null) subtypes = GhostB9Subtypes.Resolve(prefab.partInfo?.partConfig, partNode);
                if (GhostB9Subtypes.ModuleRulesFor(subtypes, name, field => ModPartMember.ReadText(candidate, field))
                    .Exists(rule => !rule.Active)) continue;
                module = candidate;
                string clip = row.clipField != null ? ModPartMember.ReadText(module, row.clipField)?.Trim() : null;
                if (string.IsNullOrEmpty(clip) || !ModelHoldsClip(modelRoot, clip)) clip = null;
                for (int c = 0; clip == null && c < row.clipNames.Length; c++)
                    if (ModelHoldsClip(modelRoot, row.clipNames[c])) clip = row.clipNames[c];
                int engine = row.secondMode ? ResolveSecondEngineIndex(prefab) : -1;
                DeployableGhostInfo info = clip == null || (row.secondMode && engine < 0)
                    ? null
                    : ResolveSampledStatesToDeployableInfo(prefab, row.everyAnimation
                            ? SampleEveryAnimation(prefab, partNode, clip, 0f, 1f)
                            : SampleModPartClipStates(prefab, clip, 0f, 1f),
                        modelNode, persistentId, partName, row.moduleName, logUnresolved: true);
                if (info == null)
                {
                    LogModPartMiss(partName, persistentId, row.moduleName,
                        $"no engine clip (clip='{clip ?? "<none>"}' secondEngine={engine})");
                    return null;
                }
                info.clipLengthSeconds = ResolveModPartClipSeconds(info.clipLengthSeconds, row.speedField, 1f, module);
                info.engineClip = row.secondMode ? EngineClipLink.EngineModule : EngineClipLink.AnyEngine;
                info.engineClipModuleIndex = engine;
                ParsekLog.VerboseRateLimited("GhostVisual", $"mod-engine-clip-{partName}",
                    $"    Engine clip '{partName}' pid={persistentId}: module={row.moduleName} clip='{clip}' " +
                    $"link={info.engineClip} engine={engine}", 60.0);
                return info;
            }
            return null;
        }

        /// <summary>
        /// Adds the part's engine clip to its one own deploy clip (Critter Crawler: the walker folds, and
        /// its engine hatch opens with the engine), each under its own module, so the deploy events move the
        /// first and the engine events the second. The deploy clip stays the part's first.
        /// </summary>
        private static DeployableGhostInfo JoinModEngineClip(
            DeployableGhostInfo deploy, Part prefab, ConfigNode partNode, Transform modelRoot, Transform modelNode,
            uint persistentId, string partName)
        {
            if (deploy.clips != null
                || !TryFindModPartModule(prefab, ModPartStateFamily.Deploy, out PartModule deployModule, out _)) return deploy;
            DeployableGhostInfo engine = TryBuildModEngineClip(
                prefab, partNode, modelRoot, modelNode, persistentId, partName, out PartModule engineModule);
            if (engine == null) return deploy;
            GhostPlaybackLogic.JoinClips(deploy, prefab.Modules.IndexOf(deployModule),
                engine, prefab.Modules.IndexOf(engineModule));
            ParsekLog.VerboseRateLimited("GhostVisual", $"mod-engine-clip-joined-{partName}",
                $"    Engine clip '{partName}' pid={persistentId}: beside {deployModule.moduleName} " +
                $"deployMidx={deploy.moduleIndex} engineMidx={engine.moduleIndex} " +
                $"sharedTransforms={deploy.sharedPoses?.Count ?? 0}", 60.0);
            return deploy;
        }

        private static int ResolveSecondEngineIndex(Part prefab)
        {
            string secondId = null;
            var ids = new List<string>();
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                if (prefab.Modules[m] is ModuleEngines engine) ids.Add(engine.engineID);
                else if (prefab.Modules[m] is MultiModeEngine multi) secondId = multi.secondaryEngineID;
            }
            return ResolveSecondEngineIndex(ids, secondId);
        }

        /// <summary>Pure: the recorder's engine ordinal of a part's second mode: the engine stock's
        /// MultiModeEngine names, else the second engine; -1 when there is only one.</summary>
        internal static int ResolveSecondEngineIndex(IList<string> engineIds, string secondaryEngineId)
        {
            int named = string.IsNullOrEmpty(secondaryEngineId) ? -1 : engineIds.IndexOf(secondaryEngineId);
            return named >= 0 ? named : engineIds.Count > 1 ? 1 : -1;
        }

        /// <summary>A Shroud row's panels join the part's jettison transforms, which the
        /// ShroudJettisoned event hides. An adjustable fairing has none of its own on the model
        /// (<see cref="BuildAdjustableFairing"/>).</summary>
        private static void AppendModPartShroud(
            Part prefab, Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName,
            List<Transform> jettisonTransforms)
        {
            if (!TryFindModPartModule(prefab, ModPartStateFamily.Shroud, out PartModule module, out ModPartModuleRow row)
                || (row.transformName == null && row.transformField == null)) return;
            int added = 0;
            var panels = new List<Transform>();
            foreach (string name in SplitTransformNames(
                row.transformField != null ? ModPartMember.ReadText(module, row.transformField) : row.transformName))
                panels.AddRange(FindTransformsRecursive(prefab.transform, name));
            for (int i = 0; i < panels.Count; i++)
            {
                if (!cloneMap.TryGetValue(panels[i], out Transform ghost) || ghost == null
                    || jettisonTransforms.Contains(ghost)) continue;
                jettisonTransforms.Add(ghost);
                added++;
            }
            if (added == 0)
            {
                if (!row.builtPanels)
                    LogModPartMiss(partName, persistentId, row.moduleName, "no shroud panel on the ghost model");
            }
            else
                ParsekLog.VerboseRateLimited("GhostVisual", $"mod-shroud-{partName}",
                    $"    Mod shroud '{partName}' pid={persistentId}: module={row.moduleName} panels={added}", 60.0);
        }

        /// <summary>
        /// A HeatGlow row's glow on the part's own emissive materials. SystemHeat keeps the
        /// emissive colour white and ramps its alpha, so the glow has the texture's own colours.
        /// </summary>
        private static HeatGhostInfo TryBuildModPartGlow(
            Part prefab, Transform modelNode, string partName, uint persistentId)
        {
            if (!ModPartModulePoll.OwnsFamily(prefab, ModPartStateFamily.HeatGlow)) return null;
            List<HeatMaterialState> materials = BuildHeatMaterialStates(modelNode, partName, persistentId, null);
            if (materials == null)
            {
                LogModPartMiss(partName, persistentId, ModPartModuleTable.SystemHeatColorAnimatorModuleName,
                    "no emissive material");
                return null;
            }
            for (int i = 0; i < materials.Count; i++)
            {
                HeatMaterialState state = materials[i];
                if (state.emissiveProperty == null) continue;
                state.mediumEmission = new Color(1f, 1f, 1f, ModPartModuleTable.GlowMediumAlpha);
                state.hotEmission = Color.white;
                materials[i] = state;
            }
            ParsekLog.VerboseRateLimited("GhostVisual", $"mod-glow-{partName}",
                $"    Mod glow '{partName}' pid={persistentId}: materials={materials.Count}", 60.0);
            return new HeatGhostInfo { partPersistentId = persistentId, materialStates = materials };
        }

        /// <summary>A Light row's lamp: black off, white on (its colour curve is not read).</summary>
        private static void AppendModPartLight(
            Part prefab, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            uint persistentId, string partName, ref List<ColorChangerGhostInfo> infos)
        {
            if (!TryFindModPartModule(prefab, ModPartStateFamily.Light, out _, out ModPartModuleRow row)
                || row.lamps != null || row.transformName == null) return;
            var materials = new List<ColorChangerMaterialState>();
            Transform ghost = ResolveModPartTransform(row.transformName, modelRoot, modelNode, cloneMap, out _);
            Renderer[] renderers = ghost != null ? ghost.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            for (int r = 0; r < renderers.Length; r++)
            {
                Material[] slots = renderers[r].sharedMaterials;
                bool wrote = false;
                for (int s = 0; s < slots.Length; s++)
                {
                    if (slots[s] == null || !slots[s].HasProperty(row.shaderProperty)) continue;
                    slots[s] = GhostAssetOwner.CopyMaterial(slots[s], renderers[r]);
                    slots[s].SetColor(row.shaderProperty, Color.black);
                    materials.Add(new ColorChangerMaterialState
                    {
                        material = slots[s], offColor = Color.black, onColor = Color.white,
                    });
                    wrote = true;
                }
                if (wrote) renderers[r].sharedMaterials = slots;
            }
            if (materials.Count == 0)
            {
                LogModPartMiss(partName, persistentId, row.moduleName,
                    $"no {row.shaderProperty} material under '{row.transformName}'");
                return;
            }
            if (infos == null) infos = new List<ColorChangerGhostInfo>();
            infos.Add(new ColorChangerGhostInfo
            {
                partPersistentId = persistentId, shaderProperty = row.shaderProperty,
                isCabinLight = true, materials = materials,
            });
            ParsekLog.VerboseRateLimited("GhostVisual", $"mod-light-{partName}",
                $"    Mod light '{partName}' pid={persistentId}: module={row.moduleName} materials={materials.Count}", 60.0);
        }

        /// <summary>The part's turning transforms: a centrifuge's by the table, a propeller's by its module.</summary>
        private static void BuildModPartSpins(
            Part prefab, ConfigNode partNode, uint persistentId, string partName, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, DeployableGhostInfo deployable,
            ref SynthesizedMotionGhostInfos synth)
        {
            var spins = new List<ModSpinGhostInfo>();
            if (TryFindSpinRow(prefab, out ModPartModuleRow row, out PartModule spinModule))
            {
                ModSpinGhostInfo spin = BuildCentrifugeSpin(
                    prefab, persistentId, partName, modelRoot, modelNode, cloneMap, deployable, row, spinModule);
                if (spin != null) spins.Add(spin);
            }
            int spinner = 0;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null || !string.Equals(
                    module.moduleName, ModPartModuleTable.PropSpinnerModuleName, StringComparison.Ordinal)) continue;
                string mirrored = ReadSavedPropField(partNode, spinner, "mirrorRotation")
                    ?? ModPartMember.ReadText(module, "mirrorRotation");
                string reversed = ReadSavedPropField(partNode, spinner, "reverseThrust")
                    ?? ModPartMember.ReadText(module, "reverseThrust");
                spinner++;
                ModSpinGhostInfo spin = BuildPropSpin(
                    module, mirrored, reversed, persistentId, partName, modelRoot, modelNode, cloneMap);
                if (spin != null) spins.Add(spin);
            }
            AppendFirespitterPropellers(prefab, persistentId, partName, modelRoot, modelNode, cloneMap, spins);
            AppendKerbetrotterRotors(prefab, persistentId, partName, modelRoot, modelNode, cloneMap, spins);
            AppendAquaticScrews(prefab, persistentId, partName, modelRoot, modelNode, cloneMap, spins);
            if (spins.Count == 0) return;
            if (synth == null) synth = new SynthesizedMotionGhostInfos();
            synth.modSpins = spins;
        }

        /// <summary>Sunk Works Maritime's RCS units. Most have no screw in their model, which is no miss.</summary>
        private static void AppendAquaticScrews(
            Part prefab, uint persistentId, string partName, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, List<ModSpinGhostInfo> spins)
        {
            int rcsIndex = -1;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                if (!(prefab.Modules[m] is ModuleRCS rcs)) continue;
                rcsIndex++;
                if (rcs.moduleName != ModPartModuleTable.AquaticRcsModuleName) continue;
                Transform screw = ResolveModPartTransform(
                    ModPartMember.ReadText(rcs, ModPartModuleTable.ScrewTransformField), modelRoot, modelNode, cloneMap, out _);
                if (screw == null || !ModPartMember.TryReadFloat(rcs, ModPartModuleTable.ScrewSpeedField, out float speed)) continue;
                Transform[] nozzles = prefab.FindModelTransforms(rcs.thrusterTransformName);
                // The module turns it by 60 times its "RPM" in degrees a second, for each nozzle at full power.
                spins.Add(new ModSpinGhostInfo
                {
                    partPersistentId = persistentId, rcsModuleIndex = rcsIndex,
                    rcsNozzles = nozzles != null && nozzles.Length > 0 ? nozzles.Length : 1,
                    bodies = { new ModSpinBody { t = screw, restRotation = screw.localRotation, degreesPerSecond = speed * 60f } },
                });
                ParsekLog.VerboseRateLimited("GhostVisual", $"rcs-screw-{partName}",
                    $"    RCS screw '{partName}' pid={persistentId}: turns '{screw.name}' at {(speed * 60f).ToString("F0", CultureInfo.InvariantCulture)} deg/s", 60.0);
            }
        }

        /// <summary>The first deploy row of the prefab that names a spin flag, or a spin row that names what it
        /// turns: the one the recorder reads.</summary>
        private static bool TryFindSpinRow(Part prefab, out ModPartModuleRow row, out PartModule module)
        {
            if (TryFindModPartModule(prefab, ModPartStateFamily.Spin, out module, out row) && row.spinBodies != null) return true;
            List<string> names = ModPartModulePoll.ModuleNames(prefab);
            bool stockDeploy = FlightRecorder.StockPosesDeploy(prefab);
            for (int m = 0; m < names.Count; m++)
            {
                module = prefab.Modules[m];
                if (ModPartModuleTable.TryGetOwningRow(names, m, ModPartStateFamily.Deploy, stockDeploy, out row)
                    && row.spinField != null) return true;
            }
            row = null;
            return false;
        }

        private static ModSpinGhostInfo BuildCentrifugeSpin(
            Part prefab, uint persistentId, string partName, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, DeployableGhostInfo deployable, ModPartModuleRow row,
            PartModule module)
        {
            string name = prefab.partInfo != null ? prefab.partInfo.name : partName;
            ModSpinBodyRow[] bodies = row.spinBodies;
            if (bodies == null && !ModPartModuleTable.TryGetSpinPart(name, out bodies))
            {
                LogModPartMiss(partName, persistentId, row.moduleName, "no spin transforms are known for this part");
                return null;
            }
            var info = new ModSpinGhostInfo { partPersistentId = persistentId };
            for (int b = 0; b < bodies.Length; b++)
            {
                string bodyName = bodies[b].transformField != null
                    ? ModPartMember.ReadText(module, bodies[b].transformField) : bodies[b].transformName;
                Transform t = ResolveModPartTransform(bodyName, modelRoot, modelNode, cloneMap, out _);
                if (t == null)
                {
                    LogModPartMiss(partName, persistentId, row.moduleName, $"no spin transform '{bodyName}'");
                    continue;
                }
                ResolveSpinBody(bodies[b], module, out Vector3 axis, out float rate, out float acceleration);
                var body = new ModSpinBody
                {
                    t = t, restRotation = t.localRotation, axisLocal = axis,
                    degreesPerSecond = rate, acceleration = acceleration,
                    unwindRate = bodies[b].unwindRate, limitDegrees = bodies[b].limitDegrees,
                };
                // A transform a deploy clip also turns spins from its deployed pose.
                int clips = deployable?.clips != null ? deployable.clips.Count : 1;
                for (int c = 0; c < clips; c++)
                {
                    DeployableGhostInfo clip = deployable?.clips != null ? deployable.clips[c] : deployable;
                    for (int i = 0; clip != null && clip.transforms != null && i < clip.transforms.Count; i++)
                    {
                        if (clip.transforms[i].t != t) continue;
                        body.restRotation = clip.transforms[i].deployedRot;
                        body.posedByClip = true;
                    }
                }
                info.bodies.Add(body);
            }
            if (info.bodies.Count == 0) return null;
            ParsekLog.VerboseRateLimited("GhostVisual", $"mod-spin-{partName}",
                $"    Mod spin '{partName}' pid={persistentId}: module={row.moduleName} bodies={info.bodies.Count}", 60.0);
            return info;
        }

        /// <summary>Pure over the module: the axis, rate and ramp of one turning transform.</summary>
        internal static void ResolveSpinBody(
            ModSpinBodyRow body, object module, out Vector3 axis, out float rate, out float acceleration)
        {
            if (body.axisField == null || !ModPartMember.TryReadVector(module, body.axisField, out axis))
                axis = body.aboutY ? new Vector3(0f, 1f, 0f) : new Vector3(0f, 0f, 1f);
            float share = body.shareField != null && ModPartMember.TryReadFloat(module, body.shareField, out float s) ? s : 1f;
            rate = body.degreesPerSecond * share;
            if (body.rateField != null && ModPartMember.TryReadFloat(module, body.rateField, out float factor)) rate *= factor;
            acceleration = body.closeField != null && ModPartMember.TryReadFloat(module, body.closeField, out float close)
                ? Math.Abs(rate) * close * share * 0.5f : body.acceleration;
        }

        private static ModSpinGhostInfo BuildPropSpin(
            PartModule module, string mirrored, string reversed, uint persistentId, string partName,
            Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            var info = new ModSpinGhostInfo { partPersistentId = persistentId, followsEngine = true };
            info.standardBlades = ResolveModPartTransforms(
                SplitTransformNames(ModPartMember.ReadText(module, "standardBladesName")),
                modelRoot, modelNode, cloneMap);
            // A mirrored engine has blades of its own beside them, and one of the two sets is hidden for good.
            List<Transform> mirroredBlades = ResolveModPartTransforms(
                SplitTransformNames(ModPartMember.ReadText(module, "mirrorBladesName")), modelRoot, modelNode, cloneMap);
            if (info.standardBlades != null && mirroredBlades != null)
            {
                bool showMirrored = IsTrueText(mirrored);
                SetModPartTransformsActive(showMirrored ? info.standardBlades : mirroredBlades, false);
                if (showMirrored) info.standardBlades = mirroredBlades;
                // The part as the game keeps it for building hides the mirrored set.
                SetModPartTransformsActive(info.standardBlades, true);
            }
            if (ModPartMember.TryReadFloat(module, "minThrustRotorBlur", out float blurPercent) && blurPercent > 0f)
                info.blurPower = blurPercent / 100f;
            string blurredName = ModPartMember.ReadText(module, "blurredRotorName");
            info.blurredBlades = ResolveModPartTransforms(
                SplitTransformNames(blurredName), modelRoot, modelNode, cloneMap);
            // Without a disc to show, the blades stay.
            if (info.blurredBlades == null) info.standardBlades = null;
            SetModPartTransformsActive(info.blurredBlades, false);

            Vector3 axis = ParsePropAxis(ModPartMember.ReadText(module, "rotorRotationAxis"));
            string rotorName = ModPartMember.ReadText(module, "rotorTransformName");
            Transform rotor = ResolveModPartTransform(rotorName, modelRoot, modelNode, cloneMap, out _);
            if (rotor == null || !ModPartMember.TryReadFloat(module, "rotorRPM", out float rpm))
                LogModPartMiss(partName, persistentId, module.moduleName, $"no rotor '{rotorName ?? "<none>"}' or no rate");
            else
                info.bodies.Add(PropBody(rotor, axis, ResolvePropDegreesPerSecond(rpm, mirrored, reversed)));
            // The disc is the rotor's sibling and turns by its own rate, about the same axis values
            // in its own frame.
            if (info.blurredBlades != null && ModPartMember.TryReadFloat(module, "blurredRotorRPM", out float discRpm)
                && discRpm != 0f)
                info.bodies.Add(PropBody(
                    info.blurredBlades[0], axis, ResolvePropDegreesPerSecond(discRpm, mirrored, reversed)));

            if (info.bodies.Count == 0 && info.blurredBlades == null) return null;
            ParsekLog.VerboseRateLimited("GhostVisual", $"mod-prop-{partName}",
                $"    Mod propeller '{partName}' pid={persistentId}: rotor='{rotorName}' bodies={info.bodies.Count} " +
                $"blades={(info.standardBlades != null ? info.standardBlades.Count : 0)} " +
                $"blurred={(info.blurredBlades != null ? info.blurredBlades.Count : 0)}", 60.0);
            return info;
        }

        private static ModSpinBody PropBody(Transform t, Vector3 axis, float degreesPerSecond)
            => new ModSpinBody
            {
                t = t, restRotation = t.localRotation, axisLocal = axis, degreesPerSecond = degreesPerSecond,
            };

        /// <summary>
        /// Pure: a field the part's nth <c>WBIPropSpinner</c> saved; null when it saved none. The mirror and
        /// reverse flags are set per placed part, so the prefab holds only their defaults.
        /// </summary>
        internal static string ReadSavedPropField(ConfigNode partNode, int ordinal, string field)
        {
            string saved = FindModuleNode(partNode, ModPartModuleTable.PropSpinnerModuleName, ordinal)?.GetValue(field);
            return string.IsNullOrEmpty(saved) ? null : saved;
        }

        /// <summary>Pure: <c>WBIPropSpinner</c>'s rate, its rpm field * 60 degrees per second, turned
        /// round by the saved mirrorRotation and again by reverseThrust.</summary>
        internal static float ResolvePropDegreesPerSecond(float rpm, string mirrorRotation, string reverseThrust)
            => rpm * 60f * (IsTrueText(mirrorRotation) ? -1f : 1f) * (IsTrueText(reverseThrust) ? -1f : 1f);

        private static bool IsTrueText(string text)
            => text != null && string.Equals(text.Trim(), "True", StringComparison.OrdinalIgnoreCase);

        /// <summary>Pure: <c>rotorRotationAxis</c>, "x,y,z" in the rotor's own frame. Anything but three
        /// parts is the module's default 0,0,1, and a part that is no number keeps the default's.</summary>
        internal static Vector3 ParsePropAxis(string text)
        {
            var axis = new Vector3(0f, 0f, 1f);
            string[] parts = text != null ? text.Split(',') : new string[0];
            if (parts.Length != 3) return axis;
            for (int i = 0; i < 3; i++)
                if (float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) axis[i] = v;
            return axis;
        }

        /// <summary>Pure: a transform name field that holds a comma separated list.</summary>
        internal static List<string> SplitTransformNames(string names)
        {
            var list = new List<string>();
            string[] parts = names != null ? names.Split(',') : new string[0];
            for (int i = 0; i < parts.Length; i++)
            {
                string name = parts[i].Trim();
                if (name.Length > 0) list.Add(name);
            }
            return list;
        }

        /// <summary>
        /// Station Parts' adjustable legs (<c>ModuleAdjustableLeg</c>): each saved module puts its
        /// extender where the mod's load does. The mesh and the foot are the extender's children.
        /// An extension changed during the recording is not followed. The foot is turned as the mod turns
        /// it away from the ground (<c>CalculateFootAngle</c>); its tilt to a slope is not saved.
        /// </summary>
        private static void PoseAdjustableLegs(
            Part prefab, ConfigNode partNode, uint persistentId, string partName, Transform modelRoot,
            Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            List<ConfigNode> saved = SnapshotModulesNamed(partNode, ModPartModuleTable.AdjustableLegModuleName);
            int leg = 0, posed = 0, feet = 0;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null || !string.Equals(
                    module.moduleName, ModPartModuleTable.AdjustableLegModuleName, StringComparison.Ordinal)) continue;
                ConfigNode node = leg < saved.Count ? saved[leg] : null;
                leg++;
                if (node == null) continue;
                string extenderName = ModPartMember.ReadText(module, "ExtenderTransformName");
                string baseName = ModPartMember.ReadText(module, "BaseTransformName");
                Transform extender = ResolveModPartTransform(extenderName, modelRoot, modelNode, cloneMap, out _);
                Transform legBase = string.IsNullOrEmpty(baseName) ? null : FindTransformRecursive(modelRoot, baseName);
                if (extender == null || legBase == null
                    || !ModPartMember.TryReadFloat(module, "ExtenderMin", out float min)
                    || !ModPartMember.TryReadFloat(module, "ExtenderMax", out float max)
                    || !TryResolveLegTravel(node.GetValue("LegExtension"), min, max, out float travel))
                {
                    LogModPartMiss(partName, persistentId, module.moduleName,
                        $"leg {leg}: no extender '{extenderName}', base '{baseName}' or extension");
                    continue;
                }
                extender.localPosition = legBase.localPosition - Vector3.forward * travel;
                Transform foot = ResolveModPartTransform(ModPartMember.ReadText(module, "FootTransformName"),
                    modelRoot, modelNode, cloneMap, out _);
                Transform part = modelNode.parent;
                // Without the flag the mod turns the foot against the world's axes: left as modelled.
                if (foot != null && part != null
                    && string.Equals(ModPartMember.ReadText(module, "FeetPointOutwards"), "True", StringComparison.Ordinal))
                {
                    foot.rotation = Quaternion.LookRotation(part.up, foot.position - part.position);
                    feet++;
                }
                posed++;
            }
            if (posed > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", $"mod-legs-{partName}",
                    $"    Mod legs '{partName}' pid={persistentId}: posed={posed} of {leg} feet={feet}", 60.0);
        }

        /// <summary>
        /// A wind turbine's head (<c>ModulePETTurbine</c>), turned into the wind as it was saved. The mod
        /// folds it from its modelled heading, so a folded one keeps that. A turn of the wind during the
        /// recording is not followed.
        /// </summary>
        private static void PoseWindTurbineHead(
            Part prefab, ConfigNode partNode, uint persistentId, string partName, Transform modelRoot,
            Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            ConfigNode saved = FindModuleNode(partNode, ModPartModuleTable.WindTurbineModuleName, 0);
            if (saved == null || !TryReadTurbineHeading(saved, out float[] q)) return;
            string pivotName = null;
            for (int m = 0; m < prefab.Modules.Count && pivotName == null; m++)
                if (prefab.Modules[m] != null
                    && prefab.Modules[m].moduleName == ModPartModuleTable.WindTurbineModuleName)
                    pivotName = ModPartMember.ReadText(prefab.Modules[m], "rotationPivotName");
            if (string.IsNullOrEmpty(pivotName)) return;
            Transform pivot = ResolveModPartTransform(pivotName, modelRoot, modelNode, cloneMap, out _);
            if (pivot == null)
            {
                LogModPartMiss(partName, persistentId, ModPartModuleTable.WindTurbineModuleName, $"no pivot '{pivotName}'");
                return;
            }
            pivot.localRotation = new Quaternion(q[0], q[1], q[2], q[3]);
            ParsekLog.VerboseRateLimited("GhostVisual", $"wind-turbine-{partName}",
                $"    Wind turbine '{partName}' pid={persistentId}: head at {pivot.localRotation.eulerAngles}", 60.0);
        }

        /// <summary>Pure: the saved heading of a turbine that is not folded, as x, y, z, w; false for one
        /// that never turned (the identity it starts with) or cannot be read. Stock saves a Quaternion field
        /// as "(x, y, z, w)" (<c>BaseField.GetStringValue</c>).</summary>
        internal static bool TryReadTurbineHeading(ConfigNode saved, out float[] heading)
        {
            heading = null;
            string[] items = saved.GetValue("savedRotation")?.Split(
                new[] { '(', ')', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (saved.GetValue("deployState") == "RETRACTED" || items == null || items.Length != 4) return false;
            var q = new float[4];
            float length = 0f;
            for (int i = 0; i < 4; i++)
            {
                if (!float.TryParse(items[i], NumberStyles.Float, CultureInfo.InvariantCulture, out q[i])) return false;
                length += q[i] * q[i];
            }
            if (!(length > 0.9f && length < 1.1f) || Math.Abs(q[3]) >= 1f) return false;
            heading = q;
            return true;
        }

        /// <summary>Pure: how far a leg's extender stands below its base, from the saved 0 to 100.</summary>
        internal static bool TryResolveLegTravel(string legExtension, float min, float max, out float travel)
        {
            travel = 0f;
            if (!float.TryParse(legExtension, NumberStyles.Float, CultureInfo.InvariantCulture, out float percent)
                || float.IsNaN(percent)) return false;
            travel = (max - min) * (Math.Max(0f, Math.Min(100f, percent)) / 100f) + min;
            return true;
        }

        private static void SetModPartTransformsActive(List<Transform> transforms, bool active)
        {
            for (int i = 0; transforms != null && i < transforms.Count; i++)
                transforms[i].gameObject.SetActive(active);
        }

        private static Transform ResolveModPartTransform(
            string name, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            out Transform source)
        {
            source = string.IsNullOrEmpty(name) ? null : FindTransformRecursive(modelRoot, name);
            return source != null
                ? ResolveGhostTransformForPrefabTransform(source, modelRoot, modelNode, cloneMap) : null;
        }

        private static List<Transform> ResolveModPartTransforms(
            List<string> names, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            var result = new List<Transform>();
            for (int i = 0; i < names.Count; i++)
            {
                Transform ghost = ResolveModPartTransform(names[i], modelRoot, modelNode, cloneMap, out _);
                if (ghost != null) result.Add(ghost);
            }
            return result.Count > 0 ? result : null;
        }

        private static void LogModPartMiss(string partName, uint persistentId, string moduleName, string reason)
            => ParsekLog.VerboseRateLimited("GhostVisual", $"mod-part-miss-{partName}-{moduleName}-{reason}",
                string.Format(CultureInfo.InvariantCulture,
                    "    Mod part module {0} on '{1}' pid={2}: {3}; the ghost does not draw it",
                    moduleName, partName, persistentId, reason), 60.0);
    }
}
