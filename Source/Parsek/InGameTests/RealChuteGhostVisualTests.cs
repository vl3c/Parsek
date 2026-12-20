using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Ghost visuals of RealChute parts (RealChuteModule canopies, no ModuleParachute): one
    /// canopy per RealChute canopy, packed (hidden, cap on) at build, each canopy opened, cut and
    /// repacked by its own recorded events (the canopy index is the event's moduleIndex), and the
    /// case size the craft picked. Every test skips without RealChute (the parts are not loaded).
    /// </summary>
    public class RealChuteGhostVisualTests
    {
        private const string Category = "RealChuteGhostVisual";
        private const uint FixturePartPid = 100000u;
        // KSP turns the cfg names RC_cone_double / RC_stack into these at load.

        private static Part RealChutePrefab(string partName)
        {
            AvailablePart ap = PartLoader.getPartInfoByName(partName);
            Part prefab = ap?.partPrefab;
            if (prefab == null || PartStatePoller.FindRealChuteModule(prefab) == null
                || prefab.FindModuleImplementing<ModuleParachute>() != null)
                return null;
            return prefab;
        }

        private static string FormatVector(Vector3 v)
            => v.x.ToString("R", CultureInfo.InvariantCulture) + "," + v.y.ToString("R", CultureInfo.InvariantCulture)
               + "," + v.z.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>A single-part recording whose snapshot carries the RealChute module (every
        /// canopy STOWED) and, when <paramref name="sizeIndex"/> is set, ProceduralChute's size.</summary>
        private static Recording BuildFixture(Part prefab, string partName, string idPrefix, double t0, int sizeIndex)
        {
            int canopies = 0;
            ConfigNode cfgModule = FindModule(prefab.partInfo?.partConfig, "RealChuteModule");
            if (cfgModule != null) canopies = cfgModule.GetNodes("PARACHUTE").Length;

            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", idPrefix);
            ConfigNode partNode = snapshot.AddNode("PART");
            partNode.AddValue("name", partName);
            partNode.AddValue("persistentId", FixturePartPid.ToString(CultureInfo.InvariantCulture));
            ConfigNode module = partNode.AddNode("MODULE");
            module.AddValue("name", "RealChuteModule");
            for (int i = 0; i < canopies; i++)
                module.AddNode("PARACHUTE").AddValue("depState", "STOWED");
            if (sizeIndex >= 0 && prefab.transform.childCount > 0)
            {
                ConfigNode procedural = partNode.AddNode("MODULE");
                procedural.AddValue("name", "ProceduralChute");
                procedural.AddValue("size", sizeIndex.ToString(CultureInfo.InvariantCulture));
                procedural.AddValue("originalSize", FormatVector(prefab.transform.GetChild(0).localScale));
            }

            return new Recording
            {
                RecordingId = idPrefix + "-" + System.Guid.NewGuid().ToString("N").Substring(0, 8),
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                VesselName = idPrefix,
                VesselPersistentId = FixturePartPid,
                ExplicitStartUT = t0,
                ExplicitEndUT = t0 + 100.0,
                GhostVisualSnapshot = snapshot.CreateCopy(),
                VesselSnapshot = snapshot.CreateCopy()
            };
        }

        private static ConfigNode FindModule(ConfigNode partConfig, string name)
        {
            if (partConfig == null) return null;
            foreach (ConfigNode m in partConfig.GetNodes("MODULE"))
                if (m.GetValue("name") == name) return m;
            return null;
        }

        private static List<ParachuteGhostInfo> CanopiesOf(GhostPlaybackState state)
        {
            var list = new List<ParachuteGhostInfo>();
            if (state?.parachuteInfos == null) return list;
            foreach (var kvp in state.parachuteInfos)
                if (kvp.Value != null && kvp.Value.partPersistentId == FixturePartPid) list.Add(kvp.Value);
            list.Sort((a, b) => a.canopyIndex.CompareTo(b.canopyIndex));
            return list;
        }

        private static bool Shown(ParachuteGhostInfo info)
            => info?.canopyTransform != null && info.canopyTransform.gameObject.activeSelf;

        private static void AddEvent(Recording rec, double ut, PartEventType type, int canopy)
        {
            rec.PartEvents.Add(new PartEvent
            {
                ut = ut, partPersistentId = FixturePartPid, eventType = type,
                partName = rec.VesselName, moduleIndex = canopy
            });
        }

        private static void AssertPackedLook(List<ParachuteGhostInfo> canopies, string when)
        {
            foreach (ParachuteGhostInfo c in canopies)
            {
                InGameAssert.IsTrue(c.isRealChute, when + ": canopy " + c.canopyIndex + " is not marked RealChute");
                InGameAssert.IsFalse(Shown(c), when + ": canopy " + c.canopyIndex + " must be hidden while packed");
                if (c.capTransform != null)
                    InGameAssert.IsTrue(c.capTransform.gameObject.activeSelf,
                        when + ": canopy " + c.canopyIndex + "'s cap must show while packed");
            }
        }

        private GhostBuildResult BuildAndPopulate(Recording rec, string name, out GhostPlaybackState state)
        {
            GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(rec, name);
            InGameAssert.IsNotNull(build?.root, "no ghost built for " + rec.VesselName);
            state = new GhostPlaybackState { ghost = build.root, vesselName = rec.VesselName };
            GhostPlaybackLogic.PopulateGhostInfoDictionaries(state, build);
            return build;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "RC_cone_double ghost builds one packed canopy per RealChute canopy")]
        public void ConeDoubleGhostBuildsEachCanopyPacked()
        {
            Part prefab = RealChutePrefab("RC.cone.double");
            if (prefab == null)
            {
                InGameAssert.Skip("RealChute not installed (RC_cone_double has no RealChuteModule prefab)");
                return;
            }
            Recording rec = BuildFixture(prefab, "RC.cone.double", "parsektest-rc-double",
                Planetarium.GetUniversalTime(), -1);
            GhostBuildResult build = null;
            try
            {
                build = BuildAndPopulate(rec, "ParsekTest_RcConeDouble", out GhostPlaybackState state);
                List<ParachuteGhostInfo> canopies = CanopiesOf(state);
                ParsekLog.Info("TestRunner",
                    $"RealChute RC_cone_double ghost: canopies={canopies.Count}");
                InGameAssert.AreEqual(2, canopies.Count, "RC_cone_double carries two canopies");
                InGameAssert.AreEqual(0, canopies[0].canopyIndex, "first canopy index");
                InGameAssert.AreEqual(1, canopies[1].canopyIndex, "second canopy index");
                InGameAssert.IsTrue(canopies[0].canopyTransform != canopies[1].canopyTransform,
                    "the two canopies must be two transforms");
                AssertPackedLook(canopies, "build");
            }
            finally
            {
                if (build != null && build.root != null) Object.Destroy(build.root);
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "RC_cone_double canopies open, cut and repack on their own events")]
        public void ConeDoubleCanopiesFollowTheirOwnEvents()
        {
            Part prefab = RealChutePrefab("RC.cone.double");
            if (prefab == null)
            {
                InGameAssert.Skip("RealChute not installed (RC_cone_double has no RealChuteModule prefab)");
                return;
            }
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = BuildFixture(prefab, "RC.cone.double", "parsektest-rc-events", t0, -1);
            AddEvent(rec, t0 + 1.0, PartEventType.ParachuteSemiDeployed, 1);
            AddEvent(rec, t0 + 2.0, PartEventType.ParachuteDeployed, 0);
            AddEvent(rec, t0 + 60.0, PartEventType.ParachuteCut, 1);
            AddEvent(rec, t0 + 70.0, PartEventType.ParachuteRepacked, 1);
            GhostBuildResult build = null;
            try
            {
                build = BuildAndPopulate(rec, "ParsekTest_RcConeEvents", out GhostPlaybackState state);
                List<ParachuteGhostInfo> canopies = CanopiesOf(state);
                InGameAssert.AreEqual(2, canopies.Count, "RC_cone_double carries two canopies");
                ParachuteGhostInfo main = canopies[0], drogue = canopies[1];

                GhostPlaybackLogic.ApplyPartEvents(-1, rec, t0 + 1.5, state);
                InGameAssert.IsTrue(Shown(drogue), "canopy 1 opens on its own semi-deploy");
                InGameAssert.IsFalse(Shown(main), "canopy 0 stays packed while only canopy 1 opened");
                InGameAssert.AreEqual(CanopyPoseStage.SemiDeployed, drogue.shownStage, "canopy 1 stage");

                double settled = t0 + 2.0 + GhostPlaybackLogic.ParachuteSettleSeconds(main, 0.0) + 0.5;
                GhostPlaybackLogic.ApplyPartEvents(-1, rec, settled, state);
                InGameAssert.IsTrue(Shown(main), "canopy 0 opens on its own deploy");
                InGameAssert.AreEqual(CanopyPoseStage.Deployed, main.shownStage, "canopy 0 stage");
                InGameAssert.AreEqual(CanopyPoseStage.Stowed, main.growthStage, "canopy 0 has finished opening");
                InGameAssert.ApproxEqual(main.deployedCanopyScale, main.canopyTransform.localScale, 0.01f,
                    "canopy 0 settles at its deployed scale");
                InGameAssert.IsTrue(Shown(drogue), "canopy 1 is still semi-deployed");

                GhostPlaybackLogic.ApplyPartEvents(-1, rec, t0 + 65.0, state);
                InGameAssert.IsFalse(Shown(drogue), "canopy 1 is cut");
                InGameAssert.IsTrue(Shown(main), "canopy 0 stays open when canopy 1 is cut");

                GhostPlaybackLogic.ApplyPartEvents(-1, rec, t0 + 75.0, state);
                InGameAssert.IsFalse(Shown(drogue), "a repacked canopy is hidden");
                if (drogue.capTransform != null)
                    InGameAssert.IsTrue(drogue.capTransform.gameObject.activeSelf, "a repack puts canopy 1's cap back");
                InGameAssert.IsTrue(Shown(main), "canopy 0 stays open through canopy 1's repack");
                ParsekLog.Info("TestRunner", "RealChute RC_cone_double per-canopy events applied independently");
            }
            finally
            {
                if (build != null && build.root != null) Object.Destroy(build.root);
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "RC_stack ghost: a deploy from packed plays the pre-deployment clip, then the full clip")]
        public void StackDeployFromPackedChainsBothClips()
        {
            Part prefab = RealChutePrefab("RC.stack");
            if (prefab == null)
            {
                InGameAssert.Skip("RealChute not installed (RC_stack has no RealChuteModule prefab)");
                return;
            }
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = BuildFixture(prefab, "RC.stack", "parsektest-rc-stack", t0, -1);
            AddEvent(rec, t0 + 1.0, PartEventType.ParachuteDeployed, 0);
            GhostBuildResult build = null;
            try
            {
                build = BuildAndPopulate(rec, "ParsekTest_RcStack", out GhostPlaybackState state);
                List<ParachuteGhostInfo> canopies = CanopiesOf(state);
                InGameAssert.IsTrue(canopies.Count >= 1, "RC_stack carries a canopy");
                AssertPackedLook(canopies, "build");
                ParachuteGhostInfo c = canopies[0];
                bool semiUsable = c.semiDeployedSampled && c.semiGrowth != null && c.semiGrowth.durationSeconds > 0f;
                if (!semiUsable || c.deployedGrowth == null)
                {
                    InGameAssert.Skip("RC_stack's canopy has no sampled pre-deployment clip to chain");
                    return;
                }

                GhostPlaybackLogic.ApplyPartEvents(-1, rec, t0 + 1.0 + c.semiGrowth.durationSeconds * 0.5, state);
                InGameAssert.IsTrue(Shown(c), "the canopy shows while its pre-deployment clip plays");
                InGameAssert.AreEqual(CanopyPoseStage.SemiDeployed, c.growthStage,
                    "a deploy from packed plays the pre-deployment clip first");

                double settled = t0 + 1.0 + GhostPlaybackLogic.ParachuteSettleSeconds(c, 0.0) + 0.5;
                GhostPlaybackLogic.ApplyPartEvents(-1, rec, settled, state);
                InGameAssert.AreEqual(CanopyPoseStage.Stowed, c.growthStage, "both clips have played out");
                InGameAssert.ApproxEqual(c.deployedCanopyScale, c.canopyTransform.localScale, 0.01f,
                    "the canopy settles at its deployed scale");
                ParsekLog.Info("TestRunner",
                    $"RealChute RC_stack chained deploy: pre={c.semiGrowth.durationSeconds:F2}s " +
                    $"full={(c.deployedGrowth != null ? c.deployedGrowth.durationSeconds : 0f):F2}s");
            }
            finally
            {
                if (build != null && build.root != null) Object.Destroy(build.root);
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "RC_cone_double ghost case takes the size the craft picked")]
        public void ConeDoubleGhostCaseTakesTheCraftSize()
        {
            Part prefab = RealChutePrefab("RC.cone.double");
            if (prefab == null || prefab.transform.childCount == 0)
            {
                InGameAssert.Skip("RealChute not installed (RC_cone_double has no RealChuteModule prefab)");
                return;
            }
            ConfigNode procedural = FindModule(prefab.partInfo?.partConfig, "ProceduralChute");
            ConfigNode[] sizes = procedural != null ? procedural.GetNodes("SIZE") : new ConfigNode[0];
            if (sizes.Length < 2)
            {
                InGameAssert.Skip("RC_cone_double has fewer than two ProceduralChute sizes");
                return;
            }
            // Independent oracle: the config's own SIZE vector of the picked size.
            int picked = 1;
            InGameAssert.IsTrue(RealChuteGhostSpecReader.TryParseVector3(sizes[picked].GetValue("size"), out Vector3 sizeVec),
                "SIZE[1] has no readable size");
            Transform prefabModel = prefab.transform.GetChild(0);
            Vector3 expected = Vector3.Scale(prefabModel.localScale, sizeVec);

            Recording rec = BuildFixture(prefab, "RC.cone.double", "parsektest-rc-size",
                Planetarium.GetUniversalTime(), picked);
            GhostBuildResult build = null;
            try
            {
                build = BuildAndPopulate(rec, "ParsekTest_RcConeSize", out GhostPlaybackState state);
                Transform ghostPart = GhostVisualBuilder.FindTransformRecursive(build.root.transform,
                    "ghost_part_" + FixturePartPid.ToString(CultureInfo.InvariantCulture));
                InGameAssert.IsNotNull(ghostPart, "ghost part root missing");
                Transform ghostModel = ghostPart.Find(prefabModel.name);
                InGameAssert.IsNotNull(ghostModel, "ghost model root '" + prefabModel.name + "' missing");
                ParsekLog.Info("TestRunner",
                    $"RealChute RC_cone_double case size {picked}: ghost={ghostModel.localScale} expected={expected}");
                InGameAssert.ApproxEqual(expected, ghostModel.localScale, 0.001f,
                    "the ghost model root takes Scale(originalSize, SIZE[size])");
                AssertPackedLook(CanopiesOf(state), "sized build");
            }
            finally
            {
                if (build != null && build.root != null) Object.Destroy(build.root);
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A stock chute RealChute patched builds packed RealChute canopies that open")]
        public void PatchedStockChuteGhostBuildsAndOpens()
        {
            string partName = null;
            Part prefab = null;
            foreach (string candidate in new[] { "parachuteSingle", "parachuteLarge", "parachuteRadial", "parachuteDrogue" })
            {
                prefab = RealChutePrefab(candidate);
                if (prefab != null) { partName = candidate; break; }
            }
            if (prefab == null)
            {
                InGameAssert.Skip("no stock chute carries a RealChuteModule (RealChute's stock patch not installed)");
                return;
            }
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = BuildFixture(prefab, partName, "parsektest-rc-patched", t0, -1);
            AddEvent(rec, t0 + 1.0, PartEventType.ParachuteDeployed, 0);
            GhostBuildResult build = null;
            try
            {
                build = BuildAndPopulate(rec, "ParsekTest_RcPatched", out GhostPlaybackState state);
                List<ParachuteGhostInfo> canopies = CanopiesOf(state);
                InGameAssert.IsTrue(canopies.Count >= 1, partName + " must build at least one RealChute canopy");
                AssertPackedLook(canopies, "build");
                double settled = t0 + 1.0 + GhostPlaybackLogic.ParachuteSettleSeconds(canopies[0], 0.0) + 0.5;
                GhostPlaybackLogic.ApplyPartEvents(-1, rec, settled, state);
                InGameAssert.IsTrue(Shown(canopies[0]), partName + " canopy 0 opens on its deploy");
                ParsekLog.Info("TestRunner",
                    $"RealChute-patched {partName}: canopies={canopies.Count} canopy0Scale={canopies[0].canopyTransform.localScale}");
            }
            finally
            {
                if (build != null && build.root != null) Object.Destroy(build.root);
            }
        }
    }
}
