using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Parsek
{
    // Animation state sampling at build time: parachute canopy, deploy / loop / gear / ladder / cargo bay / deployable animations and the transform snapshots they diff.
    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// Create a fake parachute canopy (flattened hemisphere) and parent it to
        /// the ghost part identified by persistentId. Returns the canopy GameObject.
        /// </summary>
        internal static GameObject CreateFakeCanopy(GameObject ghostRoot, uint partPersistentId)
        {
            if (ghostRoot == null) return null;

            Transform partTransform = FindGhostPartTransform(ghostRoot, partPersistentId);
            if (partTransform == null) return null;

            GameObject canopy = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            canopy.name = $"fake_canopy_{partPersistentId}";

            // Disable collider
            var col = canopy.GetComponent<Collider>();
            if (col != null) col.enabled = false;

            // Its own owner: a canopy goes and comes back while its ghost lives on.
            GhostAssetOwner.Attach(canopy);

            // Scale: wide and flat (parachute dome shape)
            canopy.transform.SetParent(partTransform, false);
            canopy.transform.localPosition = new Vector3(0f, 4f, 0f); // above the part
            canopy.transform.localScale = new Vector3(5.2f, 2f, 5.2f);

            // Orange-white parachute color
            var renderer = canopy.GetComponent<Renderer>();
            if (renderer != null)
            {
                Shader shader = Shader.Find("KSP/Emissive/Diffuse");
                if (shader != null)
                {
                    Material mat = GhostAssetOwner.NewMaterial(shader, canopy.transform);
                    mat.color = new Color(1f, 0.6f, 0.2f, 1f);
                    mat.SetColor("_EmissiveColor", new Color(1f, 0.6f, 0.2f, 0.3f));
                    renderer.material = mat;
                }
            }

            return canopy;
        }

        internal static void ClearCanopyCache()
        {
            canopyCache.Clear();
        }

        /// <summary>
        /// Sample both semi-deployed (streamer) and fully deployed (dome) canopy states from animations.
        /// KSP parachute animations are sequential:
        ///   semiDeployedAnimation@time=1 -> streamer (textile on wires, no air)
        ///   fullyDeployedAnimation@time=1 -> inflated dome
        /// Stowed state is invisible (canopy mesh starts at zero scale in prefabs).
        /// Besides the canopy transform itself, every bone BELOW it that either clip moves away
        /// from its rest pose is sampled too: a rigged canopy (ReStock's Mk16-XL) inflates by
        /// moving child bones, and posing only the root leaves the skinned canopy folded.
        /// </summary>
        private static CanopySample SampleCanopyStates(Part prefab, ModuleParachute chute)
        {
            string key = ProceduralPartCopy.CacheName(prefab);
            string semiAnim = chute.semiDeployedAnimation;
            string fullAnim = chute.fullyDeployedAnimation;

            string deployedAnimName = !string.IsNullOrEmpty(fullAnim) ? fullAnim
                : !string.IsNullOrEmpty(semiAnim) ? semiAnim : null;
            float deploySpeed = deployedAnimName == fullAnim
                ? chute.deploymentSpeed : chute.semiDeploymentSpeed;
            return SampleCanopyStatesCore(prefab, key, chute.canopyName, semiAnim, deployedAnimName,
                chute.semiDeploymentSpeed, deploySpeed, realChute: false);
        }

        /// <summary>
        /// The RealChute form of <see cref="SampleCanopyStates(Part, ModuleParachute)"/>: one
        /// canopy of a RealChuteModule, by its canopy and clip names. RealChute plays each clip
        /// over a number of SECONDS the craft sets, so the curves are sampled at speed 1 (their
        /// duration is the clip length) and the builder re-times its own copy. Cached per part,
        /// canopy index and names.
        /// </summary>
        private static CanopySample SampleRealChuteCanopyStates(
            Part prefab, int canopyIndex, RealChuteCanopyNames names)
        {
            string key = (ProceduralPartCopy.CacheName(prefab)) + "|realchute|"
                + canopyIndex.ToString(CultureInfo.InvariantCulture) + "|" + names.canopyName + "|"
                + names.preDeploymentAnimation + "|" + names.deploymentAnimation;
            string deployedAnimName = !string.IsNullOrEmpty(names.deploymentAnimation) ? names.deploymentAnimation
                : !string.IsNullOrEmpty(names.preDeploymentAnimation) ? names.preDeploymentAnimation : null;
            return SampleCanopyStatesCore(prefab, key, names.canopyName, names.preDeploymentAnimation,
                deployedAnimName, 1f, 1f, realChute: true);
        }

        /// <summary>
        /// The RealChute form for a texture library's canopy model (<c>ChuteTemplate.UpdateCanopy</c>):
        /// the clips are sampled off an active copy of the library model itself (RealChute
        /// activates its copy before it plays them), in that model's root frame. Cached per
        /// model URL and canopy names.
        /// </summary>
        private static CanopySample SampleRealChuteLibraryCanopyStates(
            Part prefab, GameObject libraryModel, string modelURL, RealChuteCanopyNames names)
        {
            string key = "realchute-library|" + modelURL + "|" + names.canopyName + "|"
                + names.preDeploymentAnimation + "|" + names.deploymentAnimation;
            string deployedAnimName = !string.IsNullOrEmpty(names.deploymentAnimation) ? names.deploymentAnimation
                : !string.IsNullOrEmpty(names.preDeploymentAnimation) ? names.preDeploymentAnimation : null;
            return SampleCanopyStatesCore(prefab, key, names.canopyName, names.preDeploymentAnimation,
                deployedAnimName, 1f, 1f, realChute: true, sourceModel: libraryModel);
        }

        /// <summary>
        /// The clip sampler both chute kinds share. A stock chute reads its clips off the
        /// model's first Animation (as it always has). A RealChute canopy reads each clip off
        /// the Animation that holds it (a two-canopy part keeps each canopy's clips on its own
        /// model), activates the clone's canopy first (RealChute deactivates a packed canopy on
        /// the prefab, and its own Initialize activates it to bind the clips) and clamps each
        /// state, as RealChute's InitiateAnimation does.
        /// </summary>
        private static CanopySample SampleCanopyStatesCore(
            Part prefab, string key, string canopyName, string semiAnim, string deployedAnimName,
            float semiSpeed, float deploySpeed, bool realChute, GameObject sourceModel = null)
        {
            if (canopyCache.TryGetValue(key, out var cached))
                return cached;

            var result = new CanopySample
            {
                sdScale = Vector3.zero,
                sdPos = Vector3.zero,
                sdRot = Quaternion.identity,
                semiDeployedSampled = false,
                dScale = Vector3.one,
                dPos = Vector3.zero,
                dRot = Quaternion.identity,
                bones = null
            };
            bool deployedSampled = false;

            if (!string.IsNullOrEmpty(semiAnim) || !string.IsNullOrEmpty(deployedAnimName))
            {
                Transform prefabModel = prefab.transform.Find("model") ?? prefab.transform;
                GameObject tempClone = Object.Instantiate(sourceModel != null ? sourceModel : prefabModel.gameObject);
                // A game database model is stored inactive; its clips only sample on an active copy.
                if (sourceModel != null && !tempClone.activeSelf) tempClone.SetActive(true);

                try
                {
                    Animation firstAnim = tempClone.GetComponentInChildren<Animation>(true);
                    Animation semiAnimation = realChute
                        ? FindAnimationHoldingClip(tempClone, semiAnim) ?? firstAnim : firstAnim;
                    Animation deployAnimation = realChute
                        ? FindAnimationHoldingClip(tempClone, deployedAnimName) ?? firstAnim : firstAnim;
                    if (firstAnim != null)
                    {
                        Transform cloneCanopy = !string.IsNullOrEmpty(canopyName)
                            ? FindTransformRecursive(tempClone.transform, canopyName) : null;
                        if (realChute && cloneCanopy != null && !cloneCanopy.gameObject.activeSelf)
                            cloneCanopy.gameObject.SetActive(true);
                        List<Transform> boneTransforms = null;
                        List<int[]> bonePaths = null;
                        Vector3[] restPos = null, semiPos = null, deployedPos = null;
                        Quaternion[] restRot = null, semiRot = null, deployedRot = null;
                        Vector3[] restScale = null, semiScale = null, deployedScale = null;
                        bool semiBonesSampled = false, deployedBonesSampled = false;
                        if (cloneCanopy != null)
                        {
                            boneTransforms = new List<Transform>();
                            bonePaths = new List<int[]>();
                            CollectCanopyDescendants(cloneCanopy, new List<int>(), boneTransforms, bonePaths);
                            int n = boneTransforms.Count;
                            restPos = new Vector3[n]; restRot = new Quaternion[n]; restScale = new Vector3[n];
                            semiPos = new Vector3[n]; semiRot = new Quaternion[n]; semiScale = new Vector3[n];
                            deployedPos = new Vector3[n]; deployedRot = new Quaternion[n]; deployedScale = new Vector3[n];
                            ReadLocalPoses(boneTransforms, restPos, restRot, restScale);
                            result.restScale = cloneCanopy.localScale;
                        }

                        // Sample semi-deployed state: semiDeployedAnimation@time=1 (streamer)
                        Vector3[][] semiCurvePos = null, deployedCurvePos = null;
                        Quaternion[][] semiCurveRot = null, deployedCurveRot = null;
                        Vector3[][] semiCurveScale = null, deployedCurveScale = null;
                        if (!string.IsNullOrEmpty(semiAnim) && semiAnimation != null)
                        {
                            AnimationState semiState = semiAnimation[semiAnim];
                            if (semiState != null)
                            {
                                semiAnimation.Stop();
                                semiState.enabled = true;
                                semiState.speed = 0f;
                                semiState.normalizedTime = 0f;
                                semiState.weight = 1f;
                                if (realChute) semiState.wrapMode = WrapMode.ClampForever;
                                semiAnimation.Play(semiAnim);
                                // The clip along its length first (it ends at time 1, where the
                                // end-pose reads below expect it), as stock plays it from the event.
                                result.semiCurve = SampleCanopyStageCurve(semiAnimation, semiState,
                                    GhostPlaybackLogic.CanopyStageSeconds(semiState.length, semiSpeed),
                                    tempClone.transform, cloneCanopy, boneTransforms,
                                    out semiCurvePos, out semiCurveRot, out semiCurveScale);
                                semiState.normalizedTime = 1f;
                                semiAnimation.Sample();

                                if (cloneCanopy != null && cloneCanopy.localScale.magnitude > 0.01f)
                                {
                                    result.sdScale = cloneCanopy.localScale;
                                    result.sdPos = tempClone.transform.InverseTransformPoint(cloneCanopy.position);
                                    result.sdRot = Quaternion.Inverse(tempClone.transform.rotation) * cloneCanopy.rotation;
                                    result.semiDeployedSampled = true;
                                }
                                if (boneTransforms != null)
                                {
                                    ReadLocalPoses(boneTransforms, semiPos, semiRot, semiScale);
                                    semiBonesSampled = true;
                                }
                            }
                        }

                        // Sample deployed state: fullyDeployedAnimation@time=1 (dome)
                        if (!string.IsNullOrEmpty(deployedAnimName) && deployAnimation != null)
                        {
                            deployAnimation.Stop();
                            AnimationState deployState = deployAnimation[deployedAnimName];
                            if (deployState != null)
                            {
                                deployState.enabled = true;
                                deployState.speed = 0f;
                                deployState.normalizedTime = 0f;
                                deployState.weight = 1f;
                                if (realChute) deployState.wrapMode = WrapMode.ClampForever;
                                deployAnimation.Play(deployedAnimName);
                                // Played after the semi clip, as stock does: what the full clip
                                // does not animate keeps the semi clip's end, as on the real part.
                                result.deployedCurve = SampleCanopyStageCurve(deployAnimation, deployState,
                                    GhostPlaybackLogic.CanopyStageSeconds(deployState.length, deploySpeed),
                                    tempClone.transform, cloneCanopy, boneTransforms,
                                    out deployedCurvePos, out deployedCurveRot, out deployedCurveScale);
                                deployState.normalizedTime = 1f;
                                deployAnimation.Sample();

                                if (cloneCanopy != null)
                                {
                                    result.dScale = cloneCanopy.localScale;
                                    result.dPos = tempClone.transform.InverseTransformPoint(cloneCanopy.position);
                                    result.dRot = Quaternion.Inverse(tempClone.transform.rotation) * cloneCanopy.rotation;
                                    deployedSampled = true;
                                    result.deployedInModelFrame = true;
                                }
                                if (boneTransforms != null)
                                {
                                    ReadLocalPoses(boneTransforms, deployedPos, deployedRot, deployedScale);
                                    deployedBonesSampled = true;
                                }
                            }
                        }

                        if (boneTransforms != null && (semiBonesSampled || deployedBonesSampled))
                        {
                            result.bones = SelectAnimatedCanopyBones(bonePaths,
                                restPos, restRot, restScale,
                                semiBonesSampled ? semiPos : null, semiRot, semiScale,
                                deployedBonesSampled ? deployedPos : null, deployedRot, deployedScale);
                            AttachCanopyBoneCurves(result.bones, bonePaths,
                                semiBonesSampled && result.semiCurve != null, semiCurvePos, semiCurveRot, semiCurveScale,
                                deployedBonesSampled && result.deployedCurve != null, deployedCurvePos, deployedCurveRot, deployedCurveScale);
                        }
                    }
                }
                finally
                {
                    Object.DestroyImmediate(tempClone);
                }
            }

            // Deployed fallback: if animation produced near-zero scale
            if (deployedSampled && result.dScale.magnitude < 0.01f)
            {
                result.dScale = Vector3.one;
                result.dPos = Vector3.zero;
                result.dRot = Quaternion.identity;
                result.deployedInModelFrame = false;
                // The clip never shows a canopy: its curve would grow nothing, so the event snaps.
                result.deployedCurve = null;
            }
            if (!result.semiDeployedSampled)
                result.semiCurve = null;

            canopyCache[key] = result;
            return result;
        }

        /// <summary>The first Animation under <paramref name="root"/> that holds <paramref name="clip"/>, or null.</summary>
        private static Animation FindAnimationHoldingClip(GameObject root, string clip)
        {
            if (root == null || string.IsNullOrEmpty(clip)) return null;
            Animation[] animations = root.GetComponentsInChildren<Animation>(true);
            for (int i = 0; i < animations.Length; i++)
            {
                if (animations[i] != null && animations[i][clip] != null)
                    return animations[i];
            }
            return null;
        }

        /// <summary>
        /// Samples one parachute stage's clip at <see cref="GhostPlaybackLogic.CanopyGrowthSegments"/> + 1
        /// evenly spaced normalized times (0 to 1): the canopy root's local scale and its pose in
        /// the sampled model's frame (as the end-pose reads), and every candidate bone's local pose
        /// (index-parallel to <paramref name="bones"/>, null when there are none). The state is
        /// left at the last sample. Null when there is no canopy to read.
        /// </summary>
        private static CanopyGrowthCurve SampleCanopyStageCurve(
            Animation anim, AnimationState state, float durationSeconds,
            Transform modelRoot, Transform cloneCanopy, List<Transform> bones,
            out Vector3[][] bonePos, out Quaternion[][] boneRot, out Vector3[][] boneScale)
        {
            bonePos = null; boneRot = null; boneScale = null;
            if (anim == null || state == null || cloneCanopy == null)
                return null;
            int n = GhostPlaybackLogic.CanopyGrowthSegments + 1;
            var curve = new CanopyGrowthCurve
            {
                durationSeconds = durationSeconds,
                scale = new Vector3[n],
                pos = new Vector3[n],
                rot = new Quaternion[n]
            };
            int boneCount = bones != null ? bones.Count : 0;
            if (boneCount > 0)
            {
                bonePos = new Vector3[boneCount][];
                boneRot = new Quaternion[boneCount][];
                boneScale = new Vector3[boneCount][];
                for (int b = 0; b < boneCount; b++)
                {
                    bonePos[b] = new Vector3[n];
                    boneRot[b] = new Quaternion[n];
                    boneScale[b] = new Vector3[n];
                }
            }
            for (int k = 0; k < n; k++)
            {
                state.normalizedTime = (float)k / (n - 1);
                anim.Sample();
                curve.scale[k] = cloneCanopy.localScale;
                curve.pos[k] = modelRoot.InverseTransformPoint(cloneCanopy.position);
                curve.rot[k] = Quaternion.Inverse(modelRoot.rotation) * cloneCanopy.rotation;
                for (int b = 0; b < boneCount; b++)
                {
                    Transform t = bones[b];
                    bonePos[b][k] = t.localPosition;
                    boneRot[b][k] = t.localRotation;
                    boneScale[b][k] = t.localScale;
                }
            }
            return curve;
        }

        /// <summary>
        /// Hands each kept canopy bone its own column of the stage curves (matched by its
        /// child-index path, the same array instance the selection copied).
        /// </summary>
        private static void AttachCanopyBoneCurves(
            List<CanopyBoneSample> kept, List<int[]> paths,
            bool semi, Vector3[][] semiPos, Quaternion[][] semiRot, Vector3[][] semiScale,
            bool deployed, Vector3[][] deployedPos, Quaternion[][] deployedRot, Vector3[][] deployedScale)
        {
            if (kept == null || paths == null)
                return;
            for (int i = 0; i < kept.Count; i++)
            {
                int index = paths.IndexOf(kept[i].childIndexPath);
                if (index < 0)
                    continue;
                if (semi && semiPos != null && index < semiPos.Length)
                    kept[i].semiCurve = new CanopyBoneCurve
                    {
                        pos = semiPos[index], rot = semiRot[index], scale = semiScale[index]
                    };
                if (deployed && deployedPos != null && index < deployedPos.Length)
                    kept[i].deployedCurve = new CanopyBoneCurve
                    {
                        pos = deployedPos[index], rot = deployedRot[index], scale = deployedScale[index]
                    };
            }
        }

        /// <summary>
        /// Keeps the canopy bones a deploy clip moves away from their rest pose. A stage whose
        /// clip was not sampled passes null positions; its pose then reads the rest pose.
        /// Returns null when no bone moved (stock canopies).
        /// </summary>
        private static List<CanopyBoneSample> SelectAnimatedCanopyBones(
            List<int[]> paths,
            Vector3[] restPos, Quaternion[] restRot, Vector3[] restScale,
            Vector3[] semiPos, Quaternion[] semiRot, Vector3[] semiScale,
            Vector3[] deployedPos, Quaternion[] deployedRot, Vector3[] deployedScale)
        {
            bool semiSampled = semiPos != null;
            bool deployedSampled = deployedPos != null;
            List<CanopyBoneSample> bones = null;
            for (int i = 0; i < paths.Count; i++)
            {
                bool semiMoved = semiSampled && CanopyBonePoseDiffers(
                    restPos[i], restRot[i], restScale[i], semiPos[i], semiRot[i], semiScale[i]);
                bool deployedMoved = deployedSampled && CanopyBonePoseDiffers(
                    restPos[i], restRot[i], restScale[i],
                    deployedPos[i], deployedRot[i], deployedScale[i]);
                if (!semiMoved && !deployedMoved)
                    continue;
                if (bones == null)
                    bones = new List<CanopyBoneSample>();
                var sample = new CanopyBoneSample
                {
                    childIndexPath = paths[i],
                    semiDeployedSampled = semiSampled,
                    semiPos = restPos[i], semiRot = restRot[i], semiScale = restScale[i],
                    deployedPos = restPos[i], deployedRot = restRot[i], deployedScale = restScale[i]
                };
                if (semiSampled)
                {
                    sample.semiPos = semiPos[i]; sample.semiRot = semiRot[i]; sample.semiScale = semiScale[i];
                }
                if (deployedSampled)
                {
                    sample.deployedPos = deployedPos[i]; sample.deployedRot = deployedRot[i];
                    sample.deployedScale = deployedScale[i];
                }
                bones.Add(sample);
            }
            return bones;
        }

        private static void CollectCanopyDescendants(
            Transform parent, List<int> pathSoFar, List<Transform> transforms, List<int[]> paths)
        {
            for (int c = 0; c < parent.childCount; c++)
            {
                Transform child = parent.GetChild(c);
                pathSoFar.Add(c);
                transforms.Add(child);
                paths.Add(pathSoFar.ToArray());
                CollectCanopyDescendants(child, pathSoFar, transforms, paths);
                pathSoFar.RemoveAt(pathSoFar.Count - 1);
            }
        }

        private static void ReadLocalPoses(
            List<Transform> transforms, Vector3[] pos, Quaternion[] rot, Vector3[] scale)
        {
            for (int i = 0; i < transforms.Count; i++)
            {
                pos[i] = transforms[i].localPosition;
                rot[i] = transforms[i].localRotation;
                scale[i] = transforms[i].localScale;
            }
        }

        /// <summary>
        /// Resolves a child-index path below <paramref name="root"/>. Null when any index is
        /// out of range (the source is not shaped like the sampled clone).
        /// </summary>
        private static Transform ResolveChildIndexPath(Transform root, int[] childIndexPath)
        {
            Transform current = root;
            for (int i = 0; current != null && i < childIndexPath.Length; i++)
            {
                int index = childIndexPath[i];
                current = index >= 0 && index < current.childCount ? current.GetChild(index) : null;
            }
            return current;
        }

        /// <summary>
        /// True when an animated pose differs from the rest pose by more than sampling noise
        /// (0.1 mm position, 1e-4 scale, about 0.5 deg rotation). Componentwise so it stays
        /// pure for tests.
        /// </summary>
        internal static bool CanopyBonePoseDiffers(
            Vector3 restPos, Quaternion restRot, Vector3 restScale,
            Vector3 pos, Quaternion rot, Vector3 scale)
        {
            const float posEpsilon = 1e-4f;
            const float scaleEpsilon = 1e-4f;
            const float rotDotThreshold = 0.99999f;
            if (System.Math.Abs(pos.x - restPos.x) > posEpsilon
                || System.Math.Abs(pos.y - restPos.y) > posEpsilon
                || System.Math.Abs(pos.z - restPos.z) > posEpsilon)
                return true;
            if (System.Math.Abs(scale.x - restScale.x) > scaleEpsilon
                || System.Math.Abs(scale.y - restScale.y) > scaleEpsilon
                || System.Math.Abs(scale.z - restScale.z) > scaleEpsilon)
                return true;
            float dot = restRot.x * rot.x + restRot.y * rot.y + restRot.z * rot.z + restRot.w * rot.w;
            return System.Math.Abs(dot) < rotDotThreshold;
        }

        internal static void ClearAnimationSampleCache()
        {
            animationSampleCache.Clear();
        }

        /// <summary>
        /// How to locate the Animation component on a cloned prefab model.
        /// </summary>
        private enum AnimLookup
        {
            /// <summary>GetComponentInChildren (simplest).</summary>
            Simple,
            /// <summary>Try named transform first, fallback to GetComponentInChildren (used by landing gear).</summary>
            ByTransformName,
            /// <summary>Search all Animation components for one containing the clip, fallback to GetComponentInChildren (used by cargo bays and ModuleDeployablePart, whose own search goes through every
            /// Animation component: a part with two panels can hold each clip in its own).</summary>
            ByClipSearch,
            /// <summary>Try named transform, then search all for clip. Intentionally NO GetComponentInChildren fallback (used by ladders/animation groups).</summary>
            ByTransformThenClipSearch
        }

        /// <summary>
        /// Find the Animation component on a cloned model using the specified lookup strategy.
        /// Returns null if no suitable Animation is found.
        /// </summary>
        private static Animation FindAnimation(
            GameObject clone, string animName, string transformName,
            AnimLookup mode, string label, string partKey, int ordinal = 0)
        {
            Animation anim = null;

            switch (mode)
            {
                case AnimLookup.Simple:
                    anim = clone.GetComponentInChildren<Animation>(true);
                    break;

                case AnimLookup.ByTransformName:
                    if (!string.IsNullOrEmpty(transformName))
                    {
                        Transform trf = FindTransformRecursive(clone.transform, transformName);
                        if (trf != null)
                            anim = trf.GetComponent<Animation>();
                    }
                    if (anim == null)
                        anim = clone.GetComponentInChildren<Animation>(true);
                    break;

                case AnimLookup.ByClipSearch:
                    foreach (var candidate in clone.GetComponentsInChildren<Animation>(true))
                    {
                        if (candidate[animName] != null)
                        {
                            anim = candidate;
                            break;
                        }
                    }
                    if (anim == null)
                        anim = clone.GetComponentInChildren<Animation>(true);
                    break;

                case AnimLookup.ByTransformThenClipSearch:
                    // Try named transform first
                    if (!string.IsNullOrEmpty(transformName))
                    {
                        Transform animRoot = FindTransformRecursive(clone.transform, transformName);
                        if (animRoot != null)
                            anim = animRoot.GetComponent<Animation>();
                        else
                            ParsekLog.Verbose("GhostVisual", $"  {label} '{partKey}': animation root '{transformName}' not found on clone");
                    }
                    // Fallback: search all Animation components for one containing the clip
                    // Intentionally NO GetComponentInChildren fallback — if clip isn't found, return null
                    if (anim == null)
                    {
                        foreach (var candidate in clone.GetComponentsInChildren<Animation>(true))
                        {
                            if (candidate[animName] != null && ordinal-- == 0)
                            {
                                anim = candidate;
                                break;
                            }
                        }
                    }
                    break;
            }

            return anim;
        }

        /// <summary>
        /// Core animation sampling: clones prefab model, finds Animation via the specified strategy,
        /// samples at two time points (or uses 3-snapshot scoring for endpoint detection), and returns
        /// transform deltas between stowed and deployed states.
        /// Returns null if no animation found, no AnimationState, or no deltas produced.
        /// Does NOT handle caching — callers manage their own cache read/write.
        /// When <paramref name="useScoring"/> is true, <paramref name="stowedTime"/> and
        /// <paramref name="deployedTime"/> are ignored — endpoints are determined by scoring
        /// both animation endpoints against the prefab's default transform state.
        /// <paramref name="ordinal"/> picks among several animations holding the clip.
        /// </summary>
        private static List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
            Vector3 dPos, Quaternion dRot, Vector3 dScale)> SampleAnimationStates(
            Part prefab, string animName, string label,
            AnimLookup lookupMode, string lookupTransformName,
            float stowedTime, float deployedTime, bool useScoring, int ordinal = 0)
        {
            string partKey = ProceduralPartCopy.CacheName(prefab);
            Transform modelRoot = FindModelRoot(prefab);
            GameObject tempClone = Object.Instantiate(modelRoot.gameObject);
            List<(string, Vector3, Quaternion, Vector3, Vector3, Quaternion, Vector3)> result = null;

            try
            {
                Animation anim = FindAnimation(tempClone, animName, lookupTransformName,
                    lookupMode, label, partKey, ordinal);
                if (anim == null)
                {
                    ParsekLog.Verbose("GhostVisual", $"  {label} '{partKey}': no Animation component on model clone");
                    return null;
                }

                AnimationState state = anim[animName];
                if (state == null)
                {
                    ParsekLog.Verbose("GhostVisual", $"  {label} '{partKey}': animation '{animName}' not found on clone");
                    return null;
                }

                // S2: the ONE place a real KSP AnimationState is in hand for every deployable
                // family (gear, bays, panels, ladders, drills all route through here), so the clip
                // length is captured once, here, rather than at four call sites. Stored in its own
                // dictionary rather than widened into the existing sample tuple: that tuple's shape
                // is repeated in six signatures and a 7-element -> 8-element change would touch all
                // of them for one float.
                // Written HERE, before the delta-extraction below can bail: a length is a
                // property of the clip, and a clip that produced no usable transform deltas for
                // one family is still the right duration for the family that does resolve. The
                // key is per PART, so a multi-family part is last-write-wins - bounded by the
                // clip clamp, and the family that actually resolves samples last.
                float clipSeconds = GhostPlaybackLogic.ClampDeployableClipSeconds(state.length);
                animationClipLengthCache[partKey] = clipSeconds;
                // Per clip too: a part with several deploy modules reads each clip's own length.
                animationClipLengthCache[ClipLengthKey(partKey, animName)] = clipSeconds;

                var allTransforms = tempClone.GetComponentsInChildren<Transform>(true);

                if (useScoring)
                {
                    // 3-snapshot scoring: capture default state BEFORE setting anim properties
                    // (ordering is critical — captures prefab defaults before any animation influence)
                    var defaultStates = SnapshotTransformStates(allTransforms, tempClone.transform);

                    state.enabled = true;
                    state.speed = 0f;
                    state.weight = 1f;

                    state.normalizedTime = 0f;
                    anim.Play(animName);
                    anim.Sample();
                    var time0States = SnapshotTransformStates(allTransforms, tempClone.transform);

                    state.normalizedTime = 1f;
                    anim.Sample();
                    var time1States = SnapshotTransformStates(allTransforms, tempClone.transform);

                    // Score: which endpoint is closer to the default (= stowed)?
                    float score0 = 0f;
                    float score1 = 0f;
                    foreach (var kv in defaultStates)
                    {
                        if (!time0States.TryGetValue(kv.Key, out var t0) ||
                            !time1States.TryGetValue(kv.Key, out var t1))
                            continue;

                        float rot0 = Quaternion.Angle(kv.Value.rot, t0.rot);
                        float rot1 = Quaternion.Angle(kv.Value.rot, t1.rot);
                        score0 += (t0.pos - kv.Value.pos).sqrMagnitude +
                            (t0.scale - kv.Value.scale).sqrMagnitude + (rot0 * rot0 * 0.0001f);
                        score1 += (t1.pos - kv.Value.pos).sqrMagnitude +
                            (t1.scale - kv.Value.scale).sqrMagnitude + (rot1 * rot1 * 0.0001f);
                    }

                    bool stowedIsTime0 = score0 <= score1;
                    var stowedStates = stowedIsTime0 ? time0States : time1States;
                    float scoredDeployedTime = stowedIsTime0 ? 1f : 0f;

                    // Re-sample at deployed time so transforms hold deployed state
                    state.normalizedTime = scoredDeployedTime;
                    anim.Sample();

                    // Moves only: the robot arm picks its clip by how many transforms each moves.
                    result = CollectTransformDeltas(allTransforms, tempClone.transform, stowedStates, null);

                    if (result.Count == 0)
                    {
                        ParsekLog.Verbose("GhostVisual", $"  {label} '{partKey}': animation '{animName}' produced no transform deltas");
                        result = null;
                    }
                    else
                    {
                        ParsekLog.Verbose("GhostVisual", $"  {label} '{partKey}': sampled {result.Count} animated transforms from '{animName}' " +
                            $"(stowed=time{(stowedIsTime0 ? "0" : "1")})");
                        result = AttachDeployPoseTrack(anim, state, allTransforms, tempClone.transform, result,
                            defaultStates, stowedIsTime0 ? 0f : 1f, scoredDeployedTime, label, partKey);
                    }
                }
                else
                {
                    // Simple 2-point sampling. The pre-animation pose is kept for the clip-shape
                    // pass, which adds transforms the clip moves only in between its ends.
                    var defaultStates = SnapshotTransformStates(allTransforms, tempClone.transform);
                    state.enabled = true;
                    state.speed = 0f;
                    state.normalizedTime = stowedTime;
                    state.weight = 1f;
                    anim.Play(animName);
                    anim.Sample();

                    var stowedStates = SnapshotTransformStates(allTransforms, tempClone.transform);

                    state.normalizedTime = deployedTime;
                    anim.Sample();

                    result = CollectTransformDeltas(allTransforms, tempClone.transform, stowedStates,
                        ClipHoldsCount(label) ? defaultStates : null);
                    if (result.Count == 0 && ClipMayReturn(label))
                        AddMovesThatReturn(anim, state, allTransforms, tempClone.transform, stowedStates,
                            result, stowedTime, deployedTime);

                    if (result.Count == 0)
                    {
                        ParsekLog.Verbose("GhostVisual", $"  {label} '{partKey}': animation '{animName}' produced no transform deltas");
                        result = null;
                    }
                    else
                    {
                        ParsekLog.Verbose("GhostVisual", $"  {label} '{partKey}': sampled {result.Count} animated transforms from '{animName}'");
                        result = AttachDeployPoseTrack(anim, state, allTransforms, tempClone.transform, result,
                            defaultStates, stowedTime, deployedTime, label, partKey);
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(tempClone);
            }

            return result;
        }

        /// <summary>
        /// S7: samples a LOOPING animation clip at <see cref="ConverterLoopPhaseCount"/> evenly
        /// spaced normalized times, keeping every transform the clip actually moves.
        ///
        /// A sibling of <see cref="SampleAnimationStates"/> rather than an extension of it: that
        /// method's whole contract is a stowed/deployed PAIR (it even scores which endpoint is
        /// "stowed"), and a cyclic clip has no such pair — its endpoints coincide. Same temp-clone
        /// mechanics, same DestroyImmediate in a finally.
        ///
        /// A transform is kept when ANY sampled phase differs from phase 0 beyond the same
        /// thresholds <see cref="CollectTransformDeltas"/> uses, so a clip that animates nothing
        /// (or that could not be found) yields null and the part simply has no running loop.
        /// </summary>
        private static List<(string path, ConverterLoopPose[] phases, LoopChannels written)> SampleAnimationLoopStates(
            Part prefab, string animName, string label, out float clipSeconds)
        {
            clipSeconds = GhostPlaybackLogic.ClampDeployableClipSeconds(0f);
            if (prefab == null || string.IsNullOrEmpty(animName)) return null;

            string partKey = ProceduralPartCopy.CacheName(prefab);
            string cacheKey = partKey + "|" + animName;
            if (converterLoopSampleCache.TryGetValue(cacheKey, out var cached))
            {
                clipSeconds = cached.clipSeconds;
                return cached.samples;
            }

            Transform modelRoot = FindModelRoot(prefab);
            if (modelRoot == null)
            {
                converterLoopSampleCache[cacheKey] = (null, clipSeconds);
                return null;
            }

            GameObject tempClone = Object.Instantiate(modelRoot.gameObject);
            List<(string path, ConverterLoopPose[] phases, LoopChannels written)> result = null;
            try
            {
                Animation anim = FindAnimation(tempClone, animName, null,
                    AnimLookup.Simple, label, partKey);
                AnimationState state = anim != null ? anim[animName] : null;
                if (state == null)
                {
                    ParsekLog.Verbose("GhostVisual",
                        $"  {label} '{partKey}': running animation '{animName}' not found on model clone");
                    converterLoopSampleCache[cacheKey] = (null, clipSeconds);
                    return null;
                }

                clipSeconds = GhostPlaybackLogic.ClampDeployableClipSeconds(state.length);

                var allTransforms = tempClone.GetComponentsInChildren<Transform>(true);
                state.enabled = true;
                state.speed = 0f;
                state.weight = 1f;
                anim.Play(animName);

                // Phase i is sampled at i/N, NOT i/(N-1): the clip is cyclic, so normalized time 1
                // is the same pose as 0 and including both would spend a phase slot on a duplicate
                // and stall the loop for one interval. The drive wraps from the last phase back to
                // phase 0.
                var perPhase = new Dictionary<string, (Vector3 pos, Quaternion rot, Vector3 scale)>[ConverterLoopPhaseCount];
                for (int phase = 0; phase < ConverterLoopPhaseCount; phase++)
                {
                    state.normalizedTime = (float)phase / ConverterLoopPhaseCount;
                    anim.Sample();
                    perPhase[phase] = SnapshotTransformStates(allTransforms, tempClone.transform);
                }

                // The clip also writes a value it holds all the way round: moved aside, only that comes back.
                for (int i = 0; i < allTransforms.Length; i++)
                {
                    allTransforms[i].localPosition += Vector3.one;
                    allTransforms[i].localRotation *= Quaternion.Euler(40f, 50f, 60f);
                    allTransforms[i].localScale += Vector3.one;
                }
                state.normalizedTime = (float)(ConverterLoopPhaseCount - 1) / ConverterLoopPhaseCount;
                anim.Sample();
                var again = SnapshotTransformStates(allTransforms, tempClone.transform);

                result = new List<(string, ConverterLoopPose[], LoopChannels)>();
                foreach (var kv in perPhase[0])
                {
                    string path = kv.Key;
                    var poses = new ConverterLoopPose[ConverterLoopPhaseCount];
                    bool moves = false;
                    bool complete = true;

                    for (int phase = 0; phase < ConverterLoopPhaseCount; phase++)
                    {
                        if (!perPhase[phase].TryGetValue(path, out var s)) { complete = false; break; }
                        poses[phase] = new ConverterLoopPose { pos = s.pos, rot = s.rot, scale = s.scale };

                        if (!moves && phase > 0)
                        {
                            moves = (s.pos - kv.Value.pos).sqrMagnitude > 0.0001f
                                || Quaternion.Angle(s.rot, kv.Value.rot) > 0.01f
                                || (s.scale - kv.Value.scale).sqrMagnitude > 0.0001f;
                        }
                    }

                    if (complete && moves)
                        result.Add((path, poses, WrittenChannels(poses,
                            new ConverterLoopPose { pos = again[path].pos, rot = again[path].rot, scale = again[path].scale })));
                }

                if (result.Count == 0)
                {
                    ParsekLog.Verbose("GhostVisual",
                        $"  {label} '{partKey}': running animation '{animName}' moves nothing over {ConverterLoopPhaseCount} phases");
                    result = null;
                }
                else
                {
                    ParsekLog.Verbose("GhostVisual",
                        $"  {label} '{partKey}': sampled {result.Count} looping transform(s) from '{animName}' " +
                        $"over {ConverterLoopPhaseCount} phases (clip={clipSeconds.ToString("F2", CultureInfo.InvariantCulture)}s)");
                }
            }
            finally
            {
                Object.DestroyImmediate(tempClone);
            }

            converterLoopSampleCache[cacheKey] = (result, clipSeconds);
            return result;
        }

        /// <summary>Pure: the channels that change over the phases, and those that came back to the last
        /// phase after the transform was moved aside and the clip sampled <paramref name="again"/>.</summary>
        internal static LoopChannels WrittenChannels(ConverterLoopPose[] phases, ConverterLoopPose again)
        {
            LoopChannels written = ~MovedChannels(phases[phases.Length - 1], again) & AllChannels;
            foreach (ConverterLoopPose phase in phases) written |= MovedChannels(phases[0], phase);
            return written;
        }

        private const LoopChannels AllChannels = LoopChannels.Position | LoopChannels.Rotation | LoopChannels.Scale;

        /// <summary>Pure: where two poses differ, by more than 0.01 mm, 0.01 degrees or 0.00001 of scale.</summary>
        internal static LoopChannels MovedChannels(ConverterLoopPose a, ConverterLoopPose b)
        {
            var moved = LoopChannels.None;
            if ((a.pos - b.pos).magnitude > 1e-5f) moved |= LoopChannels.Position;
            if (Quaternion.Angle(a.rot, b.rot) > 0.01f) moved |= LoopChannels.Rotation;
            if ((a.scale - b.scale).magnitude > 1e-5f) moved |= LoopChannels.Scale;
            return moved;
        }

        /// <summary>
        /// S7: builds one part's running loop from its ModuleAnimationGroup
        /// <c>activeAnimationName</c>.
        ///
        /// Stock ground truth, read off the shipped configs: RadialDrill pairs
        /// <c>Drill_Deploy</c> with <c>Drill_Running</c>, MiniDrill pairs <c>Deploy</c> with
        /// <c>Drill</c>, and the large ISRU and the orbital scanner have an EMPTY
        /// <c>deployAnimationName</c> with only a running one (<c>ProcessorLarge_running</c> /
        /// <c>miniscanner</c>). That last shape is why this reads <c>activeAnimationName</c>
        /// DIRECTLY instead of going through <c>TryGetAnimationGroupDeployAnimation</c>, which
        /// requires a non-empty deploy name and would have skipped them.
        /// </summary>
        private static ConverterLoopGhostInfo TryBuildConverterLoopInfo(
            Part prefab, PartModule module, uint persistentId, string partName,
            Transform modelNodeTransform)
        {
            if (!TryGetModuleStringField(module, "activeAnimationName", out string activeAnim))
                return null;
            if (string.IsNullOrEmpty(activeAnim))
                return null;

            var samples = SampleAnimationLoopStates(
                prefab, activeAnim, "ConverterLoop", out float clipSeconds);
            if (samples == null || samples.Count == 0)
                return null;

            var resolved = new List<ConverterLoopTransformState>();
            for (int i = 0; i < samples.Count; i++)
            {
                Transform ghostT = FindTransformByPath(modelNodeTransform, samples[i].path);
                if (ghostT == null) continue;
                resolved.Add(new ConverterLoopTransformState
                {
                    t = ghostT,
                    phases = samples[i].phases,
                    written = samples[i].written,
                });
            }

            if (resolved.Count == 0)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"converter-loop-unresolved-{partName}",
                    $"    ConverterLoop '{partName}' pid={persistentId}: none of {samples.Count} looping " +
                    $"transform(s) from '{activeAnim}' resolved onto the ghost", 60.0);
                return null;
            }

            return new ConverterLoopGhostInfo
            {
                partPersistentId = persistentId,
                transforms = resolved,
                clipLengthSeconds = clipSeconds
            };
        }

        /// <summary>
        /// The sampled clip length for a part, or the default when the part's animation was never
        /// sampled (surface-deployable families synthesise their poses without an Animation
        /// component, so they legitimately have none).
        /// </summary>
        internal static float ResolveDeployableClipSeconds(string partKey)
        {
            if (!string.IsNullOrEmpty(partKey)
                && animationClipLengthCache.TryGetValue(partKey, out float seconds))
            {
                return seconds;
            }
            return GhostPlaybackLogic.DefaultDeployableClipSeconds;
        }

        private static List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
            Vector3 dPos, Quaternion dRot, Vector3 dScale)> SampleGearStates(
            Part prefab, string animationStateName, string animationTrfName, float deployedPosition)
        {
            string key = ProceduralPartCopy.CacheName(prefab);
            if (animationSampleCache.TryGetValue(key, out var cached))
                return cached;

            if (string.IsNullOrEmpty(animationStateName))
            {
                ParsekLog.Verbose("GhostVisual", $"  Gear '{key}': no animationStateName — skipping animation sampling");
                animationSampleCache[key] = null;
                return null;
            }

            // Most gear: deployedPosition=1 → stowed=0, deployed=1
            // Rover wheel: deployedPosition=0 → stowed=1, deployed=0
            float stowedTime = deployedPosition >= 0.5f ? 0f : 1f;
            float deployedTime = deployedPosition >= 0.5f ? 1f : 0f;

            var result = SampleAnimationStates(prefab, animationStateName, "Gear",
                AnimLookup.ByTransformName, animationTrfName, stowedTime, deployedTime, false);
            animationSampleCache[key] = result;
            return result;
        }

        private static bool TryGetRetractableLadderAnimation(
            Part prefab, out string animationName, out string animationRootName)
        {
            animationName = null;
            animationRootName = null;
            if (prefab == null) return false;

            ConfigNode partConfig = prefab.partInfo?.partConfig;
            if (partConfig == null) return false;

            ConfigNode ladderModule = FindModuleNode(partConfig, "RetractableLadder");
            if (ladderModule == null) return false;

            animationName = ladderModule.GetValue("ladderRetractAnimationName");
            animationRootName = ladderModule.GetValue("ladderAnimationRootName");
            return !string.IsNullOrEmpty(animationName);
        }

        private static bool TryGetAnimationGroupDeployAnimation(
            Part prefab, out string animationName)
        {
            animationName = null;
            if (prefab == null) return false;

            ConfigNode partConfig = prefab.partInfo?.partConfig;
            if (partConfig == null) return false;

            ConfigNode animationGroupModule = FindModuleNode(partConfig, "ModuleAnimationGroup");
            if (animationGroupModule == null) return false;

            animationName = animationGroupModule.GetValue("deployAnimationName");
            return !string.IsNullOrEmpty(animationName);
        }

        internal static bool TryGetStandaloneAnimateGenericDeployAnimation(
            Part prefab, bool hasCargoBay, out string animationName)
        {
            animationName = null;
            if (prefab == null || prefab.Modules == null) return false;

            // Skip modules already handled by dedicated visual paths.
            if (prefab.FindModuleImplementing<ModuleDeployablePart>() != null) return false;
            if (prefab.FindModuleImplementing<ModuleWheels.ModuleWheelDeployment>() != null) return false;
            if (hasCargoBay) return false;
            // The recorder writes no event for an animation beside a control surface
            // (FlightRecorder.HasDedicatedAnimateHandler), so the part's deploy events are the
            // surface's: SXT's folding wing must not fold when its flap goes down.
            if (prefab.FindModuleImplementing<ModuleControlSurface>() != null
                || prefab.FindModuleImplementing<ModuleAeroSurface>() != null) return false;

            bool hasAnimationGroup = false;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null) continue;
                if (string.Equals(module.moduleName, "RetractableLadder", System.StringComparison.Ordinal))
                    return false;
                if (string.Equals(module.moduleName, "ModuleAnimationGroup", System.StringComparison.Ordinal))
                    hasAnimationGroup = true;
            }
            if (hasAnimationGroup) return false;

            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                ModuleAnimateGeneric animateModule = prefab.Modules[m] as ModuleAnimateGeneric;
                if (animateModule == null) continue;
                if (string.IsNullOrEmpty(animateModule.animationName)) continue;

                animationName = animateModule.animationName;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Where stock <c>RetractableLadder</c> holds its clip in each rest state (decompiled
        /// KSP 1.12.5 FSM): <c>st_retracted</c> sets <c>normalizedTime = 1</c> and
        /// <c>st_extended</c> sets <c>normalizedTime = 0</c>; extending plays the clip at
        /// speed -1, retracting at +1. The model's rest pose is the EXTENDED one, so the
        /// endpoint scoring <see cref="SampleLadderStates"/> uses (the end closer to the rest
        /// pose is stowed) picks the wrong end for this module and every ladder ghost spawned
        /// deployed (todo GHOST-LADDER-SPAWNS-DEPLOYED).
        /// </summary>
        internal const float RetractableLadderRetractedNormalizedTime = 1f;
        internal const float RetractableLadderExtendedNormalizedTime = 0f;

        /// <summary>
        /// Samples a stock <c>RetractableLadder</c> clip at stock's own rest-state times
        /// (stowed = retracted, deployed = extended) instead of scoring the endpoints.
        /// </summary>
        private static List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
            Vector3 dPos, Quaternion dRot, Vector3 dScale)> SampleRetractableLadderStates(
            Part prefab, string animationName, string animationRootName)
        {
            string partKey = ProceduralPartCopy.CacheName(prefab);
            string cacheKey = partKey + "|retractableLadder|" + (animationName ?? string.Empty)
                + "|" + (animationRootName ?? string.Empty);
            if (animationSampleCache.TryGetValue(cacheKey, out var cached))
                return cached;

            if (string.IsNullOrEmpty(animationName))
            {
                ParsekLog.Verbose("GhostVisual", $"  Ladder '{partKey}': no ladderRetractAnimationName - skipping animation sampling");
                animationSampleCache[cacheKey] = null;
                return null;
            }

            var result = SampleAnimationStates(prefab, animationName, "Ladder",
                AnimLookup.ByTransformThenClipSearch, animationRootName,
                RetractableLadderRetractedNormalizedTime, RetractableLadderExtendedNormalizedTime,
                useScoring: false);
            if (result != null)
                ParsekLog.Verbose("GhostVisual",
                    $"  Ladder '{partKey}': RetractableLadder poses from stock rest states " +
                    $"(stowed=retracted normalizedTime={RetractableLadderRetractedNormalizedTime:0}, " +
                    $"deployed=extended normalizedTime={RetractableLadderExtendedNormalizedTime:0})");
            animationSampleCache[cacheKey] = result;
            return result;
        }

        /// <summary>
        /// Where stock <c>ModuleAnimateGeneric</c> holds its clip (decompiled KSP 1.12.5):
        /// <c>OnStart</c> sets <c>normalizedTime = animTime</c>, a persisted field that starts
        /// at 0, and the recorder and snapshot baseline read <c>animTime</c> near 0 as
        /// retracted and near 1 as deployed (<c>FlightRecorder.ClassifyLadderState</c>). The
        /// module has no invert flag (<c>revClampDirection</c> only reverses a deploy-limit
        /// slider). So the stowed pose is clip time 0 and the deployed pose clip time 1, never
        /// the endpoint scoring, which calls a part authored in its deployed pose (an
        /// inflatable) stowed at time 1 (todo GHOST-INFLATABLE-SPAWNS-INFLATED).
        /// </summary>
        internal const float AnimateGenericStowedNormalizedTime = 0f;
        internal const float AnimateGenericDeployedNormalizedTime = 1f;

        /// <summary>
        /// Samples a standalone <c>ModuleAnimateGeneric</c> deploy clip at stock's animTime
        /// endpoints (stowed 0, deployed 1, or the saved deploy limit's <paramref name="stop"/>)
        /// instead of scoring them.
        /// </summary>
        private static List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
            Vector3 dPos, Quaternion dRot, Vector3 dScale)> SampleStandaloneAnimateGenericStates(
            Part prefab, string animationName, float? stop)
        {
            string partKey = ProceduralPartCopy.CacheName(prefab);
            float deployedTime = stop ?? AnimateGenericDeployedNormalizedTime;
            string cacheKey = partKey + "|animateGeneric|" + (animationName ?? string.Empty)
                + (stop.HasValue ? "|stop=" + stop.Value.ToString("R", CultureInfo.InvariantCulture) : string.Empty);
            if (animationSampleCache.TryGetValue(cacheKey, out var cached))
                return cached;

            if (string.IsNullOrEmpty(animationName))
            {
                animationSampleCache[cacheKey] = null;
                return null;
            }

            var result = SampleAnimationStates(prefab, animationName, "AnimateGeneric",
                AnimLookup.ByTransformThenClipSearch, null,
                AnimateGenericStowedNormalizedTime, deployedTime,
                useScoring: false);
            if (result != null)
                ParsekLog.Verbose("GhostVisual",
                    $"  AnimateGeneric '{partKey}': poses from stock animTime endpoints " +
                    $"(stowed=animTime {AnimateGenericStowedNormalizedTime:0}, " +
                    $"deployed=animTime {deployedTime.ToString("0.##", CultureInfo.InvariantCulture)})");
            animationSampleCache[cacheKey] = result;
            return result;
        }

        /// <summary>The deploy-limit stop of the prefab module that plays <paramref name="animationName"/>,
        /// by the limit saved in <paramref name="partNode"/>; null when its clip runs to the end.</summary>
        private static float? AnimateGenericStop(Part prefab, ConfigNode partNode, string animationName)
        {
            System.Func<int, ConfigNode, float?> stops = PartStateSeeder.AnimateGenericStops(prefab);
            ConfigNode[] saved = stops != null ? partNode?.GetNodes("MODULE") : null;
            if (saved == null) return null;
            for (int i = 0; i < prefab.Modules.Count && i < saved.Length; i++)
                if (prefab.Modules[i] is ModuleAnimateGeneric g && g.animationName == animationName) return stops(i, saved[i]);
            return null;
        }

        /// <summary>A mod module's clip (<see cref="ModPartModuleTable"/>) at the two ends its table row names.</summary>
        private static List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
            Vector3 dPos, Quaternion dRot, Vector3 dScale)> SampleModPartClipStates(
            Part prefab, string animationName, float stowedTime, float deployedTime)
        {
            if (string.IsNullOrEmpty(animationName)) return null;
            string partKey = ProceduralPartCopy.CacheName(prefab);
            string cacheKey = partKey + "|modPart|" + animationName;
            if (animationSampleCache.TryGetValue(cacheKey, out var cached))
                return cached;

            var result = SampleAnimationStates(prefab, animationName, "ModPart",
                AnimLookup.ByTransformThenClipSearch, null, stowedTime, deployedTime, useScoring: false);
            if (result != null)
                ParsekLog.Verbose("GhostVisual",
                    $"  ModPart '{partKey}': clip '{animationName}' stowed at {stowedTime:0}, deployed at {deployedTime:0}");
            animationSampleCache[cacheKey] = result;
            return result;
        }

        /// <summary>
        /// A deploy row's clip on this placed part: on every animation of the shapes the part shows
        /// (<see cref="ModPartModuleRow.everyAnimation"/>), and to the part's own opening limit
        /// (<paramref name="deployedTime"/>). <see cref="SampleModPartClipStates"/> for every other row.
        /// </summary>
        private static List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
            Vector3 dPos, Quaternion dRot, Vector3 dScale)> SampleDeployRowStates(
            Part prefab, ConfigNode partNode, ModPartModuleRow row, string animationName, float deployedTime)
        {
            if (!row.everyAnimation || string.IsNullOrEmpty(animationName))
                return SampleModPartClipStates(prefab, animationName, row.StowedTime, row.deployedTime);
            return SampleEveryAnimation(prefab, partNode, animationName, row.StowedTime, deployedTime);
        }

        /// <summary>A clip on every animation of the shown shapes that holds it, as one motion as long as
        /// the longest of them.</summary>
        private static List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
            Vector3 dPos, Quaternion dRot, Vector3 dScale)> SampleEveryAnimation(
            Part prefab, ConfigNode partNode, string animationName, float stowedTime, float deployedTime)
        {
            string partKey = ProceduralPartCopy.CacheName(prefab);
            // Shapes of one part may have clips of one name but not of one length.
            List<KeyValuePair<int, float>> shown = ShownAnimations(prefab, partNode, animationName, out float seconds);
            var all = new SampledDeployPoseList(new List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
                Vector3 dPos, Quaternion dRot, Vector3 dScale)>());
            for (int i = 0; i < shown.Count; i++)
            {
                string key = string.Format(CultureInfo.InvariantCulture,
                    "{0}|everyAnimation|{1}|{2}|{3:R}", partKey, animationName, shown[i].Key, deployedTime);
                if (!animationSampleCache.TryGetValue(key, out var states))
                {
                    states = SampleAnimationStates(prefab, animationName, "ModPart",
                        AnimLookup.ByTransformThenClipSearch, null, stowedTime, deployedTime,
                        useScoring: false, ordinal: shown[i].Key);
                    animationSampleCache[key] = states;
                }
                if (states != null) AddSampledAnimation(all, states, shown[i].Value, seconds);
            }
            ParsekLog.VerboseRateLimited("GhostVisual", $"deploy-every-animation-{partKey}",
                string.Format(CultureInfo.InvariantCulture,
                    "  ModPart '{0}': clip '{1}' on {2} shown animation(s) to {3:F2}, {4:F2}s, {5} transform(s)",
                    partKey, animationName, shown.Count, deployedTime, seconds, all.Count), 60.0);
            if (all.Count == 0) return null;
            // The builders read a clip's length from these two keys.
            animationClipLengthCache[partKey] = seconds;
            animationClipLengthCache[ClipLengthKey(partKey, animationName)] = seconds;
            return all;
        }

        /// <summary>The model's animations that hold the clip, by their order among those and with the
        /// clip's length on each, less the ones inside a shape the part's mesh switches hide; and the
        /// longest one's length.</summary>
        private static List<KeyValuePair<int, float>> ShownAnimations(
            Part prefab, ConfigNode partNode, string animationName, out float seconds)
        {
            seconds = 0f;
            var shown = new List<KeyValuePair<int, float>>();
            Transform modelRoot = FindModelRoot(prefab);
            HashSet<Transform> hidden = SwitchedOffObjects(prefab.partInfo?.partConfig, partNode, modelRoot);
            int ordinal = 0;
            foreach (Animation candidate in modelRoot.GetComponentsInChildren<Animation>(true))
            {
                if (candidate[animationName] == null) continue;
                bool off = false;
                for (Transform t = candidate.transform; !off && hidden != null && t != null && t != modelRoot; t = t.parent)
                    off = hidden.Contains(t);
                if (!off)
                {
                    float length = candidate[animationName].length;
                    shown.Add(new KeyValuePair<int, float>(ordinal, length));
                    seconds = Mathf.Max(seconds, length);
                }
                ordinal++;
            }
            return shown;
        }

        private static List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
            Vector3 dPos, Quaternion dRot, Vector3 dScale)> SampleLadderStates(
            Part prefab, string animationName, string animationRootName)
        {
            string partKey = ProceduralPartCopy.CacheName(prefab);
            string cacheKey = partKey + "|" + (animationName ?? string.Empty) + "|" + (animationRootName ?? string.Empty);
            if (animationSampleCache.TryGetValue(cacheKey, out var cached))
                return cached;

            if (string.IsNullOrEmpty(animationName))
            {
                ParsekLog.Verbose("GhostVisual", $"  Ladder '{partKey}': no ladderRetractAnimationName — skipping animation sampling");
                animationSampleCache[cacheKey] = null;
                return null;
            }

            var result = SampleAnimationStates(prefab, animationName, "Ladder",
                AnimLookup.ByTransformThenClipSearch, animationRootName, 0f, 0f, useScoring: true);
            animationSampleCache[cacheKey] = result;
            return result;
        }

        private static List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
            Vector3 dPos, Quaternion dRot, Vector3 dScale)> SampleCargoBayStates(
            Part prefab, string animationName, float closedPosition, float? deployLimitStop)
        {
            string partKey = ProceduralPartCopy.CacheName(prefab);
            // A deploy-limited instance samples a different open pose from the same part at
            // full deploy, so its cache key carries the stop. '#' never appears in a part
            // name, and the ladder's compound keys use '|', so no collision either way.
            string key = deployLimitStop.HasValue
                ? partKey + "#cargoStop=" + deployLimitStop.Value.ToString("R", CultureInfo.InvariantCulture)
                : partKey;
            if (animationSampleCache.TryGetValue(key, out var cached))
                return cached;

            if (string.IsNullOrEmpty(animationName))
            {
                ParsekLog.Verbose("GhostVisual", $"  CargoBay '{partKey}': no animationName - skipping animation sampling");
                animationSampleCache[key] = null;
                return null;
            }

            // Animation endpoints from closedPosition; a deploy-limited bay's open pose is
            // sampled at its limit stop, where the real doors stopped.
            if (!TryResolveCargoBaySampleTimes(closedPosition, deployLimitStop,
                    out float closedTime, out float openTime))
            {
                ParsekLog.Verbose("GhostVisual", $"  CargoBay '{partKey}': non-standard closedPosition={closedPosition} - skipping");
                animationSampleCache[key] = null;
                return null;
            }
            if (deployLimitStop.HasValue)
            {
                ParsekLog.Verbose("GhostVisual",
                    $"  CargoBay '{partKey}': deploy-limited open pose sampled at animTime=" +
                    openTime.ToString("F3", CultureInfo.InvariantCulture) +
                    " closedTime=" + closedTime.ToString("F0", CultureInfo.InvariantCulture));
            }

            var result = SampleAnimationStates(prefab, animationName, "CargoBay",
                AnimLookup.ByClipSearch, null, closedTime, openTime, false);
            animationSampleCache[key] = result;
            return result;
        }

        private static List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
            Vector3 dPos, Quaternion dRot, Vector3 dScale)> SampleDeployableStates(
            Part prefab, ModuleDeployablePart deployable)
        {
            string key = ProceduralPartCopy.CacheName(prefab);
            if (animationSampleCache.TryGetValue(key, out var cached))
                return cached;

            string animName = deployable.animationName;
            // THE SAME predicate the recorder screens with, so "the recorder does not seed it"
            // and "the builder samples no pose for it" cannot drift apart.
            if (PartStateSeeder.DeployableHasNoPoseAnimation(animName))
            {
                ParsekLog.Verbose("GhostVisual", $"  Deployable '{key}': no animationName — skipping animation sampling");
                animationSampleCache[key] = null;
                return null;
            }

            var result = SampleAnimationStates(prefab, animName, "Deployable",
                AnimLookup.ByClipSearch, null, 0f, 1f, false);
            animationSampleCache[key] = result;
            return result;
        }

        private static string GetTransformPath(Transform t, Transform root)
        {
            var parts = new List<string>();
            Transform cur = t;
            while (cur != null && cur != root)
            {
                parts.Add(cur.name);
                cur = cur.parent;
            }
            parts.Reverse();
            return string.Join(PathSep.ToString(), parts);
        }

        /// <summary>
        /// For each path in hierarchy (depth-first) order, true when it is the first transform
        /// with that path. Two sibling transforms can share a name (ReStock's
        /// mk2LanderCabin.v2 has two CommonHatchRound); a path-keyed pose then stands for the
        /// FIRST of them, which is the one Unity's clip binding and
        /// <see cref="FindTransformByPath"/> resolve, so every later duplicate is skipped
        /// rather than overwriting it or being compared against it.
        /// </summary>
        internal static bool[] MarkFirstPathOccurrences(IList<string> paths)
        {
            var first = new bool[paths.Count];
            var seen = new HashSet<string>();
            for (int i = 0; i < paths.Count; i++)
                first[i] = paths[i] != null && seen.Add(paths[i]);
            return first;
        }

        private static string[] GetTransformPaths(Transform[] allTransforms, Transform root)
        {
            var paths = new string[allTransforms.Length];
            for (int i = 0; i < allTransforms.Length; i++)
                paths[i] = GetTransformPath(allTransforms[i], root);
            return paths;
        }

        /// <summary>
        /// Snapshot local position, rotation and scale of every transform in
        /// <paramref name="allTransforms"/> into a dictionary keyed by the
        /// PathSep-separated path relative to <paramref name="root"/>. A path shared by several
        /// transforms keeps the first one (<see cref="MarkFirstPathOccurrences"/>).
        /// </summary>
        private static Dictionary<string, (Vector3 pos, Quaternion rot, Vector3 scale)> SnapshotTransformStates(
            Transform[] allTransforms, Transform root)
        {
            var states = new Dictionary<string, (Vector3 pos, Quaternion rot, Vector3 scale)>();
            string[] paths = GetTransformPaths(allTransforms, root);
            bool[] first = MarkFirstPathOccurrences(paths);
            for (int i = 0; i < allTransforms.Length; i++)
            {
                if (!first[i]) continue;
                states[paths[i]] = (allTransforms[i].localPosition, allTransforms[i].localRotation, allTransforms[i].localScale);
            }
            return states;
        }

        /// <summary>
        /// Pure: whether a clip's held transforms count for this family of clips. Not for a wheel's:
        /// the wheel modules write the suspension, steering and wheel transforms of a lowered gear
        /// themselves every frame, so what its clip holds there is not where they stand.
        /// </summary>
        internal static bool ClipHoldsCount(string label)
        {
            return !string.Equals(label, "Gear", System.StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure: whether a clip that ends where it began is still this family's motion. A mod's
        /// module names its clip, so there is no other it could be (Tundra's Falcon 9 interstage
        /// pushes its rams out and draws them back); for the stock families "moves nothing from end
        /// to end" stays the sign of a clip that is no deploy.
        /// </summary>
        internal static bool ClipMayReturn(string label)
            => string.Equals(label, "ModPart", System.StringComparison.Ordinal);

        /// <summary>
        /// Adds each transform a clip moves in between and brings back, at the clip's own end pose;
        /// <see cref="AttachDeployPoseTrack"/> then gives it the shape of the move. Leaves the clip
        /// sampled at the deployed end, as it found it.
        /// </summary>
        private static void AddMovesThatReturn(
            Animation anim, AnimationState state, Transform[] allTransforms, Transform root,
            Dictionary<string, (Vector3 pos, Quaternion rot, Vector3 scale)> stowedStates,
            List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
                Vector3 dPos, Quaternion dRot, Vector3 dScale)> result,
            float stowedTime, float deployedTime)
        {
            const int steps = 32;
            var moving = new HashSet<string>();
            for (int k = 1; k < steps; k++)
            {
                state.normalizedTime = stowedTime + (deployedTime - stowedTime) * k / steps;
                anim.Sample();
                foreach (var moved in CollectTransformDeltas(allTransforms, root, stowedStates, null))
                    moving.Add(moved.path);
            }
            state.normalizedTime = deployedTime;
            anim.Sample();
            foreach (var end in SnapshotTransformStates(allTransforms, root))
                if (moving.Contains(end.Key))
                    result.Add((end.Key, end.Value.pos, end.Value.rot, end.Value.scale,
                        end.Value.pos, end.Value.rot, end.Value.scale));
        }

        /// <summary>
        /// Compare current transform states against a previously captured snapshot and
        /// return a list of (path, stowed, deployed) tuples for transforms that changed
        /// beyond the threshold.  Thresholds: pos sqrMag > 0.0001, rot angle > 0.01,
        /// scale sqrMag > 0.0001.
        /// With <paramref name="restStates"/> (the pose before the clip played), a clip that moves
        /// something also yields every transform it HOLDS off that pose at both ends: the real part
        /// stands where its clip puts it, not where the prefab was exported.
        /// </summary>
        private static List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
            Vector3 dPos, Quaternion dRot, Vector3 dScale)> CollectTransformDeltas(
            Transform[] allTransforms, Transform root,
            Dictionary<string, (Vector3 pos, Quaternion rot, Vector3 scale)> stowedStates,
            Dictionary<string, (Vector3 pos, Quaternion rot, Vector3 scale)> restStates)
        {
            List<int> held = restStates != null ? new List<int>() : null;
            var result = new List<(string, Vector3, Quaternion, Vector3, Vector3, Quaternion, Vector3)>();
            string[] paths = GetTransformPaths(allTransforms, root);
            bool[] first = MarkFirstPathOccurrences(paths);
            int duplicates = 0;
            int scaledParentKept = 0;
            for (int i = 0; i < allTransforms.Length; i++)
            {
                if (!first[i])
                {
                    duplicates++;
                    continue;
                }
                string path = paths[i];
                if (!stowedStates.TryGetValue(path, out var stowed))
                    continue;

                Vector3 dPos = allTransforms[i].localPosition;
                Quaternion dRot = allTransforms[i].localRotation;
                Vector3 dScale = allTransforms[i].localScale;

                float posDelta = (dPos - stowed.pos).sqrMagnitude;
                float rotDelta = Quaternion.Angle(dRot, stowed.rot);
                float scaleDelta = (dScale - stowed.scale).sqrMagnitude;
                // The same move measured in the clone root's frame: a local offset is scaled by
                // every ancestor, and an exporter that bakes a 100x scale into a parent (ReStock's
                // commDish 'Dish') turns a 5 mm local step into a 0.5 m world move.
                float rootPosDelta = posDelta > PoseDeltaPositionSqrThreshold
                    ? posDelta
                    : RootFramePositionDeltaSqr(allTransforms[i], root, dPos - stowed.pos);

                if (IsSampledPoseDelta(posDelta, rootPosDelta, rotDelta, scaleDelta))
                {
                    if (posDelta <= PoseDeltaPositionSqrThreshold && rootPosDelta > PoseDeltaPositionSqrThreshold)
                        scaledParentKept++;
                    result.Add((path, stowed.pos, stowed.rot, stowed.scale, dPos, dRot, dScale));
                }
                else if (held != null && restStates.TryGetValue(path, out var rest)
                    && IsSampledPoseDelta(
                        (dPos - rest.pos).sqrMagnitude,
                        RootFramePositionDeltaSqr(allTransforms[i], root, dPos - rest.pos),
                        Quaternion.Angle(dRot, rest.rot),
                        (dScale - rest.scale).sqrMagnitude))
                {
                    held.Add(i);
                }
            }
            // A clip that moves nothing stays "no transform deltas": its callers read that as
            // "this is not the clip that deploys the part".
            if (result.Count > 0 && held != null && held.Count > 0)
            {
                foreach (int i in held)
                {
                    Transform t = allTransforms[i];
                    // Each end's own pose: a move under the threshold can still pass a lamp through
                    // its cover (KIU's Shenzhou floodlight pushes its LEDs out by 1 mm).
                    var stowed = stowedStates[paths[i]];
                    result.Add((paths[i], stowed.pos, stowed.rot, stowed.scale,
                        t.localPosition, t.localRotation, t.localScale));
                }
                ParsekLog.Verbose("GhostVisual",
                    $"  Pose sampling: kept {held.Count} transform(s) the clip holds off their prefab pose at both ends");
            }
            if (duplicates > 0)
                ParsekLog.Verbose("GhostVisual",
                    $"  Pose sampling: skipped {duplicates} transform(s) whose path repeats an earlier one (first match kept)");
            if (scaledParentKept > 0)
                ParsekLog.Verbose("GhostVisual",
                    $"  Pose sampling: kept {scaledParentKept} transform(s) whose local move is under the threshold but whose move under a scaled parent is not");
            return result;
        }

        /// <summary>Squared position change (local units, or root-frame units) a sampled pose must exceed.</summary>
        internal const float PoseDeltaPositionSqrThreshold = 0.0001f;
        /// <summary>Rotation change in degrees a sampled pose must exceed.</summary>
        internal const float PoseDeltaRotationDegThreshold = 0.01f;
        /// <summary>Squared scale change a sampled pose must exceed.</summary>
        internal const float PoseDeltaScaleSqrThreshold = 0.0001f;

        /// <summary>
        /// Pure: whether a transform's stowed -&gt; deployed change is a sampled pose. A position
        /// move counts when it passes the threshold in the transform's own local units OR in the
        /// clone root's frame (<paramref name="rootPositionDeltaSqr"/>), so a move under an
        /// ancestor scaled by 100 is kept while every move the local test already kept stays kept.
        /// </summary>
        internal static bool IsSampledPoseDelta(
            float localPositionDeltaSqr, float rootPositionDeltaSqr, float rotationDeltaDeg, float scaleDeltaSqr)
        {
            return localPositionDeltaSqr > PoseDeltaPositionSqrThreshold
                || rootPositionDeltaSqr > PoseDeltaPositionSqrThreshold
                || rotationDeltaDeg > PoseDeltaRotationDegThreshold
                || scaleDeltaSqr > PoseDeltaScaleSqrThreshold;
        }

        /// <summary>
        /// The squared length of a local position change expressed in <paramref name="root"/>'s
        /// frame: through the parent's current local-to-world matrix, back through the root's.
        /// The parent's current pose is the deployed one; rotation does not change a length, so
        /// only the scales on the chain matter.
        /// </summary>
        private static float RootFramePositionDeltaSqr(Transform t, Transform root, Vector3 localDelta)
        {
            Transform parent = t.parent;
            if (parent == null || root == null) return localDelta.sqrMagnitude;
            return root.InverseTransformVector(parent.TransformVector(localDelta)).sqrMagnitude;
        }
    }
}
