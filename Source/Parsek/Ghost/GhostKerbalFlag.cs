using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The flag a ghost kerbal is planting. Stock puts the real flag there as he begins
    /// (<c>KerbalEVA.flagPlant_OnEnter</c>, <c>FlagSite.CreateFlag</c>) and lets it grow out of his hands;
    /// the recorded flag, a real vessel, is planted by the replay only once it was named. Until then this
    /// draws its meshes, with stock's own clip, on the very spot.
    /// </summary>
    internal sealed class GhostKerbalFlag
    {
        private readonly GhostKerbalRig rig;
        private GameObject root;
        private Animation player;
        private AnimationState state;
        private Renderer cloth;
        private float visibleAfter;
        private bool tried;
        private int judged = -1, painted = -1;
        private bool draws;

        internal GhostKerbalFlag(GhostKerbalRig rig) => this.rig = rig;

        /// <summary>The flag on its way at a UT, by its place in <paramref name="flags"/>, and how long ago
        /// the kerbal began with it; -1 with none. Pure.</summary>
        internal static int At(KerbalMotionTimeline timeline, List<FlagEvent> flags, double ut, out double seconds)
        {
            seconds = 0.0;
            if (timeline == null || flags == null) return -1;
            int next = 0;
            while (next < flags.Count && flags[next].ut <= ut) next++;
            if (next == flags.Count) return -1;
            double after = next > 0 ? flags[next - 1].ut : double.NegativeInfinity;
            for (int i = timeline.IndexAt(ut); i >= 0; i--)
            {
                KerbalMotionSpan span = timeline.Spans[i];
                if (span.startUT < after) return -1;
                if (span.motion != EvaMotion.PlantFlag) continue;
                // Another planting between here and the flag's moment: this one was given up.
                for (int j = i + 1; j < timeline.Spans.Count && timeline.Spans[j].startUT < flags[next].ut; j++)
                    if (timeline.Spans[j].motion == EvaMotion.PlantFlag) return -1;
                seconds = ut - span.phaseUT;
                return next;
            }
            return -1;
        }

        internal void Apply(KerbalMotionTimeline timeline, List<FlagEvent> flags, double ut, Func<FlagEvent, bool> wouldPlant)
        {
            int at = At(timeline, flags, ut, out double seconds);
            // Asked once for each planting: the flag of an earlier pass may stand there, or the player took it away.
            if (at != judged)
            {
                judged = at;
                draws = at >= 0 && wouldPlant(flags[at]);
            }
            CelestialBody body = draws ? FlightGlobals.GetBodyByName(flags[at].bodyName) : null;
            if (body != null && !tried) { tried = true; Build(); }
            bool visible = body != null && root != null && seconds >= visibleAfter;
            if (root == null) return;
            if (root.activeSelf != visible) root.SetActive(visible);
            if (!visible) return;

            FlagEvent flag = flags[at];
            if (painted != at) { painted = at; Paint(flag.flagURL); }
            root.transform.SetPositionAndRotation(
                body.GetWorldSurfacePosition(flag.latitude, flag.longitude, flag.altitude),
                body.bodyTransform.rotation * new Quaternion(flag.rotX, flag.rotY, flag.rotZ, flag.rotW));
            if (state == null) return;
            state.enabled = true;
            state.time = Mathf.Clamp((float)seconds, 0f, state.length);
            player.Sample();
            state.enabled = false;
        }

        private void Build()
        {
            Part prefab = PartLoader.getPartInfoByName("flag")?.partPrefab;
            FlagSite site = prefab != null ? prefab.FindModuleImplementing<FlagSite>() : null;
            if (site == null || site.animationRoot == null || site.flagDeployAnimation == null)
            {
                ParsekLog.Verbose(GhostKerbalRig.Tag, $"Kerbal prop not drawn: Flag pid={rig.partPid} (site={site != null})");
                return;
            }
            var copies = new Dictionary<Transform, Transform>();
            Transform copy = GhostKerbalProps.CopyMeshes(prefab.transform, rig.transform, copies, out int meshes);
            // The pole and the cloth hang on bones.
            foreach (SkinnedMeshRenderer skin in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (skin.sharedMesh == null || !copies.TryGetValue(skin.transform, out Transform holder)) continue;
                var drawn = holder.gameObject.AddComponent<SkinnedMeshRenderer>();
                Transform[] bones = skin.bones;
                for (int i = 0; i < bones.Length; i++) bones[i] = Copied(copies, bones[i]);
                drawn.sharedMesh = skin.sharedMesh;
                drawn.bones = bones;
                drawn.rootBone = Copied(copies, skin.rootBone);
                drawn.localBounds = skin.localBounds;
                drawn.sharedMaterials = skin.sharedMaterials;
                drawn.updateWhenOffscreen = true;
                // The clip switches the cloth on.
                drawn.enabled = skin.enabled;
                meshes++;
            }
            foreach (PartModule module in prefab.Modules)
                if (module is FlagDecal decal && cloth == null)
                    cloth = GhostKerbalRig.FindBelow(copy, decal.textureQuadName)?.GetComponent<Renderer>();
            root = copy.gameObject;
            root.name = "plantedFlag";
            visibleAfter = site.deployVisibilityDelay;

            player = copies[site.animationRoot.transform].gameObject.AddComponent<Animation>();
            player.playAutomatically = false;
            player.cullingType = AnimationCullingType.AlwaysAnimate;
            player.AddClip(site.flagDeployAnimation, "plant");
            state = player["plant"];
            state.speed = 0f;
            state.wrapMode = WrapMode.ClampForever;
            state.weight = 1f;
            ParsekLog.Verbose(GhostKerbalRig.Tag,
                $"Kerbal prop built: Flag pid={rig.partPid} meshes={meshes} cloth={(cloth != null)} clip={state.length:F2}");
        }

        private void Paint(string flagUrl)
        {
            Texture2D texture = string.IsNullOrEmpty(flagUrl) || cloth == null
                ? null : GameDatabase.Instance.GetTexture(flagUrl, false);
            if (texture == null || cloth.sharedMaterial == null) return;
            Material own = GhostAssetOwner.CopyMaterial(cloth.sharedMaterial, cloth);
            own.mainTexture = texture;
            cloth.sharedMaterial = own;
        }

        private static Transform Copied(Dictionary<Transform, Transform> copies, Transform source)
            => source != null && copies.TryGetValue(source, out Transform copy) ? copy : null;
    }
}
