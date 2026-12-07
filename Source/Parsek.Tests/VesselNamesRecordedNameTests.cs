using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 10 (2026-12-07, design-vessel-and-mission-names.md 1.1 / 6.3): a
    /// recording never changes after it is made. A leg keeps the name it was recorded with
    /// (<see cref="Recording.RecordedVesselName"/>), the save writes that name under the
    /// existing <c>vesselName</c> key, and the display name a decision puts over it is
    /// re-derived from <see cref="VesselNameStore"/> after every load.
    /// </summary>
    [Collection("Sequential")]
    public class VesselNamesRecordedNameTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorStoreSuppress;

        private const string G1 = "11111111111111111111111111111111";
        private const string G2 = "22222222222222222222222222222222";

        public VesselNamesRecordedNameTests()
        {
            priorStoreSuppress = RecordingStore.SuppressLogging;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionStructureBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            VesselNameStore.NowUtProviderForTesting = () => 1000.0;
            DisplayNames.ResetSubscribersForTesting();
        }

        public void Dispose()
        {
            VesselNameStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = priorStoreSuppress;
            DisplayNames.ResetSubscribersForTesting();
            MissionStructureBuilder.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ---------------------------------------------------------------- builders

        private static Recording Rec(string id, string vessel, double start, double end,
            uint pid = 1, string guid = G1, bool debris = false)
        {
            var r = new Recording
            {
                RecordingId = id,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                TerminalStateValue = TerminalState.Orbiting,
                StartBodyName = "Kerbin",
                IsDebris = debris,
            };
            r.SetRecordedVesselName(vessel);
            return r;
        }

        private static RecordingTree Tree(string id, params Recording[] recs)
        {
            var tree = new RecordingTree { Id = id, TreeName = id, RootRecordingId = recs[0].RecordingId };
            foreach (Recording r in recs)
            {
                r.TreeId = id;
                tree.Recordings[r.RecordingId] = r;
            }
            return tree;
        }

        private static void UseUniverse(params RecordingTree[] trees)
        {
            VesselNameStore.TreesProviderForTesting = () => trees;
            VesselNameStore.LooseRecordingsProviderForTesting = () => new Recording[0];
        }

        private static ConfigNode SaveRec(Recording rec)
        {
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, rec);
            return node;
        }

        private static Recording LoadRec(ConfigNode node)
        {
            var rec = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, rec);
            return rec;
        }

        private static ConfigNode SaveStore()
        {
            var scenario = new ConfigNode("SCENARIO");
            VesselNameStore.Save(scenario);
            return scenario;
        }

        // ---------------------------------------------------------------- the Recording helpers

        [Fact]
        public void RecordedName_FallsBackToTheDisplayName_UntilADisplayWriteFreezesIt()
        {
            var rec = new Recording { VesselName = "Mission1" };
            Assert.Null(rec.RecordedVesselName);
            Assert.Equal("Mission1", rec.RecordedName);

            rec.SetDisplayVesselName("P1");
            Assert.Equal("P1", rec.VesselName);
            Assert.Equal("Mission1", rec.RecordedVesselName);

            rec.SetDisplayVesselName("Relay");
            Assert.Equal("Mission1", rec.RecordedName);

            rec.SetRecordedVesselName("Auto Debris");
            Assert.Equal("Auto Debris", rec.VesselName);
            Assert.Equal("Auto Debris", rec.RecordedName);

            var copy = new Recording();
            copy.CopyVesselNamesFrom(null);
            Assert.Equal("", copy.VesselName);
        }

        // ---------------------------------------------------------------- codec

        [Fact]
        public void Save_AfterADecision_WritesTheRecordedName_AndALoadReDerivesTheDisplayName()
        {
            Recording a1 = Rec("a1", "Mission1", 0, 100);
            Recording a2 = Rec("a2", "Mission1", 100, 200);
            RecordingTree t = Tree("T", a1, a2);
            UseUniverse(t);
            Assert.True(VesselNameStore.RecordParsekRename(a2, "P1", new[] { t }, out _));
            Assert.Equal("P1", a1.VesselName);
            Assert.Equal("Mission1", a1.RecordedVesselName);

            ConfigNode n1 = SaveRec(a1);
            ConfigNode n2 = SaveRec(a2);
            Assert.Equal("Mission1", n1.GetValue("vesselName"));
            Assert.Equal("Mission1", n2.GetValue("vesselName"));
            // The in-memory recording is unchanged by the save.
            Assert.Equal("P1", a1.VesselName);
            ConfigNode store = SaveStore();

            VesselNameStore.ResetForTesting();
            VesselNameStore.NowUtProviderForTesting = () => 1000.0;
            VesselNameStore.Load(store);
            Recording b1 = LoadRec(n1);
            Recording b2 = LoadRec(n2);
            Assert.Equal("Mission1", b1.VesselName);
            Assert.Equal("Mission1", b1.RecordedVesselName);
            RecordingTree reloaded = Tree("T", b1, b2);
            UseUniverse(reloaded);

            VesselNameStore.ApplyResult r = VesselNameStore.ApplyNamesForLoad("test-load");

            Assert.True(r.Ran);
            Assert.Equal(2, r.LegsRenamed);
            Assert.Equal("P1", b1.VesselName);
            Assert.Equal("P1", b2.VesselName);
            Assert.Equal("Mission1", b1.RecordedVesselName);
            // A second save writes the same bytes: the recording never changed.
            Assert.Equal("Mission1", SaveRec(b1).GetValue("vesselName"));
            Assert.Contains(logLines, l => l.Contains("[INFO][VesselNames]")
                && l.Contains("Recorded name backfill (test-load): decisions=1 captured=2 backfilled=0 alreadyRecorded=2 missingLeg=0 coveredWithoutCaptured=0"));
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][VesselNames]")
                && l.Contains("Apply pass (test-load):") && l.Contains("legsRenamed=2"));
        }

        [Fact]
        public void ApplyNamesForLoad_IsInertWithNoDecision_AndWritesNoLiveVessel()
        {
            Recording a1 = Rec("a1", "Mission1", 0, 100);
            UseUniverse(Tree("T", a1));
            VesselNameStore.ApplyResult r = VesselNameStore.ApplyNamesForLoad("test-load");
            Assert.False(r.Ran);
            Assert.DoesNotContain(logLines, l => l.Contains("Recorded name backfill"));
            Assert.DoesNotContain(logLines, l => l.Contains("Live write pass"));
        }

        [Fact]
        public void Backfill_OldShapeSave_TakesTheRecordedNameFromTheCapturedEntry()
        {
            // A save written before ruling 10: the leg's vesselName key holds the decision name,
            // and only CAPTURED remembers what the leg was recorded with.
            var scenario = new ConfigNode("SCENARIO");
            ConfigNode node = scenario.AddNode(VesselNameStore.NodeName);
            node.AddValue("nextSeq", "2");
            ConfigNode d = node.AddNode(VesselNameStore.DecisionNodeName);
            d.AddValue("seq", "1");
            d.AddValue("guid", G1);
            d.AddValue("name", "P1");
            d.AddValue("prior", "Mission1");
            d.AddValue("covered", "a1");
            ConfigNode captured = d.AddNode(VesselNameStore.CapturedNodeName);
            captured.AddValue("leg", "a1");
            captured.AddValue("name", "Mission1");
            VesselNameStore.Load(scenario);
            Recording a1 = Rec("a1", "P1", 0, 100);
            UseUniverse(Tree("T", a1));

            VesselNameStore.ApplyNamesForLoad("test-load");

            Assert.Equal("Mission1", a1.RecordedVesselName);
            Assert.Equal("P1", a1.VesselName);
            Assert.Equal("Mission1", SaveRec(a1).GetValue("vesselName"));
            Assert.Contains(logLines, l => l.Contains("[INFO][VesselNames]")
                && l.Contains("Recorded name backfill (test-load): decisions=1 captured=1 backfilled=1 alreadyRecorded=0")
                && l.Contains("firstBackfilled=a1"));

            // Idempotent: the next pass finds nothing to move.
            VesselNameStore.ApplyNamesForLoad("test-again");
            Assert.Contains(logLines, l => l.Contains("Recorded name backfill (test-again):")
                && l.Contains("backfilled=0 alreadyRecorded=1"));
        }

        [Fact]
        public void Backfill_CoveredLegWithNoCapturedEntry_KeepsTheFileValue_AndLogsIt()
        {
            var scenario = new ConfigNode("SCENARIO");
            ConfigNode node = scenario.AddNode(VesselNameStore.NodeName);
            ConfigNode d = node.AddNode(VesselNameStore.DecisionNodeName);
            d.AddValue("seq", "1");
            d.AddValue("guid", G1);
            d.AddValue("name", "P1");
            d.AddValue("covered", "a1");
            VesselNameStore.Load(scenario);
            Recording a1 = Rec("a1", "P1", 0, 100);
            UseUniverse(Tree("T", a1));

            VesselNameStore.ApplyNamesForLoad("test-load");

            Assert.Equal("P1", a1.RecordedVesselName);
            Assert.Equal("P1", a1.VesselName);
            Assert.Contains(logLines, l => l.Contains("[INFO][VesselNames]")
                && l.Contains("coveredWithoutCaptured=1")
                && l.Contains("firstWithoutCaptured=a1 (file name kept)"));
        }

        [Fact]
        public void GuidlessLegacyLeg_IsRefused_AndSavesAndReloadsUnchanged()
        {
            Recording legacy = Rec("old", "Legacy Ship", 0, 100, pid: 7, guid: null);
            Recording a1 = Rec("a1", "Mission1", 0, 100);
            RecordingTree t = Tree("T", a1, legacy);
            UseUniverse(t);
            Assert.False(VesselNameStore.RecordParsekRename(legacy, "Renamed", new[] { t }, out _));
            Assert.True(VesselNameStore.RecordParsekRename(a1, "P1", new[] { t }, out _));

            VesselNameStore.ApplyNamesForLoad("test-load");

            Assert.Equal("Legacy Ship", legacy.VesselName);
            Assert.Equal("Legacy Ship", legacy.RecordedName);
            Assert.Equal("Legacy Ship", SaveRec(legacy).GetValue("vesselName"));
        }

        // ---------------------------------------------------------------- copies

        [Fact]
        public void DeepClone_CarriesTheRecordedName()
        {
            Recording a1 = Rec("a1", "Mission1", 0, 100);
            a1.SetDisplayVesselName("P1");
            Recording clone = Recording.DeepClone(a1);
            Assert.Equal("P1", clone.VesselName);
            Assert.Equal("Mission1", clone.RecordedVesselName);
            Assert.Equal("Mission1", SaveRec(clone).GetValue("vesselName"));
        }

        [Fact]
        public void OptimizerSplitOfARenamedLeg_SavesTheOriginalRecordedName_AndCapturesIt()
        {
            Recording a1 = Rec("a1", "Mission1", 0, 100);
            RecordingTree t = Tree("T", a1);
            UseUniverse(t);
            Assert.True(VesselNameStore.RecordParsekRename(a1, "P1", new[] { t }, out _));

            var second = new Recording { ExplicitStartUT = 50, ExplicitEndUT = 100, StartBodyName = "Kerbin" };
            CommittedListOptimizer.CopySplitIdentityFields(a1, second);
            Assert.Equal("P1", second.VesselName);
            Assert.Equal("Mission1", second.RecordedVesselName);
            Assert.Equal("Mission1", SaveRec(second).GetValue("vesselName"));

            t.Recordings[second.RecordingId] = second;
            VesselNameStore.ApplyResult r = VesselNameStore.ApplyTo(VesselIdentity.Resolve(new[] { t }, null), "optimizer");
            Assert.Equal(1, r.NewlyCovered);
            VesselNameDecision d = VesselNameStore.FindByGuid(G1);
            // The captured entry is the recorded name, never the display name the copy carried.
            Assert.Equal("Mission1", d.CapturedNames[second.RecordingId]);
        }

        [Fact]
        public void SessionMerge_CarriesTheRecordedName()
        {
            Recording src = Rec("m1", "Mission1", 0, 100);
            src.SetDisplayVesselName("P1");
            src.Points.Add(new TrajectoryPoint { ut = 0, bodyName = "Kerbin" });
            src.Points.Add(new TrajectoryPoint { ut = 100, bodyName = "Kerbin" });
            var tree = new RecordingTree { Id = "T", RootRecordingId = "m1", ActiveRecordingId = "m1" };
            src.TreeId = "T";
            tree.Recordings["m1"] = src;

            Dictionary<string, Recording> merged = SessionMerger.MergeTree(tree);

            Recording m = merged["m1"];
            Assert.Equal("P1", m.VesselName);
            Assert.Equal("Mission1", m.RecordedVesselName);
        }

        [Fact]
        public void ReFlyFork_CarriesTheRecordedName()
        {
            Recording origin = Rec("o", "Mission1", 0, 100);
            origin.SetDisplayVesselName("P1");
            var provisional = new Recording { RecordingId = "fork" };
            RewindInvoker.CopyInheritedIdentityForFork(provisional, origin);
            Assert.Equal("P1", provisional.VesselName);
            Assert.Equal("Mission1", provisional.RecordedVesselName);
        }

        [Fact]
        public void PreReFlyAnchorSnapshot_CarriesTheRecordedName()
        {
            Recording rec = Rec("o", "Mission1", 0, 100);
            rec.SetDisplayVesselName("P1");
            rec.Points.Add(new TrajectoryPoint { ut = 0, bodyName = "Kerbin" });
            rec.CapturePreReFlyAnchorTrajectory("sess");
            Recording anchor = rec.BuildPreReFlyAnchorTrajectoryRecording("sess");
            Assert.NotNull(anchor);
            Assert.Equal("Mission1", anchor.RecordedVesselName);
            Assert.Equal("Mission1", SaveRec(anchor).GetValue("vesselName"));
        }

        // ---------------------------------------------------------------- the ship-row debris rule

        [Fact]
        public void ShipRowDecision_RestoresADebrisLegToItsRecordedName()
        {
            Recording ship = Rec("s", "Mission1", 0, 100);
            Recording booster = Rec("b", "Mission1 Debris", 50, 150, debris: true);
            RecordingTree t = Tree("T", ship, booster);
            UseUniverse(t);
            // A decision made on the debris row covers every leg, the debris too.
            Assert.True(VesselNameStore.RecordParsekRename(booster, "Booster", new[] { t }, out _));
            Assert.Equal("Booster", booster.VesselName);

            // A ship-row decision leaves debris uncovered and gives it its recorded name back.
            Assert.True(VesselNameStore.RecordParsekRename(ship, "P1", new[] { t }, out _));
            Assert.Equal("Mission1 Debris", booster.VesselName);
            Assert.Equal("Mission1 Debris", SaveRec(booster).GetValue("vesselName"));
            Assert.Equal("Mission1", SaveRec(ship).GetValue("vesselName"));
        }
    }
}
