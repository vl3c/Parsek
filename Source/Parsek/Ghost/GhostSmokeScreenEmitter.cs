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
        private Vector3 shape3D, localVelocity, force;
        private GhostSmokeScreenGrowth growth;
        private float pending;

        /// <summary>
        /// Takes over the first emitter of a freshly cloned plume model. Call after
        /// <see cref="GhostVisualBuilder.StripKspFxControllers(GameObject, System.Collections.Generic.List{KspEmitterRef})"/>.
        /// Null when the model has no emitter.
        /// </summary>
        internal static GhostSmokeScreenEmitter Attach(
            GameObject fxInstance, GhostSmokeScreenPlume plume, float partScale)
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
            e.force = emitter.force;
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
            GhostSmokeScreenState s = plume.Evaluate(GhostSmokeScreenPlume.InputsFor(power, air), partScale);
            growth = s.growth;
            emitter.minSize = Math.Min(minSize * s.size, growth.clamp);
            emitter.maxSize = Math.Min(maxSize * s.size, growth.clamp);
            emitter.minEmission = GhostEngineFxPower.EmissionRate(minEmission, s.emission);
            emitter.maxEmission = GhostEngineFxPower.EmissionRate(maxEmission, s.emission);
            emitter.minEnergy = minEnergy * s.energy;
            emitter.maxEnergy = maxEnergy * s.energy;
            emitter.localVelocity = localVelocity * s.speed;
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
            if (!EmitsLate(CurrentWarpMode())) Step();
        }

        private void LateUpdate()
        {
            if (EmitsLate(CurrentWarpMode())) Step();
        }

        /// <summary>
        /// Whether SmokeScreen emits after Unity's particle step (its <c>LateUpdate</c>), so a
        /// frame's new particles are drawn at age 0. It does so in the on-rails warp mode, which is
        /// the mode at 1x outside an atmosphere too; else it emits in <c>FixedUpdate</c>, before the
        /// step. A flame of short-lived particles is a fifth shorter when this is a frame off.
        /// </summary>
        internal static bool EmitsLate(TimeWarp.Modes mode) => mode == TimeWarp.Modes.HIGH;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static TimeWarp.Modes CurrentWarpMode() => TimeWarp.WarpMode;

        private void Step()
        {
            if (emitter == null || system == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            int emitted = 0;
            if (emitter.emit && emitter.maxEnergy > 0f && emitter.maxEmission > 0)
            {
                pending += UnityEngine.Random.Range((float)emitter.minEmission, emitter.maxEmission) * dt;
                // A long frame after a hitch emits no more than the system can hold.
                emitted = Math.Min((int)pending, plume.particleLimit);
                pending -= (int)pending;
                for (int i = 0; i < emitted; i++) Emit(dt);
            }
            if (growth.Any) Grow(dt);
        }

        private void Emit(float dt)
        {
            Vector3 spread = emitter.rndVelocity;
            Vector3 velocity = emitter.localVelocity + new Vector3(
                UnityEngine.Random.Range(-spread.x, spread.x),
                UnityEngine.Random.Range(-spread.y, spread.y),
                UnityEngine.Random.Range(-spread.z, spread.z));
            Vector3 position = ShapePoint();
            if (emitter.useWorldSpace)
            {
                position = instance.TransformPoint(position);
                velocity = emitter.worldVelocity + instance.TransformDirection(velocity);
                if (worldSpace != null)
                    position -= UnityEngine.Random.value * dt * worldSpace.EmitterVelocity;
            }
            else
            {
                velocity = GhostSmokeScreenPlume.AimLocalVelocity(
                    velocity + instance.InverseTransformDirection(emitter.worldVelocity));
            }
            Color color = emitter.doesAnimateColor ? Color.white : emitter.color;
            system.Emit(new ParticleSystem.EmitParams
            {
                position = position,
                velocity = velocity,
                rotation = emitter.rndRotation ? UnityEngine.Random.value * 360f : 0f,
                startLifetime = UnityEngine.Random.Range(emitter.minEnergy, emitter.maxEnergy),
                startSize = UnityEngine.Random.Range(emitter.minSize, emitter.maxSize),
                startColor = color
            }, 1);
        }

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

        /// <summary>Unity's own size-over-life module cannot do this: the terms read each particle's
        /// age in seconds and the plume's mean size, and particles of one plume live unequally long.</summary>
        private void Grow(float dt)
        {
            int count = system.particleCount;
            if (count == 0) return;
            ParticleSystem.Particle[] buffer = system.GetParticleBuffer();
            float meanSize = 0.5f * (emitter.minSize + emitter.maxSize);
            for (int i = 0; i < count; i++)
            {
                float age = buffer[i].startLifetime - buffer[i].remainingLifetime;
                buffer[i].startSize = growth.Step(buffer[i].startSize, age, meanSize, dt);
            }
            system.SetParticles(buffer, count);
        }
    }
}
