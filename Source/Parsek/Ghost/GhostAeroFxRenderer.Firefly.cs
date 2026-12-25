using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace Parsek
{
    // Firefly's own flames, sparks, debris and smoke on ghosts (owner ruling 2026-12-24;
    // design-part-ghost-parity.md G.7 "Firefly's flames on ghosts"). With the player's Firefly
    // usable this replaces the stock-style sheath: same offers, reach, cap and glow, but each ghost
    // that wins a full fire is drawn with a copy of Firefly's material through a command buffer on
    // the flight camera, exactly where Firefly draws a real vessel's. Without it (not installed,
    // another version, no shader for this graphics API) nothing here runs and the stock-style
    // sheath stands.
    internal sealed partial class GhostAeroFxRenderer
    {
        private const CameraEvent FireflyCameraEvent = CameraEvent.AfterForwardAlpha;
        private const float FireflyRefreshSeconds = 1f;
        private const string FireflyAssemblyName = "Firefly";

        private struct FireflyMesh
        {
            public Renderer renderer;
            public Transform transform;
            public Bounds localBounds;      // the mesh's own
            public string partCfgName;
            public bool drawsFlame;         // else it only counts toward the ghost's size
            public bool inBounds;
            public bool envelope;           // a flame shape: hidden by itself, drawn unscaled
        }

        private struct FireflyParticles
        {
            public FireflyParticleSpec spec;
            public ParticleSystem system;
            public Material material;
        }

        private sealed class FireflyGhost
        {
            public ReentryFxInfo info;
            public Transform root;
            public readonly List<FireflyMesh> meshes = new List<FireflyMesh>();
            // The sheath mesh list this one was gathered beside: a rebuild there replaces the list.
            public object meshSource;
            public int signature;
            public bool recorded;
            public FireflyBodyLook recordedLook;
            public int drawnMeshes, hiddenMeshes;
            public Vector3 localCenter, localExtents;
            public Material material;
            public CommandBuffer buffer;
            public Camera attachedTo;
            public RenderTexture map;
            public FireflyParticles[] particles;
            public bool emitting;
            public int restarts;
            public int drawnFrame = -1;
            public float particleShare;
            // Real seconds since the last drawn fire.
            public float quietSeconds;
            // From the ghost's origin to each system's emission point, for the frames it follows
            // the ghost without being driven.
            public Vector3[] particleOffsets;
        }

        private bool fireflyChecked;
        private FireflyBinding firefly;
        private bool fireflyUsable;
        private float fireflyNextRefresh;
        private readonly Dictionary<ReentryFxInfo, FireflyGhost> fireflyGhosts =
            new Dictionary<ReentryFxInfo, FireflyGhost>();
        private readonly List<ReentryFxInfo> fireflyDone = new List<ReentryFxInfo>();
        private readonly Dictionary<string, bool> fireflyPartSkips =
            new Dictionary<string, bool>(StringComparer.Ordinal);
        private Camera airstreamCamera;
        private int[] fireflyColorIds;
        private double fireflyLastUT = double.NaN;

        /// <summary>The loaded Firefly, or null.</summary>
        internal static Assembly FindFireflyAssembly()
        {
            if (AssemblyLoader.loadedAssemblies == null) return null;
            foreach (AssemblyLoader.LoadedAssembly loaded in AssemblyLoader.loadedAssemblies)
            {
                if (loaded == null || loaded.assembly == null) continue;
                if (GhostAeroFx.MatchStockAeroFxReplacement(loaded.name, loaded.dllName) == FireflyAssemblyName)
                    return loaded.assembly;
            }
            return null;
        }

        /// <summary>In-game test only: whether ghosts draw Firefly's own flames in this scene.</summary>
        internal static bool FireflyUsableForTesting
            => instance != null && instance.EnsureFirefly();

        /// <summary>
        /// Whether a ghost with a stock scalar of 0 still belongs in the frame's offers: Firefly's
        /// flames start earlier than stock's and fade out slower.
        /// </summary>
        private static bool FireflyMayBurn(ReentryFxInfo info)
            => !ReferenceEquals(instance, null) && instance.fireflyUsable
                && GhostFireflyFx.MayBurn(info.lastInputs.RawScalar, info.aeroState, info.fireflyStrength);

        /// <summary>Binds Firefly once per scene, then keeps its settings and assets fresh.</summary>
        private bool EnsureFirefly()
        {
            float now = Time.unscaledTime;
            if (!fireflyChecked)
            {
                fireflyChecked = true;
                Assembly assembly = FindFireflyAssembly();
                if (assembly == null) return false;
                firefly = new FireflyBinding(assembly);
                BindFirefly("flight scene");
                fireflyNextRefresh = now + FireflyRefreshSeconds;
            }
            if (firefly == null || now < fireflyNextRefresh) return fireflyUsable;
            fireflyNextRefresh = now + FireflyRefreshSeconds;
            if (!fireflyUsable) return false;
            if (firefly.StillBound()) firefly.RefreshSettings();
            else
            {
                DestroyFireflyGhosts("assets replaced");
                BindFirefly("assets replaced");
            }
            return fireflyUsable;
        }

        private void BindFirefly(string reason)
        {
            string missing;
            try
            {
                missing = firefly.Resolve();
            }
            catch (Exception e)
            {
                missing = (e.InnerException ?? e).GetType().Name + ": " + (e.InnerException ?? e).Message;
            }
            fireflyUsable = missing == null;
            if (fireflyUsable)
                ParsekLog.Info("ReentryFx", string.Format(CultureInfo.InvariantCulture,
                    "Ghosts draw Firefly's own flames ({0}): particleSystems={1} strengthBase={2:F0} " +
                    "lengthMult={3:F2} effectsOn={4} bowshockOff={5} particlesOff={6}",
                    reason, firefly.particles.Count, firefly.StrengthBase, firefly.LengthSetting,
                    firefly.EffectsOn, firefly.BowshockDisabled, firefly.ParticlesDisabled));
            else
                ParsekLog.Warn("ReentryFx",
                    $"Firefly is installed but its flames cannot be drawn on ghosts ({reason}): {missing}; " +
                    "ghosts draw stock-style flames");
        }

        /// <summary>
        /// One offer's Firefly strength this frame (smoothed, with the planet's multiplier) and,
        /// when it can show, the ghost's size as Firefly measures a vessel's. Returns the visible
        /// mesh count.
        /// </summary>
        private int EvaluateFirefly(Offer o, float gameSeconds, out float strength, out Bounds bounds)
        {
            bounds = default;
            strength = 0f;
            ReentryFxInfo info = o.info;
            FireflyBodyLook look = firefly.BodyLook(info.lastInputs.Body);
            if (look == null) return 0;
            float target = GhostFireflyFx.TargetStrength(info.lastInputs.RawScalar, info.aeroState,
                GhostFireflyFx.DynamicPressureKPa(info.lastInputs.Density, info.lastInputs.Speed),
                look.transitionOffset, firefly.StrengthBase);
            info.fireflyStrength = GhostFireflyFx.SmoothStrength(info.fireflyStrength, target,
                firefly.StrengthBase, gameSeconds);
            strength = info.fireflyStrength * look.strengthMultiplier;
            if (strength < GhostFireflyFx.MinVisibleStrength) return 0;

            if (!fireflyGhosts.TryGetValue(info, out FireflyGhost g))
            {
                g = new FireflyGhost { info = info, restarts = info.fireRestarts };
                fireflyGhosts.Add(info, g);
            }
            g.root = o.root;
            RefreshFireflyMeshes(g);
            if (g.drawnMeshes > 0)
                bounds = new Bounds(o.root.TransformPoint(g.localCenter), g.localExtents * 2f);
            return g.drawnMeshes;
        }

        /// <summary>
        /// Gathers the ghost's meshes when its sheath list was rebuilt and notices, by a
        /// signature, when one was hidden, shown or gained a size since the buffer was recorded.
        /// </summary>
        private void RefreshFireflyMeshes(FireflyGhost g)
        {
            if (!ReferenceEquals(g.meshSource, g.info.fireShellMeshes))
            {
                g.meshSource = g.info.fireShellMeshes;
                CollectFireflyMeshes(g);
                g.recorded = false;
            }
            int signature = 17, drawn = 0, hidden = 0;
            for (int i = 0; i < g.meshes.Count; i++)
            {
                bool visible = FireflyMeshVisible(g.meshes[i]);
                signature = GhostFireflyFx.FoldVisibility(signature, visible);
                if (!g.meshes[i].drawsFlame) continue;
                if (visible) drawn++;
                else hidden++;
            }
            g.drawnMeshes = drawn;
            g.hiddenMeshes = hidden;
            if (g.recorded && signature == g.signature) return;
            g.signature = signature;
            g.recorded = false;
            MeasureFireflyGhost(g);
        }

        private static bool FireflyMeshVisible(in FireflyMesh m)
        {
            if (m.renderer == null) return false;
            GameObject go = m.renderer.gameObject;
            if (!go.activeInHierarchy || !(m.envelope || m.renderer.enabled)) return false;
            return m.envelope || GhostFireflyFx.TryModelScale(m.partCfgName, m.transform.lossyScale,
                m.transform.localScale, out _);
        }

        private void CollectFireflyMeshes(FireflyGhost g)
        {
            g.meshes.Clear();
            rendererScratch.Clear();
            g.root.GetComponentsInChildren(true, rendererScratch);
            var partsWithEnvelope = new HashSet<Transform>();
            for (int i = 0; i < rendererScratch.Count; i++)
                if (rendererScratch[i] is MeshRenderer
                    && GhostFireflyFx.IsEnvelopeName(rendererScratch[i].name))
                    partsWithEnvelope.Add(PartRootOf(rendererScratch[i].transform, g.root, out _));
            int envelopes = 0;
            for (int i = 0; i < rendererScratch.Count; i++)
            {
                Renderer r = rendererScratch[i];
                Mesh mesh = null;
                Bounds localBounds = default;
                if (r is SkinnedMeshRenderer skinned)
                {
                    mesh = skinned.sharedMesh;
                    localBounds = skinned.localBounds;
                }
                else if (r is MeshRenderer)
                {
                    MeshFilter filter = r.GetComponent<MeshFilter>();
                    mesh = filter != null ? filter.sharedMesh : null;
                    if (mesh != null) localBounds = mesh.bounds;
                }
                if (mesh == null || r.gameObject.layer == 1) continue;
                Transform t = r.transform;
                if (GhostNotHull.IsUnderWaterfallFx(t, g.root)) continue;
                // A watched ghost carries the flight camera, and mods hang helper quads on it.
                if (GhostNotHull.IsUnderFlightCamera(t)) continue;
                Transform part = PartRootOf(t, g.root, out string partName);
                bool envelope = GhostFireflyFx.IsEnvelopeName(r.name);
                bool wearsNone = FireflyPartWearsNoFlame(partName, out bool isWheel);
                if (GhostFireflyFx.IsWheelFlare(r.name, isWheel)) continue;
                if (envelope) envelopes++;
                g.meshes.Add(new FireflyMesh
                {
                    renderer = r, transform = t, localBounds = localBounds,
                    partCfgName = GhostFireflyFx.CfgPartName(partName),
                    envelope = envelope,
                    inBounds = !wearsNone,
                    drawsFlame = !wearsNone && (envelope || !partsWithEnvelope.Contains(part)),
                });
            }
            rendererScratch.Clear();
            ParsekLog.Verbose("ReentryFx", string.Format(CultureInfo.InvariantCulture,
                "Firefly flame meshes gathered for ghost '{0}': meshes={1} envelopes={2} partsWithEnvelope={3}",
                g.root.name, g.meshes.Count, envelopes, partsWithEnvelope.Count));
        }

        private static Transform PartRootOf(Transform t, Transform ghostRoot, out string partName)
        {
            for (Transform cur = t; cur != null && cur != ghostRoot; cur = cur.parent)
            {
                GhostPartTag tag = cur.GetComponent<GhostPartTag>();
                if (tag == null) continue;
                partName = tag.partName;
                return cur;
            }
            partName = "";
            return ghostRoot;
        }

        // Per part name: bit answers from the loaded part's modules, kept for the scene.
        private readonly Dictionary<string, bool> fireflyWheelParts =
            new Dictionary<string, bool>(StringComparer.Ordinal);

        private bool FireflyPartWearsNoFlame(string partName, out bool isWheel)
        {
            isWheel = false;
            if (string.IsNullOrEmpty(partName)) return false;
            if (fireflyPartSkips.TryGetValue(partName, out bool skip))
            {
                isWheel = fireflyWheelParts[partName];
                return skip;
            }
            AvailablePart available = PartLoader.getPartInfoByName(partName);
            Part prefab = available != null ? available.partPrefab : null;
            PartModuleList modules = prefab != null ? prefab.Modules : null;
            isWheel = prefab != null && prefab.FindModuleImplementing<ModuleWheelBase>() != null;
            skip = GhostFireflyFx.PartWearsNoFlame(partName,
                modules != null && (modules.Contains("ModuleConformalDecal")
                    || modules.Contains("ModuleConformalFlag") || modules.Contains("ModuleConformalText")),
                modules != null && modules.Contains("ModuleParachute"));
            fireflyPartSkips[partName] = skip;
            fireflyWheelParts[partName] = isWheel;
            return skip;
        }

        /// <summary>The visible meshes' box in the ghost's own axes, as Firefly boxes a vessel.</summary>
        private static void MeasureFireflyGhost(FireflyGhost g)
        {
            if (!TryMeasureFireflyGhost(g, false)) TryMeasureFireflyGhost(g, true);
        }

        private static bool TryMeasureFireflyGhost(FireflyGhost g, bool everyMesh)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            bool any = false;
            Matrix4x4 toRoot = g.root.worldToLocalMatrix;
            for (int i = 0; i < g.meshes.Count; i++)
            {
                FireflyMesh m = g.meshes[i];
                if (!(m.inBounds || everyMesh) || !FireflyMeshVisible(m)) continue;
                Matrix4x4 matrix = toRoot * m.transform.localToWorldMatrix;
                Vector3 c = m.localBounds.center, e = m.localBounds.extents;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 p = matrix.MultiplyPoint3x4(c + new Vector3(
                        (k & 1) == 0 ? e.x : -e.x, (k & 2) == 0 ? e.y : -e.y, (k & 4) == 0 ? e.z : -e.z));
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
                any = true;
            }
            g.localCenter = any ? (min + max) * 0.5f : Vector3.zero;
            g.localExtents = any ? (max - min) * 0.5f : Vector3.zero;
            return any;
        }

        /// <summary>
        /// Draws one ghost's Firefly flames this frame: its airstream depth map, its material's
        /// values, its command buffer on the flight camera and its particles. Returns whether it
        /// draws.
        /// </summary>
        private bool DrawFirefly(Offer o, float strength, Camera mainCamera, int frame)
        {
            if (!fireflyGhosts.TryGetValue(o.info, out FireflyGhost g) || g.drawnMeshes <= 0) return false;
            FireflyBodyLook look = firefly.BodyLook(o.info.lastInputs.Body);
            if (look == null) return false;
            if (g.material == null)
                g.material = new Material(firefly.FlameMaterial) { name = "Parsek ghost Firefly flames" };
            if (g.map == null)
            {
                g.map = new RenderTexture(GhostFireflyFx.AirstreamMapSize, GhostFireflyFx.AirstreamMapSize, 32,
                    RenderTextureFormat.Depth) { name = "Parsek ghost Firefly airstream" };
                g.map.Create();
            }
            else if (!g.map.IsCreated()) g.map.Create();

            float radius = g.localExtents.magnitude;
            Vector3 center = g.root.TransformPoint(g.localCenter);
            Matrix4x4 airstream = RenderAirstream(g.map, center, o.flowDirection, radius);
            float length = GhostFireflyFx.LengthMultiplier(radius, look.lengthMultiplier, firefly.LengthSetting);

            Material m = g.material;
            m.SetTexture("_AirstreamTex", g.map);
            m.SetVector("_Velocity", o.flowDirection);
            m.SetFloat("_EntryStrength", strength);
            m.SetMatrix("_AirstreamVP", airstream);
            m.SetInt("_Hdr", mainCamera.allowHDR ? 1 : 0);
            m.SetFloat("_FxState", o.aeroState);
            m.SetFloat("_AngleOfAttack", Vector3.Angle(g.root.forward, o.flowDirection) * Mathf.Deg2Rad);
            m.SetInt("_DisableBowshock", firefly.BowshockDisabled ? 1 : 0);
            m.SetFloat("_LengthMultiplier", length);
            m.SetFloat("_OpacityMultiplier", look.opacityMultiplier);
            m.SetFloat("_GlowMultiplier", look.glowMultiplier);
            m.SetFloat("_WrapOpacityMultiplier", look.wrapOpacityMultiplier);
            m.SetFloat("_WrapFresnelModifier", look.wrapFresnelModifier);
            m.SetFloat("_StreakProbability", look.streakProbability);
            m.SetFloat("_StreakThreshold", look.streakThreshold);

            if (g.buffer == null) g.buffer = new CommandBuffer { name = "Parsek ghost Firefly flames" };
            if (!g.recorded || !ReferenceEquals(g.recordedLook, look)) RecordFireflyBuffer(g, look);
            if (g.attachedTo != mainCamera)
            {
                DetachFirefly(g);
                mainCamera.AddCommandBuffer(FireflyCameraEvent, g.buffer);
                g.attachedTo = mainCamera;
            }
            g.drawnFrame = frame;
            DriveFireflyParticles(g, o, strength, look, length, airstream);

            if (ParsekLog.IsVerboseEnabled)
                LogFireflyDrawn(g, o, strength, length, radius, look.name);
            return true;
        }

        private Matrix4x4 RenderAirstream(RenderTexture map, Vector3 center, Vector3 flow, float radius)
        {
            if (airstreamCamera == null)
            {
                var go = new GameObject("Parsek ghost Firefly airstream camera");
                go.transform.SetParent(transform, false);
                airstreamCamera = go.AddComponent<Camera>();
                airstreamCamera.enabled = false;
                airstreamCamera.orthographic = true;
                airstreamCamera.clearFlags = CameraClearFlags.SolidColor;
                airstreamCamera.cullingMask = 1;
            }
            GhostFireflyFx.AirstreamBox(radius, out float size, out float far, out float standoff);
            airstreamCamera.orthographicSize = size;
            airstreamCamera.farClipPlane = far;
            airstreamCamera.targetTexture = map;
            airstreamCamera.aspect = 1f;
            Transform t = airstreamCamera.transform;
            t.position = center + flow * standoff;
            t.LookAt(center);
            airstreamCamera.Render();
            Matrix4x4 vp = GL.GetGPUProjectionMatrix(airstreamCamera.projectionMatrix, true)
                * airstreamCamera.worldToCameraMatrix;
            airstreamCamera.targetTexture = null;
            return vp;
        }

        /// <summary>
        /// Records the ghost's draws. Every global the shader reads is set before the first draw
        /// and again wherever it changes: a real vessel's buffer sets them all before each of its
        /// own draws, so neither can leak into the other.
        /// </summary>
        private void RecordFireflyBuffer(FireflyGhost g, FireflyBodyLook look)
        {
            if (fireflyColorIds == null)
            {
                fireflyColorIds = new int[FireflyBinding.ColorGlobals.Length];
                for (int i = 0; i < fireflyColorIds.Length; i++)
                    fireflyColorIds[i] = Shader.PropertyToID(FireflyBinding.ColorGlobals[i]);
            }
            CommandBuffer cb = g.buffer;
            cb.Clear();
            cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            string coloredFor = null;
            int draws = 0, overrides = 0;
            for (int i = 0; i < g.meshes.Count; i++)
            {
                FireflyMesh m = g.meshes[i];
                if (!m.drawsFlame || !FireflyMeshVisible(m)) continue;
                Vector3 scale = Vector3.one;
                if (!m.envelope)
                    GhostFireflyFx.TryModelScale(m.partCfgName, m.transform.lossyScale, m.transform.localScale, out scale);
                cb.SetGlobalVector("_ModelScale", scale);
                cb.SetGlobalVector("_EnvelopeScaleFactor", m.envelope ? Vector3.one : GhostFireflyFx.HullEnvelopeFactor);
                if (coloredFor != m.partCfgName)
                {
                    coloredFor = m.partCfgName;
                    cb.SetGlobalVector("_RandomnessFactor",
                        Vector2.one * GhostFireflyFx.RandomnessFactor(m.partCfgName));
                    Color?[] own = firefly.PartColors(m.partCfgName);
                    if (own != null) overrides++;
                    for (int c = 0; c < fireflyColorIds.Length; c++)
                        cb.SetGlobalColor(fireflyColorIds[c],
                            own != null && own[c].HasValue ? own[c].Value : look.colors[c]);
                }
                cb.DrawRenderer(m.renderer, g.material);
                draws++;
            }
            g.recorded = true;
            g.recordedLook = look;
            ParsekLog.VerboseRateLimited("ReentryFx", "firefly-record-" + g.root.name,
                string.Format(CultureInfo.InvariantCulture,
                    "Firefly flames recorded for ghost '{0}': draws={1} ownColourParts={2} body={3} size=({4:F1},{5:F1},{6:F1})m",
                    g.root.name, draws, overrides, look.name,
                    g.localExtents.x * 2f, g.localExtents.y * 2f, g.localExtents.z * 2f), 5.0);
        }

        /// <summary>
        /// Sparks, debris and smoke. Firefly runs them in world space and adds the vessel's speed
        /// against the active one, which holds only while nothing but the origin moves the frame.
        /// A ghost also moves by warp, by jumps and by origin shifts, so its particles live in a
        /// frame that travels with it and never turns: the same picture as on a flown vessel, whose
        /// own frame is the world's, at any warp and with no particle to move by hand.
        /// </summary>
        private void DriveFireflyParticles(FireflyGhost g, Offer o, float strength, FireflyBodyLook look,
            float length, Matrix4x4 airstream)
        {
            g.particleShare = firefly.ParticlesDisabled
                ? 0f : GhostFireflyFx.ParticleRateShare(strength, look.particleThreshold);
            if (g.particles == null)
            {
                if (!(g.particleShare > 0f)) return;
                CreateFireflyParticles(g);
            }
            Vector3 back = -o.flowDirection;
            Vector3 center = g.root.TransformPoint(g.localCenter);
            Vector3 boxAngles = g.root.rotation.eulerAngles;
            for (int i = 0; i < g.particles.Length; i++)
            {
                FireflyParticles p = g.particles[i];
                if (p.system == null) continue;
                Vector3 at = center + back * GhostFireflyFx.ParticleOffset(p.spec.offset, p.spec.halfLength, length);
                g.particleOffsets[i] = at - g.root.position;
                p.system.transform.position = at;
                p.material.SetMatrix("_AirstreamVP", airstream);
                ParticleSystem.ShapeModule shape = p.system.shape;
                shape.scale = g.localExtents * 2f;
                shape.rotation = boxAngles;
                ParticleSystem.VelocityOverLifetimeModule velocity = p.system.velocityOverLifetime;
                velocity.x = new ParticleSystem.MinMaxCurve(back.x * p.spec.velocity.x, back.x * p.spec.velocity.y);
                velocity.y = new ParticleSystem.MinMaxCurve(back.y * p.spec.velocity.x, back.y * p.spec.velocity.y);
                velocity.z = new ParticleSystem.MinMaxCurve(back.z * p.spec.velocity.x, back.z * p.spec.velocity.y);
                SetFireflyRate(p.system, p.spec.rate * g.particleShare);
            }
            g.emitting = g.particleShare > 0f;
        }

        private void CreateFireflyParticles(FireflyGhost g)
        {
            int count = firefly.particles.Count;
            g.particles = new FireflyParticles[count];
            g.particleOffsets = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                FireflyParticleSpec spec = firefly.particles[i];
                GameObject go = Instantiate(spec.prefab, transform);
                go.name = "Parsek ghost Firefly " + spec.name;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one;
                ParticleSystem system = go.GetComponent<ParticleSystem>();
                ParticleSystem.MainModule main = system.main;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                // The prefabs pause off screen. A real ship's smoke then stays where it was laid,
                // but this one travels with the ghost: paused under the map, it would come back
                // on a ghost that has long landed.
                main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
                main.startLifetime = new ParticleSystem.MinMaxCurve(spec.lifetime.x, spec.lifetime.y);
                ParticleSystem.VelocityOverLifetimeModule velocity = system.velocityOverLifetime;
                velocity.radialMultiplier = 1f;
                SetFireflyRate(system, Vector2.zero);
                ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
                var material = new Material(renderer.sharedMaterial) { name = "Parsek ghost Firefly " + spec.name };
                material.SetTexture("_AirstreamTex", g.map);
                material.SetTexture("_MainTex", spec.mainTexture);
                if (spec.emissionTexture != null) material.SetTexture("_EmissionMap", spec.emissionTexture);
                renderer.sharedMaterial = material;
                g.particles[i] = new FireflyParticles { spec = spec, system = system, material = material };
            }
            ParsekLog.Verbose("ReentryFx", string.Format(CultureInfo.InvariantCulture,
                "Firefly sparks and smoke started on ghost '{0}': systems={1}", g.root.name, count));
        }

        private static void SetFireflyRate(ParticleSystem system, Vector2 rate)
        {
            ParticleSystem.EmissionModule emission = system.emission;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(rate.x, rate.y);
        }

        /// <summary>
        /// Closes every frame, drawing or not: a ghost that draws no more leaves the camera and
        /// stops emitting, its smoke goes on following it until the last puff is gone, and a ghost
        /// that vanished, was hidden or jumped in time loses its smoke at once.
        /// </summary>
        private void FinishFireflyFrame(int frame)
        {
            if (fireflyGhosts.Count == 0) return;
            double nowUT = Planetarium.GetUniversalTime();
            float warpRate = TimeWarp.CurrentRate, timeScale = Time.timeScale;
            bool jumped = GhostFireflyFx.IsTimeJump(double.IsNaN(fireflyLastUT) ? nowUT : fireflyLastUT, nowUT,
                TimeWarp.deltaTime);
            fireflyLastUT = nowUT;
            fireflyDone.Clear();
            foreach (KeyValuePair<ReentryFxInfo, FireflyGhost> entry in fireflyGhosts)
            {
                FireflyGhost g = entry.Value;
                if (g.root == null || !g.root.gameObject.activeInHierarchy)
                {
                    fireflyDone.Add(entry.Key);
                    continue;
                }
                bool drawn = g.drawnFrame == frame;
                if (!drawn) DetachFirefly(g);
                if (jumped || g.restarts != g.info.fireRestarts)
                {
                    g.restarts = g.info.fireRestarts;
                    ClearFireflyParticles(g);
                }
                PaceFireflyParticles(g, warpRate, timeScale);
                g.quietSeconds = drawn ? 0f : g.quietSeconds + Time.unscaledDeltaTime;
                if (drawn) continue;
                int alive = FollowFireflyParticles(g);
                if (alive > 0 || g.info.fireflyStrength >= GhostFireflyFx.MinVisibleStrength) continue;
                fireflyDone.Add(entry.Key);
                if (g.particles != null)
                    ParsekLog.Verbose("ReentryFx",
                        GhostFireflyFx.FormatSmokeGone(g.root.name, g.quietSeconds, warpRate));
            }
            for (int i = 0; i < fireflyDone.Count; i++)
            {
                DestroyFireflyGhost(fireflyGhosts[fireflyDone[i]]);
                fireflyGhosts.Remove(fireflyDone[i]);
            }
            fireflyDone.Clear();
        }

        private static void PaceFireflyParticles(FireflyGhost g, float warpRate, float timeScale)
        {
            for (int i = 0; g.particles != null && i < g.particles.Length; i++)
            {
                FireflyParticles p = g.particles[i];
                if (p.system == null) continue;
                float speed = GhostFireflyFx.ParticleSpeed(warpRate, timeScale, p.spec.lifetime.y);
                ParticleSystem.MainModule main = p.system.main;
                if (main.simulationSpeed != speed) main.simulationSpeed = speed;
            }
        }

        private static int FollowFireflyParticles(FireflyGhost g)
        {
            if (g.particles == null) return 0;
            int alive = 0;
            for (int i = 0; i < g.particles.Length; i++)
            {
                ParticleSystem system = g.particles[i].system;
                if (system == null) continue;
                if (g.emitting) SetFireflyRate(system, Vector2.zero);
                system.transform.position = g.root.position + g.particleOffsets[i];
                alive += system.particleCount;
            }
            g.emitting = false;
            g.particleShare = 0f;
            return alive;
        }

        private static void ClearFireflyParticles(FireflyGhost g)
        {
            if (g.particles == null) return;
            int cleared = CountFireflyParticles(g);
            for (int i = 0; i < g.particles.Length; i++)
                if (g.particles[i].system != null) g.particles[i].system.Clear(false);
            if (cleared > 0)
                ParsekLog.Verbose("ReentryFx", string.Format(CultureInfo.InvariantCulture,
                    "Firefly smoke cleared on ghost '{0}': {1} particles of another moment", g.root.name, cleared));
        }

        private static int CountFireflyParticles(FireflyGhost g)
        {
            int count = 0;
            for (int i = 0; g.particles != null && i < g.particles.Length; i++)
                if (g.particles[i].system != null) count += g.particles[i].system.particleCount;
            return count;
        }

        private static void DetachFirefly(FireflyGhost g)
        {
            if (ReferenceEquals(g.attachedTo, null)) return;
            if (g.attachedTo != null && g.buffer != null)
                g.attachedTo.RemoveCommandBuffer(FireflyCameraEvent, g.buffer);
            g.attachedTo = null;
        }

        private static void DestroyFireflyGhost(FireflyGhost g)
        {
            DetachFirefly(g);
            if (g.buffer != null) g.buffer.Release();
            g.buffer = null;
            if (g.material != null) Destroy(g.material);
            if (g.map != null)
            {
                g.map.Release();
                Destroy(g.map);
            }
            for (int i = 0; g.particles != null && i < g.particles.Length; i++)
            {
                if (g.particles[i].material != null) Destroy(g.particles[i].material);
                if (g.particles[i].system != null) Destroy(g.particles[i].system.gameObject);
            }
            g.particles = null;
        }

        private void DestroyFireflyGhosts(string reason)
        {
            if (fireflyGhosts.Count > 0)
                ParsekLog.Verbose("ReentryFx", string.Format(CultureInfo.InvariantCulture,
                    "Firefly flames removed from {0} ghost(s): {1}", fireflyGhosts.Count, reason));
            foreach (FireflyGhost g in fireflyGhosts.Values) DestroyFireflyGhost(g);
            fireflyGhosts.Clear();
        }

        private int FireflyParticleCount()
        {
            int count = 0;
            foreach (FireflyGhost g in fireflyGhosts.Values) count += CountFireflyParticles(g);
            return count;
        }

        private struct FireflyLogState
        {
            public int recIdx, meshes, hidden, particles;
            public float strength, state, length, radius, share;
            public string body;
        }

        private static readonly Func<FireflyLogState, string> FormatFireflyDrawn = st =>
            GhostFireflyFx.FormatDraw(st.recIdx, st.strength, st.state, st.length, st.radius,
                st.meshes, st.hidden, st.share, st.particles, st.body);

        private static void LogFireflyDrawn(FireflyGhost g, Offer o, float strength, float length, float radius,
            string body)
        {
            ReentryFxInfo info = o.info;
            string key = GhostAeroFxLogKeys.CachedLogKey(ref info.sheathLogKey, ref info.sheathLogKeyIdx,
                o.recIdx, "ReentryFx", "aero-sheath-", "");
            ParsekLog.VerboseRateLimitedComposed("ReentryFx", key, new FireflyLogState
            {
                recIdx = o.recIdx, meshes = g.drawnMeshes, hidden = g.hiddenMeshes,
                particles = CountFireflyParticles(g), strength = strength, state = o.aeroState,
                length = length, radius = radius, share = g.particleShare, body = body,
            }, FormatFireflyDrawn, 5.0);
        }
    }
}
