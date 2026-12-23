using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    internal static partial class GhostVisualBuilder
    {
        // The decision units of AddPartVisuals: which renderers a part's ghost keeps, which
        // optional visuals it builds, and the per-part diagnostic lines. Each one is a block of
        // AddPartVisuals lifted out verbatim; the Unity object creation stays in AddPartVisuals.

        /// <summary>
        /// A part whose model holds no MeshRenderer and no SkinnedMeshRenderer (a null array
        /// counts as empty) builds no ghost visual at all.
        /// </summary>
        internal static bool HasNoRendererComponents(
            MeshRenderer[] meshRenderers, SkinnedMeshRenderer[] skinnedRenderers)
        {
            return (meshRenderers == null || meshRenderers.Length == 0) &&
                (skinnedRenderers == null || skinnedRenderers.Length == 0);
        }

        /// <summary>
        /// Whether renderers on inactive GameObjects are skipped: only for a part with
        /// ModulePartVariants whose prefab shows at least one active renderer. A variant part
        /// with no active renderer at all keeps every renderer (the variant fallback).
        /// </summary>
        internal static bool ShouldFilterInactiveVariantRenderers(
            bool hasPartVariants, int activeMR, int activeSMR)
        {
            return hasPartVariants && (activeMR > 0 || activeSMR > 0);
        }

        /// <summary>
        /// Every transform name whose renderers a stock module deactivates on its flight start,
        /// so the ghost leaves them out: the FlagDecalBackground meshes other than the selected
        /// one, a ModuleRoboticServoHinge's piston arm, and the models a Planetary Base Systems part
        /// was not built with. One Verbose line per source.
        /// </summary>
        internal static HashSet<string> ResolveStockHiddenTransformNames(
            Part prefab, ConfigNode partConfig, ConfigNode partNode, string selectedVariantName,
            string partName, uint persistentId)
        {
            var names = new HashSet<string>(System.StringComparer.Ordinal);

            ConfigNode flagConfig = FindModuleNode(partConfig, "FlagDecalBackground");
            if (flagConfig != null)
            {
                HashSet<string> hiddenFlagMeshes = ResolveFlagDecalHiddenMeshNames(
                    flagConfig, FindModuleNode(partNode, "FlagDecalBackground"), selectedVariantName);
                names.UnionWith(hiddenFlagMeshes);
                ParsekLog.VerboseRateLimited("GhostVisual", $"flag-meshes-{partName}",
                    $"  Part '{partName}' pid={persistentId}: FlagDecalBackground hides " +
                    $"{hiddenFlagMeshes.Count} flag mesh(es) (variant='{selectedVariantName ?? "<none>"}')", 60.0);
            }

            if (FindModuleNode(partConfig, "ModuleRoboticServoHinge") != null)
            {
                HashSet<string> pistons = ParseHingePistonTransformNames(
                    ReadHingePistonTransformsRaw(prefab));
                names.UnionWith(pistons);
                ParsekLog.VerboseRateLimited("GhostVisual", $"hinge-pistons-{partName}",
                    $"  Part '{partName}' pid={persistentId}: ModuleRoboticServoHinge hides " +
                    $"piston transform(s) [{string.Join(", ", pistons)}]", 60.0);
            }

            HashSet<string> unchosenModels = GhostAttachedMeshes.ResolveUnchosenModelNames(partConfig, partNode);
            if (unchosenModels != null)
            {
                names.UnionWith(unchosenModels);
                ParsekLog.VerboseRateLimited("GhostVisual", $"unchosen-models-{partName}",
                    $"  Part '{partName}' pid={persistentId}: the saved model choice leaves out " +
                    $"[{string.Join(", ", unchosenModels)}]", 60.0);
            }

            return names;
        }

        /// <summary>
        /// Stock <c>ModuleRoboticServoHinge.pistonTransforms</c> default (KSP 1.12.5,
        /// decompiled): a private [SerializeField] string, not a KSPField, so no part config
        /// can change it; <c>OnStart</c> and both inventory-mode hooks call
        /// <c>TogglePistons(false)</c>, which SetActive(false)s each named child.
        /// </summary>
        internal const string DefaultHingePistonTransforms = "Bar1,Bar2,TopPlateKnuckle,BasePlateKnuckle";

        private static System.Reflection.FieldInfo hingePistonTransformsField;
        private static bool hingePistonTransformsFieldResolved;

        /// <summary>
        /// The prefab hinge module's own <c>pistonTransforms</c> value (reflection, the field
        /// is private), or the stock default when it cannot be read.
        /// </summary>
        private static string ReadHingePistonTransformsRaw(Part prefab)
        {
            try
            {
                PartModule hinge = null;
                if (prefab != null && prefab.Modules != null)
                {
                    for (int i = 0; i < prefab.Modules.Count; i++)
                    {
                        PartModule module = prefab.Modules[i];
                        if (module != null && module.moduleName == "ModuleRoboticServoHinge")
                        {
                            hinge = module;
                            break;
                        }
                    }
                }
                if (hinge == null)
                    return DefaultHingePistonTransforms;
                if (!hingePistonTransformsFieldResolved)
                {
                    hingePistonTransformsField = hinge.GetType().GetField("pistonTransforms",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                        | System.Reflection.BindingFlags.Public);
                    hingePistonTransformsFieldResolved = true;
                }
                string raw = hingePistonTransformsField?.GetValue(hinge) as string;
                return string.IsNullOrEmpty(raw) ? DefaultHingePistonTransforms : raw;
            }
            catch (System.Exception ex)
            {
                ParsekLog.Warn("GhostVisual",
                    $"hinge pistonTransforms read failed ({ex.GetType().Name}); using stock default");
                return DefaultHingePistonTransforms;
            }
        }

        /// <summary>
        /// Splits a <c>pistonTransforms</c> value the way <c>TogglePistons</c> does (on ',',
        /// names used verbatim); empty entries are dropped.
        /// </summary>
        internal static HashSet<string> ParseHingePistonTransformNames(string raw)
        {
            var names = new HashSet<string>(System.StringComparer.Ordinal);
            if (string.IsNullOrEmpty(raw))
                return names;
            string[] parts = raw.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                if (!string.IsNullOrEmpty(parts[i]))
                    names.Add(parts[i]);
            }
            return names;
        }

        /// <summary>
        /// The FlagDecalBackground meshes stock hides in flight, transcribed from
        /// <c>FlagDecalBackground.OnLoad</c> / <c>EnableCurrentFlagMesh</c> (KSP 1.12.5,
        /// decompiled). OnLoad keeps a MESH node only when it has a name, displayName and
        /// meshName, and gives it the index of the first earlier MESH with the same
        /// <c>name</c>, else one past the highest index so far (so the index counts distinct
        /// names in order of first appearance); orientation defaults to LANDSCAPE. A mesh is
        /// shown only when its index equals the persisted <c>flagSize</c> (default 0), its
        /// comma-separated <c>variantNames</c> contain the selected variant, and its orientation
        /// is PORTRAIT when <c>displayingPortrait</c> (default true; false when the module has
        /// no PORTRAIT mesh) else LANDSCAPE; every other mesh is SetActive(false), in order, so
        /// a repeated meshName ends in its last state. A null <paramref name="selectedVariantName"/>
        /// leaves the variant test out (stock would hide every mesh; that shape does not occur
        /// on a flag part, all of which carry variants). Returns the meshNames left hidden.
        /// </summary>
        internal static HashSet<string> ResolveFlagDecalHiddenMeshNames(
            ConfigNode flagModuleConfig, ConfigNode snapshotFlagModule, string selectedVariantName)
        {
            var hidden = new HashSet<string>(System.StringComparer.Ordinal);
            if (flagModuleConfig == null)
                return hidden;
            ConfigNode[] meshNodes = flagModuleConfig.GetNodes("MESH");
            if (meshNodes == null || meshNodes.Length == 0)
                return hidden;

            var names = new List<string>();
            var meshNames = new List<string>();
            var indices = new List<int>();
            var portrait = new List<bool>();
            var variants = new List<string>();
            int portraitCount = 0;
            for (int i = 0; i < meshNodes.Length; i++)
            {
                ConfigNode mesh = meshNodes[i];
                if (mesh == null) continue;
                string name = mesh.GetValue("name");
                string displayName = mesh.GetValue("displayName");
                string meshName = mesh.GetValue("meshName");
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(displayName)
                    || string.IsNullOrEmpty(meshName))
                    continue;

                int index = -1;
                for (int j = 0; j < names.Count; j++)
                {
                    if (string.Equals(names[j], name))
                    {
                        index = indices[j];
                        break;
                    }
                }
                if (index == -1)
                {
                    for (int j = 0; j < indices.Count; j++)
                    {
                        if (indices[j] > index)
                            index = indices[j];
                    }
                    index++;
                }

                bool isPortrait = string.Equals(
                    (mesh.GetValue("orientation") ?? "").Trim(), "PORTRAIT",
                    System.StringComparison.OrdinalIgnoreCase);
                if (isPortrait)
                    portraitCount++;

                names.Add(name);
                meshNames.Add(meshName);
                indices.Add(index);
                portrait.Add(isPortrait);
                variants.Add(mesh.GetValue("variantNames") ?? "");
            }

            int flagSize = 0;
            string flagSizeRaw = snapshotFlagModule?.GetValue("flagSize");
            if (!string.IsNullOrEmpty(flagSizeRaw))
                int.TryParse(flagSizeRaw.Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out flagSize);
            bool displayingPortrait = ParseBoolOr(
                snapshotFlagModule?.GetValue("displayingPortrait"), portraitCount > 0);

            var finalState = new Dictionary<string, bool>(System.StringComparer.Ordinal);
            for (int i = 0; i < meshNames.Count; i++)
            {
                bool show = false;
                if (indices[i] == flagSize
                    && (selectedVariantName == null
                        || System.Array.IndexOf(variants[i].Split(','), selectedVariantName) > -1))
                {
                    show = displayingPortrait ? portrait[i] : !portrait[i];
                }
                finalState[meshNames[i]] = show;
            }

            foreach (var kv in finalState)
            {
                if (!kv.Value)
                    hidden.Add(kv.Key);
            }
            return hidden;
        }

        /// <summary>
        /// The three variant-resolution lines of one part: the selected variant and its
        /// GAMEOBJECT rule count, the include-everything fallback, and the base-implicit variant.
        /// </summary>
        internal static void LogPartVariantResolution(
            bool hasPartVariants, bool hasVariantGameObjectRules, string partName,
            string selectedVariantName, string variantResolutionPath,
            Dictionary<string, bool> selectedVariantGameObjects,
            bool filterInactiveVariantRenderers, int activeMR, int activeSMR)
        {
            if (hasPartVariants && hasVariantGameObjectRules)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"variant_sel_{partName}",
                    $"  Variant selection: '{selectedVariantName}' via {variantResolutionPath} with " +
                    $"{selectedVariantGameObjects.Count} GAMEOBJECT rules", 60.0);
            }
            if (hasPartVariants && !filterInactiveVariantRenderers && !hasVariantGameObjectRules)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"variant_fb_{partName}",
                    $"  Variant fallback: no active variant renderers and no GAMEOBJECT rules " +
                    $"— including all renderers (active MR={activeMR}, active SMR={activeSMR})", 60.0);
            }
            if (hasPartVariants && variantResolutionPath == "base-implicit")
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"variant_base_{partName}",
                    $"  Variant '{selectedVariantName}' not in VARIANT nodes " +
                    $"— using base variant (prefab default materials)", 60.0);
            }
        }

        /// <summary>
        /// The busted-wheel names whose renderers are stripped from the ghost: only when the part
        /// has busted names that cannot be swapped (a busted name on the model root or one of its
        /// ancestors). A swappable busted mesh is cloned and hidden instead, so this is null.
        /// </summary>
        internal static HashSet<string> ResolveDamagedRendererFilterNames(
            HashSet<string> damagedWheelNames, bool wheelDamageSwappable)
        {
            return damagedWheelNames.Count > 0 && !wheelDamageSwappable
                ? damagedWheelNames
                : null;
        }

        /// <summary>
        /// The depth-mask and busted-wheel transform names a part's config names, one line each
        /// when the set is non-empty.
        /// </summary>
        internal static void LogPartRendererExclusionNames(
            HashSet<string> depthMaskNames, string partName, uint persistentId,
            HashSet<string> damagedWheelNames)
        {
            if (depthMaskNames.Count > 0)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"depth_mask_{partName}",
                    $"  Part '{partName}' pid={persistentId}: found {depthMaskNames.Count} " +
                    $"depth-mask transform(s): [{string.Join(", ", depthMaskNames)}]; ghost skips them", 60.0);
            }
            if (damagedWheelNames.Count > 0)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"wheel_damage_{partName}",
                    $"  Part '{partName}' pid={persistentId}: found {damagedWheelNames.Count} " +
                    $"ModuleWheelDamage damagedTransformName(s): [{string.Join(", ", damagedWheelNames)}]", 60.0);
            }
        }

        /// <summary>
        /// The MeshRenderer skip counts of one part's clone pass, one line each when non-zero.
        /// </summary>
        internal static void LogVariantRendererSkips(
            int variantSkipped, string partName, int variantRuleSkipped)
        {
            if (variantSkipped > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", $"variant_skip_{partName}",
                    $"  Skipped {variantSkipped} MeshRenderers on inactive variant objects", 60.0);
            if (variantRuleSkipped > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", $"variant_ruleskip_{partName}",
                    $"  Skipped {variantRuleSkipped} MeshRenderers by selected variant GAMEOBJECT rules", 60.0);
        }

        /// <summary>
        /// The clone summary of one part: MeshRenderers cloned (every counted mesh that is not a
        /// skinned one), SkinnedMeshRenderers cloned, and the three skip counts.
        /// </summary>
        internal static void LogPartCloneSummary(
            int meshCount, int skinnedCloned, string partName, uint persistentId,
            int nullMeshSkipped, int damagedSkipped, int depthMaskSkipped)
        {
            // Summary log for renderer cloning results: helps diagnose missing ghost parts
            int meshCloned = meshCount - skinnedCloned;
            ParsekLog.VerboseRateLimited("GhostVisual", $"clone_summary_{partName}",
                $"  Part '{partName}' pid={persistentId}: cloned {meshCloned} MeshRenderers, " +
                $"{skinnedCloned} SkinnedMeshRenderers, skipped {nullMeshSkipped} null-mesh SMRs, " +
                $"skipped {damagedSkipped} damaged-wheel renderers, " +
                $"skipped {depthMaskSkipped} depth-mask renderers", 60.0);
        }

        /// <summary>
        /// A snapshot that already shows the shroud jettisoned hides the jettison transforms at
        /// build time (#290): continuation recordings carry no seed event to hide them later.
        /// </summary>
        internal static bool ShouldHideJettisonTransformsAtBuild(
            JettisonGhostInfo jettisonInfo, ConfigNode partNode)
        {
            return jettisonInfo != null && partNode != null
                && IsJettisonedInSnapshot(partNode);
        }

        /// <summary>
        /// Why one ModuleJettison's shroud starts hidden on the ghost, or None when it starts
        /// shown. Mirrors what stock shows once the part has started in flight.
        /// </summary>
        internal enum JettisonSpawnHideReason
        {
            None,
            BottomNodeEmpty,
            Jettisoned,
            HideOverride,
        }

        /// <summary>
        /// Pure transcription of stock ModuleJettison's flight start (KSP 1.12.5, decompiled
        /// OnStart + SetupJettisonState, run from the first LateUpdate): OnStart folds
        /// shroudHideOverride into isJettisoned, then with ignoreNodes off a bottom node with no
        /// attached part hides the jettison transform WITHOUT setting isJettisoned, and
        /// otherwise a jettisoned shroud is hidden and an intact one shown. Stock reads only the
        /// node's attachedPart, so a surface-attached child under the engine does not count.
        /// The snapshot stands in for the live part: the bottom node is empty when its
        /// "attN = node, index" row carries a negative index. No row (node absent, or a
        /// snapshot without attN rows) is no evidence and leaves the shroud shown, as does a
        /// missing MODULE node.
        /// </summary>
        internal static JettisonSpawnHideReason ResolveJettisonSpawnHideReason(
            bool ignoreNodes, string bottomNodeName, ConfigNode partNode, ConfigNode snapshotModule)
        {
            if (!ignoreNodes && IsAttachNodeEmptyInSnapshot(partNode, bottomNodeName))
                return JettisonSpawnHideReason.BottomNodeEmpty;
            if (ReadSnapshotBool(snapshotModule, "isJettisoned"))
                return JettisonSpawnHideReason.Jettisoned;
            if (ReadSnapshotBool(snapshotModule, "shroudHideOverride"))
                return JettisonSpawnHideReason.HideOverride;
            return JettisonSpawnHideReason.None;
        }

        /// <summary>
        /// Pure: true only when the snapshot has an "attN = nodeId, index" row for the node and
        /// its index is negative (stock writes -1 for an empty node).
        /// </summary>
        internal static bool IsAttachNodeEmptyInSnapshot(ConfigNode partNode, string nodeId)
        {
            int idx;
            return TryReadAttachNodeIndexInSnapshot(partNode, nodeId, out idx) && idx < 0;
        }

        /// <summary>
        /// Pure: the snapshot PART index on the "attN = nodeId, index" row (negative when the
        /// node is empty). False when the part has no such row or its index does not parse.
        /// </summary>
        internal static bool TryReadAttachNodeIndexInSnapshot(ConfigNode partNode, string nodeId, out int index)
        {
            index = -1;
            if (partNode == null || string.IsNullOrEmpty(nodeId)) return false;
            string[] rows = partNode.GetValues("attN");
            if (rows == null) return false;
            for (int i = 0; i < rows.Length; i++)
            {
                if (string.IsNullOrEmpty(rows[i])) continue;
                string[] fields = rows[i].Split(',');
                if (fields.Length < 2) continue;
                if (!string.Equals(fields[0].Trim(), nodeId, System.StringComparison.Ordinal)) continue;
                return int.TryParse(fields[1].Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out index);
            }
            return false;
        }

        /// <summary>
        /// Pure transcription of the carry branch of stock ModuleJettison.SetupJettisonState in
        /// flight (KSP 1.12.5, decompiled): when the shroud is not jettisoned, isFairing is set,
        /// the bottom node exists and holds a part, stock destroys the shroud's colliders and,
        /// with decoupleEnabled, re-parents the shroud transform under that part, so the shroud
        /// leaves with it on a decouple (Jettison() of an isFairing shroud only sets the flag).
        /// ignoreNodes is not read on this branch. Returns the snapshot PART index of the
        /// carrier, or -1 when stock keeps the shroud on its own part. A shroud the part starts
        /// with hidden (<paramref name="hideReason"/> not None) is never carried.
        /// </summary>
        internal static int ResolveStockShroudCarrierIndex(
            bool isFairing, bool decoupleEnabled, JettisonSpawnHideReason hideReason,
            string bottomNodeName, ConfigNode partNode)
        {
            if (!isFairing || !decoupleEnabled) return -1;
            if (hideReason != JettisonSpawnHideReason.None) return -1;
            int index;
            if (!TryReadAttachNodeIndexInSnapshot(partNode, bottomNodeName, out index)) return -1;
            return index >= 0 ? index : -1;
        }

        /// <summary>
        /// Pure: the persistentId of the snapshot PART at <paramref name="index"/>, or 0 when the
        /// index is out of range or the PART has no readable persistentId.
        /// </summary>
        internal static uint ResolveSnapshotPartPidAtIndex(ConfigNode[] partNodes, int index)
        {
            if (partNodes == null || index < 0 || index >= partNodes.Length || partNodes[index] == null)
                return 0;
            uint pid;
            string raw = partNodes[index].GetValue("persistentId");
            return raw != null && uint.TryParse(raw, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out pid) ? pid : 0;
        }

        /// <summary>
        /// Stamps <see cref="JettisonGhostInfo.carrierPartPersistentId"/> from the snapshot PART
        /// list once the whole list is known, and logs the inference. Pure apart from the log:
        /// a carrier index with no readable pid, or naming the part itself, drops the carry.
        /// </summary>
        internal static void ResolveJettisonCarrierPid(JettisonGhostInfo info, ConfigNode[] partNodes)
        {
            if (info == null || info.carrierAttachIndex < 0) return;
            uint carrierPid = ResolveSnapshotPartPidAtIndex(partNodes, info.carrierAttachIndex);
            if (carrierPid == 0 || carrierPid == info.partPersistentId)
            {
                ParsekLog.Verbose("GhostVisual",
                    $"    Part '{info.partName}' pid={info.partPersistentId}: shroud '{info.carriedShroudNames}' " +
                    $"bottom-node index {info.carrierAttachIndex} names no other snapshot part " +
                    $"(carrierPid={carrierPid}); no carry-off");
                info.carrierAttachIndex = -1;
                info.carrierPartPersistentId = 0;
                info.carriedTransforms = null;
                info.carriedShroudNames = null;
                return;
            }
            info.carrierPartPersistentId = carrierPid;
            ParsekLog.Verbose("GhostVisual",
                $"    Part '{info.partName}' pid={info.partPersistentId}: shroud '{info.carriedShroudNames}' " +
                $"rides bottom-node part pid={carrierPid} (index {info.carrierAttachIndex}); hidden when " +
                "that part leaves the ghost (stock re-parents an isFairing + decoupleEnabled shroud)");
        }

        private static bool ReadSnapshotBool(ConfigNode module, string key)
        {
            if (module == null) return false;
            string val = module.GetValue(key);
            return val != null && val.Trim().Equals("True", System.StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Whether any of the three heat-driven animation modules (ModuleAnimateHeat,
        /// FXModuleAnimateThrottle, FXModuleAnimateRCS) was found.
        /// </summary>
        internal static bool HasAnyHeatAnimation(
            bool hasAnimateHeat, bool hasAnimateThrottle, bool hasAnimateRcs)
        {
            return hasAnimateHeat || hasAnimateThrottle || hasAnimateRcs;
        }

        /// <summary>
        /// The heat animation the ghost drives: ModuleAnimateHeat first, then
        /// FXModuleAnimateThrottle, then FXModuleAnimateRCS.
        /// </summary>
        internal static string SelectHeatAnimationName(
            bool hasAnimateHeat, string animateHeatAnimName,
            bool hasAnimateThrottle, string animateThrottleAnimName,
            string animateRcsAnimName)
        {
            return hasAnimateHeat ? animateHeatAnimName
                : hasAnimateThrottle ? animateThrottleAnimName
                : animateRcsAnimName;
        }

        /// <summary>
        /// The module name the heat info is built from, in the same precedence as
        /// <see cref="SelectHeatAnimationName"/>.
        /// </summary>
        internal static string SelectHeatAnimationSourceModule(
            bool hasAnimateHeat, bool hasAnimateThrottle)
        {
            return hasAnimateHeat ? HeatSourceAnimateHeat
                : hasAnimateThrottle ? "FXModuleAnimateThrottle"
                : "FXModuleAnimateRCS";
        }

        /// <summary>
        /// Whether one of the animation-driven modules found on the part (ladder, animation
        /// group, standalone ModuleAnimateGeneric, heat animation, aero / control surface,
        /// robot arm scanner, robotics) needs the full model hierarchy mirrored into the ghost.
        /// The three module-presence checks AddPartVisuals makes first (ModuleDeployablePart,
        /// ModuleWheelDeployment, ModuleCargoBay) stay there: they read the live prefab.
        /// </summary>
        internal static bool AnimatedModulesNeedFullModelHierarchy(
            bool hasRetractableLadder,
            bool hasAnimationGroupDeploy,
            bool hasStandaloneAnimateGenericDeploy,
            bool hasAnyHeatAnim,
            bool hasAeroSurfaceDeploy,
            bool hasControlSurfaceDeploy,
            bool hasRobotArmScannerDeploy,
            bool hasRoboticModules)
        {
            return hasRetractableLadder ||
                hasAnimationGroupDeploy ||
                hasStandaloneAnimateGenericDeploy ||
                hasAnyHeatAnim ||
                hasAeroSurfaceDeploy ||
                hasControlSurfaceDeploy ||
                hasRobotArmScannerDeploy ||
                hasRoboticModules;
        }

        /// <summary>
        /// A part whose config names a busted or an intact wheel transform gets the wheel damage
        /// swap resolved (which may still decide not to build one).
        /// </summary>
        internal static bool ShouldResolveWheelDamageInfo(
            HashSet<string> damagedWheelNames, HashSet<string> undamagedWheelNames)
        {
            return damagedWheelNames.Count > 0 || undamagedWheelNames.Count > 0;
        }
    }
}
