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
    /// Sunk Works Maritime on ghosts (todo SUNK-WORKS-MARITIME), beside the real parts: the colours of the boat
    /// hull, the supercavitator's bubble and jets, the reversed engine, the ballast vent, the screw of the large
    /// thruster, and the gear a diver wears. Every cell skips when no loaded part carries its module.
    /// </summary>
    public class SunkWorksGhostTests
    {
        // One category for each lane: the diver's cell needs a kerbal outside as the active vessel.
        private const string Category = "SunkWorksParts";
        private const string DiverCategory = "SunkWorksDiver";
        private const string Colours = GhostMeshSwitches.WildBlueSubvariants;
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static void Judge(string cell, int counted, List<string> wrong, string counts)
        {
            ParsekLog.Info("TestRunner", $"SunkWorks {cell}: {counts} wrong={wrong.Count}");
            foreach (string line in wrong) ParsekLog.Info("TestRunner", $"SunkWorks {cell} wrong: {line}");
            InGameAssert.IsTrue(counted > 0, cell + ": nothing was compared");
            InGameAssert.IsTrue(wrong.Count == 0, $"{wrong.Count} differ, first {(wrong.Count > 0 ? wrong[0] : "")}");
        }

        private static object Invoke(object target, string method, params object[] args)
        {
            MethodInfo found = target.GetType().GetMethod(method, Any, null, args.Select(a => a.GetType()).ToArray(), null);
            InGameAssert.IsNotNull(found, target.GetType().Name + " has no " + method);
            return found.Invoke(target, args);
        }

        private static PartModule ModuleOf(Part part, string name)
            => part.Modules.Cast<PartModule>().First(m => m != null && m.moduleName == name);

        private static Transform GhostPart(GhostPlaybackState state, Part real)
            => GhostVisualBuilder.FindGhostPartTransform(state.ghost, real.persistentId);

        // ------------------------------------------------------------- the hull

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT, RestoreBatchFlightBaselineAfterExecution = true,
            Description = "The boat hull in every colour of each of its colour choices: every painted piece of the ghost has the pictures and the size the real one has")]
        public IEnumerator EveryHullColourLooksLikeTheRealOne()
        {
            var wrong = new List<string>();
            int choices = 0;
            IEnumerator run = OnEveryRealPart(PartsWith(ProceduralPartShape.HullModuleName),
                (prefab, real) => CompareHull(prefab, real, wrong, n => choices += n), asSaved: true);
            while (run.MoveNext()) yield return run.Current;
            Judge("hull", choices, wrong, $"choices={choices}");
        }

        private static IEnumerator CompareHull(Part prefab, Part real, List<string> wrong, Action<int> done)
        {
            for (int i = 0; i < 3; i++) yield return null;
            ConfigNode[] configs = prefab.partInfo.partConfig.GetNodes("MODULE").Where(c => c.GetValue("name") == Colours).ToArray();
            List<PartModule> modules = real.Modules.Cast<PartModule>().Where(m => m?.moduleName == Colours).ToList();
            string[] pieces = configs.SelectMany(c => c.GetNodes("VARIANT")).SelectMany(v => v.GetNodes("TEXTURES"))
                .SelectMany(t => t.GetValues("transformName")).Select(n => n.Trim()).Distinct().ToArray();
            int choices = 0;
            for (int m = 0; m < modules.Count && m < configs.Length; m++)
                for (int v = 0; v < configs[m].GetNodes("VARIANT").Length; v++)
                {
                    SetField(modules[m], "variantIndex", v);
                    SetField(modules[m], "variantApplied", true);
                    Invoke(modules[m], "applyVariant", v, false);
                    yield return null;
                    string what = string.Format(IC, "{0} choice {1} of selector {2}", prefab.partInfo.name, v, m);
                    WithGhost(RecordingOf(prefab, real, Planetarium.GetUniversalTime()), state =>
                    {
                        foreach (string piece in pieces)
                        {
                            string onReal = Look(real.transform, piece), onGhost = Look(GhostPart(state, real), piece);
                            if (onReal != onGhost) wrong.Add($"{what}: '{piece}' is {onGhost}, the real one {onReal}");
                        }
                    });
                    choices++;
                }
            done(choices);
        }

        /// <summary>What a named piece shows: its two pictures and the size of its mesh.</summary>
        private static string Look(Transform root, string name)
            => string.Join("; ", Named(root, name).Select(t => t.GetComponent<MeshRenderer>())
                .Where(r => r != null && r.enabled && ActiveUpTo(r.transform, root)).Select(r =>
                {
                    Material look = r.sharedMaterial;
                    Mesh mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                    return string.Format(IC, "{0}/{1} {2:F2}", look?.mainTexture?.name ?? "none",
                        look != null && look.HasProperty("_BumpMap") ? look.GetTexture("_BumpMap")?.name ?? "none" : "none",
                        mesh != null ? mesh.bounds.size : Vector3.zero);
                }).OrderBy(t => t, StringComparer.Ordinal).ToArray());

        // ------------------------------------------------------------- the bubble

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT, RestoreBatchFlightBaselineAfterExecution = true,
            Description = "The supercavitator: what the recorder reads of the real module makes a bubble of the mod's own outline on the ghost, hidden when the player hides it, with the jets at its nose")]
        public IEnumerator TheBubbleHasTheModsOwnShape()
        {
            var wrong = new List<string>();
            int compared = 0;
            IEnumerator run = OnEveryRealPart(PartsWith(ModPartModuleTable.SupercavitatorModuleName),
                (prefab, real) => CompareBubble(prefab, real, wrong, () => compared++), asSaved: true);
            while (run.MoveNext()) yield return run.Current;
            Judge("bubble", compared, wrong, $"parts={compared}");
        }

        private static IEnumerator CompareBubble(Part prefab, Part real, List<string> wrong, Action done)
        {
            for (int i = 0; i < 3; i++) yield return null;
            string what = prefab.partInfo.name;
            PartModule module = ModuleOf(real, ModPartModuleTable.SupercavitatorModuleName);
            PartModule drawer = SupercavityModule.Drawer(real);
            ModPartPoseEntry pose = RecordedPoses(real).First(p => p.Key == module).Value;
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = RecordingOf(prefab, real, t0);

            // The module works its size out again in the next physics frame, so it is read in this one.
            PropertyInfo size = module.GetType().GetProperty("CavityScale", Any);
            size.SetValue(module, 1f, null);
            float? full = ModPartPoses.Read(pose, module);
            SetField(drawer, SupercavityModule.ShownField, false);
            float? hidden = ModPartPoses.Read(pose, module);
            SetField(drawer, SupercavityModule.ShownField, true);
            size.SetValue(module, 0f, null);
            if (full != 1f || hidden != -1f) wrong.Add(string.Format(IC, "{0}: read as {1} and hidden as {2}", what, full, hidden));
            AddPoseEvent(rec, real, t0 + 10.0, pose.ordinal, 1f);
            AddPoseEvent(rec, real, t0 + 20.0, pose.ordinal, -1f);
            AddPoseEvent(rec, real, t0 + 30.0, pose.ordinal, 0f);
            rec.ExplicitEndUT = t0 + 60.0;
            Mesh own = ModsOwnBubble(module, drawer);

            WithGhost(rec, state =>
            {
                SupercavityGhost bubble = state.synthesizedMotionInfos?.modPoses?.Find(p => p.bubble != null)?.bubble;
                if (bubble?.shell == null || bubble.foam == null || bubble.jets == null)
                {
                    wrong.Add($"{what}: the ghost has shell={bubble?.shell != null} foam={bubble?.foam != null} jets={bubble?.jets != null}");
                    return;
                }
                void Check(double at, bool shell, float jets)
                {
                    Play(rec, state, t0 + at);
                    if (bubble.shell.activeSelf != shell || bubble.jets.currentPower != jets)
                        wrong.Add(string.Format(IC, "{0} at +{1} s: bubble {2}, jets {3}", what, at, bubble.shell.activeSelf, bubble.jets.currentPower));
                }
                Check(5.0, false, 0f);
                Check(15.0, true, 1f);
                for (int i = 0; i <= 20; i++)
                {
                    float z = own.bounds.max.z * i / 20f, real1 = RadiusAt(own, z), ghost1 = RadiusAt(bubble.mesh, z);
                    // Both are made of straight pieces between rings at other places.
                    if (Mathf.Abs(real1 - ghost1) > 0.12f)
                        wrong.Add(string.Format(IC, "{0}: {1:F2} m wide {2:F1} m behind the nose, the mod's {3:F2}", what, ghost1, z, real1));
                }
                if (Vector3.Distance(bubble.shell.transform.lossyScale, Vector3.one) > 0.01f)
                    wrong.Add($"{what}: the bubble is scaled by {bubble.shell.transform.lossyScale}");
                float off = Vector3.Angle(bubble.shell.transform.forward, -bubble.nose.forward);
                if (off > 0.5f) wrong.Add(string.Format(IC, "{0}: the bubble points {1:F1} degrees off", what, off));
                Check(25.0, false, 1f);
                Check(40.0, false, 0f);
            });
            done();
        }

        /// <summary>The mod draws its full bubble into its own mesh.</summary>
        private static Mesh ModsOwnBubble(PartModule module, PartModule drawer)
        {
            MethodInfo draw = drawer.GetType().GetMethod("updateMesh", Any);
            InGameAssert.IsNotNull(draw, "the mod has no updateMesh");
            Type type = draw.GetParameters()[0].ParameterType;
            object cavity = Activator.CreateInstance(type);
            void Set(string field, float value) => type.GetField(field, Any).SetValue(cavity, value);
            float Read(string field)
            {
                InGameAssert.IsTrue(ModPartMember.TryReadFloat(module, field, out float value), "the mod has no " + field);
                return value;
            }
            float radius = Read("maximumCavityRadius");
            Set("maximumRadius", radius);
            Set("length", radius * Read("cavityLengthRadiusMultiplier"));
            Set("cavitatorRadius", Read("cavitatorRadius"));
            Set("tipRadius", Read("cavityTipRadius"));
            Set("expansionFraction", Read("cavityExpansionFraction"));
            Set("straightLength", radius * Read("cavityStraightRadiusMultiplier"));
            Set("strength", 1f);
            draw.Invoke(drawer, new[] { cavity });
            return UnityEngine.Object.Instantiate((Mesh)ModMembers.Get(drawer, "cavityMesh"));
        }

        /// <summary>How far the mesh stands out from its axis at a place along it, between its rings.</summary>
        private static float RadiusAt(Mesh mesh, float z)
        {
            float before = float.NegativeInfinity, after = float.PositiveInfinity, wide0 = 0f, wide1 = 0f;
            foreach (Vector3 v in mesh.vertices)
            {
                float wide = new Vector2(v.x, v.y).magnitude;
                if (v.z <= z + 1e-4f && v.z >= before) { before = v.z; wide0 = wide; }
                if (v.z >= z - 1e-4f && v.z <= after) { after = v.z; wide1 = wide; }
            }
            return after - before < 1e-3f ? wide0 : Mathf.Lerp(wide0, wide1, (z - before) / (after - before));
        }

        // ------------------------------------------------------------- engines, vents and the screw

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT, RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Every aquatic engine is reversed on the real part and blows its jet the same way round on the ghost; a ballast tank's vent blows while the recording says so")]
        public IEnumerator EnginesReverseAndTanksVent()
        {
            var wrong = new List<string>();
            int compared = 0;
            IEnumerator run = OnEveryRealPart(
                PartsWith(ModPartModuleTable.AquaticEngineModuleName, ModPartModuleTable.BallastTankModuleName),
                (prefab, real) => CompareSwitch(prefab, real, wrong, () => compared++), asSaved: true);
            while (run.MoveNext()) yield return run.Current;
            Judge("switches", compared, wrong, $"parts={compared}");
        }

        private static IEnumerator CompareSwitch(Part prefab, Part real, List<string> wrong, Action done)
        {
            for (int i = 0; i < 3; i++) yield return null;
            string what = prefab.partInfo.name;
            bool tank = ModPartModulePoll.ModuleNames(prefab).Contains(ModPartModuleTable.BallastTankModuleName);
            PartModule module = ModuleOf(real, tank ? ModPartModuleTable.BallastTankModuleName : ModPartModuleTable.AquaticEngineModuleName);
            List<ModPartPoseEntry> poses = RecordedPoses(real).Where(p => p.Key == module).Select(p => p.Value).ToList();
            if (poses.Count == 0)
            {
                // A boat hull or keel holds ballast too, but names no particles: the mod shows nothing there either.
                if (!tank || !string.IsNullOrEmpty(ModPartMember.ReadText(module, "ventBallastEffect")))
                    wrong.Add($"{what}: nothing of it is recorded");
                yield break;
            }
            ModPartPoseEntry pose = poses[0];
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = RecordingOf(prefab, real, t0);
            if (ModPartPoses.Read(pose, module) != 0f) wrong.Add($"{what}: reads as switched before the press");
            if (tank)
            {
                // Without a tank behind the valve the button does nothing, so the state is set as it would be.
                FieldInfo state = module.GetType().GetField(pose.row.targetField, Any);
                object before = state.GetValue(module);
                state.SetValue(module, Enum.Parse(state.FieldType, pose.row.onText));
                if (ModPartPoses.Read(pose, module) != 1f) wrong.Add($"{what}: venting is not read");
                state.SetValue(module, before);
            }
            else
            {
                Invoke(module, "ToggleReverseThrust");
                yield return null;
                if (ModPartPoses.Read(pose, module) != 1f) wrong.Add($"{what}: reversed is not read");
            }
            AddPoseEvent(rec, real, t0 + 10.0, pose.ordinal, 1f);
            rec.ExplicitEndUT = t0 + 60.0;
            Transform thrust = tank ? null : real.FindModelTransform(ModPartMember.ReadText(module, pose.row.transformField));
            WithGhost(rec, state =>
            {
                ModPoseGhostInfo info = state.synthesizedMotionInfos?.modPoses?.Find(p => p.ordinal == pose.ordinal);
                if (info == null || (tank ? info.effect == null : info.transform == null))
                {
                    wrong.Add($"{what}: the ghost has nothing to switch");
                    return;
                }
                Play(rec, state, t0 + 5.0);
                float powerBefore = tank ? info.effect.currentPower : 0f;
                Play(rec, state, t0 + 15.0);
                if (tank)
                {
                    if (powerBefore != 0f || info.effect.currentPower != 1f || info.effect.kspEmitters.Count == 0)
                        wrong.Add(string.Format(IC, "{0}: vents at {1}, then {2}, emitters={3}", what, powerBefore,
                            info.effect.currentPower, info.effect.kspEmitters.Count));
                    return;
                }
                float far = Quaternion.Angle(info.transform.localRotation, thrust.localRotation);
                if (far > 0.5f) wrong.Add(string.Format(IC, "{0}: thrust points {1:F1} degrees off the reversed real one", what, far));
                int jets = state.engineInfos == null ? 0 : state.engineInfos.Values.Sum(e => e.particleSystems.Count);
                if (jets == 0) wrong.Add($"{what}: the ghost's engine has no jet");
            });
            done();
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The screw of the large aquatic thruster turns on the ghost about its own axis, at the module's rate, while the recorded thruster fires, and not before or after")]
        public void TheScrewTurnsWithItsThruster()
        {
            var wrong = new List<string>();
            int screws = 0;
            foreach (Part prefab in PartsWith(ModPartModuleTable.AquaticRcsModuleName))
            {
                PartModule module = ModuleOf(prefab, ModPartModuleTable.AquaticRcsModuleName);
                string what = prefab.partInfo.name;
                bool hasScrew = prefab.FindModelTransform(ModPartMember.ReadText(module, ModPartModuleTable.ScrewTransformField)) != null;
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 10.0, PartEventType.RCSActivated, 1f);
                AddEvent(rec, t0 + 20.0, PartEventType.RCSStopped);
                rec.ExplicitEndUT = t0 + 60.0;
                WithGhost(rec, state =>
                {
                    ModSpinGhostInfo spin = state.synthesizedMotionInfos?.modSpins?.Find(s => s.rcsModuleIndex >= 0);
                    if (hasScrew != (spin != null)) wrong.Add($"{what}: screw in the model {hasScrew}, on the ghost {spin != null}");
                    if (spin == null) return;
                    screws++;
                    ModPartMember.TryReadFloat(module, ModPartModuleTable.ScrewSpeedField, out float speed);
                    Transform screw = spin.bodies[0].t;
                    Quaternion Turned(double from, double seconds)
                    {
                        Play(rec, state, t0 + from);
                        Quaternion start = screw.localRotation;
                        Play(rec, state, t0 + from + seconds);
                        return Quaternion.Inverse(start) * screw.localRotation;
                    }
                    float still = Quaternion.Angle(Turned(5.0, 0.05), Quaternion.identity);
                    Quaternion firing = Turned(15.0, 0.05), wanted = Quaternion.AngleAxis(speed * 60f * 0.05f, Vector3.forward);
                    float after = Quaternion.Angle(Turned(25.0, 0.05), Quaternion.identity);
                    if (still > 0.5f || after > 0.5f || Quaternion.Angle(firing, wanted) > 1f)
                        wrong.Add(string.Format(IC, "{0}: turns {1:F1} before, {2:F1} after, {3:F1} off while firing", what, still, after,
                            Quaternion.Angle(firing, wanted)));
                });
            }
            Judge("screw", screws, wrong, $"screws={screws}");
        }

        // ------------------------------------------------------------- the diver

        [InGameTest(Category = DiverCategory, Scene = GameScenes.FLIGHT,
            Description = "A kerbal outside is given each piece of wearable gear in turn, without and with a jetpack: on his ghost every piece hangs on the same bone at the same place, turned and sized alike, and the same stock packs are drawn")]
        public IEnumerator ADiversGearHangsWhereTheRealOneHangs()
        {
            Part diver = FlightGlobals.ActiveVessel?.rootPart;
            KerbalEVA eva = diver != null ? diver.FindModuleImplementing<KerbalEVA>() : null;
            if (eva == null) InGameAssert.Skip("the active vessel is no kerbal outside");
            ModuleInventoryPart bag = eva.ModuleInventoryPartReference;
            var wrong = new List<string>();
            int pieces = 0;
            List<Part> wearables = PartsWith(WornGearPlan.ModuleName);
            Dictionary<int, string> carried = bag.storedParts.Keys.ToDictionary(k => k, k => bag.storedParts[k].partName);
            foreach (bool jetpack in new[] { false, true })
            foreach (Part gear in wearables)
            {
                WornGearPlan plan = WornGearPlan.Read(gear.Modules.Cast<PartModule>()
                    .Where(m => m?.moduleName == WornGearPlan.ModuleName).Cast<object>(), hasJetpack: false);
                if (plan.pieces.Count == 0) continue;
                string what = gear.partInfo.name + (jetpack ? " with a jetpack" : "");
                Empty(bag);
                if (!bag.StoreCargoPartAtSlot(gear, 0)
                    || (jetpack && !bag.StoreCargoPartAtSlot(PartLoader.getPartInfoByName("evaJetpack").partPrefab, 1)))
                {
                    wrong.Add(what + ": does not go into the inventory");
                    continue;
                }
                // The mod puts its gear on when the inventory changes, and moves it after every frame.
                IEnumerator wait = Seconds(1.5f);
                while (wait.MoveNext()) yield return wait.Current;
                WithGhost(RecordingOf(diver.partInfo.partPrefab, diver, Planetarium.GetUniversalTime()), state =>
                {
                    Transform ghost = GhostPart(state, diver);
                    foreach (WornGearPiece piece in plan.pieces)
                    {
                        string onReal = Hangs(diver.transform, piece, out Pose real), onGhost = Hangs(ghost, piece, out Pose drawn);
                        if (onReal != null || onGhost != null)
                        {
                            wrong.Add($"{what} '{piece.meshName}': real {onReal ?? "ok"}, ghost {onGhost ?? "ok"}");
                            continue;
                        }
                        pieces++;
                        float far = Vector3.Distance(real.position, drawn.position), turned = Quaternion.Angle(real.rotation, drawn.rotation);
                        if (far > 0.005f || turned > 1f)
                            wrong.Add(string.Format(IC, "{0} '{1}': {2:F3} m and {3:F1} degrees off", what, piece.meshName, far, turned));
                    }
                    foreach (Transform pack in new[] { eva.JetpackTransform, eva.BackpackTransform, eva.BackpackStTransform,
                        eva.StorageTransform, eva.StorageSlimTransform })
                    {
                        if (pack == null) continue;
                        bool onReal = pack.gameObject.activeInHierarchy, onGhost = DrawnUnder(ghost, pack.name) > 0;
                        if (onReal != onGhost) wrong.Add($"{what}: pack '{pack.name}' real {onReal}, ghost {onGhost}");
                    }
                });
            }
            Empty(bag);
            foreach (KeyValuePair<int, string> slot in carried)
                bag.StoreCargoPartAtSlot(PartLoader.getPartInfoByName(slot.Value).partPrefab, slot.Key);
            Judge("diver", pieces, wrong, $"pieces={pieces}");
        }

        private static void Empty(ModuleInventoryPart bag)
        {
            foreach (int slot in bag.storedParts.Keys.ToList()) bag.ClearPartAtSlot(slot);
        }

        /// <summary>Where a piece's mesh is, seen from its bone; else what is missing.</summary>
        private static string Hangs(Transform root, WornGearPiece piece, out Pose place)
        {
            place = default(Pose);
            Transform bone = Named(root, piece.boneName).FirstOrDefault();
            Transform mesh = Named(root, piece.meshName).FirstOrDefault(t => ActiveUpTo(t, root));
            if (bone == null || mesh == null) return bone == null ? "no bone" : "not worn";
            if (!mesh.GetComponentsInChildren<Renderer>().Any(r => r.enabled)) return "not drawn";
            Quaternion back = Quaternion.Inverse(bone.rotation);
            place = new Pose(back * (mesh.position - bone.position), back * mesh.rotation);
            return null;
        }
    }
}
