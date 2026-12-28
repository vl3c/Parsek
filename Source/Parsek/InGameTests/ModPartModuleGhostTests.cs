using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Ghost visuals of the mod part modules Parsek supports by name (ModPartModuleTable), built
    /// through the real ghost pipeline from a one-part snapshot. Each cell takes the first loaded
    /// part that carries its module and skips when the mod is not installed.
    /// </summary>
    public class ModPartModuleGhostTests
    {
        private const string Category = "ModPartModules";
        internal const uint PartPid = 100000u;

        internal static Part FindPrefab(string moduleName, string alsoCarries = null)
        {
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                Part prefab = ap?.partPrefab;
                if (prefab?.Modules == null) continue;
                List<string> names = ModPartModulePoll.ModuleNames(prefab);
                if (names.Contains(moduleName) && (alsoCarries == null || names.Contains(alsoCarries)))
                    return prefab;
            }
            InGameAssert.Skip("no loaded part carries " + moduleName);
            return null;
        }

        internal static Recording Fixture(Part prefab, double t0, params (string module, string key, string value)[] state)
            => Fixture(prefab.partInfo.name, t0, state);

        internal static Recording Fixture(string partName, double t0, params (string module, string key, string value)[] state)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", "parsektest-mod-part");
            ConfigNode part = snapshot.AddNode("PART");
            part.AddValue("name", partName);
            part.AddValue("persistentId", PartPid.ToString(CultureInfo.InvariantCulture));
            foreach (var group in state)
            {
                ConfigNode module = null;
                foreach (ConfigNode m in part.GetNodes("MODULE"))
                    if (m.GetValue("name") == group.module) module = m;
                if (module == null)
                {
                    module = part.AddNode("MODULE");
                    module.AddValue("name", group.module);
                }
                module.AddValue(group.key, group.value);
            }
            return new Recording
            {
                RecordingId = "parsektest-mod-part-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                VesselName = "parsektest-mod-part",
                VesselPersistentId = PartPid,
                ExplicitStartUT = t0,
                ExplicitEndUT = t0 + 500.0,
                GhostVisualSnapshot = snapshot.CreateCopy(),
                VesselSnapshot = snapshot.CreateCopy(),
            };
        }

        internal static void AddEvent(Recording rec, double ut, PartEventType type, float value = 0f, int midx = 0)
            => rec.PartEvents.Add(new PartEvent
            {
                ut = ut, partPersistentId = PartPid, eventType = type, partName = rec.VesselName,
                value = value, moduleIndex = midx,
            });

        internal static void WithGhost(Recording rec, Action<GhostPlaybackState> check)
        {
            GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(rec, "ParsekTest_ModPart");
            InGameAssert.IsNotNull(build?.root, "no ghost built");
            try
            {
                var state = new GhostPlaybackState { ghost = build.root, vesselName = rec.VesselName };
                GhostPlaybackLogic.PopulateGhostInfoDictionaries(state, build);
                check(state);
            }
            finally
            {
                UnityEngine.Object.Destroy(build.root);
            }
        }

        internal static DeployableGhostInfo ClipOf(GhostPlaybackState state, string what)
        {
            DeployableGhostInfo info = null;
            state.deployableInfos?.TryGetValue(PartPid, out info);
            InGameAssert.IsNotNull(info, what + ": the ghost has no clip");
            InGameAssert.IsTrue(info.transforms.Count > 0, what + ": the clip moves nothing");
            return info;
        }

        /// <summary>The size of the drawn meshes, which an inflatable or a folding panel grows by deploying.</summary>
        private static float DrawnSize(GhostPlaybackState state)
        {
            Bounds? all = null;
            foreach (Renderer r in state.ghost.GetComponentsInChildren<Renderer>(false))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                Bounds drawn = r is SkinnedMeshRenderer skinned ? SkinnedBounds(skinned) : r.bounds;
                if (all == null) all = drawn;
                Bounds b = all.Value;
                b.Encapsulate(drawn);
                all = b;
            }
            return all.HasValue ? all.Value.size.magnitude : 0f;
        }

        /// <summary>The bounds of the mesh as its bones pose it now; the renderer's own bounds are the
        /// bind pose's and do not grow with a scaled bone.</summary>
        private static Bounds SkinnedBounds(SkinnedMeshRenderer skinned)
        {
            var baked = new Mesh();
            skinned.BakeMesh(baked);
            // The baked mesh carries the transform's scale already.
            Matrix4x4 toWorld = Matrix4x4.TRS(skinned.transform.position, skinned.transform.rotation, Vector3.one);
            Vector3[] vertices = baked.vertices;
            Bounds bounds = vertices.Length > 0
                ? new Bounds(toWorld.MultiplyPoint3x4(vertices[0]), Vector3.zero) : skinned.bounds;
            for (int i = 1; i < vertices.Length; i++) bounds.Encapsulate(toWorld.MultiplyPoint3x4(vertices[i]));
            UnityEngine.Object.Destroy(baked);
            return bounds;
        }

        internal static void Play(Recording rec, GhostPlaybackState state, double ut)
        {
            GhostPlaybackLogic.ApplyPartEvents(-1, rec, ut, state);
            GhostPlaybackLogic.UpdateActiveDeployables(state, ut);
            GhostPlaybackLogic.UpdateSynthesizedMotion(state, ut);
        }

        private static void DeployGrowsTheGhost(string moduleName, string stateKey, string stowed)
        {
            Part prefab = FindPrefab(moduleName);
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = Fixture(prefab, t0, (moduleName, stateKey, stowed));
            AddEvent(rec, t0 + 200.0, PartEventType.DeployableExtended);
            WithGhost(rec, state =>
            {
                ClipOf(state, prefab.partInfo.name);
                float before = DrawnSize(state);
                Play(rec, state, t0 + 201.0);
                float after = DrawnSize(state);
                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "ModPartModules deploy '{0}': stowed={1:F3} deployed={2:F3}", prefab.partInfo.name, before, after));
                InGameAssert.IsTrue(after > before * 1.02f,
                    prefab.partInfo.name + " must be larger deployed than stowed: the clip runs the wrong way");
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A Station Parts inflatable habitat is small when stowed and inflates on its event")]
        public void HabitatInflatesOnItsEvent()
            => DeployGrowsTheGhost(ModPartModuleTable.HabitatModuleName, "Deployed", "False");

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A Near Future curved solar panel unfolds on its event")]
        public void CurvedPanelUnfoldsOnItsEvent()
            => DeployGrowsTheGhost(ModPartModuleTable.CurvedSolarPanelModuleName, "SavedState", "RETRACTED");

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A Station Parts centrifuge turns between its start and stop events, ring against counterweight")]
        public void CentrifugeTurnsBetweenItsEvents()
        {
            Part prefab = FindPrefab(ModPartModuleTable.CentrifugeModuleName);
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = Fixture(prefab, t0,
                (ModPartModuleTable.CentrifugeModuleName, "Deployed", "True"),
                (ModPartModuleTable.CentrifugeModuleName, "Rotating", "False"));
            AddEvent(rec, t0 + 10.0, PartEventType.ModuleSpinStarted, 1f);
            AddEvent(rec, t0 + 200.0, PartEventType.ModuleSpinStopped, 1f);
            WithGhost(rec, state =>
            {
                List<ModSpinGhostInfo> spins = state.synthesizedMotionInfos?.modSpins;
                InGameAssert.IsTrue(spins != null && spins.Count == 1, prefab.partInfo.name + " has no spin");
                InGameAssert.AreEqual(2, spins[0].bodies.Count, "ring and counterweight");
                Transform ring = spins[0].bodies[0].t;

                Quaternion rest = ring.localRotation;
                Play(rec, state, t0 + 5.0);
                InGameAssert.IsTrue(Quaternion.Angle(rest, ring.localRotation) < 0.1f, "it stands before its start");
                Play(rec, state, t0 + 100.0);
                Quaternion turning = ring.localRotation;
                Play(rec, state, t0 + 101.0);
                InGameAssert.IsTrue(Quaternion.Angle(turning, ring.localRotation) > 5f, "it turns");
                Play(rec, state, t0 + 400.0);
                Quaternion stopped = ring.localRotation;
                Play(rec, state, t0 + 401.0);
                InGameAssert.IsTrue(Quaternion.Angle(stopped, ring.localRotation) < 0.1f, "it stands after its stop");
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A radiator SystemHeat patches glows on its recorded heat and is dark when cold")]
        public void SystemHeatRadiatorGlows()
        {
            Part prefab = FindPrefab(
                ModPartModuleTable.SystemHeatColorAnimatorModuleName, ModPartModuleTable.SystemHeatRadiatorModuleName);
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = Fixture(prefab, t0);
            AddEvent(rec, t0 + 10.0, PartEventType.ThermalAnimationHot, 1f);
            AddEvent(rec, t0 + 20.0, PartEventType.ThermalAnimationCold);
            WithGhost(rec, state =>
            {
                HeatGhostInfo heat = null;
                state.heatInfos?.TryGetValue(PartPid, out heat);
                InGameAssert.IsTrue(heat?.materialStates != null && heat.materialStates.Count > 0,
                    prefab.partInfo.name + " has no glow material");
                HeatMaterialState m = heat.materialStates[0];
                Play(rec, state, t0 + 11.0);
                InGameAssert.IsTrue(m.material.GetColor(m.emissiveProperty).maxColorComponent > 0.1f, "it glows hot");
                Play(rec, state, t0 + 21.0);
                InGameAssert.IsTrue(m.material.GetColor(m.emissiveProperty).maxColorComponent < 0.01f, "it is dark cold");
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A Near Future engine shroud opens on the ignition and closes on the shutdown")]
        public void EngineShroudFollowsTheEngine()
        {
            Part prefab = FindPrefab("ModuleDeployableEngine");
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = Fixture(prefab, t0);
            AddEvent(rec, t0 + 10.0, PartEventType.EngineIgnited, 1f);
            AddEvent(rec, t0 + 200.0, PartEventType.EngineShutdown);
            WithGhost(rec, state =>
            {
                DeployableGhostInfo clip = ClipOf(state, prefab.partInfo.name);
                InGameAssert.IsTrue(clip.deployFraction < 0.01f, "closed before the ignition");
                Play(rec, state, t0 + 190.0);
                InGameAssert.IsTrue(clip.deployFraction > 0.99f, "open while the engine runs");
                Play(rec, state, t0 + 400.0);
                InGameAssert.IsTrue(clip.deployFraction < 0.01f, "closed after the shutdown");
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A Near Future propeller turns with its engine and swaps its blades for the blurred disc from 30 percent")]
        public void PropellerTurnsAndBlurs()
        {
            Part prefab = FindPrefab(ModPartModuleTable.PropSpinnerModuleName);
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = Fixture(prefab, t0);
            AddEvent(rec, t0 + 10.0, PartEventType.EngineIgnited, 0.1f);
            AddEvent(rec, t0 + 20.0, PartEventType.EngineThrottle, 0.8f);
            WithGhost(rec, state =>
            {
                List<ModSpinGhostInfo> spins = state.synthesizedMotionInfos?.modSpins;
                InGameAssert.IsTrue(spins != null && spins.Count > 0, prefab.partInfo.name + " has no propeller");
                InGameAssert.IsTrue(spins[0].bodies.Count == 2, "the rotor and its blurred disc turn");
                InGameAssert.IsFalse(spins[0].blurredBlades[0].gameObject.activeSelf, "no blur before the start");
                Play(rec, state, t0 + 15.0);
                InGameAssert.IsTrue(spins[0].spinning && !spins[0].blurred, "slow: turning, blades shown");
                Play(rec, state, t0 + 25.0);
                InGameAssert.IsTrue(spins[0].blurredBlades[0].gameObject.activeSelf, "fast: the blurred disc shows");
                InGameAssert.IsTrue(spins[0].standardBlades != null, "the module's blade list resolves");
                foreach (Transform blade in spins[0].standardBlades)
                    InGameAssert.IsFalse(blade.gameObject.activeSelf, "fast: " + blade.name + " hides");
            });

            float plain = PropRate(Fixture(prefab, t0, (ModPartModuleTable.PropSpinnerModuleName, "mirrorRotation", "False")));
            float mirrored = PropRate(Fixture(prefab, t0, (ModPartModuleTable.PropSpinnerModuleName, "mirrorRotation", "True")));
            InGameAssert.IsTrue(plain != 0f && mirrored == -plain, "a mirrored propeller turns the other way");
        }

        private static float PropRate(Recording rec)
        {
            float rate = 0f;
            WithGhost(rec, state => rate = state.synthesizedMotionInfos.modSpins[0].bodies[0].degreesPerSecond);
            return rate;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A Station Parts adjustable base stands on its legs as far out as its save says")]
        public void AdjustableLegsStandAsSaved()
        {
            Part prefab = FindPrefab(ModPartModuleTable.AdjustableLegModuleName);
            double t0 = Planetarium.GetUniversalTime();
            string footName = null;
            foreach (PartModule module in prefab.Modules)
                if (footName == null && module.moduleName == ModPartModuleTable.AdjustableLegModuleName)
                    footName = ModPartMember.ReadText(module, "FootTransformName");
            float Size(string extension)
            {
                float size = 0f;
                WithGhost(Fixture(prefab, t0, (ModPartModuleTable.AdjustableLegModuleName, "LegExtension", extension)),
                    state =>
                    {
                        size = DrawnSize(state);
                        Transform part = state.ghost.transform.GetChild(0);
                        Transform foot = GhostVisualBuilder.FindTransformRecursive(state.ghost.transform, footName);
                        InGameAssert.IsNotNull(foot, "no foot '" + footName + "' on the ghost");
                        Vector3 outwards = Vector3.ProjectOnPlane(foot.position - part.position, part.up);
                        InGameAssert.IsTrue(Vector3.Angle(foot.forward, part.up) < 1f
                            && Vector3.Angle(foot.up, outwards) < 1f, footName + " must face up and outwards");
                    });
                return size;
            }
            float up = Size("0"), down = Size("100");
            ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                "ModPartModules legs '{0}': retracted={1:F3} extended={2:F3}", prefab.partInfo.name, up, down));
            InGameAssert.IsTrue(down > up + 0.05f, prefab.partInfo.name + " must be larger with a leg out");
        }

        /// <summary>The two first moving clips of the first loaded part with several deploy modules.</summary>
        private static Part FindTwoClipPrefab(double t0, out int first, out int second)
        {
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                Part prefab = ap?.partPrefab;
                if (prefab?.partInfo == null || GhostVisualBuilder.CollectSeveralDeployModules(prefab) == null) continue;
                var moving = new List<int>();
                WithGhost(Fixture(prefab, t0), state =>
                {
                    DeployableGhostInfo info = null;
                    state.deployableInfos?.TryGetValue(PartPid, out info);
                    for (int i = 0; info?.clips != null && i < info.clips.Count; i++)
                        if (OwnPoses(info.clips[i]).Count > 0) moving.Add(info.clips[i].moduleIndex);
                });
                if (moving.Count < 2) continue;
                first = moving[0];
                second = moving[1];
                return prefab;
            }
            first = second = -1;
            InGameAssert.Skip("no loaded part has two deploy modules that move separate transforms");
            return null;
        }

        /// <summary>The poses of the transforms only this clip moves.</summary>
        private static List<(Vector3 pos, Quaternion rot, Vector3 scale)> OwnPoses(DeployableGhostInfo clip)
        {
            var poses = new List<(Vector3, Quaternion, Vector3)>();
            for (int i = 0; i < clip.transforms.Count; i++)
                if (clip.sharedTransforms == null || !clip.sharedTransforms[i])
                    poses.Add((clip.transforms[i].t.localPosition, clip.transforms[i].t.localRotation,
                        clip.transforms[i].t.localScale));
            return poses;
        }

        private static bool Moved(List<(Vector3 pos, Quaternion rot, Vector3 scale)> a, DeployableGhostInfo clip)
        {
            List<(Vector3 pos, Quaternion rot, Vector3 scale)> b = OwnPoses(clip);
            for (int i = 0; i < a.Count; i++)
                if ((a[i].pos - b[i].pos).sqrMagnitude > 1e-8f || Quaternion.Angle(a[i].rot, b[i].rot) > 0.05f
                    || (a[i].scale - b[i].scale).sqrMagnitude > 1e-8f) return true;
            return false;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "On a part with two animation modules each module's event moves its own clip and leaves the other")]
        public void EachModuleMovesItsOwnClip()
        {
            double t0 = Planetarium.GetUniversalTime();
            Part prefab = FindTwoClipPrefab(t0, out int first, out int second);
            string name = prefab.partInfo.name;
            Recording rec = Fixture(prefab, t0);
            AddEvent(rec, t0 + 200.0, PartEventType.DeployableExtended, midx: second);
            AddEvent(rec, t0 + 300.0, PartEventType.DeployableExtended, midx: first);
            AddEvent(rec, t0 + 400.0, PartEventType.DeployableRetracted, midx: second);
            WithGhost(rec, state =>
            {
                DeployableGhostInfo a = GhostPlaybackLogic.FindDeployableClip(state, PartPid, first);
                DeployableGhostInfo b = GhostPlaybackLogic.FindDeployableClip(state, PartPid, second);
                ParsekLog.Info("TestRunner",
                    $"ModPartModules two clips '{name}': midx={first} and midx={second}");
                List<(Vector3, Quaternion, Vector3)> stowedA = OwnPoses(a), stowedB = OwnPoses(b);
                InGameAssert.IsTrue(a.deployFraction < 0.01f && b.deployFraction < 0.01f, name + ": both start stowed");

                Play(rec, state, t0 + 220.0);
                InGameAssert.IsTrue(b.deployFraction > 0.99f && Moved(stowedB, b), name + ": the second module's clip moves on its event");
                InGameAssert.IsTrue(a.deployFraction < 0.01f && !Moved(stowedA, a), name + ": the first module's clip stays");

                Play(rec, state, t0 + 320.0);
                InGameAssert.IsTrue(a.deployFraction > 0.99f && Moved(stowedA, a), name + ": the first module's clip moves on its event");
                InGameAssert.IsTrue(b.deployFraction > 0.99f, name + ": the second module's clip stays deployed");

                Play(rec, state, t0 + 420.0);
                InGameAssert.IsTrue(b.deployFraction < 0.01f && !Moved(stowedB, b), name + ": the second module's clip goes back");
                InGameAssert.IsTrue(a.deployFraction > 0.99f, name + ": the first module's clip stays deployed");
            });
        }
    }
}
