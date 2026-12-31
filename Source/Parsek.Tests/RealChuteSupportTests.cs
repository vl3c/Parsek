using System;
using System.Collections.Generic;
using Parsek.Tests.RealChuteStandIn;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REALCHUTE-SUPPORT: RealChute canopies are recorded, seeded, diffed, promoted and played
    /// back per canopy (the canopy index as the part event's moduleIndex), and the ghost reads
    /// RealChute's canopy names, clip seconds, canopy rescale, case size and aim rule from the
    /// part config and the snapshot. Pure halves only; the Unity halves are the in-game
    /// RealChuteGhostVisual category.
    /// </summary>
    [Collection("Sequential")]
    public class RealChuteSupportTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RealChuteSupportTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ResetRateLimitsForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static void Near(float expected, float actual)
            => Assert.True(Math.Abs(expected - actual) < 1e-3f, $"expected {expected} got {actual}");

        #region Canopy state classification

        [Theory]
        [InlineData("STOWED", 0)]
        [InlineData("NONE", 0)]
        [InlineData("PREDEPLOYED", 1)]
        [InlineData("LOWDEPLOYED", 2)]
        [InlineData("DEPLOYED", 2)]
        [InlineData(" deployed ", 2)]
        [InlineData("CUT", 3)]
        [InlineData("BOGUS", -1)]
        [InlineData("", -1)]
        [InlineData(null, -1)]
        public void ClassifyRealChuteCanopyState_MapsRealChuteStates(string depState, int expected)
        {
            Assert.Equal(expected, FlightRecorder.ClassifyRealChuteCanopyState(depState));
        }

        [Fact]
        public void CheckRealChuteCanopyTransition_CanopiesOfOnePartMoveIndependently()
        {
            var map = new Dictionary<ulong, int>();
            PartEvent? drogue = FlightRecorder.CheckRealChuteCanopyTransition(
                500u, 1, "RC_cone_double", FlightRecorder.ParachuteStateSemiDeployed, map, 10.0);
            PartEvent? main = FlightRecorder.CheckRealChuteCanopyTransition(
                500u, 0, "RC_cone_double", FlightRecorder.ParachuteStateDeployed, map, 12.0);
            PartEvent? drogueCut = FlightRecorder.CheckRealChuteCanopyTransition(
                500u, 1, "RC_cone_double", FlightRecorder.ParachuteStateCut, map, 12.0);

            Assert.True(drogue.HasValue);
            Assert.Equal(PartEventType.ParachuteSemiDeployed, drogue.Value.eventType);
            Assert.Equal(1, drogue.Value.moduleIndex);
            Assert.True(main.HasValue);
            Assert.Equal(PartEventType.ParachuteDeployed, main.Value.eventType);
            Assert.Equal(0, main.Value.moduleIndex);
            Assert.True(drogueCut.HasValue);
            Assert.Equal(PartEventType.ParachuteCut, drogueCut.Value.eventType);
            Assert.Equal(1, drogueCut.Value.moduleIndex);
            // The main stays open while the drogue is cut.
            Assert.Equal(FlightRecorder.ParachuteStateDeployed, map[FlightRecorder.EncodeEngineKey(500u, 0)]);
            Assert.Equal(FlightRecorder.ParachuteStateCut, map[FlightRecorder.EncodeEngineKey(500u, 1)]);
        }

        [Fact]
        public void CheckRealChuteCanopyTransition_CutThenStowedIsARepack()
        {
            var map = new Dictionary<ulong, int>();
            FlightRecorder.CheckRealChuteCanopyTransition(7u, 0, "p", FlightRecorder.ParachuteStateDeployed, map, 1.0);
            FlightRecorder.CheckRealChuteCanopyTransition(7u, 0, "p", FlightRecorder.ParachuteStateCut, map, 2.0);
            PartEvent? repack = FlightRecorder.CheckRealChuteCanopyTransition(
                7u, 0, "p", FlightRecorder.ParachuteStateStowed, map, 3.0);

            Assert.True(repack.HasValue);
            Assert.Equal(PartEventType.ParachuteRepacked, repack.Value.eventType);
            Assert.Empty(map);
        }

        [Fact]
        public void CheckRealChuteCanopyTransition_UnchangedUnknownOrOutOfRange_EmitsNothing()
        {
            var map = new Dictionary<ulong, int>();
            Assert.Null(FlightRecorder.CheckRealChuteCanopyTransition(
                7u, 0, "p", FlightRecorder.ParachuteStateStowed, map, 1.0));
            Assert.Null(FlightRecorder.CheckRealChuteCanopyTransition(
                7u, 0, "p", FlightRecorder.ParachuteStateUnknown, map, 1.0));
            Assert.Null(FlightRecorder.CheckRealChuteCanopyTransition(
                7u, 256, "p", FlightRecorder.ParachuteStateDeployed, map, 1.0));
            Assert.Null(FlightRecorder.CheckRealChuteCanopyTransition(
                7u, -1, "p", FlightRecorder.ParachuteStateDeployed, map, 1.0));
            Assert.Empty(map);
        }

        [Fact]
        public void ClassifyPartDeathWithRealChute_AnyOpenCanopyIsParachuteDestroyed_AndClearsThePart()
        {
            var stock = new Dictionary<uint, int>();
            var canopies = new Dictionary<ulong, int>
            {
                { FlightRecorder.EncodeEngineKey(9u, 0), FlightRecorder.ParachuteStateCut },
                { FlightRecorder.EncodeEngineKey(9u, 1), FlightRecorder.ParachuteStateSemiDeployed },
                { FlightRecorder.EncodeEngineKey(10u, 0), FlightRecorder.ParachuteStateDeployed },
            };

            PartEventType type = FlightRecorder.ClassifyPartDeathWithRealChute(9u, false, stock, true, canopies);

            Assert.Equal(PartEventType.ParachuteDestroyed, type);
            Assert.Single(canopies);
            Assert.True(canopies.ContainsKey(FlightRecorder.EncodeEngineKey(10u, 0)));
        }

        [Fact]
        public void ClassifyPartDeathWithRealChute_NoOpenCanopy_IsDestroyed_StockRuleWins()
        {
            var canopies = new Dictionary<ulong, int>
            {
                { FlightRecorder.EncodeEngineKey(9u, 0), FlightRecorder.ParachuteStateCut },
            };
            Assert.Equal(PartEventType.Destroyed,
                FlightRecorder.ClassifyPartDeathWithRealChute(9u, false, new Dictionary<uint, int>(), true, canopies));
            Assert.Empty(canopies);

            var stock = new Dictionary<uint, int> { { 3u, FlightRecorder.ParachuteStateDeployed } };
            Assert.Equal(PartEventType.ParachuteDestroyed,
                FlightRecorder.ClassifyPartDeathWithRealChute(3u, true, stock, false, new Dictionary<ulong, int>()));
        }

        #endregion

        #region Live read

        [Fact]
        public void TryReadCanopyStates_ReadsEveryCanopyInOrder()
        {
            var module = new RealChuteModule();
            module.parachutes.Add(new Parachute { depState = "DEPLOYED" });
            module.parachutes.Add(null);
            module.parachutes.Add(new Parachute { depState = "CUT" });
            var states = new List<string>();

            Assert.True(RealChuteLiveRead.TryReadCanopyStates(module, states, out string failure));
            Assert.Null(failure);
            Assert.Equal(new[] { "DEPLOYED", null, "CUT" }, states.ToArray());
        }

        [Fact]
        public void TryReadCanopyStates_NoListOrNoModule_FailsWithAReason()
        {
            var states = new List<string>();
            Assert.False(RealChuteLiveRead.TryReadCanopyStates(new RealChuteModuleWithoutList(), states, out string f1));
            Assert.Equal("canopy-list-field-missing", f1);
            Assert.False(RealChuteLiveRead.TryReadCanopyStates(null, states, out string f2));
            Assert.Equal("module-null", f2);
            Assert.False(RealChuteLiveRead.TryReadCanopyStates(new RealChuteModule { parachutes = null }, states, out string f3));
            Assert.Equal("canopy-list-null", f3);
        }

        #endregion

        #region Seeding, diff, promotion, snapshot baseline

        [Fact]
        public void SeedRealChuteCanopyStates_SeedsOnlyOpenOrCutCanopies()
        {
            var map = new Dictionary<ulong, int>();
            int seeded = PartStateSeeder.SeedRealChuteCanopyStates(
                42u, new List<string> { "STOWED", "PREDEPLOYED", "CUT", "WHAT", "LOWDEPLOYED" }, map);

            Assert.Equal(3, seeded);
            Assert.Equal(FlightRecorder.ParachuteStateSemiDeployed, map[FlightRecorder.EncodeEngineKey(42u, 1)]);
            Assert.Equal(FlightRecorder.ParachuteStateCut, map[FlightRecorder.EncodeEngineKey(42u, 2)]);
            Assert.Equal(FlightRecorder.ParachuteStateDeployed, map[FlightRecorder.EncodeEngineKey(42u, 4)]);
            Assert.False(map.ContainsKey(FlightRecorder.EncodeEngineKey(42u, 0)));
        }

        [Fact]
        public void EmitSeedEvents_RealChuteCanopies_EmitOnePerOpenCanopyWithItsIndex()
        {
            var sets = new PartTrackingSets();
            sets.realChuteCanopyStates[FlightRecorder.EncodeEngineKey(42u, 1)] = FlightRecorder.ParachuteStateSemiDeployed;
            sets.realChuteCanopyStates[FlightRecorder.EncodeEngineKey(42u, 0)] = FlightRecorder.ParachuteStateDeployed;
            sets.realChuteCanopyStates[FlightRecorder.EncodeEngineKey(42u, 2)] = FlightRecorder.ParachuteStateCut;
            var names = new Dictionary<uint, string> { { 42u, "RC_cone_double" } };

            List<PartEvent> events = PartStateSeeder.EmitSeedEvents(sets, names, 100.0, "Test");

            Assert.Equal(2, events.Count);
            Assert.Equal(PartEventType.ParachuteDeployed, events[0].eventType);
            Assert.Equal(0, events[0].moduleIndex);
            Assert.Equal(PartEventType.ParachuteSemiDeployed, events[1].eventType);
            Assert.Equal(1, events[1].moduleIndex);
            Assert.All(events, e => Assert.Equal(42u, e.partPersistentId));
            Assert.Contains(logLines, l => l.Contains("canopy=1") && l.Contains("(RealChute)"));
        }

        [Fact]
        public void EmitDiffEvents_RealChuteCanopies_DiffPerCanopy()
        {
            var before = new PartTrackingSets();
            before.realChuteCanopyStates[FlightRecorder.EncodeEngineKey(5u, 0)] = FlightRecorder.ParachuteStateSemiDeployed;
            before.realChuteCanopyStates[FlightRecorder.EncodeEngineKey(5u, 1)] = FlightRecorder.ParachuteStateCut;
            var after = new PartTrackingSets();
            after.realChuteCanopyStates[FlightRecorder.EncodeEngineKey(5u, 0)] = FlightRecorder.ParachuteStateDeployed;

            List<PartEvent> events = PartStateSeeder.EmitDiffEvents(before, after, null, 50.0, "Test");

            Assert.Equal(2, events.Count);
            PartEvent deploy = events.Find(e => e.moduleIndex == 0);
            PartEvent repack = events.Find(e => e.moduleIndex == 1);
            Assert.Equal(PartEventType.ParachuteDeployed, deploy.eventType);
            Assert.Equal(PartEventType.ParachuteRepacked, repack.eventType);
        }

        [Fact]
        public void BuildShownStates_RealChutePart_ReadsSpawnAndEventsPerCanopy()
        {
            var live = new PartTrackingSets();
            var fact = new PromotionPartFacts
            {
                pid = 8u,
                partName = "RC_cone_double",
                hasRealChute = true,
                spawn = new SnapshotPartBaseline { realChuteCanopyStates = new List<string> { "STOWED", "PREDEPLOYED" } }
            };
            var recorded = new List<PartEvent>
            {
                new PartEvent { ut = 10, partPersistentId = 8u, eventType = PartEventType.ParachuteDeployed, moduleIndex = 0 },
                new PartEvent { ut = 11, partPersistentId = 8u, eventType = PartEventType.ParachuteCut, moduleIndex = 1 },
            };

            PartTrackingSets shown = PartStateSeeder.BuildShownStates(live, new List<PromotionPartFacts> { fact }, recorded);

            Assert.Equal(FlightRecorder.ParachuteStateDeployed, shown.realChuteCanopyStates[FlightRecorder.EncodeEngineKey(8u, 0)]);
            Assert.Equal(FlightRecorder.ParachuteStateCut, shown.realChuteCanopyStates[FlightRecorder.EncodeEngineKey(8u, 1)]);
            Assert.Empty(shown.parachuteStates);
        }

        [Fact]
        public void TryParseSnapshotPartBaseline_ReadsEachRealChuteCanopyState()
        {
            var part = new ConfigNode("PART");
            part.AddValue("persistentId", "77");
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", "RealChuteModule");
            module.AddNode("PARACHUTE").AddValue("depState", "deployed");
            module.AddNode("PARACHUTE");
            module.AddNode("PARACHUTE").AddValue("depState", "CUT");

            SnapshotPartBaseline baseline = PartStateSeeder.TryParseSnapshotPartBaseline(part);

            Assert.NotNull(baseline);
            Assert.Equal(new[] { "DEPLOYED", null, "CUT" }, baseline.realChuteCanopyStates.ToArray());
            GhostPlaybackLogic.SnapshotBaselineActions actions = GhostPlaybackLogic.ResolveSnapshotBaselineActions(baseline);
            Assert.Equal(new[]
            {
                GhostPlaybackLogic.SnapshotParachuteAction.Deployed,
                GhostPlaybackLogic.SnapshotParachuteAction.None,
                GhostPlaybackLogic.SnapshotParachuteAction.Cut,
            }, actions.realChuteCanopyActions.ToArray());
        }

        [Theory]
        [InlineData("PREDEPLOYED", 1)]
        [InlineData("LOWDEPLOYED", 2)]
        [InlineData("DEPLOYED", 2)]
        [InlineData("CUT", 3)]
        [InlineData("STOWED", 0)]
        [InlineData(null, 0)]
        public void ClassifySnapshotRealChuteCanopyAction_MapsDepState(string depState, int expected)
        {
            Assert.Equal((GhostPlaybackLogic.SnapshotParachuteAction)expected,
                GhostPlaybackLogic.ClassifySnapshotRealChuteCanopyAction(depState));
        }

        [Fact]
        public void BuildTransientStateSeeds_ParachuteCanopiesSeedPerCanopy()
        {
            var events = new List<PartEvent>
            {
                new PartEvent { ut = 10, partPersistentId = 3u, eventType = PartEventType.ParachuteDeployed, moduleIndex = 0 },
                new PartEvent { ut = 11, partPersistentId = 3u, eventType = PartEventType.ParachuteSemiDeployed, moduleIndex = 1 },
            };

            List<PartEvent> seeds = RecordingOptimizer.BuildTransientStateSeeds(events, 20.0);

            Assert.Contains(seeds, s => s.eventType == PartEventType.ParachuteDeployed && s.moduleIndex == 0);
            Assert.Contains(seeds, s => s.eventType == PartEventType.ParachuteSemiDeployed && s.moduleIndex == 1);
        }

        [Fact]
        public void BuildTransientStateSeeds_ParachuteDestroyedDropsEveryCanopyOfThePart()
        {
            var events = new List<PartEvent>
            {
                new PartEvent { ut = 10, partPersistentId = 3u, eventType = PartEventType.ParachuteDeployed, moduleIndex = 1 },
                new PartEvent { ut = 12, partPersistentId = 3u, eventType = PartEventType.ParachuteDestroyed, moduleIndex = 0 },
            };

            List<PartEvent> seeds = RecordingOptimizer.BuildTransientStateSeeds(events, 20.0);

            Assert.DoesNotContain(seeds, s => s.eventType == PartEventType.ParachuteDeployed);
        }

        [Fact]
        public void TryFindOpenParachuteAtUT_ReadsEachCanopy()
        {
            var rec = new Recording();
            rec.PartEvents.Add(new PartEvent { ut = 10, partPersistentId = 4u, eventType = PartEventType.ParachuteDeployed, moduleIndex = 0 });
            rec.PartEvents.Add(new PartEvent { ut = 10, partPersistentId = 4u, eventType = PartEventType.ParachuteCut, moduleIndex = 1 });

            Assert.True(IncompleteBallisticSceneExitFinalizer.TryFindOpenParachuteAtUT(rec, 11.0, out uint pid));
            Assert.Equal(4u, pid);

            rec.PartEvents.Add(new PartEvent { ut = 12, partPersistentId = 4u, eventType = PartEventType.Destroyed });
            Assert.False(IncompleteBallisticSceneExitFinalizer.TryFindOpenParachuteAtUT(rec, 13.0, out _));
        }

        #endregion

        #region Ghost spec

        private static ConfigNode PartConfig(bool procedural, string textureLibrary = "RealChute")
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", "RC_cone_double");
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", "RealChuteModule");
            ConfigNode main = module.AddNode("PARACHUTE");
            main.AddValue("capName", "mains_packing_bag");
            main.AddValue("parachuteName", "RC_triple_canopy");
            main.AddValue("preDeploymentAnimation", "RC_triple_chute_semi_deploy");
            main.AddValue("deploymentAnimation", "RC_triple_chute_full_deploy");
            main.AddValue("forcedOrientation", "30");
            ConfigNode drogue = module.AddNode("PARACHUTE");
            drogue.AddValue("capName", "cone");
            drogue.AddValue("parachuteName", "RC_canopy2");
            if (procedural)
            {
                ConfigNode pc = part.AddNode("MODULE");
                pc.AddValue("name", "ProceduralChute");
                pc.AddValue("textureLibrary", textureLibrary);
                pc.AddNode("SIZE").AddValue("size", "1, 1, 1");
                pc.AddNode("SIZE").AddValue("size", "2, 2, 2");
            }
            return part;
        }

        [Fact]
        public void Read_ConfigNamesFirst_SnapshotNumbersOver_DefaultsElsewhere()
        {
            var snap = new ConfigNode("PART");
            ConfigNode module = snap.AddNode("MODULE");
            module.AddValue("name", "RealChuteModule");
            module.AddValue("reverseOrientation", "True");
            ConfigNode main = module.AddNode("PARACHUTE");
            main.AddValue("parachuteName", "RC_canopy");
            main.AddValue("baseParachuteName", "RC_triple_canopy");
            main.AddValue("preDeploymentSpeed", "3.5");
            main.AddValue("deploymentSpeed", "8");
            main.AddValue("deployedDiameter", "12.5");
            main.AddValue("depState", "predeployed");
            ConfigNode drogue = module.AddNode("PARACHUTE");
            drogue.AddValue("depState", "STOWED");
            ConfigNode procedural = snap.AddNode("MODULE");
            procedural.AddValue("name", "ProceduralChute");
            procedural.AddValue("size", "1");
            procedural.AddValue("originalSize", "(1.5, 1.5, 1.5)");

            RealChuteGhostSpec spec = RealChuteGhostSpecReader.Read(PartConfig(true), snap);

            Assert.NotNull(spec);
            Assert.True(spec.reverseOrientation);
            Assert.Equal(2, spec.canopies.Count);
            RealChuteCanopySpec c0 = spec.canopies[0];
            Assert.Equal("RC_triple_canopy", c0.nameCandidates[0].canopyName);
            Assert.Equal("config", c0.nameCandidates[0].source);
            Assert.Contains(c0.nameCandidates, n => n.canopyName == "RC_canopy" && n.source == "snapshot");
            Assert.Equal(3.5f, c0.preDeploymentSeconds);
            Assert.Equal(8f, c0.deploymentSeconds);
            Assert.Equal(12.5f, c0.deployedDiameter);
            Assert.Equal(30f, c0.forcedOrientationDeg);
            Assert.Equal("PREDEPLOYED", c0.depState);
            RealChuteCanopySpec c1 = spec.canopies[1];
            Assert.Equal("RC_canopy2", c1.nameCandidates[0].canopyName);
            Assert.Equal("semiDeploy", c1.nameCandidates[0].preDeploymentAnimation);
            Assert.Equal("fullyDeploy", c1.nameCandidates[0].deploymentAnimation);
            Assert.Equal(2f, c1.preDeploymentSeconds);
            Assert.Equal(6f, c1.deploymentSeconds);
            Assert.True(spec.hasProceduralChute);
            Assert.Equal("RealChute", spec.textureLibrary);
            Assert.Equal(2, spec.sizes.Count);
            Assert.True(RealChuteGhostSpecReader.TryResolveCaseScale(spec, out Vector3 caseScale));
            Near(3f, caseScale.x);
            Near(3f, caseScale.y);
        }

        // catches: the size stock saves with brackets taken for a missing one, so that a chute whose case has
        // another size than the prefab's is drawn at the prefab's.
        [Theory]
        [InlineData("(0.75, 1.5, 0.75)", true)]
        [InlineData(" (0.75, 1.5, 0.75) ", true)]
        [InlineData("0.75,1.5,0.75", true)]
        [InlineData("(0.75, 1.5)", false)]
        [InlineData("(0.75, NaN, 0.75)", false)]
        [InlineData("()", false)]
        [InlineData("", false)]
        public void TryParseVector3_ReadsBothFormsKspWrites(string raw, bool expected)
        {
            Assert.Equal(expected, RealChuteGhostSpecReader.TryParseVector3(raw, out Vector3 v));
            if (!expected) return;
            Assert.Equal(new Vector3(0.75f, 1.5f, 0.75f), v);
        }

        [Fact]
        public void Read_NoRealChuteModule_IsNull()
        {
            var part = new ConfigNode("PART");
            part.AddNode("MODULE").AddValue("name", "ModuleParachute");
            Assert.Null(RealChuteGhostSpecReader.Read(part, null));
            Assert.Null(RealChuteGhostSpecReader.Read(null, null));
        }

        [Fact]
        public void ResolveCaseScale_UninitiatedOriginalSize_DrawsTheVabSizeNeverZero()
        {
            var spec = new RealChuteGhostSpec { sizeIndex = 1, originalSizeRead = true, originalSize = Vector3.zero };
            spec.sizes.Add(Vector3.one);
            spec.sizes.Add(new Vector3(2f, 3f, 2f));
            var prefabRoot = new Vector3(0.75f, 0.75f, 0.75f);

            // Zero originalSize: RealChute's flight Update would scale the case to zero; the
            // ghost takes the prefab model root times the picked SIZE.
            Assert.True(RealChuteGhostSpecReader.IsUninitiatedOriginalSize(spec));
            Assert.Equal(RealChuteCaseScaleSource.PrefabRoot,
                RealChuteGhostSpecReader.ResolveCaseScale(spec, prefabRoot, out Vector3 s));
            Near(1.5f, s.x);
            Near(2.25f, s.y);

            // Missing originalSize and an unread size: RealChute's default size 0.
            spec.originalSizeRead = false;
            spec.sizeIndex = -1;
            Assert.Equal(RealChuteCaseScaleSource.PrefabRoot,
                RealChuteGhostSpecReader.ResolveCaseScale(spec, prefabRoot, out s));
            Near(0.75f, s.y);

            // A size past the config's SIZEs, or a single SIZE, leaves the model alone.
            spec.sizeIndex = 7;
            Assert.Equal(RealChuteCaseScaleSource.None, RealChuteGhostSpecReader.ResolveCaseScale(spec, prefabRoot, out s));
            Assert.Equal(Vector3.one, s);
            spec.sizeIndex = 0;
            spec.sizes.RemoveAt(1);
            Assert.Equal(RealChuteCaseScaleSource.None, RealChuteGhostSpecReader.ResolveCaseScale(spec, prefabRoot, out _));

            // An initiated originalSize is RealChute's own scale.
            spec.sizes.Add(new Vector3(2f, 2f, 2f));
            spec.sizeIndex = 1;
            spec.originalSizeRead = true;
            spec.originalSize = new Vector3(0.5f, 0.5f, 0.5f);
            Assert.False(RealChuteGhostSpecReader.IsUninitiatedOriginalSize(spec));
            Assert.Equal(RealChuteCaseScaleSource.OriginalSize,
                RealChuteGhostSpecReader.ResolveCaseScale(spec, prefabRoot, out s));
            Near(1f, s.x);
        }

        [Fact]
        public void TryResolveCaseScale_OneSizeOrUnreadOriginal_LeavesTheModel()
        {
            var spec = new RealChuteGhostSpec { sizeIndex = 0, originalSizeRead = true, originalSize = Vector3.one };
            spec.sizes.Add(Vector3.one);
            Assert.False(RealChuteGhostSpecReader.TryResolveCaseScale(spec, out _));
            spec.sizes.Add(new Vector3(2f, 2f, 2f));
            spec.originalSizeRead = false;
            Assert.False(RealChuteGhostSpecReader.TryResolveCaseScale(spec, out _));
            spec.originalSizeRead = true;
            spec.sizeIndex = 5;
            Assert.False(RealChuteGhostSpecReader.TryResolveCaseScale(spec, out _));
            spec.sizeIndex = 1;
            Assert.True(RealChuteGhostSpecReader.TryResolveCaseScale(spec, out Vector3 s));
            Near(2f, s.z);
        }

        [Fact]
        public void CanopyScale_IsRealChutesDiameterRatio()
        {
            // One canopy: the deployed diameter over the reference diameter.
            Near(25f / 8.082f, RealChuteGhostSpecReader.CanopyScale(25f, 1, 8.082f));
            // Two canopies share the area: diameter / sqrt(2).
            Near(25f / (float)Math.Sqrt(2.0) / 8.082f, RealChuteGhostSpecReader.CanopyScale(25f, 2, 8.082f));
            Assert.True(float.IsNaN(RealChuteGhostSpecReader.CanopyScale(25f, 1, -1f)));
            Assert.True(float.IsNaN(RealChuteGhostSpecReader.CanopyScale(25f, 0, 8f)));
        }

        [Fact]
        public void UsesModuleCanopyScale_OnlyProceduralWithoutLibrary()
        {
            Assert.True(RealChuteGhostSpecReader.UsesModuleCanopyScale(true, false, 8.082f, 2));
            Assert.False(RealChuteGhostSpecReader.UsesModuleCanopyScale(true, true, 8.082f, 2));
            Assert.False(RealChuteGhostSpecReader.UsesModuleCanopyScale(false, false, 8.082f, 2));
            Assert.False(RealChuteGhostSpecReader.UsesModuleCanopyScale(true, false, -1f, 2));
        }

        [Fact]
        public void StageSeconds_IsTheCraftsSecondsCapped()
        {
            Assert.Equal(2f, RealChuteGhostSpecReader.StageSeconds(2f, GhostPlaybackLogic.MaxCanopyStageSeconds));
            Assert.Equal(GhostPlaybackLogic.MaxCanopyStageSeconds, RealChuteGhostSpecReader.StageSeconds(600f, GhostPlaybackLogic.MaxCanopyStageSeconds));
            Assert.True(float.IsNaN(RealChuteGhostSpecReader.StageSeconds(0f, GhostPlaybackLogic.MaxCanopyStageSeconds)));
            Assert.True(float.IsNaN(RealChuteGhostSpecReader.StageSeconds(float.NaN, GhostPlaybackLogic.MaxCanopyStageSeconds)));
            Assert.Equal(0f, RealChuteGhostSpecReader.AimRateDegPerSec(90f));
        }

        [Fact]
        public void AimForward_DragPlusForcedTilt_ReverseFlips()
        {
            Vector3 drag = new Vector3(0f, 1f, 0f);
            Vector3 orient = RealChuteGhostSpecReader.ForcedVector(new Vector3(1f, 0f, 0f), Vector3.zero, 45f);
            Near(1f, orient.x);
            Near(0f, orient.y);

            Assert.True(RealChuteGhostSpecReader.TryResolveAimForward(drag, orient, false, out Vector3 f));
            Near(1f / (float)Math.Sqrt(2.0), f.x);
            Near(1f / (float)Math.Sqrt(2.0), f.y);
            Assert.True(RealChuteGhostSpecReader.TryResolveAimForward(drag, Vector3.zero, true, out Vector3 r));
            Near(-1f, r.y);
            Assert.False(RealChuteGhostSpecReader.TryResolveAimForward(Vector3.zero, Vector3.zero, false, out _));
            Assert.Equal(Vector3.zero, RealChuteGhostSpecReader.ForcedVector(Vector3.zero, Vector3.zero, 30f));
        }

        [Fact]
        public void StageEndPose_KeepsAnAimedRealChuteCanopysRoll()
        {
            // RealChute's clips leave the rotation to FollowDragDirection, whose up is the
            // canopy's own: an aimed canopy keeps its roll through a clip's end.
            Assert.False(GhostPlaybackLogic.StageEndPoseWritesRotation(true, CanopyPoseStage.SemiDeployed));
            Assert.False(GhostPlaybackLogic.StageEndPoseWritesRotation(true, CanopyPoseStage.Deployed));
            // The first opening from packed starts from the canopy's rest pose.
            Assert.True(GhostPlaybackLogic.StageEndPoseWritesRotation(true, CanopyPoseStage.Stowed));
            // Stock's aim takes its up from the part, so stock keeps the write.
            Assert.True(GhostPlaybackLogic.StageEndPoseWritesRotation(false, CanopyPoseStage.Deployed));
            Assert.True(GhostPlaybackLogic.StageEndPoseWritesRotation(false, CanopyPoseStage.SemiDeployed));
            Assert.True(GhostPlaybackLogic.StageEndPoseWritesRotation(false, CanopyPoseStage.Stowed));
        }

        [Fact]
        public void AimSeed_UpDownThePartOnAnUprightFall_HasNoRoll()
        {
            // A swapped-in library canopy rests turned -90 about X twice (its root takes the old
            // canopy's turn, the canopy its own inside it): its up points down the part, while an
            // upright fall aims it up the part.
            Vector3 aim = new Vector3(0f, 1f, 0f);
            double down = RealChuteGhostSpecReader.AimUpAngleDeg(aim, new Vector3(0f, -1f, 0f));
            Assert.True(Math.Abs(down - 180.0) < 1e-6);
            Assert.True(RealChuteGhostSpecReader.IsAimRollUndefined(down));
            // A prefab canopy turned once: its up is the part's -Z, square to the aim.
            double square = RealChuteGhostSpecReader.AimUpAngleDeg(aim, new Vector3(0f, 0f, -1f));
            Assert.True(Math.Abs(square - 90.0) < 1e-6);
            Assert.False(RealChuteGhostSpecReader.IsAimRollUndefined(square));
            // Within the band either way, and the degenerate inputs.
            Assert.True(RealChuteGhostSpecReader.IsAimRollUndefined(
                RealChuteGhostSpecReader.AimUpAngleDeg(aim, new Vector3(0.01f, 1f, 0f))));
            Assert.False(RealChuteGhostSpecReader.IsAimRollUndefined(
                RealChuteGhostSpecReader.AimUpAngleDeg(aim, new Vector3(0.1f, 1f, 0f))));
            Assert.True(double.IsNaN(RealChuteGhostSpecReader.AimUpAngleDeg(Vector3.zero, aim)));
            Assert.True(RealChuteGhostSpecReader.IsAimRollUndefined(double.NaN));
        }

        [Theory]
        [InlineData(1, 1, false)]
        [InlineData(2, 1, false)]
        [InlineData(2, 2, true)]
        [InlineData(3, 2, true)]
        public void ForcedTiltApplies_NeedsSeveralOpenCanopies(int canopies, int open, bool expected)
        {
            Assert.Equal(expected, RealChuteGhostSpecReader.ForcedTiltApplies(canopies, open));
        }

        [Fact]
        public void ClipAnimatesCanopyRootScale_ReadsTheCurvesAgainstRest()
        {
            var still = new CanopySample
            {
                restScale = Vector3.one,
                deployedInModelFrame = true,
                dScale = Vector3.one,
                deployedCurve = new CanopyGrowthCurve { durationSeconds = 1f, scale = new[] { Vector3.one, Vector3.one } }
            };
            Assert.False(GhostVisualBuilder.ClipAnimatesCanopyRootScale(still));

            var growing = new CanopySample
            {
                restScale = Vector3.zero,
                deployedInModelFrame = true,
                dScale = Vector3.one,
                deployedCurve = new CanopyGrowthCurve { durationSeconds = 1f, scale = new[] { Vector3.zero, Vector3.one } }
            };
            Assert.True(GhostVisualBuilder.ClipAnimatesCanopyRootScale(growing));
        }

        [Fact]
        public void ApplyUniformCanopyScale_WritesBothStagesAndCurves()
        {
            var info = new ParachuteGhostInfo
            {
                semiGrowth = new CanopyGrowthCurve { scale = new[] { Vector3.one, Vector3.one } },
                deployedGrowth = new CanopyGrowthCurve { scale = new[] { Vector3.one, Vector3.one, Vector3.one } }
            };
            var s = new Vector3(2f, 2f, 2f);
            GhostVisualBuilder.ApplyUniformCanopyScale(info, s);
            Assert.Equal(s, info.semiDeployedCanopyScale);
            Assert.Equal(s, info.deployedCanopyScale);
            Assert.All(info.semiGrowth.scale, v => Assert.Equal(s, v));
            Assert.All(info.deployedGrowth.scale, v => Assert.Equal(s, v));
        }

        #endregion

        #region Playback routing and growth

        [Fact]
        public void TryGetParachuteInfo_RoutesByCanopy_StockKeepsCanopyZero()
        {
            var stock = new ParachuteGhostInfo { partPersistentId = 1u };
            var rc0 = new ParachuteGhostInfo { partPersistentId = 2u, canopyIndex = 0, isRealChute = true };
            var rc1 = new ParachuteGhostInfo { partPersistentId = 2u, canopyIndex = 1, isRealChute = true };
            Dictionary<ulong, ParachuteGhostInfo> dict = GhostPlaybackLogic.BuildParachuteInfoDict(
                new List<ParachuteGhostInfo> { stock, rc0, rc1 });

            Assert.True(GhostPlaybackLogic.TryGetParachuteInfo(dict, 2u, 1, out ParachuteGhostInfo got1));
            Assert.Same(rc1, got1);
            Assert.True(GhostPlaybackLogic.TryGetParachuteInfo(dict, 2u, 0, out ParachuteGhostInfo got0));
            Assert.Same(rc0, got0);
            Assert.False(GhostPlaybackLogic.TryGetParachuteInfo(dict, 2u, 2, out _));
            Assert.True(GhostPlaybackLogic.TryGetParachuteInfo(dict, 1u, 0, out ParachuteGhostInfo s0));
            Assert.Same(stock, s0);
            // An unexpected index on a stock chute still reaches its one canopy.
            Assert.True(GhostPlaybackLogic.TryGetParachuteInfo(dict, 1u, 3, out ParachuteGhostInfo s3));
            Assert.Same(stock, s3);
        }

        [Fact]
        public void ResolveRealChuteDeployPlan_FromPacked_PlaysThePreClipFirst()
        {
            GhostPlaybackLogic.RealChuteDeployPlan plan = GhostPlaybackLogic.ResolveRealChuteDeployPlan(
                CanopyPoseStage.Stowed, true, true, CanopyPoseStage.Stowed, double.NaN, 2f, 100.0, out double start);
            Assert.Equal(GhostPlaybackLogic.RealChuteDeployPlan.SemiThenDeployed, plan);
            Assert.Equal(102.0, start, 6);
        }

        [Fact]
        public void ResolveRealChuteDeployPlan_DuringThePreClip_ChainsAfterIt()
        {
            GhostPlaybackLogic.RealChuteDeployPlan plan = GhostPlaybackLogic.ResolveRealChuteDeployPlan(
                CanopyPoseStage.SemiDeployed, true, true, CanopyPoseStage.SemiDeployed, 99.0, 2f, 100.0, out double start);
            Assert.Equal(GhostPlaybackLogic.RealChuteDeployPlan.ChainAfterSemi, plan);
            Assert.Equal(101.0, start, 6);
        }

        [Fact]
        public void ResolveRealChuteDeployPlan_AfterThePreClipOrForASeed_DeploysNow()
        {
            Assert.Equal(GhostPlaybackLogic.RealChuteDeployPlan.DeployedNow,
                GhostPlaybackLogic.ResolveRealChuteDeployPlan(
                    CanopyPoseStage.SemiDeployed, true, true, CanopyPoseStage.Stowed, 90.0, 2f, 100.0, out double s1));
            Assert.Equal(100.0, s1, 6);
            Assert.Equal(GhostPlaybackLogic.RealChuteDeployPlan.DeployedNow,
                GhostPlaybackLogic.ResolveRealChuteDeployPlan(
                    CanopyPoseStage.Stowed, false, true, CanopyPoseStage.Stowed, double.NaN, 2f, 100.0, out _));
            Assert.Equal(GhostPlaybackLogic.RealChuteDeployPlan.DeployedNow,
                GhostPlaybackLogic.ResolveRealChuteDeployPlan(
                    CanopyPoseStage.Stowed, true, false, CanopyPoseStage.Stowed, double.NaN, float.NaN, 100.0, out _));
        }

        private static CanopyGrowthCurve Curve(float seconds)
            => new CanopyGrowthCurve
            {
                durationSeconds = seconds,
                scale = new[] { Vector3.zero, Vector3.one },
                pos = new[] { Vector3.zero, Vector3.zero },
                rot = new[] { Quaternion.identity, Quaternion.identity }
            };

        [Fact]
        public void AdvanceCanopyGrowth_ChainedDeploy_HandsOverToTheFullClipAtItsUT()
        {
            var info = new ParachuteGhostInfo
            {
                isRealChute = true,
                semiDeployedSampled = true,
                semiGrowth = Curve(2f),
                deployedGrowth = Curve(6f),
                growthStage = CanopyPoseStage.SemiDeployed,
                growthStartUT = 100.0,
                chainedDeployedStartUT = 102.0
            };

            Assert.True(GhostPlaybackLogic.AdvanceCanopyGrowth(info, 101.0));
            Assert.Equal(CanopyPoseStage.SemiDeployed, info.growthStage);
            Assert.True(GhostPlaybackLogic.AdvanceCanopyGrowth(info, 105.0));
            Assert.Equal(CanopyPoseStage.Deployed, info.growthStage);
            Assert.Equal(102.0, info.growthStartUT, 6);
            Assert.True(double.IsNaN(info.chainedDeployedStartUT));
            Near(0.5f, info.growthProgress);
            Assert.False(GhostPlaybackLogic.AdvanceCanopyGrowth(info, 109.0));
            Assert.Equal(CanopyPoseStage.Stowed, info.growthStage);
        }

        [Fact]
        public void AdvanceCanopyGrowth_ChainedDeployWithNoFullClip_EndsOnTheChain()
        {
            var info = new ParachuteGhostInfo
            {
                isRealChute = true,
                semiGrowth = Curve(2f),
                growthStage = CanopyPoseStage.SemiDeployed,
                growthStartUT = 100.0,
                chainedDeployedStartUT = 102.0
            };
            Assert.False(GhostPlaybackLogic.AdvanceCanopyGrowth(info, 103.0));
            Assert.Equal(CanopyPoseStage.Stowed, info.growthStage);
            Assert.True(double.IsNaN(info.chainedDeployedStartUT));
        }

        [Fact]
        public void StopCanopyGrowth_ClearsAPendingChain()
        {
            var info = new ParachuteGhostInfo { growthStage = CanopyPoseStage.SemiDeployed, chainedDeployedStartUT = 5.0 };
            GhostPlaybackLogic.StopCanopyGrowth(info);
            Assert.True(double.IsNaN(info.chainedDeployedStartUT));
        }

        [Fact]
        public void ParachuteSettleSeconds_RealChuteAddsBothClips_StockTakesTheLonger()
        {
            var rc = new ParachuteGhostInfo { isRealChute = true, semiGrowth = Curve(2f), deployedGrowth = Curve(6f) };
            var stock = new ParachuteGhostInfo { semiGrowth = Curve(2f), deployedGrowth = Curve(6f) };
            Assert.Equal(8.0, GhostPlaybackLogic.ParachuteSettleSeconds(rc, 0.0), 6);
            Assert.Equal(6.0, GhostPlaybackLogic.ParachuteSettleSeconds(stock, 0.0), 6);
        }

        [Fact]
        public void CountOpenRealChuteCanopies_CountsShownCanopiesOfThePart()
        {
            var state = new GhostPlaybackState
            {
                parachuteInfos = GhostPlaybackLogic.BuildParachuteInfoDict(new List<ParachuteGhostInfo>
                {
                    new ParachuteGhostInfo { partPersistentId = 2u, canopyIndex = 0, isRealChute = true, shownStage = CanopyPoseStage.Deployed },
                    new ParachuteGhostInfo { partPersistentId = 2u, canopyIndex = 1, isRealChute = true, shownStage = CanopyPoseStage.SemiDeployed },
                    new ParachuteGhostInfo { partPersistentId = 2u, canopyIndex = 2, isRealChute = true, shownStage = CanopyPoseStage.Stowed },
                    new ParachuteGhostInfo { partPersistentId = 3u, canopyIndex = 0, isRealChute = true, shownStage = CanopyPoseStage.Deployed },
                })
            };
            Assert.Equal(2, GhostPlaybackLogic.CountOpenRealChuteCanopies(state, 2u));
            Assert.True(GhostPlaybackLogic.GhostHasRealChuteCanopies(state, 3u));
            Assert.False(GhostPlaybackLogic.GhostHasRealChuteCanopies(state, 4u));
        }

        #endregion
    }
}
