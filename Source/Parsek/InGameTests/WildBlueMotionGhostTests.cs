using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;
using static Parsek.InGameTests.FelineRoverGhostTests;
using static Parsek.InGameTests.ModPartModuleGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Buffalo 2, DSEV and Airships on ghosts (todo WILD-BLUE-MOTIONS), each part compared with the real one:
    /// tilting engines, crane joints and booms, the cargo lift, the turning rings and the gas turbine, the
    /// chosen doors and the blades of a mirrored propeller; the tile sets and decals of Mk-33 with the mod Decals; and
    /// Pathfinder's two tracking dishes (both todo WILD-BLUE-LOOKS-ON-REPLAYS). Every cell skips when no loaded part carries its module.
    /// </summary>
    public class WildBlueMotionGhostTests
    {
        // One category for each lane: a lane drives one batch and a batch may take 540 s at most.
        private const string Category = "WildBlueMotions";
        private const string ChoiceCategory = "WildBlueChoices";
        private const string DecalCategory = "WildBlueDecals";
        private const string DishCategory = "WildBlueDishes";
        private const string Joint = "WBIRotationController", Boom = "WBITranslationController";
        private const string Lift = ModPartModuleTable.ElevatorModuleName, Ring = "WBICentrifuge", Turbine = "WBIGasTurbine";
        private const string Doors = GhostMeshSwitches.WildBlueSubvariants, Propeller = ModPartModuleTable.PropSpinnerModuleName;
        private const string Flag = GhostMeshSwitches.WildBlueDecal, Truss = GhostMeshSwitches.WildBlueHexTruss;
        private const string HexPort = GhostMeshSwitches.WildBlueHexPort, NameTag = ModPartModuleTable.WildBlueNameTag;
        private const string Tiles = GhostMeshSwitches.DecalsMeshSwitch, Decal = ModPartModuleTable.DecalsDecal;
        private const string Tracker = ModPartModuleTable.TrackingControllerModuleName;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static void Judge(string cell, int counted, List<string> wrong, string counts)
        {
            ParsekLog.Info("TestRunner", $"{Category} {cell}: {counts} wrong={wrong.Count}");
            foreach (string line in wrong) ParsekLog.Info("TestRunner", $"{Category} {cell} wrong: {line}");
            InGameAssert.IsTrue(counted > 0, cell + ": nothing was compared");
            InGameAssert.IsTrue(wrong.Count == 0, $"{wrong.Count} differ, first {(wrong.Count > 0 ? wrong[0] : "")}");
        }

        private static void Invoke(PartModule module, string method, params object[] args)
        {
            MethodInfo found = module.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public
                | BindingFlags.NonPublic, null, args.Select(a => a.GetType()).ToArray(), null);
            InGameAssert.IsNotNull(found, module.moduleName + " has no " + method);
            found.Invoke(module, args);
        }

        private static float Number(PartModule module, string field)
        {
            InGameAssert.IsTrue(ModPartMember.TryReadFloat(module, field, out float value), module.moduleName + " has no " + field);
            return value;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every member the rows of Wild Blue's turning and sliding modules name is on the loaded module, so none is dropped in silence")]
        public void EveryNamedMemberExists()
        {
            CheckMembers(Joint, Boom, Lift, Ring, Turbine);
        }

        private static void CheckMembers(params string[] names)
        {
            var wrong = new List<string>();
            var seen = new HashSet<string>();
            foreach (Part prefab in PartsWith(names))
                foreach (PartModule module in prefab.Modules)
                    if (module != null && names.Contains(module.moduleName) && seen.Add(module.moduleName))
                        foreach (string member in ModPartModuleTable.MembersOf(module.moduleName))
                            if (ModPartMember.Resolve(module, member) == null) wrong.Add($"{module.moduleName} has no {member}");
            Judge("members", seen.Count, wrong, "modules=" + string.Join(",", seen.OrderBy(n => n).ToArray()));
        }

        // ------------------------------------------------------------- joints, booms and the lift

        /// <summary>Where the real part's transforms stood at one moment, by pose.</summary>
        private sealed class Stand
        {
            internal double UT;
            internal readonly Dictionary<int, (Vector3 pos, Quaternion rot)> At = new Dictionary<int, (Vector3, Quaternion)>();
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Every tilting engine, crane joint, boom and cargo lift of the Wild Blue packs is driven out and back; the ghost of what the recorder wrote stands where the real one stood, on the way and at the end, and one that starts there does too")]
        public IEnumerator EveryJointMovesLikeTheRealOne()
        {
            var wrong = new List<string>();
            int poses = 0, events = 0;
            IEnumerator run = OnEveryRealPart(PartsWith(Joint, Boom, Lift), (prefab, real) => CompareJoints(prefab, real, wrong, (p, e) =>
            {
                poses += p;
                events += e;
            }), asSaved: true);
            while (run.MoveNext()) yield return run.Current;
            Judge("joints", events, wrong, $"poses={poses} events={events}");
        }

        private static void Drive(PartModule module, bool outward)
        {
            switch (module.moduleName)
            {
                case Joint:
                    bool free = Number(module, "minRotateAngle") == -1f && Number(module, "maxRotateAngle") == -1f;
                    // A free joint goes on past 0 the short way.
                    Invoke(module, "SetRotation", free ? (outward ? 50f : 330f) : Number(module, outward ? "maxRotateAngle" : "minRotateAngle"));
                    break;
                case Boom:
                    // The window sets the speed while it is open; without it a boom never moves.
                    Invoke(module, "SetVelocity", Number(module, "velocityMetersPerSec"));
                    Invoke(module, "SetTargetPosition", Number(module, "maxDistance") * (outward ? 1f : 0.3f));
                    break;
                default:
                    Invoke(module, outward ? "LowerElevator" : "RaiseElevator");
                    break;
            }
        }

        private static IEnumerator CompareJoints(Part prefab, Part real, List<string> wrong, Action<int, int> done)
        {
            string what = prefab.partInfo.name;
            for (int i = 0; i < 3; i++) yield return null;
            List<KeyValuePair<PartModule, ModPartPoseEntry>> poses = RecordedPoses(real)
                .Where(p => p.Key.moduleName == Joint || p.Key.moduleName == Boom || p.Key.moduleName == Lift).ToList();
            Dictionary<int, Transform> moved = poses.ToDictionary(p => p.Value.ordinal,
                p => real.FindModelTransform(ModPartMember.ReadText(p.Key, p.Value.row.transformField)));
            foreach (KeyValuePair<PartModule, ModPartPoseEntry> p in poses)
                if (moved[p.Value.ordinal] == null) wrong.Add($"{what}: pose {p.Value.ordinal} names no transform");
            if (poses.Count == 0 || moved.Values.Any(t => t == null))
            {
                if (poses.Count == 0) wrong.Add(what + ": no pose is recorded");
                yield break;
            }

            var targets = new Dictionary<ulong, float>();
            foreach (KeyValuePair<PartModule, ModPartPoseEntry> p in poses)
                ModPartPoses.SetTarget(targets, FlightRecorder.EncodeEngineKey(real.persistentId, p.Value.ordinal), Target(p) ?? 0f);
            Recording whole = RecordingOf(prefab, real, Planetarium.GetUniversalTime());
            var stands = new List<Stand>();
            Stand Now()
            {
                var stand = new Stand { UT = Planetarium.GetUniversalTime() };
                foreach (KeyValuePair<int, Transform> t in moved) stand.At[t.Key] = (t.Value.localPosition, t.Value.localRotation);
                return stand;
            }

            foreach (bool outward in new[] { true, false })
            {
                foreach (KeyValuePair<PartModule, ModPartPoseEntry> p in poses) Drive(p.Key, outward);
                double began = Planetarium.GetUniversalTime(), stillSince = began, sampled = began;
                Stand last = Now();
                // The lift goes down until it is called back; everything else stands still at its end.
                double limit = poses.Exists(p => p.Key.moduleName == Lift) && outward ? 12.0 : 60.0;
                while (last.UT - began < limit && last.UT - stillSince < 1.5)
                {
                    yield return new WaitForFixedUpdate();
                    foreach (KeyValuePair<PartModule, ModPartPoseEntry> p in poses)
                    {
                        PartEvent? evt = ModPartPoses.CheckTarget(p.Value, Target(p), real.persistentId, what, targets,
                            Planetarium.GetUniversalTime());
                        if (evt.HasValue) whole.PartEvents.Add(evt.Value);
                    }
                    Stand now = Now();
                    // The lift's doors open before its floor moves.
                    if (now.At.Any(a => (a.Value.pos - last.At[a.Key].pos).magnitude > 1e-6f
                        || Quaternion.Angle(a.Value.rot, last.At[a.Key].rot) > 0.01f)
                        || limit < 60.0) stillSince = now.UT;
                    last = now;
                    if (now.UT - sampled < 0.7) continue;
                    sampled = now.UT;
                    stands.Add(now);
                }
                if (last.UT - began >= 60.0) wrong.Add($"{what}: still moving after 60 s");
                stands.Add(Now());
                // The lift's module does not save where its floor hangs, so a new one starts at the top.
                if (!poses.Exists(p => p.Key.moduleName == Lift))
                {
                    Recording there = RecordingOf(prefab, real, stands.Last().UT);
                    CompareStands(there, real, poses, new List<Stand> { stands.Last() }, what + " started there", true, wrong);
                }
            }
            whole.PartEvents = whole.PartEvents.OrderBy(e => e.ut).ToList();
            whole.ExplicitEndUT = stands.Last().UT + 10.0;
            CompareStands(whole, real, poses, stands, what, false, wrong);
            done(poses.Count, whole.PartEvents.Count);
        }

        private static void CompareStands(Recording rec, Part real, List<KeyValuePair<PartModule, ModPartPoseEntry>> poses,
            List<Stand> stands, string what, bool atRest, List<string> wrong)
            => WithGhost(rec, state =>
            {
                var worst = new Dictionary<int, (float far, double ut)>();
                for (int s = 0; s < stands.Count; s++)
                {
                    Play(rec, state, stands[s].UT);
                    bool still = atRest || s == stands.Count - 1;
                    foreach (KeyValuePair<PartModule, ModPartPoseEntry> p in poses)
                    {
                        int ordinal = p.Value.ordinal;
                        ModPoseGhostInfo pose = state.synthesizedMotionInfos?.modPoses?.Find(x => x.ordinal == ordinal);
                        if (pose?.transform == null)
                        {
                            wrong.Add($"{what}: the ghost has no pose {ordinal}");
                            return;
                        }
                        (Vector3 pos, Quaternion rot) stood = stands[s].At[ordinal];
                        // On its way: 0.15 s of its rate, and one written step for the lift, which goes by steps.
                        float slack = still ? 0f : 0.15f * (float)pose.unitsPerSecond;
                        bool dish = p.Value.row.kind == ModPoseKind.Dish, turns = dish || p.Value.row.kind == ModPoseKind.Euler;
                        // A dish goes from one recorded angle to the next, 5 degrees apart, one behind the real one.
                        if (dish) slack = still ? 1.5f : 12f;
                        if (!still && p.Key.moduleName == Lift) slack += p.Value.row.step;
                        // In metres: the lift's floor hangs under a parent scaled to 0.3.
                        float far = turns ? Quaternion.Angle(pose.transform.localRotation, stood.rot)
                            : pose.transform.parent.TransformVector(pose.transform.localPosition - stood.pos).magnitude;
                        float over = far - slack - (turns ? 0.3f : 0.01f);
                        if (over > 0f && (!worst.TryGetValue(ordinal, out (float far, double ut) w) || far > w.far))
                            worst[ordinal] = (far, stands[s].UT);
                    }
                }
                foreach (KeyValuePair<int, (float far, double ut)> w in worst)
                    wrong.Add(string.Format(IC, "{0}: pose {1} is {2:F3} off at +{3:F2} s; events {4}", what, w.Key, w.Value.far,
                        w.Value.ut - rec.ExplicitStartUT, string.Join(" ", rec.PartEvents.Where(e => e.moduleIndex == w.Key)
                            .Select(e => string.Format(IC, "{0:F1}@{1:F2}", e.value, e.ut - rec.ExplicitStartUT)).ToArray())));
            });

        // ------------------------------------------------------------- rings and the turbine

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Every DSEV ring with its counterweight, and Airships' gas turbine: the ghost turns the same way at the same rate as the real part, from its start and from the recorded switch, and stands before it")]
        public IEnumerator EveryRingTurnsLikeTheRealOne()
        {
            var wrong = new List<string>();
            int bodies = 0;
            IEnumerator run = OnEveryRealPart(PartsWith(Ring, Turbine), (prefab, real) => CompareSpin(prefab, real, wrong, n => bodies += n),
                asSaved: true);
            while (run.MoveNext()) yield return run.Current;
            Judge("rings", bodies, wrong, $"bodies={bodies}");
        }

        private static IEnumerator CompareSpin(Part prefab, Part real, List<string> wrong, Action<int> done)
        {
            string what = prefab.partInfo.name;
            PartModule module = real.Modules.Cast<PartModule>().First(m => m.moduleName == Ring || m.moduleName == Turbine);
            ModPartModuleTable.TryGetRow(module.moduleName, ModPartStateFamily.Spin, out ModPartModuleRow row);
            Transform[] turning = row.spinBodies.Select(b => real.FindModelTransform(ModPartMember.ReadText(module, b.transformField))).ToArray();
            InGameAssert.IsTrue(turning.All(t => t != null), what + ": a turning transform is missing");
            for (int i = 0; i < 3; i++) yield return null;
            double t0 = Planetarium.GetUniversalTime();
            Recording stopped = RecordingOf(prefab, real, t0);
            // A lone part has no power for its ring.
            if (module.moduleName == Ring) SetField(module, "inputAmount", 0f);
            Invoke(module, module.moduleName == Ring ? "ToggleCentrifuge" : "ToggleGenerator");
            // The ring's Spinning, the turbine's ThrottleControlled: 2 is its spooling down.
            const string running = "3";
            double limit = t0 + 90.0;
            while (ModPartMember.ReadText(module, row.stateField) != running && Planetarium.GetUniversalTime() < limit)
                yield return new WaitForFixedUpdate();
            if (ModPartMember.ReadText(module, row.stateField) != running)
            {
                wrong.Add($"{what}: never came to speed, {row.stateField}={ModPartMember.ReadText(module, row.stateField)}");
                yield break;
            }
            // A tick after the module's own, so that both readings are whole ticks apart.
            yield return new WaitForFixedUpdate();
            double from = Planetarium.GetUniversalTime();
            Quaternion[] before = turning.Select(t => t.localRotation).ToArray();
            for (int i = 0; i < 15; i++) yield return new WaitForFixedUpdate();
            double span = Planetarium.GetUniversalTime() - from;
            Quaternion[] turned = turning.Select((t, i) => Quaternion.Inverse(before[i]) * t.localRotation).ToArray();

            Recording spinning = RecordingOf(prefab, real, t0);
            if (row.Classify(ModPartMember.ReadText(module, row.stateField)) != ModPartStateRead.On)
                wrong.Add($"{what}: the recorder reads it as standing");
            stopped.PartEvents.Add(new PartEvent
            {
                ut = t0 + 10.0, partPersistentId = real.persistentId, partName = what, value = 1f,
                eventType = PartEventType.ModuleSpinStarted,
            });
            void Check(string when, Recording rec, double ut, bool on) => WithGhost(rec, state =>
            {
                ModSpinGhostInfo spin = state.synthesizedMotionInfos?.modSpins?.Find(s => !s.followsEngine);
                if (spin == null || spin.bodies.Count != turning.Length)
                {
                    wrong.Add($"{what} {when}: the ghost turns {spin?.bodies.Count ?? 0} of {turning.Length}");
                    return;
                }
                Play(rec, state, ut);
                Quaternion[] start = spin.bodies.Select(b => b.t.localRotation).ToArray();
                Play(rec, state, ut + span);
                for (int i = 0; i < turning.Length; i++)
                {
                    Quaternion ghost = Quaternion.Inverse(start[i]) * spin.bodies[i].t.localRotation;
                    float far = Quaternion.Angle(ghost, on ? turned[i] : Quaternion.identity);
                    if (far > 1.5f)
                        wrong.Add(string.Format(IC, "{0} {1}: '{2}' turns {3:F1} deg in {4:F2} s, the real one {5:F1}, {6:F1} apart",
                            what, when, turning[i].name, Quaternion.Angle(ghost, Quaternion.identity), span,
                            Quaternion.Angle(turned[i], Quaternion.identity), far));
                }
            });
            Check("before the switch", stopped, t0 + 5.0, false);
            Check("after the switch", stopped, t0 + 60.0, true);
            Check("started turning", spinning, t0 + 5.0, true);
            done(turning.Length);
        }

        // ------------------------------------------------------------- doors and blades

        private static string DrawnDifference(Part real, GhostPlaybackState state, IEnumerable<string> names)
        {
            Transform ghost = GhostVisualBuilder.FindGhostPartTransform(state.ghost, real.persistentId);
            if (ghost == null) return "no part on the ghost";
            foreach (string name in names.Select(n => n.Trim()).Where(n => n.Length > 0).Distinct())
            {
                int onReal = DrawnUnder(real.transform, name), onGhost = DrawnUnder(ghost, name);
                if (onReal != onGhost) return $"'{name}' draws {onGhost} meshes, the real part {onReal}";
            }
            return null;
        }

        [InGameTest(Category = ChoiceCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Every part with a choice of doors, flags, name tags or truss filling: for each choice the ghost draws what the real part draws")]
        public IEnumerator EveryChoiceOfDoorsLooksLikeTheRealOne()
        {
            var wrong = new List<string>();
            int choices = 0;
            IEnumerator run = OnEveryRealPart(PartsWith(Doors, Flag, Truss, HexPort, NameTag),
                (prefab, real) => CompareDoors(prefab, real, wrong, n => choices += n), asSaved: true);
            while (run.MoveNext()) yield return run.Current;
            Judge("doors", choices, wrong, $"choices={choices}");
        }

        private static IEnumerator CompareDoors(Part prefab, Part real, List<string> wrong, Action<int> done)
        {
            for (int i = 0; i < 3; i++) yield return null;
            ConfigNode[] configs = prefab.partInfo.partConfig.GetNodes("MODULE");
            string[] names = configs.SelectMany(Switched).ToArray();
            void Check(string when)
            {
                Recording rec = RecordingOf(prefab, real, Planetarium.GetUniversalTime());
                WithGhost(rec, state =>
                {
                    string problem = DrawnDifference(real, state, names) ?? PictureDifference(real, state, configs);
                    if (problem != null) wrong.Add($"{prefab.partInfo.name} {when}: {problem}");
                });
            }
            Check("as built");
            int choices = 0;
            foreach (string kind in new[] { Doors, Flag, Truss, HexPort, NameTag, Tiles, Decal })
            {
                ConfigNode[] own = configs.Where(c => c.GetValue("name") == kind).ToArray();
                List<PartModule> modules = real.Modules.Cast<PartModule>().Where(m => m?.moduleName == kind).ToList();
                for (int m = 0; m < modules.Count && m < own.Length; m++)
                    for (int v = 0; v < ChoicesOf(kind, own[m]); v++)
                    {
                        Choose(kind, modules[m], v);
                        yield return null;
                        Check($"{kind} {m} choice {v}");
                        choices++;
                    }
            }
            done(choices);
        }

        /// <summary>The objects a module of the config shows or hides.</summary>
        private static IEnumerable<string> Switched(ConfigNode config)
        {
            switch (config.GetValue("name"))
            {
                case Doors:
                case Tiles:
                    return config.GetNodes("VARIANT").Select(v => v.GetNode("GAMEOBJECTS")).Where(o => o != null)
                        .SelectMany(o => o.values.Cast<ConfigNode.Value>()).Select(v => v.name);
                case Flag: return (config.GetValue("decalTransforms") ?? "").Split(';');
                case Decal: return (config.GetValue("decalTransforms") ?? "").Split(';');
                case NameTag: return (config.GetValue("nameTagTransforms") ?? "").Split(';');
                case Truss:
                case HexPort: return (config.GetValue("objects") ?? "").Split(';');
                default: return new string[0];
            }
        }

        private static int ChoicesOf(string kind, ConfigNode config)
            => kind == Doors || kind == Tiles ? config.GetNodes("VARIANT").Length
                : kind == Truss ? config.GetNodes("OPTION").Length : kind == NameTag || kind == Decal ? 2 : 4;

        /// <summary>Makes a choice as the editor's button does, then what the module's start makes of it.</summary>
        private static void Choose(string kind, PartModule module, int choice)
        {
            switch (kind)
            {
                case Doors:
                    SetField(module, "variantIndex", choice);
                    Invoke(module, "applyVariant", choice, false);
                    break;
                case Tiles:
                    SetField(module, "selectedIndex", choice);
                    Invoke(module, "updateMeshes");
                    break;
                case Decal:
                    // Hidden in the model's own picture, then shown in another one.
                    SetField(module, "isVisible", choice == 1);
                    SetField(module, "decalURL", choice == 1 ? OtherPicture : "");
                    Invoke(module, "ChangeDecal");
                    break;
                case Truss:
                    Invoke(module, "ToggleOption", choice);
                    break;
                case NameTag:
                    SetField(module, "isVisible", choice == 0);
                    Invoke(module, "ChangeNameTag");
                    break;
                case Flag:
                    SetField(module, "isVisible", choice < 2);
                    SetField(module, "isReversed", choice % 2 == 1);
                    Invoke(module, "ChangeDecal");
                    Invoke(module, "refreshNormalReversedDecals");
                    break;
                default:
                    SetField(module, "showBracing", choice < 2);
                    SetField(module, "showClosedMesh", choice % 2 == 1);
                    Invoke(module, "SetVisibleObjects");
                    break;
            }
        }

        private const string OtherPicture = "WildBlueIndustries/Decals/Flags/Pathfinder";

        /// <summary>The pictures of the decals in sight, by object name.</summary>
        private static string PictureDifference(Part real, GhostPlaybackState state, ConfigNode[] configs)
        {
            Transform ghost = GhostVisualBuilder.FindGhostPartTransform(state.ghost, real.persistentId);
            string Pictures(Transform root, string name) => string.Join(",", Named(root, name)
                .Where(t => ActiveUpTo(t, root) && t.GetComponent<Renderer>() != null)
                .Select(t => t.GetComponent<Renderer>().sharedMaterial?.mainTexture?.name ?? "none").OrderBy(n => n).ToArray());
            foreach (string name in configs.Where(c => c.GetValue("name") == Decal).SelectMany(Switched).Select(n => n.Trim()).Distinct())
            {
                string onReal = Pictures(real.transform, name), onGhost = Pictures(ghost, name);
                if (onReal != onGhost) return $"'{name}' shows '{onGhost}', the real part '{onReal}'";
            }
            return null;
        }

        [InGameTest(Category = DecalCategory, Scene = GameScenes.FLIGHT,
            Description = "Every member Parsek names of the mod Decals is on the loaded module")]
        public void EveryNamedMemberOfDecalsExists() => CheckMembers(Tiles, Decal);

        [InGameTest(Category = DecalCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Every part with tile sets or decals of the mod Decals: for each set, and with its decals hidden and shown in another picture, the ghost draws what the real part draws")]
        public IEnumerator EveryTileSetAndDecalLooksLikeTheRealOne()
        {
            var wrong = new List<string>();
            int choices = 0, tileSets = 0;
            IEnumerator run = OnEveryRealPart(PartsWith(Tiles, Decal), (prefab, real) => CompareDoors(prefab, real, wrong, n =>
            {
                choices += n;
                if (ModPartModulePoll.ModuleNames(prefab).Contains(Tiles)) tileSets++;
            }), asSaved: true);
            while (run.MoveNext()) yield return run.Current;
            Judge("decals", tileSets, wrong, $"choices={choices} partsWithTiles={tileSets}");
        }

        // ------------------------------------------------------------- tracking dishes

        [InGameTest(Category = DishCategory, Scene = GameScenes.FLIGHT,
            Description = "Every member Parsek names of the tracking module is on the loaded module")]
        public void EveryNamedMemberOfTheTrackerExists() => CheckMembers(Tracker);

        [InGameTest(Category = DishCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Pathfinder's ground station and observatory are sent to two places in the sky and along a pass between them; the ghost of what the recorder wrote points where the real dish pointed, on the way and at the end, and one that starts there does too")]
        public IEnumerator EveryDishFollowsLikeTheRealOne()
        {
            var wrong = new List<string>();
            int events = 0;
            IEnumerator run = OnEveryRealPart(PartsWith(Tracker), (prefab, real) => CompareDish(prefab, real, wrong, n => events += n),
                asSaved: true);
            while (run.MoveNext()) yield return run.Current;
            Judge("dishes", events, wrong, $"events={events}");
        }

        private static IEnumerator CompareDish(Part prefab, Part real, List<string> wrong, Action<int> done)
        {
            string what = prefab.partInfo.name;
            for (int i = 0; i < 3; i++) yield return null;
            PartModule module = real.Modules.Cast<PartModule>().First(m => m.moduleName == Tracker);
            List<KeyValuePair<PartModule, ModPartPoseEntry>> poses = RecordedPoses(real).Where(p => p.Key == module).ToList();
            if (poses.Count != 2)
            {
                wrong.Add($"{what}: {poses.Count} poses are recorded, not 2");
                yield break;
            }
            foreach (KeyValuePair<PartModule, ModPartPoseEntry> p in poses)
                if (Target(p) != 0f) wrong.Add($"{what}: pose {p.Value.ordinal} reads {Target(p)} at rest");
            Dictionary<int, Transform> moved = poses.ToDictionary(p => p.Value.ordinal,
                p => real.FindModelTransform(ModPartMember.ReadText(module, p.Value.row.transformField)));
            Stand Now()
            {
                var stand = new Stand { UT = Planetarium.GetUniversalTime() };
                foreach (KeyValuePair<int, Transform> t in moved) stand.At[t.Key] = (t.Value.localPosition, t.Value.localRotation);
                return stand;
            }

            var sky = new GameObject("parsektest-dish-target");
            try
            {
                sky.transform.SetParent(real.transform, false);
                Vector3 first = new Vector3(300f, 600f, 200f), second = new Vector3(-400f, 500f, -150f), third = new Vector3(250f, 700f, -300f);
                sky.transform.localPosition = first;
                // The part is spawned in its box, which keeps the module off, and alone, without power.
                SetField(module, "debugEnabled", true);
                SetField(module, "targetTransform", sky.transform);
                SetField(module, "enableTracking", true);
                void TrackerOn()
                {
                    module.isEnabled = true;
                    module.enabled = true;
                }

                // First a set-up part as a load leaves it: stock's OnStart holds the unfolding clip at its end.
                List<KeyValuePair<Animation, string>> clips = TrackingDish.UnfoldClips(real);
                if (clips.Count == 0) wrong.Add($"{what}: no unfolding clip");
                foreach (KeyValuePair<Animation, string> c in clips)
                {
                    AnimationState clip = c.Key[c.Value];
                    clip.normalizedTime = 1f;
                    clip.speed = 0f;
                    clip.weight = 1f;
                    clip.enabled = true;
                }
                yield return new WaitForEndOfFrame();
                Stand atRest = Now();
                int held = 0, free = 0;
                for (float end = Time.time + 3f; Time.time < end;)
                {
                    TrackerOn();
                    yield return new WaitForFixedUpdate();
                    bool holds = TrackingDish.IsHeld(clips);
                    if (holds) held++; else free++;
                    float?[] read = poses.Select(p => Target(p)).ToArray();
                    yield return new WaitForEndOfFrame();
                    if (!holds || !TrackingDish.IsHeld(clips)) continue;
                    Stand drawn = Now();
                    for (int i = 0; i < poses.Count; i++)
                    {
                        int pose = poses[i].Value.ordinal;
                        float off = Quaternion.Angle(atRest.At[pose].rot, drawn.At[pose].rot);
                        if (read[i] == 0f && off <= 1f) continue;
                        wrong.Add($"{what}: with the clip held, pose {pose} reads {read[i]} and is drawn {off:F1} degrees off its rest");
                        end = 0f;
                    }
                }
                ParsekLog.Info("TestRunner", string.Format(IC, "{0} clip of '{1}': held={2} free={3}", DishCategory, what, held, free));

                // Then as the end of the unfolding leaves it: the clip is over and the dish is free.
                foreach (KeyValuePair<Animation, string> c in clips) c.Key.Stop(c.Value);
                foreach (KeyValuePair<int, Transform> t in moved) t.Value.localRotation = atRest.At[t.Key].rot;
                double t0 = Planetarium.GetUniversalTime();
                Recording whole = RecordingOf(prefab, real, t0);
                var targets = new Dictionary<ulong, float>();
                var stands = new List<Stand>();
                double sampled = t0;
                for (double ut = t0; ut - t0 < 95.0; ut = Planetarium.GetUniversalTime())
                {
                    double at = ut - t0;
                    // Two sudden turns, a slow pass and time to settle.
                    sky.transform.localPosition = at < 25.0 ? first : at < 45.0 ? second
                        : Vector3.Lerp(second, third, (float)((at - 45.0) / 25.0));
                    // The end of the clip lets the mod switch its modules by whether the part is set up.
                    TrackerOn();
                    yield return new WaitForFixedUpdate();
                    foreach (KeyValuePair<PartModule, ModPartPoseEntry> p in poses)
                    {
                        PartEvent? evt = ModPartPoses.CheckTarget(p.Value, Target(p), real.persistentId, what, targets,
                            Planetarium.GetUniversalTime());
                        if (evt.HasValue) whole.PartEvents.Add(evt.Value);
                    }
                    if (Planetarium.GetUniversalTime() - sampled < 0.7) continue;
                    sampled = Planetarium.GetUniversalTime();
                    stands.Add(Now());
                }
                stands.Add(Now());
                foreach (KeyValuePair<PartModule, ModPartPoseEntry> p in poses)
                    if (Quaternion.Angle(stands[0].At[p.Value.ordinal].rot, stands.Last().At[p.Value.ordinal].rot) < 1f
                        && !whole.PartEvents.Exists(e => e.moduleIndex == p.Value.ordinal))
                        wrong.Add($"{what}: the real part never turned pose {p.Value.ordinal}");
                whole.PartEvents = whole.PartEvents.OrderBy(e => e.ut).ToList();
                whole.ExplicitEndUT = stands.Last().UT + 10.0;
                CompareStands(whole, real, poses, stands, what, false, wrong);

                // The module saves no angle: a recording that starts now has it as an event at its start.
                Recording there = RecordingOf(prefab, real, stands.Last().UT);
                foreach (KeyValuePair<PartModule, ModPartPoseEntry> p in poses)
                    AddPoseEvent(there, real, there.ExplicitStartUT, p.Value.ordinal, Target(p) ?? 0f);
                CompareStands(there, real, poses, new List<Stand> { stands.Last() }, what + " started there", true, wrong);
                ParsekLog.Info("TestRunner", string.Format(IC, "{0} dish '{1}': events={2} stands={3} ends at {4}", DishCategory, what,
                    whole.PartEvents.Count, stands.Count, string.Join(" ", poses.Select(p => (Target(p) ?? -1f).ToString("F1", IC)).ToArray())));
                done(whole.PartEvents.Count);
            }
            finally
            {
                UnityEngine.Object.Destroy(sky);
            }
        }

        [InGameTest(Category = ChoiceCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Every propeller with blades of its own for the mirrored side: the ghost draws the one set the real engine draws, on both sides")]
        public IEnumerator AMirroredPropellerDrawsItsOwnBlades()
        {
            var wrong = new List<string>();
            int sides = 0;
            List<Part> found = PartsWith(Propeller).Where(p => p.Modules.Cast<PartModule>()
                .Any(m => m?.moduleName == Propeller && !string.IsNullOrEmpty(ModPartMember.ReadText(m, "mirrorBladesName")))).ToList();
            if (found.Count == 0) InGameAssert.Skip("no propeller has mirrored blades");
            IEnumerator run = OnEveryRealPart(found, (prefab, real) => CompareBlades(prefab, real, wrong, () => sides++),
                asSaved: true);
            while (run.MoveNext()) yield return run.Current;
            Judge("blades", sides, wrong, $"sides={sides}");
        }

        private static IEnumerator CompareBlades(Part prefab, Part real, List<string> wrong, Action done)
        {
            for (int i = 0; i < 3; i++) yield return null;
            List<PartModule> spinners = real.Modules.Cast<PartModule>().Where(m => m?.moduleName == Propeller).ToList();
            string[] names = spinners.SelectMany(m => new[] { "standardBladesName", "mirrorBladesName", "blurredRotorName" }
                .SelectMany(f => (ModPartMember.ReadText(m, f) ?? "").Split(','))).ToArray();
            foreach (bool mirrored in new[] { false, true })
            {
                foreach (PartModule spinner in spinners) Invoke(spinner, "MirrorRotation", mirrored);
                yield return null;
                WithGhost(RecordingOf(prefab, real, Planetarium.GetUniversalTime()), state =>
                {
                    string problem = DrawnDifference(real, state, names);
                    if (problem != null) wrong.Add($"{prefab.partInfo.name} {(mirrored ? "mirrored" : "plain")}: {problem}");
                });
                done();
            }
        }
    }
}
