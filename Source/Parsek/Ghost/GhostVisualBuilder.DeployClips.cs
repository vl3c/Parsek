using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>One recorded deploy module of a part prefab and the clip it plays.</summary>
    internal struct DeployClipModule
    {
        public int moduleIndex;
        public string animationName;
        public int layer;
        /// <summary>The clip the part's cargo bay names, which the bay's own events move.</summary>
        public bool cargoBay;
        /// <summary>The module's table row; null for a standalone ModuleAnimateGeneric.</summary>
        public ModPartModuleRow row;
        /// <summary>Plays once and never deploys (<see cref="ModPartModuleRow.oneWayField"/>): no
        /// deploy pose, and its events move no sibling.</summary>
        public bool oneWay;
        /// <summary>A control surface or airbrake, which plays no clip but turns its transform.</summary>
        public GhostVisualBuilder.SurfaceDeployConfig? surface;
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// The part's deploy modules when the recorder writes events for two or more of them, in
        /// module order; null otherwise. The same choice the recorder makes: none on a part a
        /// dedicated handler poses, the bay's animation and the others on one whose only handler is
        /// a bay, the mod table's modules where it has one, and every ModuleAnimateGeneric
        /// (subclasses included) that names a clip none of those plays. Beside one of these a control
        /// surface or airbrake counts too: its events are its own (a folding wing's elevon).
        /// </summary>
        internal static List<DeployClipModule> CollectSeveralDeployModules(Part prefab)
        {
            if (prefab == null || prefab.Modules == null || prefab.Modules.Count < 2) return null;
            bool noGenerics = FlightRecorder.SkipsStandaloneAnimateGeneric(prefab, out int bayModuleIndex);
            List<DeployClipModule> result = null;
            DeployClipModule first = default;
            bool any = false;
            List<string> names = HasModPartVisualModule(prefab) ? ModPartModulePoll.ModuleNames(prefab) : null;
            bool fromTable = names != null && bayModuleIndex < 0
                && ModPartModulePoll.OwnsFamily(prefab, ModPartStateFamily.Deploy)
                && !FlightRecorder.StockPosesDeploy(prefab);
            if (noGenerics && !fromTable) return null;
            List<string> deployClips = fromTable ? ModPartModulePoll.DeployClips(prefab, names) : null;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                DeployClipModule module;
                if (fromTable && ModPartModuleTable.TryGetOwningRow(
                        names, m, ModPartStateFamily.Deploy, false, out ModPartModuleRow row, deployClips))
                {
                    module = new DeployClipModule
                    {
                        moduleIndex = m, row = row, oneWay = ModPartModulePoll.IsOneWay(row, prefab.Modules[m]),
                        animationName = deployClips[m],
                        layer = ResolveModPartClipLayer(row, prefab.Modules[m]),
                    };
                }
                else
                {
                    var animate = prefab.Modules[m] as ModuleAnimateGeneric;
                    if (noGenerics || animate == null || string.IsNullOrEmpty(animate.animationName)
                        || (fromTable && ModPartModulePoll.OwnsClip(prefab, animate.animationName))) continue;
                    module = new DeployClipModule
                    {
                        moduleIndex = m, animationName = animate.animationName, layer = animate.layer,
                        cargoBay = m == bayModuleIndex,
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
            return any ? AddSurfaceModules(first, result, prefab) : null;
        }

        private static List<DeployClipModule> AddSurfaceModules(
            DeployClipModule first, List<DeployClipModule> modules, Part prefab)
        {
            List<KeyValuePair<int, SurfaceDeployConfig>> surfaces = CollectSurfaceModules(
                ModPartModulePoll.ModuleNames(prefab), prefab.partInfo?.partConfig);
            if (surfaces.Count == 0) return modules;
            if (modules == null) modules = new List<DeployClipModule> { first };
            for (int i = 0; i < surfaces.Count; i++)
                modules.Add(new DeployClipModule { moduleIndex = surfaces[i].Key, surface = surfaces[i].Value });
            modules.Sort((a, b) => a.moduleIndex.CompareTo(b.moduleIndex));
            return modules;
        }

        /// <summary>Pure: whether a clip leaves this object at one pose from end to end.</summary>
        internal static bool OnlyHolds(DeployableTransformState state)
        {
            return state.stowedPos == state.deployedPos && state.stowedRot == state.deployedRot
                && state.stowedScale == state.deployedScale
                && (state.curvePos == null || System.Array.TrueForAll(state.curvePos, p => p == state.stowedPos))
                && (state.curveRot == null || System.Array.TrueForAll(state.curveRot, q => q == state.stowedRot))
                && (state.curveScale == null || System.Array.TrueForAll(state.curveScale, s => s == state.stowedScale));
        }

        /// <summary>
        /// Adds the second clip a module's deploy plays (<see cref="ModPartModuleRow.secondClipField"/>,
        /// a bay door) to the first one's info: one event moves both, each over its own part of the
        /// motion. A model without the clip keeps the first alone.
        /// </summary>
        private static DeployableGhostInfo AddSecondDeployClip(
            DeployableGhostInfo info, Part prefab, PartModule module, ModPartModuleRow row, string firstClip,
            Transform modelNode, uint persistentId, string partName)
        {
            string secondClip = ModPartModulePoll.ResolveSecondClip(row, module);
            if (secondClip == null) return info;
            string partKey = ProceduralPartCopy.CacheName(prefab);
            // The part's own length key holds whichever clip was sampled last.
            float firstSeconds = ResolveDeployableClipSeconds(ClipLengthKey(partKey, firstClip));
            DeployableGhostInfo second = ResolveSampledStatesToDeployableInfo(
                prefab, SampleModPartClipStates(prefab, secondClip, row.StowedTime, row.deployedTime),
                modelNode, persistentId, partName, row.moduleName, logUnresolved: true);
            float secondSeconds = ResolveDeployableClipSeconds(ClipLengthKey(partKey, secondClip));
            if (second == null)
            {
                LogModPartMiss(partName, persistentId, row.moduleName, $"second clip '{secondClip}' moves nothing");
                if (info != null) info.clipLengthSeconds = firstSeconds;
                return info;
            }
            if (info == null)
            {
                second.clipLengthSeconds = secondSeconds;
                return second;
            }
            info.clipLengthSeconds = GhostPlaybackLogic.SpanTwoClips(
                firstSeconds, secondSeconds, out DeployClipSpan firstSpan, out DeployClipSpan secondSpan);
            int own = info.transforms.Count;
            for (int i = 0; i < own; i++)
            {
                DeployableTransformState state = info.transforms[i];
                state.span = firstSpan;
                info.transforms[i] = state;
            }
            int shared = 0;
            for (int i = 0; i < second.transforms.Count; i++)
            {
                DeployableTransformState state = second.transforms[i];
                state.span = secondSpan;
                int first = info.transforms.FindIndex(0, own, o => o.t == state.t);
                if (first >= 0)
                {
                    // An object the first clip only holds in place belongs to the clip that moves it.
                    if (OnlyHolds(info.transforms[first]) && !OnlyHolds(state)) info.transforms[first] = state;
                    else shared++;
                    continue;
                }
                info.transforms.Add(state);
            }
            info.firstClipSpan = firstSpan;
            info.secondClipSpan = secondSpan;
            info.secondClip = secondClip;
            ParsekLog.VerboseRateLimited("GhostVisual", $"deploy-second-clip-{partName}",
                string.Format(CultureInfo.InvariantCulture,
                    "    Two-clip deploy '{0}' pid={1}: module={2} '{3}' {4:F2}s transforms={5}, '{6}' {7:F2}s " +
                    "transforms={8} (kept the first clip's on {9})",
                    partName, persistentId, row.moduleName, firstClip, firstSeconds, own, secondClip, secondSeconds,
                    info.transforms.Count - own, shared), 60.0);
            return info;
        }

        /// <summary>
        /// One info per module, joined by <see cref="DeployableGhostInfo.clips"/>; returns the first. A
        /// module whose clip moves no transform keeps an empty info, so its events do not move a
        /// sibling and a colour clip can join it later. Null when no clip moves anything.
        /// A bay's clip is <paramref name="bayClip"/>, sampled and stamped by the bay's own rules.
        /// </summary>
        private static DeployableGhostInfo BuildDeployClips(
            Part prefab, ConfigNode partNode, List<DeployClipModule> modules, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName, DeployableGhostInfo bayClip = null)
        {
            var clips = new List<DeployableGhostInfo>();
            int built = 0;
            for (int i = 0; i < modules.Count; i++)
            {
                DeployClipModule module = modules[i];
                if (module.surface.HasValue)
                {
                    if (AddSurfaceClip(clips, module.moduleIndex, module.surface.Value,
                            modelRoot, modelNode, cloneMap, persistentId, partName)) built++;
                    continue;
                }
                string label = module.row != null ? module.row.moduleName : "AnimateGeneric";
                float share = module.row == null ? 1f
                    : DeployLimitShare(partNode, prefab, prefab.Modules[module.moduleIndex], module.row);
                float? stop = module.row != null || module.cargoBay
                    ? null : AnimateGenericStop(prefab, partNode, module.animationName);
                DeployableGhostInfo clip = module.cargoBay ? bayClip : module.oneWay ? null : ResolveSampledStatesToDeployableInfo(
                    prefab, module.row != null
                        ? SampleDeployRowStates(prefab, partNode, module.row, module.animationName, module.row.deployedTime * share)
                        : SampleStandaloneAnimateGenericStates(prefab, module.animationName, stop),
                    modelNode, persistentId, partName, label, logUnresolved: true);
                bool moves = clip != null;
                if (clip == null)
                    clip = new DeployableGhostInfo
                    {
                        partPersistentId = persistentId,
                        transforms = new List<DeployableTransformState>(),
                    };
                JoinDeployClip(clips, clip, prefab, module);
                if (module.row != null && module.row.startMarked)
                    StampStartMarkedDeploy(clip, module.row, prefab.Modules[module.moduleIndex], share);
                if (!moves) continue;
                built++;
                if (module.row == null && !module.cargoBay)
                {
                    CaptureStoppedStartPose(clip, prefab, module.animationName, partName, persistentId);
                    clip.poseClip = module.animationName;
                    clip.poseClipStop = stop;
                    StampAnimateGenericLimit(clip, prefab, module.animationName, stop, modelNode, persistentId, partName);
                }
                if (!clip.startSeedSnaps && !module.cargoBay)
                    StampEndMarkedDeployMotion(clip, partName, persistentId, label, 1f, 1f, stop ?? 1f);
            }
            if (built == 0) return null;
            GhostPlaybackLogic.BindSharedDeployTransforms(clips);
            ParsekLog.VerboseRateLimited("GhostVisual", $"deploy-clips-{partName}",
                $"    Deploy clips '{partName}' pid={persistentId}: modules={modules.Count} moving={built} " +
                $"sharedTransforms={clips[0].sharedPoses?.Count ?? 0} [{DescribeDeployClips(clips, modules)}]", 60.0);
            return clips[0];
        }

        /// <summary>One module start of a part that touches an Animation: a ModuleAnimateGeneric that
        /// sets its clip, a folded ModuleDeployablePart that sets its own and stops it, or a ModuleLight
        /// that stops every clip of its Animation.</summary>
        internal struct ClipStart
        {
            /// <summary>The Animation it touches; -1 when the model has none for it.</summary>
            public int animation;
            public string clip;
            public bool stopsAll;
            public bool stopsItself;
        }

        /// <summary>
        /// Pure: whether stock stops a clip before it is drawn once (decompiled KSP 1.12.5). Modules
        /// start in order: a <c>ModuleAnimateGeneric</c>'s <c>OnStart</c> enables the clip at
        /// <c>animTime</c>, and the <c>OnStart</c> of a later <c>ModuleLight</c> whose own clip is on the
        /// same Animation ends with <c>anim.Stop()</c>, which stops every clip there. A
        /// <c>ModuleDeployablePart</c> saved RETRACTED stops its own: <c>startFSM</c> enables the clip at 0
        /// and calls <c>anim.Stop(animationName)</c> in the same step. The part then stands in its model's
        /// own pose until the player plays the clip: the doors of Ven's shielded docking ports, and the
        /// Reflectron GX-128 dish of RemoteTech Redev Antennas, stand open after every load.
        /// </summary>
        internal static bool IsClipStoppedAtStart(IList<ClipStart> starts, string clip)
        {
            bool stopped = false;
            int animation = -1;
            for (int i = 0; starts != null && i < starts.Count; i++)
            {
                if (starts[i].animation < 0) continue;
                if (!starts[i].stopsAll && string.Equals(starts[i].clip, clip, StringComparison.Ordinal))
                {
                    animation = starts[i].animation;
                    stopped = starts[i].stopsItself;
                }
                else if (starts[i].stopsAll && starts[i].animation == animation)
                {
                    stopped = true;
                }
            }
            return stopped;
        }

        private static List<ClipStart> CollectClipStarts(Part prefab)
        {
            var starts = new List<ClipStart>();
            Animation[] animations = null;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                var light = prefab.Modules[m] as ModuleLight;
                var deployable = prefab.Modules[m] as ModuleDeployablePart;
                string clip = light != null ? light.animationName
                    : deployable != null ? deployable.animationName
                    : (prefab.Modules[m] as ModuleAnimateGeneric)?.animationName;
                if (string.IsNullOrEmpty(clip)) continue;
                if (animations == null) animations = FindModelRoot(prefab).GetComponentsInChildren<Animation>(true);
                // All three modules take the first Animation that holds their clip.
                int found = Array.FindIndex(animations, a => a[clip] != null);
                starts.Add(new ClipStart
                {
                    animation = found,
                    clip = clip,
                    stopsAll = light != null,
                    // An Animation that plays by itself may be drawn before the module starts and stops it.
                    stopsItself = deployable != null && found >= 0 && !animations[found].playAutomatically,
                });
            }
            return starts;
        }

        /// <summary>
        /// Keeps the model's own pose of a clip stock stops at start, for
        /// <see cref="GhostPlaybackLogic.ShowDeployStartPoses"/>. Runs before anything poses the ghost,
        /// whose objects still stand where the model has them. With <paramref name="onlyWhenOff"/> a clip
        /// whose folded end is the model's own pose, as on nearly every panel and antenna, keeps none.
        /// </summary>
        private static void CaptureStoppedStartPose(
            DeployableGhostInfo info, Part prefab, string animationName, string partName, uint persistentId,
            bool onlyWhenOff = false)
        {
            if (!IsClipStoppedAtStart(CollectClipStarts(prefab), animationName)) return;
            info.startPoses = new DeployStartPose[info.transforms.Count];
            int offStowed = 0;
            for (int i = 0; i < info.startPoses.Length; i++)
            {
                DeployableTransformState state = info.transforms[i];
                info.startPoses[i] = new DeployStartPose
                {
                    pos = state.t.localPosition, rot = state.t.localRotation, scale = state.t.localScale,
                };
                if (state.t.localPosition != state.stowedPos || state.t.localRotation != state.stowedRot
                    || state.t.localScale != state.stowedScale) offStowed++;
            }
            if (onlyWhenOff && offStowed == 0)
            {
                info.startPoses = null;
                return;
            }
            ParsekLog.VerboseRateLimited("GhostVisual", $"deploy-start-pose-{partName}-{animationName}",
                $"    Deploy clip '{animationName}' of '{partName}' pid={persistentId}: stopped at start by stock, " +
                $"stands in the model's own pose (transforms={info.startPoses.Length} offStowed={offStowed})", 60.0);
        }

        /// <summary>
        /// Joins the clips of a part's further deployables
        /// (<see cref="PartStateSeeder.IsFurtherDeployable"/>, the recorder's choice) to the first
        /// one's info, which keeps module 0, the index its events carry. Returns
        /// <paramref name="info"/> as it is on a part without any.
        /// </summary>
        private static DeployableGhostInfo AddFurtherDeployables(
            Part prefab, ModuleDeployablePart first, DeployableGhostInfo info,
            Transform modelNode, uint persistentId, string partName)
        {
            List<DeployClipModule> further = null;
            for (int m = 1; m < prefab.Modules.Count; m++)
            {
                if (!PartStateSeeder.IsFurtherDeployable(prefab.Modules, m) || ModPartModulePoll.OwnsDeploy(prefab)) continue;
                if (further == null) further = new List<DeployClipModule>();
                further.Add(new DeployClipModule
                {
                    moduleIndex = m, animationName = ((ModuleDeployablePart)prefab.Modules[m]).animationName,
                });
            }
            if (further == null) return info;

            string partKey = ProceduralPartCopy.CacheName(prefab);
            var clips = new List<DeployableGhostInfo>();
            if (info == null)
                info = new DeployableGhostInfo
                {
                    partPersistentId = persistentId, transforms = new List<DeployableTransformState>(),
                };
            bool firstPosed = info.transforms.Count > 0;
            further.Insert(0, new DeployClipModule { moduleIndex = 0, animationName = first.animationName });
            // The part's own length key holds whichever clip was sampled last, so each is stamped by its own.
            JoinDeployClip(clips, info, prefab, further[0]);
            if (firstPosed) StampEndMarkedDeployMotion(info, partName, persistentId, "Deployable", 1f, 1f, 1f);
            for (int i = 1; i < further.Count; i++)
            {
                string cacheKey = ClipLengthKey(partKey, further[i].animationName) + "|deployable";
                if (!animationSampleCache.TryGetValue(cacheKey, out var sampled))
                    animationSampleCache[cacheKey] = sampled = SampleAnimationStates(
                        prefab, further[i].animationName, "Deployable", AnimLookup.ByClipSearch, null, 0f, 1f, false);
                DeployableGhostInfo clip = ResolveSampledStatesToDeployableInfo(
                    prefab, sampled, modelNode, persistentId, partName, "Deployable", logUnresolved: true)
                    ?? new DeployableGhostInfo
                    {
                        partPersistentId = persistentId, transforms = new List<DeployableTransformState>(),
                    };
                JoinDeployClip(clips, clip, prefab, further[i]);
                // Also with nothing to pose: its tracker starts by the end of the motion.
                StampEndMarkedDeployMotion(clip, partName, persistentId, "Deployable", 1f, 1f, 1f);
                CaptureStoppedStartPose(
                    clip, prefab, further[i].animationName, partName, persistentId, onlyWhenOff: true);
            }
            GhostPlaybackLogic.BindSharedDeployTransforms(clips);
            ParsekLog.VerboseRateLimited("GhostVisual", $"deployables-several-{partName}",
                $"    Deployables '{partName}' pid={persistentId}: modules={clips.Count} " +
                $"[{DescribeDeployClips(clips, further)}]", 60.0);
            return info;
        }

        /// <summary>
        /// One info per control surface / airbrake module of a part with two or more, joined by
        /// <see cref="DeployableGhostInfo.clips"/> (a flap and its slat, a pair of brake plates);
        /// returns the first. Null on a part with one, or when none finds its transform.
        /// </summary>
        private static DeployableGhostInfo BuildSeveralSurfaceDeployables(
            Part prefab, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            uint persistentId, string partName)
        {
            List<KeyValuePair<int, SurfaceDeployConfig>> surfaces = CollectSurfaceModules(
                ModPartModulePoll.ModuleNames(prefab), prefab.partInfo?.partConfig);
            if (surfaces.Count < 2) return null;
            var clips = new List<DeployableGhostInfo>();
            int built = 0;
            for (int i = 0; i < surfaces.Count; i++)
            {
                if (AddSurfaceClip(clips, surfaces[i].Key, surfaces[i].Value,
                        modelRoot, modelNode, cloneMap, persistentId, partName)) built++;
            }
            if (built == 0) return null;
            GhostPlaybackLogic.BindSharedDeployTransforms(clips);
            ParsekLog.VerboseRateLimited("GhostVisual", $"surface-deploy-several-{partName}",
                $"    Surfaces '{partName}' pid={persistentId}: modules={surfaces.Count} moving={built}", 60.0);
            return clips[0];
        }

        /// <summary>Adds one surface module's info to the part's clips, an empty one when its transform is
        /// missing (then false). It keeps the length of its own turn, which is no clip's.</summary>
        private static bool AddSurfaceClip(
            List<DeployableGhostInfo> clips, int moduleIndex, SurfaceDeployConfig config, Transform modelRoot,
            Transform modelNode, Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName)
        {
            DeployableGhostInfo clip = BuildSurfaceDeployableInfo(modelRoot, modelNode, cloneMap,
                config, persistentId, partName, config.airbrake ? "AeroSurface" : "ControlSurface");
            bool moves = clip != null;
            if (!moves)
                clip = new DeployableGhostInfo
                {
                    partPersistentId = persistentId,
                    transforms = new List<DeployableTransformState>(),
                };
            clip.clips = clips;
            clip.moduleIndex = moduleIndex;
            clips.Add(clip);
            return moves;
        }

        /// <summary>Pure: a part's control surface and airbrake modules by module index, each with
        /// the config node of the same module (the n-th of its name).</summary>
        internal static List<KeyValuePair<int, SurfaceDeployConfig>> CollectSurfaceModules(
            IList<string> moduleNames, ConfigNode partConfig)
        {
            var surfaces = new List<KeyValuePair<int, SurfaceDeployConfig>>();
            int airbrakes = 0, controls = 0;
            for (int m = 0; moduleNames != null && m < moduleNames.Count; m++)
            {
                bool airbrake = moduleNames[m] == "ModuleAeroSurface";
                if (!airbrake && moduleNames[m] != "ModuleControlSurface") continue;
                ConfigNode module = FindModuleNode(partConfig, moduleNames[m], airbrake ? airbrakes++ : controls++);
                if (module != null)
                    surfaces.Add(new KeyValuePair<int, SurfaceDeployConfig>(m, ReadSurfaceDeployConfig(module)));
            }
            return surfaces;
        }

        /// <summary>A start-marked row's event starts its clip, at the module's own speed, over the
        /// share of it the part opens to.</summary>
        private static void StampStartMarkedDeploy(
            DeployableGhostInfo info, ModPartModuleRow row, PartModule module, float share)
        {
            info.clipLengthSeconds = share * ResolveModPartClipSeconds(
                info.clipLengthSeconds, row.speedField, 1f, module);
            if (row.retractSpeed != 1f) info.retractClipSeconds = info.clipLengthSeconds / row.retractSpeed;
            info.startSeedSnaps = true;
        }

        /// <summary>The animation layer a deploy row's module puts its clip on; 0 when it names none.</summary>
        internal static int ResolveModPartClipLayer(ModPartModuleRow row, object module)
            => row.layerField != null && ModPartMember.TryReadFloat(module, row.layerField, out float layer)
                ? (int)layer : 0;

        private static void JoinDeployClip(
            List<DeployableGhostInfo> clips, DeployableGhostInfo clip, Part prefab, DeployClipModule module)
        {
            clip.clips = clips;
            clip.moduleIndex = module.moduleIndex;
            clip.cargoBay = module.cargoBay;
            clip.clipLayer = module.layer;
            clip.notHeldOnLoad = module.row != null && module.row.clipStartsState;
            // The part's own key holds the length of whichever clip was sampled last.
            clip.clipLengthSeconds = ResolveDeployableClipSeconds(
                ClipLengthKey(ProceduralPartCopy.CacheName(prefab), module.animationName));
            clips.Add(clip);
        }

        private static string DescribeDeployClips(List<DeployableGhostInfo> clips, List<DeployClipModule> modules)
        {
            var parts = new string[modules.Count];
            for (int i = 0; i < parts.Length; i++)
                parts[i] = $"midx={modules[i].moduleIndex} '{modules[i].animationName ?? "<surface>"}' layer={modules[i].layer} " +
                    $"transforms={clips[i].transforms.Count}";
            return string.Join("; ", parts);
        }

        /// <summary>The clip-length cache key of one clip of a part.</summary>
        internal static string ClipLengthKey(string partKey, string animationName) => partKey + "|" + animationName;

        /// <summary>
        /// The info a colour-only ModuleAnimateGeneric clip of a part with several deploy modules
        /// joins: the one of the module that plays it, stamped as the pose families are. Creates
        /// the clips when no clip of the part moves a transform; null when no module plays it.
        /// <paramref name="orBay"/>: also the clip a cargo bay names, when it moves nothing.
        /// </summary>
        private static DeployableGhostInfo ResolveColorClipInfo(
            Part prefab, List<DeployClipModule> modules, string animationName,
            uint persistentId, string partName, ref DeployableGhostInfo deployableInfo, bool orBay = false)
        {
            int index = modules.FindIndex(m => (orBay || !m.cargoBay) && string.Equals(m.animationName, animationName, StringComparison.Ordinal));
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
