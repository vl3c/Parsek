using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using static Parsek.InGameTests.ModPartModuleGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// B9 Aerospace, SXT Continued and Ven's Stock Revamp on ghosts (todo B9-SXT-VEN-PARTS): what the photo
    /// sweeps do not press. Each cell builds a one-part ghost of EVERY loaded part that carries its
    /// module, lists each part that does not do what the module does, and skips when none is loaded.
    /// </summary>
    public class B9AeroPartGhostTests
    {
        private const string Category = "B9AeroParts";

        internal static void OnEveryPart(
            string what, Func<Part, bool> carries, Func<Part, string> check, string category = Category)
        {
            var wrong = new List<string>();
            int parts = 0;
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                Part prefab = ap?.partPrefab;
                if (prefab?.Modules == null || prefab.partInfo?.partConfig == null || !carries(prefab)) continue;
                parts++;
                string problem = check(prefab);
                if (problem != null) wrong.Add(prefab.partInfo.name + ": " + problem);
            }
            if (parts == 0) InGameAssert.Skip("no loaded part for: " + what);
            ParsekLog.Info("TestRunner", $"{category} {what}: parts={parts} wrong={wrong.Count}");
            foreach (string line in wrong) ParsekLog.Info("TestRunner", $"{category} {what} wrong: {line}");
            InGameAssert.IsTrue(wrong.Count == 0,
                $"{what}: {wrong.Count} of {parts} parts are wrong, first {(wrong.Count > 0 ? wrong[0] : "")}");
        }

        private static bool HasModule(Part prefab, Predicate<string> name)
            => ModPartModulePoll.ModuleNames(prefab).Exists(name);

        private static List<(Transform t, Vector3 pos, Quaternion rot)> Poses(GhostPlaybackState state)
        {
            var poses = new List<(Transform, Vector3, Quaternion)>();
            foreach (Transform t in state.ghost.GetComponentsInChildren<Transform>(true))
                poses.Add((t, t.localPosition, t.localRotation));
            return poses;
        }

        private static int MovedSince(List<(Transform t, Vector3 pos, Quaternion rot)> before)
            => before.FindAll(p => p.t != null && ((p.t.localPosition - p.pos).sqrMagnitude > 1e-8f
                || Quaternion.Angle(p.t.localRotation, p.rot) > 0.05f)).Count;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every B9 Aerospace intake ramp, nozzle and heat clip moves or colours its ghost part")]
        public void EveryB9AnimationMovesItsPart()
            => OnEveryPart("B9 clips", p => HasModule(p, GhostB9ClipDrive.IsModule), prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                string problem = null;
                int expected = ModPartModulePoll.ModuleNames(prefab).FindAll(GhostB9ClipDrive.IsModule).Count;
                Recording rec = Fixture(prefab, t0);
                WithGhost(rec, state =>
                {
                    GhostPlaybackLogic.BindNozzleGlows(state, rec);
                    List<NozzleGlowInfo> clips = state.nozzleGlows?.FindAll(g => g.drive != null)
                        ?? new List<NozzleGlowInfo>();
                    if (clips.Count != expected)
                    {
                        problem = $"{clips.Count} of {expected} clips are on the ghost";
                        return;
                    }
                    foreach (NozzleGlowInfo clip in clips)
                    {
                        GhostPlaybackLogic.RestartNozzleGlows(state);
                        GhostPlaybackLogic.UpdateNozzleGlows(state, t0);
                        List<(Transform, Vector3, Quaternion)> before = Poses(state);
                        float from = GhostPlaybackLogic.NozzleGlowScalarAt(clip, t0);
                        if (clip.drive.kind == GhostB9ClipKind.Intake)
                            GhostPlaybackLogic.RetargetB9Clip(state, clip, 4f, t0 + 1.0);
                        else
                            // The second mode's half throttle is away from every rest state.
                            GhostPlaybackLogic.ApplyNozzleGlowEvent(state, new PartEvent
                            {
                                ut = t0 + 1.0, partPersistentId = PartPid, eventType = PartEventType.EngineThrottle,
                                value = 0.5f,
                                moduleIndex = (int)(clip.moduleKeys[clip.moduleKeys.Length - 1] & 0xFF),
                            });
                        // The slowest one, the engine pods' heat, takes minutes.
                        double later = t0 + 3600.0;
                        GhostPlaybackLogic.UpdateNozzleGlows(state, later);
                        float to = GhostPlaybackLogic.NozzleGlowScalarAt(clip, later);
                        ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                            "B9AeroParts clip {0}: {1} '{2}' {3:F3} -> {4:F3} colours={5} moved={6}",
                            prefab.partInfo.name, clip.moduleName, clip.animationName, from, to,
                            clip.colors.Count, MovedSince(before)));
                        if (Math.Abs(to - from) < 0.05f) problem = $"clip '{clip.animationName}' stands at {to:F3}";
                        else if (clip.colors.Count == 0 && MovedSince(before) == 0)
                            problem = $"clip '{clip.animationName}' moves nothing on the ghost";
                    }
                });
                return problem;
            });

        internal static bool HasSmokeScreenEngine(Part prefab)
        {
            ConfigNode effects = prefab.partInfo.partConfig.GetNode("EFFECTS");
            if (effects == null || prefab.FindModuleImplementing<ModuleEngines>() == null) return false;
            foreach (ConfigNode group in effects.GetNodes())
                if (group.HasNode(GhostSmokeScreenPlume.NodeType)) return true;
            return false;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every engine with SmokeScreen plumes lights them on its ghost, by SmokeScreen's own curves")]
        public void EverySmokeScreenEngineLightsItsPlumes()
            => OnEveryPart("SmokeScreen plumes", HasSmokeScreenEngine, prefab => LitPlumeProblem(prefab, Category));

        /// <summary>Lit at sea level or in space: RealPlume's ion plume is dark in thick air, as on the
        /// real engine, and a jet's smoke is dark without air.</summary>
        internal static string LitPlumeProblem(Part prefab, string category)
        {
            double t0 = Planetarium.GetUniversalTime();
            int engines = prefab.FindModulesImplementing<ModuleEngines>().Count;
            int plumes = 0, lit = 0;
            for (int m = 0; m < engines; m++)
            {
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 10.0, PartEventType.EngineIgnited, 1f, m);
                WithGhost(rec, state =>
                {
                    Play(rec, state, t0 + 11.0);
                    if (state.engineInfos == null) return;
                    foreach (EngineGhostInfo info in state.engineInfos.Values)
                        for (int r = 0; info?.fxRules != null && r < info.fxRules.Count; r++)
                        {
                            GhostEngineFxRule rule = info.fxRules[r];
                            if (rule.kind != GhostEngineFxRuleKind.SmokeScreen || rule.smokeScreen == null) continue;
                            plumes++;
                            KSPParticleEmitter e = rule.smokeScreen.emitter;
                            bool draws = false;
                            foreach (GhostEngineAir air in new[] { GhostEngineAir.SeaLevel, new GhostEngineAir() })
                            {
                                info.fxAir = air;
                                GhostPlaybackLogic.ApplyEngineFxRules(info);
                                draws |= info.currentPower > 0f && e != null && e.emit
                                         && e.maxEmission > 0 && e.maxEnergy > 0f;
                            }
                            if (draws) lit++;
                        }
                });
            }
            ParsekLog.Info("TestRunner",
                $"{category} plumes {prefab.partInfo.name}: engines={engines} plumes={plumes} lit={lit}");
            return plumes == 0 ? "no SmokeScreen plume on the ghost" : lit == 0 ? "no plume lights" : null;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every part with an FXModuleConstrainPosition holds its movers to their targets on the ghost")]
        public void EveryConstrainedPartIsBound()
            => OnEveryPart("constrained parts", p => p.FindModuleImplementing<FXModuleConstrainPosition>() != null, prefab =>
            {
                string problem = null;
                Recording rec = Fixture(prefab, Planetarium.GetUniversalTime());
                WithGhost(rec, state =>
                {
                    foreach (GhostVisualBuilder.TransformConstraintSpec spec in
                        GhostVisualBuilder.ParseTransformConstraints(prefab.partInfo.partConfig))
                    {
                        if (spec.kind != GhostTransformConstraintKind.CopyRotation || !spec.allMovers) continue;
                        // Stock skips a name the model lacks.
                        if (GhostVisualBuilder.FindTransformRecursive(prefab.transform, spec.moverName) == null
                            || GhostVisualBuilder.FindTransformRecursive(prefab.transform, spec.targetName) == null)
                            continue;
                        Transform mover = GhostVisualBuilder.FindTransformRecursive(state.ghost.transform, spec.moverName);
                        Transform target = GhostVisualBuilder.FindTransformRecursive(state.ghost.transform, spec.targetName);
                        if (mover == null || target == null)
                            problem = $"'{spec.moverName}' or '{spec.targetName}' is not on the ghost";
                        else if (Quaternion.Angle(mover.rotation, target.rotation) > 0.1f)
                            problem = $"'{spec.moverName}' is turned away from '{spec.targetName}'";
                    }
                });
                return problem;
            });

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "SXT Continued's rotating ring keeps turning on its ghost from the recorded spin on")]
        public void TheSxtRingKeepsTurning()
            => OnEveryPart("SXT ring", p => p.partInfo.name == "SXTRotatingMk2Ring", prefab =>
            {
                string problem = null;
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended,
                    midx: ModPartModulePoll.ModuleNames(prefab).IndexOf("FSanimateGeneric"));
                WithGhost(rec, state =>
                {
                    Play(rec, state, t0 + 90.0);
                    List<(Transform, Vector3, Quaternion)> rest = Poses(state);
                    Play(rec, state, t0 + 99.0);
                    if (MovedSince(rest) != 0) { problem = "it turns before the event"; return; }
                    // The clip is one turn in 12 s: three readings, none a whole turn apart.
                    foreach (double after in new[] { 103.0, 120.0, 407.0 })
                    {
                        List<(Transform, Vector3, Quaternion)> before = Poses(state);
                        Play(rec, state, t0 + after);
                        if (MovedSince(before) == 0) problem = $"it stands still at {after - 100.0:F0} s";
                    }
                });
                return problem;
            });
    }
}
