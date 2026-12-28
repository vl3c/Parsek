using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using static Parsek.InGameTests.ModPartModuleGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The part packs' own modules on ghosts (todo PART-PACK-SUPPORT). Each cell builds a one-part ghost of
    /// EVERY loaded part that carries its modules through the real pipeline, lists each part that does
    /// not do what its module does, and skips when no installed pack has one.
    /// </summary>
    public class PartPackGhostTests
    {
        private const string Category = "PartPacks";

        private static readonly string[] ClipModules =
        {
            "DMModuleScienceAnimateGeneric", "ModuleBdbDecouplerAnimation", "ModuleBdbMercuryLandingBag",
            "ModuleBdbAnimatedEngine", "ModuleTundraDecoupler", "ModuleTundraAnchoredDecoupler", "FSwheel",
            "FSanimateGeneric",
        };

        private static readonly string[] ShroudModules = { "ModuleBdbJettison", "ModuleBdbScuppers" };

        /// <summary>Runs the check on every loaded part with one of the modules. The check returns what is
        /// wrong with the part, or null.</summary>
        internal static void OnEveryPart(
            string what, string[] modules, Func<Part, string> check, string category = Category)
        {
            var wrong = new List<string>();
            int parts = 0;
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                Part prefab = ap?.partPrefab;
                if (prefab?.Modules == null || prefab.partInfo?.partConfig == null
                    || !ModPartModulePoll.ModuleNames(prefab).Exists(n => Array.IndexOf(modules, n) >= 0)) continue;
                parts++;
                string problem = check(prefab);
                if (problem != null) wrong.Add(prefab.partInfo.name + ": " + problem);
            }
            if (parts == 0) InGameAssert.Skip("no loaded part carries " + string.Join(" / ", modules));
            ParsekLog.Info("TestRunner", $"{category} {what}: parts={parts} wrong={wrong.Count}");
            foreach (string line in wrong) ParsekLog.Info("TestRunner", $"{category} {what} wrong: {line}");
            InGameAssert.IsTrue(wrong.Count == 0,
                $"{what}: {wrong.Count} of {parts} parts are wrong, first {(wrong.Count > 0 ? wrong[0] : "")}");
        }

        /// <summary>The poses of all the ghost's transforms, by object.</summary>
        internal static Dictionary<Transform, (Vector3, Quaternion, Vector3)> Poses(GhostPlaybackState state)
            => Poses(state.ghost);

        internal static Dictionary<Transform, (Vector3, Quaternion, Vector3)> Poses(GameObject root)
        {
            var poses = new Dictionary<Transform, (Vector3, Quaternion, Vector3)>();
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                poses[t] = (t.localPosition, t.localRotation, t.localScale);
            return poses;
        }

        internal static int MovedSince(Dictionary<Transform, (Vector3 pos, Quaternion rot, Vector3 scale)> before)
        {
            int moved = 0;
            foreach (var kvp in before)
                if (kvp.Key != null && ((kvp.Key.localPosition - kvp.Value.pos).sqrMagnitude > 1e-8f
                    || Quaternion.Angle(kvp.Key.localRotation, kvp.Value.rot) > 0.05f
                    || (kvp.Key.localScale - kvp.Value.scale).sqrMagnitude > 1e-8f)) moved++;
            return moved;
        }

        internal static int DrawnBelow(Transform root)
        {
            int drawn = 0;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
                if (r.enabled) drawn++;
            return drawn;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Bluedog, Tundra and Firespitter animation module moves its part on its own event")]
        public void EveryClipModuleMovesItsPart()
            => OnEveryPart("clips", ClipModules, ClipProblem);

        /// <summary>What is wrong with a part each of whose clip modules has to move it on its own event;
        /// null for nothing.</summary>
        internal static string ClipProblem(Part prefab)
        {
            // A stock panel with a clip of its own keeps the part (bluedog.LTV, a known gap).
            if (FlightRecorder.StockPosesDeploy(prefab)) return null;
            double t0 = Planetarium.GetUniversalTime();
            List<DeployClipModule> modules = GhostVisualBuilder.CollectSeveralDeployModules(prefab)
                ?? new List<DeployClipModule> { new DeployClipModule { oneWay = PlaysOnce(prefab) } };
            string problem = null;
            List<string> clips = ModPartModulePoll.DeployClips(prefab, ModPartModulePoll.ModuleNames(prefab));
            foreach (DeployClipModule module in modules)
            {
                // A module may name a clip its model has not got (FSbiplaneGear, a fixed gear): the
                // real part does not move either.
                string clip = module.animationName ?? clips.Find(c => c != null);
                // One that names none, or only a stand-in for a tracker, has nothing to move.
                if (string.IsNullOrEmpty(clip) || FlightRecorder.IsPlaceholderClip(clip))
                {
                    ParsekLog.Info("TestRunner", $"PartPacks clips: {prefab.partInfo.name} names no clip that moves ('{clip}')");
                    continue;
                }
                if (prefab.FindModelAnimators(clip).Length == 0)
                {
                    ParsekLog.Info("TestRunner", $"PartPacks clips: {prefab.partInfo.name} has no clip '{clip}' on its model");
                    continue;
                }
                // Each clip gets a ghost of its own, so one that moves cannot hide one that does not.
                Recording rec = Fixture(prefab, t0);
                if (module.oneWay)
                    AddEvent(rec, t0 + 100.0, PartEventType.ModuleClipPlayed, ModClipEvents.PlayedOnce);
                else
                    AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended, midx: module.moduleIndex);
                WithGhost(rec, state =>
                {
                    DeployableGhostInfo info = null;
                    state.deployableInfos?.TryGetValue(PartPid, out info);
                    info = GhostPlaybackLogic.SelectDeployableClip(info, module.moduleIndex);
                    if (info == null && !module.oneWay)
                    {
                        problem = $"no clip on the ghost for module {module.moduleIndex}";
                        return;
                    }
                    // Well before the event: one that marks the end of its motion plays the motion before it,
                    // and a hinge that is keyed in a way the game does not play is done long before the end.
                    Play(rec, state, t0 + 1.0);
                    Dictionary<Transform, (Vector3, Quaternion, Vector3)> before = Poses(state);
                    // Some clips end where they began, one of them within a second (Tundra's
                    // Falcon 9 interstage, the turn of Bluedog's Viking scan platform).
                    int moved = 0;
                    for (double after = 100.25; moved == 0 && after < 112.0; after += 0.25)
                    {
                        Play(rec, state, t0 + after);
                        moved = MovedSince(before);
                    }
                    if (moved == 0)
                    {
                        Play(rec, state, t0 + 400.0);
                        moved = MovedSince(before);
                    }
                    // A clip may only colour the part (Bluedog's MiniGoo).
                    bool coloured = (info?.colors != null && info.colors.Count > 0)
                        || (state.synthesizedMotionInfos?.modClips?.Exists(c => c.colors.Count > 0) ?? false);
                    if (moved == 0 && !coloured)
                        problem = $"the event of module {module.moduleIndex} moves nothing";
                });
            }
            return problem;
        }

        /// <summary>The first field or button Parsek reads that a module of the part has not got; null for none.</summary>
        internal static string RowFieldProblem(Part prefab, List<string> modules)
        {
            foreach (PartModule module in prefab.Modules)
            {
                if (module == null || !modules.Contains(module.moduleName)) continue;
                ModPartModuleRow row = ModPartModuleTable.RowsOf(module.moduleName)[0];
                var fields = new List<string>
                {
                    row.stateField, row.clipField, row.speedField, row.layerField, row.limitField, row.spinField,
                    row.brokenField, row.breakObjectField,
                };
                foreach (ModClipRow clip in row.clips ?? new ModClipRow[0])
                    fields.AddRange(new[] { clip.clipField, clip.speedField, clip.flagField, clip.flagPercentField, clip.levelField });
                if (module.moduleName == ModPartModuleTable.WindTurbineModuleName) fields.Add("rotationPivotName");
                string missing = MissingField(module, fields);
                if (missing != null) return missing;
                string press = row.pressEvent;
                if (press == null) continue;
                bool there = press.EndsWith("()", StringComparison.Ordinal)
                    ? module.GetType().GetMethod(press.Substring(0, press.Length - 2), Type.EmptyTypes) != null
                    : module.Events[press] != null;
                if (!there) return $"{module.moduleName} has no button {press}";
            }
            return null;
        }

        internal static string MissingField(PartModule module, IEnumerable<string> fields)
        {
            foreach (string field in fields)
                if (field != null && ModPartMember.Resolve(module, field) == null)
                    return $"{module.moduleName} has no {field}";
            return null;
        }

        /// <summary>Whether the part's first clip module only plays its clip once, which is its slot 0.</summary>
        private static bool PlaysOnce(Part prefab)
        {
            List<string> names = ModPartModulePoll.ModuleNames(prefab);
            for (int m = 0; m < names.Count; m++)
                if (ModPartModuleTable.TryGetRow(names[m], ModPartStateFamily.Deploy, out ModPartModuleRow row))
                    return ModPartModulePoll.IsOneWay(row, prefab.Modules[m]);
            return false;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A pack part with several animations records each: mod modules by clip, stock ones beside them")]
        public void PartsWithSeveralClipsKeepThemApart()
        {
            var expected = new (string part, int[] modules)[]
            {
                ("bluedog.Viking.Orbiter.scanPlatform", new[] { 2, 3 }),
                ("bluedog.X15.WingtipPod", new[] { 1, 2 }),
                ("bluedog.GATV.MaterialsBay", new[] { 0, 2 }),
                ("TE.Ghidorah.Erector", new[] { 1, 2 }),
            };
            int found = 0;
            foreach (var (part, modules) in expected)
            {
                Part prefab = PartLoader.getPartInfoByName(part)?.partPrefab;
                if (prefab == null) continue;
                found++;
                List<int> clips = GhostVisualBuilder.CollectSeveralDeployModules(prefab)?.ConvertAll(m => m.moduleIndex);
                string got = clips == null ? "none" : string.Join(",", clips.ConvertAll(m => m.ToString()).ToArray());
                ParsekLog.Info("TestRunner", $"PartPacks several clips: {part} modules={got}");
                InGameAssert.IsTrue(clips != null && clips.Count == modules.Length, $"{part} has {modules.Length} clips, got {got}");
            }
            foreach (string part in new[] { "bluedog.Saturn.S4B.SLA", "bluedog.Mariner3.TV.Camera.UV", "bluedog.Mariner69.ScanPlatform" })
            {
                Part prefab = PartLoader.getPartInfoByName(part)?.partPrefab;
                if (prefab == null) continue;
                found++;
                InGameAssert.IsTrue(ModPartModulePoll.PosesInStockPlace(prefab),
                    part + ": its bay or tracker moves nothing, so the mod's own clip is recorded");
            }
            // Two stock deployables on one part: the later one has a clip and an event of its own.
            foreach (string part in new[] { "bluedog.Skylab.powerModuleSolar.double", "bluedog.OV1.1.probeCore",
                "bluedog.OV1.10.probeCore", "bluedog.voyagerMarsOrbiter.PSP" })
            {
                Part prefab = PartLoader.getPartInfoByName(part)?.partPrefab;
                if (prefab == null) continue;
                found++;
                int second = -1;
                for (int m = prefab.Modules.Count - 1; m > 0; m--)
                    if (PartStateSeeder.IsFurtherDeployable(prefab.Modules, m)) second = m;
                InGameAssert.IsTrue(second > 0, part + ": its second deployable is not seen");
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended, midx: second);
                int moved = 0;
                string tracking = "none";
                WithGhost(rec, state =>
                {
                    // The clip of the Voyager scan platform's second axis moves nothing: it lets that
                    // axis turn to the planet the ship is at, which the replay sets on the state.
                    state.lastInterpolatedBodyName = FlightGlobals.currentMainBody?.name;
                    Play(rec, state, t0 + 99.0);
                    Dictionary<Transform, (Vector3, Quaternion, Vector3)> before = Poses(state);
                    for (double after = 101.0; moved == 0 && after < 112.0; after += 1.0)
                    {
                        Play(rec, state, t0 + after);
                        moved = MovedSince(before);
                    }
                    SunTrackingGhostInfo tracker = state.synthesizedMotionInfos?.sunTrackers?.Find(s => s.moduleIndex == second);
                    if (tracker != null)
                        tracking = $"{tracker.target} {GhostPlaybackLogic.DescribeSunTrackingState(state, tracker)}";
                });
                ParsekLog.Info("TestRunner",
                    $"PartPacks second deployable: {part} module={second} moved={moved} tracker={tracking}");
                InGameAssert.IsTrue(moved > 0,
                    $"{part}: the event of its second deployable moves nothing, tracker={tracking}");
            }
            if (found == 0) InGameAssert.Skip("neither Bluedog nor Tundra is installed");
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every adjustable fairing stands with as many walls as saved and is gone once it has opened")]
        public void EveryAdjustableFairingStandsAndLeaves()
            => OnEveryPart("fairings", new[] { ModPartModuleTable.AdjustableFairingModuleName }, prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                string problem = null;
                int Walls(string segments)
                {
                    int drawn = 0;
                    Recording rec = Fixture(prefab, t0,
                        (ModPartModuleTable.AdjustableFairingModuleName, "numSegments", segments));
                    AddEvent(rec, t0 + 100.0, PartEventType.ShroudJettisoned);
                    WithGhost(rec, state =>
                    {
                        Transform root = GhostVisualBuilder.FindTransformRecursive(state.ghost.transform, "FairingRoot");
                        if (root == null)
                        {
                            problem = "no fairing on the ghost";
                            return;
                        }
                        drawn = DrawnBelow(root);
                        if (drawn == 0) problem = "nothing drawn in the fairing";
                        Play(rec, state, t0 + 101.0);
                        if (root.gameObject.activeInHierarchy && DrawnBelow(root) > 0) problem = "the fairing stays after it opened";
                    });
                    return drawn;
                }
                int none = Walls("0"), two = Walls("2");
                AdjustableFairingPlan plan = GhostAdjustableFairing.Resolve(prefab.partInfo.partConfig, null, null);
                return problem ?? (plan?.Wall != null && plan.Wall.IsUsable && two <= none
                    ? $"two walls draw {two} pieces, none {none}" : null);
            });

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Bluedog shroud and scupper is on the ghost and gone after its jettison")]
        public void EveryNamedShroudLeaves()
            => OnEveryPart("shrouds", ShroudModules, prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 100.0, PartEventType.ShroudJettisoned);
                string problem = null;
                WithGhost(rec, state =>
                {
                    int before = DrawnBelow(state.ghost.transform);
                    Play(rec, state, t0 + 101.0);
                    if (DrawnBelow(state.ghost.transform) >= before) problem = $"still draws its {before} meshes";
                });
                return problem;
            });

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every engine with a nozzle extension or shroud clip of its own moves it on the ignition")]
        public void EveryDeployableEngineOpens()
            => OnEveryPart("nozzles", new[] { ModPartModuleTable.DeployableEngineModuleName }, prefab =>
            {
                string problem = NozzleProblem(prefab);
                if (problem == null) return null;
                // The model with the nozzle may belong to another choice of the part's B9 switch, which
                // turns the module off for the others (AJ10-118F, MB60, RL20).
                foreach (ConfigNode b9 in prefab.partInfo.partConfig.GetNodes("MODULE"))
                {
                    if (b9.GetValue("name") != GhostB9Subtypes.ModuleName) continue;
                    foreach (ConfigNode subtype in b9.GetNodes(GhostB9Subtypes.SubtypeNodeName))
                    {
                        string name = subtype.GetValue("name");
                        if (NozzleProblem(prefab,
                            (GhostB9Subtypes.ModuleName, GhostB9Subtypes.ModuleIdKey, b9.GetValue(GhostB9Subtypes.ModuleIdKey) ?? ""),
                            (GhostB9Subtypes.ModuleName, GhostB9Subtypes.SubtypeKey, name)) != null) continue;
                        ParsekLog.Info("TestRunner", $"PartPacks nozzles: {prefab.partInfo.name} opens as '{name}'");
                        return null;
                    }
                }
                return problem + ", nor with another subtype";
            });

        internal static string NozzleProblem(Part prefab, params (string module, string key, string value)[] saved)
        {
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = Fixture(prefab, t0, saved);
            AddEvent(rec, t0 + 10.0, PartEventType.EngineIgnited, 1f);
            string problem = null;
            WithGhost(rec, state =>
            {
                DeployableGhostInfo info = null;
                state.deployableInfos?.TryGetValue(PartPid, out info);
                if (info == null)
                {
                    problem = "no clip on the ghost";
                    return;
                }
                Dictionary<Transform, (Vector3, Quaternion, Vector3)> before = Poses(state);
                Play(rec, state, t0 + 400.0);
                if (MovedSince(before) == 0) problem = "the ignition moves nothing";
            });
            return problem;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Firespitter propeller runs up with its engine, shows its disc at speed and stands again after")]
        public void EveryPropellerRunsUpAndDown()
            => OnEveryPart("propellers", new[] { ModPartModuleTable.FirespitterPropellerModuleName }, prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                bool stock = prefab.FindModuleImplementing<ModuleEngines>() != null;
                AddEvent(rec, t0 + 10.0, stock ? PartEventType.EngineIgnited : PartEventType.ModuleSpinStarted, 1f);
                AddEvent(rec, t0 + 300.0, stock ? PartEventType.EngineShutdown : PartEventType.ModuleSpinStopped, 1f);
                string problem = null;
                WithGhost(rec, state =>
                {
                    PropellerGhostInfo p = state.synthesizedMotionInfos?.modSpins?.Find(s => s.propeller?.propeller != null)?.propeller;
                    if (p == null)
                    {
                        problem = "no propeller on the ghost";
                        return;
                    }
                    Quaternion rest = p.propeller.localRotation;
                    Play(rec, state, t0 + 5.0);
                    if (p.discShown || Quaternion.Angle(rest, p.propeller.localRotation) > 0.1f) problem = "it moves before the start";
                    Play(rec, state, t0 + 290.0);
                    p.motion.At(t0 + 290.0, out double share, out _, out _, out bool disc);
                    if (share < 0.95) problem = "not at speed: " + share.ToString("F2", CultureInfo.InvariantCulture);
                    if (disc != p.discShown || (disc && p.discs.Count > 0 && !p.discs[0].enabled)) problem = "the disc is not shown";
                    foreach (Renderer blade in p.blades)
                        if (blade.enabled == disc) problem = blade.name + " and the disc show together or not at all";
                    Play(rec, state, t0 + 499.0);
                    if (p.discShown) problem = "the disc stays after the stop";
                });
                return problem;
            });

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every propeller of adjustable size has the saved blades, and no preview from the parts list")]
        public void EveryTweakedPropellerHasItsBlades()
            => OnEveryPart("tweaked propellers", new[] { ModPartModuleTable.FirespitterTweakModuleName }, prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0, (ModPartModuleTable.FirespitterTweakModuleName, "bladeNumber", "5"));
                PropellerTweakPlan plan = PropellerTweakPlan.Resolve(prefab.partInfo.partConfig, null);
                string problem = null;
                WithGhost(rec, state =>
                {
                    Transform root = state.ghost.transform;
                    int blades = GhostVisualBuilder.FindTransformsRecursive(root, plan.BladeRoot).FindAll(b => DrawnBelow(b) > 0).Count;
                    if (blades != 5) problem = $"draws {blades} blades of 5";
                    foreach (Transform preview in GhostVisualBuilder.FindTransformsRecursive(root, plan.Preview))
                        if (preview.gameObject.activeSelf) problem = "the preview is shown";
                });
                return problem;
            });

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every mesh switch shows the saved choice and hides the others, and every texture switch paints it")]
        public void EverySwitchShowsTheSavedChoice()
            => OnEveryPart("switches", GhostMeshSwitches.ModuleNames, SavedChoiceProblem);

        internal static string SavedChoiceProblem(Part prefab)
        {
            double t0 = Planetarium.GetUniversalTime();
            for (int choice = 0; choice < 2; choice++)
            {
                var saved = new List<(string, string, string)>();
                foreach (string name in ModPartModulePoll.ModuleNames(prefab))
                {
                    if (Array.IndexOf(GhostMeshSwitches.ModuleNames, name) < 0) continue;
                    bool side = name == GhostMeshSwitches.BdbSymmetricalPart;
                    string key = side ? "isSideA" : name == GhostMeshSwitches.TundraSoot ? "selectedIndex" : name.Contains("esh") ? "selectedObject" : "selectedTexture";
                    saved.Add((name, key, side ? (choice == 0 ? "True" : "False") : choice.ToString(CultureInfo.InvariantCulture)));
                }
                Recording rec = Fixture(prefab, t0, saved.ToArray());
                string problem = null;
                WithGhost(rec, state => problem = SwitchProblem(
                    GhostMeshSwitches.Resolve(prefab.partInfo.partConfig, rec.GhostVisualSnapshot.GetNode("PART")), state));
                if (problem != null) return $"choice {choice}: {problem}";
            }
            return null;
        }

        internal static string SwitchProblem(GhostSwitchPlan plan, GhostPlaybackState state)
        {
            Transform root = state.ghost.transform;
            foreach (MeshSwitchRule rule in plan.Meshes)
            {
                rule.Split(name => GhostVisualBuilder.FindTransformRecursive(root, name) != null,
                    out List<string> hidden, out List<string> shown);
                // An object that draws nothing (a collider) shows nothing either way.
                hidden.RemoveAll(name => GhostVisualBuilder.FindTransformRecursive(root, name)
                    .GetComponentsInChildren<Renderer>(true).Length == 0);
                foreach (string name in shown)
                    if (!GhostVisualBuilder.FindTransformRecursive(root, name).gameObject.activeSelf) return name + " is hidden";
                foreach (string name in hidden)
                    if (!shown.Contains(name) && GhostVisualBuilder.FindTransformRecursive(root, name).gameObject.activeSelf)
                        return name + " is shown";
            }
            var last = new Dictionary<string, TextureSwitchRule>();
            foreach (TextureSwitchRule rule in plan.Textures) last[rule.ObjectName + "|" + rule.ShaderProperty] = rule;
            foreach (TextureSwitchRule rule in last.Values)
            {
                Transform t = GhostVisualBuilder.FindTransformRecursive(root, rule.ObjectName);
                Renderer r = t != null ? t.GetComponent<Renderer>() : null;
                if (r == null || r.sharedMaterial == null || !r.sharedMaterial.HasProperty(rule.ShaderProperty)
                    || !GameDatabase.Instance.ExistsTexture(rule.TexturePath)) continue;
                if (r.sharedMaterial.GetTexture(rule.ShaderProperty)
                    != GameDatabase.Instance.GetTexture(rule.TexturePath, rule.IsNormalMap))
                    return $"{rule.ObjectName} does not wear {rule.TexturePath}";
            }
            return null;
        }
    }
}
