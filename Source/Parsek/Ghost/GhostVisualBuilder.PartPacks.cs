using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    internal static partial class GhostVisualBuilder
    {
        // What the part packs' own modules build when a part starts and the prefab does not show:
        // adjustable fairings (GhostAdjustableFairing), lengthened tanks (GhostConfigurableTank),
        // Firespitter propellers (PropellerMotion) and Interstellar Fuel Switch tanks that show their
        // fill (GhostFillClips).

        /// <summary>
        /// Builds an adjustable fairing as the module does, from the ghost's own copies of the pieces, hides
        /// those copies, and adds the fairing to the part's jettison transforms: the module destroys all
        /// of it when it deploys, which is recorded as ShroudJettisoned.
        /// </summary>
        private static void BuildAdjustableFairing(
            AdjustableFairingPlan plan, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName,
            ref JettisonGhostInfo jettison)
        {
            if (plan == null) return;
            Transform cone = FairingPiece(plan.Cone, modelRoot, cloneMap);
            if (cone == null)
            {
                LogModPartMiss(partName, persistentId, ModPartModuleTable.AdjustableFairingModuleName,
                    $"no cone '{plan.Cone.TransformName}' on the ghost model");
                return;
            }
            Transform cap = FairingPiece(plan.Cap, modelRoot, cloneMap);
            Transform wall = FairingPiece(plan.Wall, modelRoot, cloneMap);
            Transform wallBase = FairingPiece(plan.WallBase, modelRoot, cloneMap);

            Transform root = NewFairingNode("FairingRoot", modelNode);
            for (int s = 0; s < plan.Slices; s++)
            {
                Transform slice = NewFairingNode("FairingSlice", root);
                slice.localRotation = Quaternion.AngleAxis(360f / plan.Slices * s, plan.Axis);
                Transform sub = NewFairingNode("FairingSlice-Sub", slice);
                Transform top = NewFairingNode("FairingCone", sub);
                top.localPosition = plan.Axis * (plan.SegmentLength * plan.Segments);
                CopyFairingPiece(cone, top, plan.Cone.RootOffset, plan.Scale);
                if (s == 0 && cap != null) CopyFairingPiece(cap, top, plan.Cap.RootOffset, plan.Scale);
                if (wallBase != null) CopyFairingPiece(wallBase, sub, plan.WallBase.RootOffset, plan.Scale);
                for (int w = 0; wall != null && w < plan.Segments; w++)
                    CopyFairingPiece(
                        wall, sub, plan.Axis * (plan.SegmentLength * w) + plan.Wall.RootOffset, plan.Scale);
            }
            foreach (Transform piece in new[] { cone, cap, wall, wallBase })
                if (piece != null) piece.gameObject.SetActive(false);
            if (jettison == null)
                jettison = new JettisonGhostInfo
                {
                    partPersistentId = persistentId, partName = partName, jettisonTransforms = new List<Transform>(),
                };
            jettison.jettisonTransforms.Add(root);
            ParsekLog.VerboseRateLimited("GhostVisual", $"adjustable-fairing-{partName}",
                $"    Adjustable fairing '{partName}' pid={persistentId}: slices={plan.Slices} walls={plan.Segments} " +
                $"cap={cap != null} base={wallBase != null}", 60.0);
        }

        /// <summary>Gives a KIU Pack tank its saved length (<see cref="GhostConfigurableTank"/>): the two
        /// ends move apart and copies of the template, already painted, fill the gap.</summary>
        private static bool BuildConfigurableTank(
            ConfigurableTankPlan plan, Transform modelRoot, Dictionary<Transform, Transform> cloneMap,
            uint persistentId, string partName)
        {
            if (plan == null) return false;
            Transform bottom = TankPiece(plan.BottomTransform, modelRoot, cloneMap);
            Transform top = TankPiece(plan.TopTransform, modelRoot, cloneMap);
            Transform template = TankPiece(plan.TemplateTransform, modelRoot, cloneMap);
            if (bottom == null || top == null || template == null)
            {
                // The module refuses such a model too, and leaves it as it is.
                LogModPartMiss(partName, persistentId, GhostConfigurableTank.ModuleName,
                    $"no '{plan.BottomTransform}', '{plan.TopTransform}' or '{plan.TemplateTransform}' on the ghost model");
                return false;
            }
            bottom.localPosition = Vector3.up * plan.BottomOffset;
            top.localPosition = Vector3.up * plan.TopOffset;
            for (int i = 0; i < plan.Segments; i++)
            {
                Transform copy = UnityEngine.Object.Instantiate(template.gameObject, template.parent).transform;
                copy.name = "TankExtension_" + i.ToString(CultureInfo.InvariantCulture);
                copy.localPosition = Vector3.up * plan.SegmentHeight(i);
                copy.localRotation = template.localRotation;
                // CZ-10B's template is authored at scale zero.
                copy.localScale = Vector3.one;
                copy.gameObject.SetActive(true);
            }
            template.gameObject.SetActive(false);
            ParsekLog.VerboseRateLimited("GhostVisual", $"configurable-tank-{partName}-{plan.Segments}",
                string.Format(CultureInfo.InvariantCulture,
                    "    Configurable tank '{0}' pid={1}: segments={2} bottom={3:F2} top={4:F2}",
                    partName, persistentId, plan.Segments, plan.BottomOffset, plan.TopOffset), 60.0);
            return true;
        }

        private static Transform TankPiece(
            string name, Transform modelRoot, Dictionary<Transform, Transform> cloneMap)
        {
            Transform source = FindTransformRecursive(modelRoot, name);
            return source != null && cloneMap.TryGetValue(source, out Transform ghost) ? ghost : null;
        }

        private static Transform FairingPiece(
            AdjustableFairingPiece piece, Transform modelRoot, Dictionary<Transform, Transform> cloneMap)
        {
            Transform source = piece != null && piece.IsUsable ? FindTransformRecursive(modelRoot, piece.TransformName) : null;
            return source != null && cloneMap.TryGetValue(source, out Transform ghost) ? ghost : null;
        }

        private static Transform NewFairingNode(string name, Transform parent)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        private static void CopyFairingPiece(Transform piece, Transform parent, Vector3 position, float scale)
        {
            Transform copy = UnityEngine.Object.Instantiate(piece.gameObject, parent).transform;
            copy.localPosition = position;
            copy.localScale *= scale;
            copy.gameObject.SetActive(true);
        }

        /// <summary>
        /// Builds a Firespitter propeller of adjustable size as its module does: the blades it copies, the
        /// blade and engine lengths, the exhausts, and without the objects only the parts list shows.
        /// </summary>
        private static void BuildTweakedPropeller(
            PropellerTweakPlan plan, Transform modelRoot, Dictionary<Transform, Transform> cloneMap,
            uint persistentId, string partName)
        {
            if (plan == null) return;
            Transform Ghost(string name)
            {
                Transform source = FindTransformRecursive(modelRoot, name);
                return source != null && cloneMap.TryGetValue(source, out Transform ghost) ? ghost : null;
            }
            foreach (Transform source in FindTransformsRecursive(modelRoot, plan.Preview))
                if (cloneMap.TryGetValue(source, out Transform preview) && preview != null) preview.gameObject.SetActive(false);

            Transform root = Ghost(plan.PropellerRoot), blade = Ghost(plan.BladeRoot);
            if (root == null || blade == null)
            {
                LogModPartMiss(partName, persistentId, ModPartModuleTable.FirespitterTweakModuleName,
                    $"no propeller '{plan.PropellerRoot}' or blade '{plan.BladeRoot}'");
                return;
            }
            Transform extender = Ghost(plan.EngineExtender), exhaust = Ghost(plan.Exhaust);
            if (extender != null)
            {
                extender.localScale = plan.ExtenderScale;
                Transform end = Ghost(plan.EngineEnd), section = Ghost(plan.MovableSection);
                if (end != null && section != null) section.position = end.position;
                Renderer first = exhaust != null ? exhaust.GetComponent<Renderer>() : null;
                if (first != null) first.enabled = plan.Exhausts > 0;
                for (int e = 1; exhaust != null && e < plan.Exhausts; e++)
                    CopyModelObject(exhaust, exhaust.parent).localPosition = exhaust.localPosition + plan.ExhaustStep * e;
            }
            foreach (Transform part in blade.GetComponentsInChildren<Transform>(true))
                if (part.name == plan.BladeScaler) part.localScale = plan.BladeScale;
            for (int b = 1; b < plan.Blades; b++)
            {
                Transform copy = CopyModelObject(blade, root);
                copy.position = blade.position;
                copy.localRotation = Quaternion.Euler(plan.BladeEuler(b));
                // The module sets this before the blade length, which a scaler that is the blade root takes back.
                copy.localScale = blade.name == plan.BladeScaler ? plan.BladeScale : Vector3.one;
            }
            ParsekLog.VerboseRateLimited("GhostVisual", $"fs-tweak-{partName}",
                string.Format(CultureInfo.InvariantCulture,
                    "    Adjustable propeller '{0}' pid={1}: blades={2} length={3:F2} engine={4} exhausts={5}",
                    partName, persistentId, plan.Blades, plan.BladeScale.x, extender != null, plan.Exhausts), 60.0);
        }

        /// <summary>A copy that keeps the object's name, so what looks for the model's objects finds it.</summary>
        private static Transform CopyModelObject(Transform source, Transform parent)
        {
            Transform copy = UnityEngine.Object.Instantiate(source.gameObject, parent).transform;
            copy.name = source.name;
            return copy;
        }

        /// <summary>
        /// The parts of a Firespitter gear a script turns beside its clip (<c>FSanimateManually</c>): from the
        /// pose of the model's "End" object, gear down, to the modelled one, gear up. The side the gear
        /// is mounted on picks "EndInverted", and is saved.
        /// </summary>
        private static void AddGearSwivels(
            Part prefab, ConfigNode partNode, DeployableGhostInfo info, Transform modelRoot,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName)
        {
            if (info?.transforms == null) return;
            List<ConfigNode> saved = null;
            int n = 0;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null || module.moduleName != ModPartModuleTable.FirespitterSwivelModuleName) continue;
                if (saved == null) saved = SnapshotModulesNamed(partNode, module.moduleName);
                bool inverted = n < saved.Count && IsTrueText(saved[n].GetValue("invertMotion"))
                    && ModPartMember.ReadText(module, "allowInvert") == "1";
                n++;
                string name = ModPartMember.ReadText(module, "targetObject");
                Transform source = FindTransformRecursive(modelRoot, name);
                Transform end = FindTransformRecursive(modelRoot, name + (inverted ? "EndInverted" : "End"));
                if (source == null || end == null || !cloneMap.TryGetValue(source, out Transform ghost) || ghost == null)
                {
                    LogModPartMiss(partName, persistentId, module.moduleName, $"no '{name}' or no end pose of it");
                    continue;
                }
                info.transforms.RemoveAll(s => s.t == ghost);
                info.transforms.Add(new DeployableTransformState
                {
                    t = ghost, stowedPos = source.localPosition, deployedPos = source.localPosition,
                    stowedRot = source.localRotation, deployedRot = end.localRotation,
                    stowedScale = source.localScale, deployedScale = source.localScale,
                });
            }
        }

        /// <summary>The part's Firespitter propellers, one info each. They follow the recorded engine, or the
        /// recorded spin where the engine is Firespitter's own.</summary>
        private static void AppendFirespitterPropellers(
            Part prefab, uint persistentId, string partName, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, List<ModSpinGhostInfo> spins)
        {
            PartModule ownEngine = null;
            ModuleEngines stockEngine = null;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null) continue;
                if (stockEngine == null) stockEngine = module as ModuleEngines;
                if (ownEngine == null
                    && (module.moduleName == ModPartModuleTable.FirespitterEngineModuleName
                        || module.moduleName == ModPartModuleTable.FirespitterRotorModuleName)) ownEngine = module;
            }
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null || module.moduleName != ModPartModuleTable.FirespitterPropellerModuleName) continue;
                var info = new PropellerGhostInfo { motion = new PropellerMotion() };
                string name = ModPartMember.ReadText(module, "propellerName");
                Transform propeller = ResolveModPartTransform(name, modelRoot, modelNode, cloneMap, out _);
                bool runs = stockEngine != null
                    ? SetStockEnginePace(info.motion, module, stockEngine.engineAccelerationSpeed)
                    : ownEngine != null && SetOwnEnginePace(info.motion, module, ownEngine);
                if (propeller == null || !runs)
                {
                    LogModPartMiss(partName, persistentId, module.moduleName,
                        propeller == null ? $"no propeller '{name}'" : "no engine or no run-up time");
                    continue;
                }
                BindPropellerDisc(info, module, modelRoot, modelNode, cloneMap);
                // Two modules may turn one transform, and their turns add up.
                ModSpinGhostInfo earlier = spins.Find(s => s.propeller != null && s.propeller.propeller == propeller);
                if (earlier != null)
                    earlier.propeller.motion.bladeRate += info.motion.bladeRate;
                else
                {
                    info.propeller = propeller;
                    info.propellerRest = propeller.localRotation;
                }
                GhostPlaybackLogic.ShowPropellerDisc(info, false);
                spins.Add(new ModSpinGhostInfo
                {
                    partPersistentId = persistentId, followsEngine = stockEngine != null, propeller = info,
                });
                ParsekLog.VerboseRateLimited("GhostVisual", $"fs-propeller-{partName}-{m}",
                    string.Format(CultureInfo.InvariantCulture,
                        "    Propeller '{0}' pid={1}: '{2}' rate={3:F0} disc rate={4:F0} from {5:F2} blades={6} discs={7} " +
                        "follows={8}", partName, persistentId, name, info.motion.bladeRate, info.motion.discRate,
                        info.motion.discFrom, info.blades.Count, info.discs.Count,
                        stockEngine != null ? "engine" : "spin"), 60.0);
            }
        }

        /// <summary>
        /// The rotors of Feline Utility Rovers' hover engines and its boat's propeller
        /// (<c>ModuleKerbetrotterEngineAnimation</c> 1.3.6), which turn with the running engine's power about
        /// their own Z. The config's <c>speedCurve</c> and <c>rotationAxis</c> are private fields: Unity does
        /// not copy them from the prefab to a part in flight, so the real rotor does without them too.
        /// </summary>
        private static void AppendKerbetrotterRotors(
            Part prefab, uint persistentId, string partName, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, List<ModSpinGhostInfo> spins)
        {
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null || module.moduleName != ModPartModuleTable.KerbetrotterRotor) continue;
                string name = ModPartMember.ReadText(module, "transformName");
                List<Transform> rotors = GhostTransformsNamed(new List<string> { name }, modelRoot, modelNode, cloneMap);
                ModPartMember.TryReadFloat(module, "maxRotationSpeed", out float most);
                ModPartMember.TryReadFloat(module, "minRotationSpeed", out float least);
                ModPartMember.TryReadFloat(module, "speedChangeRate", out float seconds);
                if (rotors.Count == 0 || !(most > 0f) || !(seconds > 0f))
                {
                    LogModPartMiss(partName, persistentId, module.moduleName,
                        rotors.Count == 0 ? $"no rotor '{name}'" : "no speed or run-up time");
                    continue;
                }
                foreach (Transform rotor in rotors)
                    spins.Add(new ModSpinGhostInfo
                    {
                        partPersistentId = persistentId, followsEngine = true, propeller = new PropellerGhostInfo
                        {
                            propeller = rotor, propellerRest = rotor.localRotation, motion = new PropellerMotion
                            {
                                bladeRate = most * 360f, response = 1f / seconds, followsPower = true, idleShare = least / most,
                            },
                        },
                    });
                ParsekLog.VerboseRateLimited("GhostVisual", $"kerbetrotter-rotor-{partName}-{m}",
                    string.Format(CultureInfo.InvariantCulture,
                        "    Rotor '{0}' pid={1}: '{2}' x{3} rate={4:F0} idle={5:F2} run-up={6:F2}",
                        partName, persistentId, name, rotors.Count, most * 360f, least / most, seconds), 60.0);
            }
        }

        private static bool SetStockEnginePace(PropellerMotion motion, PartModule spinner, float acceleration)
        {
            if (!ModPartMember.TryReadFloat(spinner, "spinUpTime", out float seconds) || !(seconds > 0f)
                || !(acceleration > 0f) || !ModPartMember.TryReadFloat(spinner, "rotationSpeed", out float rpm)) return false;
            motion.bladeRate = rpm * 6f;
            motion.response = acceleration / seconds;
            return true;
        }

        /// <summary>Beside Firespitter's own engine the propeller takes its top speed and turns the way
        /// that is counted, forward.</summary>
        private static bool SetOwnEnginePace(PropellerMotion motion, PartModule spinner, PartModule engine)
        {
            if (!ModPartMember.TryReadFloat(engine, "maxRPM", out float top) || !(top > 0f)
                || !ModPartMember.TryReadFloat(engine, "powerProduction", out float power)
                || !ModPartMember.TryReadFloat(engine, "engineBrake", out float brake)) return false;
            motion.bladeRate = top * 6f;
            motion.gain = power / top;
            motion.loss = brake / top;
            return true;
        }

        /// <summary>The disc and the blades it stands for. With no disc, or a named blade missing, the
        /// module never shows the disc.</summary>
        private static void BindPropellerDisc(
            PropellerGhostInfo info, PartModule module, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap)
        {
            if (!ModPartMember.TryReadFloat(module, "useRotorDiscSwap", out float swap) || swap != 1f) return;
            bool everyMatch = IsTrueText(ModPartMember.ReadText(module, "duplicatedBlades"));
            string discName = ModPartMember.ReadText(module, "rotorDiscName");
            List<Transform> discs = PropellerObjects(discName, everyMatch, modelRoot, modelNode, cloneMap);
            AddRenderers(discs, info.discs);
            if (discs.Count == 0) return;
            var blades = new List<Transform>();
            for (int b = 1; b <= (everyMatch ? 1 : 6); b++)
            {
                string bladeName = ModPartMember.ReadText(module, "blade" + b.ToString(CultureInfo.InvariantCulture));
                if (string.IsNullOrEmpty(bladeName)) continue;
                List<Transform> found = PropellerObjects(bladeName, everyMatch, modelRoot, modelNode, cloneMap);
                if (found.Count == 0) return;
                blades.AddRange(found);
            }
            if (!ModPartMember.TryReadFloat(module, "rotorDiscFadeInStart", out float from)
                || !ModPartMember.TryReadFloat(module, "rotorDiscSpeed", out float rpm)) return;
            AddRenderers(blades, info.blades);
            info.motion.discFrom = from;
            info.motion.discRate = rpm * 6f;
            info.motion.discTurnsPropeller = everyMatch;
            if (everyMatch) return;
            info.disc = discs[0];
            info.discRest = discs[0].localRotation;
        }

        private static List<Transform> PropellerObjects(
            string name, bool everyMatch, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap)
        {
            var result = new List<Transform>();
            foreach (Transform source in SwitchedTransforms(modelRoot, name, everyMatch))
            {
                Transform ghost = ResolveGhostTransformForPrefabTransform(source, modelRoot, modelNode, cloneMap);
                if (ghost != null) result.Add(ghost);
            }
            // The copied blades too, which no model object stands for.
            if (everyMatch && result.Count > 0)
                foreach (Transform t in modelNode.GetComponentsInChildren<Transform>(true))
                    if (t.name == result[0].name && !result.Contains(t)) result.Add(t);
            return result;
        }

        private static void AddRenderers(List<Transform> transforms, List<Renderer> renderers)
        {
            foreach (Transform t in transforms)
            {
                Renderer renderer = t.GetComponent<Renderer>();
                if (renderer != null) renderers.Add(renderer);
            }
        }

        /// <summary>Poses the clip of each filling tank module at the snapshot's fill. A fill that changes
        /// during the recording is not followed.</summary>
        private static void PoseFillClips(
            Part prefab, ConfigNode partNode, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName,
            HeatGhostInfo heatInfo, LightGhostInfo lightInfo, List<ColorChangerGhostInfo> colorChangerInfos)
        {
            HashSet<Material> materials = null;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null || Array.IndexOf(ModPartModuleTable.FillClipModuleNames, module.moduleName) < 0) continue;
                string clip = ModPartMember.ReadText(module, "animationName");
                ModClipSamples samples = GetModClipSamples(modelRoot, ProceduralPartCopy.CacheName(prefab), clip);
                if (materials == null)
                    materials = new HashSet<Material>(
                        CollectPartOwnedMaterialProperties(heatInfo, lightInfo, colorChangerInfos).Keys);
                ModClipGhostInfo info = samples != null
                    ? BindModClip(samples, modelRoot, modelNode, cloneMap, materials) : null;
                if (info == null)
                {
                    LogModPartMiss(partName, persistentId, module.moduleName, $"clip '{clip}' moves nothing");
                    continue;
                }
                info.kind = ModClipKind.Held;
                float exponent = ModPartMember.TryReadFloat(module, "animationExponent", out float e) ? e : 1f;
                float most = ModPartMember.TryReadFloat(module, "maximumRatio", out float r) ? r : 1f;
                float position = GhostFillClips.Position(
                    partNode, ModPartMember.ReadText(module, "resourceName"), exponent, most, ReadResourceDensity);
                GhostPlaybackLogic.WriteModClip(info, position);
                ParsekLog.VerboseRateLimited("GhostVisual", $"fill-clip-{partName}-{m}",
                    string.Format(CultureInfo.InvariantCulture,
                        "    Fill clip '{0}' pid={1}: module={2} clip='{3}' at {4:F3}",
                        partName, persistentId, module.moduleName, clip, position), 60.0);
            }
        }

        /// <summary>
        /// Poses the clip of each mod module the recorder leaves out, because a stock deploy module owns
        /// the part's deploy events (<see cref="FlightRecorder.StockPosesDeploy"/>), as the snapshot saved
        /// it: the model alone may stand open (the dish of the Raidernick packs' Venera 1). A press during
        /// the recording is not followed.
        /// </summary>
        private static void PoseClipsBesideStockDeploy(
            Part prefab, ConfigNode partNode, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName,
            DeployableGhostInfo deployable, HeatGhostInfo heatInfo, LightGhostInfo lightInfo,
            List<ColorChangerGhostInfo> colorChangerInfos)
        {
            if (!FlightRecorder.StockPosesDeploy(prefab)) return;
            HashSet<Material> materials = null;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null
                    || !ModPartModuleTable.TryGetRow(module.moduleName, ModPartStateFamily.Deploy, out ModPartModuleRow row)
                    || !row.ownClip || ModPartModulePoll.IsOneWay(row, module)) continue;
                int ordinal = 0;
                for (int i = 0; i < m; i++)
                    if (prefab.Modules[i] != null && prefab.Modules[i].moduleName == module.moduleName) ordinal++;
                float position = ClipPositionFromSave(row, FindModuleNode(partNode, module.moduleName, ordinal));
                if (float.IsNaN(position)) continue;
                string clip = ResolveModPartClipName(row, module);
                ModClipSamples samples = GetModClipSamples(modelRoot, ProceduralPartCopy.CacheName(prefab), clip);
                if (materials == null)
                {
                    materials = new HashSet<Material>(
                        CollectPartOwnedMaterialProperties(heatInfo, lightInfo, colorChangerInfos).Keys);
                    AddDeployColorMaterials(deployable, materials);
                }
                ModClipGhostInfo info = samples != null
                    ? BindModClip(samples, modelRoot, modelNode, cloneMap, materials) : null;
                // What the recorded deploy moves stays its own.
                info?.transforms.RemoveAll(
                    moved => deployable?.transforms != null && deployable.transforms.Exists(own => own.t == moved.t));
                if (info == null || (info.transforms.Count == 0 && info.colors.Count == 0))
                {
                    LogModPartMiss(partName, persistentId, module.moduleName, $"clip '{clip}' moves nothing");
                    continue;
                }
                info.kind = ModClipKind.Held;
                GhostPlaybackLogic.WriteModClip(info, position);
                ParsekLog.VerboseRateLimited("GhostVisual", $"saved-clip-{partName}-{m}",
                    string.Format(CultureInfo.InvariantCulture,
                        "    Saved clip '{0}' pid={1}: module={2} clip='{3}' at {4:F0}, beside the part's stock deploy, " +
                        "transforms={5} colors={6}", partName, persistentId, module.moduleName, clip, position,
                        info.transforms.Count, info.colors.Count), 60.0);
            }
        }

        /// <summary>Pure: where a deploy row's clip stands by the module's saved state: one of its two ends;
        /// NaN when nothing readable was saved, and for a one-shot clip that has not played, which leaves
        /// the model as it is.</summary>
        internal static float ClipPositionFromSave(ModPartModuleRow row, ConfigNode moduleNode)
        {
            switch (row.Classify(moduleNode?.GetValue(row.SavedStateKey)))
            {
                case ModPartStateRead.On: return row.deployedTime;
                case ModPartStateRead.Off: return row.clipStartsState ? float.NaN : row.StowedTime;
                default: return float.NaN;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadResourceDensity(string resourceName)
        {
            PartResourceDefinition definition = string.IsNullOrEmpty(resourceName)
                ? null : PartResourceLibrary.Instance.GetDefinition(resourceName);
            return definition != null ? definition.density : 0f;
        }
    }
}
