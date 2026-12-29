using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Ghosts draw the Waterfall plumes of their engines and thrusters (todo
    /// GHOST-WATERFALL-PLUMES): every patched part's plume lights at full power and goes out,
    /// and the cost of many lit ghosts is measured. Both skip without Waterfall.
    /// </summary>
    public class WaterfallPlumeGhostTests
    {
        private const uint FirstPartPid = 100000u;
        private const uint PartPidStep = 1111u;

        private const int CostGhosts = 20;
        private const int CostEnginesPerGhost = 5;
        private const int CostFrames = 120;

        /// <summary>The most a frame may spend driving the lit engines of the cost test.</summary>
        private const double CostLimitMs = 6.0;

        private static GhostCoOrbitalRig.LiveGhost BuildGhost(string partName, int parts, float spacing, string label)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", label);
            for (int i = 0; i < parts; i++)
            {
                ConfigNode node = snapshot.AddNode("PART");
                node.AddValue("name", partName);
                node.AddValue("persistentId", (FirstPartPid + (uint)i * PartPidStep).ToString(CultureInfo.InvariantCulture));
                node.AddValue("parent", "0");
                node.AddValue("position", KSPUtil.WriteVector(new Vector3(i * spacing, 0f, 0f)));
                node.AddValue("rotation", "0,0,0,1");
            }
            if (!GhostCoOrbitalRig.TryBuildGhostFromSnapshot(snapshot, "parsektest-" + label + "-"
                    + System.Guid.NewGuid().ToString("N").Substring(0, 8), "ParsekTest_" + label, null, label,
                    FirstPartPid, double.NaN, out GhostCoOrbitalRig.LiveGhost ghost, out string _)) return null;
            GhostCoOrbitalRig.NeutralisePhysics(ghost.Build.root, out int _, out int _);
            ghost.Build.root.SetActive(true);
            Vessel active = FlightGlobals.ActiveVessel;
            ghost.State.lastInterpolatedBodyName = active != null && active.mainBody != null ? active.mainBody.name : null;
            ghost.State.lastInterpolatedAltitude = active != null ? active.altitude : 0.0;
            ghost.State.lastRenderDistance = 50.0;
            ghost.State.visualFxSuppressed = false;
            return ghost;
        }

        // The part events the recorder writes when every engine and thruster of the ghost runs.
        private static void SetPower(GhostCoOrbitalRig.LiveGhost ghost, bool on)
        {
            double ut = Planetarium.GetUniversalTime();
            List<PartEvent> events = ghost.Recording.PartEvents;
            events.Clear();
            ghost.State.partEventIndex = 0;
            ghost.State.drawnUT = ut;
            if (ghost.State.engineInfos != null)
                foreach (EngineGhostInfo info in ghost.State.engineInfos.Values)
                {
                    // The start seed of an engine in the other state: what follows is a change, and an
                    // ignition or flameout curve plays from it.
                    events.Add(new PartEvent
                    {
                        ut = ut, partPersistentId = info.partPersistentId, moduleIndex = info.moduleIndex,
                        eventType = on ? PartEventType.EngineShutdown : PartEventType.EngineIgnited, value = on ? 0f : 1f,
                    });
                    events.Add(new PartEvent
                    {
                        ut = ut, partPersistentId = info.partPersistentId, moduleIndex = info.moduleIndex,
                        eventType = on ? PartEventType.EngineIgnited : PartEventType.EngineShutdown, value = on ? 1f : 0f,
                    });
                }
            if (ghost.State.rcsInfos != null)
                foreach (RcsGhostInfo info in ghost.State.rcsInfos.Values)
                    events.Add(new PartEvent
                    {
                        ut = ut, partPersistentId = info.partPersistentId, moduleIndex = info.moduleIndex,
                        eventType = on ? PartEventType.RCSActivated : PartEventType.RCSStopped, value = on ? 1f : 0f,
                    });
            GhostPlaybackLogic.ApplyPartEvents(-1, ghost.Recording, ut, ghost.State, true);
        }

        private static int LitRenderers(GhostPlaybackState state)
        {
            int lit = 0;
            foreach (WaterfallPlumeSet set in state.waterfallPlumes.sets)
                foreach (WaterfallPlumeInstance instance in set.instances)
                    foreach (Renderer r in instance.root.GetComponentsInChildren<Renderer>(false))
                        if (r.enabled) lit++;
            return lit;
        }

        private static void DrawFrame(GhostPlaybackState state, double seconds)
        {
            state.drawnUT += seconds;
            GhostPlaybackLogic.UpdateWaterfallPlumes(state);
        }

        private static bool AnyVisible(GhostPlaybackState state)
        {
            foreach (WaterfallPlumeSet set in state.waterfallPlumes.sets)
                if (set.anyVisible) return true;
            return false;
        }

        [InGameTest(Category = "WaterfallCompat", Scene = GameScenes.FLIGHT,
            Description = "Waterfall installed: the ghost of every patched engine and thruster draws its Waterfall plume at full power and none after shutdown")]
        public IEnumerator EveryPatchedPartsGhostPlumeLightsAndGoesOut()
        {
            if (!WaterfallCompat.IsWaterfallAssemblyLoaded())
            {
                InGameAssert.Skip("Waterfall not installed; rerun after the CKAN install.");
                yield break;
            }
            var names = new List<string>();
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                Part prefab = ap?.partPrefab;
                if (prefab == null || !WaterfallCompat.PartHasWaterfallModule(prefab)) continue;
                if (prefab.FindModuleImplementing<ModuleEngines>() == null
                    && prefab.FindModuleImplementing<ModuleRCS>() == null) continue;
                names.Add(ap.name);
            }
            InGameAssert.IsGreaterThan(names.Count, 0, "no Waterfall engine or thruster on this install (config pack missing?)");

            var failures = new List<string>();
            var particleParts = new List<string>();
            int lit = 0, renderers = 0;
            double buildMs = 0.0, worstBuildMs = 0.0;
            string worstBuild = "-";
            foreach (string name in names)
            {
                yield return null;
                long start = Stopwatch.GetTimestamp();
                GhostCoOrbitalRig.LiveGhost ghost = BuildGhost(name, 1, 0f, "WaterfallPlume");
                double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                buildMs += ms;
                if (ms > worstBuildMs) { worstBuildMs = ms; worstBuild = name; }
                if (ghost == null) { failures.Add(name + ": no ghost"); continue; }
                try
                {
                    GhostPlaybackState state = ghost.State;
                    if (state.waterfallPlumes == null) { particleParts.Add(name); continue; }
                    int missing = 0;
                    foreach (WaterfallPlumeSet set in state.waterfallPlumes.sets) missing += set.missingTargets;
                    if (missing > 0) failures.Add(name + ": " + missing.ToString(CultureInfo.InvariantCulture) + " config transforms not on the model");
                    // A recording with no engine event at all plays its engines running (debris boosters).
                    SetPower(ghost, false);
                    GhostPlaybackLogic.UpdateWaterfallPlumes(state);
                    if (LitRenderers(state) > 0) failures.Add(name + ": lit before ignition");
                    SetPower(ghost, true);
                    // Into the middle of every ignition curve of the config packs, the shortest 2 s.
                    for (int i = 0; i < 5; i++) DrawFrame(state, 0.2);
                    int drawn = LitRenderers(state);
                    if (drawn == 0) failures.Add(name + ": dark at full power");
                    else { lit++; renderers += drawn; }
                    SetPower(ghost, false);
                    // Longer than the slowest spool down of the config packs.
                    int left = 5000;
                    while (left > 0 && AnyVisible(state)) { left--; DrawFrame(state, 0.02); }
                    if (LitRenderers(state) > 0) failures.Add(name + ": still lit after shutdown");
                }
                finally
                {
                    GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                }
            }
            ParsekLog.Info("WaterfallCompat",
                $"plume sweep: parts={names.Count} lit={lit} renderers={renderers} keptParticles={particleParts.Count} " +
                $"[{string.Join(",", particleParts.ToArray())}] avgBuildMs={(buildMs / names.Count).ToString("F1", CultureInfo.InvariantCulture)} " +
                $"worstBuildMs={worstBuildMs.ToString("F1", CultureInfo.InvariantCulture)} ({worstBuild}) failures={failures.Count}");
            InGameAssert.IsGreaterThan(lit, 0, "no ghost drew a Waterfall plume");
            InGameAssert.IsTrue(failures.Count == 0, failures.Count.ToString(CultureInfo.InvariantCulture)
                + " parts: " + string.Join("; ", failures.ToArray()));
        }

        [InGameTest(Category = "WaterfallCompat", Scene = GameScenes.FLIGHT,
            Description = "Waterfall installed: the frame cost of 20 ghosts with 5 lit Waterfall engines each stays under the limit")]
        public IEnumerator ManyLitGhostsCostStaysUnderTheLimit()
        {
            if (!WaterfallCompat.IsWaterfallAssemblyLoaded())
            {
                InGameAssert.Skip("Waterfall not installed; rerun after the CKAN install.");
                yield break;
            }
            string partName = PartLoader.getPartInfoByName("liquidEngine2.v2") != null ? "liquidEngine2.v2" : "liquidEngine2";
            Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
            InGameAssert.IsNotNull(cam, "no flight camera");

            int vSync = QualitySettings.vSyncCount, target = Application.targetFrameRate;
            var ghosts = new List<GhostCoOrbitalRig.LiveGhost>();
            try
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                for (int i = 0; i < CostGhosts; i++)
                {
                    yield return null;
                    GhostCoOrbitalRig.LiveGhost ghost = BuildGhost(partName, CostEnginesPerGhost, 2f, "WaterfallCost");
                    InGameAssert.IsNotNull(ghost, "no ghost built for " + partName);
                    ghosts.Add(ghost);
                    ghost.Build.root.transform.position = cam.transform.position + cam.transform.forward * 80f
                        + cam.transform.right * ((i % 5 - 2) * 12f) + cam.transform.up * ((i / 5 - 1.5f) * 12f);
                }
                InGameAssert.IsNotNull(ghosts[0].State.waterfallPlumes, partName + " ghost has no Waterfall plume");

                var frameMs = new double[2];
                var driveMs = new double[2];
                double worstDriveMs = 0.0;
                int litEngines = 0;
                for (int phase = 0; phase < 2; phase++)
                {
                    foreach (GhostCoOrbitalRig.LiveGhost g in ghosts) SetPower(g, phase == 1);
                    for (int warm = 0; warm < 30; warm++)
                    {
                        yield return null;
                        foreach (GhostCoOrbitalRig.LiveGhost g in ghosts) GhostPlaybackLogic.UpdateWaterfallPlumes(g.State);
                    }
                    float start = Time.realtimeSinceStartup;
                    long ticks = 0L;
                    for (int f = 0; f < CostFrames; f++)
                    {
                        yield return null;
                        long before = Stopwatch.GetTimestamp();
                        for (int g = 0; g < ghosts.Count; g++) GhostPlaybackLogic.UpdateWaterfallPlumes(ghosts[g].State);
                        long spent = Stopwatch.GetTimestamp() - before;
                        ticks += spent;
                        if (phase == 1) worstDriveMs = System.Math.Max(worstDriveMs, spent * 1000.0 / Stopwatch.Frequency);
                    }
                    frameMs[phase] = (Time.realtimeSinceStartup - start) * 1000.0 / CostFrames;
                    driveMs[phase] = ticks * 1000.0 / Stopwatch.Frequency / CostFrames;
                }
                foreach (GhostCoOrbitalRig.LiveGhost g in ghosts)
                    foreach (WaterfallPlumeSet set in g.State.waterfallPlumes.sets)
                        if (set.anyVisible) litEngines++;
                ParsekLog.Info("WaterfallCompat",
                    $"plume cost: part={partName} ghosts={ghosts.Count} litSets={litEngines} " +
                    $"litRenderers={LitRenderers(ghosts[0].State) * ghosts.Count} " +
                    $"driveMsDark={driveMs[0].ToString("F3", CultureInfo.InvariantCulture)} " +
                    $"driveMsLit={driveMs[1].ToString("F3", CultureInfo.InvariantCulture)} " +
                    $"worstDriveMs={worstDriveMs.ToString("F3", CultureInfo.InvariantCulture)} " +
                    $"frameMsDark={frameMs[0].ToString("F2", CultureInfo.InvariantCulture)} " +
                    $"frameMsLit={frameMs[1].ToString("F2", CultureInfo.InvariantCulture)}");
                InGameAssert.AreEqual(CostGhosts * CostEnginesPerGhost, litEngines, "every engine must be lit for the measure to count");
                InGameAssert.IsTrue(driveMs[1] < CostLimitMs,
                    $"driving {litEngines} lit engines took {driveMs[1].ToString("F2", CultureInfo.InvariantCulture)} ms a frame " +
                    $"(limit {CostLimitMs.ToString("F1", CultureInfo.InvariantCulture)} ms)");
            }
            finally
            {
                foreach (GhostCoOrbitalRig.LiveGhost g in ghosts) GhostCoOrbitalRig.DestroyLiveGhost(g);
                QualitySettings.vSyncCount = vSync;
                Application.targetFrameRate = target;
            }
        }
    }
}
