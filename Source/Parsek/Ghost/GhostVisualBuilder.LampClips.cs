using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Parsek
{
    internal static partial class GhostVisualBuilder
    {
        /// <summary>How many steps of a clip are looked at: a move that ends where it began shows in
        /// between.</summary>
        private const int LampClipSteps = 20;

        /// <summary>A hundredth of a millimetre, of a scale or of a rotation's component: the noise of a
        /// curve that holds one value.</summary>
        internal const float LampClipStillTolerance = 1e-5f;

        /// <summary>
        /// Whether playing the clip moves nothing and changes a glow colour or a lamp. False also when
        /// the clip is not in the model, and when it changes nothing that is looked at.
        ///
        /// <para>A part model file holds curves of transforms, materials, lights and sound only (stock
        /// <c>PartReader.ReadAnimation</c>, decompiled, KSP 1.12.5); objects and renderers that a model
        /// from an asset bundle switches on or off count as moving.</para>
        /// </summary>
        internal static bool ClipOnlyLights(Part prefab, string animName)
        {
            // Where stock looks for the clip (Part.FindModelAnimators).
            Transform model = prefab.transform.Find("model");
            if (model == null) return false;
            string partKey = ProceduralPartCopy.CacheName(prefab);
            GameObject clone = Object.Instantiate(model.gameObject);
            try
            {
                var animations = new List<Animation>();
                var states = new List<AnimationState>();
                foreach (Animation animation in clone.GetComponentsInChildren<Animation>(true))
                {
                    AnimationState state = animation[animName];
                    if (state == null) continue;
                    StopOtherClips(animation);
                    state.enabled = true;
                    state.speed = 0f;
                    state.weight = 1f;
                    animations.Add(animation);
                    states.Add(state);
                }
                if (states.Count == 0)
                {
                    ParsekLog.Verbose("GhostVisual", $"Clip '{animName}' of '{partKey}' is not in the model: counts as moving");
                    return false;
                }

                Transform[] transforms = clone.GetComponentsInChildren<Transform>(true);
                Renderer[] renderers = clone.GetComponentsInChildren<Renderer>(true);
                Light[] lights = clone.GetComponentsInChildren<Light>(true);
                SampleAt(animations, states, 0f);
                var pose = CaptureLocalPoses(transforms);
                bool[] shown = CaptureShown(transforms, renderers);
                var colors = ReadRendererColors(renderers);
                Vector2[] levels = ReadLightLevels(lights);

                bool lit = false;
                string moved = null;
                // From the end back: a clip that moves is known at the first look.
                for (int step = LampClipSteps; step > 0 && moved == null; step--)
                {
                    SampleAt(animations, states, step / (float)LampClipSteps);
                    moved = FindMoved(transforms, pose, CaptureLocalPoses(transforms),
                        shown, CaptureShown(transforms, renderers));
                    lit = lit || moved == null
                        && (AnyColorChanged(colors, ReadRendererColors(renderers)) || AnyLightChanged(levels, ReadLightLevels(lights)));
                }
                ParsekLog.Verbose("GhostVisual",
                    $"Clip '{animName}' of '{partKey}' {(moved != null ? "moves '" + moved + "'" : lit ? "only lights" : "shows no change")} " +
                    $"(transforms={transforms.Length.ToString(CultureInfo.InvariantCulture)} lamps={lights.Length.ToString(CultureInfo.InvariantCulture)})");
                return moved == null && lit;
            }
            finally
            {
                Object.DestroyImmediate(clone);
            }
        }

        private static bool[] CaptureShown(Transform[] transforms, Renderer[] renderers)
        {
            var shown = new bool[transforms.Length + renderers.Length];
            for (int i = 0; i < transforms.Length; i++) shown[i] = transforms[i].gameObject.activeSelf;
            for (int i = 0; i < renderers.Length; i++) shown[transforms.Length + i] = renderers[i].enabled;
            return shown;
        }

        private static string FindMoved(Transform[] transforms,
            (Vector3 pos, Quaternion rot, Vector3 scale)[] before, (Vector3 pos, Quaternion rot, Vector3 scale)[] now,
            bool[] shownBefore, bool[] shownNow)
        {
            for (int i = 0; i < transforms.Length; i++)
                if (!StandsStill(before[i], now[i])) return transforms[i].name;
            for (int i = 0; i < shownBefore.Length; i++)
                if (shownBefore[i] != shownNow[i]) return i < transforms.Length ? transforms[i].name : "a renderer";
            return null;
        }

        /// <summary>Pure: by components, because <c>Quaternion.Angle</c> reads a turn under 0.16 degrees
        /// as none. A rotation and its negative are the same.</summary>
        internal static bool StandsStill((Vector3 pos, Quaternion rot, Vector3 scale) a,
            (Vector3 pos, Quaternion rot, Vector3 scale) b)
        {
            float sign = a.rot.x * b.rot.x + a.rot.y * b.rot.y + a.rot.z * b.rot.z + a.rot.w * b.rot.w < 0f ? -1f : 1f;
            return Same(a.pos.x, b.pos.x) && Same(a.pos.y, b.pos.y) && Same(a.pos.z, b.pos.z)
                && Same(a.scale.x, b.scale.x) && Same(a.scale.y, b.scale.y) && Same(a.scale.z, b.scale.z)
                && Same(a.rot.x, sign * b.rot.x) && Same(a.rot.y, sign * b.rot.y)
                && Same(a.rot.z, sign * b.rot.z) && Same(a.rot.w, sign * b.rot.w);
        }

        private static bool Same(float a, float b) => Math.Abs(a - b) <= LampClipStillTolerance;

        private static bool AnyColorChanged(
            Dictionary<string, (Color block, Color material, int r, int slot, string prop)> before,
            Dictionary<string, (Color block, Color material, int r, int slot, string prop)> now)
        {
            foreach (var kv in before)
                if (now.TryGetValue(kv.Key, out var c)
                    && (IsAnimatedColor(kv.Value.block, c.block) || IsAnimatedColor(kv.Value.material, c.material)))
                    return true;
            return false;
        }

        private static bool AnyLightChanged(Vector2[] before, Vector2[] now)
        {
            var changed = new List<AnimatedLightSample>();
            AddAnimatedLights(before, now, changed);
            return changed.Count > 0;
        }
    }
}
