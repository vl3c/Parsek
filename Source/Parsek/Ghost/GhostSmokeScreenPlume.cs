using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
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

        /// <summary>Whether it reads 1 (0 for an additive one) at any input.</summary>
        internal bool IsNeutral
        {
            get
            {
                float neutral = additive ? 0f : 1f;
                for (int i = 0; i < curves.Length; i++)
                    if (!curves[i].IsAlways(neutral) || (logCurves[i] != null && !logCurves[i].IsAlways(neutral)))
                        return false;
                return true;
            }
        }
    }

    /// <summary>
    /// SmokeScreen's settings for every plume (<c>SmokeScreenConfig</c>, 2.9.1.0). RealPlume sets the
    /// density exponent, which moves where a plume widens.
    /// </summary>
    internal struct GhostSmokeScreenSettings
    {
        internal const string AssemblyName = "SmokeScreen";
        internal const string ConfigTypeName = "SmokeScreen.SmokeScreenConfig";
        internal const string LimitField = "maximumActiveParticles";
        private const string NodeName = "SmokeScreen";

        internal float densityExponent;
        internal bool forceEmitOnUpdate;
        internal bool forceDecluster;
        /// <summary>How many particles all plumes together may show before they are thinned.</summary>
        internal int particleLimit;

        internal static GhostSmokeScreenSettings Default
            => new GhostSmokeScreenSettings { densityExponent = 1f, particleLimit = 8000 };

        internal static GhostSmokeScreenSettings Read(ConfigNode node)
        {
            GhostSmokeScreenSettings s = Default;
            s.densityExponent = GhostSmokeScreenPlume.ReadFloat(node, "atmDensityExp", 1f);
            s.forceEmitOnUpdate = GhostSmokeScreenPlume.ReadBool(node, "forceEmitOnUpdate");
            s.forceDecluster = GhostSmokeScreenPlume.ReadBool(node, "forceDecluster");
            s.particleLimit = Math.Max(1,
                (int)GhostSmokeScreenPlume.ReadFloat(node, LimitField, Default.particleLimit));
            return s;
        }

        /// <summary>From the mod's own settings object. A field it lacks keeps its default.</summary>
        internal static GhostSmokeScreenSettings ReadLive(object config)
        {
            GhostSmokeScreenSettings s = Default;
            if (Field(config, "atmDensityExp") is float exponent) s.densityExponent = exponent;
            if (Field(config, "forceEmitOnUpdate") is bool late) s.forceEmitOnUpdate = late;
            if (Field(config, "forceDecluster") is bool decluster) s.forceDecluster = decluster;
            if (Field(config, LimitField) is int limit) s.particleLimit = Math.Max(1, limit);
            return s;
        }

        /// <summary>The mod's own settings object, or null.</summary>
        internal static object LiveConfig()
            => LoadedMods.Find(AssemblyName)?.assembly.GetType(ConfigTypeName)
                ?.GetField("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);

        private static object Field(object config, string name)
            => config.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(config);

        /// <summary>
        /// The settings in force. The mod's own object holds what the player set in its window; it
        /// exists from the first flight scene on, and before that the loaded config is read.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static GhostSmokeScreenSettings Loaded()
        {
            try
            {
                object live = LiveConfig();
                if (live != null) return ReadLive(live);
                ConfigNode[] nodes = GameDatabase.Instance != null
                    ? GameDatabase.Instance.GetConfigNodes(NodeName) : null;
                return Read(nodes != null && nodes.Length > 0 ? nodes[0] : null);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("GhostVisual", "smokescreen-settings-unreadable",
                    $"SmokeScreen settings not read, plumes use its defaults: {ex.GetType().Name}: {ex.Message}", 60.0);
                return Default;
            }
        }
    }

    /// <summary>
    /// SmokeScreen's limit on the particles of all plumes together (<c>SmokeScreenConfig.UpdateParticlesCount</c>
    /// and the cull in <c>PersistentKSPShurikenEmitter</c>, 2.9.1.0), counted over the replays alone:
    /// a replay never thins a real plume, and is drawn as thin as the real ship was.
    /// </summary>
    internal static class GhostSmokeScreenThinning
    {
        /// <summary>A plume of this many particles or fewer is never thinned (<c>decimateFloor</c>).</summary>
        internal const int Floor = 30;

        private static int lastFrame;
        private static int counted;
        private static int step;
        private static uint counter;

        /// <summary>
        /// Adds one plume's particles to the frame's count and returns the frame's step, which comes
        /// from the count of the frame before. See <see cref="StepFor"/>.
        /// </summary>
        internal static int Count(int frame, int particles, int limit)
        {
            if (frame != lastFrame)
            {
                step = frame == lastFrame + 1 ? StepFor(counted, limit) : 0;
                counted = 0;
                lastFrame = frame;
            }
            counted += particles;
            return step;
        }

        /// <summary>
        /// Takes the particles removed after <see cref="Count"/> out of the frame's count. SmokeScreen counts
        /// after Unity has dropped them; counted here, the same excess would be removed twice.
        /// </summary>
        internal static void Uncount(int removed) => counted -= removed;

        /// <summary>0 thins nothing, n removes every n-th particle, -n keeps only every n-th.</summary>
        internal static int StepFor(int particles, int limit)
        {
            int over = particles - limit;
            if (over <= 0) return 0;
            return over < limit ? particles / (over + 1) : -particles / limit;
        }

        internal static bool RemovesNext(int step) => Removes(step, ++counter);

        internal static bool Removes(int step, uint index)
            => step > 0 ? index % step == 0 : step < 0 && index % -step != 0;
    }

    /// <summary>The multipliers SmokeScreen puts on a particle's colour.</summary>
    internal struct GhostSmokeScreenTint
    {
        internal float saturation;
        internal float brightness;
        internal float alpha;

        /// <summary>
        /// SmokeScreen goes through hue, saturation and value; the way back is linear in each
        /// channel, so the hue is not needed.
        /// </summary>
        internal Color Apply(Color c)
        {
            float value = Math.Max(c.r, Math.Max(c.g, c.b));
            float grey = value * (1f - saturation);
            return new Color(
                brightness * (grey + saturation * c.r),
                brightness * (grey + saturation * c.g),
                brightness * (grey + saturation * c.b),
                c.a * alpha);
        }

        /// <summary>The model's five colours at a fraction of a particle's life, tinted.</summary>
        internal Color AtLife(Color[] keys, float life)
        {
            float at = life > 0f ? Math.Min(life, 1f) * 4f : 0f;
            int i = Math.Min((int)at, 3);
            float u = at - i;
            Color a = keys[i], b = keys[i + 1];
            return Apply(new Color(a.r + (b.r - a.r) * u, a.g + (b.g - a.g) * u,
                a.b + (b.b - a.b) * u, a.a + (b.a - a.a) * u));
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
        internal GhostSmokeScreenTint tint;
        /// <summary>The cone new particles of a local-space plume leave in: the tangent of its half angle.</summary>
        internal float cone;
        /// <summary>Metres a new local-space particle starts ahead, at random and always.</summary>
        internal float randomAhead, ahead;
        /// <summary>Radius (m/s) of the disc a new particle's velocity is moved in, across its path.</summary>
        internal float velocityDisc;
        /// <summary>What a local-space particle keeps of its speed across and along the plume in 0.02 s.</summary>
        internal float keepAcross, keepAlong;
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

        /// <summary>
        /// The largest start size that draws no particle over the clamp until the next step. The
        /// model's own size over life multiplies the start size: Unity's ease from 1 to
        /// <paramref name="modelEnd"/>.
        /// </summary>
        internal float ClampAt(float life, float step, float modelEnd)
        {
            if (modelEnd == 1f) return clamp;
            float curve = Math.Max(ModelSizeAt(life, modelEnd), ModelSizeAt(life + step, modelEnd));
            return curve > 0.001f ? clamp / curve : clamp;
        }

        private static float ModelSizeAt(float life, float modelEnd)
        {
            float u = life > 0f ? Math.Min(life, 1f) : 0f;
            return 1f + (modelEnd - 1f) * u * u * (3f - 2f * u);
        }

        /// <summary>One particle's size <paramref name="dt"/> seconds on.</summary>
        internal float Step(float size, float age, float meanSize, float dt, float largest)
        {
            if (grow != 0f) size *= (float)Math.Pow(1f + grow, dt);
            if (logGrow != 0f) size += dt * logGrow * logGrowScale / (1f + age * logGrow) * meanSize;
            if (linGrow != 0f) size += dt * linGrow * meanSize;
            // SmokeScreen has no floor at zero: a shrinking particle grows again as a mirrored one, the
            // faint dark tail RealPlume's plume boundary draws past the flame at sea level. The log
            // term of a negative curve has a pole, where the mod's size is no number to draw.
            return float.IsNaN(size) || float.IsNegativeInfinity(size) ? 0f : Math.Min(size, largest);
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

        /// <summary>Keys that change the picture and are not drawn. B9 Aerospace uses none, and
        /// RealPlume only the first two, on two sounding rockets.</summary>
        private static readonly string[] UndrawnSwitches = { "physical", "collide" };
        private static readonly string[] UndrawnKeys = { "singleEmitTimer", "alpha", "linAlphaDecay", "logAlphaDecay" };
        /// <summary>The size limit by the camera's angle and distance; RealPlume writes them, always 1.</summary>
        private static readonly string[] UndrawnCameraCurves = { "angle", "distance" };

        private readonly GhostSmokeScreenCurve emission, energy, speed, size, scale;
        private readonly GhostSmokeScreenCurve force, offset, grow, logGrow, logGrowScale, linGrow, clamp;
        private readonly GhostSmokeScreenCurve saturation, brightness, alpha;
        private readonly GhostSmokeScreenCurve cone, randomAhead, ahead, velocityDisc, keepAcross, keepAlong;
        private readonly float randomVelocityDisc;
        private readonly float emissionMult;
        private readonly float sizeClamp;
        private readonly float fixedScale;

        /// <summary>Unit vector in the mount's frame; the asset moves along it by the offset curve.</summary>
        internal readonly Vector3 offsetDirection;
        internal readonly int particleLimit;
        /// <summary>Emits after Unity's particle step whatever the warp mode.</summary>
        internal readonly bool emitOnUpdate;
        /// <summary>Spreads the particles of one frame along the way they would have come.</summary>
        internal readonly bool decluster;
        /// <summary>Whether the node changes the model's colours at all.</summary>
        internal readonly bool recolours;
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
            saturation = new GhostSmokeScreenCurve(node, "saturationMult");
            brightness = new GhostSmokeScreenCurve(node, "brightnessMult");
            alpha = new GhostSmokeScreenCurve(node, "alphaMult");
            recolours = !saturation.IsNeutral || !brightness.IsNeutral || !alpha.IsNeutral;
            cone = new GhostSmokeScreenCurve(node, "randConeEmit", true);
            randomAhead = new GhostSmokeScreenCurve(node, "vRandPosOffset", true);
            ahead = new GhostSmokeScreenCurve(node, "vPosOffset", true);
            // SmokeScreen's own spelling: a field and a curve that add up.
            randomVelocityDisc = ReadFloat(node, "randomInitalVelocityOffsetMaxRadius", 0f);
            velocityDisc = new GhostSmokeScreenCurve(node, "initalVelocityOffsetMaxRadius", true);
            keepAcross = new GhostSmokeScreenCurve(node, "xyForce");
            keepAlong = new GhostSmokeScreenCurve(node, "zForce");
            emitOnUpdate = ReadBool(node, "emitOnUpdate");
            decluster = ReadBool(node, "decluster");
            particleLimit = Math.Max(1, (int)ReadFloat(node, "particleCountLimit", 1000f));
            // Not GhostVisualBuilder's parser: naming it here ties the whole ghost builder into the
            // recorder's type knot (test_archview).
            var forward = new Vector3(0f, 0f, 1f);
            Vector3 direction = WaterfallLightFxPlan.ParseVector3(node?.GetValue("offsetDirection"), forward);
            offsetDirection = direction.sqrMagnitude > 0f ? direction / direction.magnitude : forward;
            if (node == null) return;
            foreach (string key in UndrawnSwitches)
                if (ReadBool(node, key)) undrawn.Add(key);
            foreach (string key in UndrawnKeys)
                if (node.HasValue(key) || node.HasNode(key)) undrawn.Add(key);
            foreach (string key in UndrawnCameraCurves)
                if (!GhostFxCurve.Read(node, key).IsAlways(1f)) undrawn.Add(key);
        }

        internal static bool ReadBool(ConfigNode node, string name)
            => bool.TryParse(node?.GetValue(name)?.Trim(), out bool value) && value;

        internal static float ReadFloat(ConfigNode node, string name, float missing)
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
                },
                tint = new GhostSmokeScreenTint
                {
                    saturation = saturation.Value(inputs),
                    brightness = brightness.Value(inputs),
                    alpha = alpha.Value(inputs)
                },
                cone = cone.Value(inputs),
                randomAhead = randomAhead.Value(inputs),
                ahead = ahead.Value(inputs),
                velocityDisc = randomVelocityDisc + velocityDisc.Value(inputs),
                keepAcross = keepAcross.Value(inputs),
                keepAlong = keepAlong.Value(inputs)
            };
        }

        /// <summary>
        /// The inputs of a ghost's plume. In a vacuum the air has no temperature and stock's external
        /// temperature is that of space (<c>PhysicsGlobals.spaceTemperature</c>, 4 K).
        /// </summary>
        internal static GhostSmokeScreenInputs InputsFor(float power, in GhostEngineAir air, float densityExponent)
        {
            float temperature = Math.Max((float)air.temperature, SpaceTemperature);
            return new GhostSmokeScreenInputs
            {
                power = power,
                density = densityExponent == 1f
                    ? (float)air.density : (float)Math.Pow((float)air.density, densityExponent),
                mach = air.mach,
                partTemperature = temperature,
                externalTemperature = temperature
            };
        }

        internal const float SpaceTemperature = 4f;

        /// <summary>
        /// A new particle of a local-space plume. SmokeScreen aims it again after its random part is
        /// added: along the emitter's own Z, tilted by its place in the cone's disc, keeping the speed.
        /// </summary>
        internal static Vector3 AimLocalVelocity(Vector3 velocity, float discX = 0f, float discY = 0f)
            => new Vector3(discX, discY, 1f) * (velocity.magnitude
                / (float)Math.Sqrt(1.0 + (double)discX * discX + (double)discY * discY));

        /// <summary>A step across the velocity, to a point of a disc centred on its tip.</summary>
        internal static Vector3 AcrossVelocity(Vector3 velocity, float discX, float discY)
        {
            float speed = velocity.magnitude;
            if (!(speed > 0f)) return new Vector3(discX, discY, 0f);
            Vector3 along = velocity / speed;
            Vector3 side = Vector3.Cross(along,
                Math.Abs(along.z) < 0.9f ? new Vector3(0f, 0f, 1f) : new Vector3(1f, 0f, 0f));
            side /= side.magnitude;
            return side * discX + Vector3.Cross(along, side) * discY;
        }

        /// <summary>
        /// The share of its speed a particle keeps in <paramref name="dt"/> seconds. The curve is
        /// written for one physics step of 0.02 s.
        /// </summary>
        internal static float Keep(float perStep, float dt)
            => perStep == 1f ? 1f : (float)Math.Pow(Math.Max(perStep, 0f), dt * 50f);

        /// <summary>
        /// The seconds SmokeScreen takes off the life of the frame's <paramref name="index"/>th new
        /// particle. It counts them from the last one, so the first, which has moved least, loses most.
        /// </summary>
        internal static float DeclusterLifeLoss(int index, int emitted, float dt)
            => dt * (emitted - 1 - index) / emitted;
    }
}
