using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// One turning transform. Its angle is a closed form of the playback UT over one segment
    /// (start UT, start angle, start rate, target rate, ramp), so every spawn, scrub, warp and
    /// loop cycle shows the same angle for the same recorded moment.
    /// </summary>
    internal sealed class ModSpinBody
    {
        public Transform t;
        /// <summary>The rotation the angle is composed onto.</summary>
        public Quaternion restRotation = Quaternion.identity;
        public Vector3 axisLocal = Vector3.forward;
        /// <summary>The part's deploy clip also poses it, so a reset leaves the pose to the clip.</summary>
        public bool posedByClip;
        public float degreesPerSecond;
        /// <summary>Degrees per second per second; 0 or less reaches the rate at once.</summary>
        public float acceleration;
        /// <summary>Above 0: a stop turns on the same way at this rate to angle 0
        /// (<see cref="ModSpinBodyRow.unwindRate"/>).</summary>
        public float unwindRate;
        /// <summary>Above 0: turns to this angle and stands (<see cref="ModSpinBodyRow.limitDegrees"/>).</summary>
        public float limitDegrees;

        public double segmentStartUT;
        public double segmentStartAngle;
        public double segmentStartRate;
        public double segmentTargetRate;
        /// <summary>The angle the segment stands at once reached; NaN for a turn without end.</summary>
        public double segmentEndAngle = double.NaN;
        /// <summary>The angle last written to the transform.</summary>
        public double writtenAngle;
    }

    /// <summary>
    /// A part whose own mod module turns something: a centrifuge (ModuleSpinStarted / Stopped) or
    /// a propeller that follows the part's recorded engine or RCS power.
    /// </summary>
    internal sealed class ModSpinGhostInfo
    {
        public uint partPersistentId;
        public List<ModSpinBody> bodies = new List<ModSpinBody>();
        public bool followsEngine;
        /// <summary>The place among the part's RCS modules of the one that turns it; -1 for a part whose turning no
        /// RCS module drives.</summary>
        public int rcsModuleIndex = -1;
        /// <summary>The nozzles whose power the module adds up, of which the recorded power is the mean.</summary>
        public int rcsNozzles = 1;
        /// <summary>The turning follows another recorded state, so no spin event is this part's.</summary>
        public bool FollowsPower => followsEngine || rcsModuleIndex >= 0;
        /// <summary>Propellers: the engine power from which the disc shows.</summary>
        public float blurPower = ModPartModuleTable.PropBlurPower;
        /// <summary>Propellers: shown below <see cref="blurPower"/> / from it on.</summary>
        public List<Transform> standardBlades;
        public List<Transform> blurredBlades;
        /// <summary>A Firespitter propeller, which has a motion of its own instead of bodies. Null for none.</summary>
        public PropellerGhostInfo propeller;
        /// <summary>The start snapshot had it turning; a loop cycle restarts from this.</summary>
        public bool spawnSpinning;
        public bool spinning;
        public bool blurred;
        /// <summary>The part's running engine modules, one bit each (<see cref="GhostPlaybackLogic.UpdateEngineRunMask"/>).</summary>
        public int engineRunMask;
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>Pure: a body's turning rate at <paramref name="ut"/>.</summary>
        internal static double ModSpinRateAt(ModSpinBody b, double ut)
        {
            double change = b.segmentTargetRate - b.segmentStartRate;
            double elapsed = Math.Max(0.0, ut - b.segmentStartUT);
            if (b.acceleration <= 0f || change == 0.0 || elapsed * b.acceleration >= Math.Abs(change))
                return b.segmentTargetRate;
            return b.segmentStartRate + Math.Sign(change) * b.acceleration * elapsed;
        }

        /// <summary>Pure: a body's angle at <paramref name="ut"/>, in [0, 360).</summary>
        internal static double ModSpinAngleAt(ModSpinBody b, double ut)
        {
            double change = b.segmentTargetRate - b.segmentStartRate;
            double elapsed = ut - b.segmentStartUT;
            if (double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed < 0.0) elapsed = 0.0;
            double angle = b.segmentStartAngle;
            double ramp = b.acceleration > 0f ? Math.Abs(change) / b.acceleration : 0.0;
            if (elapsed < ramp)
                angle += b.segmentStartRate * elapsed
                    + 0.5 * Math.Sign(change) * b.acceleration * elapsed * elapsed;
            else
                angle += 0.5 * (b.segmentStartRate + b.segmentTargetRate) * ramp
                    + b.segmentTargetRate * (elapsed - ramp);
            if (!double.IsNaN(b.segmentEndAngle)
                && (b.segmentTargetRate == 0.0
                    || (b.segmentTargetRate > 0.0 ? angle >= b.segmentEndAngle : angle <= b.segmentEndAngle)))
                angle = b.segmentEndAngle;
            angle %= 360.0;
            return angle < 0.0 ? angle + 360.0 : angle;
        }

        /// <summary>Pure: a body with an end to its turn: to its limit and back, or on to angle 0 when
        /// it stops. Its rate is constant.</summary>
        private static void SetBoundedSpinSegment(ModSpinBody b, bool on, double ut, bool ramped)
        {
            double angle = ModSpinAngleAt(b, ut);
            double end = b.limitDegrees > 0f ? (on ? b.limitDegrees : 0.0) : (on ? double.NaN : 0.0);
            double rate = b.degreesPerSecond;
            if (b.limitDegrees > 0f) rate = on ? rate : -rate;
            else if (!on)
            {
                rate = angle > 0.0 ? b.unwindRate : 0.0;
                if (angle > 0.0) end = 360.0;
            }
            bool fromOrigin = on && !ramped && double.IsNaN(end);
            b.segmentStartUT = fromOrigin ? 0.0 : ut;
            b.segmentStartAngle = ramped ? angle : double.IsNaN(end) ? 0.0 : end;
            b.segmentStartRate = b.segmentTargetRate = ramped || fromOrigin ? rate : 0.0;
            b.segmentEndAngle = end;
        }

        /// <summary>
        /// Pure over the info: starts or stops the turning at <paramref name="ut"/>. With
        /// <paramref name="ramped"/> each body goes from its rate at that UT to the new one;
        /// without, it is at the new rate at once, and a start takes UT 0 as its phase origin, so
        /// two pieces of one flight show one angle. False when it was already so.
        /// </summary>
        internal static bool SetModSpinning(ModSpinGhostInfo info, bool on, double ut, bool ramped)
        {
            if (info == null || info.spinning == on) return false;
            info.spinning = on;
            info.propeller?.motion.Set(on, ut, ramped);
            for (int i = 0; i < info.bodies.Count; i++)
            {
                ModSpinBody b = info.bodies[i];
                if (b.unwindRate > 0f || b.limitDegrees > 0f)
                {
                    SetBoundedSpinSegment(b, on, ut, ramped);
                    continue;
                }
                double target = on ? b.degreesPerSecond : 0.0;
                bool fromOrigin = on && !ramped;
                double angle = fromOrigin ? 0.0 : ModSpinAngleAt(b, ut);
                b.segmentStartRate = ramped ? ModSpinRateAt(b, ut) : target;
                b.segmentStartAngle = angle;
                b.segmentStartUT = fromOrigin ? 0.0 : ut;
                b.segmentTargetRate = target;
            }
            return true;
        }

        /// <summary>Pure over the info: standing at angle 0, as built.</summary>
        internal static void ResetModSpin(ModSpinGhostInfo info)
        {
            if (info == null) return;
            info.spinning = false;
            info.engineRunMask = 0;
            info.propeller?.motion.Reset();
            for (int i = 0; i < info.bodies.Count; i++)
            {
                ModSpinBody b = info.bodies[i];
                b.segmentStartUT = b.segmentStartAngle = b.segmentStartRate = b.segmentTargetRate = 0.0;
                b.segmentEndAngle = double.NaN;
            }
        }

        private static List<ModSpinGhostInfo> ModSpinsOf(GhostPlaybackState state)
            => state?.synthesizedMotionInfos?.modSpins;

        /// <summary>The start snapshot's spin (applied with the other baselines).</summary>
        internal static bool ApplyModSpinBaseline(GhostPlaybackState state, uint pid, bool spinning)
        {
            List<ModSpinGhostInfo> spins = ModSpinsOf(state);
            bool matched = false;
            for (int i = 0; spins != null && i < spins.Count; i++)
            {
                if (spins[i].partPersistentId != pid || spins[i].FollowsPower) continue;
                spins[i].spawnSpinning = spinning;
                SetModSpinning(spins[i], spinning, 0.0, ramped: false);
                matched = true;
            }
            return matched;
        }

        /// <summary>Unity-free: every mod spin stands, every mod clip is where the start snapshot has
        /// it, and no engine module counts as running.</summary>
        internal static void ResetModPartMotion(GhostPlaybackState state)
        {
            if (state?.deployableInfos != null)
                foreach (KeyValuePair<uint, DeployableGhostInfo> kvp in state.deployableInfos)
                {
                    DeployableGhostInfo engineClip = EngineClipOf(kvp.Value);
                    if (engineClip != null) engineClip.engineRunMask = 0;
                }
            List<ModSpinGhostInfo> spins = ModSpinsOf(state);
            for (int i = 0; spins != null && i < spins.Count; i++)
                ResetModSpin(spins[i]);
            ResetConverterClips(state);
            ResetModClips(state);
            ResetModPoses(state);
            ResetModLamps(ModLampsOf(state));
        }

        /// <summary>A walk from the first event (a spawn, a scrub back, a loop cycle) starts over
        /// from the spawn state.</summary>
        internal static void RestartModPartMotion(GhostPlaybackState state)
        {
            ResetModPartMotion(state);
            RestartStowedObjects(state);
            if (state?.synthesizedMotionInfos != null)
            {
                RestoreModClips(state.synthesizedMotionInfos);
                RestoreModPoses(state, state.synthesizedMotionInfos);
            }
            List<ModSpinGhostInfo> spins = ModSpinsOf(state);
            for (int i = 0; spins != null && i < spins.Count; i++)
            {
                if (spins[i].followsEngine) SetPropBlur(spins[i], false);
                if (spins[i].spawnSpinning) SetModSpinning(spins[i], true, 0.0, ramped: false);
            }
        }

        /// <summary>A recorded ModuleSpinStarted / ModuleSpinStopped. Value above 0: the recorder saw
        /// the change, so it ramps from the event.</summary>
        internal static GhostPartEventOutcome ApplyModSpinEvent(GhostPlaybackState state, PartEvent evt)
        {
            List<ModSpinGhostInfo> spins = ModSpinsOf(state);
            if (spins == null) return GhostPartEventOutcome.NoFamilyState;
            bool on = evt.eventType == PartEventType.ModuleSpinStarted;
            bool matched = false, changed = false;
            for (int i = 0; i < spins.Count; i++)
            {
                if (spins[i].partPersistentId != evt.partPersistentId || spins[i].FollowsPower) continue;
                matched = true;
                changed |= SetModSpinning(spins[i], on, evt.ut, evt.value > 0f);
            }
            if (!matched) return GhostPartEventOutcome.NoInfoForPart;
            return changed ? GhostPartEventOutcome.Applied : GhostPartEventOutcome.AlreadyInState;
        }

        /// <summary>
        /// Pure: what an engine event says to the parts that follow the engine. False for every
        /// other event type. An idling engine (throttle 0) still runs.
        /// </summary>
        internal static bool TryReadEngineRunning(PartEvent evt, out bool running)
        {
            running = evt.eventType == PartEventType.EngineIgnited || evt.eventType == PartEventType.EngineThrottle;
            return running || evt.eventType == PartEventType.EngineShutdown;
        }

        /// <summary>Pure: a part with two engine modules runs while either does (a mode switch
        /// writes one start and one stop, in module order). Returns whether any runs.</summary>
        internal static bool UpdateEngineRunMask(ref int mask, int engineIndex, bool running)
        {
            int bit = 1 << (engineIndex & 31);
            mask = running ? mask | bit : mask & ~bit;
            return mask != 0;
        }

        /// <summary>
        /// The parts whose own mod module follows the engine: a clip that opens with it
        /// (<see cref="DeployableGhostInfo.engineClip"/>) and a propeller spinner. A clip whose
        /// event stands at the trajectory's start is a state, not a motion, so it snaps.
        /// </summary>
        internal static void ApplyEngineLinkedMods(GhostPlaybackState state, PartEvent evt, double trajectoryStartUT)
        {
            if (state == null || !TryReadEngineRunning(evt, out bool running)) return;
            if (state.deployableInfos != null
                && state.deployableInfos.TryGetValue(evt.partPersistentId, out DeployableGhostInfo primary)
                && EngineClipOf(primary) is DeployableGhostInfo clip
                && TryResolveEngineClipTarget(clip, evt.moduleIndex, running, out bool open)
                && clip.currentDeployed != open)
            {
                bool atStart = !double.IsNaN(trajectoryStartUT) && evt.ut <= trajectoryStartUT;
                PartEvent clipEvent = evt;
                clipEvent.moduleIndex = clip.moduleIndex;
                ApplyDeployableStateWithOutcome(state, clipEvent, open, immediate: atStart);
                ParsekLog.VerboseRateLimited("GhostPartEvents", "engine-clip-" + evt.partPersistentId,
                    $"Engine clip pid={evt.partPersistentId} midx={evt.moduleIndex} -> {(open ? "open" : "rest")} " +
                    $"at ut={evt.ut.ToString("F2", CultureInfo.InvariantCulture)} snap={atStart}", 1.0);
            }

            List<ModSpinGhostInfo> spins = ModSpinsOf(state);
            for (int i = 0; spins != null && i < spins.Count; i++)
            {
                ModSpinGhostInfo spin = spins[i];
                if (!spin.followsEngine || spin.partPersistentId != evt.partPersistentId) continue;
                bool anyRuns = UpdateEngineRunMask(ref spin.engineRunMask, evt.moduleIndex, running);
                if (spin.propeller != null && spin.propeller.motion.followsPower)
                {
                    // The other engine of a pair that stopped says nothing of the running one's power.
                    if (running || !anyRuns)
                        SetRotorShare(spin, anyRuns ? spin.propeller.motion.ShareAtPower(evt.value) : 0.0,
                            evt.ut, evt.ut > trajectoryStartUT);
                    continue;
                }
                // A propeller's run-up shows, so only an engine running from the start is at speed at once.
                SetModSpinning(spin, anyRuns, evt.ut, ramped: spin.propeller != null && evt.ut > trajectoryStartUT);
                if (running || !anyRuns)
                    SetPropBlur(spin, running && evt.value >= spin.blurPower);
            }
        }

        /// <summary>Pure: what an RCS event says of the module's power; false for every other event type.</summary>
        internal static bool TryReadRcsPower(PartEvent evt, out float power)
        {
            bool fires = evt.eventType == PartEventType.RCSActivated || evt.eventType == PartEventType.RCSThrottle;
            power = fires ? evt.value : 0f;
            return fires || evt.eventType == PartEventType.RCSStopped;
        }

        /// <summary>The screw of an RCS unit, which turns with the unit's power.</summary>
        internal static void ApplyRcsLinkedMods(GhostPlaybackState state, PartEvent evt)
        {
            List<ModSpinGhostInfo> spins = ModSpinsOf(state);
            if (spins == null || !TryReadRcsPower(evt, out float power)) return;
            for (int i = 0; i < spins.Count; i++)
                if (spins[i].partPersistentId == evt.partPersistentId && spins[i].rcsModuleIndex == evt.moduleIndex)
                    SetScrewPower(spins[i], power * spins[i].rcsNozzles, evt.ut);
        }

        /// <summary>Pure over the info: a screw goes on from where it stands at the speed of a new power, at once.
        /// The module turns it only above <see cref="ModPartModuleTable.ScrewStartPower"/>.</summary>
        internal static void SetScrewPower(ModSpinGhostInfo spin, float power, double ut)
        {
            bool turns = power > ModPartModuleTable.ScrewStartPower;
            spin.spinning = turns;
            foreach (ModSpinBody b in spin.bodies)
            {
                b.segmentStartAngle = ModSpinAngleAt(b, ut);
                b.segmentStartUT = ut;
                b.segmentStartRate = b.segmentTargetRate = turns ? b.degreesPerSecond * power : 0.0;
            }
        }

        /// <summary>Pure over the info: a rotor whose speed follows the engine's power.</summary>
        internal static void SetRotorShare(ModSpinGhostInfo spin, double share, double ut, bool ramped)
        {
            if (spin.propeller.motion.target == share) return;
            spin.spinning = share > 0.0;
            spin.propeller.motion.SetShare(share, ut, ramped);
        }

        /// <summary>
        /// Pure over the info: where an engine event sends the clip. A mode clip (a link to one engine module)
        /// moves on an ignition only and holds through a shutdown, as the mode does.
        /// </summary>
        internal static bool TryResolveEngineClipTarget(
            DeployableGhostInfo clip, int engineIndex, bool running, out bool open)
        {
            open = false;
            if (clip == null || clip.engineClip == EngineClipLink.None) return false;
            if (clip.engineClip == EngineClipLink.AnyEngine)
            {
                open = UpdateEngineRunMask(ref clip.engineRunMask, engineIndex, running);
                return true;
            }
            open = engineIndex == clip.engineClipModuleIndex;
            return running;
        }

        private static void SetPropBlur(ModSpinGhostInfo spin, bool blurred)
        {
            if (spin.blurred == blurred) return;
            spin.blurred = blurred;
            WritePropBlur(spin);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WritePropBlur(ModSpinGhostInfo spin)
        {
            if (spin.standardBlades != null) SetTransformsActive(spin.standardBlades, !spin.blurred);
            if (spin.blurredBlades != null) SetTransformsActive(spin.blurredBlades, spin.blurred);
        }

        private static void SetTransformsActive(List<Transform> transforms, bool active)
        {
            if (transforms != null && transforms.Count > 0) WriteTransformsActive(transforms, active);
        }

        // Apart: the Windows test host refuses to compile a method that calls SetActive.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteTransformsActive(List<Transform> transforms, bool active)
        {
            for (int i = 0; i < transforms.Count; i++)
                if (transforms[i] != null) transforms[i].gameObject.SetActive(active);
        }

        /// <summary>Turns every body to its angle; a standing one whose angle did not move writes nothing.</summary>
        private static void DriveModSpins(
            GhostPlaybackState state, SynthesizedMotionGhostInfos synth, double currentUT)
        {
            if (synth.modSpins == null) return;
            int turning = 0;
            for (int i = 0; i < synth.modSpins.Count; i++)
            {
                ModSpinGhostInfo spin = synth.modSpins[i];
                if (spin.spinning) turning++;
                if (spin.propeller != null)
                {
                    spin.propeller.motion.At(currentUT, out _, out double blade, out double disc, out bool discShown);
                    WritePropeller(spin.propeller, blade, disc, discShown);
                }
                for (int b = 0; b < spin.bodies.Count; b++)
                {
                    double angle = ModSpinAngleAt(spin.bodies[b], currentUT);
                    if (angle != spin.bodies[b].writtenAngle) WriteModSpinAngle(spin.bodies[b], angle);
                }
            }
            if (turning > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", "mod-spin-drive-" + (state.vesselName ?? "unknown"),
                    $"Mod part spins driven: {turning} (vessel='{state.vesselName ?? "unknown"}')", 10.0);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteModSpinAngle(ModSpinBody b, double angle)
        {
            b.writtenAngle = angle;
            if (b.t != null)
                b.t.localRotation = b.restRotation * Quaternion.AngleAxis((float)angle, b.axisLocal);
        }

        /// <summary>The Unity half of <see cref="ResetModPartMotion"/> at a loop cycle or a seam:
        /// every body back to rest and the plain blades shown. The snapshot baseline that follows
        /// starts a centrifuge that was turning.</summary>
        private static int RestoreModSpins(SynthesizedMotionGhostInfos synth)
        {
            int restored = 0;
            for (int i = 0; synth.modSpins != null && i < synth.modSpins.Count; i++)
            {
                ModSpinGhostInfo spin = synth.modSpins[i];
                for (int b = 0; b < spin.bodies.Count; b++)
                {
                    if (spin.bodies[b].writtenAngle == 0.0) continue;
                    if (spin.bodies[b].posedByClip)
                    {
                        spin.bodies[b].writtenAngle = 0.0;
                        continue;
                    }
                    WriteModSpinAngle(spin.bodies[b], 0.0);
                    restored++;
                }
                spin.blurred = false;
                if (spin.propeller != null) WritePropeller(spin.propeller, 0.0, 0.0, false);
                if (spin.followsEngine) WritePropBlur(spin);
            }
            return restored;
        }
    }
}
