using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // The Waterfall engine and thruster plumes of a ghost, once a drawn frame (GhostWaterfallPlumes).
    internal static partial class GhostPlaybackLogic
    {
        #region Waterfall plumes

        /// <summary>The cost line of a ghost's plumes prints once in this many seconds.</summary>
        internal const float WaterfallPlumeReportSeconds = 10f;

        /// <summary>
        /// Points every controller of a ghost's plumes at the engine or thruster info whose power
        /// it reads. The infos move with the plumes at a chain seam, so once is enough.
        /// </summary>
        internal static void BindWaterfallPlumes(GhostPlaybackState state)
        {
            if (state?.waterfallPlumes == null) return;
            int bound = 0, unbound = 0;
            for (int s = 0; s < state.waterfallPlumes.sets.Count; s++)
            {
                WaterfallPlumeSet set = state.waterfallPlumes.sets[s];
                for (int c = 0; c < set.controllers.Length; c++)
                {
                    WaterfallPlumeController controller = set.controllers[c];
                    if (controller.engineModuleIndices != null)
                    {
                        BindPlumeEngines(state, set.partPersistentId, controller);
                        if (Array.Exists(controller.engines, e => e != null)) bound++; else unbound++;
                    }
                    else if (WaterfallPlumePlan.IsEngineInput(controller.plan.input))
                    {
                        if (controller.engineModuleIndex >= 0 && state.engineInfos != null)
                            state.engineInfos.TryGetValue(FlightRecorder.EncodeEngineKey(
                                set.partPersistentId, controller.engineModuleIndex), out controller.engine);
                        if (controller.engine != null) bound++; else unbound++;
                    }
                    else if (controller.plan.input == WaterfallPlumeInput.Rcs)
                    {
                        if (controller.rcsModuleIndex >= 0 && state.rcsInfos != null)
                            state.rcsInfos.TryGetValue(FlightRecorder.EncodeEngineKey(
                                set.partPersistentId, controller.rcsModuleIndex), out controller.rcs);
                        if (controller.rcs != null) bound++; else unbound++;
                    }
                }
            }
            BindPulseEngines(state);
            ParsekLog.Verbose("GhostWaterfallPlume",
                $"Waterfall plumes bound: ghost \"{state.vesselName}\" sets={state.waterfallPlumes.sets.Count} " +
                $"controllers={bound} unbound={unbound} pulseEngines={state.waterfallPlumes.pulses.Count}");
        }

        private static void BindPlumeEngines(GhostPlaybackState state, uint pid, WaterfallPlumeController controller)
        {
            controller.engines = new EngineGhostInfo[controller.engineModuleIndices.Length];
            for (int i = 0; i < controller.engines.Length; i++)
                if (controller.engineModuleIndices[i] >= 0 && state.engineInfos != null)
                    state.engineInfos.TryGetValue(FlightRecorder.EncodeEngineKey(
                        pid, controller.engineModuleIndices[i]), out controller.engines[i]);
        }

        /// <summary>
        /// One frame of a ghost's Waterfall plumes, from the engine and thruster powers its part
        /// events set, at the recorded UT the caller drew it at (<c>state.drawnUT</c>). Runs last in the
        /// unsuppressed tail; a ghost without plumes pays one compare.
        /// </summary>
        internal static void UpdateWaterfallPlumes(GhostPlaybackState state)
        {
            GhostWaterfallPlumes plumes = state?.waterfallPlumes;
            if (plumes == null) return;
            long start = Stopwatch.GetTimestamp();
            var frame = new WaterfallPlumeFrame
            {
                distance = state.lastRenderDistance, ut = state.drawnUT,
                speed = state.lastInterpolatedSurfaceVelocitySource != GhostSurfaceVelocitySource.None
                    ? state.lastInterpolatedSurfaceVelocity.magnitude : float.NaN,
            };
            ReadWaterfallPlumeClock(ref frame);
            if (plumes.usesAir && RefreshEngineAir(state))
            {
                frame.air = WaterfallLightFxPlan.ResolveAirInput(state.engineAir.density);
                frame.mach = state.engineAir.mach;
            }
            if (plumes.hidden)
            {
                plumes.hidden = false;
                for (int s = 0; s < plumes.sets.Count; s++) plumes.sets[s].snap = true;
            }
            for (int p = 0; p < plumes.pulses.Count; p++) UpdatePulseEngine(plumes.pulses[p], frame.deltaTime);
            int written = 0, lit = 0;
            for (int s = 0; s < plumes.sets.Count; s++)
            {
                WaterfallPlumeSet set = plumes.sets[s];
                written += WaterfallPlumeEval.Update(set, frame);
                if (set.anyVisible) lit++;
            }
            if (lit == 0) return;
            DrawWaterfallPlumesForCamera(plumes);
            ReportWaterfallPlumeCost(state, plumes, frame.now, lit, written, Stopwatch.GetTimestamp() - start);
        }

        /// <summary>Takes a ghost's plumes off the screen for a suppressed frame. The next drawn
        /// frame starts them at the engines' powers, with no ramp.</summary>
        internal static void HideWaterfallPlumes(GhostPlaybackState state)
        {
            GhostWaterfallPlumes plumes = state?.waterfallPlumes;
            if (plumes == null || plumes.hidden) return;
            plumes.hidden = true;
            for (int p = 0; p < plumes.pulses.Count; p++) RestartPulseEngine(plumes.pulses[p]);
            for (int s = 0; s < plumes.sets.Count; s++)
            {
                WaterfallPlumeSet set = plumes.sets[s];
                set.anyVisible = false;
                set.snap = true;
                for (int i = 0; i < set.instances.Count; i++)
                    if (!set.instances[i].hidden) WaterfallPlumeEval.Hide(set.instances[i]);
            }
        }

        /// <summary>A new loop cycle starts every plume at its engine's power.</summary>
        internal static void SnapWaterfallPlumes(GhostPlaybackState state)
        {
            if (state?.waterfallPlumes?.sets == null) return;
            for (int s = 0; s < state.waterfallPlumes.sets.Count; s++) state.waterfallPlumes.sets[s].snap = true;
            for (int p = 0; p < state.waterfallPlumes.pulses.Count; p++)
                RestartPulseEngine(state.waterfallPlumes.pulses[p]);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadWaterfallPlumeClockCore(ref WaterfallPlumeFrame frame)
        {
            frame.deltaTime = TimeWarp.deltaTime;
            frame.now = Time.time;
        }

        private static readonly Func<float, float, float> WaterfallPerlin = SampleWaterfallPerlin;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float SampleWaterfallPerlin(float x, float y) => Mathf.PerlinNoise(x, y);

        private static void ReadWaterfallPlumeClock(ref WaterfallPlumeFrame frame)
        {
            frame.perlin = WaterfallPerlin;
            ReadWaterfallPlumeClockCore(ref frame);
        }

        // What ModuleWaterfallFX.LateUpdate does for the camera: the blend mode of an HDR camera,
        // and the draw order of a plume that blends by alpha.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DrawWaterfallPlumesForCamera(GhostWaterfallPlumes plumes)
        {
            FlightCamera flight = FlightCamera.fetch;
            Camera cam = flight != null && flight.cameras != null && flight.cameras.Length > 0 ? flight.cameras[0] : null;
            if (cam == null) return;
            bool hdr = cam.allowHDR;
            if (hdr != plumes.hdr)
            {
                plumes.hdr = hdr;
                for (int s = 0; s < plumes.sets.Count; s++)
                    for (int m = 0; m < plumes.sets[s].materials.Count; m++)
                        GhostVisualBuilder.SetWaterfallHdr(plumes.sets[s].materials[m], hdr);
            }
            Vector3 position = Vector3.zero, forward = Vector3.zero;
            bool read = false;
            for (int s = 0; s < plumes.sets.Count; s++)
            {
                WaterfallPlumeSet set = plumes.sets[s];
                if (!set.anyVisible || set.sorted.Count == 0) continue;
                if (!read)
                {
                    read = true;
                    position = cam.transform.position;
                    forward = cam.transform.forward;
                }
                int queue = -1;
                for (int r = 0; r < set.sorted.Count; r++)
                {
                    Renderer renderer = set.sorted[r].renderer;
                    if (renderer == null || !renderer.enabled) continue;
                    Material material = set.sorted[r].material;
                    if (queue < 0 || set.mixedBlend)
                    {
                        float depth = Math.Min(
                            Vector3.Dot(renderer.bounds.center - position, forward),
                            Vector3.Dot(renderer.transform.position - position, forward));
                        queue = WaterfallPlumeEval.DepthQueue(depth, set.sorted[r].alpha);
                    }
                    if (material.renderQueue != queue) material.renderQueue = queue;
                }
            }
        }

        // The measured cost of a ghost's lit plumes, so a slow scene can be read from its log.
        private static void ReportWaterfallPlumeCost(GhostPlaybackState state, GhostWaterfallPlumes plumes,
            float now, int lit, int written, long ticks)
        {
            plumes.ticks += ticks;
            if (ticks > plumes.worstTicks) plumes.worstTicks = ticks;
            plumes.frames++;
            plumes.written += written;
            if (float.IsNaN(plumes.lastReport) || now < plumes.lastReport) plumes.lastReport = now;
            if (now - plumes.lastReport < WaterfallPlumeReportSeconds) return;
            double usPerTick = 1e6 / Stopwatch.Frequency;
            ParsekLog.Verbose("GhostWaterfallPlume",
                $"Waterfall plume cost: ghost \"{state.vesselName}\" sets={plumes.sets.Count} lit={lit} " +
                $"frames={plumes.frames} avgUs={(plumes.ticks * usPerTick / plumes.frames).ToString("F1", CultureInfo.InvariantCulture)} " +
                $"worstUs={(plumes.worstTicks * usPerTick).ToString("F1", CultureInfo.InvariantCulture)} " +
                $"writesPerFrame={((double)plumes.written / plumes.frames).ToString("F1", CultureInfo.InvariantCulture)} " +
                $"distance={state.lastRenderDistance.ToString("F0", CultureInfo.InvariantCulture)}m");
            plumes.ticks = 0L;
            plumes.worstTicks = 0L;
            plumes.frames = 0;
            plumes.written = 0L;
            plumes.lastReport = now;
        }

        #endregion
    }
}
