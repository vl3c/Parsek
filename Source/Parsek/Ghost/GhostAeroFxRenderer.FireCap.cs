using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Parsek
{
    // The fire cap (owner ruling 2026-11-28 18:15, "Nearest 4, faint glow beyond"; todo
    // GHOST-REENTRY-FIRE-PERF; design-part-ghost-parity.md G.7 "Y1 cap as built"): the full sheath
    // only within the near ghost range (GhostAeroFx.GhostReach) and on the GhostAeroFx.FullFireCap
    // nearest burning ghosts, both with hysteresis; every other burning ghost wears one additive
    // glow quad.
    internal sealed partial class GhostAeroFxRenderer
    {
        /// <summary>One offer's gates, bounds and camera distance, worked out once a frame.</summary>
        private struct OfferEval
        {
            public bool valid;
            public Bounds bounds;
            public float distance;
            public int visibleMeshes;
            public bool inReach;
            public GhostAeroSheathDecision decision;
            public float fireflyStrength;
        }

        private readonly List<OfferEval> evals = new List<OfferEval>();
        // Full-fire candidates of this frame: their offer index and rank distance. Grown, never
        // shrunk, so a steady ghost count allocates nothing.
        private int[] candidateOffer = new int[8];
        private float[] candidateRank = new float[8];
        private readonly int[] fullFireChosen = new int[GhostAeroFx.FullFireCap];
        private int lastSelectionFrame = int.MinValue;

        private Mesh glowQuad;
        private Material glowMaterial;
        private Texture2D glowTexture;
        private MaterialPropertyBlock glowBlock;
        private int glowTintId;
        private bool glowUnavailable;

        /// <summary>
        /// Works out every offer's bounds, distance and stock gates (<see cref="GhostAeroFx.DecideSheath"/>)
        /// into <see cref="evals"/> and lists the ones that may draw the full sheath with their
        /// rank distance. Returns the candidate count.
        /// </summary>
        private int EvaluateOffers(Vector3 cameraPos, float reach, bool mapView, bool thermalDebug,
            int detailLevel, bool ready, int frame, bool useFirefly)
        {
            evals.Clear();
            int candidates = 0;
            for (int i = 0; i < offers.Count; i++)
            {
                Offer o = offers[i];
                if (o.root == null || o.info == null)
                {
                    evals.Add(default);
                    continue;
                }
                float fireflyStrength = 0f;
                float fx = o.fx;
                Bounds bounds;
                int visibleMeshes;
                if (useFirefly)
                {
                    visibleMeshes = EvaluateFirefly(o, TimeWarp.deltaTime, out fireflyStrength, out bounds);
                    fx = fireflyStrength >= GhostFireflyFx.MinVisibleStrength ? 1f : 0f;
                }
                else visibleMeshes = TryGhostBounds(o.info, fxLayerMask, out bounds);
                bool haveBounds = visibleMeshes > 0;
                Vector3 center = haveBounds ? bounds.center : o.root.position;
                float radius = haveBounds ? bounds.extents.magnitude : Mathf.Max(1f, o.info.vesselLength * 0.5f);
                float distance = Vector3.Distance(cameraPos, center);
                // Only last frame's winners: a ghost that stopped burning for a while starts over.
                bool drewLastFrame = o.info.fullFireFrame == lastSelectionFrame && lastSelectionFrame == frame - 1;
                bool inReach = GhostAeroFx.WithinReach(distance, radius, GhostAeroFx.ReachFor(reach, drewLastFrame));
                GhostAeroSheathDecision decision = GhostAeroFx.DecideSheath(fx, mapView, thermalDebug,
                    detailLevel, ready, inReach, visibleMeshes, o.isolated);
                evals.Add(new OfferEval
                {
                    valid = true, bounds = bounds, distance = distance, visibleMeshes = visibleMeshes,
                    inReach = inReach, decision = decision, fireflyStrength = fireflyStrength,
                });
                if (decision != GhostAeroSheathDecision.Draw) continue;
                if (candidates == candidateOffer.Length)
                {
                    System.Array.Resize(ref candidateOffer, candidates * 2);
                    System.Array.Resize(ref candidateRank, candidates * 2);
                }
                candidateOffer[candidates] = i;
                candidateRank[candidates] = GhostAeroFx.FullFireRankDistance(distance, drewLastFrame);
                candidates++;
            }
            return candidates;
        }

        /// <summary>
        /// Keeps the <see cref="GhostAeroFx.FullFireCap"/> nearest candidates (an incumbent
        /// ranked by its hysteresis lead) and turns the rest into
        /// <see cref="GhostAeroSheathDecision.OverCap"/>; stamps the winners for next frame.
        /// </summary>
        private void SelectFullFire(int candidates, int frame)
        {
            int picked = GhostAeroFx.SelectNearest(candidateRank, candidates, GhostAeroFx.FullFireCap,
                fullFireChosen);
            for (int c = 0; c < candidates; c++)
            {
                bool won = false;
                for (int k = 0; k < picked; k++)
                {
                    if (fullFireChosen[k] == c) { won = true; break; }
                }
                int idx = candidateOffer[c];
                if (won)
                {
                    offers[idx].info.fullFireFrame = frame;
                    continue;
                }
                OfferEval e = evals[idx];
                e.decision = GhostAeroSheathDecision.OverCap;
                evals[idx] = e;
            }
            lastSelectionFrame = frame;
        }

        /// <summary>
        /// The faint glow: one camera-facing additive quad behind the ghost's centre, tinted with
        /// the sheath's blended colour and scaled by the scalar. One draw call, no depth render,
        /// no shell pass. Returns whether it was submitted.
        /// </summary>
        private bool DrawGlow(Offer o, Bounds bounds, Vector3 cameraPos, Vector3 cameraUp)
        {
            if (!EnsureGlowAssets()) return false;
            AeroFxDrawValues v = GhostAeroFx.Blend(condensation, heat, o.fx, o.aeroState);
            Color tint = GhostAeroFx.GlowTint(v.Color, o.fx);
            if (!(tint.a > 0f)) return false;
            float radius = bounds.extents.magnitude;
            float half = GhostAeroFx.GlowHalfSize(radius);
            Vector3 position = bounds.center - o.flowDirection * (radius * GhostAeroFx.GlowTrailFactor);
            Vector3 toGlow = position - cameraPos;
            if (toGlow.sqrMagnitude < 1e-6f) return false;
            Matrix4x4 matrix = Matrix4x4.TRS(position, Quaternion.LookRotation(toGlow, cameraUp),
                new Vector3(half * 2f, half * 2f, 1f));
            // DrawMesh copies the block, so one block serves every glow of the frame.
            glowBlock.SetColor(glowTintId, tint);
            Graphics.DrawMesh(glowQuad, matrix, glowMaterial, GhostAeroFx.GlowLayer, null, 0, glowBlock,
                ShadowCastingMode.Off, false);
            return true;
        }

        /// <summary>Builds the glow's quad, material and texture once per scene.</summary>
        private bool EnsureGlowAssets()
        {
            if (glowMaterial != null && glowQuad != null) return true;
            if (glowUnavailable) return false;
            Shader shader = Shader.Find("KSP/Particles/Additive");
            if (shader == null)
            {
                glowUnavailable = true;
                ParsekLog.Warn("ReentryFx",
                    "Ghost aero glow unavailable: shader 'KSP/Particles/Additive' not found; " +
                    "ghosts past the fire cap or stock's reach draw no fire");
                return false;
            }
            glowTexture = BuildGlowTexture(GlowTextureSize);
            glowMaterial = new Material(shader) { name = "Parsek ghost aero glow" };
            glowMaterial.mainTexture = glowTexture;
            glowTintId = Shader.PropertyToID("_TintColor");
            glowBlock = new MaterialPropertyBlock();
            glowQuad = new Mesh { name = "Parsek ghost aero glow quad" };
            glowQuad.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f),
            };
            glowQuad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            glowQuad.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            // Clockwise as seen from -z, the side LookRotation turns to the camera.
            glowQuad.triangles = new[] { 0, 2, 3, 0, 3, 1 };
            glowQuad.RecalculateBounds();
            ParsekLog.Verbose("ReentryFx", "Ghost aero glow built: shader=KSP/Particles/Additive layer="
                + GhostAeroFx.GlowLayer.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " cap=" + GhostAeroFx.FullFireCap.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return true;
        }

        private const int GlowTextureSize = 32;

        /// <summary>
        /// A white disc whose alpha (and, premultiplied, colour) falls off quadratically to the
        /// edge. Built here rather than borrowed from the ghost builder so the renderer does not
        /// depend on it.
        /// </summary>
        private static Texture2D BuildGlowTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false) { name = "Parsek ghost aero glow" };
            float center = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - center, dy = y + 0.5f - center;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy) / center);
                    a *= a;
                    tex.SetPixel(x, y, new Color(a, a, a, a));
                }
            }
            tex.Apply(false, true);
            return tex;
        }

        private void DestroyGlowAssets()
        {
            if (glowQuad != null) Destroy(glowQuad);
            if (glowMaterial != null) Destroy(glowMaterial);
            if (glowTexture != null) Destroy(glowTexture);
            glowQuad = null;
            glowMaterial = null;
            glowTexture = null;
            glowBlock = null;
        }
    }
}
