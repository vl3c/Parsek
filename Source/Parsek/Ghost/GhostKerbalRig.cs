using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The moving body of one ghost kerbal: a Unity <c>Animation</c> on his <c>ghost_part_*</c> object that
    /// plays his own suit's clips on the cloned bones, and the pieces stock moves along with a bone (helmet
    /// lamp, packs, flag patch: <c>TrackRigObject</c>). Nothing runs by itself: <see cref="Pose"/> samples
    /// one frame. Built with the ghost, destroyed with it.
    /// </summary>
    internal sealed class GhostKerbalRig : MonoBehaviour
    {
        internal const string Tag = "GhostKerbal";

        /// <summary>A piece that keeps its place at a bone without being its child.</summary>
        private struct Follower
        {
            public Transform piece, bone;
            public bool keepsOffset;
            public Quaternion turn;
            public Vector3 offset;
        }

        internal uint partPid;
        internal KerbalEVA prefab;
        /// <summary>The EVA experiment's place among the kerbal's modules, which an experiment event names; -1 with none.</summary>
        internal int evaScienceModule = -1;
        /// <summary>Clip lengths by <see cref="KerbalClip"/>; 0 where the suit lacks one.</summary>
        internal readonly float[] lengths = new float[(int)KerbalClip.Count];
        internal Transform scienceAnchor, hammerAnchor, gunHand;

        private Animation player;
        private AnimationState resting;
        private readonly KerbalAnimationState[] settings = new KerbalAnimationState[(int)KerbalClip.Count];
        private readonly Dictionary<int, AnimationState> states = new Dictionary<int, AnimationState>();
        private readonly List<Follower> followers = new List<Follower>();
        private Dictionary<Transform, Transform> ghostOf;
        private readonly List<AnimationState> shown = new List<AnimationState>();

        private const string EvaScienceId = "evaScience";

        /// <summary>
        /// Adds the rig to a kerbal's ghost part, once all his meshes and packs are cloned. Null, logged,
        /// for a part that is no kerbal or a kerbal model without stock's clips: he keeps his fixed pose.
        /// </summary>
        internal static GhostKerbalRig Attach(
            Part partPrefab, uint pid, Transform ghostPart, Dictionary<Transform, Transform> cloneMap,
            Func<Transform, Transform> cloneBone)
        {
            KerbalEVA kerbal = partPrefab.FindModuleImplementing<KerbalEVA>();
            if (kerbal == null) return null;
            Animation source = kerbal.GetComponent<Animation>();
            AnimationClip rest = source != null && kerbal.Animations != null
                ? source.GetClip(kerbal.Animations.idle.animationName) : null;
            if (rest == null || ghostPart.GetComponent<Animation>() != null)
            {
                ParsekLog.VerboseRateLimited(Tag, "no-clips-" + partPrefab.name,
                    $"Kerbal model '{partPrefab.name}' pid={pid} has no idle clip; its ghost keeps a fixed pose", 60.0);
                return null;
            }

            var rig = ghostPart.gameObject.AddComponent<GhostKerbalRig>();
            rig.partPid = pid;
            rig.prefab = kerbal;
            rig.ghostOf = cloneMap;
            for (int i = 0; i < partPrefab.Modules.Count; i++)
                if (partPrefab.Modules[i] is ModuleScienceExperiment experiment && experiment.experimentID == EvaScienceId)
                    rig.evaScienceModule = i;
            int found = rig.ReadClips(kerbal.Animations, source);
            rig.scienceAnchor = AnchorOf(kerbal, "GolfClub", cloneBone);
            rig.hammerAnchor = kerbal.hammerAnchor != null ? cloneBone(kerbal.hammerAnchor) : null;
            rig.gunHand = kerbal.handNodes != null && kerbal.handNodes.Length > 1 && kerbal.handNodes[1] != null
                ? cloneBone(kerbal.handNodes[1].transform) : null;
            rig.ReadFollowers(partPrefab.transform, cloneBone);

            // Added last: an Animation binds a clip to the bones that exist when the clip first plays.
            rig.player = ghostPart.gameObject.AddComponent<Animation>();
            rig.player.playAutomatically = false;
            rig.player.cullingType = AnimationCullingType.AlwaysAnimate;
            rig.resting = rig.AddState(rest, "rest", 0);
            ParsekLog.VerboseRateLimited(Tag, "rig-" + pid,
                $"Kerbal rig built: part='{partPrefab.name}' pid={pid} clips={found}/{(int)KerbalClip.Count - 1} " +
                $"followers={rig.followers.Count} evaScienceModule={rig.evaScienceModule}", 60.0);
            return rig;
        }

        private static Transform AnchorOf(KerbalEVA kerbal, string propName, Func<Transform, Transform> cloneBone)
        {
            KerbalProp prop = FindProp(kerbal, propName);
            return prop != null && prop.anchor != null ? cloneBone(prop.anchor) : null;
        }

        internal static KerbalProp FindProp(KerbalEVA kerbal, string propName)
            => kerbal.kerbalObjects != null ? kerbal.kerbalObjects.Find(p => p.name == propName) : null;

        internal static Transform FindBelow(Transform root, string childName)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == childName) return child;
            return null;
        }

        // By the field names KerbalClip repeats, so a suit with its own clip under a field plays that one.
        private int ReadClips(KerbalAnimationManager animations, Animation source)
        {
            int found = 0;
            for (int i = 1; i < (int)KerbalClip.Count; i++)
            {
                var setting = typeof(KerbalAnimationManager).GetField(((KerbalClip)i).ToString())
                    ?.GetValue(animations) as KerbalAnimationState;
                AnimationClip clip = setting != null && !string.IsNullOrEmpty(setting.animationName)
                    ? source.GetClip(setting.animationName) : null;
                if (clip == null) continue;
                settings[i] = setting;
                lengths[i] = clip.length;
                found++;
            }
            return found;
        }

        // Stock's offsets are taken in world space as the kerbal wakes, unturned (TrackRigObject.Initialize).
        private void ReadFollowers(Transform prefabRoot, Func<Transform, Transform> cloneBone)
        {
            Quaternion toRoot = Quaternion.Inverse(prefabRoot.rotation);
            foreach (TrackRigObject track in prefabRoot.GetComponentsInChildren<TrackRigObject>(true))
            {
                if (track.target == null || !ghostOf.TryGetValue(track.transform, out Transform piece) || piece == null)
                    continue;
                Transform bone = cloneBone(track.target);
                if (bone == null || bone.IsChildOf(piece)) continue;
                followers.Add(new Follower
                {
                    piece = piece,
                    bone = bone,
                    keepsOffset = track.keepInitialOffset,
                    turn = Quaternion.Inverse(track.target.rotation) * track.transform.rotation,
                    offset = toRoot * (track.transform.position - track.target.position),
                });
            }
        }

        private AnimationState AddState(AnimationClip clip, string stateName, int layer)
        {
            player.AddClip(clip, stateName);
            AnimationState state = player[stateName];
            state.layer = layer;
            state.speed = 0f;
            // Time is worked out by the resolver; a looping state would fold the last frame to the first.
            state.wrapMode = WrapMode.ClampForever;
            state.enabled = false;
            return state;
        }

        private AnimationState StateFor(KerbalClipSample sample)
        {
            KerbalAnimationState setting = settings[(int)sample.clip];
            if (setting == null) return null;
            bool jetpack = sample.jetpack && setting.hasJpVariant;
            int key = (int)sample.clip * 2 + (jetpack ? 1 : 0);
            if (states.TryGetValue(key, out AnimationState state)) return state;

            Animation source = prefab.GetComponent<Animation>();
            AnimationClip clip = jetpack ? source.GetClip("jp_" + setting.animationName) : null;
            if (clip == null) clip = source.GetClip(setting.animationName);
            state = AddState(clip, "clip" + key.ToString(CultureInfo.InvariantCulture), (int)sample.layer);
            if (sample.layer == KerbalClipLayer.Lean) state.blendMode = AnimationBlendMode.Additive;
            if (setting.addMixingTransforms != null)
                foreach (Transform bone in setting.addMixingTransforms) Mix(state, bone, setting.addRecursive);
            if (setting.specificMixingTransforms != null)
                foreach (KerbalMixingTransforms mix in setting.specificMixingTransforms) Mix(state, mix.transform, mix.isRecursive);
            if (setting.excludeMixingTransforms != null)
                foreach (Transform bone in setting.excludeMixingTransforms)
                    if (bone != null && ghostOf.TryGetValue(bone, out Transform left) && left != null)
                        state.RemoveMixingTransform(left);
            states.Add(key, state);
            return state;
        }

        private void Mix(AnimationState state, Transform prefabBone, bool recursive)
        {
            if (prefabBone != null && ghostOf.TryGetValue(prefabBone, out Transform bone) && bone != null)
                state.AddMixingTransform(bone, recursive);
        }

        /// <summary>Puts the kerbal into one frame's pose. <paramref name="restSeconds"/> runs the resting
        /// pose under it, which holds every bone the other clips leave alone.</summary>
        internal void Pose(List<KerbalClipSample> samples, double restSeconds)
        {
            shown.Clear();
            Show(resting, 1f, (float)(restSeconds - Math.Floor(restSeconds / resting.length) * resting.length));
            for (int i = 0; i < samples.Count; i++)
            {
                AnimationState state = StateFor(samples[i]);
                if (state == null) continue;
                // A clip without a jetpack variant plays the same one for both.
                bool twice = shown.Contains(state);
                Show(state, twice ? Mathf.Min(1f, state.weight + samples[i].weight) : samples[i].weight, samples[i].seconds);
            }
            player.Sample();
            // Off again, so Unity spends nothing on the kerbal between two frames.
            for (int i = 0; i < shown.Count; i++) shown[i].enabled = false;

            for (int i = 0; i < followers.Count; i++)
            {
                Follower f = followers[i];
                if (f.piece == null || f.bone == null) continue;
                Quaternion turned = f.keepsOffset ? f.bone.rotation * f.turn : f.bone.rotation;
                f.piece.SetPositionAndRotation(
                    f.keepsOffset ? f.bone.position + turned * f.offset : f.bone.position, turned);
            }
        }

        private void Show(AnimationState state, float weight, float seconds)
        {
            state.enabled = true;
            state.weight = weight;
            state.time = seconds;
            if (!shown.Contains(state)) shown.Add(state);
        }
    }
}
