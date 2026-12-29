using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// One lamp a stock <c>ModuleAnimateGeneric</c> clip fades (curves of the light's intensity or
    /// range, no <c>ModuleLight</c>): Lithobrake Exploration Technologies' two octagonal bays and its
    /// lander cockpit. The ghost's copy follows the events of the module that plays the clip.
    /// </summary>
    internal struct DeployClipLamp
    {
        public Light light;
        public float stowedIntensity, deployedIntensity;
        public float stowedRange, deployedRange;
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>Pure: a lamp's level at <paramref name="fraction"/> of its clip; the ends are exact.</summary>
        internal static float DeployClipLampLevel(float stowed, float deployed, float fraction)
            => fraction <= 1e-4f ? stowed
                : fraction >= 1f - 1e-4f ? deployed : stowed + (deployed - stowed) * fraction;

        // Light properties are ECalls; NoInlining keeps them out of the methods xUnit calls.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteDeployClipLamps(List<DeployClipLamp> lamps, float fraction)
        {
            for (int i = 0; i < lamps.Count; i++)
            {
                DeployClipLamp lamp = lamps[i];
                if (lamp.light == null) continue;
                lamp.light.intensity = DeployClipLampLevel(lamp.stowedIntensity, lamp.deployedIntensity, fraction);
                lamp.light.range = DeployClipLampLevel(lamp.stowedRange, lamp.deployedRange, fraction);
                lamp.light.enabled = lamp.light.intensity > 0.001f;
            }
        }
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>One light a clip animates: its place among the model's lights and its two ends.</summary>
        private struct AnimatedLightSample
        {
            public int lightIndex;
            public Vector2 stowed, deployed;
        }

        /// <summary>Intensity and range of each light.</summary>
        private static Vector2[] ReadLightLevels(Light[] lights)
        {
            var levels = new Vector2[lights.Length];
            for (int i = 0; i < lights.Length; i++)
                levels[i] = new Vector2(lights[i].intensity, lights[i].range);
            return levels;
        }

        private static void AddAnimatedLights(Vector2[] stowed, Vector2[] deployed, List<AnimatedLightSample> into)
        {
            for (int i = 0; i < stowed.Length; i++)
                if (Math.Abs(stowed[i].x - deployed[i].x) > 0.001f || Math.Abs(stowed[i].y - deployed[i].y) > 0.001f)
                    into.Add(new AnimatedLightSample { lightIndex = i, stowed = stowed[i], deployed = deployed[i] });
        }

        /// <summary>
        /// Gives the ghost the lamps of one <c>ModuleAnimateGeneric</c> clip and joins them to the info
        /// its events move: the clip's own pose info, its module's on a part with several, the bay's when
        /// a cargo bay names the lamp clip as its door (the two Lithobrake bays; the recorder writes
        /// CargoBayOpened for it), else the part's only one. A lamp a <c>ModuleLight</c> already copied
        /// stays that module's. Returns how many were added.
        /// </summary>
        private static int AttachDeployClipLamps(
            Part prefab, List<AnimatedLightSample> samples, string animationName,
            DeployableGhostInfo poseClip, List<DeployClipModule> several, string standaloneClip,
            Transform modelRoot, Transform ghostModelNode, Dictionary<Transform, Transform> cloneMap,
            uint persistentId, string partName, ref DeployableGhostInfo deployableInfo)
        {
            Light[] sources = modelRoot.GetComponentsInChildren<Light>(true);
            var lamps = new List<DeployClipLamp>();
            for (int i = 0; i < samples.Count; i++)
            {
                if (samples[i].lightIndex >= sources.Length) continue;
                Light source = sources[samples[i].lightIndex];
                Transform ghost = source.transform == modelRoot ? ghostModelNode
                    : cloneMap.TryGetValue(source.transform, out Transform t) ? t : null;
                if (ghost == null || ghost.GetComponent<Light>() != null) continue;
                Light light = ghost.gameObject.AddComponent<Light>();
                light.type = source.type;
                light.color = source.color;
                light.spotAngle = source.spotAngle;
                light.cullingMask = source.cullingMask;
                light.renderMode = source.renderMode;
                light.cookie = source.cookie;
                light.cookieSize = source.cookieSize;
                light.shadows = LightShadows.None;
                light.intensity = samples[i].stowed.x;
                light.range = samples[i].stowed.y;
                light.enabled = light.intensity > 0.001f;
                lamps.Add(new DeployClipLamp
                {
                    light = light,
                    stowedIntensity = samples[i].stowed.x, deployedIntensity = samples[i].deployed.x,
                    stowedRange = samples[i].stowed.y, deployedRange = samples[i].deployed.y,
                });
            }
            if (lamps.Count == 0) return 0;

            DeployableGhostInfo owner = poseClip;
            if (owner == null && several != null)
                owner = ResolveColorClipInfo(prefab, several, animationName, persistentId, partName,
                    ref deployableInfo, orBay: true);
            else if (owner == null && animationName == standaloneClip)
                owner = deployableInfo ?? (deployableInfo = CreateColorOnlyDeployableInfo(persistentId, partName,
                    ResolveDeployableClipSeconds(ProceduralPartCopy.CacheName(prefab)), "AnimateGenericLamp"));
            if (owner == null)
            {
                for (int i = 0; i < lamps.Count; i++) UnityEngine.Object.DestroyImmediate(lamps[i].light);
                return 0;
            }
            if (owner.lamps == null) owner.lamps = lamps;
            else owner.lamps.AddRange(lamps);
            ParsekLog.VerboseRateLimited("GhostVisual", $"deploy-lamps-{partName}-{animationName}",
                $"    Clip lamps '{partName}' pid={persistentId}: clip='{animationName}' lights={lamps.Count} " +
                $"bay={owner.cargoBay}", 60.0);
            return lamps.Count;
        }
    }
}
