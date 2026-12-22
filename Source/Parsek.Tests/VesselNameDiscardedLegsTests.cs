using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo VESSEL-NAME-STALE-COVERED-IDS (save 46): a stock rename made while a switch
    /// segment flew covered the segment's leg; the segment was discarded right after, and the
    /// decision kept the id, so every later load counted it as a missing leg. A scoped discard
    /// now makes every decision forget the discarded legs.
    /// </summary>
    [Collection("Sequential")]
    public class VesselNameDiscardedLegsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorStoreSuppress;

        private const string G1 = "11111111111111111111111111111111";

        public VesselNameDiscardedLegsTests()
        {
            priorStoreSuppress = RecordingStore.SuppressLogging;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionStructureBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            ParsekScenario.ResetInstanceForTesting();
            LedgerOrchestrator.ResetForTesting();
            VesselNameStore.ResetForTesting();
            VesselNameStore.NowUtProviderForTesting = () => 1000.0;
            DisplayNames.ResetSubscribersForTesting();
        }

        public void Dispose()
        {
            ParsekScenario.SetInstanceForTesting(null);
            LedgerOrchestrator.ResetForTesting();
            VesselNameStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            RecordingStore.SuppressLogging = priorStoreSuppress;
            DisplayNames.ResetSubscribersForTesting();
            MissionStructureBuilder.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static Recording Rec(string id, string treeId, string vessel, double start, double end,
            string parentBp = null, string childBp = null, string session = null)
        {
            var r = new Recording
            {
                RecordingId = id,
                TreeId = treeId,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                VesselPersistentId = 1,
                RecordedVesselGuid = G1,
                TerminalStateValue = TerminalState.Orbiting,
                StartBodyName = "Kerbin",
                ParentBranchPointId = parentBp,
                ChildBranchPointId = childBp,
                SwitchSegmentSessionId = session,
            };
            r.SetRecordedVesselName(vessel);
            return r;
        }

        private static RecordingTree Tree(string id, string active, params Recording[] recs)
        {
            var tree = new RecordingTree
            {
                Id = id, TreeName = id, RootRecordingId = recs[0].RecordingId,
                BranchPoints = new List<BranchPoint>(),
            };
            foreach (Recording r in recs) tree.AddOrReplaceRecording(r);
            tree.ActiveRecordingId = active;
            return tree;
        }

        private static VesselNameDecision OnlyDecision() => Assert.Single(VesselNameStore.Decisions);

        [Fact]
        public void ForgetDiscardedLegs_DropsTheIdFromEveryCoverageSet_AndTheNextLoadMissesNoLeg()
        {
            Recording a1 = Rec("a1", "T", "Jool 2 - Fly-By Probe", 0, 100);
            Recording seg = Rec("seg", "T", "Jool 2 - Fly-By Probe", 100, 200);
            RecordingTree t = Tree("T", "seg", a1, seg);
            VesselNameStore.TreesProviderForTesting = () => new[] { t };
            VesselNameStore.LooseRecordingsProviderForTesting = () => new Recording[0];
            Assert.True(VesselNameStore.RecordParsekRename(seg, "Vall 1 - Fly-By Probe", new[] { t }, out _));
            Assert.Contains("seg", OnlyDecision().CoveredLegIds);
            Assert.True(OnlyDecision().CapturedNames.ContainsKey("seg"));
            int versionBefore = VesselNameStore.Version;

            t.Recordings.Remove("seg");
            int forgotten = VesselNameStore.ForgetDiscardedLegs(new[] { "seg" },
                VesselNameStore.BuildKnownRecordingIdPredicate(), "test-discard");

            Assert.Equal(1, forgotten);
            Assert.DoesNotContain("seg", OnlyDecision().CoveredLegIds);
            Assert.False(OnlyDecision().CapturedNames.ContainsKey("seg"));
            Assert.Contains("a1", OnlyDecision().CoveredLegIds);
            Assert.True(VesselNameStore.Version > versionBefore);
            Assert.Contains(logLines, l => l.Contains("[INFO][VesselNames]")
                && l.Contains("Discarded legs forgotten (test-discard): legs=1 decisions=1 keptStillKnown=0 first=seg"));

            VesselNameStore.ApplyNamesForLoad("test-load");
            Assert.Contains(logLines, l => l.Contains("Recorded name backfill (test-load):")
                && l.Contains("missingLeg=0"));
            Assert.Equal("Vall 1 - Fly-By Probe", a1.VesselName);
        }

        [Fact]
        public void ForgetDiscardedLegs_KeepsAnIdAnotherTreeStillHolds()
        {
            Recording a1 = Rec("a1", "T", "Probe", 0, 100);
            RecordingTree t = Tree("T", "a1", a1);
            VesselNameStore.TreesProviderForTesting = () => new[] { t };
            VesselNameStore.LooseRecordingsProviderForTesting = () => new Recording[0];
            Assert.True(VesselNameStore.RecordParsekRename(a1, "Relay", new[] { t }, out _));

            int forgotten = VesselNameStore.ForgetDiscardedLegs(new[] { "a1", "never-covered" },
                VesselNameStore.BuildKnownRecordingIdPredicate(), "test-discard");

            Assert.Equal(0, forgotten);
            Assert.Contains("a1", OnlyDecision().CoveredLegIds);
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][VesselNames]")
                && l.Contains("Discarded legs forgotten (test-discard): none named by a decision")
                && l.Contains("keptStillKnown=1"));
        }

        [Fact]
        public void ForgetDiscardedLegs_NoDecision_IsInert()
        {
            Assert.Equal(0, VesselNameStore.ForgetDiscardedLegs(new[] { "x" }, _ => false, "test"));
            Assert.DoesNotContain(logLines, l => l.Contains("Discarded legs forgotten"));
        }

        [Fact]
        public void ScopedSwitchSegmentDiscard_MakesTheDecisionForgetTheSegmentLegs()
        {
            // Save 46 shape: the parent leg flew, the player switched (a switch segment), the
            // probe was renamed by stock part naming while the segment flew, then the segment
            // was discarded.
            var scenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(scenario);
            Guid sessionId = Guid.NewGuid();
            string sessionIdStr = sessionId.ToString("D", CultureInfo.InvariantCulture);
            const string bpId = "bp_seg";
            Recording parent = Rec("rec_parent", "tree_pending", "Jool 2 - Fly-By Probe", 100, 150, childBp: bpId);
            Recording segment = Rec("rec_seg", "tree_pending", "Jool 2 - Fly-By Probe", 150, 200,
                parentBp: bpId, session: sessionIdStr);
            RecordingTree tree = Tree("tree_pending", "rec_seg", parent, segment);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = bpId, UT = 150.0, Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { parent.RecordingId },
                ChildRecordingIds = new List<string> { segment.RecordingId },
            });
            scenario.ArmSwitchSegmentSession(new SwitchSegmentSession
            {
                SessionId = sessionId,
                IntentId = Guid.NewGuid(),
                EntryReason = SwitchSegmentEntryReason.TrackingStationFly,
                TreeId = tree.Id,
                ParentRecordingId = parent.RecordingId,
                ActiveSegmentRecordingId = segment.RecordingId,
                SwitchUT = 150.0,
                PreSessionBranchPointIds = new List<string>(),
            });
            PendingTreeSlot.StashPendingTree(tree);
            Assert.True(VesselNameStore.RecordParsekRename(segment, "Vall 1 - Fly-By Probe", new[] { tree }, out _));
            Assert.Contains("rec_seg", OnlyDecision().CoveredLegIds);

            SwitchSegmentAttempts.TryDiscardActiveSwitchSegmentAttempt(
                LedgerOrchestrator.PreserveIrreversibleLiveGameplayOnDiscard,
                LedgerOrchestrator.PreserveIrreversibleRestoreAttemptTailsOnDiscard,
                VesselNameStore.ForgetLegsOfScopedDiscard,
                out string reason);

            Assert.Equal("scoped-discard-success", reason);
            Assert.False(tree.Recordings.ContainsKey("rec_seg"));
            Assert.DoesNotContain("rec_seg", OnlyDecision().CoveredLegIds);
            Assert.False(OnlyDecision().CapturedNames.ContainsKey("rec_seg"));
            Assert.Contains("rec_parent", OnlyDecision().CoveredLegIds);
            Assert.Contains(logLines, l => l.Contains("[INFO][VesselNames]")
                && l.Contains("Discarded legs forgotten (switch-segment-scoped-discard sess=" + sessionIdStr + "): legs=1"));
        }
    }
}
