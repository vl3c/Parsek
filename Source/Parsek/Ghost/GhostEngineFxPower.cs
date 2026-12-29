using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Stock's <c>FXCurve</c> (decompiled, KSP 1.12.5) without its native <c>AnimationCurve</c>, so
    /// it evaluates headless. An EFFECTS particle node writes a curve as repeated VALUES
    /// (<c>emission = 0.05 0.0</c>), never as a sub-node: no value leaves the default (1), one value
    /// is a constant (its first token), two or more are keys. Stock builds each key with
    /// <c>new Keyframe(time, value)</c>, whose tangents are 0, so a segment is the smoothstep between
    /// its two values, and the ends are clamped.
    /// </summary>
    internal sealed class GhostFxCurve
    {
        private static readonly char[] Delimiters = { ' ', ',', ';', '\t' };

        private readonly float constant = 1f;
        private readonly float[] times;
        private readonly float[] values;

        private GhostFxCurve(float constant) { this.constant = constant; }

        private GhostFxCurve(float[] times, float[] values)
        {
            this.times = times;
            this.values = values;
        }

        /// <summary>The value stock ends up with when a config writes a key twice: its loader sets the field
        /// once per value (USI's nuclear engines write two positions).</summary>
        internal static string LastValue(ConfigNode node, string key)
        {
            string[] values = node.GetValues(key);
            return values == null || values.Length == 0 ? null : values[values.Length - 1];
        }

        internal static GhostFxCurve Read(ConfigNode node, string valueName, float missing = 1f)
        {
            string[] lines = node != null ? node.GetValues(valueName) : null;
            if (lines == null || lines.Length == 0) return new GhostFxCurve(missing);
            if (lines.Length == 1)
            {
                string[] single = lines[0].Split(Delimiters, StringSplitOptions.RemoveEmptyEntries);
                return new GhostFxCurve(
                    single.Length > 0 && TryParse(single[0], out float value) ? value : missing);
            }

            var keys = new List<KeyValuePair<float, float>>(lines.Length);
            for (int i = 0; i < lines.Length; i++)
            {
                string[] tokens = lines[i].Split(Delimiters, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length < 2 || !TryParse(tokens[0], out float time) || !TryParse(tokens[1], out float value))
                    continue;
                // AnimationCurve.AddKey keeps the first key of a time and drops a later one.
                int at = 0;
                bool duplicate = false;
                while (at < keys.Count && keys[at].Key <= time)
                {
                    if (keys[at].Key == time) { duplicate = true; break; }
                    at++;
                }
                if (!duplicate) keys.Insert(at, new KeyValuePair<float, float>(time, value));
            }
            var times = new float[keys.Count];
            var values = new float[keys.Count];
            for (int i = 0; i < keys.Count; i++)
            {
                times[i] = keys[i].Key;
                values[i] = keys[i].Value;
            }
            return new GhostFxCurve(times, values);
        }

        private static bool TryParse(string token, out float value)
            => float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
               && !float.IsNaN(value) && !float.IsInfinity(value);

        internal float Value(float time)
        {
            if (times == null) return constant;
            int count = times.Length;
            if (count == 0) return 0f;
            if (!(time > times[0])) return values[0];
            if (time >= times[count - 1]) return values[count - 1];
            int i = 0;
            while (time >= times[i + 1]) i++;
            float u = (time - times[i]) / (times[i + 1] - times[i]);
            float s = u * u * (3f - 2f * u);
            return values[i] + (values[i + 1] - values[i]) * s;
        }

        /// <summary>Whether it reads <paramref name="value"/> at any time.</summary>
        internal bool IsAlways(float value)
        {
            if (times == null) return constant == value;
            for (int i = 0; i < values.Length; i++)
                if (values[i] != value) return false;
            return values.Length > 0 || value == 0f;
        }
    }

    /// <summary>The three curves and the scale of one EFFECTS particle node.</summary>
    internal sealed class GhostEngineFxCurves
    {
        internal readonly GhostFxCurve emission;
        internal readonly GhostFxCurve energy;
        internal readonly GhostFxCurve speed;
        /// <summary>Set for a SmokeScreen node, which its own rule sizes; the three stock curves
        /// are then not read.</summary>
        internal readonly GhostSmokeScreenPlume smokeScreen;

        private GhostEngineFxCurves(GhostSmokeScreenPlume plume) { smokeScreen = plume; }

        /// <summary>The node's <c>localScale</c>, which stock multiplies onto each instance after
        /// nesting it (<c>OnInitialize</c> of all three node types, decompiled); one when absent.</summary>
        internal readonly Vector3 localScale = Vector3.one;

        private GhostEngineFxCurves(ConfigNode node)
        {
            emission = GhostFxCurve.Read(node, "emission");
            energy = GhostFxCurve.Read(node, "energy");
            speed = GhostFxCurve.Read(node, "speed");
            if (RealChuteGhostSpecReader.TryParseVector3(GhostFxCurve.LastValue(node, "localScale"), out Vector3 scale))
                localScale = scale;
        }

        /// <summary>Null for a node type neither stock nor the current SmokeScreen has
        /// (<c>MODEL_MULTI_PARTICLE_PERSIST</c>, an older SmokeScreen's).</summary>
        internal static GhostEngineFxCurves ForNode(string nodeType, ConfigNode node)
        {
            if (nodeType == GhostSmokeScreenPlume.NodeType)
                return node != null ? new GhostEngineFxCurves(new GhostSmokeScreenPlume(node)) : null;
            bool stockNode = nodeType == "MODEL_MULTI_PARTICLE" || nodeType == "MODEL_PARTICLE"
                || nodeType == "PREFAB_PARTICLE";
            return stockNode && node != null ? new GhostEngineFxCurves(node) : null;
        }
    }

    /// <summary>What <c>ModuleEnginesFX.FXUpdate</c> feeds an EFFECTS group with.</summary>
    internal enum GhostEngineFxChannel
    {
        /// <summary><c>currentThrottle</c> (<c>runningEffectName</c>), also the stand-in when the
        /// group's role is unknown.</summary>
        Throttle,
        /// <summary><c>engineSpool</c> (<c>spoolEffectName</c>), which settles at the throttle or the
        /// module's <c>engineSpoolIdle</c>, whichever is larger.</summary>
        Spool,
        /// <summary><c>finalThrust / maxThrust</c> (<c>powerEffectName</c>).</summary>
        Thrust,
    }

    internal enum GhostEngineFxRuleKind
    {
        /// <summary>Stock <c>ModelMultiParticleFX</c> / <c>ModelParticleFX</c>.</summary>
        ModelEmitter,
        /// <summary>Stock <c>PrefabParticleFX</c>.</summary>
        PrefabParticle,
        /// <summary>A legacy <c>fx_*</c> key: <c>FXGroup.SetPower</c> of the running group.</summary>
        LegacyRunning,
        /// <summary>As above, of the power group.</summary>
        LegacyPower,
        /// <summary>A <c>MODEL_MULTI_SHURIKEN_PERSIST</c> node, SmokeScreen's own effect.</summary>
        SmokeScreen,
    }

    /// <summary>
    /// One ghost engine particle source and the stock rule that sizes it by engine power, with the
    /// asset values stock captures when it initializes the effect. Written only by
    /// <see cref="GhostPlaybackLogic.ApplyEngineFxRules"/>, so it needs no boost and no ratio.
    /// </summary>
    internal sealed class GhostEngineFxRule
    {
        internal GhostEngineFxRuleKind kind;
        internal GhostEngineFxChannel channel;
        internal float spoolIdle;
        internal GhostEngineFxCurves curves;

        // ModelEmitter
        internal KSPParticleEmitter emitter;
        internal int minEmission;
        internal int maxEmission;
        internal float minEnergy;
        internal float maxEnergy;
        internal Vector3 localVelocity;

        // SmokeScreen
        internal GhostSmokeScreenEmitter smokeScreen;

        // PrefabParticle and Legacy
        internal ParticleSystem system;
        internal bool hasBursts;
        internal float minRate;
        internal float maxRate;
        internal float minLife;
        internal float maxLife;
        internal float minSize;
        internal float maxSize;

        internal bool UsesThrust
            => kind == GhostEngineFxRuleKind.LegacyRunning || channel == GhostEngineFxChannel.Thrust;
    }

    /// <summary>The air an engine breathes and pushes against, read once per place and speed.</summary>
    internal struct GhostEngineAir
    {
        /// <summary>Kerbin's air at sea level: 1.225 kg/m3, 288 K.</summary>
        internal static GhostEngineAir SeaLevel => new GhostEngineAir
            { pressureAtm = 1.0, density = 1.225, temperature = 288.0, soundSpeed = 340.0 };

        internal string bodyName;
        internal double altitude;
        internal double pressureAtm;
        internal double density;
        /// <summary>Stock's full air temperature (K) the density was made from, and its sun and latitude offset.</summary>
        internal double temperature;
        internal double temperatureOffset;
        internal double soundSpeed;
        internal float mach;
        /// <summary>False until the ghost's ground speed has been known once.</summary>
        internal bool machKnown;
    }

    /// <summary>The EFFECTS groups a <c>ModuleEnginesFX</c> plays while it burns; empty for any other engine.</summary>
    internal struct GhostEngineEffectNames
    {
        internal string running;
        internal string power;
        internal string spool;
        internal string directThrottle;

        /// <summary>These names with the ones the shown B9 subtypes load into the engine whose config
        /// node is <paramref name="module"/>, in B9's order. A name no subtype gives stays.</summary>
        internal GhostEngineEffectNames WithSubtypeRules(List<B9ModuleSelection> selections, ConfigNode module)
        {
            GhostEngineEffectNames names = this;
            if (module == null) return names;
            foreach (B9ModuleRule rule in GhostB9Subtypes.ModuleRulesFor(
                selections, module.GetValue("name")?.Trim(), module.GetValue))
            {
                names.running = rule.Data?.GetValue(GhostB9Subtypes.RunningEffectKey) ?? names.running;
                names.power = rule.Data?.GetValue(GhostB9Subtypes.PowerEffectKey) ?? names.power;
                names.spool = rule.Data?.GetValue(GhostB9Subtypes.SpoolEffectKey) ?? names.spool;
                names.directThrottle = rule.Data?.GetValue(GhostB9Subtypes.DirectThrottleEffectKey) ?? names.directThrottle;
            }
            return names;
        }
    }

    /// <summary>The stock arithmetic, as pure functions.</summary>
    internal static class GhostEngineFxPower
    {
        /// <summary>
        /// The channel of an EFFECTS group. <c>FXUpdate</c> calls directThrottle, spool, running,
        /// power in that order, so a group two fields name ends on the later one. directThrottle's
        /// <c>requestedThrottle</c> is the throttle once the engine has followed it.
        /// </summary>
        internal static GhostEngineFxChannel ResolveChannel(
            string groupName, string powerEffectName, string runningEffectName, string spoolEffectName)
        {
            if (!string.IsNullOrEmpty(groupName))
            {
                if (Same(groupName, powerEffectName)) return GhostEngineFxChannel.Thrust;
                if (Same(groupName, runningEffectName)) return GhostEngineFxChannel.Throttle;
                if (Same(groupName, spoolEffectName)) return GhostEngineFxChannel.Spool;
            }
            return GhostEngineFxChannel.Throttle;
        }

        private static bool Same(string a, string b)
            => !string.IsNullOrEmpty(b) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        internal static float ChannelPower(
            GhostEngineFxChannel channel, float throttle, float thrustFraction, float spoolIdle)
        {
            switch (channel)
            {
                case GhostEngineFxChannel.Thrust: return throttle * thrustFraction;
                case GhostEngineFxChannel.Spool: return Math.Max(throttle, spoolIdle);
                default: return throttle;
            }
        }

        /// <summary>
        /// Stock's emitter accumulator field. A ghost's emitters all start on one frame with it
        /// empty, and below one particle a frame stock emits on a fixed frame cycle, so they would
        /// pulse in step for good; the part's own emitters carry the phases its spool-up left them.
        /// </summary>
        internal const string EmitterPhaseFieldName = "overflow";

        /// <summary>The accumulator field of an emitter type, or null when the type has no float
        /// field of that name (a renamed field leaves the emitters unseeded).</summary>
        internal static System.Reflection.FieldInfo ResolveEmitterPhaseField(Type emitterType)
        {
            if (emitterType == null) return null;
            System.Reflection.FieldInfo field = emitterType.GetField(EmitterPhaseFieldName,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Public);
            return field != null && field.FieldType == typeof(float) ? field : null;
        }

        /// <summary>An emitter gets a starting phase only on the edge that starts it.</summary>
        internal static bool ShouldSeedEmitterPhase(bool wasEmitting, bool enable)
            => enable && !wasEmitting;

        /// <summary>The starting accumulator for a random draw: inside [0, 1), so the seed alone
        /// never emits a particle; a bad draw seeds nothing.</summary>
        internal static float EmitterStartPhase(float random01)
        {
            if (float.IsNaN(random01) || random01 <= 0f) return 0f;
            return random01 >= 1f ? MaxEmitterStartPhase : random01;
        }

        internal const float MaxEmitterStartPhase = 0.999f;

        /// <summary><c>Mathf.FloorToInt(baseline * emission.Value(power))</c>; 0 draws nothing.</summary>
        internal static int EmissionRate(float baseline, float emission)
        {
            float rate = baseline * emission;
            if (float.IsNaN(rate) || float.IsInfinity(rate)) return 0;
            return (int)Math.Floor(rate);
        }

        /// <summary>
        /// The recorder's RCS throttle deadband: <c>FlightRecorder.CheckRcsTransition</c> writes
        /// RCSThrottle only when the mean power moves more than this from the last value written
        /// (its literal; <c>GhostRcsDeadbandTests</c> pins the two together).
        /// </summary>
        internal const float RcsRecorderThrottleDeadband = 0.05f;

        /// <summary>
        /// The recorded RCS power a ghost draws: 0 (no puffs) when the power of the module's
        /// active nozzles (the recorded mean with the other variants' nozzles taken out, as in
        /// <see cref="RcsNozzlePower"/>, before its floor) is at or below the recorder's throttle
        /// deadband (<see cref="RcsRecorderThrottleDeadband"/>), else the recorded power.
        /// A module writes RCSThrottle only when its mean moves more than the deadband, so a value
        /// that low cannot tell faint firing from silence: a recording made before the recorder
        /// wrote RCSStopped for quiet thrusters holds it for as long as RCS stays switched on (the
        /// Mun lander's pod: 0.013 for 1,348 s), and a module of several nozzles would draw it on
        /// all of them at <see cref="RcsNozzlePower"/>'s 0.1 floor. A recording from the fixed
        /// recorder writes such a value only for faint attitude dither, never for a player's
        /// translate or rotate input, which fires a nozzle well above it.
        /// </summary>
        internal static float RcsDrawnPower(float recordedPower, int recordedNozzles, int activeNozzles)
            => IsRcsPowerBelowDeadband(recordedPower, recordedNozzles, activeNozzles) ? 0f : recordedPower;

        /// <summary>True when a positive recorded RCS power is drawn dark by <see cref="RcsDrawnPower"/>.</summary>
        internal static bool IsRcsPowerBelowDeadband(float recordedPower, int recordedNozzles, int activeNozzles)
        {
            if (!(recordedPower > 0f)) return false;
            float active = activeNozzles > 0 && activeNozzles < recordedNozzles
                ? recordedPower * recordedNozzles / activeNozzles
                : recordedPower;
            return !(active > RcsRecorderThrottleDeadband);
        }

        /// <summary>
        /// The power of an RCS module's active nozzles. The recorded one is the mean force share over
        /// every thruster transform, those of the other part variants included (RCSBlock.v2: 4 of 9
        /// can fire). Stock's floor of 0.1 (<c>ModuleRCS.FixedUpdate</c>) applies.
        /// </summary>
        internal static float RcsNozzlePower(float recordedPower, int recordedNozzles, int activeNozzles)
        {
            if (!(recordedPower > 0f)) return 0f;
            float power = activeNozzles > 0 && activeNozzles < recordedNozzles
                ? recordedPower * recordedNozzles / activeNozzles
                : recordedPower;
            return Math.Min(Math.Max(power, 0.1f), 1f);
        }

        /// <summary>
        /// The share of its baseline emission an RCS nozzle draws. One nozzle: stock's curve, the
        /// power is its own. Of several, the recording holds the mean: one nozzle of four at full
        /// reads 0.25, where stock's usual curve (0 up to 0.1, then a smoothstep to 1) gives 0.07 and
        /// the block would all but stop puffing. The mean itself keeps the total of nozzles that fire
        /// hard; the curve is above it from about 0.63, where most of them must be firing.
        /// </summary>
        internal static float RcsEmission(float curveEmission, float nozzlePower, int activeNozzles)
            => activeNozzles > 1 ? Math.Max(curveEmission, nozzlePower) : curveEmission;

        /// <summary>
        /// The power of each lit nozzle of an RCS module whose fired nozzles are recorded
        /// (todo RCS-PER-NOZZLE-RECORDING): the recorded mean over every thruster transform,
        /// spread over the <paramref name="litNozzles"/> that fired instead of the active ones.
        /// Stock's 0.1 floor and the cap of 1 apply. No lit count: <see cref="RcsNozzlePower"/>
        /// over the active nozzles.
        /// </summary>
        internal static float RcsLitNozzlePower(
            float recordedPower, int recordedNozzles, int activeNozzles, int litNozzles)
        {
            if (!(recordedPower > 0f)) return 0f;
            if (litNozzles <= 0) return RcsNozzlePower(recordedPower, recordedNozzles, activeNozzles);
            float power = recordedPower * Math.Max(recordedNozzles, 1) / litNozzles;
            return Math.Min(Math.Max(power, 0.1f), 1f);
        }

        /// <summary>
        /// Whether one RCS FX transform plays a known nozzle. Stock lights nozzle i's puff on
        /// emitter i of the EFFECTS node, over <c>FindModelTransforms(fxTransformName)</c>
        /// (<c>ModuleRCSFX.UpdatePowerFX</c> -> <c>Part.Effect(name, power, i)</c> ->
        /// <c>ModelMultiParticleFX.OnEvent(power, i)</c>, decompiled), whatever that transform is
        /// called (RCSBlock.v2's puffs sit on <c>RCSjet</c>, its thrusters on <c>RCSthruster</c>).
        /// So the ghost's FX walk index <paramref name="walkIndex"/> is the nozzle when it is the
        /// transform's index under the model (<paramref name="modelIndex"/>) and stock has a nozzle
        /// of that index; <paramref name="recordedNozzles"/> must be a recordable mask size.
        /// </summary>
        internal static bool IsRcsFxNozzleMapped(int walkIndex, int modelIndex, int recordedNozzles)
        {
            if (recordedNozzles < 2 || recordedNozzles > RcsNozzleMask.MaxNozzles) return false;
            return walkIndex >= 0 && walkIndex == modelIndex && walkIndex < recordedNozzles;
        }

        /// <summary>
        /// The nozzles an RCS module draws: the recorded mask's nozzles that carry FX, or -1
        /// (every nozzle, today's look) when no mask is known, the module cannot use one, or none
        /// of its lit nozzles has FX.
        /// </summary>
        internal static int ResolveRcsDrawnNozzleMask(int nozzleMask, bool maskUsable, int mappedNozzleMask)
        {
            if (!maskUsable || nozzleMask <= 0) return -1;
            int drawn = nozzleMask & mappedNozzleMask;
            return drawn != 0 ? drawn : -1;
        }

        /// <summary>
        /// Whether nozzle <paramref name="nozzleIndex"/> draws under <paramref name="drawnMask"/>
        /// (<see cref="ResolveRcsDrawnNozzleMask"/>): every nozzle for -1, and a source whose nozzle
        /// is unknown always.
        /// </summary>
        internal static bool IsRcsNozzleDrawn(int drawnMask, int nozzleIndex)
        {
            if (drawnMask < 0 || nozzleIndex < 0) return true;
            if (nozzleIndex >= 31) return false;
            return (drawnMask & (1 << nozzleIndex)) != 0;
        }

        /// <summary>The number of nozzles in a mask (0 for -1).</summary>
        internal static int CountRcsNozzles(int mask)
        {
            if (mask <= 0) return 0;
            int n = 0;
            for (uint m = (uint)mask; m != 0; m &= m - 1) n++;
            return n;
        }

        /// <summary><c>ModuleEngines.FXUpdate</c>'s running-group power, which
        /// <c>FXGroup.SetPower</c> multiplies particle size and lifetime by.</summary>
        internal static float LegacyRunningPower(float thrustOverMax)
        {
            if (float.IsNaN(thrustOverMax)) return 0.5f;
            return Math.Max(Math.Min(thrustOverMax / 0.5f, 1.75f), 0.5f);
        }

        /// <summary>The power group's: <c>Mathf.Lerp(0.45f, 1.2f, currentThrottle)</c>.</summary>
        internal static float LegacyPowerGroupPower(float throttle)
        {
            float t = throttle > 0f ? Math.Min(throttle, 1f) : 0f;
            return 0.45f + (1.2f - 0.45f) * t;
        }

        /// <summary>
        /// <c>FXGroup.begin</c> keeps the larger constant of a curve and the distance between the
        /// two; <c>SetPower</c> writes both ends from them.
        /// </summary>
        internal static void LegacyRange(float constantMin, float constantMax, out float min, out float max)
        {
            max = Math.Max(constantMax, constantMin);
            min = max - Math.Abs(constantMax - constantMin);
        }

        /// <summary>The values of the module's curves at the ghost's air, for <see cref="ThrustFraction"/>.
        /// 1 for a curve the module does not use.</summary>
        internal struct ThrustInputs
        {
            internal float ispHere;
            internal float ispVacuum;
            internal float throttlingIsp;
            internal bool atmChangeFlow;
            internal double airDensity;
            internal bool useAtmCurve;
            internal float atmCurve;
            internal float velCurve;
            internal float atmCurveIsp;
            internal float velCurveIsp;
            internal float flowMultCap;
            internal float flowMultCapSharpness;
            internal float clamp;
            internal float multFlow;
            internal float multIsp;
        }

        /// <summary>Stock's density factor (1 / 1.225), as <c>ModifyFlow</c> multiplies it in.</summary>
        internal const double FlowPerDensity = 0.8163265147242933;

        /// <summary>
        /// <c>finalThrust / maxThrust</c> at full throttle: <c>ModuleEngines.RequiredPropellantMass</c>
        /// and <c>ModifyFlow</c> with <c>maxFuelFlow = maxThrust / (isp(0) * g)</c>. The thrust curve
        /// of a solid motor needs its propellant, which nothing records; it counts as 1.
        /// </summary>
        internal static float ThrustFraction(ThrustInputs m)
        {
            float flow = 1f;
            if (m.atmChangeFlow)
                flow = m.useAtmCurve ? m.atmCurve : (float)(m.airDensity * FlowPerDensity);
            flow *= m.velCurve;
            if (flow > m.flowMultCap)
            {
                float over = flow - m.flowMultCap;
                flow = m.flowMultCap + over / (m.flowMultCapSharpness + over / m.flowMultCap);
            }
            if (flow < m.clamp) flow = m.clamp;
            if (!(m.ispVacuum > 0f)) return 1f;
            float fraction = flow * m.multFlow * m.multIsp * m.throttlingIsp * m.atmCurveIsp
                * m.velCurveIsp * (m.ispHere / m.ispVacuum);
            if (float.IsNaN(fraction) || float.IsInfinity(fraction) || fraction < 0f) return 1f;
            return fraction;
        }
    }

    /// <summary>
    /// Stock <c>PrefabParticleFX.OnEvent(power)</c> ends with <c>emitter.Play()</c> on every physics
    /// step. Unity's <c>ParticleSystem.Play</c> (UnityPlayer 2019.4.18) restarts a system whose
    /// needs-restart flag is set, and only Pause or Simulate clears that flag, so each call zeroes
    /// the emission accumulator: between two steps a frame emits <c>floor(rate * dt)</c> particles
    /// and the remainder is lost. That is why a jet below about one particle a frame draws no
    /// smoke. A ghost draws the same density only by making the same call at the same cadence.
    /// </summary>
    internal sealed class GhostPrefabFxRestart : MonoBehaviour
    {
        internal ParticleSystem system;

        private void FixedUpdate()
        {
            // isEmitting is false after any stop, the lingering one included.
            if (system != null && system.isEmitting) system.Play();
        }
    }
}
