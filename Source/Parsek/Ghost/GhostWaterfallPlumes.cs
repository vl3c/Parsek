using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>One drive of one built plume instance: what it writes and what it last wrote.</summary>
    internal sealed class WaterfallPlumeDrive
    {
        public WaterfallPlumeDrivePlan plan;
        public Transform transform;
        public Renderer renderer;
        public Material material;
        public Light light;
        public int propertyId;
        /// <summary>The built value every evaluation starts from.</summary>
        public Vector4 initial;
        public Vector4 last;
        public bool written;
        public bool drawn;
    }

    /// <summary>One plume effect under one nozzle of a ghost part.</summary>
    internal sealed class WaterfallPlumeInstance
    {
        public WaterfallPlumeEffectPlan plan;
        /// <summary>Which of the effect's parents it sits under: the value it takes of a
        /// controller with one value a nozzle.</summary>
        public int index;
        /// <summary>The template's x scale, which Waterfall multiplies a light's numbers by.</summary>
        public float lightScale = 1f;
        public GameObject root;
        public WaterfallPlumeDrive[] intensity = new WaterfallPlumeDrive[0];
        public WaterfallPlumeDrive[] others = new WaterfallPlumeDrive[0];
        /// <summary>Its renderers and lights no intensity drive switches; hidden and shown whole.</summary>
        public List<Renderer> plainRenderers = new List<Renderer>();
        public List<Light> plainLights = new List<Light>();
        /// <summary>It has some of those, which stay on the screen while every intensity drive is dark:
        /// their drives keep writing.</summary>
        public bool plain;
        /// <summary>By drive group: hidden by an intensity drive, and missed an update while hidden.</summary>
        public bool[] groupHidden = new bool[0];
        public bool[] groupStale = new bool[0];
        public bool visible;
        /// <summary>Taken off the screen whole (a suppressed ghost, or a near-only effect far away).</summary>
        public bool hidden;
    }

    /// <summary>The live value of one controller of a set.</summary>
    internal sealed class WaterfallPlumeController
    {
        public WaterfallControllerPlan plan;
        public float[] values = new float[1];
        public EngineGhostInfo engine;
        public RcsGhostInfo rcs;
        /// <summary>RCS: the recorded nozzle index of each value.</summary>
        public int[] nozzles;
        public int engineModuleIndex = -1;
        /// <summary>RunTime: every engine of the part. EngineMode: those of its list, in order.</summary>
        public int[] engineModuleIndices;
        public EngineGhostInfo[] engines;
        public int rcsModuleIndex = -1;
        /// <summary>Pushed: what the engine's own module last set.</summary>
        public float pushed;
        public float speedX;
        public float speedY;
        public float seed;
    }

    /// <summary>A plume renderer the camera-depth sort orders.</summary>
    internal struct WaterfallSortedPlume
    {
        public Renderer renderer;
        public Material material;
        public bool alpha;
    }

    /// <summary>The plumes of one ModuleWaterfallFX of one ghost part.</summary>
    internal sealed class WaterfallPlumeSet
    {
        public uint partPersistentId;
        public string partName;
        public WaterfallPlumeModulePlan plan;
        public WaterfallPlumeController[] controllers = new WaterfallPlumeController[0];
        public List<WaterfallPlumeInstance> instances = new List<WaterfallPlumeInstance>();
        public List<Material> materials = new List<Material>();
        /// <summary>The materials the camera-depth sort orders; empty when the set has none that
        /// blend by alpha.</summary>
        public List<WaterfallSortedPlume> sorted = new List<WaterfallSortedPlume>();
        public bool mixedBlend;
        /// <summary>Transforms the config names that its model does not have: what they carry is not drawn right.</summary>
        public int missingTargets;
        public bool snap = true;
        public bool anyVisible;
        public uint random = 1u;
    }

    /// <summary>What a frame of a ghost's plumes reads.</summary>
    internal struct WaterfallPlumeFrame
    {
        public float deltaTime;
        public float now;
        /// <summary>The recorded UT the ghost is drawn at; an ignition or flameout curve reads it.</summary>
        public double ut;
        public float air;
        public float mach;
        /// <summary>Metres a second over the ground; NaN where the replay does not know it, which
        /// leaves the last one.</summary>
        public float speed;
        /// <summary>Metres from the render camera; NaN unknown (drawn as near).</summary>
        public double distance;
        /// <summary>Mathf.PerlinNoise; null in a test reads the middle of the noise.</summary>
        public Func<float, float, float> perlin;
    }

    /// <summary>
    /// The Waterfall engine and thruster plumes of a ghost (todo GHOST-WATERFALL-PLUMES). Pulled,
    /// not pushed: once a drawn frame every controller reads the power the part events already put
    /// on the engine or RCS info, so no event site knows of plumes. A set whose engine is off and
    /// whose plume has died down costs one comparison a controller.
    /// The evaluation is Waterfall's own: <c>ModuleWaterfallFX.LateUpdate</c>,
    /// <c>WaterfallEffect.Update</c>, the controllers' <c>UpdateSingleValue</c> and the
    /// integrators' <c>Update</c> / <c>Apply</c> (decompiled, version 0.11).
    /// </summary>
    internal sealed class GhostWaterfallPlumes
    {
        public List<WaterfallPlumeSet> sets = new List<WaterfallPlumeSet>();
        /// <summary>The engines that burn in pulses, which set the plumes' custom controllers.</summary>
        public List<GhostPulseEngine> pulses = new List<GhostPulseEngine>();
        public bool usesAir;
        /// <summary>A plume plays an ignition or flameout curve or counts the running time, so the
        /// engines' start and stop times are kept (<see cref="GhostPlaybackLogic.BindEngineEdges(GhostPlaybackState, IPlaybackTrajectory)"/>).</summary>
        public bool usesEngineEvents;
        /// <summary>The recording the ghost replays begins at a split.</summary>
        public bool startsAtSplit;
        public bool hidden;
        public bool hdr;
        // The cost line: the work since the last one.
        public long ticks;
        public long worstTicks;
        public int frames;
        public long written;
        public float lastReport = float.NaN;

        /// <summary>The plumes of a finished build, which starts hidden; null for none.</summary>
        internal static GhostWaterfallPlumes From(List<WaterfallPlumeSet> sets, List<GhostPulseEngine> pulses = null)
        {
            bool any = pulses != null && pulses.Count > 0;
            if (sets == null || (sets.Count == 0 && !any)) return null;
            var plumes = new GhostWaterfallPlumes { sets = sets, hidden = true };
            if (any) plumes.pulses = pulses;
            for (int i = 0; i < sets.Count; i++)
            {
                plumes.usesAir |= sets[i].plan.usesAir;
                for (int c = 0; c < sets[i].controllers.Length; c++)
                    plumes.usesEngineEvents |= sets[i].controllers[c].plan.input == WaterfallPlumeInput.EngineEvent
                        || sets[i].controllers[c].plan.input == WaterfallPlumeInput.RunTime;
            }
            return plumes;
        }
    }

    /// <summary>The per-frame half of <see cref="GhostWaterfallPlumes"/>: no Unity call outside the
    /// component writers, so a test drives a set with no components.</summary>

    internal static class WaterfallPlumeEval
    {
        /// <summary>Waterfall <c>Utils.ApproximatelyEqual</c>.</summary>
        internal const float Epsilon = 0.0001f;
        /// <summary>A smaller move of the air or the mach is not followed: while the plume is lit,
        /// and while it is dark.</summary>
        internal const float AirEpsilonLit = 0.002f;
        internal const float AirEpsilonDark = 0.02f;
        /// <summary>The same for the speed, in metres a second.</summary>
        internal const float SpeedEpsilonLit = 1f;
        internal const float SpeedEpsilonDark = 20f;
        /// <summary>Heat shimmer and plume lights are left out beyond this many metres: stock
        /// Waterfall sorts to the same distance.</summary>
        internal const double NearOnlyMeters = 1000.0;

        /// <summary>
        /// One frame of a set. Returns the number of values written; <paramref name="force"/>
        /// evaluates everything (a first frame, or one after the ghost was hidden).
        /// </summary>
        internal static int Update(WaterfallPlumeSet set, WaterfallPlumeFrame frame)
        {
            bool force = set.snap;
            ulong changed = UpdateSources(set, frame, force);
            set.snap = false;
            if (force) changed = ulong.MaxValue;
            if (changed == 0UL && !set.anyVisible) return 0;
            UpdateRandoms(set, frame);

            bool far = frame.distance > NearOnlyMeters;
            int written = 0;
            bool any = false;
            for (int i = 0; i < set.instances.Count; i++)
            {
                WaterfallPlumeInstance instance = set.instances[i];
                if (instance.plan.nearOnly && far)
                {
                    if (!instance.hidden) Hide(instance);
                    continue;
                }
                bool all = force || instance.hidden;
                if (instance.hidden) Show(instance);
                written += UpdateInstance(set, instance, all ? ulong.MaxValue : changed, all);
                any |= instance.visible;
            }
            set.anyVisible = any;
            return written;
        }

        private static ulong UpdateSources(WaterfallPlumeSet set, WaterfallPlumeFrame frame, bool snap)
        {
            ulong changed = 0UL;
            float airStep = set.anyVisible ? AirEpsilonLit : AirEpsilonDark;
            for (int c = 0; c < set.controllers.Length; c++)
            {
                WaterfallPlumeController controller = set.controllers[c];
                bool moved;
                switch (controller.plan.input)
                {
                    case WaterfallPlumeInput.Throttle:
                    case WaterfallPlumeInput.EngineOn:
                    case WaterfallPlumeInput.Thrust:
                    {
                        float power = controller.engine != null ? controller.engine.currentPower : 0f;
                        if (controller.plan.input == WaterfallPlumeInput.EngineOn) power = power > 0f ? 1f : 0f;
                        bool ramps = controller.plan.input != WaterfallPlumeInput.Thrust;
                        moved = Move(controller, 0, power, frame.deltaTime, snap || !ramps);
                        break;
                    }
                    case WaterfallPlumeInput.Pushed:
                        moved = controller.values[0] != controller.pushed;
                        controller.values[0] = controller.pushed;
                        break;
                    case WaterfallPlumeInput.RunTime:
                        moved = UpdateRunTime(controller, frame.ut);
                        break;
                    case WaterfallPlumeInput.EngineMode:
                        moved = UpdateEngineMode(controller);
                        break;
                    case WaterfallPlumeInput.EngineEvent:
                        moved = UpdateEvent(controller, frame.ut);
                        break;
                    case WaterfallPlumeInput.Rcs:
                        moved = UpdateRcs(controller, frame.deltaTime, snap);
                        break;
                    case WaterfallPlumeInput.Speed:
                        moved = !float.IsNaN(frame.speed) && Follow(controller, frame.speed,
                            set.anyVisible ? SpeedEpsilonLit : SpeedEpsilonDark, snap);
                        break;
                    case WaterfallPlumeInput.Air:
                        moved = Follow(controller, frame.air, airStep, snap);
                        break;
                    case WaterfallPlumeInput.Mach:
                        moved = Follow(controller, frame.mach, airStep, snap);
                        break;
                    case WaterfallPlumeInput.Remap:
                        moved = UpdateRemap(set, controller, frame.deltaTime, snap);
                        break;
                    default:
                        moved = false;
                        break;
                }
                if (moved) changed |= 1UL << c;
            }
            return changed;
        }

        /// <summary>Mathf.MoveTowards.</summary>
        internal static float MoveTowards(float current, float target, float maxDelta)
            => Math.Abs(target - current) <= maxDelta
                ? target : current + Math.Sign(target - current) * maxDelta;

        private static bool Move(WaterfallPlumeController controller, int i, float target, float dt, bool snap)
        {
            float current = controller.values[i];
            if (current == target) return false;
            float rate = target > current ? controller.plan.responseRateUp : controller.plan.responseRateDown;
            controller.values[i] = snap ? target : MoveTowards(current, target, rate * dt);
            return controller.values[i] != current;
        }

        private static bool Follow(WaterfallPlumeController controller, float target, float smallest, bool snap)
        {
            float step = Math.Abs(target - controller.values[0]);
            if (step == 0f || (!snap && step < smallest)) return false;
            controller.values[0] = target;
            return true;
        }

        /// <summary>Where the count of <see cref="WaterfallPlumeInput.RunTime"/> stops.</summary>
        internal const float RunTimeEndSeconds = 10f;

        private static int FirstRunning(EngineGhostInfo[] engines)
        {
            for (int i = 0; engines != null && i < engines.Length; i++)
                if (engines[i] != null && engines[i].currentPower > 0f) return i;
            return -1;
        }

        // Read, like an engine event, from the recorded time of the first ignition; the count is over for an
        // engine whose first start the recording does not hold.
        private static bool UpdateRunTime(WaterfallPlumeController controller, double ut)
        {
            float at = 0f;
            for (int i = 0; controller.engines != null && i < controller.engines.Length; i++)
            {
                if (controller.engines[i] == null || !controller.engines[i].edge.everLit) continue;
                double age = ut - controller.engines[i].edge.firstStartUT;
                at = Math.Max(at, age < RunTimeEndSeconds ? (float)Math.Max(age, 0.0) : RunTimeEndSeconds);
            }
            if (at == controller.values[0]) return false;
            controller.values[0] = at;
            return true;
        }

        // The mode itself is not recorded: it shows only while its engines run. With all of them off the
        // last one stays, for the end of the flame.
        private static bool UpdateEngineMode(WaterfallPlumeController controller)
        {
            int first = FirstRunning(controller.engines);
            if (first < 0 || controller.values[0] == first / 2f) return false;
            controller.values[0] = first / 2f;
            return true;
        }

        // EngineEventController.CheckStateChange: the curve plays from 0 when the engine starts (or
        // stops) and the controller goes back to the curve's first value past eventDuration. Read at the
        // recorded seconds since that moment; an engine whose start the recording does not hold plays none.
        private static bool UpdateEvent(WaterfallPlumeController controller, double ut)
        {
            EngineGhostInfo engine = controller.engine;
            double age = engine != null
                ? engine.edge.SecondsSince(controller.plan.onIgnition, ut) : double.NaN;
            float at = age >= 0.0 && age <= controller.plan.eventDuration ? (float)age : 0f;
            float value = WaterfallLightFxPlan.EvaluateCurve(controller.plan.curve, at);
            if (Math.Abs(value - controller.values[0]) < Epsilon) return false;
            controller.values[0] = value;
            return true;
        }

        private static bool UpdateRcs(WaterfallPlumeController controller, float dt, bool snap)
        {
            RcsGhostInfo info = controller.rcs;
            bool moved = false;
            int lit = info != null ? LitNozzles(controller.nozzles, info.nozzleMask) : 0;
            for (int i = 0; i < controller.values.Length; i++)
            {
                float target = info == null ? 0f : RcsNozzleValue(
                    info.currentPower, info.recordedNozzles, controller.values.Length, lit,
                    IsLit(controller.nozzles, i, info.nozzleMask));
                moved |= Move(controller, i, target, dt, snap);
            }
            return moved;
        }

        private static bool IsLit(int[] nozzles, int i, int mask)
            => nozzles != null && i < nozzles.Length && nozzles[i] < 31 && (mask & (1 << nozzles[i])) != 0;

        private static int LitNozzles(int[] nozzles, int mask)
        {
            if (mask <= 0 || nozzles == null) return 0;
            int count = 0;
            for (int i = 0; i < nozzles.Length; i++)
                if (IsLit(nozzles, i, mask)) count++;
            return count;
        }

        /// <summary>
        /// Pure: <c>thrustForces[i] / thrusterPower</c> of one nozzle. The recording holds the mean
        /// over every nozzle of the module and, with more than one, which fired; with none known
        /// the mean is spread over the active ones.
        /// </summary>
        internal static float RcsNozzleValue(float recordedPower, int recordedNozzles, int activeNozzles,
            int litNozzles, bool lit)
        {
            if (!(recordedPower > 0f)) return 0f;
            if (litNozzles > 0 && !lit) return 0f;
            int share = litNozzles > 0 ? litNozzles : Math.Max(activeNozzles, 1);
            return Math.Min(1f, recordedPower * Math.Max(recordedNozzles, 1) / share);
        }

        private static bool UpdateRemap(WaterfallPlumeSet set, WaterfallPlumeController controller, float dt, bool snap)
        {
            if (controller.plan.sourceIndex < 0) return false;
            float source = ReadValue(set.controllers[controller.plan.sourceIndex], 0);
            float target = WaterfallLightFxPlan.EvaluateCurve(controller.plan.curve, source);
            float rate = target > controller.values[0]
                ? controller.plan.responseRateUp : controller.plan.responseRateDown;
            return Move(controller, 0, target, dt, snap || !(rate > 0f));
        }

        private static void UpdateRandoms(WaterfallPlumeSet set, WaterfallPlumeFrame frame)
        {
            for (int c = 0; c < set.controllers.Length; c++)
            {
                WaterfallPlumeController controller = set.controllers[c];
                WaterfallControllerPlan plan = controller.plan;
                if (plan.input != WaterfallPlumeInput.Random) continue;
                if (plan.perlin)
                {
                    float noise = frame.perlin == null ? 0.5f : frame.perlin(
                        controller.seed + frame.now * controller.speedX,
                        controller.seed + frame.now * controller.speedY);
                    controller.values[0] = noise * (plan.scale - plan.minimum) + plan.minimum;
                }
                else
                {
                    controller.values[0] = plan.range.x + NextRandom(ref set.random) * (plan.range.y - plan.range.x);
                }
            }
        }

        /// <summary>A number in [0, 1) (xorshift): the ghost draws from its own row, so it never
        /// moves the game's.</summary>
        internal static float NextRandom(ref uint state)
        {
            if (state == 0u) state = 1u;
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0xFFFFFFu) / 16777216f;
        }

        private static float ReadValue(WaterfallPlumeController controller, int index)
        {
            float[] values = controller.values;
            if (values.Length == 0) return 0f;
            return values[values.Length > 1 && index < values.Length ? index : 0];
        }

        private static int UpdateInstance(WaterfallPlumeSet set, WaterfallPlumeInstance instance, ulong changed, bool force)
        {
            int written = 0;
            bool visible = instance.intensity.Length == 0;
            for (int d = 0; d < instance.intensity.Length; d++)
            {
                WaterfallPlumeDrive drive = instance.intensity[d];
                if (force || drive.plan.hasRandom || (drive.plan.mask & changed) != 0UL)
                {
                    Vector4 value = Evaluate(set, drive, instance.index);
                    if (drive.plan.target == WaterfallDriveTarget.LightFloat) value.x *= instance.lightScale;
                    bool drawn = value.x >= (drive.plan.target == WaterfallDriveTarget.LightFloat
                        ? WaterfallPlumePlan.MinimumLightIntensity : WaterfallLightFxPlan.MinimumEffectIntensity);
                    if (Write(drive, value, drawn)) written++;
                }
                visible |= drive.drawn;
            }
            for (int g = 0; g < instance.groupHidden.Length; g++) instance.groupHidden[g] = false;
            for (int d = 0; d < instance.intensity.Length; d++)
                if (!instance.intensity[d].drawn) instance.groupHidden[instance.intensity[d].plan.group] = true;
            instance.visible = visible;

            for (int d = 0; d < instance.others.Length; d++)
            {
                WaterfallPlumeDrive drive = instance.others[d];
                int group = drive.plan.group;
                if ((!visible && !instance.plain) || instance.groupHidden[group])
                {
                    instance.groupStale[group] = true;
                    continue;
                }
                if (!force && !instance.groupStale[group] && !drive.plan.hasRandom
                    && (drive.plan.mask & changed) == 0UL)
                    continue;
                Vector4 value = Evaluate(set, drive, instance.index);
                if (drive.plan.target == WaterfallDriveTarget.LightFloat) value.x *= instance.lightScale;
                if (Write(drive, value, true)) written++;
            }
            if (visible || instance.plain)
                for (int g = 0; g < instance.groupStale.Length; g++)
                    if (!instance.groupHidden[g]) instance.groupStale[g] = false;
            return written;
        }

        /// <summary>Waterfall's integrator: from the built value, each modifier in turn.</summary>
        internal static Vector4 Evaluate(WaterfallPlumeSet set, WaterfallPlumeDrive drive, int index)
        {
            Vector4 value = drive.initial;
            List<WaterfallPlumeStep> steps = drive.plan.steps;
            for (int s = 0; s < steps.Count; s++)
            {
                WaterfallPlumeStep step = steps[s];
                WaterfallPlumeController controller = set.controllers[step.controller];
                bool silent = controller.values.Length == 0;
                float input = ReadValue(controller, index);
                float noise = step.random >= 0 ? ReadValue(set.controllers[step.random], 0) * step.randomScale : 0f;
                for (int c = 0; c < step.curves.Length; c++)
                {
                    float m = (silent ? 0f : WaterfallLightFxPlan.EvaluateCurve(step.curves[c], input)) + noise;
                    switch (step.mode)
                    {
                        case WaterfallCombineMode.Add: value[c] += m; break;
                        case WaterfallCombineMode.Subtract: value[c] -= m; break;
                        case WaterfallCombineMode.Multiply: value[c] *= m; break;
                        default: value[c] = m; break;
                    }
                }
            }
            return value;
        }

        private static bool Write(WaterfallPlumeDrive drive, Vector4 value, bool drawn)
        {
            bool drawnChanged = !drive.written || drawn != drive.drawn;
            bool valueChanged = !drive.written || !Same(value, drive.last) || (drawn && drawnChanged);
            if (!drawnChanged && !valueChanged) return false;
            // Reference checks only: a headless test drives sets with no components.
            if ((object)drive.transform != null)
                WriteComponents(drive, value, drawn, drive.plan.testIntensity && drawnChanged, drawn && valueChanged);
            drive.written = true;
            drive.drawn = drawn;
            drive.last = value;
            return true;
        }

        private static bool Same(Vector4 a, Vector4 b)
            => Math.Abs(a.x - b.x) < Epsilon && Math.Abs(a.y - b.y) < Epsilon
               && Math.Abs(a.z - b.z) < Epsilon && Math.Abs(a.w - b.w) < Epsilon;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteComponents(WaterfallPlumeDrive drive, Vector4 value, bool drawn, bool writeDrawn, bool writeValue)
        {
            if (drive.transform == null) return;
            switch (drive.plan.target)
            {
                case WaterfallDriveTarget.Float:
                    if (writeDrawn && drive.renderer != null) drive.renderer.enabled = drawn;
                    if (writeValue && drive.material != null) drive.material.SetFloat(drive.propertyId, value.x);
                    break;
                case WaterfallDriveTarget.Color:
                    if (writeValue && drive.material != null) drive.material.SetColor(drive.propertyId, value);
                    break;
                case WaterfallDriveTarget.Position:
                    if (writeValue) drive.transform.localPosition = value;
                    break;
                case WaterfallDriveTarget.Rotation:
                    if (writeValue) drive.transform.localEulerAngles = value;
                    break;
                case WaterfallDriveTarget.Scale:
                    if (writeValue) drive.transform.localScale = value;
                    break;
                case WaterfallDriveTarget.LightFloat:
                    if (drive.light == null) break;
                    if (writeDrawn) drive.light.enabled = drawn;
                    if (!writeValue) break;
                    if (drive.plan.propertyName == "Intensity") drive.light.intensity = value.x;
                    else if (drive.plan.propertyName == "Range") drive.light.range = value.x;
                    else if (drive.plan.propertyName == "SpotAngle") drive.light.spotAngle = value.x;
                    break;
                case WaterfallDriveTarget.LightColor:
                    if (writeValue && drive.light != null) drive.light.color = value;
                    break;
            }
        }

        /// <summary>Takes an instance off the screen; its next update writes everything again.</summary>
        internal static void Hide(WaterfallPlumeInstance instance)
        {
            instance.hidden = true;
            instance.visible = false;
            for (int d = 0; d < instance.intensity.Length; d++)
            {
                WaterfallPlumeDrive drive = instance.intensity[d];
                if ((object)drive.transform != null && (!drive.written || drive.drawn))
                    WriteComponents(drive, drive.last, false, true, false);
                drive.written = false;
                drive.drawn = false;
            }
            for (int d = 0; d < instance.others.Length; d++) instance.others[d].written = false;
            if (instance.plain) ShowPlain(instance, false);
        }

        private static void Show(WaterfallPlumeInstance instance)
        {
            instance.hidden = false;
            if (instance.plain) ShowPlain(instance, true);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ShowPlain(WaterfallPlumeInstance instance, bool shown)
        {
            for (int i = 0; i < instance.plainRenderers.Count; i++)
                if (instance.plainRenderers[i] != null) instance.plainRenderers[i].enabled = shown;
            for (int i = 0; i < instance.plainLights.Count; i++)
                if (instance.plainLights[i] != null) instance.plainLights[i].enabled = shown;
        }

        /// <summary>
        /// Pure: Waterfall's render queue of a plume material at a camera depth
        /// (<c>ModuleWaterfallFX.SetupRenderersForCamera</c>): nearer draws later, an alpha-blended
        /// one after an additive one of the same depth.
        /// </summary>
        internal static int DepthQueue(float depth, bool alpha)
            => 3000 + 750 - (int)Math.Min(Math.Max(depth * 0.75f, 0f), 750f) + (alpha ? 1 : 0);
    }
}
