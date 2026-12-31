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
                // The form stock saves the field in.
                procedural.AddValue("originalSize", "(" + FormatVector(prefab.transform.GetChild(0).localScale).Replace(",", ", ") + ")");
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

        // --- Library looks (todo REALCHUTE-VAB-LOOKS) ---------------------------------------

        private static ConfigNode FindTextureLibrary(string name)
        {
            if (GameDatabase.Instance == null || string.IsNullOrEmpty(name)) return null;
            foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("TEXTURE_LIBRARY"))
                if (n.GetValue("name") == name) return n;
            return null;
        }

        /// <summary>The case names of one type, in config order (an oracle independent of the builder).</summary>
        private static List<ConfigNode> CasesOfType(ConfigNode library, string type)
        {
            var list = new List<ConfigNode>();
            foreach (ConfigNode c in library.GetNodes("CASE_TEXTURE"))
            {
                foreach (string t in (c.GetValue("types") ?? "").Split(','))
                    if (t.Trim() == type) { list.Add(c); break; }
            }
            return list;
        }

        private static Transform LibraryRootOf(Transform canopy, Transform ghostPart)
        {
            for (Transform t = canopy; t != null && t != ghostPart; t = t.parent)
                if (t.name.EndsWith("(Clone)")) return t;
            return null;
        }

        private static void AssertFirstSlotTexture(Renderer r, Texture expected, string what)
        {
            Material[] slots = r.sharedMaterials;
            InGameAssert.IsTrue(slots.Length > 0 && slots[0] != null, what + ": renderer '" + r.name + "' has no material");
            InGameAssert.IsTrue(slots[0].mainTexture == expected,
                what + ": renderer '" + r.name + "' shows '" + (slots[0].mainTexture != null ? slots[0].mainTexture.name : "none")
                + "', expected '" + expected.name + "'");
        }

        /// <summary>
        /// Builds a ghost of <paramref name="partName"/> whose snapshot picks a non-default case
        /// (when the library has cases for the part's type), canopy texture 1 (else 0) and, for
        /// canopy 0, the first library model whose canopy differs from the prefab's, with a
        /// deployed diameter of 30 m; then checks the case and canopy textures, the swapped
        /// canopy, its world size and that it still opens. Every expectation is read from the
        /// part config and the TEXTURE_LIBRARY node here, not from the builder's own plan.
        /// </summary>
        private void AssertLibraryLooks(string partName, string idPrefix)
        {
            Part prefab = RealChutePrefab(partName);
            ConfigNode partConfig = prefab?.partInfo?.partConfig;
            ConfigNode procedural = FindModule(partConfig, "ProceduralChute");
            ConfigNode library = FindTextureLibrary(procedural?.GetValue("textureLibrary"));
            if (prefab == null || library == null)
            {
                InGameAssert.Skip(partName + " has no RealChute part with a loaded texture library");
                return;
            }
            ConfigNode[] cfgCanopies = FindModule(partConfig, "RealChuteModule").GetNodes("PARACHUTE");
            string prefabCanopyName = cfgCanopies[0].GetValue("parachuteName") ?? "parachute";
            ConfigNode[] models = library.GetNodes("CANOPY_MODEL");
            int modelId = -1;
            for (int m = 0; m < models.Length && modelId < 0; m++)
            {
                ConfigNode[] ps = models[m].GetNodes("PARAMETERS");
                if (ps.Length > 0 && ps[0].GetValue("transformName") != prefabCanopyName
                    && (cfgCanopies.Length < 2 || ps.Length >= 2)) modelId = m;
            }
            ConfigNode[] canopyTextures = library.GetNodes("CANOPY_TEXTURE");
            if (modelId < 0 || canopyTextures.Length == 0)
            {
                InGameAssert.Skip(partName + "'s library has no other canopy model or no canopy texture");
                return;
            }
            int chuteId = canopyTextures.Length > 1 ? 1 : 0;
            string type = procedural.GetValue("type") ?? "Cone";
            List<ConfigNode> cases = CasesOfType(library, type);
            string currentCase = procedural.GetValue("currentCase");
            int caseId = cases.Count == 0 ? -1 : (cases.Count > 1 && cases[0].GetValue("name") == currentCase ? 1 : 0);
            ConfigNode modelNode = models[modelId];
            ConfigNode parameters = modelNode.GetNodes("PARAMETERS")[0];
            string libraryCanopyName = parameters.GetValue("transformName");
            float diameter = float.Parse(modelNode.GetValue("diameter") ?? "10", CultureInfo.InvariantCulture);
            int count = int.Parse(modelNode.GetValue("count") ?? "1", CultureInfo.InvariantCulture);
            const float deployedDiameter = 30f;
            float expectedScale = deployedDiameter / Mathf.Sqrt(count) / diameter;

            double t0 = Planetarium.GetUniversalTime();
            Recording rec = BuildFixture(prefab, partName, idPrefix, t0, -1);
            foreach (ConfigNode snap in new[] { rec.GhostVisualSnapshot, rec.VesselSnapshot })
            {
                ConfigNode part = snap.GetNode("PART");
                foreach (ConfigNode m in part.GetNodes("MODULE"))
                    if (m.GetValue("name") == "RealChuteModule")
                        m.GetNodes("PARACHUTE")[0].AddValue("deployedDiameter",
                            deployedDiameter.ToString("R", CultureInfo.InvariantCulture));
                ConfigNode pc = part.AddNode("MODULE");
                pc.AddValue("name", "ProceduralChute");
                pc.AddValue("caseId", caseId.ToString(CultureInfo.InvariantCulture));
                ConfigNode chute0 = pc.AddNode("CHUTE");
                chute0.AddValue("chuteID", chuteId.ToString(CultureInfo.InvariantCulture));
                chute0.AddValue("modelID", modelId.ToString(CultureInfo.InvariantCulture));
                if (cfgCanopies.Length > 1)
                {
                    // Canopy 1 keeps its prefab model and takes canopy texture 0.
                    ConfigNode chute1 = pc.AddNode("CHUTE");
                    chute1.AddValue("chuteID", "0");
                    chute1.AddValue("modelID", "-1");
                }
            }
            AddEvent(rec, t0 + 1.0, PartEventType.ParachuteDeployed, 0);

            GhostBuildResult build = null;
            try
            {
                build = BuildAndPopulate(rec, "ParsekTest_RcLooks_" + idPrefix, out GhostPlaybackState state);
                List<ParachuteGhostInfo> canopies = CanopiesOf(state);
                InGameAssert.AreEqual(cfgCanopies.Length, canopies.Count, partName + " canopy count");
                Transform ghostPart = GhostVisualBuilder.FindTransformRecursive(build.root.transform,
                    "ghost_part_" + FixturePartPid.ToString(CultureInfo.InvariantCulture));
                InGameAssert.IsNotNull(ghostPart, "ghost part root missing");
                AssertPackedLook(canopies, "library build");

                // (c) the library model replaced canopy 0.
                ParachuteGhostInfo c0 = canopies[0];
                InGameAssert.AreEqual(libraryCanopyName, c0.canopyTransform.name, "canopy 0 is the library model's canopy");
                InGameAssert.IsNull(GhostVisualBuilder.FindTransformRecursive(ghostPart, prefabCanopyName),
                    "the prefab canopy '" + prefabCanopyName + "' must be gone from the ghost");
                InGameAssert.IsTrue(c0.deployedGrowth != null || c0.semiGrowth != null,
                    "the library canopy's own clips were sampled");

                // (d) the library model root's size and turn, as RealChute's UpdateCanopy leaves them
                // before the case size: the model takes the uniform world scale s, then
                // Instantiate(model, canopy.parent, true) keeps it, and it takes the old canopy's
                // turn. So each of the root's three axes is s long in the part's frame and the
                // three stay square, whatever the parent's MODEL scale (3.03, 2.8, 3.03 here) and
                // the canopy's -90 degree turn inside it. Measured off the ghost's transforms in its
                // model root's frame, with the prefab model root's scale put back for the case size
                // (ProceduralChute.UpdateScale sizes that root after the swap).
                Transform libRoot = LibraryRootOf(c0.canopyTransform, ghostPart);
                InGameAssert.IsNotNull(libRoot, "library model root missing above the canopy");
                Transform prefabModel = prefab.transform.childCount > 0 ? prefab.transform.GetChild(0) : null;
                Transform ghostModel = prefabModel != null ? ghostPart.Find(prefabModel.name) : null;
                InGameAssert.IsNotNull(ghostModel, "ghost model root missing");
                Vector3 preCase = prefabModel.localScale;
                Vector3 ax = Vector3.Scale(preCase, ghostModel.InverseTransformVector(libRoot.TransformVector(Vector3.right)));
                Vector3 ay = Vector3.Scale(preCase, ghostModel.InverseTransformVector(libRoot.TransformVector(Vector3.up)));
                Vector3 az = Vector3.Scale(preCase, ghostModel.InverseTransformVector(libRoot.TransformVector(Vector3.forward)));
                Vector3 axes = new Vector3(ax.magnitude, ay.magnitude, az.magnitude);
                float squareXY = Vector3.Angle(ax, ay), squareYZ = Vector3.Angle(ay, az), squareZX = Vector3.Angle(az, ax);
                Transform prefabCanopy = prefab.FindModelTransform(prefabCanopyName);
                Quaternion expectedTurn = prefabCanopy != null
                    ? Quaternion.Inverse(prefab.transform.rotation) * prefabCanopy.rotation : Quaternion.identity;
                Quaternion ghostTurn = Quaternion.Inverse(ghostPart.rotation) * libRoot.rotation;
                float turnDeg = Quaternion.Angle(expectedTurn, ghostTurn);
                ParsekLog.Info("TestRunner",
                    $"RealChute looks {partName}: canopy0='{c0.canopyTransform.name}' rootAxes={FormatVector(axes)} " +
                    $"expected={expectedScale.ToString("F4", CultureInfo.InvariantCulture)} " +
                    $"square={squareXY.ToString("F2", CultureInfo.InvariantCulture)},{squareYZ.ToString("F2", CultureInfo.InvariantCulture)}," +
                    $"{squareZX.ToString("F2", CultureInfo.InvariantCulture)} turn={turnDeg.ToString("F2", CultureInfo.InvariantCulture)}deg " +
                    $"rootLocalScale={FormatVector(libRoot.localScale)} " +
                    $"caseId={caseId} chuteId={chuteId} modelId={modelId}");
                InGameAssert.ApproxEqual(new Vector3(expectedScale, expectedScale, expectedScale), axes,
                    expectedScale * 0.03f, "the library model root's three axes are deployedDiameter / sqrt(count) / diameter long");
                InGameAssert.IsTrue(System.Math.Abs(squareXY - 90f) < 1f && System.Math.Abs(squareYZ - 90f) < 1f
                    && System.Math.Abs(squareZX - 90f) < 1f, "the library model root's axes stay square");
                InGameAssert.IsTrue(prefabCanopy == null || turnDeg < 1f,
                    "the library model root takes the prefab canopy's turn in the part (" + turnDeg.ToString("F2", CultureInfo.InvariantCulture) + " deg)");

                // (b) canopy textures.
                Texture chuteTexture = GameDatabase.Instance.GetTexture(canopyTextures[chuteId].GetValue("textureURL"), false);
                InGameAssert.IsNotNull(chuteTexture, "canopy texture " + chuteId + " not loaded");
                Renderer[] c0Renderers = c0.canopyTransform.GetComponents<Renderer>();
                InGameAssert.IsTrue(c0Renderers.Length > 0, "the library canopy carries its renderer");
                foreach (Renderer r in c0Renderers) AssertFirstSlotTexture(r, chuteTexture, "canopy 0");
                if (canopies.Count > 1)
                {
                    Texture texture0 = GameDatabase.Instance.GetTexture(canopyTextures[0].GetValue("textureURL"), false);
                    InGameAssert.AreEqual(cfgCanopies[1].GetValue("parachuteName") ?? "parachute",
                        canopies[1].canopyTransform.name, "canopy 1 keeps its prefab canopy (modelID -1)");
                    foreach (Renderer r in canopies[1].canopyTransform.GetComponents<Renderer>())
                        AssertFirstSlotTexture(r, texture0, "canopy 1");
                }

                // (a) the case texture on every mesh outside the canopies.
                if (caseId >= 0)
                {
                    Texture caseTexture = GameDatabase.Instance.GetTexture(cases[caseId].GetValue("textureURL"), false);
                    InGameAssert.IsNotNull(caseTexture, "case texture not loaded");
                    int checkedCase = 0;
                    foreach (Renderer r in ghostPart.GetComponentsInChildren<Renderer>(true))
                    {
                        if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                        bool inCanopy = false;
                        foreach (ParachuteGhostInfo c in canopies)
                            for (Transform t = r.transform; t != null && !inCanopy; t = t.parent)
                                if (t == c.canopyTransform) inCanopy = true;
                        if (inCanopy) continue;
                        AssertFirstSlotTexture(r, caseTexture, "case");
                        checkedCase++;
                    }
                    InGameAssert.IsTrue(checkedCase > 0, "no case renderer on the ghost");
                }

                double settled = t0 + 1.0 + GhostPlaybackLogic.ParachuteSettleSeconds(c0, 0.0) + 0.5;
                GhostPlaybackLogic.ApplyPartEvents(-1, rec, settled, state);
                InGameAssert.IsTrue(Shown(c0), "the library canopy opens on its deploy");
                InGameAssert.ApproxEqual(c0.deployedCanopyScale, c0.canopyTransform.localScale, 0.01f,
                    "the library canopy settles at its deployed scale");
            }
            finally
            {
                if (build != null && build.root != null) Object.Destroy(build.root);
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "RC_cone_double ghost draws the picked case, canopy textures and library canopy model at its size")]
        public void ConeDoubleGhostDrawsThePickedLibraryLooks()
        {
            AssertLibraryLooks("RC.cone.double", "parsektest-rc-looks");
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A RealChute-patched stock chute ghost swaps in the picked library canopy model and texture")]
        public void PatchedStockChuteGhostDrawsThePickedLibraryLooks()
        {
            // RealChute converts five stock chutes. Without ReStock its RC_StockPatches.cfg gives
            // each ProceduralChute textureLibrary = StockReplacement; with ReStock it applies
            // RC_ReStockPatches.cfg instead, whose ProceduralChute names no library, so RealChute
            // keeps ReStock's own canopy (rescaled by the module's referenceDiameter / canopyCount)
            // and the ghost does too: there is no library look to check.
            var converted = new List<string>();
            foreach (string candidate in new[] { "parachuteSingle", "parachuteLarge", "parachuteRadial",
                         "parachuteDrogue", "radialDrogue" })
            {
                Part prefab = RealChutePrefab(candidate);
                if (prefab == null) continue;
                converted.Add(candidate);
                ConfigNode procedural = FindModule(prefab.partInfo?.partConfig, "ProceduralChute");
                if (FindTextureLibrary(procedural?.GetValue("textureLibrary")) != null)
                {
                    AssertLibraryLooks(candidate, "parsektest-rc-stocklooks");
                    return;
                }
            }
            if (converted.Count == 0)
            {
                InGameAssert.Skip("no stock chute carries a RealChuteModule (RealChute's stock patch not installed)");
                return;
            }
            InGameAssert.Skip("the RealChute-converted stock chutes (" + string.Join(", ", converted.ToArray()) +
                ") name no loaded texture library: with ReStock installed RealChute applies RC_ReStockPatches.cfg, " +
                "whose ProceduralChute has no textureLibrary, so the real part and its ghost keep ReStock's canopy");
        }
    }
}
