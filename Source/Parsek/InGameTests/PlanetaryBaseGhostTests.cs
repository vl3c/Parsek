using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Ghost visuals of Kerbal Planetary Base Systems (todo KPBS-BASE-MODULES): the modules that
    /// fold out and their lights, the garage models picked in the editor, and the corridors that grow
    /// an arm at each neighbour. Every cell skips when the mod is not installed.
    /// </summary>
    public class PlanetaryBaseGhostTests
    {
        private const string Category = "PlanetaryBaseParts";
        private const string Deploy = ModPartModuleTable.PlanetaryModuleName;
        private const string LightModule = ModPartModuleTable.PlanetaryLightModuleName;
        private const string StateField = "nextIsReverse";
        private const uint PartPid = ModPartModuleGhostTests.PartPid;
        private const uint NeighbourPid = PartPid + 1111u;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static List<Part> PartsWith(string moduleName)
        {
            List<Part> found = PartLoader.LoadedPartsList
                .Select(ap => ap?.partPrefab)
                .Where(p => p != null && p.Modules != null && ModPartModulePoll.ModuleNames(p).Contains(moduleName))
                .ToList();
            if (found.Count == 0) InGameAssert.Skip("no loaded part carries " + moduleName);
            return found;
        }

        private static int IndexOf(Part prefab, string moduleName)
            => ModPartModulePoll.ModuleNames(prefab).IndexOf(moduleName);

        private static DeployableGhostInfo ClipOf(GhostPlaybackState state, uint pid, Part prefab, string moduleName)
        {
            DeployableGhostInfo clip = GhostPlaybackLogic.FindDeployableClip(state, pid, IndexOf(prefab, moduleName));
            InGameAssert.IsNotNull(clip, $"{prefab.partInfo.name}: the ghost has no clip for {moduleName}");
            return clip;
        }

        private static float Glow(DeployableGhostInfo light, string what)
        {
            InGameAssert.IsTrue(light.colors != null && light.colors.Count > 0, what + ": the light has no glow");
            return light.colors[0].material.GetColor(light.colors[0].property).a;
        }

        private static bool Shows(GhostPlaybackState state, uint pid, string transformName)
        {
            Transform part = GhostVisualBuilder.FindGhostPartTransform(state.ghost, pid);
            InGameAssert.IsNotNull(part, "the ghost has no part " + pid.ToString(IC));
            return part.GetComponentsInChildren<Renderer>(true).Any(r =>
            {
                bool under = false;
                for (Transform t = r.transform; t != null && t != part; t = t.parent)
                {
                    if (!t.gameObject.activeSelf) return false;
                    under |= t.name == transformName;
                }
                return under;
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Planetary Base module folds out on its event over its own clip, its light follows its own events and neither moves the other")]
        public void EveryModuleFoldsOutAndItsLightFollows()
        {
            foreach (Part prefab in PartsWith(Deploy))
            {
                string what = prefab.partInfo.name;
                double t0 = Planetarium.GetUniversalTime();
                int deployIndex = IndexOf(prefab, Deploy), lightIndex = IndexOf(prefab, LightModule);
                InGameAssert.IsTrue(lightIndex >= 0, what + " has a light");
                Recording rec = ModPartModuleGhostTests.Fixture(
                    prefab, t0, (Deploy, StateField, "False"), (LightModule, StateField, "False"));
                ModPartModuleGhostTests.AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended, 0f, deployIndex);
                ModPartModuleGhostTests.AddEvent(rec, t0 + 150.0, PartEventType.DeployableExtended, 0f, lightIndex);
                ModPartModuleGhostTests.AddEvent(rec, t0 + 200.0, PartEventType.DeployableRetracted, 0f, deployIndex);
                ModPartModuleGhostTests.AddEvent(rec, t0 + 200.0, PartEventType.DeployableRetracted, 0f, lightIndex);
                ModPartModuleGhostTests.WithGhost(rec, state =>
                {
                    DeployableGhostInfo clip = ClipOf(state, PartPid, prefab, Deploy);
                    DeployableGhostInfo light = ClipOf(state, PartPid, prefab, LightModule);
                    InGameAssert.IsTrue(clip.transforms.Count > 0, what + ": the clip moves nothing");
                    ModPartModuleGhostTests.Play(rec, state, t0 + 99.0);
                    InGameAssert.IsTrue(clip.deployFraction < 0.01f && Glow(light, what) < 0.01f, what + " starts folded and dark");
                    ModPartModuleGhostTests.Play(rec, state, t0 + 100.0);
                    ModPartModuleGhostTests.Play(rec, state, t0 + 100.0 + clip.clipLengthSeconds * 0.5);
                    InGameAssert.IsTrue(clip.deployFraction > 0.2f && clip.deployFraction < 0.8f, what + " is on its way out");
                    ModPartModuleGhostTests.Play(rec, state, t0 + 140.0);
                    InGameAssert.IsTrue(clip.deployFraction > 0.99f && Glow(light, what) < 0.01f, what + " is out, still dark");
                    ModPartModuleGhostTests.Play(rec, state, t0 + 150.0);
                    ModPartModuleGhostTests.Play(rec, state, t0 + 190.0);
                    InGameAssert.IsTrue(clip.deployFraction > 0.99f && Glow(light, what) > 0.99f, what + " is out and lit");
                    ModPartModuleGhostTests.Play(rec, state, t0 + 200.0);
                    ModPartModuleGhostTests.Play(rec, state, t0 + 240.0);
                    InGameAssert.IsTrue(clip.deployFraction < 0.01f && Glow(light, what) < 0.01f, what + " is folded and dark again");
                    ParsekLog.Info("TestRunner", string.Format(IC,
                        "PlanetaryBaseParts deploy '{0}': seconds={1:F2} transforms={2} light seconds={3:F2} colors={4}",
                        what, clip.clipLengthSeconds, clip.transforms.Count, light.clipLengthSeconds, light.colors.Count));
                });
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "On a real spawned module the recorder reads the press at once, and a ghost of the opened module stands and glows as the real one does")]
        public IEnumerator ARealModuleIsReadAndItsGhostMatches()
        {
            List<Part> prefabs = PartsWith(Deploy);
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            Vessel active = FlightGlobals.ActiveVessel;
            foreach (Part prefab in prefabs)
            {
                string what = prefab.partInfo.name;
                Vessel real = null;
                try
                {
                    uint pid = GrappleCaptureInGameTest.SpawnSinglePartVessel(
                        what, "parsektest-base-" + what, VesselType.Base, active, 120.0);
                    if (pid == 0) InGameAssert.Skip(what + " could not be spawned");
                    IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, what, v => real = v);
                    while (live.MoveNext()) yield return live.Current;
                    if (real == null) InGameAssert.Skip(what + " never loaded");

                    ModPartModuleEntry deploy = EntryOf(real, Deploy), light = EntryOf(real, LightModule);
                    InGameAssert.AreEqual(ModPartStateRead.Off, deploy.ReadState(), what + " reads folded");
                    string pressed = Press(deploy.module);
                    InGameAssert.AreEqual(ModPartStateRead.On, deploy.ReadState(), what + " reads out at the press " + pressed);
                    for (float end = Time.time + 8f; Time.time < end;) yield return null;
                    InGameAssert.AreEqual(ModPartStateRead.Off, light.ReadState(), what + " is dark");
                    string lit = Press(light.module);
                    InGameAssert.AreEqual(ModPartStateRead.On, light.ReadState(), what + " reads lit at the press " + lit);
                    for (float end = Time.time + 4f; Time.time < end;) yield return null;

                    CompareWithGhost(real, prefab, what);

                    Press(deploy.module);
                    // The light is cleared in its own Update, in no fixed order with the module's.
                    yield return null;
                    yield return null;
                    InGameAssert.AreEqual(ModPartStateRead.Off, deploy.ReadState(), what + " reads folding");
                    InGameAssert.AreEqual(ModPartStateRead.Off, light.ReadState(), what + "'s light goes out with it");
                }
                finally
                {
                    if (real != null && real.state != Vessel.State.DEAD) real.Die();
                }
                yield return null;
            }
        }

        private static ModPartModuleEntry EntryOf(Vessel v, string moduleName)
        {
            ModPartModuleEntry entry = ModPartModulePoll.Cache(v, "TestRunner")?.Find(e => e.row.moduleName == moduleName);
            InGameAssert.IsNotNull(entry, v.vesselName + ": the recorder does not cover " + moduleName);
            return entry;
        }

        /// <summary>Clicks the module's one button in the part's right-click menu.</summary>
        private static string Press(PartModule module)
        {
            foreach (BaseEvent e in module.Events)
            {
                if (!e.active || !e.guiActive) continue;
                e.Invoke();
                return e.name;
            }
            InGameAssert.Fail(module.moduleName + " offers no button in flight");
            return null;
        }

        private static void CompareWithGhost(Vessel real, Part prefab, string what)
        {
            ConfigNode snapshot = FlightRecorder.TryBackupSnapshot(real);
            InGameAssert.IsNotNull(snapshot, what + ": no snapshot");
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = ModPartModuleGhostTests.Fixture(prefab, t0);
            rec.GhostVisualSnapshot = snapshot.CreateCopy();
            rec.VesselSnapshot = snapshot.CreateCopy();
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                DeployableGhostInfo clip = ClipOf(state, real.rootPart.persistentId, prefab, Deploy);
                ModPartModuleGhostTests.Play(rec, state, t0 + 1.0);
                InGameAssert.IsTrue(clip.deployFraction > 0.99f, what + ": the ghost of an open module starts open");
                InGameAssert.IsTrue(
                    Glow(ClipOf(state, real.rootPart.persistentId, prefab, LightModule), what) > 0.99f, what + ": and lit");
                Transform[] live = real.rootPart.GetComponentsInChildren<Transform>(true);
                int compared = 0;
                foreach (DeployableTransformState moved in clip.transforms)
                {
                    Transform ghost = moved.t;
                    List<Transform> same = live.Where(l => l.name == ghost.name).ToList();
                    if (same.Count == 0) continue;
                    InGameAssert.IsTrue(same.Any(l => (l.localPosition - ghost.localPosition).magnitude < 0.02f
                            && Quaternion.Angle(l.localRotation, ghost.localRotation) < 1f
                            && (l.localScale - ghost.localScale).magnitude < 0.02f),
                        $"{what}: '{ghost.name}' of the ghost stands at {ghost.localPosition.ToString("F3")}, " +
                        $"of the real module at {same[0].localPosition.ToString("F3")}");
                    compared++;
                }
                InGameAssert.IsTrue(compared > 0, what + ": nothing to compare");
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "PlanetaryBaseParts real '{0}': {1} of {2} moving transforms match the real module",
                    what, compared, clip.transforms.Count));
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A garage part shows only the model picked in the editor, and its cover only when it was left on")]
        public void AGaragePartShowsTheModelItWasBuiltWith()
        {
            foreach (Part prefab in PartsWith(GhostAttachedMeshes.ModelSwitchModuleName))
            {
                string[] models = ConfiguredNames(prefab, GhostAttachedMeshes.ModelSwitchModuleName);
                InGameAssert.IsTrue(models.Length > 1, prefab.partInfo.name + " has models to switch");
                for (int chosen = 0; chosen < models.Length; chosen++)
                    CheckShown(prefab, GhostAttachedMeshes.ModelSwitchModuleName, "numModel",
                        chosen.ToString(IC), models, t => t == chosen);
            }
            foreach (Part prefab in PartsWith(GhostAttachedMeshes.MeshToggleModuleName))
            {
                string[] meshes = ConfiguredNames(prefab, GhostAttachedMeshes.MeshToggleModuleName);
                CheckShown(prefab, GhostAttachedMeshes.MeshToggleModuleName, "transformsVisible", "True", meshes, _ => true);
                CheckShown(prefab, GhostAttachedMeshes.MeshToggleModuleName, "transformsVisible", "False", meshes, _ => false);
            }
        }

        private static string[] ConfiguredNames(Part prefab, string moduleName)
            => GhostAttachedMeshes.SplitNames(prefab.partInfo.partConfig.GetNodes("MODULE")
                .First(m => m.GetValue("name") == moduleName).GetValue("transformNames"), ',');

        private static void CheckShown(
            Part prefab, string module, string field, string value, string[] names, Func<int, bool> expected)
        {
            Recording rec = ModPartModuleGhostTests.Fixture(
                prefab, Planetarium.GetUniversalTime(), (module, field, value));
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                for (int i = 0; i < names.Length; i++)
                    InGameAssert.AreEqual(expected(i), Shows(state, PartPid, names[i]),
                        $"{prefab.partInfo.name} {field}={value}: '{names[i]}'");
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A corridor shows an arm only where a part is attached, and all of them once that part has left")]
        public void ACorridorGrowsAnArmAtItsNeighbour()
        {
            const string corridor = "KKAOSS.corridor.4", neighbour = "KKAOSS.corridor.6";
            Part prefab = PartsWith(GhostAttachedMeshes.ModuleName).Find(p => p.partInfo.name == corridor);
            InGameAssert.IsNotNull(prefab, corridor + " is not loaded");
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = ModPartModuleGhostTests.Fixture(prefab, t0);
            ConfigNode snapshot = rec.GhostVisualSnapshot;
            ConfigNode first = snapshot.GetNode("PART");
            first.AddValue("parent", "0");
            foreach (string row in new[] { "top, 1", "bottom, -1", "left, -1", "right, -1" }) first.AddValue("attN", row);
            ConfigNode second = snapshot.AddNode("PART");
            second.AddValue("name", neighbour);
            second.AddValue("persistentId", NeighbourPid.ToString(IC));
            second.AddValue("parent", "0");
            second.AddValue("attN", "bottom, 0");
            rec.PartEvents.Add(new PartEvent
            {
                ut = t0 + 100.0, partPersistentId = NeighbourPid, eventType = PartEventType.Decoupled, partName = neighbour,
            });
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                state.partTree = GhostVisualBuilder.BuildPartSubtreeMap(snapshot);
                state.SetDecoupleSnapshot(snapshot);
                state.logicalPartIds = GhostVisualBuilder.BuildSnapshotPartIdSet(snapshot);
                GhostPlaybackLogic.RefreshCompoundPartVisibility(state);
                string Arms() => string.Join(",", new[] { "Top", "Bottom", "Left", "Right" }
                    .Where(arm => Shows(state, PartPid, arm)));
                InGameAssert.AreEqual("Top", Arms(), "one arm, at the neighbour");
                ModPartModuleGhostTests.Play(rec, state, t0 + 50.0);
                InGameAssert.AreEqual("Top", Arms(), "still one");
                ModPartModuleGhostTests.Play(rec, state, t0 + 101.0);
                InGameAssert.AreEqual("Top,Bottom,Left,Right", Arms(), "a corridor that stands alone shows every arm");
            });
        }

        private static float ClipSeconds(Part prefab, int moduleIndex)
        {
            string clip = ((ModuleAnimateGeneric)prefab.Modules[moduleIndex]).animationName;
            return prefab.GetComponentsInChildren<Animation>(true).First(a => a[clip] != null)[clip].length;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The garage side wall's two doors move on their own events: the bay's events open the door the bay names, the deploy events the other")]
        public void TheGarageSideWallMovesBothDoors()
        {
            const string wall = "KKAOSS.garage.side.g.2";
            Part prefab = PartsWith("ModuleCargoBay").Find(p => p.partInfo.name == wall);
            if (prefab == null) InGameAssert.Skip(wall + " is not loaded");
            InGameAssert.IsFalse(FlightRecorder.SkipsStandaloneAnimateGeneric(prefab, out int bayIndex), "the recorder reads the second door");
            int otherIndex = Enumerable.Range(0, prefab.Modules.Count)
                .First(m => m != bayIndex && prefab.Modules[m] is ModuleAnimateGeneric);
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = ModPartModuleGhostTests.Fixture(prefab, t0);
            ModPartModuleGhostTests.AddEvent(rec, t0 + 100.0, PartEventType.CargoBayOpened);
            ModPartModuleGhostTests.AddEvent(rec, t0 + 200.0, PartEventType.DeployableExtended, 0f, otherIndex);
            ModPartModuleGhostTests.AddEvent(rec, t0 + 300.0, PartEventType.CargoBayClosed);
            float[] firstBuild = null;
            for (int build = 0; build < 2; build++) ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                DeployableGhostInfo bay = GhostPlaybackLogic.FindDeployableClip(state, PartPid, bayIndex);
                DeployableGhostInfo other = GhostPlaybackLogic.FindDeployableClip(state, PartPid, otherIndex);
                InGameAssert.IsTrue(bay != null && other != null && bay != other, wall + ": the ghost has both doors");
                InGameAssert.IsTrue(bay.transforms.Count > 0 && other.transforms.Count > 0, wall + ": both doors move something");
                // Each door's clip length: the second build reads the sampled clips from the caches.
                float[] seconds = { bay.clipLengthSeconds, (float)bay.extendMotionSeconds, other.clipLengthSeconds };
                firstBuild = firstBuild ?? seconds;
                InGameAssert.IsTrue(seconds.SequenceEqual(firstBuild), wall + ": a later ghost's doors keep their speed");
                InGameAssert.IsTrue(Math.Abs(seconds[0] - ClipSeconds(prefab, bayIndex)) < 0.01f
                    && Math.Abs(seconds[2] - ClipSeconds(prefab, otherIndex)) < 0.01f, wall + ": each door has its own clip's length");
                void At(double after, float bayAt, float otherAt)
                {
                    ModPartModuleGhostTests.Play(rec, state, t0 + after);
                    InGameAssert.IsTrue(Math.Abs(bay.deployFraction - bayAt) < 0.01f
                            && Math.Abs(other.deployFraction - otherAt) < 0.01f,
                        string.Format(IC, "{0} at +{1:F0}: bay door {2:F2} (want {3:F0}), other door {4:F2} (want {5:F0})",
                            wall, after, bay.deployFraction, bayAt, other.deployFraction, otherAt));
                }
                At(1.0, 0f, 0f);
                At(150.0, 1f, 0f);
                At(250.0, 1f, 1f);
                At(350.0, 0f, 1f);
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "PlanetaryBaseParts doors '{0}': bay midx={1} transforms={2}, other midx={3} transforms={4}",
                    wall, bayIndex, bay.transforms.Count, otherIndex, other.transforms.Count));
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A crossing closes the corners between unused arms with wall pieces and opens them where a part is attached")]
        public void ACrossingClosesItsUnusedCorners()
        {
            const string crossing = "KKAOSS.CrossSection.g";
            Part prefab = PartsWith(GhostAttachedMeshes.ModuleName).Find(p => p.partInfo.name == crossing);
            InGameAssert.IsNotNull(prefab, crossing + " is not loaded");
            Recording rec = ModPartModuleGhostTests.Fixture(prefab, Planetarium.GetUniversalTime());
            ConfigNode part = rec.GhostVisualSnapshot.GetNode("PART");
            foreach (string row in new[] { "top, 1", "bottom, -1", "left, -1", "right, -1", "front, -1" })
                part.AddValue("attN", row);
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                List<AttachedMeshGhostInfo> infos = state.synthesizedMotionInfos?.attachedMeshes;
                InGameAssert.IsTrue(infos != null && infos.Count == 1, "the crossing is bound");
                InGameAssert.AreEqual(5, infos[0].connectors.Count, "five arms");
                InGameAssert.AreEqual(4, infos[0].fillers.Count, "four corners");
                InGameAssert.IsTrue(infos[0].connectors.Concat(infos[0].fillers).All(g => g.transforms.Count > 0),
                    "every named transform is on the model");
                foreach (string corner in new[] { "Base_Bottom_Left", "Base_Bottom_Right" })
                    InGameAssert.IsTrue(Shows(state, PartPid, corner), corner + " is closed");
                foreach (string corner in new[] { "Base_Top_Left", "Base_Top_Right" })
                    InGameAssert.IsFalse(Shows(state, PartPid, corner), corner + " is open towards the neighbour");
            });
        }
    }
}
