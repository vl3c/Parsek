using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Unit tests for the B9 rewindable-tree fixture generator (RewindB9Fixture +
    /// the ScenarioWriter REWIND_POINTS / RP-sidecar additions). Each test names the
    /// re-fly prerequisite it guards so a fixture regression that would make
    /// CanInvoke decline in-game (missing sidecar, wrong pid, non-null session id)
    /// reds here headlessly instead.
    /// </summary>
    [Collection("Sequential")]
    public class RewindB9FixtureTests : IDisposable
    {
        // Minimal stock save skeleton with a FLIGHTSTATE anchor
        // (ScenarioWriter.InjectIntoSave inserts the ParsekScenario before it).
        private const string FakeSave =
            "GAME\n{\n" +
            "\tFLIGHTSTATE\n\t{\n\t\tversion = 1.12.5\n\t}\n" +
            "}\n";

        // The MergeState round-trip / Unfinished-Flight cells below drive
        // RecordingStore + ParsekScenario statics, so this class now carries the
        // house shared-static contract ([Collection("Sequential")] + explicit
        // resets on both ends). The pure fixture-shape cells are unaffected.
        private readonly bool priorParsekLogSuppress;
        private readonly bool priorStoreSuppress;

        public RewindB9FixtureTests()
        {
            priorParsekLogSuppress = ParsekLog.SuppressLogging;
            priorStoreSuppress = RecordingStore.SuppressLogging;

            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = priorParsekLogSuppress;
            RecordingStore.SuppressLogging = priorStoreSuppress;
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        [Fact]
        public void BuildRewindPoint_HasFixedIdNullSessionAndQuicksavePath()
        {
            RewindPoint rp = RewindB9Fixture.BuildRewindPoint(splitUt: 1000.0);

            // Prereq 1: a fixed, known id a spec cites verbatim, with a quicksave
            // path under Parsek/RewindPoints/ (what CanInvoke probes on disk).
            Assert.Equal("rp_b9_root", rp.RewindPointId);
            Assert.Equal(
                RecordingPaths.BuildRewindPointRelativePath("rp_b9_root"),
                rp.QuicksaveFilename);

            // Prereq 2: CreatingSessionId null so LoadTimeSweep keeps it as a
            // durable split point rather than discarding a session-scoped RP.
            Assert.Null(rp.CreatingSessionId);
            Assert.False(rp.Corrupted);
            Assert.Equal(RewindB9Fixture.UpperSlotIndex, rp.FocusSlotIndex);
            Assert.Equal(1000.0, rp.UT);
        }

        [Fact]
        public void BuildRewindPoint_TwoControllableChildSlots()
        {
            RewindPoint rp = RewindB9Fixture.BuildRewindPoint(splitUt: 0.0);

            Assert.Equal(2, rp.ChildSlots.Count);

            ChildSlot upper = rp.ChildSlots.Single(s => s.SlotIndex == RewindB9Fixture.UpperSlotIndex);
            Assert.Equal(RewindB9Fixture.UpperRecordingId, upper.OriginChildRecordingId);
            Assert.True(upper.Controllable);

            ChildSlot booster = rp.ChildSlots.Single(s => s.SlotIndex == RewindB9Fixture.BoosterSlotIndex);
            Assert.Equal(RewindB9Fixture.BoosterRecordingId, booster.OriginChildRecordingId);
            Assert.True(booster.Controllable);

            // slot=1 (the InvokeRewind target) is the crashed booster.
            Assert.Equal(1, RewindB9Fixture.BoosterSlotIndex);
        }

        [Fact]
        public void BuildRewindPoint_PidSlotMapMatchesInjectedRecordingPids()
        {
            RewindPoint rp = RewindB9Fixture.BuildRewindPoint(splitUt: 0.0);

            // Prereq 3: the PidSlotMap keys are the SAME synthetic vessel pids the
            // injected recordings carry (ScenarioWriter derives both via the same
            // FNV-1a hash), so slot resolution finds the staged children.
            uint upperPid = ScenarioWriter.DeriveVesselPersistentId(RewindB9Fixture.UpperRecordingId);
            uint boosterPid = ScenarioWriter.DeriveVesselPersistentId(RewindB9Fixture.BoosterRecordingId);

            Assert.Equal(RewindB9Fixture.UpperSlotIndex, rp.PidSlotMap[upperPid]);
            Assert.Equal(RewindB9Fixture.BoosterSlotIndex, rp.PidSlotMap[boosterPid]);
            Assert.Equal(2, rp.PidSlotMap.Count);
        }

        [Fact]
        public void Inject_EmitsRewindPointsBlockAndRoundTrips()
        {
            var writer = new ScenarioWriter();
            RewindB9Fixture.PopulateWriter(writer, baseUT: 0.0);

            ConfigNode scenario = writer.BuildScenarioNode();
            ConfigNode rewindPoints = scenario.GetNode("REWIND_POINTS");
            Assert.NotNull(rewindPoints);

            ConfigNode[] points = rewindPoints.GetNodes("POINT");
            Assert.Single(points);

            // Round-trip through the SAME loader ParsekScenario uses, so the fixture
            // node shape is proven load-compatible with the live path.
            RewindPoint loaded = RewindPoint.LoadFrom(points[0]);
            Assert.Equal("rp_b9_root", loaded.RewindPointId);
            Assert.Null(loaded.CreatingSessionId);
            Assert.Equal(2, loaded.ChildSlots.Count);
            uint boosterPid = ScenarioWriter.DeriveVesselPersistentId(RewindB9Fixture.BoosterRecordingId);
            Assert.Equal(RewindB9Fixture.BoosterSlotIndex, loaded.PidSlotMap[boosterPid]);
        }

        [Fact]
        public void Inject_TreeCarriesCrashedBoosterSibling()
        {
            var writer = new ScenarioWriter();
            RewindB9Fixture.PopulateWriter(writer, baseUT: 0.0);

            string serialized = writer.SerializeConfigNode(writer.BuildScenarioNode(), "SCENARIO");

            // The crashed booster sibling carries TerminalState.Destroyed (=4).
            Assert.Contains("vesselName = B9 Booster A", serialized);
            Assert.Contains(
                "terminalState = " + ((int)TerminalState.Destroyed).ToString(CultureInfo.InvariantCulture),
                serialized);

            // Its serialized vesselPersistentId is exactly the pid the RP's
            // PidSlotMap keys on (proves the slot map matches the recording).
            uint boosterPid = ScenarioWriter.DeriveVesselPersistentId(RewindB9Fixture.BoosterRecordingId);
            Assert.Contains(
                "vesselPersistentId = " + boosterPid.ToString(CultureInfo.InvariantCulture),
                serialized);
        }

        // =====================================================================
        // R7-FIXTURE-GAPS gap 2: authored MergeState + the Unfinished Flight it
        // unlocks. Both cells fail on the pre-fix fixture (no mergeState key ->
        // Immutable -> `sealedTipClosed`), which is what made
        // UnfinishedFlightsRenderingAndNoHide / InvokeRPStripAndActivate skip on
        // every committed preset.
        // =====================================================================

        [Fact]
        public void Inject_BoosterMergeStateRoundTripsThroughTheProductionCodec()
        {
            var writer = new ScenarioWriter();
            RewindB9Fixture.PopulateWriter(writer, baseUT: 0.0);

            ConfigNode scenario = writer.BuildScenarioNode();

            // Wire format: exactly the key RecordingTreeRecordCodec
            // .SaveRewindToStagingMergeState writes - `mergeState = <enum name>`,
            // written ONLY for the non-default state, so the crashed booster is
            // the single occurrence across the three-recording tree.
            string serialized = writer.SerializeConfigNode(scenario, "SCENARIO");
            Assert.Contains("mergeState = CommittedProvisional", serialized);
            Assert.Equal(
                1,
                serialized.Split(new[] { "mergeState = " }, StringSplitOptions.None).Length - 1);

            // Read back through the SAME loader ParsekScenario uses
            // (RecordingTree.Load -> RecordingTreeRecordCodec.LoadRecordingFrom),
            // so the assertion is on the production parse, not on the writer's
            // own idea of what it wrote.
            RecordingTree tree = LoadInjectedTree(scenario);
            Assert.Equal(
                MergeState.CommittedProvisional,
                tree.Recordings[RewindB9Fixture.BoosterRecordingId].MergeState);

            // The other two rows keep the codec's key-absent default. This is the
            // half that keeps the change opt-in: a preset row that never calls
            // WithMergeState must serialize exactly as it did before.
            Assert.Equal(
                MergeState.Immutable,
                tree.Recordings[RewindB9Fixture.UpperRecordingId].MergeState);
            Assert.Equal(
                MergeState.Immutable,
                tree.Recordings[RewindB9Fixture.RootRecordingId].MergeState);
        }

        [Fact]
        public void Inject_CrashedBoosterClassifiesAsOpenUnfinishedFlight()
        {
            var writer = new ScenarioWriter();
            RewindB9Fixture.PopulateWriter(writer, baseUT: 0.0);
            ConfigNode scenario = writer.BuildScenarioNode();

            RecordingTree tree = LoadInjectedTree(scenario);
            RewindPoint rp = LoadInjectedRewindPoint(scenario);

            RecordingStore.CommittedTrees.Add(tree);
            MakeScenario(rp);

            Recording booster = tree.Recordings[RewindB9Fixture.BoosterRecordingId];
            Recording upper = tree.Recordings[RewindB9Fixture.UpperRecordingId];

            // The whole point of gap 2: an injected corpus can now satisfy
            // EffectiveState.IsUnfinishedFlight, so the two in-game Rewind cells
            // that gate on UnfinishedFlightsGroup.ComputeMembers() being non-empty
            // have material to run against.
            Assert.True(EffectiveState.IsUnfinishedFlight(booster));

            // The surviving upper stage must NOT surface: it is the RP's focus
            // slot with a stable Orbiting terminal, which the classifier closes as
            // `stableTerminalFocusSlot`. A fixture that surfaced both slots would
            // be asserting a shape the product never produces.
            Assert.False(EffectiveState.IsUnfinishedFlight(upper));

            // Negative control - this is what pins the AUTHORED key as the
            // load-bearing bit rather than an incidental one. With the pre-fix
            // Immutable value (and nothing else changed) the same recording is a
            // CLOSED slot: UnfinishedFlightClassifier.IsSlotEffectiveTipOpen admits
            // only CommittedProvisional.
            booster.MergeState = MergeState.Immutable;
            EffectiveState.ResetCachesForTesting();
            Assert.False(EffectiveState.IsUnfinishedFlight(booster));
        }

        private static RecordingTree LoadInjectedTree(ConfigNode scenario)
        {
            ConfigNode[] treeNodes = scenario.GetNodes("RECORDING_TREE");
            Assert.Single(treeNodes);
            return RecordingTree.Load(treeNodes[0]);
        }

        private static RewindPoint LoadInjectedRewindPoint(ConfigNode scenario)
        {
            ConfigNode rewindPoints = scenario.GetNode("REWIND_POINTS");
            Assert.NotNull(rewindPoints);
            ConfigNode[] points = rewindPoints.GetNodes("POINT");
            Assert.Single(points);
            return RewindPoint.LoadFrom(points[0]);
        }

        private static void MakeScenario(RewindPoint rp)
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint> { rp },
                ActiveReFlySessionMarker = null,
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            scenario.BumpTombstoneStateVersion();
            EffectiveState.ResetCachesForTesting();
        }

        [Fact]
        public void Inject_WritesRpQuicksaveSidecarAtRewindPointsPath()
        {
            string tempDir = Path.Combine(
                Path.GetTempPath(), "parsek_rewind_b9_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string savePath = Path.Combine(tempDir, "persistent.sfs");
                string tempPath = savePath + ".tmp";
                File.WriteAllText(savePath, FakeSave);

                var writer = new ScenarioWriter().WithV3Format();
                RewindB9Fixture.PopulateWriter(writer, baseUT: 0.0);
                writer.InjectIntoSaveFile(savePath, tempPath);
                File.Copy(tempPath, savePath, overwrite: true);
                File.Delete(tempPath);

                // Prereq 1 on disk: the RP quicksave sidecar exists at the exact
                // path RewindInvoker.CanInvoke resolves and File.Exists-checks.
                string sidecar = Path.Combine(
                    tempDir, "Parsek", "RewindPoints", "rp_b9_root.sfs");
                Assert.True(File.Exists(sidecar), $"RP sidecar missing: {sidecar}");

                // B1 contract: the sidecar carries one controllable VESSEL per child
                // slot, each stamped with the persistentId the slot's PidSlotMap
                // references, so the re-fly pre-load scrub / post-load strip keep the
                // selected slot instead of stripping everything and failing Activate.
                ConfigNode loaded = ConfigNode.Load(sidecar);
                ConfigNode game = loaded.GetNode("GAME") ?? loaded;
                ConfigNode flightState = game.GetNode("FLIGHTSTATE");
                Assert.NotNull(flightState);

                ConfigNode[] vessels = flightState.GetNodes("VESSEL");
                Assert.Equal(2, vessels.Length); // one per controllable slot

                uint upperPid = ScenarioWriter.DeriveVesselPersistentId(RewindB9Fixture.UpperRecordingId);
                uint boosterPid = ScenarioWriter.DeriveVesselPersistentId(RewindB9Fixture.BoosterRecordingId);
                var sidecarPids = new System.Collections.Generic.HashSet<uint>();
                foreach (ConfigNode v in vessels)
                {
                    uint pid;
                    Assert.True(uint.TryParse(v.GetValue("persistentId"),
                        NumberStyles.Integer, CultureInfo.InvariantCulture, out pid));
                    sidecarPids.Add(pid);
                }
                // PidSlotMap pids == sidecar VESSEL pids == recording pids (triangle).
                Assert.Contains(upperPid, sidecarPids);
                Assert.Contains(boosterPid, sidecarPids);

                // activeVessel points at the focus slot's ordinal (slot 0 = upper).
                Assert.Equal("0", flightState.GetValue("activeVessel"));

                // The three recordings' sidecars also landed (tree is complete).
                string recDir = Path.Combine(tempDir, "Parsek", "Recordings");
                Assert.True(File.Exists(Path.Combine(recDir, RewindB9Fixture.BoosterRecordingId + ".prec")));
                Assert.Equal(3, writer.V3BuilderCount);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        // catches: the generator's compressed option (design-recorder-format-step.md 8.6.3) writing
        // other bytes than the plain fixture, leaving the plain name beside the .gz, or a .gz the
        // gate's deep parse cannot read.
        [Fact]
        public void Inject_CompressedOption_WritesTheSameSidecarAsSfsGz()
        {
            string tempDir = Path.Combine(
                Path.GetTempPath(), "parsek_rewind_b9_gz_" + Guid.NewGuid().ToString("N"));
            try
            {
                string Inject(string sub, bool compress)
                {
                    string dir = Path.Combine(tempDir, sub);
                    Directory.CreateDirectory(dir);
                    string savePath = Path.Combine(dir, "persistent.sfs");
                    string tempPath = savePath + ".tmp";
                    File.WriteAllText(savePath, FakeSave);
                    var writer = new ScenarioWriter().WithV3Format();
                    writer.CompressRewindPointQuicksaves = compress;
                    RewindB9Fixture.PopulateWriter(writer, baseUT: 0.0);
                    writer.InjectIntoSaveFile(savePath, tempPath);
                    return Path.Combine(dir, "Parsek", "RewindPoints", "rp_b9_root.sfs");
                }

                string plain = Inject("plain", compress: false);
                string logical = Inject("gz", compress: true);
                string gz = RewindFileContainer.CompressedPathFor(logical);

                Assert.False(File.Exists(logical), "the compressed option leaves no plain sidecar");
                Assert.True(File.Exists(gz), $"compressed RP sidecar missing: {gz}");
                Assert.Equal(File.ReadAllBytes(plain), RewindFileContainer.ReadPlainBytes(gz));
                Assert.Equal(gz, RewindFileContainer.ResolveExisting(logical));

                RewindPoint rp = RewindB9Fixture.BuildRewindPoint(splitUt: 60.0);
                RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = _ => true;
                RewindInvoker.PreconditionResult ok =
                    RewindInvoker.PartLoaderPrecondition.Check(rp, gz);
                Assert.True(ok.Passed, ok.Reason);
            }
            finally
            {
                RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = null;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void Sidecar_DeepParsePassesWhenPartsResolve()
        {
            string tempDir = Path.Combine(
                Path.GetTempPath(), "parsek_rewind_b9_dp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = null;
            try
            {
                string savePath = Path.Combine(tempDir, "persistent.sfs");
                string tempPath = savePath + ".tmp";
                File.WriteAllText(savePath, FakeSave);

                var writer = new ScenarioWriter().WithV3Format();
                RewindB9Fixture.PopulateWriter(writer, baseUT: 0.0);
                writer.InjectIntoSaveFile(savePath, tempPath);
                File.Copy(tempPath, savePath, overwrite: true);
                File.Delete(tempPath);

                string sidecar = Path.Combine(
                    tempDir, "Parsek", "RewindPoints", "rp_b9_root.sfs");
                RewindPoint rp = RewindB9Fixture.BuildRewindPoint(splitUt: 60.0);

                // Deep-parse (PartLoaderPrecondition-shape): with every PART resolving,
                // the precondition passes. This proves the sidecar carries real PART
                // nodes the CanInvoke deep-parse gate inspects (not a vessel-less save).
                RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = _ => true;
                RewindInvoker.PreconditionResult ok =
                    RewindInvoker.PartLoaderPrecondition.Check(rp, sidecar);
                Assert.True(ok.Passed, ok.Reason);
                Assert.False(rp.Corrupted);

                // And with NO part resolving, it declines with a missing-parts reason -
                // confirming there ARE PART nodes to reject (a vessel-less sidecar would
                // pass vacuously with nothing to check).
                RewindPoint rp2 = RewindB9Fixture.BuildRewindPoint(splitUt: 60.0);
                RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = _ => false;
                RewindInvoker.PreconditionResult bad =
                    RewindInvoker.PartLoaderPrecondition.Check(rp2, sidecar);
                Assert.False(bad.Passed);
                Assert.Contains("Missing parts", bad.Reason ?? "");
            }
            finally
            {
                RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = null;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        // ============================================================
        // R1-EMPTY-PROVISIONAL discriminating experiment: the injected RP
        // sidecar must be PRODUCTION-SHAPED.
        //
        // A production RewindPoint is a full GamePersistence.SaveGame taken
        // mid-flight, so its .sfs carries the live tree as
        // RECORDING_TREE isActive=True (ParsekScenario.SaveActiveTreeIfAny,
        // ParsekScenario.cs:1856-1858). The injected sidecar never authored
        // one, so a fixture re-fly reached OnLoad with savedRecNodes=0 /
        // savedTreeRecs=0 / activeTreeRestoredFromSave=False and
        // TryRestoreActiveTreeNode's unconditional PopPendingTree eviction
        // never ran at all. R1 flight 3's diagnosis mistook that FIXTURE
        // divergence for a product defect. These cells keep the two shapes
        // from diverging again.
        // ============================================================

        [Fact]
        public void Inject_RpSidecarCarriesTheTreeAsAnActiveResumeNode()
        {
            string tempDir = Path.Combine(
                Path.GetTempPath(), "parsek_rewind_b9_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string savePath = Path.Combine(tempDir, "persistent.sfs");
                string tempPath = savePath + ".tmp";
                File.WriteAllText(savePath, FakeSave);

                var writer = new ScenarioWriter().WithV3Format();
                RewindB9Fixture.PopulateWriter(writer, baseUT: 0.0);
                writer.InjectIntoSaveFile(savePath, tempPath);
                File.Copy(tempPath, savePath, overwrite: true);
                File.Delete(tempPath);

                string sidecar = Path.Combine(
                    tempDir, "Parsek", "RewindPoints", "rp_b9_root.sfs");
                ConfigNode loaded = ConfigNode.Load(sidecar);
                ConfigNode game = loaded.GetNode("GAME") ?? loaded;

                ConfigNode parsekScenario = game.GetNodes("SCENARIO")
                    .FirstOrDefault(n => n.GetValue("name") == "ParsekScenario");
                Assert.NotNull(parsekScenario);

                ConfigNode[] treeNodes = parsekScenario.GetNodes("RECORDING_TREE");
                ConfigNode activeTree = treeNodes
                    .FirstOrDefault(n => n.GetValue("isActive") == "True");
                Assert.True(activeTree != null,
                    "RP sidecar must carry the RP's tree as an isActive=True resume node, "
                    + "the shape ParsekScenario.TryRestoreActiveTreeNode reads back and a "
                    + "production GamePersistence.SaveGame always writes");

                // Exactly one, so the sidecar never describes one tree twice.
                Assert.Single(treeNodes.Where(n => n.GetValue("isActive") == "True"));

                // It must be the tree that OWNS the RP's slots, pointed at the focus
                // slot's origin recording - otherwise the resume has no target.
                var recordingIds = activeTree.GetNodes("RECORDING")
                    .Select(n => n.GetValue("recordingId")).ToList();
                Assert.Contains(RewindB9Fixture.UpperRecordingId, recordingIds);
                Assert.Contains(RewindB9Fixture.BoosterRecordingId, recordingIds);
                Assert.Equal(RewindB9Fixture.UpperRecordingId,
                    activeTree.GetValue("activeRecordingId"));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void Inject_RpSidecarVesselGuidsAgreeWithRecordedVesselGuid()
        {
            string tempDir = Path.Combine(
                Path.GetTempPath(), "parsek_rewind_b9_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string savePath = Path.Combine(tempDir, "persistent.sfs");
                string tempPath = savePath + ".tmp";
                File.WriteAllText(savePath, FakeSave);

                var writer = new ScenarioWriter().WithV3Format();
                RewindB9Fixture.PopulateWriter(writer, baseUT: 0.0);
                writer.InjectIntoSaveFile(savePath, tempPath);
                File.Copy(tempPath, savePath, overwrite: true);
                File.Delete(tempPath);

                string sidecar = Path.Combine(
                    tempDir, "Parsek", "RewindPoints", "rp_b9_root.sfs");
                ConfigNode game = ConfigNode.Load(sidecar).GetNode("GAME");
                ConfigNode[] vessels = game.GetNode("FLIGHTSTATE").GetNodes("VESSEL");

                string boosterGuid = ScenarioWriter.DeriveVesselLaunchGuid(
                    RewindB9Fixture.BoosterRecordingId);
                string upperGuid = ScenarioWriter.DeriveVesselLaunchGuid(
                    RewindB9Fixture.UpperRecordingId);

                var sidecarGuids = vessels.Select(v => v.GetValue("pid")).ToList();
                Assert.Contains(boosterGuid, sidecarGuids);
                Assert.Contains(upperGuid, sidecarGuids);
                // Distinct recording ids must still give distinct vessel guids.
                Assert.NotEqual(boosterGuid, upperGuid);

                // And the injected recordings carry the SAME guid, so
                // QuickloadResumeMatchGuard.LaunchGuidConclusivelyDiffers is
                // satisfied-by-agreement rather than merely inconclusive.
                ConfigNode persistentGame = ConfigNode.Load(savePath).GetNode("GAME");
                ConfigNode scenario = persistentGame.GetNodes("SCENARIO")
                    .First(n => n.GetValue("name") == "ParsekScenario");
                ConfigNode booster = scenario.GetNodes("RECORDING_TREE")
                    .SelectMany(t => t.GetNodes("RECORDING"))
                    .First(r => r.GetValue("recordingId") == RewindB9Fixture.BoosterRecordingId);
                Assert.Equal(boosterGuid, booster.GetValue("recordedVesselGuid"));
                Assert.False(VesselLaunchIdentity.GuidsConclusivelyDiffer(
                    booster.GetValue("recordedVesselGuid"), boosterGuid));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void DeriveVesselLaunchGuid_IsDeterministicAndParsesAsAGuid()
        {
            string a = ScenarioWriter.DeriveVesselLaunchGuid("b9-booster-a");
            string b = ScenarioWriter.DeriveVesselLaunchGuid("b9-booster-a");
            Assert.Equal(a, b);
            Assert.NotEqual(a, ScenarioWriter.DeriveVesselLaunchGuid("b9-upper-b"));
            // KSP writes vessel pids in "N" (32 hex chars, no dashes).
            Assert.Equal(32, a.Length);
            Assert.True(Guid.TryParseExact(a, "N", out _));
        }
    }
}
