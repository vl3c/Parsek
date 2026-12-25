using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>What SmokeScreen feeds its curves with (<c>MultiInputCurve.Inputs</c>, same order).</summary>
    internal struct GhostSmokeScreenInputs
    {
        internal const int Count = 6;

        internal float power;
        internal float density;
        internal float mach;
        /// <summary>The part's own temperature (K). Not recorded: the air's stands in for it.</summary>
        internal float partTemperature;
        internal float externalTemperature;
        /// <summary>Seconds on SmokeScreen's own clock; a ghost reads the curve at 0.</summary>
        internal float time;

        internal float At(int index)
        {
            switch (index)
            {
                case 0: return power;
                case 1: return density;
                case 2: return mach;
                case 3: return partTemperature;
                case 4: return externalTemperature;
                default: return time;
            }
        }
    }

    /// <summary>
    /// SmokeScreen's <c>MultiInputCurve</c> (2.9.1.0, decompiled). Values written on the node itself
    /// are the power curve; a sub-node of the same name gives one curve per input, plus a
    /// <c>log</c> one read at the input's log10. The curves multiply (missing reads 1) or, for the
    /// growth, offset and force terms, add (missing reads 0).
    /// </summary>
    internal sealed class GhostSmokeScreenCurve
    {
        internal static readonly string[] InputNames =
            { "power", "density", "mach", "parttemp", "externaltemp", "time" };

        private readonly bool additive;
        private readonly GhostFxCurve[] curves = new GhostFxCurve[GhostSmokeScreenInputs.Count];
        private readonly GhostFxCurve[] logCurves = new GhostFxCurve[GhostSmokeScreenInputs.Count];

        internal GhostSmokeScreenCurve(ConfigNode node, string name, bool additive = false)
        {
            this.additive = additive;
            float missing = additive ? 0f : 1f;
            ConfigNode inputs = node?.GetNode(name);
            for (int i = 0; i < curves.Length; i++)
            {
                // FXCurve.Load with no value of the name keeps a single value it already holds and
                // drops a keyed curve, so a sub-node without "power" keeps only a constant.
                bool onNode = i == 0 && (inputs == null || !inputs.HasValue(InputNames[0]))
                    && (inputs == null || node.GetValues(name).Length == 1);
                curves[i] = onNode
                    ? GhostFxCurve.Read(node, name, missing)
                    : GhostFxCurve.Read(inputs, InputNames[i], missing);
                string logName = "log" + InputNames[i];
                if (inputs != null && inputs.HasValue(logName))
                    logCurves[i] = GhostFxCurve.Read(inputs, logName, missing);
            }
        }

        internal float Value(in GhostSmokeScreenInputs inputs)
        {
            float value = additive ? 0f : 1f;
            for (int i = 0; i < curves.Length; i++)
            {
                float input = inputs.At(i);
                float term = curves[i].Value(input);
                value = additive ? value + term : value * term;
                if (logCurves[i] == null) continue;
                term = logCurves[i].Value((float)Math.Log10(input));
                value = additive ? value + term : value * term;
            }
            return value;
        }
    }

    /// <summary>What one plume's emitter runs on at one power and air.</summary>
    internal struct GhostSmokeScreenState
    {
        internal float emission;
        internal float energy;
        /// <summary>Particle size, velocity and emitter shape, each times the node's scale.</summary>
        internal float size;
        internal float speed;
        internal float shape;
        internal float force;
        /// <summary>Metres along the node's offset direction, from its localPosition.</summary>
        internal float offset;
        internal GhostSmokeScreenGrowth growth;
    }

    /// <summary>The size terms of <c>PersistentKSPShurikenEmitter.EmitterOnUpdate</c>.</summary>
    internal struct GhostSmokeScreenGrowth
    {
        internal float grow;
        internal float logGrow;
        internal float logGrowScale;
        internal float linGrow;
        /// <summary>The largest particle, metres.</summary>
        internal float clamp;

        internal bool Any => grow != 0f || logGrow != 0f || linGrow != 0f;

        /// <summary>One particle's size <paramref name="dt"/> seconds on.</summary>
        internal float Step(float size, float age, float meanSize, float dt)
        {
            if (grow != 0f) size *= (float)Math.Pow(1f + grow, dt);
            if (logGrow != 0f) size += dt * logGrow * logGrowScale / (1f + age * logGrow) * meanSize;
            if (linGrow != 0f) size += dt * linGrow * meanSize;
            // A shrinking plume (B9's flames at sea level) never turns a particle inside out.
            return size > 0f ? Math.Min(size, clamp) : 0f;
        }
    }

    /// <summary>
    /// One <c>MODEL_MULTI_SHURIKEN_PERSIST</c> node: the curves SmokeScreen's
    /// <c>ModelMultiShurikenPersistFX</c> sizes a plume by, and the arithmetic of its
    /// <c>UpdateEmitter</c> (2.9.1.0, decompiled). <see cref="GhostSmokeScreenEmitter"/> draws it.
    /// </summary>
    internal sealed class GhostSmokeScreenPlume
    {
        internal const string NodeType = "MODEL_MULTI_SHURIKEN_PERSIST";

        /// <summary>Keys that change the picture and are not drawn. B9 Aerospace uses none.</summary>
        private static readonly string[] UndrawnKeys =
        {
            "physical", "collide", "decluster", "singleEmitTimer", "randomInitalVelocityOffsetMaxRadius",
            "initalVelocityOffsetMaxRadius", "randConeEmit", "vRandPosOffset", "vPosOffset", "xyForce", "zForce",
            "alpha", "linAlphaDecay", "logAlphaDecay", "saturationMult", "brightnessMult", "alphaMult",
            "angle", "distance",
        };

        private readonly GhostSmokeScreenCurve emission, energy, speed, size, scale;
        private readonly GhostSmokeScreenCurve force, offset, grow, logGrow, logGrowScale, linGrow, clamp;
        private readonly float emissionMult;
        private readonly float sizeClamp;
        private readonly float fixedScale;

        /// <summary>Unit vector in the mount's frame; the asset moves along it by the offset curve.</summary>
        internal readonly Vector3 offsetDirection;
        internal readonly int particleLimit;
        /// <summary>The node's keys that are read by SmokeScreen and not drawn here.</summary>
        internal readonly List<string> undrawn = new List<string>();

        internal GhostSmokeScreenPlume(ConfigNode node)
        {
            emission = new GhostSmokeScreenCurve(node, "emission");
            energy = new GhostSmokeScreenCurve(node, "energy");
            speed = new GhostSmokeScreenCurve(node, "speed");
            size = new GhostSmokeScreenCurve(node, "size");
            scale = new GhostSmokeScreenCurve(node, "scale");
            force = new GhostSmokeScreenCurve(node, "force", true);
            offset = new GhostSmokeScreenCurve(node, "offset", true);
            grow = new GhostSmokeScreenCurve(node, "grow", true);
            logGrow = new GhostSmokeScreenCurve(node, "logGrow", true);
            logGrowScale = new GhostSmokeScreenCurve(node, "logGrowScale");
            linGrow = new GhostSmokeScreenCurve(node, "linGrow", true);
            // The same key is a field (50 when absent) and an additive power curve; a single value
            // is read by both.
            clamp = new GhostSmokeScreenCurve(node, "sizeClamp", true);
            sizeClamp = ReadFloat(node, "sizeClamp", 50f);
            emissionMult = ReadFloat(node, "emissionMult", 1f);
            fixedScale = ReadFloat(node, "fixedScale", 1f);
            particleLimit = Math.Max(1, (int)ReadFloat(node, "particleCountLimit", 1000f));
            // Not GhostVisualBuilder's parser: naming it here ties the whole ghost builder into the
            // recorder's type knot (test_archview).
            var forward = new Vector3(0f, 0f, 1f);
            Vector3 direction = WaterfallLightFxPlan.ParseVector3(node?.GetValue("offsetDirection"), forward);
            offsetDirection = direction.sqrMagnitude > 0f ? direction / direction.magnitude : forward;
            for (int i = 0; node != null && i < UndrawnKeys.Length; i++)
                if (node.HasValue(UndrawnKeys[i]) || node.HasNode(UndrawnKeys[i])) undrawn.Add(UndrawnKeys[i]);
        }

        private static float ReadFloat(ConfigNode node, string name, float missing)
        {
            string raw = node?.GetValue(name);
            return raw != null && float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                out float value) && !float.IsNaN(value) && !float.IsInfinity(value) ? value : missing;
        }

        /// <param name="partScale">The part's own size factor, which SmokeScreen reads off the
        /// resize module and multiplies the node's scale by.</param>
        internal GhostSmokeScreenState Evaluate(in GhostSmokeScreenInputs inputs, float partScale)
        {
            float metres = fixedScale * partScale;
            return new GhostSmokeScreenState
            {
                emission = emission.Value(inputs) * emissionMult,
                energy = energy.Value(inputs),
                size = size.Value(inputs) * metres,
                speed = speed.Value(inputs) * metres,
                shape = scale.Value(inputs) * metres,
                force = force.Value(inputs),
                offset = offset.Value(inputs) * metres,
                growth = new GhostSmokeScreenGrowth
                {
                    grow = grow.Value(inputs),
                    logGrow = logGrow.Value(inputs),
                    logGrowScale = logGrowScale.Value(inputs),
                    linGrow = linGrow.Value(inputs),
                    clamp = sizeClamp + clamp.Value(inputs)
                }
            };
        }

        /// <summary>
        /// The inputs of a ghost's plume. In a vacuum the air has no temperature and stock's external
        /// temperature is that of space (<c>PhysicsGlobals.spaceTemperature</c>, 4 K).
        /// </summary>
        internal static GhostSmokeScreenInputs InputsFor(float power, in GhostEngineAir air)
        {
            float temperature = Math.Max((float)air.temperature, SpaceTemperature);
            return new GhostSmokeScreenInputs
            {
                power = power,
                density = (float)air.density,
                mach = air.mach,
                partTemperature = temperature,
                externalTemperature = temperature
            };
        }

        internal const float SpaceTemperature = 4f;

        /// <summary>
        /// A new particle of a local-space plume. SmokeScreen aims it again after its random part is
        /// added: straight along the emitter's own Z, keeping the speed.
        /// </summary>
        internal static Vector3 AimLocalVelocity(Vector3 velocity) => new Vector3(0f, 0f, velocity.magnitude);
    }
}
