using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static Parsek.InGameTests.ModPartModuleGhostTests;
using static Parsek.InGameTests.PartPackGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Far Future Technologies' and SpaceDust's own modules on ghosts (todo NERTEA-PARTS-2), on every
    /// loaded part that carries one, through the real ghost build. Each cell skips without the mod.
    /// </summary>
    public class NerteaPartGhostTests
    {
        private const string Category = "NerteaParts";
        private const float Step = 0.02f;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every pulse engine flashes, lights its plume and moves its clip while it burns, and is dark after")]
        public void EveryPulseEnginePulses()
            => OnEveryPart("pulses", new[] { PulseEnginePlan.ModuleName }, prefab =>
            {
                string problem = null;
                WithGhost(Fixture(prefab, Planetarium.GetUniversalTime()), state =>
                {
                    List<GhostPulseEngine> pulses = state.waterfallPlumes?.pulses;
                    int modules = PulseEnginePlan.ParseAll(prefab.partInfo.partConfig).Count;
                    if (pulses == null || pulses.Count != modules)
                    {
                        problem = $"{pulses?.Count ?? 0} pulse engines on the ghost for {modules} modules";
                        return;
                    }
                    for (int p = 0; p < pulses.Count && problem == null; p++)
                        problem = CheckPulses(prefab, state.waterfallPlumes, pulses[p]);
                });
                return problem;
            }, Category);

        private static string CheckPulses(Part prefab, GhostWaterfallPlumes plumes, GhostPulseEngine pulse)
        {
            string id = "'" + pulse.plan.engineId + "'";
            if (pulse.engine == null) return id + " has no engine to follow";
            if (pulse.plan.lightTransformName.Length > 0 && pulse.light == null) return id + " has no flash";
            // The laser engine's clip holds one pose from start to end: the real part does not move either.
            if (pulse.clip == null && ClipMoves(prefab, pulse.plan.animationName)) return id + " has no clip";
            if (!pulse.effects.Any(e => e.controllers.Count > 0)) return id + " feeds no plume";
            foreach (GhostPulseEffect effect in pulse.effects)
                if (effect.plan.animatorIds != null && effect.colors.Count != effect.plan.animatorIds.Length)
                    return id + " misses a colour of " + string.Join(",", effect.plan.animatorIds);

            float flash = 0f, glow = 0f;
            double clip = 0.0;
            bool plume = false;
            pulse.engine.currentPower = 1f;
            // Ten seconds hold a whole cycle of every engine in the mod.
            for (float t = 0f; t < 10f; t += Step)
            {
                plume |= Frame(plumes, pulse);
                if (pulse.light != null) flash = Mathf.Max(flash, pulse.light.intensity);
                if (pulse.emissive != null) glow = Mathf.Max(glow, pulse.emissive.writtenLevel);
                if (pulse.clip != null) clip = System.Math.Max(clip, pulse.clip.writtenPosition);
            }
            pulse.engine.currentPower = 0f;
            for (int i = 0; i < 100; i++) Frame(plumes, pulse);
            bool lit = plumes.sets.Exists(s => s.instances.Exists(i => i.visible && !IsBlack(i)));
            ParsekLog.Info("TestRunner", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "NerteaParts pulse {0}: flash={1:F2} glow={2:F2} clip={3:F2} plume={4} litAfter={5}",
                id, flash, glow, clip, plume, lit));
            if (pulse.light != null && flash <= 0f) return id + " never flashes";
            if (pulse.emissive != null && glow <= 0f) return id + " never glows";
            if (pulse.clip != null && clip < 0.5) return id + " does not play its clip";
            if (!plume) return id + " draws no plume";
            if (lit || (pulse.light != null && pulse.light.enabled)
                || (pulse.emissive != null && pulse.emissive.writtenLevel > 0f)) return id + " stays lit after the shutdown";
            return null;
        }

        /// <summary>A flare the mod dims by its colour stays on the screen in the live game too: black in
        /// an additive shader, it draws nothing.</summary>
        private static bool IsBlack(WaterfallPlumeInstance instance)
            => System.Array.Exists(instance.others, d =>
                d.plan.target == WaterfallDriveTarget.Color && d.written && d.last == Vector4.zero);

        /// <summary>Whether a clip of the part's model changes any pose.</summary>
        private static bool ClipMoves(Part prefab, string clipName)
        {
            Transform model = prefab.transform.Find("model");
            if (string.IsNullOrEmpty(clipName) || model == null) return false;
            GameObject copy = Object.Instantiate(model.gameObject);
            try
            {
                foreach (Animation animation in copy.GetComponentsInChildren<Animation>(true))
                {
                    AnimationClip clip = animation.GetClip(clipName);
                    if (clip == null) continue;
                    clip.SampleAnimation(animation.gameObject, 0f);
                    Dictionary<Transform, (Vector3, Quaternion, Vector3)> start = Poses(copy);
                    for (int s = 1; s <= 20; s++)
                    {
                        clip.SampleAnimation(animation.gameObject, clip.length * s / 20f);
                        if (MovedSince(start) > 0) return true;
                    }
                }
                return false;
            }
            finally
            {
                Object.Destroy(copy);
            }
        }

        private static bool Frame(GhostWaterfallPlumes plumes, GhostPulseEngine pulse)
        {
            GhostPlaybackLogic.UpdatePulseEngine(pulse, Step);
            bool lit = false;
            for (int s = 0; s < plumes.sets.Count; s++)
            {
                WaterfallPlumeEval.Update(plumes.sets[s], new WaterfallPlumeFrame { deltaTime = Step, distance = 10.0 });
                lit |= plumes.sets[s].anyVisible;
            }
            return lit;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The bell of every engine with a colour animator heats up in its burn and cools after it")]
        public void EveryColourAnimatorBellHeats()
            => OnEveryPart("bells", new[] { nameof(FXModuleThrottleEffects) }, prefab =>
            {
                if (!ModPartModulePoll.ModuleNames(prefab).Contains(GhostVisualBuilder.ColorAnimatorModule)) return null;
                string problem = null;
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                WithGhost(rec, state =>
                {
                    List<NozzleGlowInfo> glows = null;
                    if (state.heatInfos != null && state.heatInfos.TryGetValue(PartPid, out HeatGhostInfo heat))
                        glows = heat.nozzleGlows?.FindAll(g => g.rampsToLevel);
                    if (glows == null || glows.Count == 0)
                    {
                        // The animator skips an object whose shader lacks its colour, as the
                        // microfission engine's bell: the real one stays cold too.
                        if (HasAnimatedBell(prefab)) problem = "no bell on the ghost";
                        return;
                    }
                    GhostPlaybackLogic.BindNozzleGlows(state, rec);
                    for (int m = 0; m < prefab.FindModulesImplementing<ModuleEngines>().Count; m++)
                        GhostPlaybackLogic.ApplyNozzleGlowEvent(state, new PartEvent
                        {
                            ut = t0 + 1.0, partPersistentId = PartPid, eventType = PartEventType.EngineIgnited, value = 1f, moduleIndex = m,
                        });
                    GhostPlaybackLogic.UpdateNozzleGlows(state, t0 + 3.0);
                    float early = glows[0].writtenLevel;
                    GhostPlaybackLogic.UpdateNozzleGlows(state, t0 + 400.0);
                    float late = glows[0].writtenLevel;
                    ParsekLog.Info("TestRunner", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "NerteaParts bell {0}: glows={1} after 2 s={2:F3} after 400 s={3:F3}",
                        prefab.partInfo.name, glows.Count, early, late));
                    if (late < 0.99f || early > late) problem = $"a burn of 400 s heats it to {late}";
                });
                return problem;
            }, Category);

        /// <summary>Whether a colour animator the throttle drives finds a material on the real part.</summary>
        private static bool HasAnimatedBell(Part prefab)
        {
            ConfigNode[] modules = prefab.partInfo.partConfig.GetNodes("MODULE");
            var driven = new HashSet<string>(modules.Where(m => m.GetValue("name") == nameof(FXModuleThrottleEffects))
                .SelectMany(m => (m.GetValue("fxModuleNames") ?? "").Split(',')).Select(n => n.Trim()));
            return modules.Any(m => m.GetValue("name") == GhostVisualBuilder.ColorAnimatorModule
                && driven.Contains(m.GetValue("moduleID") ?? "")
                && (m.GetValue("includedTransformList") ?? "").Split(',').Any(n => n.Length > 0
                    && prefab.FindModelTransforms(n).Any(t => t.GetComponent<Renderer>()?.sharedMaterial != null
                        && t.GetComponent<Renderer>().sharedMaterial.HasProperty(m.GetValue("shaderProperty")))));
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A full antimatter tank has another lamp lit than an empty one")]
        public void EveryAntimatterTankShowsItsLamps()
            => OnEveryPart("tanks", new[] { GhostVisualBuilder.AntimatterTankModule }, prefab =>
            {
                ConfigNode tank = prefab.partInfo.partConfig.GetNodes("MODULE")
                    .First(m => m.GetValue("name") == GhostVisualBuilder.AntimatterTankModule);
                // The ring tank has no lamps.
                if (string.IsNullOrEmpty(tank.GetValue("OnLightAnimatorName"))) return null;
                string fuel = tank.GetValue("FuelName");
                List<Color> empty = Colours(prefab, fuel, "0"), full = Colours(prefab, fuel, "10");
                int changed = 0;
                for (int i = 0; i < empty.Count && i < full.Count; i++)
                    if (empty[i] != full[i]) changed++;
                return empty.Count == 0 || empty.Count != full.Count ? "no lamp material on the ghost"
                    : changed < 2 ? $"{changed} lamps change with the fuel" : null;
            }, Category);

        private static List<Color> Colours(Part prefab, string fuel, string amount)
        {
            Recording rec = Fixture(prefab, Planetarium.GetUniversalTime());
            ConfigNode resource = rec.GhostVisualSnapshot.GetNode("PART").AddNode("RESOURCE");
            resource.AddValue("name", fuel);
            resource.AddValue("amount", amount);
            resource.AddValue("maxAmount", "10");
            var colours = new List<Color>();
            WithGhost(rec, state =>
            {
                foreach (Renderer r in state.ghost.GetComponentsInChildren<Renderer>(true))
                    if (r.sharedMaterial != null && r.sharedMaterial.HasProperty("_TintColor"))
                        colours.Add(r.sharedMaterial.GetColor("_TintColor"));
            });
            return colours;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The lamps of every fusion reactor change when it is switched on")]
        public void EveryFusionReactorLightsUp()
            => OnEveryPart("reactors", new[] { "FusionReactor", "ModuleFusionEngine" }, prefab =>
            {
                string module = ModPartModulePoll.ModuleNames(prefab).First(ModPartModuleTable.IsFusionReactor);
                string problem = null;
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0, (module, "Enabled", "False"));
                AddEvent(rec, t0 + 10.0, PartEventType.LightOn);
                WithGhost(rec, state =>
                {
                    List<ColorChangerGhostInfo> infos = null;
                    state.colorChangerInfos?.TryGetValue(PartPid, out infos);
                    List<ColorChangerMaterialState> lamps = infos?.SelectMany(i => i.materials).ToList();
                    if (lamps == null || lamps.Count < 2)
                    {
                        problem = $"{lamps?.Count ?? 0} lamps on the ghost";
                        return;
                    }
                    Play(rec, state, t0 + 1.0);
                    bool off = lamps.TrueForAll(l => Same(l.material.GetColor("_TintColor"), l.offColor));
                    Play(rec, state, t0 + 11.0);
                    bool on = lamps.TrueForAll(l => Same(l.material.GetColor("_TintColor"), l.onColor));
                    if (!off || !on) problem = $"lamps off as built={off}, on after the start={on}";
                });
                return problem;
            }, Category);

        private static bool Same(Color a, Color b)
            => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) + Mathf.Abs(a.a - b.a) < 0.01f;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every SpaceDust harvester, scanner and telescope moves on its event")]
        public void EverySpaceDustPartMoves()
            => OnEveryPart("SpaceDust", new[]
            {
                "ModuleSpaceDustHarvester", "ModuleSpaceDustScanner", "ModuleSpaceDustTelescope",
            }, prefab =>
            {
                List<string> names = ModPartModulePoll.ModuleNames(prefab);
                // A scanner patched onto another part has no clip there: the real part does not move either.
                if (!ModPartModulePoll.DeployClips(prefab, names).Exists(
                    c => !string.IsNullOrEmpty(c) && prefab.FindModelAnimators(c).Length > 0)) return null;
                string problem = null;
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended);
                WithGhost(rec, state =>
                {
                    Play(rec, state, t0 + 99.0);
                    Dictionary<Transform, (Vector3, Quaternion, Vector3)> before = Poses(state);
                    int moved = 0;
                    // Not a whole number of turns of any fan: a step of 1 s finds one of 0.5 s where it started.
                    for (double after = 101.0; moved == 0 && after < 130.0; after += 0.13)
                    {
                        Play(rec, state, t0 + after);
                        moved = MovedSince(before);
                    }
                    if (moved == 0) problem = "its event moves nothing";
                });
                return problem;
            }, Category);
    }
}
