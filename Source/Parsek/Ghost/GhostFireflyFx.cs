using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Pure halves of Firefly's own reentry effect on ghosts (owner ruling 2026-12-24, "Flames,
    /// sparks and smoke"; docs/dev/design-part-ghost-parity.md G.7 "Firefly's flames on ghosts").
    /// Parsek draws the player's installed Firefly material and particle prefabs on the ghost's
    /// meshes, so the numbers its shaders read must mean here what they mean on a real vessel. The
    /// constants below are Firefly 1.0.6's, except where the summary says otherwise.
    /// </summary>
    internal static class GhostFireflyFx
    {
        /// <summary>The shader's airstream sampling steps by 1/512 of the map, whatever the map's size.</summary>
        internal const int AirstreamMapSize = 512;

        /// <summary>Below this strength the shader emits nothing at all.</summary>
        internal const float MinVisibleStrength = 50f;

        /// <summary>Particle emission climbs from none to full over this much strength past the threshold.</summary>
        internal const float ParticleRampStrength = 600f;

        /// <summary>A model scaled below this on any axis (a stowed canopy) wears no flame: the shader divides by it.</summary>
        internal const float MinModelScale = 1e-4f;

        internal static readonly Vector3 HullEnvelopeFactor = new Vector3(1.05f, 1.07f, 1.05f);

        /// <summary>The substring that marks a mesh as a flame shape Firefly's patches add to a part.</summary>
        internal const string EnvelopeNameMarker = "atmofx_envelope";

        /// <summary>
        /// Entry strength before the body's multiplier. <paramref name="rawScalar"/> is stock's
        /// <c>FxScalar</c> as stock keeps it, which goes down to -0.2 in thin air: the dynamic
        /// pressure term cancels exactly that, which is why these flames start earlier than
        /// stock's. A clamped scalar would light every ghost above Mach 2.5 at a fifth of full
        /// strength.
        /// </summary>
        internal static float TargetStrength(float rawScalar, float state, double dynamicPressureKPa,
            float transitionOffset, float strengthBase)
        {
            if (float.IsNaN(rawScalar) || float.IsNaN(state) || double.IsNaN(dynamicPressureKPa)) return 0f;
            float s = Mathf.Clamp01(state);
            float fx = (rawScalar + transitionOffset * s) * Mathf.Lerp(0.13f, 1f, s);
            fx += Mathf.Min((float)(dynamicPressureKPa * 10.0), 0.2f) * s;
            return Mathf.Min(fx, 1f) * strengthBase;
        }

        /// <summary>
        /// One smoothing step toward the target, faster the farther apart they are. A real vessel
        /// takes two such steps per drawn frame (its particles and its material each read the
        /// strength), so <see cref="SmoothStrength"/> does too.
        /// </summary>
        internal static float SmoothStrength(float last, float target, float strengthBase, float gameSeconds)
        {
            if (float.IsNaN(last) || float.IsInfinity(last)) last = 0f;
            if (!(strengthBase > 0f) || !(gameSeconds > 0f)) return last;
            for (int i = 0; i < 2; i++)
            {
                float delta = Mathf.Abs(target - last) / strengthBase;
                last = Mathf.Lerp(last, target, gameSeconds * (1f + delta * 2f));
            }
            return last;
        }

        /// <summary>The ghost's own dynamic pressure (kPa), stock's <c>Vessel.dynamicPressurekPa</c>.</summary>
        internal static double DynamicPressureKPa(double density, double speed)
            => 0.0005 * density * speed * speed;

        /// <summary>
        /// Whether these conditions, or what is left of a fading effect, can show anything: the
        /// cheap test that keeps a coasting ghost out of the renderer's offers.
        /// </summary>
        internal static bool MayBurn(float rawScalar, float state, float smoothedStrength)
            => rawScalar > 0f || state > 0f || smoothedStrength > 1f;

        internal static float LengthMultiplier(float boundRadius, float bodyLength, float settingLength)
            => (1f + (boundRadius * 0.5f - 1f) * 0.3f) * bodyLength * settingLength;

        /// <summary>Frames the airstream depth camera on the ghost: the shader's bias and reach assume this box.</summary>
        internal static void AirstreamBox(float boundRadius, out float orthographicSize, out float farClip,
            out float standoff)
        {
            orthographicSize = Mathf.Clamp(boundRadius, 0.3f, 2000f);
            farClip = Mathf.Clamp(boundRadius * 2f, 1f, 1000f);
            standoff = boundRadius * 1.1f;
        }

        /// <summary>Share of a particle system's full rate at this strength (0 below the body's threshold).</summary>
        internal static float ParticleRateShare(float strength, float threshold)
            => strength < threshold ? 0f : Mathf.Clamp01((strength - threshold) / ParticleRampStrength);

        /// <summary>How far behind the ghost's centre a particle system emits (m).</summary>
        internal static float ParticleOffset(float offset, bool halfLength, float lengthMultiplier)
            => offset * (halfLength ? Mathf.Max(lengthMultiplier * 0.5f, 1f) : lengthMultiplier);

        /// <summary>
        /// The inverse model scale the shader multiplies by, or false for a model with no size.
        /// </summary>
        internal static bool TryModelScale(string partCfgName, Vector3 lossyScale, Vector3 localScale,
            out Vector3 modelScale)
        {
            modelScale = Vector3.one;
            Vector3 scale = lossyScale;
            string name = partCfgName ?? "";
            if (Mathf.Abs(lossyScale.x) < MinModelScale || Mathf.Abs(lossyScale.y) < MinModelScale
                || Mathf.Abs(lossyScale.z) < MinModelScale)
                return false;
            // These parts' clips scale the model, so the world scale is not the mesh's size.
            if (name.Contains("largeSolarPanel")) return true;
            if (name.Contains("GrapplingDevice") || name.Contains("smallClaw") || name.Contains("longAntenna"))
                scale = localScale;
            if (Mathf.Abs(scale.x) < MinModelScale || Mathf.Abs(scale.y) < MinModelScale
                || Mathf.Abs(scale.z) < MinModelScale)
                return false;
            modelScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
            return true;
        }

        /// <summary>A runtime part name as a cfg spells it, the key of Firefly's per-part colours.</summary>
        internal static string CfgPartName(string partName)
            => string.IsNullOrEmpty(partName) ? "" : partName.Replace('.', '_');

        /// <summary>Whether a part wears no Firefly flame at all, whatever its meshes.</summary>
        internal static bool PartWearsNoFlame(string partName, bool hasConformalDecal, bool hasParachute)
            => hasConformalDecal || hasParachute
                || (partName != null && partName.Contains("RadialDrill"));

        internal static bool IsEnvelopeName(string objectName)
            => objectName != null && objectName.IndexOf(EnvelopeNameMarker, StringComparison.Ordinal) >= 0;

        internal static bool IsWheelFlare(string objectName, bool isWheel)
            => isWheel && string.Equals(objectName, "flare", StringComparison.OrdinalIgnoreCase);

        /// <summary>Asteroids and comets get coloured streaks.</summary>
        internal static float RandomnessFactor(string partCfgName)
            => partCfgName == "PotatoRoid" || partCfgName == "PotatoComet" ? 1f : 0f;

        /// <summary>
        /// Folds one mesh's visibility into the frame's signature: a recorded command buffer draws
        /// what it was given whatever happens to the renderer since, so a changed signature is what
        /// makes the renderer record it again.
        /// </summary>
        internal static int FoldVisibility(int signature, bool visible)
        {
            unchecked { return signature * 31 + (visible ? 7 : 3); }
        }

        /// <summary>
        /// Whether game time moved in a way no frame of playback explains (a rewind, a warp to a
        /// date, a load): the trail behind a ghost then belongs to another moment.
        /// </summary>
        internal static bool IsTimeJump(double lastUT, double nowUT, float gameSeconds)
        {
            double moved = nowUT - lastUT;
            if (double.IsNaN(moved)) return true;
            return moved < -0.001 || moved > gameSeconds * 5.0 + 5.0;
        }

        /// <summary>The shortest a sped-up particle stays on screen, in real seconds.</summary>
        internal const float MinParticleSecondsOnScreen = 1f;

        /// <summary>
        /// How fast one particle system runs under time warp. On rails the game clock runs ahead of
        /// Unity's, which particles live by: smoke that lives 10 s would follow a ghost for 10 real
        /// seconds, long after the ship has landed. It runs with the warp, up to the point where its
        /// longest-lived particle still shows for <see cref="MinParticleSecondsOnScreen"/>; sparks,
        /// shorter than that, keep their pace. Physics warp speeds Unity's clock up by itself.
        /// </summary>
        internal static float ParticleSpeed(float warpRate, float timeScale, float longestLife)
        {
            float ahead = warpRate / Mathf.Max(timeScale, 1f);
            float fastest = Mathf.Max(longestLife / MinParticleSecondsOnScreen, 1f);
            return float.IsNaN(ahead) ? 1f : Mathf.Clamp(ahead, 1f, fastest);
        }

        internal static string FormatSmokeGone(string ghost, float secondsAfterFire, float warpRate)
            => string.Format(CultureInfo.InvariantCulture,
                "Firefly smoke gone on ghost '{0}': secondsAfterFire={1:F1} warp={2:F0}x",
                ghost, secondsAfterFire, warpRate);

        internal static string FormatDraw(int recIdx, float strength, float state, float length,
            float radius, int meshes, int hidden, float particleShare, int particles, string body)
            => string.Format(CultureInfo.InvariantCulture,
                "Ghost #{0} Firefly flames: strength={1:F0} state={2:F2} length={3:F2} radius={4:F1}m " +
                "meshes={5} hidden={6} particleShare={7:F2} particles={8} body={9}",
                recIdx, strength, state, length, radius, meshes, hidden, particleShare, particles, body);
    }
}
