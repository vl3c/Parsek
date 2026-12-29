using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The lights of Aviation Lights, Surface Mounted Lights and Engine Lighting Relit on replays (todo
    /// MOD-LIGHTS-ON-REPLAYS, lane PP-123): a real craft is switched or fired, the recorder's own polls write
    /// the events, and every light of the ghost is held against the real part's.
    /// </summary>
    public class LightModGhostTests
    {
        private const string Category = "LightMods";
        private const string CostCategory = "LightModsCost";
        private const string Tag = "LightMods";
        private const string Hull = "fuelTank";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly InGameTestRunner runner;

        public LightModGhostTests(InGameTestRunner runner)
        {
            this.runner = runner;
        }

        // =====================================================================================
        // the craft
        // =====================================================================================

        /// <summary>A craft: <paramref name="parts"/>[0] is the root, the rest sit round its side.</summary>
        internal static ConfigNode Author(Vessel anchor, IList<Part> parts, Action<ConfigNode, string> customize)
        {
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(parts.Count);
            var nodes = new ConfigNode[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                float turn = (i - 1) * 360f / Math.Max(1, parts.Count - 1);
                Vector3 at = i == 0 ? Vector3.zero : Quaternion.Euler(0f, turn, 0f) * new Vector3(0f, 0f, 0.63f);
                nodes[i] = GhostCoOrbitalRig.AuthorPartNode(parts[i].partInfo, ids[i], 0, at, null, null, customize);
                if (i == 0) continue;
                nodes[i].SetValue("rotation", KSPUtil.WriteQuaternion(Quaternion.Euler(0f, turn - 90f, 0f)), true);
                nodes[i].SetValue("srfN", "srfAttach, 0", true);
                nodes[i].SetValue("attm", ((int)AttachModes.SRF_ATTACH).ToString(IC), true);
            }
            Orbit o = anchor.orbit;
            return ProtoVessel.CreateVesselNode("parsektest-lights", VesselType.Probe,
                new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis,
                    o.meanAnomalyAtEpoch, o.epoch, o.referenceBody), 0, nodes);
        }

        internal static IEnumerator Spawn(ConfigNode node, double alongTrack, string label, Action<Vessel> live)
        {
            uint pid = GhostCoOrbitalRig.SpawnCoOrbital(node, FlightGlobals.ActiveVessel, alongTrack, label, Tag);
            InGameAssert.IsTrue(pid != 0, label + " could not be spawned");
            Vessel real = null;
            IEnumerator wait = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, label, v => real = v);
            while (wait.MoveNext()) yield return wait.Current;
            InGameAssert.IsNotNull(real, label + " never loaded");
            // Modules that make their light in Start have it a moment later.
            yield return new WaitForSeconds(1f);
            live(real);
        }

        internal static void RequireOrbit()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || active.situation != Vessel.Situations.ORBITING)
                InGameAssert.Skip("the craft is spawned beside an orbiting vessel, situation=" + active?.situation);
        }

        private static Part Prefab(string name)
        {
            AvailablePart info = PartLoader.getPartInfoByName(name);
            InGameAssert.IsNotNull(info, name + " is a stock part");
            return info.partPrefab;
        }

        private static List<Part> PrefabsWith(Func<Part, bool> wanted)
            => PartLoader.LoadedPartsList.Select(ap => ap?.partPrefab)
                .Where(p => p != null && p.Modules != null && wanted(p)).ToList();

        // =====================================================================================
        // light against light
        // =====================================================================================

        /// <summary>One light as its part sees it.</summary>
        private struct Lamp
        {
            public Vector3 at;
            public Color color;
            public float range, spot, intensity;
            public LightType type;

            public override string ToString() => string.Format(IC, "{0} at ({1:F2},{2:F2},{3:F2}) i={4:F2} r={5:F1} spot={6:F0} rgb=({7:F2},{8:F2},{9:F2})",
                type, at.x, at.y, at.z, intensity, range, type == LightType.Spot ? spot : 0f, color.r, color.g, color.b);
        }

        /// <summary>The lights of one part that shine now; a part fixed to it has its own transform tree.</summary>
        private static List<Lamp> Shining(Transform part, Part real, HashSet<Light> without = null)
        {
            var found = new List<Lamp>();
            foreach (Light l in part.GetComponentsInChildren<Light>(false))
            {
                if (!l.enabled || l.intensity <= 0.02f || (without != null && without.Contains(l))) continue;
                if (real != null && l.GetComponentInParent<Part>() != real) continue;
                Quaternion inverse = Quaternion.Inverse(part.rotation);
                found.Add(new Lamp
                {
                    at = inverse * (l.transform.position - part.position), color = l.color, range = l.range,
                    spot = l.spotAngle, intensity = l.intensity, type = l.type,
                });
            }
            return found;
        }

        /// <summary>
        /// The lights stock itself hangs in an engine's flame (the <c>fx_exhaustLight_*</c> keys): stock keeps
        /// them in <c>FXGroup.lights</c>, and <c>ModuleEngines</c> copies them per nozzle into its own groups
        /// (decompiled). A replay leaves them out, with or without a light mod (GHOST-ENGINE-EXHAUST-LIGHT-MISSING,
        /// owner ruling 2026-11-24).
        /// </summary>
        private static HashSet<Light> StockFlameLights(Part part)
        {
            IEnumerable<FXGroup> groups = part.fxGroups;
            foreach (ModuleEngines e in part.FindModulesImplementing<ModuleEngines>())
                groups = groups.Concat(new[] { e.runningGroup, e.powerGroup })
                    .Concat(e.runningGroups ?? new List<FXGroup>()).Concat(e.powerGroups ?? new List<FXGroup>());
            return new HashSet<Light>(groups.Where(g => g != null && g.lights != null).SelectMany(g => g.lights).Where(l => l != null));
        }

        /// <summary>What sets the two parts' lights apart, or null. Both lists hold what shines now.</summary>
        private static string Difference(List<Lamp> real, List<Lamp> ghost)
        {
            if (real.Count != ghost.Count) return string.Format(IC, "{0} real light(s), {1} on the ghost", real.Count, ghost.Count);
            foreach (Lamp r in real)
            {
                Lamp g = ghost.OrderBy(x => (x.at - r.at).sqrMagnitude + (r.type == x.type ? 0f : 1f)).First();
                bool same = g.type == r.type && (g.at - r.at).magnitude < 0.03f
                    && Math.Abs(g.range - r.range) < 0.05f * r.range + 0.05f
                    && Math.Abs(g.intensity - r.intensity) < 0.05f * r.intensity + 0.03f
                    && (r.type != LightType.Spot || Math.Abs(g.spot - r.spot) < 1f)
                    && Math.Abs(g.color.r - r.color.r) + Math.Abs(g.color.g - r.color.g) + Math.Abs(g.color.b - r.color.b) < 0.05f;
                if (!same) return "real " + r + ", ghost " + g;
            }
            return null;
        }

        private static Transform GhostPart(GhostCoOrbitalRig.LiveGhost ghost, Part part)
        {
            Transform t = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, part.persistentId);
            InGameAssert.IsNotNull(t, "the ghost has a part for " + part.partInfo.name);
            return t;
        }

        internal static GhostCoOrbitalRig.LiveGhost Build(
            ConfigNode snapshot, Vessel real, List<PartEvent> events, double startUT, string label)
        {
            InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(snapshot, "parsektest-" + label,
                "ParsekTest_" + label, events, real.vesselName, real.persistentId, startUT,
                out GhostCoOrbitalRig.LiveGhost ghost, out string fail), label + ": no ghost: " + fail);
            GhostCoOrbitalRig.NeutralisePhysics(ghost.State.ghost, out _, out _);
            ghost.State.ghost.SetActive(true);
            ghost.State.lastRenderDistance = 10.0;
            return ghost;
        }

        // =====================================================================================
        // lamps
        // =====================================================================================

        private sealed class LampPart
        {
            public Part part;
            public Transform ghost;
            public int frames, apart, lit;
            public string firstWrong;
            public bool flashes;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT, RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Every lamp part of Aviation Lights and Surface Mounted Lights and a stock lamp on one real craft, each navigation lamp in another flash pattern and the 4-way lamp with two sides lit: for ten seconds the ghost's lights stand, shine and flash as the real ones, and go out with them")]
        public IEnumerator LampsShineAsTheRealOnes()
        {
            RequireOrbit();
            List<Part> lamps = PrefabsWith(p => p.Modules.Contains(ModPartModuleTable.NavLightModuleName)
                || (p.Modules.Contains(ModPartModuleTable.EvaLightModuleName) && p.partInfo.name.StartsWith("W485", StringComparison.Ordinal))
                || p.Modules.Contains(ModPartModuleTable.MultiPointLightModuleName));
            if (lamps.Count == 0) InGameAssert.Skip("neither Aviation Lights nor Surface Mounted Lights is installed");
            // Aviation Lights asks the ship itself for its electricity, which stock's cheat does not reach.
            var parts = new List<Part> { Prefab(Hull), Prefab("batteryPack") };
            parts.AddRange(lamps);
            parts.AddRange(new[] { "spotLight1.v2", "spotLight1" }.Select(PartLoader.getPartInfoByName)
                .Where(ap => ap != null).Select(ap => ap.partPrefab).Take(1));

            Vessel real = null;
            GhostCoOrbitalRig.LiveGhost ghost = null;
            try
            {
                IEnumerator spawn = Spawn(Author(FlightGlobals.ActiveVessel, parts, null), 150.0, "lamps", v => real = v);
                while (spawn.MoveNext()) yield return spawn.Current;
                InGameAssert.AreEqual(parts.Count, real.parts.Count, "the craft must be whole");

                ConfigNode dark = FlightRecorder.TryBackupSnapshot(real);
                double startUT = Planetarium.GetUniversalTime();
                var sets = new PartTrackingSets();
                PartStateSeeder.SeedPartStates(real, sets, FlightRecorder.CacheEngineModules(real),
                    FlightRecorder.CacheRcsModules(real), seedColorChangerLights: true, logTag: Tag);
                var modules = ModPartModulePoll.Cache(real, Tag);
                var buffer = new List<PartEvent>();
                var sink = new PartParityPollSink();
                Action poll = () =>
                {
                    foreach (PartResource r in real.parts.SelectMany(p => p.Resources))
                        if (r.resourceName == "ElectricCharge") r.amount = r.maxAmount;
                    double ut = Planetarium.GetUniversalTime();
                    PartStatePoller.PollLights(real, sets.lightsOn, sets.blinkingLights, sets.lightBlinkRates, buffer, ut, sink);
                    ModPartModulePoll.Poll(real, modules, ModPartStateSets.From(sets), ut, sink);
                };
                poll();
                InGameAssert.AreEqual(0, sink.Events.Count, "a dark craft writes no events");

                yield return new WaitForSeconds(0.5f);
                var watched = new List<LampPart>();
                int pattern = 0;
                foreach (Part part in real.parts)
                {
                    bool flashes = SwitchOn(part, ref pattern);
                    if (LampsOf(part) > 0) watched.Add(new LampPart { part = part, flashes = flashes });
                }
                poll();
                InGameAssert.IsTrue(sink.Events.Count >= watched.Count,
                    "every lamp writes its switch, got " + sink.Events.Count.ToString(IC));

                ghost = Build(dark, real, sink.Events, startUT, "lamps");
                foreach (LampPart w in watched) w.ghost = GhostPart(ghost, w.part);
                int told = sink.Events.Count;
                float begun = Time.time, settled = begun + 2.5f, end = begun + 12.5f;
                string shot = null;
                while (Time.time < end)
                {
                    yield return null;
                    poll();
                    Place(ghost, real);
                    GhostPlaybackLogic.ApplyPartEvents(-1, ghost.Recording, Planetarium.GetUniversalTime(), ghost.State);
                    // A stock lamp brightens slowly; the flashes run from the first moment.
                    if (Time.time < settled) continue;
                    foreach (LampPart w in watched) Watch(w);
                    if (shot == null && Time.time > begun + 6f)
                    {
                        shot = "lightmods-lamps";
                        yield return Photograph(real, ghost, shot);
                    }
                }
                InGameAssert.AreEqual(told, sink.Events.Count, "a flash is no event: only the switches are recorded");

                foreach (Part part in real.parts) SwitchOff(part);
                poll();
                InGameAssert.IsTrue(sink.Events.Count > told, "the switch-off is recorded");
                ghost.Recording.PartEvents.AddRange(sink.Events.Skip(told));
                for (float until = Time.time + 3f; Time.time < until;)
                {
                    yield return null;
                    GhostPlaybackLogic.ApplyPartEvents(-1, ghost.Recording, Planetarium.GetUniversalTime(), ghost.State);
                }
                var wrong = new List<string>();
                foreach (LampPart w in watched)
                {
                    // Real and ghost may turn a flash one frame apart.
                    float share = w.frames > 0 ? (float)w.apart / w.frames : 1f;
                    ParsekLog.Info(Tag, string.Format(IC,
                        "lamp part='{0}' flashes={1} frames={2} lit={3} apart={4:P1} realAfter={5} ghostAfter={6}{7}",
                        w.part.partInfo.name, w.flashes, w.frames, w.lit, share, Shining(w.part.transform, w.part).Count,
                        Shining(w.ghost, null).Count, w.firstWrong != null ? " first: " + w.firstWrong : ""));
                    if (w.lit == 0) wrong.Add(w.part.partInfo.name + " never shone");
                    else if (share > (w.flashes ? 0.1f : 0f)) wrong.Add(w.part.partInfo.name + ": " + w.firstWrong);
                    else if (Shining(w.ghost, null).Count > 0) wrong.Add(w.part.partInfo.name + " stays lit");
                }
                InGameAssert.IsTrue(wrong.Count == 0, string.Join("; ", wrong.ToArray()));
            }
            finally
            {
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                if (real != null && real.state != Vessel.State.DEAD) real.Die();
            }
        }

        private static void Watch(LampPart w)
        {
            List<Lamp> real = Shining(w.part.transform, w.part), mine = Shining(w.ghost, null);
            w.frames++;
            if (real.Count > 0) w.lit++;
            string wrong = Difference(real, mine);
            if (wrong == null) return;
            w.apart++;
            if (w.firstWrong == null || real.Count == mine.Count) w.firstWrong = wrong;
        }

        /// <summary>Lights every lamp of a part; true when it flashes. The 4-way lamp gets two of its sides.</summary>
        private static bool SwitchOn(Part part, ref int pattern)
        {
            bool flashes = false;
            int side = 0, sides = part.Modules.OfType<ModuleLight>().Count();
            foreach (PartModule m in part.Modules)
            {
                if (m.moduleName == ModPartModuleTable.NavLightModuleName)
                {
                    string[] press = { "SetLightFlashOn", "SetLightDoubleFlashOn", "SetLightIntervalOn", "SetLightOn" };
                    flashes = pattern % 4 != 3;
                    Press(m, press[pattern++ % 4]);
                }
                else if (m is ModuleLight light && (sides == 1 || side++ % 2 == 1)) light.LightsOn();
            }
            return flashes;
        }

        private static int LampsOf(Part part) => part.Modules.Cast<PartModule>()
            .Count(m => m is ModuleLight || m.moduleName == ModPartModuleTable.NavLightModuleName);

        private static void SwitchOff(Part part)
        {
            foreach (PartModule m in part.Modules)
                if (m.moduleName == ModPartModuleTable.NavLightModuleName) Press(m, "SetLightOff");
                else if (m is ModuleLight light) light.LightsOff();
        }

        private static void Press(PartModule module, string method)
        {
            var info = module.GetType().GetMethod(method, Type.EmptyTypes);
            InGameAssert.IsNotNull(info, module.moduleName + " has no " + method);
            info.Invoke(module, null);
        }

        // =====================================================================================
        // engines and decouplers
        // =====================================================================================

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT, RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Engine Lighting Relit: five real engines burn one by one, and the light of each ghost, worked out from the recorded power alone, is as strong, wide, coloured and placed as the mod's own; it is out after the shutdown")]
        public IEnumerator EnginesShineAsTheRealOnes()
        {
            RequireOrbit();
            var engines = new[] { "liquidEngine3.v2", "liquidEngine2.v2", "nuclearEngine", "ionEngine", "solidBooster.sm.v2" }
                .Select(PartLoader.getPartInfoByName).Where(ap => ap != null).Select(ap => ap.partPrefab)
                .Where(p => p.Modules.Contains(GhostVisualBuilder.EngineLightModuleName)).ToList();
            if (engines.Count == 0) InGameAssert.Skip("Engine Lighting Relit is not installed");
            bool fuelBefore = CheatOptions.InfinitePropellant, electricBefore = CheatOptions.InfiniteElectricity;
            CheatOptions.InfinitePropellant = true;
            CheatOptions.InfiniteElectricity = true;
            var wrong = new List<string>();
            try
            {
                for (int i = 0; i < engines.Count; i++)
                {
                    IEnumerator burn = BurnBeside(engines[i], wrong);
                    while (burn.MoveNext()) yield return burn.Current;
                    // The next engine takes the same place, inside the 200 m where stock unpacks a craft.
                    yield return new WaitForSeconds(0.5f);
                }
            }
            finally
            {
                CheatOptions.InfinitePropellant = fuelBefore;
                CheatOptions.InfiniteElectricity = electricBefore;
            }
            InGameAssert.IsTrue(wrong.Count == 0, string.Join("; ", wrong.ToArray()));
        }

        private static IEnumerator BurnBeside(Part prefab, List<string> wrong)
        {
            const float percent = 60f;
            string name = prefab.partInfo.name;
            Vessel real = null;
            GhostCoOrbitalRig.LiveGhost ghost = null;
            PartParityFxHold hold = null;
            try
            {
                ConfigNode node = Author(FlightGlobals.ActiveVessel, new[] { prefab }, (module, moduleName) =>
                {
                    if (!moduleName.StartsWith("ModuleEngines", StringComparison.Ordinal)) return;
                    module.SetValue("independentThrottle", "True", true);
                    module.SetValue("independentThrottlePercentage", percent.ToString(IC), true);
                    module.SetValue("exhaustDamage", "False", true);
                });
                IEnumerator spawn = Spawn(node, 150.0, "engine " + name, v => real = v);
                while (spawn.MoveNext()) yield return spawn.Current;
                // A lone engine would be out of the 350 m in seconds, where stock packs it: no thrust, so the
                // recorder writes a shutdown, while the mod goes on reading the throttle.
                hold = PartParityFxHold.Attach(real, FlightGlobals.ActiveVessel);

                ConfigNode cold = FlightRecorder.TryBackupSnapshot(real);
                double startUT = Planetarium.GetUniversalTime();
                List<(Part part, ModuleEngines engine, int moduleIndex)> cached = FlightRecorder.CacheEngineModules(real);
                var active = new HashSet<ulong>();
                var throttles = new Dictionary<ulong, float>();
                var still = new Dictionary<ulong, EngineThrottleStill>();
                var events = new List<PartEvent>();
                ghost = Build(cold, real, null, startUT, "engine");
                GhostPlaybackLogic.StopAllEngineFx(ghost.State);
                Part part = real.rootPart;
                Transform mine = GhostPart(ghost, part);
                Action frame = () =>
                {
                    double ut = Planetarium.GetUniversalTime();
                    events.Clear();
                    foreach ((Part p, ModuleEngines e, int index) in cached)
                        FlightRecorder.CheckEngineTransition(FlightRecorder.EncodeEngineKey(p.persistentId, index),
                            p.persistentId, index, name,
                            FlightRecorder.ShouldRecordEngineAsIgnited(e.EngineIgnited, e.isOperational, e.finalThrust),
                            FlightRecorder.ComputeRecordedEnginePower(e.currentThrottle, e.finalThrust, e.maxThrust),
                            active, throttles, ut, events, still);
                    ghost.Recording.PartEvents.AddRange(events);
                    Place(ghost, real);
                    GhostPlaybackLogic.ApplyPartEvents(-1, ghost.Recording, ut, ghost.State);
                    GhostPlaybackLogic.UpdateEngineLights(ghost.State);
                };
                cached[0].engine.Activate();
                for (float until = Time.time + 6f; Time.time < until;) { yield return null; frame(); }

                // The mod's flicker goes up and down about a mean, which is what the ghost shows.
                var realMean = new Lamp();
                var ghostMean = new Lamp();
                var flameMean = new Lamp();
                HashSet<Light> flame = StockFlameLights(part);
                int frames = 0, realLit = 0, ghostLit = 0, flameLit = 0, thrusting = 0;
                for (float until = Time.time + 3f; Time.time < until;)
                {
                    yield return null;
                    frame();
                    frames++;
                    if (!real.packed && cached.Any(c => c.engine.finalThrust > 0f)) thrusting++;
                    List<Lamp> mod = Shining(part.transform, part, flame);
                    foreach (Lamp l in mod) { Add(ref realMean, l); realLit++; }
                    foreach (Lamp l in Shining(part.transform, part).Except(mod)) { Add(ref flameMean, l); flameLit++; }
                    foreach (Lamp l in Shining(mine, null)) { Add(ref ghostMean, l); ghostLit++; }
                }
                Divide(ref realMean, Math.Max(1, realLit));
                Divide(ref ghostMean, Math.Max(1, ghostLit));
                Divide(ref flameMean, Math.Max(1, flameLit));
                float power = cached[0].engine.currentThrottle;
                yield return Photograph(real, ghost, "lightmods-" + name.Replace('.', '-'), 3f);

                foreach ((Part part, ModuleEngines engine, int moduleIndex) c in cached) c.engine.Shutdown();
                for (float until = Time.time + 2f; Time.time < until;) { yield return null; frame(); }
                List<Lamp> after = Shining(mine, null), realAfter = Shining(part.transform, part, flame);
                ParsekLog.Info(Tag, string.Format(IC,
                    "engine part='{0}' throttle={1:F2} frames={2} thrusting={7} lit=({8},{9}) real=[{3}] ghost=[{4}] after=(real {5:F2}, ghost {6:F2}) stockFlame={11} [{12}] hold: {10}",
                    name, power, frames, realMean, ghostMean, realAfter.Sum(l => l.intensity), after.Sum(l => l.intensity),
                    thrusting, realLit, ghostLit, hold.Describe(), flameLit, flameMean));

                bool solid = prefab.FindModuleImplementing<ModuleEngines>().throttleLocked;
                string problem = thrusting != frames
                        ? string.Format(IC, "the real engine gave thrust on {0} of {1} frames", thrusting, frames)
                    : realLit != frames || ghostLit != frames
                        ? string.Format(IC, "lit on {0} (real) and {1} (ghost) of {2} frames", realLit, ghostLit, frames)
                    : Math.Abs(ghostMean.intensity - realMean.intensity) > 0.1f * realMean.intensity + 0.05f ? "strength"
                    : Math.Abs(ghostMean.range - realMean.range) > 0.05f * realMean.range ? "range"
                    : (ghostMean.at - realMean.at).magnitude > 0.05f ? "place"
                    : Math.Abs(ghostMean.color.r - realMean.color.r) + Math.Abs(ghostMean.color.g - realMean.color.g)
                        + Math.Abs(ghostMean.color.b - realMean.color.b) > 0.08f ? "colour"
                    // A solid booster cannot be shut down; a hot nozzle may glow on, on both.
                    : !solid && Math.Abs(after.Sum(l => l.intensity) - realAfter.Sum(l => l.intensity)) > 0.3f ? "after the shutdown"
                    : null;
                if (problem != null) wrong.Add(name + ": " + problem + ": real " + realMean + ", ghost " + ghostMean);
            }
            finally
            {
                if (hold != null) UnityEngine.Object.Destroy(hold.gameObject);
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                if (real != null && real.state != Vessel.State.DEAD) real.Die();
            }
        }

        private static void Add(ref Lamp sum, Lamp l)
        {
            sum.at += l.at;
            sum.color += l.color;
            sum.range += l.range;
            sum.intensity += l.intensity;
            sum.type = l.type;
        }

        private static void Divide(ref Lamp sum, int count)
        {
            sum.at /= count;
            sum.color /= count;
            sum.range /= count;
            sum.intensity /= count;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Engine Lighting Relit: a decoupler that fires on a replay flashes with the strength, colour and reach the mod's own light has on the real part, and the flash is gone a moment later")]
        public IEnumerator DecouplersFlashAsTheRealOnes()
        {
            RequireOrbit();
            var parts = new[] { "Decoupler.1", "radialDecoupler" }.Select(PartLoader.getPartInfoByName)
                .Where(ap => ap != null).Select(ap => ap.partPrefab)
                .Where(p => p.Modules.Contains(GhostVisualBuilder.DecouplerLightModuleName)).ToList();
            if (parts.Count == 0) InGameAssert.Skip("Engine Lighting Relit is not installed");
            var at = new GameObject("ParsekTest_Flash");
            runner.TrackForCleanup(at);
            foreach (Part prefab in parts)
            {
                string name = prefab.partInfo.name;
                Vessel real = null;
                try
                {
                    IEnumerator spawn = Spawn(Author(FlightGlobals.ActiveVessel, new[] { prefab }, null),
                        150.0, "decoupler " + name, v => real = v);
                    while (spawn.MoveNext()) yield return spawn.Current;
                    // The mod's light waits on the part, switched off, with its strength already set.
                    Light own = real.rootPart.GetComponentInChildren<Light>(true);
                    InGameAssert.IsNotNull(own, name + " has the mod's light");
                    at.transform.position = real.rootPart.transform.position;
                    HashSet<Light> before = FlashLights();
                    InGameAssert.IsTrue(GhostVisualBuilder.SpawnDecouplerFlash(at.transform, name), name + " flashes");
                    Light flash = FlashLights().Except(before).Single();
                    ParsekLog.Info(Tag, string.Format(IC,
                        "decoupler part='{0}' real=(i={1:F2} r={2:F1}) ghost=(i={3:F2} r={4:F1} on={5})",
                        name, own.intensity, own.range, flash.intensity, flash.range, flash.enabled));
                    InGameAssert.IsTrue(flash.enabled && Math.Abs(flash.intensity - own.intensity) < 0.02f
                        && Math.Abs(flash.range - own.range) < 0.1f && flash.color == own.color,
                        name + ": another flash than the real one's");
                    yield return new WaitForSeconds(0.5f);
                    InGameAssert.IsTrue(flash == null, name + ": the flash is gone");
                }
                finally
                {
                    if (real != null && real.state != Vessel.State.DEAD) real.Die();
                }
            }
        }

        private static HashSet<Light> FlashLights()
            => new HashSet<Light>(UnityEngine.Object.FindObjectsOfType<Light>().Where(l => l.name == "GhostDecouplerFlash"));

        // =====================================================================================
        // a mod removed later
        // =====================================================================================

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A recording whose light mod is gone: a stock part saved with the mod's modules and events, and a part that no longer exists, still replay, dark")]
        public void ARemovedLightModReplaysDark()
        {
            double t0 = Planetarium.GetUniversalTime();
            Part hull = Prefab(Hull);
            Recording rec = ModPartModuleGhostTests.Fixture(hull, t0,
                (ModPartModuleTable.NavLightModuleName, "navLightSwitch", "1"),
                (GhostVisualBuilder.EngineLightModuleName, "isEnabled", "True"));
            ConfigNode gone = rec.GhostVisualSnapshot.AddNode("PART");
            gone.AddValue("name", "parsektest.no.such.lamp");
            gone.AddValue("persistentId", (ModPartModuleGhostTests.PartPid + 1111u).ToString(IC));
            ModPartModuleGhostTests.AddEvent(rec, t0 + 1.0, PartEventType.LightOn, 1f, 1);
            ModPartModuleGhostTests.AddEvent(rec, t0 + 2.0, PartEventType.LightOn, 4f, 3);
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                GhostPlaybackLogic.ApplyPartEvents(-1, rec, t0 + 5.0, state);
                GhostPlaybackLogic.UpdateEngineLights(state);
                InGameAssert.IsNotNull(GhostVisualBuilder.FindGhostPartTransform(state.ghost, ModPartModuleGhostTests.PartPid),
                    "the part itself is drawn");
                InGameAssert.AreEqual(0, state.ghost.GetComponentsInChildren<Light>(true).Count(l => l.enabled), "no light");
            });
        }

        // =====================================================================================
        // cost
        // =====================================================================================

        [InGameTest(Category = CostCategory, Scene = GameScenes.FLIGHT,
            Description = "Frame time of the engine lights of 1, 3 and 6 replays, 4 m apart (every light falls on every ship) and 40 m apart (each on its own), nine burning engines each, against the same replays with their lights off, uncapped (lane PP-123)")]
        public IEnumerator EngineLightFrameTime()
        {
            Part engine = PartLoader.getPartInfoByName("liquidEngine3.v2")?.partPrefab;
            if (engine == null || !engine.Modules.Contains(GhostVisualBuilder.EngineLightModuleName))
                InGameAssert.Skip("Engine Lighting Relit is not installed");
            const int most = 6, enginesEach = 9, timed = 200, repeats = 2;
            int vSyncBefore = QualitySettings.vSyncCount, capBefore = Application.targetFrameRate,
                pixelLightsBefore = QualitySettings.pixelLightCount;
            var ghosts = new List<GhostPlaybackState>();
            double t0 = Planetarium.GetUniversalTime();
            try
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                // The test game runs at the lowest quality; a player's draws several lights per mesh.
                QualitySettings.pixelLightCount = 8;
                for (int g = 0; g < most; g++) ghosts.Add(BuildCluster(engine, enginesEach, t0, g));
                foreach (float apart in new[] { 4f, 40f })
                foreach (int count in new[] { 1, 3, most })
                {
                    for (int g = 0; g < most; g++) ghosts[g].ghost.SetActive(g < count);
                    var off = new List<double>();
                    var on = new List<double>();
                    int lights = 0;
                    for (int repeat = 0; repeat < repeats; repeat++)
                        foreach (bool lit in new[] { false, true })
                            for (int f = -20; f < timed; f++)
                            {
                                lights = Math.Max(lights, LightClusters(ghosts, count, lit, apart));
                                yield return null;
                                if (f >= 0) (lit ? on : off).Add(Time.unscaledDeltaTime * 1000.0);
                            }
                    ParsekLog.Info(Tag, string.Format(IC,
                        "Engine light cost: replays={0} engines={1} lights={2} apart={9} offMs={3:F2} onMs={4:F2} lightMs={5:F2} p95=({6:F2},{7:F2}) pixelLights={8}",
                        count, count * enginesEach, lights, GhostFireReachTiming.Quantile(off, 0.5), GhostFireReachTiming.Quantile(on, 0.5),
                        GhostFireReachTiming.Quantile(on, 0.5) - GhostFireReachTiming.Quantile(off, 0.5),
                        GhostFireReachTiming.Quantile(off, 0.95), GhostFireReachTiming.Quantile(on, 0.95), QualitySettings.pixelLightCount, apart));
                    InGameAssert.AreEqual(Math.Min(count * GhostPlaybackLogic.EngineLightsPerGhost, EngineLightBudget.MaxInScene),
                        lights, "the lights that shine with " + count.ToString(IC) + " replays");
                }
            }
            finally
            {
                QualitySettings.vSyncCount = vSyncBefore;
                Application.targetFrameRate = capBefore;
                QualitySettings.pixelLightCount = pixelLightsBefore;
            }
        }

        /// <summary>A ghost of nine burning engines round a tank.</summary>
        private GhostPlaybackState BuildCluster(Part engine, int count, double t0, int slot)
        {
            Recording rec = ModPartModuleGhostTests.Fixture(Prefab(Hull), t0);
            foreach (ConfigNode snapshot in new[] { rec.GhostVisualSnapshot, rec.VesselSnapshot })
                for (int e = 1; e <= count; e++)
                {
                    ConfigNode part = snapshot.AddNode("PART");
                    part.AddValue("name", engine.partInfo.name);
                    part.AddValue("persistentId", (ModPartModuleGhostTests.PartPid + (uint)e * 1111u).ToString(IC));
                    part.AddValue("position", KSPUtil.WriteVector(Quaternion.Euler(0f, e * 40f, 0f) * new Vector3(0f, -1f, 1.5f)));
                    part.AddValue("rotation", KSPUtil.WriteQuaternion(Quaternion.identity));
                }
            GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(rec, "ParsekTest_LightCost" + slot.ToString(IC));
            InGameAssert.IsNotNull(build?.root, "no ghost built");
            runner.TrackForCleanup(build.root);
            var state = new GhostPlaybackState { ghost = build.root, vesselName = rec.VesselName, lastRenderDistance = 20.0 + slot };
            GhostPlaybackLogic.PopulateGhostInfoDictionaries(state, build);
            GhostCoOrbitalRig.NeutralisePhysics(build.root, out _, out _);
            InGameAssert.AreEqual(count, state.engineInfos?.Count ?? 0, "every engine is on the ghost");
            return state;
        }

        /// <summary>One frame of <paramref name="count"/> ghosts in front of the camera; how many engine lights shine.</summary>
        private static int LightClusters(List<GhostPlaybackState> ghosts, int count, bool lit, float apart)
        {
            Transform cam = FlightCamera.fetch.mainCamera.transform;
            int shining = 0;
            for (int g = 0; g < count; g++)
            {
                GhostPlaybackState state = ghosts[g];
                state.ghost.transform.position = cam.position + cam.forward * (apart > 10f ? 150f : 20f) + cam.right * (apart * (g - (count - 1) * 0.5f));
                state.ghost.transform.rotation = cam.rotation;
                // The plumes stay out on both sides of the comparison: only the lights are measured.
                foreach (EngineGhostInfo e in state.engineInfos.Values) e.currentPower = lit ? 1f : 0f;
                GhostPlaybackLogic.UpdateEngineLights(state);
                shining += state.synthesizedMotionInfos.engineLights.Count(l => l.light.enabled);
            }
            return shining;
        }

        // =====================================================================================
        // pictures
        // =====================================================================================

        internal const float GhostSide = 6f;

        /// <summary>The ghost beside the real craft, turned the same way.</summary>
        internal static void Place(GhostCoOrbitalRig.LiveGhost ghost, Vessel real)
        {
            Transform root = real.rootPart.transform;
            Transform mine = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, real.rootPart.persistentId);
            Transform ghostRoot = ghost.State.ghost.transform;
            ghostRoot.rotation = root.rotation * Quaternion.Inverse(mine.rotation) * ghostRoot.rotation;
            ghostRoot.position += root.position + root.right * GhostSide - mine.position;
        }

        /// <summary>
        /// One picture, the real craft on the left and the ghost on the right, in Screenshots.
        /// <paramref name="settle"/> is for a flame: Unity may stop a particle system no camera sees, and one just
        /// come into view is still short.
        /// </summary>
        private static IEnumerator Photograph(Vessel real, GhostCoOrbitalRig.LiveGhost ghost, string label, float settle = 0f)
        {
            InGameAssert.IsTrue(TestCommandCaptureScreenshot.IsValidLabel(label), "not a picture name: " + label);
            Camera.CameraCallback pose = c =>
            {
                if (FlightCamera.fetch == null || c != FlightCamera.fetch.mainCamera || real == null) return;
                Place(ghost, real);
                Transform root = real.rootPart.transform;
                Vector3 focus = root.position + root.right * (GhostSide * 0.5f);
                FlightCamera.fetch.GetCameraTransform().SetPositionAndRotation(
                    focus - root.forward * (GhostSide * 1.2f), Quaternion.LookRotation(root.forward, root.up));
            };
            Camera.onPreCull += pose;
            FlightCamera.fetch.DeactivateUpdate();
            GameEvents.onHideUI.Fire();
            try
            {
                yield return null;
                for (float until = Time.time + settle; Time.time < until;) yield return null;
                string folder = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty,
                    TestCommandCaptureScreenshot.ScreenshotsDirName);
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, TestCommandCaptureScreenshot.FileNameFor(label));
                if (File.Exists(path)) File.Delete(path);
                ScreenCapture.CaptureScreenshot(path);
                yield return null;
                yield return null;
            }
            finally
            {
                Camera.onPreCull -= pose;
                GameEvents.onShowUI.Fire();
                FlightCamera.fetch.ActivateUpdate();
            }
        }
    }
}
