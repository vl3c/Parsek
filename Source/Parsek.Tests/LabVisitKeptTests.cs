using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A visit to a lab whose only act was Transmit Science is kept, not dropped as "nothing
    /// happened" (S3-G1): dropped, the payout stayed in the ledger with no flight behind it, a
    /// rewind gave the lab its data back, and the same data paid again. Same reasoning as the
    /// owner's ruling for a lab on the pad (2026-10-17, <see cref="LabPayoutNotIdleTests"/>).
    /// Drives the decisions the scene exit and the vessel switch read.
    /// </summary>
    [Collection("Sequential")]
    public class LabVisitKeptTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public LabVisitKeptTests()
        {
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
        }

        public void Dispose()
        {
            GameStateStore.ResetForTesting();
            GameStateStore.SuppressLogging = false;
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Coast(string id, string treeId, double startUT, double endUT)
        {
            var rec = new Recording
            {
                RecordingId = id,
                TreeId = treeId,
                VesselName = "Lab Station",
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
            };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT,
                endUT = endUT,
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment>(),
            });
            return rec;
        }

        private static RecordingTree Tree(string treeId, string activeId, params Recording[] recs)
        {
            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = treeId,
                BranchPoints = new List<BranchPoint>(),
            };
            foreach (Recording r in recs) tree.AddOrReplaceRecording(r);
            tree.RootRecordingId = recs[0].RecordingId;
            tree.ActiveRecordingId = activeId;
            return tree;
        }

        private static void ArmVisit(string treeId, string segId, double switchUT, string parentId = null)
        {
            var scenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.ArmSwitchSegmentSession(new SwitchSegmentSession
            {
                SessionId = Guid.NewGuid(),
                IntentId = Guid.NewGuid(),
                EntryReason = SwitchSegmentEntryReason.TrackingStationFly,
                TreeId = treeId,
                ParentRecordingId = parentId,
                ActiveSegmentRecordingId = segId,
                CommittedTreeId = parentId != null ? treeId : null,
                SwitchUT = switchUT,
                PreSessionBranchPointIds = new List<string>(),
            });
        }

        private static void LabTransmits(string recordingId, double ut)
        {
            GameStateEvent e = GameStateRecorder.BuildScienceLabCreditEvent(
                ut, 100f, 600f, "ScienceTransmission", "Lab Station");
            e.recordingId = recordingId;
            GameStateStore.AddEvent(ref e);
        }

        [Fact]
        public void VisitThatOnlyTransmitted_IsKept()
        {
            PendingTreeSlot.StashPendingTree(Tree("tree_v", "rec_visit", Coast("rec_visit", "tree_v", 100, 200)));
            ArmVisit("tree_v", "rec_visit", switchUT: 100.0);
            LabTransmits("rec_visit", 150.0);

            bool noOp = SwitchSegmentAttempts.TryClassifyActiveSwitchSegmentNoOp(
                out string reason, out SwitchSegmentDisposition disposition);

            Assert.False(noOp, "A visit in which the lab paid science must be kept; reason=" + reason);
            Assert.Equal("lab-payout", reason);
            Assert.Equal(SwitchSegmentDisposition.Standalone, disposition);
            Assert.Contains(logLines, l => l.Contains("[SwitchSegment]")
                && l.Contains("IsNoOpSegment: kept rec=rec_visit") && l.Contains("1 lab payout(s)"));
        }

        [Fact]
        public void VisitUnderTheStationsMission_PayoutOnTheStationsOwnRow_IsKept()
        {
            // The clone of a saved mission goes away whole, so a payout filed under another of
            // its recordings since the switch keeps the visit too.
            Recording station = Coast("rec_station", "tree_c", 10, 90);
            Recording visit = Coast("rec_visit", "tree_c", 100, 200);
            RecordingTree clone = Tree("tree_c", "rec_visit", station, visit);
            PendingTreeSlot.StashPendingTree(clone);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(clone, "test");
            ArmVisit("tree_c", "rec_visit", switchUT: 100.0, parentId: "rec_station");
            LabTransmits("rec_station", 150.0);

            bool noOp = SwitchSegmentAttempts.TryClassifyActiveSwitchSegmentNoOp(
                out string reason, out SwitchSegmentDisposition disposition);

            Assert.False(noOp, "reason=" + reason);
            Assert.Equal("member:rec_station:lab-payout", reason);
            Assert.Equal(SwitchSegmentDisposition.CommittedRestoreClone, disposition);
        }

        [Fact]
        public void VisitThatDidNothing_AfterAnOlderPayout_IsStillDropped()
        {
            Recording station = Coast("rec_station", "tree_h", 10, 90);
            Recording visit = Coast("rec_visit", "tree_h", 100, 200);
            RecordingTree clone = Tree("tree_h", "rec_visit", station, visit);
            PendingTreeSlot.StashPendingTree(clone);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(clone, "test");
            ArmVisit("tree_h", "rec_visit", switchUT: 100.0, parentId: "rec_station");
            LabTransmits("rec_station", 60.0);   // the saved flight's own transmission
            LabTransmits("rec_other", 150.0);    // another flight's
            LabTransmits("", 151.0);             // made with nothing recording

            bool noOp = SwitchSegmentAttempts.TryClassifyActiveSwitchSegmentNoOp(
                out string reason, out _);

            Assert.True(noOp, "reason=" + reason);
            Assert.DoesNotContain(logLines, l => l.Contains("lab payout(s)"));
        }

        [Fact]
        public void ResumedFlight_PayoutSinceTheResume_IsKept_AnOlderOneIsNot()
        {
            // The tail check of a saved mission resumed in place, with no visit of its own.
            Recording station = Coast("rec_station", "tree_r", 10, 200);
            LabTransmits("rec_station", 60.0);
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpResumeTail(station, 100.0, out string keep), keep);

            LabTransmits("rec_station", 150.0);
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpResumeTail(station, 100.0, out keep),
                "A resume in which the lab paid science must be kept");
            Assert.Equal("lab-payout", keep);
            Assert.Contains(logLines, l => l.Contains("IsNoOpResumeTail: kept rec=rec_station")
                && l.Contains("1 lab payout(s) since=100"));
        }
    }
}
