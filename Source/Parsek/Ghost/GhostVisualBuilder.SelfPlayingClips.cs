using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    // Clips a model plays by itself.
    internal static partial class GhostVisualBuilder
    {
        private struct SelfPlayedPose
        {
            public int index;
            public LoopChannels moved;
            public ConverterLoopPose pose;
        }

        // Per part, where its self-playing clips leave the model's transforms (by their order in it); null
        // with none. Cleared with ClearAnimateHeatCache.
        private static readonly Dictionary<string, List<SelfPlayedPose>> selfPlayedPoseCache =
            new Dictionary<string, List<SelfPlayedPose>>();

        /// <summary>
        /// A model whose animation is marked to play by itself (stock <c>PartReader</c> reads the mark from the
        /// .mu) unfolds on every load, without a module that names the clip and so without anything recorded:
        /// DSEV's Homestead Mk3 inflates in 6 s, its prefab stays folded. The ghost stands at the clip's end
        /// from the start. A clip that goes round, one that the part's config or a module's field names, and a
        /// part with a deploy pose of its own are left alone.
        /// </summary>
        private static void PoseSelfPlayedClips(
            Part prefab, Transform modelRoot, Dictionary<Transform, Transform> cloneMap, string partName, uint persistentId)
        {
            List<SelfPlayedPose> poses = SelfPlayedPoses(prefab, modelRoot);
            if (poses == null) return;
            Transform[] model = modelRoot.GetComponentsInChildren<Transform>(true);
            int posed = 0;
            foreach (SelfPlayedPose p in poses)
            {
                if (p.index >= model.Length || !cloneMap.TryGetValue(model[p.index], out Transform ghost) || ghost == null) continue;
                if ((p.moved & LoopChannels.Position) != 0) ghost.localPosition = p.pose.pos;
                if ((p.moved & LoopChannels.Rotation) != 0) ghost.localRotation = p.pose.rot;
                if ((p.moved & LoopChannels.Scale) != 0) ghost.localScale = p.pose.scale;
                posed++;
            }
            ParsekLog.VerboseRateLimited("GhostVisual", $"self-played-{partName}",
                $"Part '{partName}' pid={persistentId}: {posed} of {poses.Count} transform(s) stand where a clip " +
                "that the model plays by itself leaves them", 60.0);
        }

        private static List<SelfPlayedPose> SelfPlayedPoses(Part prefab, Transform modelRoot)
        {
            string key = ProceduralPartCopy.CacheName(prefab);
            if (selfPlayedPoseCache.TryGetValue(key, out List<SelfPlayedPose> poses)) return poses;
            foreach (Animation own in modelRoot.GetComponentsInChildren<Animation>(true))
                // A kerbal's body plays its own state machine's clips, and ModuleAnimationGroup.Start stops
                // every animation of its part (KSP 1.12.5, decompiled).
                if (own.playAutomatically && own.clip != null && !GoesRound(own.wrapMode) && !GoesRound(own.clip.wrapMode)
                    && prefab.FindModuleImplementing<KerbalEVA>() == null
                    && prefab.FindModuleImplementing<ModuleAnimationGroup>() == null && !IsClipNamed(prefab, own.clip.name))
                {
                    poses = poses ?? new List<SelfPlayedPose>();
                    SampleClipEnd(modelRoot, own, poses);
                }
            if (poses != null && poses.Count == 0) poses = null;
            selfPlayedPoseCache[key] = poses;
            return poses;
        }

        private static bool GoesRound(WrapMode mode) => mode == WrapMode.Loop || mode == WrapMode.PingPong;

        private static bool IsClipNamed(Part prefab, string clip)
        {
            if (NamesClip(prefab.partInfo?.partConfig, clip)) return true;
            foreach (PartModule module in prefab.Modules)
                foreach (BaseField field in module.Fields)
                    if (field.GetValue(module) is string text && text.Contains(clip)) return true;
            return false;
        }

        /// <summary>Pure: whether any value under this config names the clip, alone or in a list.</summary>
        internal static bool NamesClip(ConfigNode config, string clip)
        {
            if (config == null) return false;
            foreach (ConfigNode.Value value in config.values)
                if (value.value != null && value.value.Contains(clip)) return true;
            foreach (ConfigNode child in config.nodes)
                if (NamesClip(child, clip)) return true;
            return false;
        }

        private static void SampleClipEnd(Transform modelRoot, Animation own, List<SelfPlayedPose> poses)
        {
            int which = System.Array.IndexOf(modelRoot.GetComponentsInChildren<Animation>(true), own);
            GameObject clone = Object.Instantiate(modelRoot.gameObject);
            try
            {
                Animation anim = clone.GetComponentsInChildren<Animation>(true)[which];
                AnimationState state = anim[own.clip.name];
                if (state == null) return;
                Transform[] all = clone.GetComponentsInChildren<Transform>(true);
                ConverterLoopPose[] rest = System.Array.ConvertAll(all, PoseOf);
                state.enabled = true;
                state.speed = 0f;
                state.weight = 1f;
                state.normalizedTime = 1f;
                anim.Play(own.clip.name);
                anim.Sample();
                // The first is the model's root, which the part places.
                for (int i = 1; i < all.Length; i++)
                {
                    ConverterLoopPose end = PoseOf(all[i]);
                    LoopChannels moved = MovedChannels(rest[i], end);
                    if (moved != LoopChannels.None) poses.Add(new SelfPlayedPose { index = i, moved = moved, pose = end });
                }
            }
            finally
            {
                Object.DestroyImmediate(clone);
            }
        }

        private static ConverterLoopPose PoseOf(Transform t)
            => new ConverterLoopPose { pos = t.localPosition, rot = t.localRotation, scale = t.localScale };
    }
}
