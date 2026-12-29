using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Draws one ghost SmokeScreen plume the way SmokeScreen's <c>PersistentKSPShurikenEmitter</c>
    /// draws the real one: the model's own <c>KSPParticleEmitter</c> is switched off, its particle
    /// system is fed one particle at a time, and every particle grows by its age each frame. The
    /// emitter's fields stay the place its values live (rate, life, size, speed), and its
    /// <c>emit</c> flag stays the switch, so everything that lights, stops and measures a ghost
    /// engine works on this plume too.
    /// </summary>
    internal sealed class GhostSmokeScreenEmitter : MonoBehaviour
    {
        internal GhostSmokeScreenPlume plume;
        internal KSPParticleEmitter emitter;
        /// <summary>The model instance under the mount; the offset curve moves it.</summary>
        internal Transform instance;
        internal float partScale = 1f;

        private ParticleSystem system;
        private GhostWorldSpaceEmitter worldSpace;
        private Vector3 restPosition;
        private float minEmission, maxEmission, minEnergy, maxEnergy, minSize, maxSize, shape1D;
        private Vector2 shape2D;
        private Vector3 shape3D, localVelocity, worldVelocity, force;
        internal GhostSmokeScreenSettings settings;
        private GhostSmokeScreenState now;
        /// <summary>The end of the model's own size over life; 1 when it keeps its size.</summary>
        private float modelSizeEnd = 1f;
        /// <summary>The model's colours, written per particle; null when Unity's module draws them.</summary>
        private Color[] colours;
        private float pending;

        /// <summary>
        /// Takes over the first emitter of a freshly cloned plume model. Call after
        /// <see cref="GhostVisualBuilder.StripKspFxControllers(GameObject, System.Collections.Generic.List{KspEmitterRef})"/>.
        /// Null when the model has no emitter.
        /// </summary>
        internal static GhostSmokeScreenEmitter Attach(
            GameObject fxInstance, GhostSmokeScreenPlume plume, float partScale, in GhostSmokeScreenSettings settings)
        {
            KSPParticleEmitter emitter = fxInstance.GetComponentInChildren<KSPParticleEmitter>(true);
            if (emitter == null || emitter.ps == null) return null;
            // SmokeScreen's own set-up: the emitter dresses its system (material, colours over life,
            // spin) once, and never runs.
            emitter.SetupProperties();
            emitter.enabled = false;
            ParticleSystem.MainModule main = emitter.ps.main;
            main.maxParticles = plume.particleLimit;
            var renderer = emitter.ps.GetComponent<ParticleSystemRenderer>();
            if (renderer != null) renderer.maxParticleSize = emitter.maxSize;

            var e = emitter.gameObject.AddComponent<GhostSmokeScreenEmitter>();
            e.plume = plume;
            e.emitter = emitter;
            e.system = emitter.ps;
            e.instance = fxInstance.transform;
            e.partScale = partScale;
            e.restPosition = fxInstance.transform.localPosition;
            e.minEmission = emitter.minEmission;
            e.maxEmission = emitter.maxEmission;
            e.minEnergy = emitter.minEnergy;
            e.maxEnergy = emitter.maxEnergy;
            e.minSize = emitter.minSize;
            e.maxSize = emitter.maxSize;
            e.shape1D = emitter.shape1D;
            e.shape2D = emitter.shape2D;
            e.shape3D = emitter.shape3D;
            e.localVelocity = emitter.localVelocity;
            e.worldVelocity = emitter.worldVelocity;
            e.force = emitter.force;
            e.settings = settings;
            // Until the engine is lit nothing calls Apply, and a zeroed state would shrink every particle away.
            e.now = plume.Evaluate(
                GhostSmokeScreenPlume.InputsFor(1f, default, settings.densityExponent), partScale);
            // KSPParticleEmitter.SetupProperties (decompiled): an ease from 1 to this value.
            e.modelSizeEnd = (float)Math.Pow(1f + emitter.sizeGrow, 0.5f * (emitter.minEnergy + emitter.maxEnergy));
            if (plume.recolours && emitter.doesAnimateColor && emitter.colorAnimation?.Length == 5)
            {
                // The multipliers of the moment colour every living particle, which Unity's module cannot do.
                e.colours = emitter.colorAnimation;
                ParticleSystem.ColorOverLifetimeModule module = emitter.ps.colorOverLifetime;
                module.enabled = false;
            }
            e.worldSpace = emitter.GetComponent<GhostWorldSpaceEmitter>();
            // SmokeScreen spreads the new particles of a frame along the emitter's motion and has
            // the origin shift alone move the old ones.
            if (e.worldSpace != null) e.worldSpace.particlesDrift = false;
            return e;
        }

        /// <summary><c>ModelMultiShurikenPersistFX.UpdateEmitter</c>, from the asset's own values.</summary>
        internal void Apply(float power, in GhostEngineAir air)
        {
            if (emitter == null || system == null) return;
            GhostSmokeScreenState s = plume.Evaluate(
                GhostSmokeScreenPlume.InputsFor(power, air, settings.densityExponent), partScale);
            now = s;
            emitter.minSize = Math.Min(minSize * s.size, s.growth.clamp);
            emitter.maxSize = Math.Min(maxSize * s.size, s.growth.clamp);
            emitter.minEmission = GhostEngineFxPower.EmissionRate(minEmission, s.emission);
            emitter.maxEmission = GhostEngineFxPower.EmissionRate(maxEmission, s.emission);
            emitter.minEnergy = minEnergy * s.energy;
            emitter.maxEnergy = maxEnergy * s.energy;
            emitter.localVelocity = localVelocity * s.speed;
            emitter.worldVelocity = worldVelocity * s.speed;
            emitter.shape1D = shape1D * s.shape;
            emitter.shape2D = shape2D * s.shape;
            emitter.shape3D = shape3D * s.shape;
            emitter.force = force * s.force;
            WriteForce(emitter.force, emitter.rndForce);
            instance.localPosition = restPosition + plume.offsetDirection * s.offset;
        }

        private void WriteForce(Vector3 centre, Vector3 spread)
        {
            ParticleSystem.ForceOverLifetimeModule module = system.forceOverLifetime;
            module.enabled = centre.sqrMagnitude > 0f || spread.sqrMagnitude > 0f;
            if (!module.enabled) return;
            Vector3 half = spread * 0.5f;
            module.x = new ParticleSystem.MinMaxCurve(centre.x - half.x, centre.x + half.x);
            module.y = new ParticleSystem.MinMaxCurve(centre.y - half.y, centre.y + half.y);
            module.z = new ParticleSystem.MinMaxCurve(centre.z - half.z, centre.z + half.z);
        }

        private void Update()
        {
            if (!EmitsLate(CurrentWarpMode(), plume.emitOnUpdate || settings.forceEmitOnUpdate)) Step();
        }

        private void LateUpdate()
        {
            if (EmitsLate(CurrentWarpMode(), plume.emitOnUpdate || settings.forceEmitOnUpdate)) Step();
        }

        /// <summary>
        /// Whether SmokeScreen emits after Unity's particle step (its <c>LateUpdate</c>), so a
        /// frame's new particles are drawn at age 0. It does so in the on-rails warp mode, which is
        /// the mode at 1x outside an atmosphere too; else it emits in <c>FixedUpdate</c>, before the
        /// step, unless the node asks for the late side. A flame of short-lived particles is a fifth
        /// shorter when this is a frame off.
        /// </summary>
        internal static bool EmitsLate(TimeWarp.Modes mode, bool asked) => asked || mode == TimeWarp.Modes.HIGH;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static TimeWarp.Modes CurrentWarpMode() => TimeWarp.WarpMode;

        private void Step()
        {
            if (emitter == null || system == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            bool spread = plume.decluster || settings.forceDecluster;
            int fresh = 0;
            if (emitter.emit && emitter.maxEnergy > 0f && emitter.maxEmission > 0)
            {
                pending += UnityEngine.Random.Range((float)emitter.minEmission, emitter.maxEmission) * dt;
                // A long frame after a hitch emits no more than the system can hold.
                int emitted = Math.Min((int)pending, plume.particleLimit);
                pending -= (int)pending;
                int before = system.particleCount;
                Vector2 disc = Vector2.zero;
                for (int i = 0; i < emitted; i++)
                {
                    // Every second particle goes opposite the one before it.
                    disc = i % 2 == 0 && now.cone != 0f ? UnityEngine.Random.insideUnitCircle * now.cone : -disc;
                    Emit(dt, disc, spread ? (float)i / emitted : 0f);
                }
                // A full system takes no more.
                fresh = system.particleCount - before;
            }
            int particles = system.particleCount;
            int thin = GhostSmokeScreenThinning.Count(Time.frameCount, particles, settings.particleLimit);
            if (particles <= GhostSmokeScreenThinning.Floor) thin = 0;
            if (thin != 0 || NeedsParticlePass(fresh, spread))
                GhostSmokeScreenThinning.Uncount(UpdateParticles(dt, fresh, spread, thin));
        }

        private bool NeedsParticlePass(int fresh, bool spread)
            => now.growth.Any || colours != null || (spread && fresh > 1)
               || (!emitter.useWorldSpace && (now.keepAcross != 1f || now.keepAlong != 1f))
               || (modelSizeEnd > 1f && emitter.maxSize * modelSizeEnd > now.growth.clamp);

        /// <param name="disc">Where in the cone's disc the particle is aimed.</param>
        /// <param name="lead">The share of the frame the particle is already under way for.</param>
        private void Emit(float dt, Vector2 disc, float lead)
        {
            Vector3 rnd = emitter.rndVelocity;
            Vector3 velocity = emitter.localVelocity + new Vector3(
                UnityEngine.Random.Range(-rnd.x, rnd.x),
                UnityEngine.Random.Range(-rnd.y, rnd.y),
                UnityEngine.Random.Range(-rnd.z, rnd.z));
            Vector3 position = ShapePoint();
            if (emitter.useWorldSpace)
            {
                velocity = emitter.worldVelocity + instance.TransformDirection(velocity);
                position = instance.TransformPoint(position) + dt * lead * velocity;
                if (worldSpace != null)
                    position -= UnityEngine.Random.value * dt * worldSpace.EmitterVelocity;
            }
            else
            {
                velocity += instance.InverseTransformDirection(emitter.worldVelocity);
                position += dt * lead * velocity;
                velocity = GhostSmokeScreenPlume.AimLocalVelocity(velocity, disc.x, disc.y);
                float ahead = now.ahead + (now.randomAhead != 0f ? UnityEngine.Random.Range(0f, now.randomAhead) : 0f);
                if (ahead != 0f) position += velocity.normalized * ahead;
            }
            if (now.velocityDisc != 0f)
            {
                Vector2 across = UnityEngine.Random.insideUnitCircle * now.velocityDisc;
                velocity += GhostSmokeScreenPlume.AcrossVelocity(velocity, across.x, across.y);
            }
            float life = UnityEngine.Random.Range(emitter.minEnergy, emitter.maxEnergy);
            float size = UnityEngine.Random.Range(emitter.minSize, emitter.maxSize);
            if (lead > 0f)
            {
                float age = dt * lead;
                size = now.growth.Step(size, age, MeanSize, age, now.growth.ClampAt(age / life, dt / life, modelSizeEnd));
            }
            Color color = emitter.doesAnimateColor ? Color.white : emitter.color;
            if (plume.recolours) color = colours != null ? now.tint.AtLife(colours, 0f) : now.tint.Apply(color);
            system.Emit(new ParticleSystem.EmitParams
            {
                position = position,
                velocity = velocity,
                rotation = emitter.rndRotation ? UnityEngine.Random.value * 360f : 0f,
                startLifetime = life,
                startSize = size,
                startColor = color
            }, 1);
        }

        private float MeanSize => 0.5f * (emitter.minSize + emitter.maxSize);

        private Vector3 ShapePoint()
        {
            switch (emitter.shape)
            {
                case KSPParticleEmitter.EmissionShape.Ellipsoid:
                    return Vector3.Scale(UnityEngine.Random.insideUnitSphere, emitter.shape3D);
                case KSPParticleEmitter.EmissionShape.Ellipse:
                    Vector2 disc = UnityEngine.Random.insideUnitCircle;
                    return new Vector3(disc.x * emitter.shape2D.x, 0f, disc.y * emitter.shape2D.y);
                case KSPParticleEmitter.EmissionShape.Sphere:
                    return UnityEngine.Random.insideUnitSphere * emitter.shape1D;
                case KSPParticleEmitter.EmissionShape.Cuboid:
                    Vector3 box = emitter.shape3D;
                    return new Vector3(UnityEngine.Random.Range(-box.x, box.x),
                        UnityEngine.Random.Range(-box.y, box.y), UnityEngine.Random.Range(-box.z, box.z));
                case KSPParticleEmitter.EmissionShape.Plane:
                    return new Vector3(UnityEngine.Random.Range(-emitter.shape2D.x, emitter.shape2D.x), 0f,
                        UnityEngine.Random.Range(-emitter.shape2D.y, emitter.shape2D.y));
                case KSPParticleEmitter.EmissionShape.Line:
                    return new Vector3(UnityEngine.Random.Range(-emitter.shape1D, emitter.shape1D) * 0.5f, 0f, 0f);
                case KSPParticleEmitter.EmissionShape.Ring:
                    float angle = UnityEngine.Random.Range(0f, (float)Math.PI * 2f);
                    return new Vector3(Mathf.Sin(angle) * emitter.shape2D.x, 0f, Mathf.Cos(angle) * emitter.shape2D.y);
                default:
                    return Vector3.zero;
            }
        }

        /// <summary>
        /// What SmokeScreen writes on every living particle each frame. Unity's own modules cannot do
        /// it: the terms read each particle's age in seconds, the plume's mean size and the multipliers
        /// of the moment, and particles of one plume live unequally long.
        /// </summary>
        /// <returns>How many particles it thinned away.</returns>
        private int UpdateParticles(float dt, int fresh, bool spread, int thin)
        {
            int count = system.particleCount;
            if (count == 0) return 0;
            int removed = 0;
            ParticleSystem.Particle[] buffer = system.GetParticleBuffer();
            float meanSize = MeanSize;
            bool slows = !emitter.useWorldSpace && (now.keepAcross != 1f || now.keepAlong != 1f);
            float across = GhostSmokeScreenPlume.Keep(now.keepAcross, dt);
            float along = GhostSmokeScreenPlume.Keep(now.keepAlong, dt);
            int firstFresh = count - fresh;
            for (int i = 0; i < count; i++)
            {
                ParticleSystem.Particle p = buffer[i];
                if (thin != 0 && GhostSmokeScreenThinning.RemovesNext(thin))
                {
                    p.remainingLifetime = 0f;
                    buffer[i] = p;
                    removed++;
                    continue;
                }
                if (spread && i >= firstFresh)
                    p.remainingLifetime -= GhostSmokeScreenPlume.DeclusterLifeLoss(i - firstFresh, fresh, dt);
                float life = p.startLifetime;
                float age = life - p.remainingLifetime;
                p.startSize = now.growth.Step(p.startSize, age, meanSize, dt,
                    now.growth.ClampAt(age / life, dt / life, modelSizeEnd));
                if (slows && i < firstFresh)
                {
                    Vector3 v = p.velocity;
                    p.velocity = new Vector3(v.x * across, v.y * across, v.z * along);
                }
                if (colours != null) p.startColor = now.tint.AtLife(colours, age / life);
                buffer[i] = p;
            }
            system.SetParticles(buffer, count);
            return removed;
        }

        internal bool RecoloursEachParticle => colours != null;

        internal int ParticleCount => system.particleCount;

        /// <summary>
        /// For the in-game test: the first living particle whose alpha the model's tinted keys cannot
        /// give, or that is drawn over the size limit; null when there is none.
        /// </summary>
        internal string DescribeWrongParticle(out int particles)
        {
            particles = system.particleCount;
            if (colours == null || particles == 0) return null;
            if (system.colorOverLifetime.enabled) return "Unity's own colour module is on as well";
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < colours.Length; i++)
            {
                float alpha = Mathf.Clamp01(now.tint.Apply(colours[i]).a);
                low = Math.Min(low, alpha);
                high = Math.Max(high, alpha);
            }
            ParticleSystem.Particle[] buffer = system.GetParticleBuffer();
            for (int i = 0; i < particles; i++)
            {
                // Thinned this frame; Unity drops it at its next step.
                if (buffer[i].remainingLifetime <= 0f) continue;
                float alpha = ((Color)buffer[i].startColor).a, size = buffer[i].GetCurrentSize(system);
                if (alpha < low - 0.01f || alpha > high + 0.01f)
                    return $"alpha {alpha:F3} is outside {low:F3} to {high:F3}";
                if (size > now.growth.clamp * 1.05f)
                    return $"size {size:F2} is over the limit {now.growth.clamp:F2}";
            }
            return null;
        }
    }
}
