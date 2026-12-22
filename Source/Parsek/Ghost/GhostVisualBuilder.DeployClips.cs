using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>One recorded deploy module of a part prefab and the clip it plays.</summary>
    internal struct DeployClipModule
    {
        public int moduleIndex;
        public string animationName;
        public int layer;
        /// <summary>The module's table row; null for a standalone ModuleAnimateGeneric.</summary>
        public ModPartModuleRow row;
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// The part's deploy modules when the recorder writes events for two or more of them, in
        /// module order; null otherwise. The same choice the recorder makes: none on a part with a
        /// dedicated handler, the mod table's modules where it has one, else every
        /// ModuleAnimateGeneric (subclasses included) that names a clip.
        /// </summary>
        internal static List<DeployClipModule> CollectSeveralDeployModules(Part prefab)
        {
            if (prefab == null || prefab.Modules == null || prefab.Modules.Count < 2) return null;
            List<DeployClipModule> result = null;
            DeployClipModule first = default;
            bool any = false;
            List<string> names = HasModPartVisualModule(prefab) ? ModPartModulePoll.ModuleNames(prefab) : null;
            bool fromTable = names != null && ModPartModulePoll.OwnsFamily(prefab, ModPartStateFamily.Deploy);
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                DeployClipModule module;
                if (fromTable)
                {
                    if (!ModPartModuleTable.TryGetOwningRow(
                            names, m, ModPartStateFamily.Deploy, false, out ModPartModuleRow row)
                        || ModPartModulePoll.WaitsForSecondClip(row, prefab.Modules[m])) continue;
                    module = new DeployClipModule
                    {
                        moduleIndex = m, row = row,
                        animationName = ResolveModPartClipName(row, prefab.Modules[m]),
                    };
                }
                else
                {
                    var animate = prefab.Modules[m] as ModuleAnimateGeneric;
                    if (animate == null || string.IsNullOrEmpty(animate.animationName)) continue;
                    module = new DeployClipModule
                    {
                        moduleIndex = m, animationName = animate.animationName, layer = animate.layer,
                    };
                }
                if (!any)
                {
                    first = module;
                    any = true;
                    continue;
                }
                if (result == null) result = new List<DeployClipModule> { first };
                result.Add(module);
            }
            return result != null && !FlightRecorder.HasDedicatedAnimateHandler(prefab) ? result : null;
        }

        /// <summary>
        /// One info per module, joined by <see cref="DeployableGhostInfo.clips"/>; returns the first. A
        /// module whose clip moves no transform keeps an empty info, so its events do not move a
        /// sibling and a colour clip can join it later. Null when no clip moves anything.
        /// </summary>
        private static DeployableGhostInfo BuildDeployClips(
            Part prefab, List<DeployClipModule> modules, Transform modelNode, uint persistentId, string partName)
        {
            var clips = new List<DeployableGhostInfo>();
            int built = 0;
            for (int i = 0; i < modules.Count; i++)
            {
                DeployClipModule module = modules[i];
                string label = module.row != null ? module.row.moduleName : "AnimateGeneric";
                DeployableGhostInfo clip = ResolveSampledStatesToDeployableInfo(
                    module.row != null
                        ? SampleModPartClipStates(prefab, module.animationName, module.row.StowedTime, module.row.deployedTime)
                        : SampleStandaloneAnimateGenericStates(prefab, module.animationName),
                    modelNode, persistentId, partName, label, logUnresolved: true);
                bool moves = clip != null;
                if (clip == null)
                    clip = new DeployableGhostInfo
                    {
                        partPersistentId = persistentId,
                        transforms = new List<DeployableTransformState>(),
                    };
                JoinDeployClip(clips, clip, prefab, module);
                if (!moves) continue;
                built++;
                StampEndMarkedDeployMotion(clip, partName, persistentId, label, 1f, 1f, 1f);
            }
            if (built == 0) return null;
            GhostPlaybackLogic.BindSharedDeployTransforms(clips);
            ParsekLog.VerboseRateLimited("GhostVisual", $"deploy-clips-{partName}",
                $"    Deploy clips '{partName}' pid={persistentId}: modules={modules.Count} moving={built} " +
                $"sharedTransforms={clips[0].sharedPoses?.Count ?? 0} [{DescribeDeployClips(clips, modules)}]", 60.0);
            return clips[0];
        }

        private static void JoinDeployClip(
            List<DeployableGhostInfo> clips, DeployableGhostInfo clip, Part prefab, DeployClipModule module)
        {
            clip.clips = clips;
            clip.moduleIndex = module.moduleIndex;
            clip.clipLayer = module.layer;
            // The part's own key holds the length of whichever clip was sampled last.
            clip.clipLengthSeconds = ResolveDeployableClipSeconds(
                ClipLengthKey(prefab.partInfo?.name ?? prefab.name, module.animationName));
            clips.Add(clip);
        }

        private static string DescribeDeployClips(List<DeployableGhostInfo> clips, List<DeployClipModule> modules)
        {
            var parts = new string[modules.Count];
            for (int i = 0; i < parts.Length; i++)
                parts[i] = $"midx={modules[i].moduleIndex} '{modules[i].animationName}' layer={modules[i].layer} " +
                    $"transforms={clips[i].transforms.Count}";
            return string.Join("; ", parts);
        }

        /// <summary>The clip-length cache key of one clip of a part.</summary>
        internal static string ClipLengthKey(string partKey, string animationName) => partKey + "|" + animationName;

        /// <summary>
        /// The info a colour-only ModuleAnimateGeneric clip of a part with several deploy modules
        /// joins: the one of the module that plays it, stamped as the pose families are. Creates
        /// the clips when no clip of the part moves a transform; null when no module plays it.
        /// </summary>
        private static DeployableGhostInfo ResolveColorClipInfo(
            Part prefab, List<DeployClipModule> modules, string animationName,
            uint persistentId, string partName, ref DeployableGhostInfo deployableInfo)
        {
            int index = modules.FindIndex(m => string.Equals(m.animationName, animationName, StringComparison.Ordinal));
            if (index < 0) return null;
            if (deployableInfo == null)
            {
                var clips = new List<DeployableGhostInfo>();
                for (int i = 0; i < modules.Count; i++)
                    JoinDeployClip(clips, new DeployableGhostInfo
                    {
                        partPersistentId = persistentId,
                        transforms = new List<DeployableTransformState>(),
                    }, prefab, modules[i]);
                deployableInfo = clips[0];
            }
            DeployableGhostInfo clip = GhostPlaybackLogic.SelectDeployableClip(
                deployableInfo, modules[index].moduleIndex);
            if (clip != null && !GhostPlaybackLogic.IsEndMarkedDeployable(clip))
                StampEndMarkedDeployMotion(clip, partName, persistentId, "AnimateGenericColor", 1f, 1f, 1f);
            return clip;
        }
    }
}
