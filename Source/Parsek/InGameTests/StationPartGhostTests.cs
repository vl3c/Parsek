using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using static Parsek.InGameTests.ModPartModuleGhostTests;
using static Parsek.InGameTests.PartPackGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The station and surface part packs' own modules on ghosts (todo STATION-PACKS): Universal Storage 2,
    /// Planetside Exploration Technologies and HabTech2. As <see cref="PartPackGhostTests"/>: every loaded
    /// part of a module, a list of what is wrong, a skip when no installed pack has one.
    /// </summary>
    public class StationPartGhostTests
    {
        private const string Category = "StationParts";
        private const string Turbine = ModPartModuleTable.WindTurbineModuleName;

        private static readonly string[] UniversalStorageModules =
        {
            "USAnimateGeneric", "USSimpleScience", "USAdvancedScience", "USDecouple",
        };

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Universal Storage bay, instrument and decoupler moves its part on its own event")]
        public void EveryUniversalStorageClipMovesItsPart()
            => OnEveryPart("station clips", UniversalStorageModules, ClipProblem, Category);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every field and button Parsek reads from the packs' modules is on the module, so none is dropped in silence")]
        public void EveryFieldOfARowIsOnItsModule()
        {
            var modules = new List<string>(UniversalStorageModules) { Turbine };
            OnEveryPart("station fields", modules.ToArray(), prefab =>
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
                    if (module.moduleName == Turbine) fields.Add("rotationPivotName");
                    foreach (string field in fields)
                        if (field != null && ModPartMember.Resolve(module, field) == null)
                            return $"{module.moduleName} has no {field}";
                    if (module.Events[row.pressEvent] == null) return $"{module.moduleName} has no button {row.pressEvent}";
                }
                return null;
            }, Category);
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every wind turbine unfolds when it has a clip, turns its rotor, faces the saved way and loses its top when it breaks")]
        public void EveryTurbineUnfoldsTurnsAndBreaks()
            => OnEveryPart("turbines", new[] { Turbine }, prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                string problem = null;
                PartModule module = null;
                foreach (PartModule m in prefab.Modules) if (m != null && m.moduleName == Turbine) module = m;
                Recording rec = Fixture(prefab, t0, (Turbine, "deployState", "RETRACTED"));
                AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended);
                AddEvent(rec, t0 + 200.0, PartEventType.ModuleSpinStarted, 1f);
                AddEvent(rec, t0 + 300.0, PartEventType.DeployableBroken);
                WithGhost(rec, state =>
                {
                    Transform rotor = GhostVisualBuilder.FindTransformRecursive(state.ghost.transform, "pivot");
                    if (rotor == null)
                    {
                        problem = "no rotor on the ghost";
                        return;
                    }
                    Play(rec, state, t0 + 99.0);
                    Dictionary<Transform, (Vector3, Quaternion, Vector3)> folded = Poses(state);
                    Play(rec, state, t0 + 190.0);
                    string clip = ModPartMember.ReadText(module, "animationName");
                    if (!string.IsNullOrEmpty(clip) && MovedSince(folded) == 0) problem = "the unfolding moves nothing";
                    Quaternion still = rotor.localRotation;
                    int turned = 0;
                    for (double at = 210.0; at < 210.5; at += 0.07)
                    {
                        Play(rec, state, t0 + at);
                        if (Quaternion.Angle(still, rotor.localRotation) > 1f) turned++;
                    }
                    if (turned == 0) problem = "the rotor stands still";
                    int drawn = DrawnBelow(state.ghost.transform);
                    Play(rec, state, t0 + 301.0);
                    if (DrawnBelow(state.ghost.transform) >= drawn) problem = $"broken, it still draws its {drawn} meshes";
                });

                string head = ModPartMember.ReadText(module, "rotationPivotName");
                if (problem != null || string.IsNullOrEmpty(head)) return problem;
                Quaternion saved = Quaternion.Euler(0f, 70f, 0f);
                Recording turnedAway = Fixture(prefab, t0, (Turbine, "deployState", "EXTENDED"), (Turbine, "savedRotation",
                    string.Format(CultureInfo.InvariantCulture, "({0:G9}, {1:G9}, {2:G9}, {3:G9})", saved.x, saved.y, saved.z, saved.w)));
                WithGhost(turnedAway, state =>
                {
                    Transform pivot = GhostVisualBuilder.FindTransformRecursive(state.ghost.transform, head);
                    if (pivot == null || Quaternion.Angle(pivot.localRotation, saved) > 0.5f) problem = "it does not face the saved way";
                });
                return problem;
            }, Category);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Universal Storage part shows its saved height and look and hides the others")]
        public void EveryShapeIsTheSavedOne()
            => OnEveryPart("station shapes", new[] { GhostMeshSwitches.UsMeshSwitch }, prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                for (int choice = 0; choice < 3; choice++)
                {
                    Recording rec = Fixture(prefab, t0,
                        (GhostMeshSwitches.UsMeshSwitch, "CurrentSelection", choice.ToString(CultureInfo.InvariantCulture)),
                        (GhostMeshSwitches.UsSolarSwitch, "IsActive", choice == 1 ? "True" : "False"));
                    string problem = null;
                    WithGhost(rec, state => problem = SwitchProblem(GhostMeshSwitches.Resolve(
                        prefab.partInfo.partConfig, rec.GhostVisualSnapshot.GetNode("PART")), state));
                    if (problem != null) return $"choice {choice}: {problem}";
                }
                return null;
            }, Category);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The ISS trusses show their roll-out array mounts only with the array stored in them")]
        public void ARollOutMountShowsOnlyWithItsArray()
        {
            const string item = "ht2.iROSA";
            int found = 0;
            if (PartLoader.getPartInfoByName(item) == null) InGameAssert.Skip("HabTech2 is not installed");
            foreach (string name in new[] { "ht2.SAW.v2", "ht2.P6.SAW", "ht2.S6.SAW", "ht2.P3.SAW" })
            {
                Part prefab = PartLoader.getPartInfoByName(name)?.partPrefab;
                ConfigNode slot = prefab == null ? null : Array.Find(prefab.partInfo.partConfig.GetNodes("MODULE"),
                    m => m.GetValue("name") == GhostMeshSwitches.HabTechUpgrades && m.HasNode("UPGRADES"));
                InGameAssert.IsTrue(slot != null, name + " has no slot for the array");
                string mount = slot.GetNode("UPGRADES").GetValue("transform");
                foreach (bool stored in new[] { false, true })
                {
                    Recording rec = Fixture(prefab, Planetarium.GetUniversalTime(),
                        (GhostMeshSwitches.HabTechUpgrades, "isDeployed", "False"));
                    if (stored)
                        rec.GhostVisualSnapshot.GetNode("PART").GetNode("MODULE").AddNode("STOREDPARTS")
                            .AddNode("STOREDPART").AddValue("partName", item);
                    WithGhost(rec, state =>
                    {
                        Transform t = GhostVisualBuilder.FindTransformRecursive(state.ghost.transform, mount);
                        InGameAssert.IsTrue(t != null, $"{name}: no '{mount}' on the ghost");
                        InGameAssert.IsTrue(t.gameObject.activeSelf == stored,
                            $"{name}: '{mount}' shown={t.gameObject.activeSelf} with the array stored={stored}");
                    });
                }
                found++;
            }
            ParsekLog.Info("TestRunner", $"StationParts roll-out mounts: parts={found}");
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Each wing, joint and radiator of the ISS trusses moves on its own event")]
        public void EveryFurtherPanelOfATrussMoves()
        {
            int panels = 0;
            foreach (string name in new[] { "ht2.P3.SAW", "ht2.P6.SAW", "ht2.S6.SAW", "ht2.radiatorTriple.v2" })
            {
                Part prefab = PartLoader.getPartInfoByName(name)?.partPrefab;
                for (int m = 1; prefab != null && m < prefab.Modules.Count; m++)
                {
                    if (!PartStateSeeder.IsFurtherDeployable(prefab.Modules, m)) continue;
                    panels++;
                    double t0 = Planetarium.GetUniversalTime();
                    Recording rec = Fixture(prefab, t0);
                    AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended, midx: m);
                    WithGhost(rec, state =>
                    {
                        Play(rec, state, t0 + 99.0);
                        Dictionary<Transform, (Vector3, Quaternion, Vector3)> before = Poses(state);
                        Play(rec, state, t0 + 400.0);
                        InGameAssert.IsTrue(MovedSince(before) > 0, $"{name}: the event of module {m} moves nothing");
                    });
                }
            }
            if (panels == 0) InGameAssert.Skip("HabTech2 is not installed");
            ParsekLog.Info("TestRunner", $"StationParts further panels: {panels}");
            InGameAssert.IsTrue(panels >= 14, $"the four parts have 14 further panels, seen {panels}");
        }
    }
}
