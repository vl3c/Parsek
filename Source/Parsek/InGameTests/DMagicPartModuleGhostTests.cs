using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Ghost visuals of the DMagic Orbital Science parts (the DMagic rows of ModPartModuleTable),
    /// built like <see cref="ModPartModuleGhostTests"/> builds the other mods'. Every cell skips
    /// when the mod is not installed.
    /// </summary>
    public class DMagicPartModuleGhostTests
    {
        private const string Category = "DMagicPartModules";
        private const uint PartPid = ModPartModuleGhostTests.PartPid;
        private const string SkipReason = "no loaded part carries a DMagic Orbital Science module";

        /// <summary>Every loaded part whose deploy is a DMagic row, with the module that owns it.</summary>
        private static List<(Part prefab, PartModule module, ModPartModuleRow row)> DeployingParts()
        {
            var found = new List<(Part, PartModule, ModPartModuleRow)>();
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                Part prefab = ap?.partPrefab;
                if (prefab?.Modules == null) continue;
                List<string> names = ModPartModulePoll.ModuleNames(prefab);
                bool stockDeploy = FlightRecorder.HasDedicatedAnimateHandler(prefab);
                for (int m = 0; m < names.Count; m++)
                    if (ModPartModuleTable.TryGetOwningRow(
                            names, m, ModPartStateFamily.Deploy, stockDeploy, out ModPartModuleRow row)
                        && row.startMarked && !row.ownClip)
                        found.Add((prefab, prefab.Modules[m], row));
            }
            if (found.Count == 0) InGameAssert.Skip(SkipReason);
            return found;
        }

        private static List<ModClipGhostInfo> ClipsOf(GhostPlaybackState state)
            => state.synthesizedMotionInfos?.modClips ?? new List<ModClipGhostInfo>();

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every DMagic part with a deploy clip opens on its event over the clip's own length and folds again")]
        public void EveryDeployingPartOpensAndFolds()
        {
            int opened = 0;
            foreach (var (prefab, module, row) in DeployingParts())
            {
                // A one-way clip never deploys: OneShotClipsPlayOnceAndHold covers it.
                if (ModPartModulePoll.IsOneWay(row, module)) continue;
                string what = prefab.partInfo.name;
                // A Universal Storage part loads without that mod, but the bay model that carries
                // its clip does not: the real part cannot move either.
                string clipName = ModPartMember.ReadText(module, row.clipField);
                if (prefab.FindModelAnimators(clipName).Length == 0)
                {
                    ParsekLog.Info("TestRunner",
                        $"DMagicPartModules deploy '{what}': not tested, its models carry no clip '{clipName}'");
                    continue;
                }
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = ModPartModuleGhostTests.Fixture(prefab, t0, (row.moduleName, row.stateField, "False"));
                ModPartModuleGhostTests.AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended);
                ModPartModuleGhostTests.AddEvent(rec, t0 + 300.0, PartEventType.DeployableRetracted);
                ModPartModuleGhostTests.WithGhost(rec, state =>
                {
                    DeployableGhostInfo clip = ModPartModuleGhostTests.ClipOf(state, what);
                    ModPartModuleGhostTests.Play(rec, state, t0 + 99.0);
                    InGameAssert.IsTrue(clip.deployFraction < 0.01f, what + " is folded until its event");
                    double half = clip.clipLengthSeconds * 0.5;
                    ModPartModuleGhostTests.Play(rec, state, t0 + 100.0);
                    ModPartModuleGhostTests.Play(rec, state, t0 + 100.0 + half);
                    InGameAssert.IsTrue(clip.deployFraction > 0.2f && clip.deployFraction < 0.8f,
                        what + " is on its way half a clip after the press");
                    ModPartModuleGhostTests.Play(rec, state, t0 + 200.0);
                    InGameAssert.IsTrue(clip.deployFraction > 0.99f, what + " is open after its clip");
                    ModPartModuleGhostTests.Play(rec, state, t0 + 300.0);
                    ModPartModuleGhostTests.Play(rec, state, t0 + 400.0);
                    InGameAssert.IsTrue(clip.deployFraction < 0.01f, what + " is folded again");
                    ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                        "DMagicPartModules deploy '{0}': seconds={1:F2} transforms={2} colors={3}",
                        what, clip.clipLengthSeconds, clip.transforms.Count, clip.colors?.Count ?? 0));
                });
                opened++;
            }
            InGameAssert.IsTrue(opened >= 10, "the mod has more than ten deploying parts, tested " + opened);
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A DMagic clip that never sets a deployed state (drill, laser, neutron source) plays once and holds its last pose")]
        public void OneShotClipsPlayOnceAndHold()
        {
            int played = 0;
            foreach (var (prefab, _, row) in DeployingParts())
            {
                string what = prefab.partInfo.name;
                for (int c = 0; row.clips != null && c < row.clips.Length; c++)
                {
                    if (row.clips[c].kind != ModClipKind.PlayOnce) continue;
                    int slot = c;
                    double t0 = Planetarium.GetUniversalTime();
                    Recording rec = ModPartModuleGhostTests.Fixture(prefab, t0, (row.moduleName, row.stateField, "False"));
                    ModPartModuleGhostTests.AddEvent(
                        rec, t0 + 100.0, PartEventType.ModuleClipPlayed, ModClipEvents.PlayedOnce, slot);
                    ModPartModuleGhostTests.WithGhost(rec, state =>
                    {
                        // A slot the part names no clip for builds nothing.
                        ModClipGhostInfo clip = ClipsOf(state).Find(i => i.partPersistentId == PartPid && i.slot == slot);
                        if (clip == null) return;
                        ModPartModuleGhostTests.Play(rec, state, t0 + 99.0);
                        InGameAssert.IsTrue(clip.writtenPosition == 0.0, what + ": nothing moves before the clip");
                        ModPartModuleGhostTests.Play(rec, state, t0 + 100.0 + clip.seconds * 0.5);
                        InGameAssert.IsTrue(Math.Abs(clip.writtenPosition - 0.5) < 0.05, what + ": half way through the clip");
                        ModPartModuleGhostTests.Play(rec, state, t0 + 100.0 + clip.seconds + 5.0);
                        InGameAssert.IsTrue(clip.writtenPosition == 1.0, what + ": holds the clip's end");
                        played++;
                        ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                            "DMagicPartModules one-shot '{0}': slot={1} seconds={2:F2} transforms={3} colors={4}",
                            what, slot, clip.seconds, clip.transforms.Count, clip.colors.Count));
                    });
                }
            }
            InGameAssert.IsTrue(played >= 4, "the drill, laser, neutron and X-ray parts play one, tested " + played);
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A signals dish hides its folded-away objects while stowed and shows them when it opens")]
        public void SignalsDishShowsItsObjectsWhenItOpens()
        {
            Part prefab = ModPartModuleGhostTests.FindPrefab(ModPartModuleTable.SigintModuleName);
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = ModPartModuleGhostTests.Fixture(
                prefab, t0, (ModPartModuleTable.SigintModuleName, "IsDeployed", "False"));
            ModPartModuleGhostTests.AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended);
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                DeployableGhostInfo clip = ModPartModuleGhostTests.ClipOf(state, prefab.partInfo.name);
                InGameAssert.IsTrue(clip.stowedObjects != null && clip.stowedObjects.Count > 0,
                    prefab.partInfo.name + " hides nothing while stowed");
                InGameAssert.IsFalse(clip.stowedObjects[0].gameObject.activeSelf, "hidden while stowed");
                ModPartModuleGhostTests.Play(rec, state, t0 + 101.0);
                InGameAssert.IsTrue(clip.stowedObjects[0].gameObject.activeSelf, "shown once it opens");
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The anomaly scanner's dish turns between its spin events and its camera swings out on its clip event")]
        public void AnomalyScannerTurnsAndSwingsItsCamera()
        {
            const string module = "DMAnomalyScanner";
            const int cameraSlot = 3;
            Part prefab = ModPartModuleGhostTests.FindPrefab(module);
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = ModPartModuleGhostTests.Fixture(prefab, t0, (module, "IsDeployed", "True"));
            ModPartModuleGhostTests.AddEvent(rec, t0 + 10.0, PartEventType.ModuleSpinStarted, 1f);
            ModPartModuleGhostTests.AddEvent(rec, t0 + 60.0, PartEventType.ModuleClipPlayed, 1f, cameraSlot);
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                List<ModSpinGhostInfo> spins = state.synthesizedMotionInfos?.modSpins;
                InGameAssert.IsTrue(spins != null && spins.Count == 1 && spins[0].bodies.Count == 1, "the dish turns");
                ModClipGhostInfo camera = ClipsOf(state).Find(i => i.slot == cameraSlot);
                InGameAssert.IsNotNull(camera, "the camera has a clip");
                ModPartModuleGhostTests.Play(rec, state, t0 + 50.0);
                Quaternion turning = spins[0].bodies[0].t.localRotation;
                InGameAssert.IsTrue(camera.writtenPosition == 0.0, "the camera is in before its event");
                ModPartModuleGhostTests.Play(rec, state, t0 + 51.0);
                InGameAssert.IsTrue(Quaternion.Angle(turning, spins[0].bodies[0].t.localRotation) > 5f, "it turns");
                ModPartModuleGhostTests.Play(rec, state, t0 + 120.0);
                InGameAssert.IsTrue(camera.writtenPosition == 1.0, "the camera is out after its event");
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The bathymetry scanner's red and blue lamps light on the recorded light event and go dark again")]
        public void BathymetryLampsFollowTheLightEvents()
        {
            Part prefab = ModPartModuleGhostTests.FindPrefab(ModPartModuleTable.BathymetryModuleName);
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = ModPartModuleGhostTests.Fixture(
                prefab, t0, (ModPartModuleTable.BathymetryModuleName, "lightsOn", "False"));
            ModPartModuleGhostTests.AddEvent(rec, t0 + 10.0, PartEventType.LightOn);
            ModPartModuleGhostTests.AddEvent(rec, t0 + 20.0, PartEventType.LightOff);
            ModPartModuleGhostTests.WithGhost(rec, state =>
            {
                List<ColorChangerGhostInfo> glows = null;
                state.colorChangerInfos?.TryGetValue(PartPid, out glows);
                InGameAssert.IsTrue(glows != null && glows.Count > 0 && glows[0].materials.Count == 2, "two lamp glows");
                Material red = glows[0].materials[0].material;
                float Glow() => red.GetColor(glows[0].shaderProperty).maxColorComponent;
                InGameAssert.IsTrue(Glow() < 0.01f, "dark before the event");
                ModPartModuleGhostTests.Play(rec, state, t0 + 11.0);
                InGameAssert.IsTrue(Glow() > 0.1f, "lit after it");
                ModPartModuleGhostTests.Play(rec, state, t0 + 21.0);
                InGameAssert.IsTrue(Glow() < 0.01f, "dark again");
            });
        }
    }
}
