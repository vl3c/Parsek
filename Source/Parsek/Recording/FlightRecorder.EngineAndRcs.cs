using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KSP.UI.Screens;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// One armed engine of the settled-throttle rule: the power it last moved to and since when
    /// it has stayed there.
    /// </summary>
    internal struct EngineThrottleStill
    {
        internal float reference;
        internal double sinceUT;
    }

    /// <summary>
    /// One RCS module's lit-nozzle window (todo RCS-PER-NOZZLE-RECORDING): which of its nozzles
    /// fired within the last <see cref="FlightRecorder.RcsNozzleDropQuietFrames"/> polled frames,
    /// and what the recording last holds for it. <see cref="frame"/> counts this module's own
    /// polls, so the window needs no clock. Lives while the module debounces or records; the
    /// debounce drops it with the module's frame count.
    /// </summary>
    internal sealed class RcsNozzleMaskState
    {
        internal const int NeverFired = int.MinValue;

        internal readonly int nozzleCount;
        internal readonly int[] lastFiredFrame;
        internal int frame;
        internal int litMask;
        /// <summary>The mask the recording holds for the current firing span; 0 = none yet.</summary>
        internal int lastWrittenMask;
        internal int lastWriteFrame;

        internal RcsNozzleMaskState(int nozzleCount)
        {
            this.nozzleCount = nozzleCount;
            lastFiredFrame = new int[nozzleCount];
            for (int i = 0; i < nozzleCount; i++) lastFiredFrame[i] = NeverFired;
        }

        /// <summary>
        /// Advances one polled frame: the nozzles in <paramref name="frameMask"/> fired now, and
        /// a nozzle quiet for <paramref name="dropQuietFrames"/> frames leaves the lit mask.
        /// </summary>
        internal void Observe(int frameMask, int dropQuietFrames)
        {
            frame++;
            int lit = 0;
            for (int i = 0; i < nozzleCount; i++)
            {
                if ((frameMask & (1 << i)) != 0) lastFiredFrame[i] = frame;
                if (lastFiredFrame[i] != NeverFired && frame - lastFiredFrame[i] < dropQuietFrames)
                    lit |= 1 << i;
            }
            litMask = lit;
        }

        /// <summary>
        /// Marks <paramref name="mask"/> as fired this frame and as the mask the recording holds
        /// (a seed event wrote it).
        /// </summary>
        internal void SeedWritten(int mask)
        {
            for (int i = 0; i < nozzleCount; i++)
                if ((mask & (1 << i)) != 0) lastFiredFrame[i] = frame;
            litMask |= mask;
            lastWrittenMask = mask;
            lastWriteFrame = frame;
        }

        internal RcsNozzleMaskState Clone()
        {
            var clone = new RcsNozzleMaskState(nozzleCount)
            {
                frame = frame,
                litMask = litMask,
                lastWrittenMask = lastWrittenMask,
                lastWriteFrame = lastWriteFrame,
            };
            Array.Copy(lastFiredFrame, clone.lastFiredFrame, nozzleCount);
            return clone;
        }
    }

    // Engine and RCS module caching, key encoding, power, debounce, state polling and terminal
    // events.
    public partial class FlightRecorder
    {
        internal static List<(Part part, ModuleEngines engine, int moduleIndex)> CacheEngineModules(Vessel v)
        {
            var result = new List<(Part, ModuleEngines, int)>();
            if (v == null || v.parts == null) return result;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                int midx = 0;
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    var eng = p.Modules[m] as ModuleEngines;
                    if (eng != null)
                    {
                        result.Add((p, eng, midx));
                        midx++;
                    }
                }
            }
            return result;
        }

        internal static ulong EncodeEngineKey(uint pid, int moduleIndex)
        {
            return ((ulong)pid << 8) | (uint)moduleIndex;
        }

        internal static void DecodeEngineKey(ulong key, out uint pid, out int moduleIndex)
        {
            pid = (uint)(key >> 8);
            moduleIndex = (int)(key & 0xFF);
        }

        /// <summary>
        /// Emits synthetic EngineShutdown, RCSStopped, and RoboticMotionStopped events
        /// for all engines/RCS/robotics still active when a recording ends (user stop,
        /// chain boundary, scene change). Without these, ghost plumes and FX may stay
        /// frozen at the last throttle level instead of shutting down at recording end.
        /// Bug #108.
        ///
        /// <para>
        /// S4 JOINS THE SAME CONTRACT via <paramref name="thrustingJetpackParts"/>, and it needs to
        /// for a reason the other families do not have: nothing else can close an EVA thrust pair.
        /// A kerbal switched away from mid-burst (a map click or a `[` press while a translate key
        /// is held) stops being polled by the flight recorder before the false-thrust edge lands,
        /// and the BACKGROUND recorder has no thrust wrapper at all — deliberately, since a
        /// background kerbal receives no input, so the edge can never fire there. An RCS pair left
        /// open at the same handoff is closed by the BG recorder's own CheckRcsState; an EVA thrust
        /// pair would simply stay open, leaving the ghost's plume lit for the rest of the recording
        /// and re-lit on every loop cycle. Optional so the existing call sites (and ~20 test cells)
        /// are unchanged; a null set is exactly the old behaviour.
        /// </para>
        ///
        /// <para>
        /// NONE of the four families' tracking state is mutated here — double-emit safety and
        /// post-emit lifetime are the CALLER's, uniformly across all four. See the jetpack block's
        /// own comment for why that matters more for S4 than for the other three.
        /// </para>
        /// </summary>
        internal static List<PartEvent> EmitTerminalEngineAndRcsEvents(
            HashSet<ulong> activeEngineKeys,
            HashSet<ulong> activeRcsKeys,
            HashSet<ulong> activeRoboticKeys,
            Dictionary<ulong, float> lastRoboticPosition,
            double finalUT,
            string logTag,
            HashSet<uint> thrustingJetpackParts = null)
        {
            var events = new List<PartEvent>();

            // Terminal EvaJetpackThrustStopped for a kerbal still mid-burst.
            //
            // THIS BLOCK DOES NOT MUTATE THE SET, and that is the engine/RCS/robotics convention
            // rather than an omission. The CALLERS own the lifetime: the rails site
            // (EmitTerminalEventsAndClearActiveState) clears every tracking set right after this
            // returns, so a second rails emit sees empty sets and the `Count > 0` gates above write
            // nothing; the STOP site (FinalizeRecordingState) deliberately leaves the sets intact so
            // ResumeAfterFalseAlarm can unwind an abandoned stop and keep tracking the burn that is
            // still running. Removing pids here broke exactly that unwind: after the resume the real
            // thrust-end edge hit `thrustingParts.Remove(pid) == false` in ProcessEvaThrustDebounce
            // and emitted nothing, leaving the pair open to recording end — the very failure the
            // terminal emit exists to prevent. Engines have never had a remove-on-emit and neither
            // does this now.
            if (thrustingJetpackParts != null && thrustingJetpackParts.Count > 0)
            {
                var pids = new List<uint>(thrustingJetpackParts);
                for (int i = 0; i < pids.Count; i++)
                {
                    events.Add(new PartEvent
                    {
                        ut = finalUT,
                        partPersistentId = pids[i],
                        eventType = PartEventType.EvaJetpackThrustStopped,
                        partName = "unknown"
                    });
                    ParsekLog.Verbose(logTag,
                        $"Terminal event: EvaJetpackThrustStopped pid={pids[i]} at " +
                        $"UT={finalUT.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}");
                }
            }

            // Terminal EngineShutdown for each active engine
            if (activeEngineKeys != null && activeEngineKeys.Count > 0)
            {
                // Snapshot keys before iterating (we don't modify the set here, but defensive)
                var keys = new List<ulong>(activeEngineKeys);
                for (int i = 0; i < keys.Count; i++)
                {
                    uint pid; int midx;
                    DecodeEngineKey(keys[i], out pid, out midx);
                    events.Add(new PartEvent
                    {
                        ut = finalUT,
                        partPersistentId = pid,
                        eventType = PartEventType.EngineShutdown,
                        partName = "unknown",
                        moduleIndex = midx
                    });
                    ParsekLog.Verbose(logTag,
                        $"Terminal event: EngineShutdown pid={pid} midx={midx} at UT={finalUT.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}");
                }
            }

            // Terminal RCSStopped for each active RCS
            if (activeRcsKeys != null && activeRcsKeys.Count > 0)
            {
                var keys = new List<ulong>(activeRcsKeys);
                for (int i = 0; i < keys.Count; i++)
                {
                    uint pid; int midx;
                    DecodeEngineKey(keys[i], out pid, out midx);
                    events.Add(new PartEvent
                    {
                        ut = finalUT,
                        partPersistentId = pid,
                        eventType = PartEventType.RCSStopped,
                        partName = "unknown",
                        moduleIndex = midx
                    });
                    ParsekLog.Verbose(logTag,
                        $"Terminal event: RCSStopped pid={pid} midx={midx} at UT={finalUT.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}");
                }
            }

            // Terminal RoboticMotionStopped for each active robotic module
            if (activeRoboticKeys != null && activeRoboticKeys.Count > 0)
            {
                var keys = new List<ulong>(activeRoboticKeys);
                for (int i = 0; i < keys.Count; i++)
                {
                    uint pid; int midx;
                    DecodeEngineKey(keys[i], out pid, out midx);
                    float lastPos = 0f;
                    if (lastRoboticPosition != null)
                        lastRoboticPosition.TryGetValue(keys[i], out lastPos);
                    events.Add(new PartEvent
                    {
                        ut = finalUT,
                        partPersistentId = pid,
                        eventType = PartEventType.RoboticMotionStopped,
                        partName = "unknown",
                        value = lastPos,
                        moduleIndex = midx
                    });
                    ParsekLog.Verbose(logTag,
                        $"Terminal event: RoboticMotionStopped pid={pid} midx={midx} pos={lastPos.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)} at UT={finalUT.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}");
                }
            }

            if (events.Count > 0)
            {
                ParsekLog.Info(logTag,
                    $"Emitted {events.Count} terminal events at UT={finalUT.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}" +
                    $" (engines={activeEngineKeys?.Count ?? 0}, rcs={activeRcsKeys?.Count ?? 0}, robotics={activeRoboticKeys?.Count ?? 0}" +
                    $", jetpack={thrustingJetpackParts?.Count ?? 0})");
            }

            return events;
        }

        internal static bool ShouldRecordEngineAsIgnited(
            bool engineIgnited, bool isOperational, float finalThrust)
        {
            return engineIgnited
                && isOperational
                && !float.IsNaN(finalThrust)
                && !float.IsInfinity(finalThrust)
                && finalThrust > EngineRecordedThrustEpsilon;
        }

        internal static float ComputeRecordedEnginePower(
            float currentThrottle, float finalThrust, float maxThrust)
        {
            if (!float.IsNaN(currentThrottle)
                && !float.IsInfinity(currentThrottle)
                && currentThrottle > EngineRecordedPowerEpsilon)
            {
                return Mathf.Clamp01(currentThrottle);
            }

            if (!float.IsNaN(finalThrust)
                && !float.IsInfinity(finalThrust)
                && finalThrust > EngineRecordedThrustEpsilon
                && !float.IsNaN(maxThrust)
                && !float.IsInfinity(maxThrust)
                && maxThrust > EngineRecordedThrustEpsilon)
            {
                return Mathf.Clamp01(finalThrust / maxThrust);
            }

            return 0f;
        }

        /// <summary>
        /// True when an armed engine's power is off its last recorded value by more than
        /// <see cref="EngineThrottleSettleEpsilon"/>, so standing still would write an event. Both
        /// values must be positive: a settled event refines a burn, it never starts or ends one.
        /// </summary>
        internal static bool IsEngineSettlePending(
            ulong key, float throttle,
            Dictionary<ulong, float> lastThrottleMap,
            Dictionary<ulong, EngineThrottleStill> stillMap)
        {
            if (stillMap == null || !stillMap.ContainsKey(key)) return false;
            if (lastThrottleMap == null || !lastThrottleMap.TryGetValue(key, out float last)) return false;
            if (!(throttle > 0f) || !(last > 0f)) return false;
            float delta = throttle - last;
            return delta > EngineThrottleSettleEpsilon || delta < -EngineThrottleSettleEpsilon;
        }

        /// <summary>
        /// Arms the engines a background rails exit relit by event. The active recorder relights
        /// through <see cref="CheckEngineTransition"/> and arms there; the background one seeds its
        /// sets and writes the relight from the rails-span diff.
        /// </summary>
        internal static void ArmEngineSettleFromEvents(
            List<PartEvent> written, Dictionary<ulong, EngineThrottleStill> stillMap)
        {
            if (written == null || stillMap == null) return;
            for (int i = 0; i < written.Count; i++)
            {
                PartEvent e = written[i];
                if (e.eventType != PartEventType.EngineIgnited
                    && e.eventType != PartEventType.EngineThrottle) continue;
                stillMap[EncodeEngineKey(e.partPersistentId, e.moduleIndex)] =
                    new EngineThrottleStill { reference = e.value, sinceUT = e.ut };
            }
        }

        /// <summary>
        /// Moves an armed engine's still window to this frame's power. Returns true when the power
        /// has stayed within <see cref="EngineThrottleStillNoise"/> of one value for
        /// <see cref="EngineThrottleSettleSeconds"/>. The comparison is against the value the window
        /// started at, never the previous frame, so a slow drift restarts the window.
        /// </summary>
        internal static bool AdvanceEngineThrottleStill(
            ulong key, float throttle, double ut,
            Dictionary<ulong, EngineThrottleStill> stillMap)
        {
            if (stillMap == null || !stillMap.TryGetValue(key, out EngineThrottleStill still)) return false;
            float moved = throttle - still.reference;
            if (moved > EngineThrottleStillNoise || moved < -EngineThrottleStillNoise || ut < still.sinceUT)
            {
                stillMap[key] = new EngineThrottleStill { reference = throttle, sinceUT = ut };
                return false;
            }
            return ut - still.sinceUT >= EngineThrottleSettleSeconds;
        }

        /// <summary>
        /// The one engine event rule both recorders run every physics frame. While the power moves
        /// it writes one <see cref="PartEventType.EngineThrottle"/> per
        /// <see cref="EngineThrottleDeadband"/>; when it stops moving it writes one more, at the
        /// settled value (stamped when the window closes, so events stay in time order).
        ///
        /// <para><paramref name="stillMap"/> holds the ARMED engines only: a key enters with an
        /// EngineIgnited or EngineThrottle written here and leaves with the engine. A seeded engine
        /// is therefore not armed until it writes its own event, so a settled event always follows a
        /// recorded event of the same engine in the same session, and the tail trim, the no-op
        /// classifiers and the phase analyzer read it like the event before it. Null turns the
        /// settled rule off.</para>
        /// </summary>
        internal static void CheckEngineTransition(
            ulong key, uint pid, int moduleIndex, string partName,
            bool ignited, float throttle,
            HashSet<ulong> activeSet, Dictionary<ulong, float> lastThrottleMap, double ut,
            List<PartEvent> events,
            Dictionary<ulong, EngineThrottleStill> stillMap = null)
        {
            bool wasActive = activeSet.Contains(key);
            if (!ignited) stillMap?.Remove(key);

            if (ignited && !wasActive)
            {
                if (PartStateSeeder.ShouldSkipZeroThrottleEngineSeed(throttle))
                {
                    lastThrottleMap.Remove(key);
                    ParsekLog.VerboseRateLimited("Recorder",
                        "engine-zero-throttle-transition-skip|" + key.ToString(CultureInfo.InvariantCulture),
                        $"Part event skipped: EngineIgnited pid={pid} midx={moduleIndex} throttle={throttle.ToString("F2", CultureInfo.InvariantCulture)} (idle engine, #165)",
                        5.0);
                    return;
                }

                activeSet.Add(key);
                events.Add(new PartEvent
                {
                    ut = ut,
                    partPersistentId = pid,
                    eventType = PartEventType.EngineIgnited,
                    partName = partName,
                    value = throttle,
                    moduleIndex = moduleIndex
                });
                lastThrottleMap[key] = throttle;
                if (stillMap != null)
                    stillMap[key] = new EngineThrottleStill { reference = throttle, sinceUT = ut };
            }
            else if (!ignited && wasActive)
            {
                activeSet.Remove(key);
                lastThrottleMap.Remove(key);
                events.Add(new PartEvent
                {
                    ut = ut,
                    partPersistentId = pid,
                    eventType = PartEventType.EngineShutdown,
                    partName = partName,
                    moduleIndex = moduleIndex
                });
            }
            else if (ignited && wasActive)
            {
                float lastT;
                if (!lastThrottleMap.TryGetValue(key, out lastT))
                    lastT = 0f;

                bool still = AdvanceEngineThrottleStill(key, throttle, ut, stillMap);
                float delta = throttle - lastT;
                bool stepped = delta > EngineThrottleDeadband || delta < -EngineThrottleDeadband;
                bool settled = !stepped && still
                    && IsEngineSettlePending(key, throttle, lastThrottleMap, stillMap);
                if (stepped || settled)
                {
                    lastThrottleMap[key] = throttle;
                    events.Add(new PartEvent
                    {
                        ut = ut,
                        partPersistentId = pid,
                        eventType = PartEventType.EngineThrottle,
                        partName = partName,
                        value = throttle,
                        moduleIndex = moduleIndex
                    });
                    if (stepped && stillMap != null && !stillMap.ContainsKey(key))
                        stillMap[key] = new EngineThrottleStill { reference = throttle, sinceUT = ut };
                    if (settled)
                        ParsekLog.Verbose("Recorder",
                            $"Engine throttle settled: pid={pid} midx={moduleIndex} part='{partName}' " +
                            $"last={lastT.ToString("F4", CultureInfo.InvariantCulture)} " +
                            $"settled={throttle.ToString("F4", CultureInfo.InvariantCulture)} " +
                            $"ut={ut.ToString("F2", CultureInfo.InvariantCulture)}");
                }
            }
        }

        /// <summary>
        /// Live half of the cached-module ownership guard: reads the four observable booleans off
        /// the KSP objects and hands them to the pure
        /// <see cref="DecideCachedModulePoll(bool, bool, bool, bool)"/> core.
        ///
        /// <para>
        /// <c>ReferenceEquals</c> is deliberate. Unity's overloaded <c>==</c> on
        /// <c>UnityEngine.Object</c> treats a destroyed-but-not-collected vessel as equal to
        /// <c>null</c>, which would make a destroyed recorded vessel compare equal to a destroyed
        /// foreign one. Identity here is instance identity, nothing more; the
        /// <paramref name="part"/>/<paramref name="module"/> null checks use Unity's operator
        /// because there "destroyed" genuinely means "nothing to read".
        /// </para>
        /// </summary>
        internal static CachedModulePollDecision DecideCachedModulePoll(
            Part part, PartModule module, Vessel recordedVessel)
        {
            bool hasPart = part != null;
            Vessel partVessel = hasPart ? part.vessel : null;
            return DecideCachedModulePoll(
                hasPart,
                module != null,
                hasPart && partVessel != null,
                hasPart && ReferenceEquals(partVessel, recordedVessel));
        }

        /// <summary>
        /// Logs (once per cached key) that a cached module entry was skipped because its part no
        /// longer belongs to the recorded vessel. Returns true when the entry should be polled.
        /// </summary>
        private bool ShouldPollCachedModule(
            Part part, PartModule module, Vessel recordedVessel, ulong key, string family)
        {
            var decision = DecideCachedModulePoll(part, module, recordedVessel);
            if (decision == CachedModulePollDecision.Poll)
                return true;

            if (decision == CachedModulePollDecision.SkipForeignVessel
                && loggedForeignCachedModuleKeys.Add(key))
            {
                uint pid; int midx;
                DecodeEngineKey(key, out pid, out midx);
                ParsekLog.Info("Recorder",
                    $"Cached {family} module dropped from poll: pid={pid} midx={midx} " +
                    $"'{part?.partInfo?.name ?? "unknown"}' is no longer on the recorded vessel " +
                    $"(recordedPid={recordedVessel?.persistentId ?? 0}) — events for it would have " +
                    $"landed in this recording");
            }

            return false;
        }

        private void CheckEngineState(Vessel v)
        {
            if (cachedEngines == null) return;

            double ut = Planetarium.GetUniversalTime();
            for (int i = 0; i < cachedEngines.Count; i++)
            {
                var (part, engine, moduleIndex) = cachedEngines[i];
                if (part == null || engine == null) continue;

                ulong key = EncodeEngineKey(part.persistentId, moduleIndex);
                if (!ShouldPollCachedModule(part, engine, v, key, "engine")) continue;
                bool ignited = ShouldRecordEngineAsIgnited(
                    engine.EngineIgnited, engine.isOperational, engine.finalThrust);
                float recordedPower = ComputeRecordedEnginePower(
                    engine.currentThrottle, engine.finalThrust, engine.maxThrust);
                if (loggedEngineModuleKeys.Add(key))
                {
                    int thrustTransformCount = engine.thrustTransforms != null
                        ? engine.thrustTransforms.Count
                        : 0;
                    string engineId = string.IsNullOrEmpty(engine.engineID) ? "<none>" : engine.engineID;
                    ParsekLog.Verbose("Recorder", $"Engine tracking: '{part.partInfo?.name}' pid={part.persistentId} " +
                        $"midx={moduleIndex} id={engineId} thrustTransforms={thrustTransformCount}");
                }

                reusableEventBuffer.Clear();
                CheckEngineTransition(
                    key, part.persistentId, moduleIndex,
                    part.partInfo?.name ?? "unknown",
                    ignited, recordedPower,
                    activeEngineKeys, lastThrottle, ut, reusableEventBuffer, engineThrottleStill);

                for (int e = 0; e < reusableEventBuffer.Count; e++)
                {
                    PartEvents.Add(reusableEventBuffer[e]);
                    ParsekLog.Verbose("Recorder", $"Part event: {reusableEventBuffer[e].eventType} '{reusableEventBuffer[e].partName}' " +
                        $"pid={reusableEventBuffer[e].partPersistentId} midx={reusableEventBuffer[e].moduleIndex} val={reusableEventBuffer[e].value:F2}");

                    // Some engines with ModuleJettison (e.g. Mainsail/Skipper/Vector) can
                    // visually drop covers on ignition even when isJettisoned polling lags.
                    // Emit a one-shot shroud event on ignition as a reliable fallback.
                    if (reusableEventBuffer[e].eventType == PartEventType.EngineIgnited &&
                        part.FindModuleImplementing<ModuleJettison>() != null)
                    {
                        var shroudEvt = CheckJettisonTransition(
                            part.persistentId,
                            part.partInfo?.name ?? "unknown",
                            isJettisoned: true,
                            jettisonedSet: jettisonedShrouds,
                            ut: ut);
                        if (shroudEvt.HasValue)
                        {
                            PartEvents.Add(shroudEvt.Value);
                            ParsekLog.Info("Recorder", $"Part event: {shroudEvt.Value.eventType} '{shroudEvt.Value.partName}' " +
                                $"pid={shroudEvt.Value.partPersistentId} (engine-ignite fallback)");
                        }
                    }
                }
            }
        }

        internal static List<(Part part, ModuleRCS rcs, int moduleIndex)> CacheRcsModules(Vessel v)
        {
            var result = new List<(Part, ModuleRCS, int)>();
            if (v == null || v.parts == null) return result;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                int midx = 0;
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    var rcs = p.Modules[m] as ModuleRCS;
                    if (rcs != null)
                    {
                        result.Add((p, rcs, midx));
                        midx++;
                    }
                }
            }
            return result;
        }

        internal static float ComputeRcsPower(float[] thrustForces, float thrusterPower)
        {
            if (thrusterPower <= 0f || thrustForces == null || thrustForces.Length == 0)
                return 0f;

            float sum = 0f;
            for (int i = 0; i < thrustForces.Length; i++)
                sum += thrustForces[i];

            float power = sum / (thrusterPower * thrustForces.Length);
            if (power < 0f) power = 0f;
            if (power > 1f) power = 1f;
            return power;
        }

        /// <summary>
        /// Returns true when the RCS frame count has exactly reached the debounce threshold,
        /// meaning this is the first frame where recording should start.
        /// </summary>
        internal static bool ShouldStartRcsRecording(int frameCount, int threshold)
        {
            return frameCount == threshold;
        }

        /// <summary>
        /// Returns true when the RCS frame count is at or above the debounce threshold,
        /// meaning the activation was sustained and is being recorded.
        /// </summary>
        internal static bool IsRcsRecordingSustained(int frameCount, int threshold)
        {
            return frameCount >= threshold;
        }

        internal static void CheckRcsTransition(
            ulong key, uint pid, int moduleIndex, string partName,
            bool active, float power,
            HashSet<ulong> activeSet, Dictionary<ulong, float> lastThrottleMap, double ut,
            List<PartEvent> events)
        {
            bool wasActive = activeSet.Contains(key);

            if (active && !wasActive)
            {
                activeSet.Add(key);
                events.Add(new PartEvent
                {
                    ut = ut,
                    partPersistentId = pid,
                    eventType = PartEventType.RCSActivated,
                    partName = partName,
                    value = power,
                    moduleIndex = moduleIndex
                });
                lastThrottleMap[key] = power;
            }
            else if (!active && wasActive)
            {
                activeSet.Remove(key);
                lastThrottleMap.Remove(key);
                events.Add(new PartEvent
                {
                    ut = ut,
                    partPersistentId = pid,
                    eventType = PartEventType.RCSStopped,
                    partName = partName,
                    moduleIndex = moduleIndex
                });
            }
            else if (active && wasActive)
            {
                float lastP;
                if (!lastThrottleMap.TryGetValue(key, out lastP))
                    lastP = 0f;

                float delta = power - lastP;
                if (delta > 0.05f || delta < -0.05f)
                {
                    lastThrottleMap[key] = power;
                    events.Add(new PartEvent
                    {
                        ut = ut,
                        partPersistentId = pid,
                        eventType = PartEventType.RCSThrottle,
                        partName = partName,
                        value = power,
                        moduleIndex = moduleIndex
                    });
                }
            }
        }

        /// <summary>
        /// True when an RCS module's thrusters fire this frame: the module's RCS toggle is on
        /// (<paramref name="active"/>: <c>rcs_active &amp;&amp; rcsEnabled</c>) AND some thruster
        /// produces force. Stock's <c>ModuleRCS.rcs_active</c> is only the vessel's RCS action
        /// group (decompiled <c>ModuleRCS.FixedUpdate</c>, KSP 1.12.5), which stays on while the
        /// thrusters are silent; <c>FixedUpdate</c> zeroes <c>thrustForces</c> every frame and
        /// writes a nonzero force only for a thruster whose input clears its <c>EPSILON</c>
        /// (0.05) deadzone, so a positive power is exactly "a thruster fired".
        /// </summary>
        internal static bool IsRcsFiring(bool active, float power)
        {
            return active && power > 0f;
        }

        /// <summary>
        /// True when a recording RCS module has been quiet (toggle on, no thruster firing) for
        /// long enough to record RCSStopped (<see cref="RcsStopQuietFrameThreshold"/>).
        /// </summary>
        internal static bool ShouldStopQuietRcs(int quietFrames, int threshold)
        {
            return quietFrames >= threshold;
        }

        /// <summary>
        /// Shared RCS debounce state machine. Manages frame counting, debounce
        /// threshold crossing, throttle change detection, and micro-correction
        /// filtering. Returns any part events produced this frame.
        ///
        /// <para>
        /// The recorded signal is "thrusters firing" (<see cref="IsRcsFiring"/>), not the RCS
        /// toggle: a module starts recording after <see cref="RcsDebounceFrameThreshold"/>
        /// consecutive firing frames and, once recording (a member of
        /// <paramref name="activeSet"/>, by this debounce or by a seed), records RCSStopped at
        /// once when the toggle goes off, or after <see cref="RcsStopQuietFrameThreshold"/>
        /// consecutive quiet frames while it stays on. A firing frame inside the quiet window
        /// cancels it. While a recording key is quiet its <paramref name="frameCountMap"/> entry
        /// holds the NEGATED quiet-frame count; otherwise it is the consecutive firing count.
        /// </para>
        /// <para>
        /// With <paramref name="nozzleStates"/> the module also records which nozzles fire
        /// (<see cref="ApplyRcsNozzleMask"/>); null records the power alone, as before.
        /// </para>
        /// </summary>
        internal static void ProcessRcsDebounce(
            ulong key, uint pid, int moduleIndex, string partName,
            bool active, float[] thrustForces, float thrusterPower, double ut,
            Dictionary<ulong, int> frameCountMap,
            HashSet<ulong> activeSet, Dictionary<ulong, float> throttleMap,
            List<PartEvent> events,
            Dictionary<ulong, RcsNozzleMaskState> nozzleStates = null)
        {
            float power = ComputeRcsPower(thrustForces, thrusterPower);
            bool firing = IsRcsFiring(active, power);
            int count;
            frameCountMap.TryGetValue(key, out count);
            bool wasRecording = activeSet.Contains(key);
            int eventsBefore = events.Count;

            if (wasRecording)
            {
                if (firing)
                {
                    // Recording and firing: a quiet window (negative count) or a seeded key with
                    // no count resumes at the threshold; check for throttle changes.
                    frameCountMap[key] = count > 0 ? count + 1 : RcsDebounceFrameThreshold;
                    CheckRcsTransition(
                        key, pid, moduleIndex, partName,
                        true, power, activeSet, throttleMap, ut, events);
                }
                else if (!active)
                {
                    // RCS toggled off (or the module disabled): stop at once.
                    CheckRcsTransition(
                        key, pid, moduleIndex, partName,
                        false, 0f, activeSet, throttleMap, ut, events);
                    frameCountMap.Remove(key);
                }
                else
                {
                    int quiet = count < 0 ? 1 - count : 1;
                    if (ShouldStopQuietRcs(quiet, RcsStopQuietFrameThreshold))
                    {
                        CheckRcsTransition(
                            key, pid, moduleIndex, partName,
                            false, 0f, activeSet, throttleMap, ut, events);
                        frameCountMap.Remove(key);
                        ParsekLog.Verbose("Recorder",
                            $"RCS stopped firing: '{partName}' pid={pid} midx={moduleIndex} " +
                            $"quietFrames={quiet} (RCS toggle still on) " +
                            $"ut={ut.ToString("F2", CultureInfo.InvariantCulture)}");
                    }
                    else
                    {
                        frameCountMap[key] = -quiet;
                    }
                }
            }
            else if (firing)
            {
                count = count > 0 ? count + 1 : 1;
                frameCountMap[key] = count;

                if (ShouldStartRcsRecording(count, RcsDebounceFrameThreshold)
                    || count > RcsDebounceFrameThreshold)
                {
                    // Debounce threshold crossed (or a seeded count already past it) - emit RCSActivated
                    CheckRcsTransition(
                        key, pid, moduleIndex, partName,
                        true, power, activeSet, throttleMap, ut, events);
                }
                // else: count < threshold, still debouncing - skip
            }
            else
            {
                // Not firing and not recording: a filtered micro-correction or an idle module.
                // Drop any stale per-key state.
                frameCountMap.Remove(key);
                throttleMap.Remove(key);
            }

            if (nozzleStates != null)
                ApplyRcsNozzleMask(
                    key, pid, moduleIndex, partName, firing ? thrustForces : null,
                    wasRecording, activeSet.Contains(key), ut, nozzleStates, events, eventsBefore);
        }

        /// <summary>
        /// The lit-nozzle mask of one polled frame: bit i set when <c>thrustForces[i]</c> is
        /// positive (stock zeroes every force each step and writes a nonzero one only for a
        /// nozzle past its deadzone). 0 for a module whose mask is not recorded
        /// (<see cref="IsRcsNozzleMaskRecordable"/>).
        /// </summary>
        internal static int ComputeRcsFrameNozzleMask(float[] thrustForces)
        {
            if (thrustForces == null || !IsRcsNozzleMaskRecordable(thrustForces.Length)) return 0;
            int mask = 0;
            for (int i = 0; i < thrustForces.Length; i++)
                if (thrustForces[i] > 0f) mask |= 1 << i;
            return mask;
        }

        /// <summary>
        /// True for a module whose nozzles the recorder tells apart: 2 to
        /// <see cref="RcsNozzleMaskMaxNozzles"/> of them (one nozzle's mask is always 1; more
        /// than 24 do not fit a float's exact integers).
        /// </summary>
        internal static bool IsRcsNozzleMaskRecordable(int nozzleCount)
            => nozzleCount >= 2 && nozzleCount <= RcsNozzleMaskMaxNozzles;

        /// <summary>
        /// Whether a recording module writes <see cref="PartEventType.RCSNozzles"/> this frame:
        /// never a zero mask; always the first mask of a firing span (<paramref name="started"/>,
        /// or nothing written yet); a nozzle joining the lit set at once; a mask that only drops
        /// nozzles at most once per <see cref="RcsNozzleDropCoalesceFrames"/> frames.
        /// </summary>
        internal static bool ShouldWriteRcsNozzleMask(
            int litMask, int lastWrittenMask, int framesSinceLastWrite, bool started)
        {
            if (litMask == 0) return false;
            if (started || lastWrittenMask == 0) return true;
            if (litMask == lastWrittenMask) return false;
            if ((litMask & ~lastWrittenMask) != 0) return true;
            return framesSinceLastWrite >= RcsNozzleDropCoalesceFrames;
        }

        internal static int CountRcsNozzleBits(int mask)
        {
            int n = 0;
            for (uint m = (uint)mask; m != 0; m &= m - 1) n++;
            return n;
        }

        internal static string FormatRcsNozzleMask(int mask)
            => "0x" + mask.ToString("X", CultureInfo.InvariantCulture);

        /// <summary>
        /// The nozzle half of <see cref="ProcessRcsDebounce"/>, run after the power half decided
        /// this frame. The window tracks from the first firing frame of the start debounce, so
        /// the first mask is the OR of the debounce frames; it is written at the RCSActivated's UT
        /// and inserted before it (<paramref name="eventsBefore"/> is where the power half's events
        /// start), so the activation already draws the right nozzles. The window ends with the
        /// firing span or the failed debounce. <paramref name="firingForces"/> is null on a frame
        /// that does not fire.
        /// </summary>
        internal static void ApplyRcsNozzleMask(
            ulong key, uint pid, int moduleIndex, string partName,
            float[] firingForces, bool wasRecording, bool nowRecording, double ut,
            Dictionary<ulong, RcsNozzleMaskState> nozzleStates,
            List<PartEvent> events, int eventsBefore)
        {
            nozzleStates.TryGetValue(key, out RcsNozzleMaskState state);
            if (!nowRecording && firingForces == null)
            {
                // Stopped, a failed start debounce, or an idle module.
                if (state != null) nozzleStates.Remove(key);
                return;
            }

            int nozzleCount = firingForces != null ? firingForces.Length : state?.nozzleCount ?? 0;
            if (!IsRcsNozzleMaskRecordable(nozzleCount))
            {
                if (state != null) nozzleStates.Remove(key);
                return;
            }
            if (state == null || state.nozzleCount != nozzleCount)
            {
                state = new RcsNozzleMaskState(nozzleCount);
                nozzleStates[key] = state;
            }

            state.Observe(ComputeRcsFrameNozzleMask(firingForces), RcsNozzleDropQuietFrames);
            if (!nowRecording) return;

            bool started = !wasRecording;
            if (!ShouldWriteRcsNozzleMask(
                    state.litMask, state.lastWrittenMask, state.frame - state.lastWriteFrame, started))
                return;

            var evt = new PartEvent
            {
                ut = ut,
                partPersistentId = pid,
                eventType = PartEventType.RCSNozzles,
                partName = partName,
                value = state.litMask,
                moduleIndex = moduleIndex
            };
            int at = started ? IndexOfRcsActivation(events, eventsBefore, pid, moduleIndex) : -1;
            if (at >= 0) events.Insert(at, evt);
            else events.Add(evt);

            int previous = state.lastWrittenMask;
            state.lastWrittenMask = state.litMask;
            state.lastWriteFrame = state.frame;
            ParsekLog.VerboseRateLimited("Recorder",
                "rcs-nozzles-" + key.ToString(CultureInfo.InvariantCulture),
                $"RCS nozzles: pid={pid} midx={moduleIndex} mask={FormatRcsNozzleMask(state.litMask)} " +
                $"lit={CountRcsNozzleBits(state.litMask)}/{nozzleCount} " +
                $"previous={FormatRcsNozzleMask(previous)} start={started} " +
                $"ut={ut.ToString("F2", CultureInfo.InvariantCulture)}", 5.0);
        }

        private static int IndexOfRcsActivation(List<PartEvent> events, int from, uint pid, int moduleIndex)
        {
            for (int i = from; i < events.Count; i++)
                if (events[i].eventType == PartEventType.RCSActivated
                    && events[i].partPersistentId == pid && events[i].moduleIndex == moduleIndex)
                    return i;
            return -1;
        }

        private void CheckRcsState(Vessel v)
        {
            if (cachedRcsModules == null) return;

            double ut = Planetarium.GetUniversalTime();
            for (int i = 0; i < cachedRcsModules.Count; i++)
            {
                var (part, rcs, moduleIndex) = cachedRcsModules[i];
                if (part == null || rcs == null) continue;

                ulong key = EncodeEngineKey(part.persistentId, moduleIndex);
                if (!ShouldPollCachedModule(part, rcs, v, key, "rcs")) continue;
                bool active = rcs.rcs_active && rcs.rcsEnabled;
                if (loggedRcsModuleKeys.Add(key))
                {
                    int thrusterCount = rcs.thrusterTransforms != null ? rcs.thrusterTransforms.Count : 0;
                    int forceCount = rcs.thrustForces != null ? rcs.thrustForces.Length : 0;
                    ParsekLog.Verbose("Recorder", $"RCS tracking: '{part.partInfo?.name}' pid={part.persistentId} " +
                        $"midx={moduleIndex} thrusters={thrusterCount} forces={forceCount} power={rcs.thrusterPower:F2}");
                }

                uint pid = part.persistentId;
                string partName = part.partInfo?.name ?? "unknown";

                reusableEventBuffer.Clear();
                ProcessRcsDebounce(
                    key, pid, moduleIndex, partName,
                    active, rcs.thrustForces, rcs.thrusterPower, ut,
                    rcsActiveFrameCount, activeRcsKeys, lastRcsThrottle, reusableEventBuffer,
                    rcsNozzleStates);
                for (int e = 0; e < reusableEventBuffer.Count; e++)
                {
                    PartEvents.Add(reusableEventBuffer[e]);
                    ParsekLog.Verbose("Recorder", $"Part event: {reusableEventBuffer[e].eventType} '{reusableEventBuffer[e].partName}' " +
                        $"pid={reusableEventBuffer[e].partPersistentId} midx={reusableEventBuffer[e].moduleIndex} val={reusableEventBuffer[e].value:F2}");
                }
            }
        }
    }
}
