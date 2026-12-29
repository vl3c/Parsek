using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>Which clip of a ReStock converter is drawn.</summary>
    internal enum ConverterClipStage
    {
        Unfold,
        Run,
        Fold,
    }

    /// <summary>
    /// A ReStock converter (<c>ModuleRestockISRUAnimation</c>) on a ghost: it unfolds when a
    /// converter of the part starts, runs a loop, and folds when the last one stops. The stage is a
    /// closed form of the playback UT and the two last recorded edges, so a scrub lands on one pose.
    /// </summary>
    internal sealed class ConverterClipGhostInfo
    {
        public uint partPersistentId;
        /// <summary>The module's clips; <see cref="run"/> and <see cref="fold"/> may be absent. Without a
        /// fold clip the unfold clip plays backwards.</summary>
        public ModClipGhostInfo unfold;
        public ModClipGhostInfo run;
        public ModClipGhostInfo fold;
        public double unfoldSeconds = 1.0;
        public double foldSeconds = 1.0;
        /// <summary>The fold waits for the end of the loop's first turn (the module's waitForComplete).</summary>
        public bool finishesFirstTurn;

        public bool active;
        /// <summary>When the last unfold began, and how far out the clip stood then.</summary>
        public double unfoldUT;
        public double unfoldFrom;
        /// <summary>When the last fold began or will begin; not read while active.</summary>
        public double foldUT;
        public double foldFrom = 1.0;
        /// <summary>It never ran, or folded before the recording began: it stands folded at any UT.</summary>
        public bool standsFolded = true;

        /// <summary>The position last written, plus 2 for every stage before its own; NaN before the
        /// first write.</summary>
        public double writtenPosition = double.NaN;
    }

    internal static partial class GhostPlaybackLogic
    {
        private static double ConverterUnfoldEnd(ConverterClipGhostInfo c)
            => c.unfold == null ? c.unfoldUT : c.unfoldUT + (1.0 - c.unfoldFrom) * c.unfoldSeconds;

        /// <summary>Pure: the clip a converter shows at <paramref name="ut"/> and the position on it, 0 to 1.</summary>
        internal static ConverterClipStage ConverterClipAt(ConverterClipGhostInfo c, double ut, out double position)
        {
            if (!c.active && (c.standsFolded || ut >= c.foldUT))
            {
                double folded = c.standsFolded ? 1.0 : (ut - c.foldUT) / c.foldSeconds;
                if (c.fold != null)
                {
                    position = Math.Min(folded, 1.0);
                    return ConverterClipStage.Fold;
                }
                position = Math.Max(c.foldFrom - folded, 0.0);
                return ConverterClipStage.Unfold;
            }
            double end = ConverterUnfoldEnd(c);
            if (c.unfold != null && (ut < end || c.run == null))
            {
                double at = c.unfoldFrom + Math.Max(ut - c.unfoldUT, 0.0) / c.unfoldSeconds;
                position = Math.Min(at, 1.0);
                return ConverterClipStage.Unfold;
            }
            position = c.run == null ? 0.0 : ComputeConverterLoopPhase(ut, end, (float)c.run.seconds);
            return ConverterClipStage.Run;
        }

        /// <summary>
        /// Pure: a recorded converter edge; false when the converter is in that state already. A
        /// snapped edge is a state: the part stands unfolded or folded, and its loop counts from UT 0
        /// so two pieces of one flight show one phase.
        /// </summary>
        internal static bool SetConverterClipActive(ConverterClipGhostInfo c, bool active, double ut, bool snap)
        {
            if (c.active == active) return false;
            if (snap)
            {
                c.unfoldFrom = 1.0;
                c.unfoldUT = 0.0;
                c.standsFolded = !active;
            }
            else if (active)
            {
                // Restarted while the loop still finished its turn: the module never left it.
                if (c.standsFolded || ut >= c.foldUT)
                {
                    ConverterClipStage stage = ConverterClipAt(c, ut, out double position);
                    c.unfoldFrom = stage == ConverterClipStage.Unfold ? position : 0.0;
                    c.unfoldUT = ut;
                    c.standsFolded = false;
                }
            }
            else
            {
                double end = ConverterUnfoldEnd(c);
                ConverterClipStage stage = ConverterClipAt(c, ut, out double position);
                c.foldFrom = stage == ConverterClipStage.Unfold ? position : 1.0;
                c.foldUT = c.finishesFirstTurn && stage == ConverterClipStage.Run && c.run != null
                    ? Math.Max(ut, end + c.run.seconds) : ut;
            }
            c.active = active;
            return true;
        }

        /// <summary>
        /// A recorded converter edge on a part: the stock running loop and ReStock's clips. One part
        /// has one of the two, so the other's "no such info" does not count.
        /// </summary>
        internal static GhostPartEventOutcome ApplyConverterEvent(
            GhostPlaybackState state, PartEvent evt, double trajectoryStartUT)
        {
            bool active = evt.eventType == PartEventType.ConverterActivated;
            List<ConverterClipGhostInfo> clips = state?.synthesizedMotionInfos?.converterClips;
            bool matched = false, changed = false;
            for (int i = 0; clips != null && i < clips.Count; i++)
            {
                if (clips[i].partPersistentId != evt.partPersistentId) continue;
                matched = true;
                changed |= SetConverterClipActive(
                    clips[i], active, evt.ut, IsAtTrajectoryStart(evt, trajectoryStartUT));
            }
            GhostPartEventOutcome loops =
                ApplyConverterLoopStateWithOutcome(state, evt.partPersistentId, active, evt.ut);
            if (!matched) return loops;
            return changed || loops == GhostPartEventOutcome.Applied
                ? GhostPartEventOutcome.Applied : GhostPartEventOutcome.AlreadyInState;
        }

        /// <summary>Pure: back to a converter that never ran.</summary>
        internal static void ResetConverterClip(ConverterClipGhostInfo c)
        {
            c.active = false;
            c.unfoldUT = 0.0;
            c.unfoldFrom = 0.0;
            c.foldUT = 0.0;
            c.foldFrom = 1.0;
            c.standsFolded = true;
        }

        private static void ResetConverterClips(GhostPlaybackState state)
        {
            List<ConverterClipGhostInfo> clips = state?.synthesizedMotionInfos?.converterClips;
            for (int i = 0; clips != null && i < clips.Count; i++)
                ResetConverterClip(clips[i]);
        }

        private static int RestoreConverterClips(SynthesizedMotionGhostInfos synth)
        {
            int restored = 0;
            for (int i = 0; synth.converterClips != null && i < synth.converterClips.Count; i++)
            {
                ResetConverterClip(synth.converterClips[i]);
                if (WriteConverterClip(synth.converterClips[i], 0.0)) restored++;
            }
            return restored;
        }

        private static void DriveConverterClips(
            GhostPlaybackState state, SynthesizedMotionGhostInfos synth, double currentUT)
        {
            int moved = 0;
            for (int i = 0; synth.converterClips != null && i < synth.converterClips.Count; i++)
                if (WriteConverterClip(synth.converterClips[i], currentUT)) moved++;
            if (moved > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", "converter-clip-drive-" + (state.vesselName ?? "unknown"),
                    $"Converter clips driven: {moved} (vessel='{state.vesselName ?? "unknown"}')", 5.0);
        }

        /// <summary>Poses the part at a UT; false when it stands there already.</summary>
        internal static bool WriteConverterClip(ConverterClipGhostInfo c, double ut)
        {
            ConverterClipStage stage = ConverterClipAt(c, ut, out double position);
            double written = 2.0 * (int)stage + position;
            if (c.writtenPosition == written) return false;
            // What only the unfold clip moves stands at its end while the loop runs.
            bool runsAlready = Math.Abs(c.writtenPosition - 2.0 * (int)ConverterClipStage.Run - 0.5) <= 0.5;
            if (stage == ConverterClipStage.Run && !runsAlready && c.unfold != null)
                WriteModClip(c.unfold, 1.0);
            ModClipGhostInfo clip = stage == ConverterClipStage.Unfold ? c.unfold
                : stage == ConverterClipStage.Run ? c.run : c.fold;
            if (clip != null) WriteModClip(clip, position);
            c.writtenPosition = written;
            return true;
        }
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>ReStock's converter animator (public source, ReStock's ModuleRestockISRUAnimation.cs).</summary>
        internal const string RestockConverterModuleName = "ModuleRestockISRUAnimation";

        internal static bool HasRestockConverterClips(Part prefab)
        {
            for (int i = 0; prefab?.Modules != null && i < prefab.Modules.Count; i++)
                if (prefab.Modules[i] != null && prefab.Modules[i].moduleName == RestockConverterModuleName) return true;
            return false;
        }

        /// <summary>
        /// ReStock's converters: the drawn clips of every <see cref="RestockConverterModuleName"/>.
        /// The module also folds the part while the vessel has no electricity, which nothing records.
        /// </summary>
        private static void BuildRestockConverterClips(
            Part prefab, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            uint persistentId, string partName, HeatGhostInfo heatInfo, LightGhostInfo lightInfo,
            List<ColorChangerGhostInfo> colorChangerInfos, ref SynthesizedMotionGhostInfos synth)
        {
            var materials = new HashSet<Material>(
                CollectPartOwnedMaterialProperties(heatInfo, lightInfo, colorChangerInfos).Keys);
            string partKey = ProceduralPartCopy.CacheName(prefab);
            for (int i = 0; i < prefab.Modules.Count; i++)
            {
                PartModule module = prefab.Modules[i];
                if (module == null || module.moduleName != RestockConverterModuleName) continue;
                ModClipGhostInfo Bind(string field)
                {
                    if (!TryGetModuleStringField(module, field, out string clipName) || string.IsNullOrEmpty(clipName))
                        return null;
                    ModClipSamples samples = GetModClipSamples(modelRoot, partKey, clipName);
                    ModClipGhostInfo clip = samples == null ? null
                        : BindModClip(samples, modelRoot, modelNode, cloneMap, materials);
                    if (clip == null) return null;
                    clip.partPersistentId = persistentId;
                    clip.kind = ModClipKind.Held;
                    clip.seconds = samples.seconds;
                    clip.writtenPosition = double.NaN;
                    return clip;
                }
                var info = new ConverterClipGhostInfo
                {
                    partPersistentId = persistentId,
                    unfold = Bind("deployAnimationName"),
                    run = Bind("activeAnimationName"),
                    fold = Bind("retractAnimationName"),
                    finishesFirstTurn = TryGetModuleBoolFieldOrDefault(module, "waitForComplete"),
                };
                if (info.unfold == null && info.run == null)
                {
                    LogModPartMiss(partName, persistentId, RestockConverterModuleName, "its clips move nothing");
                    continue;
                }
                float clipSeconds = info.unfold != null ? (float)info.unfold.seconds : 1f;
                info.unfoldSeconds = ResolveModPartClipSeconds(clipSeconds, "deploySpeed", 1f, module);
                info.foldSeconds = ResolveModPartClipSeconds(
                    info.fold != null ? (float)info.fold.seconds : clipSeconds, "retractSpeed", 1f, module);
                GhostPlaybackLogic.WriteConverterClip(info, 0.0);
                if (synth == null) synth = new SynthesizedMotionGhostInfos();
                if (synth.converterClips == null) synth.converterClips = new List<ConverterClipGhostInfo>();
                synth.converterClips.Add(info);
                ParsekLog.VerboseRateLimited("GhostVisual", $"converter-clip-{partName}",
                    string.Format(CultureInfo.InvariantCulture,
                        "    Converter clips '{0}' pid={1}: unfold={2:F2}s run={3} fold={4:F2}s ownFold={5} finishesTurn={6}",
                        partName, persistentId, info.unfoldSeconds,
                        info.run == null ? "none" : info.run.seconds.ToString("F2", CultureInfo.InvariantCulture) + "s",
                        info.foldSeconds, info.fold != null, info.finishesFirstTurn), 60.0);
            }
        }

        /// <summary>The ghost's own materials that the deploy clips write.</summary>
        private static void AddDeployColorMaterials(DeployableGhostInfo deployable, HashSet<Material> into)
        {
            if (deployable == null) return;
            int count = deployable.clips?.Count ?? 1;
            for (int i = 0; i < count; i++)
            {
                List<DeployableColorState> colors = (deployable.clips != null ? deployable.clips[i] : deployable).colors;
                for (int c = 0; colors != null && c < colors.Count; c++)
                    if (colors[c].material != null) into.Add(colors[c].material);
            }
        }

        /// <summary>
        /// The colours a ModuleAnimationGroup's running clip animates (Sterling Systems' fuel cells
        /// and excavators pulse and move nothing). They run on the loop's own phase; a colour another
        /// info writes stays that info's.
        /// </summary>
        private static void AddConverterLoopColors(
            Part prefab, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            uint persistentId, string partName, HeatGhostInfo heatInfo, LightGhostInfo lightInfo,
            List<ColorChangerGhostInfo> colorChangerInfos, DeployableGhostInfo deployable,
            ref SynthesizedMotionGhostInfos synth)
        {
            Dictionary<Material, HashSet<string>> owned = null;
            for (int i = 0, group = 0; prefab?.Modules != null && i < prefab.Modules.Count; i++)
            {
                PartModule module = prefab.Modules[i];
                if (module == null || module.moduleName != "ModuleAnimationGroup") continue;
                int ordinal = group++;
                if (!TryGetModuleStringField(module, "activeAnimationName", out string clipName)
                    || string.IsNullOrEmpty(clipName)) continue;
                ModClipSamples samples = GetModClipSamples(modelRoot, ProceduralPartCopy.CacheName(prefab), clipName);
                if (samples == null || samples.colors.Count == 0) continue;
                if (owned == null) owned = CollectPartOwnedMaterialProperties(heatInfo, lightInfo, colorChangerInfos);
                // Stock plays both clips of the group on one material: the deploy clip lights a fuel
                // cell's lamp, the running clip pulses it. A second copy would leave the deploy clip
                // writing one that nothing shows.
                var materials = new HashSet<Material>(owned.Keys);
                AddDeployColorMaterials(deployable, materials);
                ModClipGhostInfo clip = BindModClip(samples, modelRoot, modelNode, cloneMap, materials);
                if (clip == null) continue;
                clip.transforms.Clear();
                int left = clip.colors.RemoveAll(c => owned.TryGetValue(c.material, out HashSet<string> taken)
                    && (taken.Count == 0 || taken.Contains(c.property)));
                if (clip.colors.Count > 0)
                {
                    ConverterLoopGhostInfo loop = synth?.converterLoops?.Find(l => l.groupOrdinal == ordinal);
                    if (loop == null)
                    {
                        loop = new ConverterLoopGhostInfo
                        {
                            partPersistentId = persistentId,
                            groupOrdinal = ordinal,
                            transforms = new List<ConverterLoopTransformState>(),
                            clipLengthSeconds = GhostPlaybackLogic.ClampDeployableClipSeconds(samples.seconds),
                            followsDeploy = AnimationGroupLoopFollowsDeploy(
                                TryGetModuleBoolFieldOrDefault(module, "alwaysActive"),
                                HasEnableDrivenAnimatedModule(prefab)),
                        };
                        if (synth == null) synth = new SynthesizedMotionGhostInfos();
                        if (synth.converterLoops == null) synth.converterLoops = new List<ConverterLoopGhostInfo>();
                        synth.converterLoops.Add(loop);
                    }
                    clip.partPersistentId = persistentId;
                    clip.kind = ModClipKind.DeployLoop;
                    clip.writtenPosition = 0.0;
                    loop.colorClip = clip;
                }
                ParsekLog.VerboseRateLimited("GhostVisual", $"converter-loop-colors-{partName}-{ordinal}",
                    $"    ConverterLoop '{partName}' pid={persistentId}: clip='{clipName}' " +
                    $"colors={clip.colors.Count} leftToOwner={left}", 60.0);
            }
        }
    }
}
