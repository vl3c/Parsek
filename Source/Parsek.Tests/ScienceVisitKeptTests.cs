using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A visit whose only act took, sent, processed or threw away science data is kept (todo
    /// EXPERIMENT-OF-A-DROPPED-VISIT-LOST-AT-A-REWIND): dropped, the next rewind put the ship
    /// back from its older snapshot. Drives the decisions the scene exit, the vessel switch and a
    /// refused resume read.
    /// </summary>
    [Collection("Sequential")]
    public class ScienceVisitKeptTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public ScienceVisitKeptTests()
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
                VesselName = "Science Station",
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

        private static void Move(Recording rec, double ut, ScienceDataMoveCause cause,
            ScienceDataMoveSide side = ScienceDataMoveSide.Left)
        {
            Assert.True(ScienceDataMoveList.TryInsertByUT(ref rec.ScienceDataMoves, new ScienceDataMove
            {
                UT = ut, Side = side, Cause = cause, SubjectId = "crewReport@KerbinInSpaceLow"
            }));
        }

        private static void ArmClone(Recording station, Recording visit, double switchUT)
        {
            var clone = new RecordingTree
            {
                Id = visit.TreeId, TreeName = visit.TreeId, BranchPoints = new List<BranchPoint>(),
            };
            clone.AddOrReplaceRecording(station);
            clone.AddOrReplaceRecording(visit);
            clone.RootRecordingId = station.RecordingId;
            clone.ActiveRecordingId = visit.RecordingId;
            PendingTreeSlot.StashPendingTree(clone);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(clone, "test");
            var scenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.ArmSwitchSegmentSession(new SwitchSegmentSession
            {
                SessionId = Guid.NewGuid(),
                IntentId = Guid.NewGuid(),
                EntryReason = SwitchSegmentEntryReason.TrackingStationFly,
                TreeId = clone.Id,
                ParentRecordingId = station.RecordingId,
                ActiveSegmentRecordingId = visit.RecordingId,
                CommittedTreeId = clone.Id,
                SwitchUT = switchUT,
                PreSessionBranchPointIds = new List<string>(),
            });
        }

        [Theory]
        [InlineData("Moved")]
        [InlineData("Transmitted")]
        [InlineData("ProcessedInLab")]
        [InlineData("LostWithPart")]
        [InlineData("Discarded")]
        [InlineData("Appeared")]
        [InlineData("RunIntoHolder")]
        [InlineData("WentWithPart")]
        public void VisitThatOnlyMovedScienceData_IsKept(string causeName)
        {
            var cause = (ScienceDataMoveCause)Enum.Parse(typeof(ScienceDataMoveCause), causeName);
            Recording visit = Coast("rec_visit", "tree_v", 100, 200);
            Move(visit, 150.0, cause);

            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out string reason));
            Assert.Equal("science-data:" + causeName, reason);
            Assert.Contains(logLines, l => l.Contains("[SwitchSegment]")
                && l.Contains("IsNoOpSegment: kept rec=rec_visit") && l.Contains("1 science data move(s)")
                && l.Contains("cause=" + causeName));
        }

        [Fact]
        public void VisitUnderTheStationsMission_MoveOnEitherRow_IsKept()
        {
            Recording station = Coast("rec_station", "tree_c", 10, 90);
            Recording visit = Coast("rec_visit", "tree_c", 100, 200);
            ArmClone(station, visit, switchUT: 100.0);
            Assert.True(SwitchSegmentAttempts.TryClassifyActiveSwitchSegmentNoOp(out string reason, out _), reason);

            // The clone goes away whole, so a move on another of its ships since the switch counts.
            Move(station, 150.0, ScienceDataMoveCause.Moved, ScienceDataMoveSide.Arrived);
            Assert.False(SwitchSegmentAttempts.TryClassifyActiveSwitchSegmentNoOp(out reason, out _));
            Assert.Equal("member:rec_station:science-data:Moved", reason);
        }

        [Fact]
        public void VisitThatDidNothing_AfterTheSavedFlightsOwnMoves_IsStillDropped()
        {
            Recording station = Coast("rec_station", "tree_h", 10, 90);
            Move(station, 60.0, ScienceDataMoveCause.Transmitted);
            Recording visit = Coast("rec_visit", "tree_h", 100, 200);
            ArmClone(station, visit, switchUT: 100.0);

            Assert.True(SwitchSegmentAttempts.TryClassifyActiveSwitchSegmentNoOp(out string reason, out _), reason);
            Assert.DoesNotContain(logLines, l => l.Contains("science data move(s)"));
        }

        [Fact]
        public void ResumedFlight_MoveSinceTheResume_IsKept_OneAtTheSavedEndIsNot()
        {
            Recording station = Coast("rec_station", "tree_r", 10, 200);
            // A shortened ending puts its later moves exactly on the end the flight is resumed from.
            Move(station, 100.0, ScienceDataMoveCause.Moved);
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpResumeTail(station, 100.0, out string keep), keep);

            Move(station, 100.5, ScienceDataMoveCause.ProcessedInLab);
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpResumeTail(station, 100.0, out keep));
            Assert.Equal("science-data:ProcessedInLab", keep);
            Assert.Contains(logLines, l => l.Contains("IsNoOpResumeTail: kept rec=rec_station")
                && l.Contains("1 science data move(s) since=100"));
        }

        [Fact]
        public void MoveThisBuildCannotRead_DecidesNothing()
        {
            Recording visit = Coast("rec_visit", "tree_n", 100, 200);
            visit.ScienceDataMoves = new List<ScienceDataMove>
            {
                new ScienceDataMove { UT = 150.0, Raw = new ConfigNode("MOVE") }, null
            };
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out string reason), reason);
        }

        // catches: a visit judged on the last once-a-second check, so what a kerbal took in the
        // second before the player left is not on the recording yet.
        [Theory]
        [InlineData("bool TryEvaluateActiveSwitchSegmentNoOp(")]
        [InlineData("bool TryEvaluateNoSessionCommittedResumeNoOp(")]
        public void TheVisitIsJudgedAfterACheckOfTheScienceData(string method)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = SourceScanText.ReadCode(Path.Combine(
                root, "Source", "Parsek", "Controllers", "ParsekFlightSwitchContinuation.cs"));
            int start = src.IndexOf(method, StringComparison.Ordinal);
            Assert.True(start >= 0, method);
            int check = src.IndexOf("host.scienceHoldings?.CheckBeforeTheVisitIsJudged(", start, StringComparison.Ordinal);
            int flush = src.IndexOf("host.FlushRecorderIntoActiveTreeForSerialization()", start, StringComparison.Ordinal);
            Assert.True(check > start && flush > check, method + ": check=" + check + " flush=" + flush);
        }
    }
}
