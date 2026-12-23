using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for group aggregate methods: GetGroupEarliestStartUT, GetGroupSpanDuration,
    /// GetGroupStatus, GetGroupSortKey, GetRecordingSortKey, GetChainSortKey.
    /// </summary>
    [Collection("Sequential")]
    public class GroupAggregateTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GroupAggregateTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GroupHierarchyStore.ResetGroupsForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GroupHierarchyStore.ResetGroupsForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
        }

        private static Recording MakeRec(double startUT, double endUT, string name = "Test")
        {
            var rec = new Recording
            {
                VesselName = name,
            };
            // StartUT/EndUT derived from Points[0].ut and Points[last].ut
            rec.Points.Add(new TrajectoryPoint { ut = startUT });
            if (endUT > startUT)
                rec.Points.Add(new TrajectoryPoint { ut = endUT });
            return rec;
        }

        // ── GetGroupEarliestStartUT ──

        [Fact]
        public void EarliestStartUT_EmptyDescendants_ReturnsMaxValue()
        {
            var descendants = new HashSet<int>();
            var committed = new List<Recording>();
            double result = RecordingsTableUI.GetGroupEarliestStartUT(descendants, committed);
            Assert.Equal(double.MaxValue, result);
        }

        [Fact]
        public void EarliestStartUT_SingleRecording_ReturnsItsStartUT()
        {
            var committed = new List<Recording> { MakeRec(100, 200) };
            var descendants = new HashSet<int> { 0 };
            double result = RecordingsTableUI.GetGroupEarliestStartUT(descendants, committed);
            Assert.Equal(100, result);
        }

        [Fact]
        public void EarliestStartUT_MultipleRecordings_ReturnsEarliest()
        {
            var committed = new List<Recording>
            {
                MakeRec(300, 400),
                MakeRec(100, 200),
                MakeRec(200, 300)
            };
            var descendants = new HashSet<int> { 0, 1, 2 };
            double result = RecordingsTableUI.GetGroupEarliestStartUT(descendants, committed);
            Assert.Equal(100, result);
        }

        // ── GetGroupSpanDuration ──

        [Fact]
        public void SpanDuration_EmptyDescendants_ReturnsZero()
        {
            var descendants = new HashSet<int>();
            var committed = new List<Recording>();
            double result = RecordingsTableUI.GetGroupSpanDuration(descendants, committed);
            Assert.Equal(0, result);
        }

        [Fact]
        public void SpanDuration_IsLatestEndMinusEarliestStart_NotASum()
        {
            // catches: a folder reading the SUM of its members' durations (140 s here)
            // instead of the time the folder's flights actually covered.
            var committed = new List<Recording>
            {
                MakeRec(100, 150),  // 50s
                MakeRec(200, 280),  // 80s
                MakeRec(300, 310)   // 10s
            };
            var descendants = new HashSet<int> { 0, 1, 2 };
            double result = RecordingsTableUI.GetGroupSpanDuration(descendants, committed);
            Assert.Equal(210, result);
        }

        [Fact]
        public void SpanDuration_ParallelBranchesDoNotAddUp()
        {
            // A mission (100..400) whose booster (150..250) and debris (160..180) fly at the
            // same time as it: the folder lasted 300 s, not 300 + 100 + 20.
            var committed = new List<Recording>
            {
                MakeRec(100, 400),
                MakeRec(150, 250),
                MakeRec(160, 180)
            };
            double result = RecordingsTableUI.GetGroupSpanDuration(new HashSet<int> { 0, 1, 2 }, committed);
            Assert.Equal(300, result);
        }

        [Fact]
        public void SpanDuration_SkipsDatalessRecordings()
        {
            // A recording with no trajectory data and only ExplicitStartUT set reads
            // StartUT = 500 and EndUT = 0 (Recording's no-data fallback). It must neither
            // stretch the span to 500 nor move its start: it is skipped. The single-point
            // recording (duration exactly 0 at 100) is a real point and does count.
            var dataless = new Recording { VesselName = "Dataless", ExplicitStartUT = 500 };
            Assert.Equal(-500, dataless.EndUT - dataless.StartUT);
            var committed = new List<Recording>
            {
                MakeRec(100, 50),   // single point at 100
                dataless,           // skipped
                MakeRec(200, 300)
            };
            var descendants = new HashSet<int> { 0, 1, 2 };
            double result = RecordingsTableUI.GetGroupSpanDuration(descendants, committed);
            Assert.Equal(200, result);
        }

        [Fact]
        public void SpanDuration_OutOfRangeAndNullEntriesAreSkipped()
        {
            var committed = new List<Recording> { MakeRec(100, 160), null };
            double result = RecordingsTableUI.GetGroupSpanDuration(new HashSet<int> { 0, 1, 7, -1 }, committed);
            Assert.Equal(60, result);
            Assert.Equal(0, RecordingsTableUI.GetGroupSpanDuration(null, committed));
        }

        // ── GetGroupStatus ──

        [Fact]
        public void GroupStatus_EmptyDescendants_ReturnsDash()
        {
            var descendants = new HashSet<int>();
            var committed = new List<Recording>();
            string text;
            int order;
            RecordingsTableUI.GetGroupStatus(descendants, committed, 500, out text, out order);
            Assert.Equal("-", text);
            Assert.Equal(2, order);
        }

        [Fact]
        public void GroupStatus_AllFuture_ReturnsClosestFuture()
        {
            var committed = new List<Recording>
            {
                MakeRec(1000, 1100),
                MakeRec(800, 900)
            };
            var descendants = new HashSet<int> { 0, 1 };
            string text;
            int order;
            RecordingsTableUI.GetGroupStatus(descendants, committed, 500, out text, out order);
            Assert.Equal(0, order); // future
            // Should show countdown for the closer future recording (800)
            Assert.Contains("T-", text);
        }

        [Fact]
        public void GroupStatus_ActivePreferredOverFuture()
        {
            var committed = new List<Recording>
            {
                MakeRec(400, 600),  // active at now=500
                MakeRec(800, 900)   // future
            };
            var descendants = new HashSet<int> { 0, 1 };
            string text;
            int order;
            RecordingsTableUI.GetGroupStatus(descendants, committed, 500, out text, out order);
            Assert.Equal(1, order); // active
            Assert.Contains("T+", text); // T+ since now > StartUT
        }

        [Fact]
        public void GroupStatus_MultipleActive_ReturnsClosestToNow()
        {
            var committed = new List<Recording>
            {
                MakeRec(300, 600),  // active, delta from StartUT = 200
                MakeRec(490, 600)   // active, delta from StartUT = 10 (closer)
            };
            var descendants = new HashSet<int> { 0, 1 };
            string text;
            int order;
            RecordingsTableUI.GetGroupStatus(descendants, committed, 500, out text, out order);
            Assert.Equal(1, order); // active
            // statusOrder alone cannot tell the two candidates apart: both are active, so a
            // take-the-first pick (dropping the delta < bestActiveDelta comparison) answers 1 too.
            // The countdown is formatted from the CHOSEN recording's StartUT, so pinning it is what
            // pins the choice. 490 is 10 s before now; 300 is 200 s before it. ParsekTimeFormat
            // writes both numbers with InvariantCulture.
            Assert.Equal("T+ 10s", text);
            Assert.NotEqual("T+ 3m 20s", text);
        }

        [Fact]
        public void GroupStatus_AllPast_NoTerminal_ReturnsPast()
        {
            var committed = new List<Recording>
            {
                MakeRec(100, 200),
                MakeRec(300, 400)
            };
            var descendants = new HashSet<int> { 0, 1 };
            string text;
            int order;
            RecordingsTableUI.GetGroupStatus(descendants, committed, 500, out text, out order);
            Assert.Equal(2, order);
            Assert.Equal("past", text);
        }

        [Fact]
        public void GroupStatus_AllPast_WithTerminal_ShowsTerminalState()
        {
            var rec1 = MakeRec(100, 200);
            var rec2 = MakeRec(300, 400);
            rec2.TerminalStateValue = TerminalState.Landed;
            var committed = new List<Recording> { rec1, rec2 };
            var descendants = new HashSet<int> { 0, 1 };
            string text;
            int order;
            RecordingsTableUI.GetGroupStatus(descendants, committed, 500, out text, out order);
            Assert.Equal(2, order);
            Assert.Equal("Landed", text);
        }

        [Fact]
        public void GroupStatus_TerminatedRecording_NotTreatedAsActive()
        {
            // Recording with EndUT > now but TerminalStateValue set (continuation extended it)
            var rec = MakeRec(100, 600);
            rec.TerminalStateValue = TerminalState.Orbiting;
            var committed = new List<Recording> { rec };
            var descendants = new HashSet<int> { 0 };
            string text;
            int order;
            RecordingsTableUI.GetGroupStatus(descendants, committed, 500, out text, out order);
            Assert.Equal(2, order); // past, not active
            Assert.Equal("Orbiting", text);
        }

        [Fact]
        public void GroupStatus_MultipleTerminals_PicksLatestEnding()
        {
            var rec1 = MakeRec(100, 200);
            rec1.TerminalStateValue = TerminalState.Landed;
            var rec2 = MakeRec(100, 400);
            rec2.TerminalStateValue = TerminalState.Orbiting;
            var committed = new List<Recording> { rec1, rec2 };
            var descendants = new HashSet<int> { 0, 1 };
            string text;
            int order;
            RecordingsTableUI.GetGroupStatus(descendants, committed, 500, out text, out order);
            Assert.Equal(2, order);
            Assert.Equal("Orbiting", text); // rec2 ends later
        }

        [Fact]
        public void GroupStatus_DebrisTerminal_ShowsPast()
        {
            var rec = MakeRec(100, 200);
            rec.TerminalStateValue = TerminalState.Destroyed;
            rec.IsDebris = true;
            var committed = new List<Recording> { rec };
            var descendants = new HashSet<int> { 0 };
            string text;
            int order;
            RecordingsTableUI.GetGroupStatus(descendants, committed, 500, out text, out order);
            Assert.Equal(2, order);
            Assert.Equal("past", text); // debris terminal not shown
        }

        // ── GetRecordingSortKey ──

        [Fact]
        public void RecordingSortKey_LaunchTime_ReturnsStartUT()
        {
            var rec = MakeRec(150, 300);
            double key = RecordingsTableUI.GetRecordingSortKey(rec, RecordingsTableUI.SortColumn.LaunchTime, 0, 5);
            Assert.Equal(150, key);
        }

        [Fact]
        public void RecordingSortKey_Duration_ReturnsDuration()
        {
            var rec = MakeRec(100, 250);
            double key = RecordingsTableUI.GetRecordingSortKey(rec, RecordingsTableUI.SortColumn.Duration, 0, 5);
            Assert.Equal(150, key);
        }

        [Fact]
        public void RecordingSortKey_Status_ReturnsStatusOrder()
        {
            var rec = MakeRec(100, 200);
            double key = RecordingsTableUI.GetRecordingSortKey(rec, RecordingsTableUI.SortColumn.Status, 150, 5);
            Assert.Equal(1, key); // active
        }

        [Fact]
        public void RecordingSortKey_Index_ReturnsRowFallback()
        {
            var rec = MakeRec(100, 200);
            double key = RecordingsTableUI.GetRecordingSortKey(rec, RecordingsTableUI.SortColumn.Index, 0, 7);
            Assert.Equal(7, key);
        }

        // ── GetChainSortKey ──

        [Fact]
        public void ChainSortKey_LaunchTime_ReturnsEarliest()
        {
            var committed = new List<Recording>
            {
                MakeRec(300, 400),
                MakeRec(100, 200),
                MakeRec(200, 300)
            };
            var members = new List<int> { 0, 1, 2 };
            double key = RecordingsTableUI.GetChainSortKey(members, committed,
                RecordingsTableUI.SortColumn.LaunchTime, 0);
            Assert.Equal(100, key);
        }

        [Fact]
        public void ChainSortKey_Duration_ReturnsTheSpanTheChainRowShows()
        {
            var committed = new List<Recording>
            {
                MakeRec(100, 150),  // 50s
                MakeRec(200, 300)   // 100s
            };
            var members = new List<int> { 0, 1 };
            double key = RecordingsTableUI.GetChainSortKey(members, committed,
                RecordingsTableUI.SortColumn.Duration, 0);
            Assert.Equal(200, key); // 300 - 100, the chain row's own Duration cell
        }

        [Fact]
        public void ChainSortKey_Status_ReturnsBestStatus()
        {
            var committed = new List<Recording>
            {
                MakeRec(100, 200),  // past at now=500
                MakeRec(400, 600)   // active at now=500
            };
            var members = new List<int> { 0, 1 };
            double key = RecordingsTableUI.GetChainSortKey(members, committed,
                RecordingsTableUI.SortColumn.Status, 500);
            Assert.Equal(1, key); // active is best
        }

        // ── GetGroupSortKey ──

        [Fact]
        public void GroupSortKey_EmptyDescendants_ReturnsMaxValue()
        {
            var descendants = new HashSet<int>();
            var committed = new List<Recording>();
            double key = RecordingsTableUI.GetGroupSortKey(descendants, committed,
                RecordingsTableUI.SortColumn.LaunchTime, 0);
            Assert.Equal(double.MaxValue, key);
        }

        [Fact]
        public void GroupSortKey_LaunchTime_ReturnsEarliestStartUT()
        {
            var committed = new List<Recording>
            {
                MakeRec(300, 400),
                MakeRec(100, 200)
            };
            var descendants = new HashSet<int> { 0, 1 };
            double key = RecordingsTableUI.GetGroupSortKey(descendants, committed,
                RecordingsTableUI.SortColumn.LaunchTime, 0);
            Assert.Equal(100, key);
        }

        [Fact]
        public void GroupSortKey_Duration_ReturnsTheSpanTheFolderRowShows()
        {
            var committed = new List<Recording>
            {
                MakeRec(100, 150),
                MakeRec(200, 350)
            };
            var descendants = new HashSet<int> { 0, 1 };
            double key = RecordingsTableUI.GetGroupSortKey(descendants, committed,
                RecordingsTableUI.SortColumn.Duration, 0);
            Assert.Equal(250, key); // 350 - 100, never the 50 + 150 sum
        }

        [Fact]
        public void GroupSortKey_Index_OrdersFoldersByTheirFirstRecording_BeforeRecordings()
        {
            var committed = new List<Recording> { MakeRec(1, 2), MakeRec(3, 4), MakeRec(5, 6) };
            double first = RecordingsTableUI.GetGroupSortKey(new HashSet<int> { 2, 0 }, committed,
                RecordingsTableUI.SortColumn.Index, 0);
            double second = RecordingsTableUI.GetGroupSortKey(new HashSet<int> { 1 }, committed,
                RecordingsTableUI.SortColumn.Index, 0);
            Assert.True(first < second);
            Assert.True(second < 0); // a recording row's key is its position, 0 and up
        }

        [Fact]
        public void GroupSortName_LaunchSite_IsTheSiteTheFolderRowShows()
        {
            var committed = new List<Recording> { MakeRec(100, 200), MakeRec(150, 180) };
            committed[0].LaunchSiteName = "Runway";
            committed[1].LaunchSiteName = "Launch Pad";
            var both = new HashSet<int> { 0, 1 };
            int main = RecordingsTableUI.FindGroupMainRecordingIndex(both, committed);
            Assert.Equal(committed[main].LaunchSiteName, RecordingsTableUI.GetGroupSortName(
                "Aardvark", both, committed, RecordingsTableUI.SortColumn.LaunchSite));
            Assert.Equal("Aardvark", RecordingsTableUI.GetGroupSortName(
                "Aardvark", both, committed, RecordingsTableUI.SortColumn.Name));
            Assert.Equal("", RecordingsTableUI.GetGroupSortName(
                "Empty", new HashSet<int>(), committed, RecordingsTableUI.SortColumn.LaunchSite));
        }

        [Fact]
        public void RootItems_OfOneLaunchSite_KeepTheirFolderNameOrder()
        {
            int Compare(string a, string b, bool asc) => RecordingsTableUI.CompareRootItemsForSort(
                true, a, "Launch Pad", 0, true, b, "Launch Pad", 0,
                RecordingsTableUI.SortColumn.LaunchSite, asc);
            Assert.True(Compare("Alpha", "Beta", true) < 0);
            Assert.True(Compare("Alpha", "Beta", false) > 0);
        }

        [Fact]
        public void GroupSortKey_Status_ReturnsStatusOrder()
        {
            var committed = new List<Recording>
            {
                MakeRec(100, 200),  // past at now=500
                MakeRec(400, 600)   // active at now=500
            };
            var descendants = new HashSet<int> { 0, 1 };
            double key = RecordingsTableUI.GetGroupSortKey(descendants, committed,
                RecordingsTableUI.SortColumn.Status, 500);
            Assert.Equal(1, key); // active
        }

        [Fact]
        public void GroupStatus_ActiveAndPast_NoFuture_ReturnsActive()
        {
            var committed = new List<Recording>
            {
                MakeRec(100, 200),  // past at now=500
                MakeRec(400, 600)   // active at now=500
            };
            var descendants = new HashSet<int> { 0, 1 };
            string text;
            int order;
            RecordingsTableUI.GetGroupStatus(descendants, committed, 500, out text, out order);
            Assert.Equal(1, order); // active wins over past
        }

        [Fact]
        public void ChainSortKey_EmptyMembers_ReturnsDefaults()
        {
            var committed = new List<Recording>();
            var members = new List<int>();

            double launchKey = RecordingsTableUI.GetChainSortKey(members, committed,
                RecordingsTableUI.SortColumn.LaunchTime, 0);
            Assert.Equal(double.MaxValue, launchKey);

            double durKey = RecordingsTableUI.GetChainSortKey(members, committed,
                RecordingsTableUI.SortColumn.Duration, 0);
            Assert.Equal(0, durKey);

            double statusKey = RecordingsTableUI.GetChainSortKey(members, committed,
                RecordingsTableUI.SortColumn.Status, 0);
            Assert.Equal(2, statusKey); // past (default)
        }

        // ── Name sort key (string path) ──

        [Fact]
        public void GroupSortKey_Name_ReturnsZero()
        {
            // For Name sort, the numeric key is unused (string comparison is used instead).
            // GetGroupSortKey returns 0 for Name column.
            var committed = new List<Recording> { MakeRec(100, 200) };
            var descendants = new HashSet<int> { 0 };
            double key = RecordingsTableUI.GetGroupSortKey(descendants, committed,
                RecordingsTableUI.SortColumn.Name, 0);
            Assert.Equal(0, key);
        }

        [Fact]
        public void RecordingSortKey_Name_ReturnsRowFallback()
        {
            // For Name/Phase, numeric key falls back to row position
            var rec = MakeRec(100, 200, "Zulu");
            double key = RecordingsTableUI.GetRecordingSortKey(rec, RecordingsTableUI.SortColumn.Name, 0, 3);
            Assert.Equal(3, key); // row fallback
        }

        [Fact]
        public void ChainSortKey_Name_ReturnsZero()
        {
            var committed = new List<Recording> { MakeRec(100, 200) };
            var members = new List<int> { 0 };
            double key = RecordingsTableUI.GetChainSortKey(members, committed,
                RecordingsTableUI.SortColumn.Name, 0);
            Assert.Equal(0, key);
        }

        // ── Index sort key ──

        [Fact]
        public void GroupSortKey_Index_ReturnsNegativeOne()
        {
            // Groups get -1 for Index sort so they appear before recordings (row 0+)
            var committed = new List<Recording> { MakeRec(17000, 17100) };
            var descendants = new HashSet<int> { 0 };
            double key = RecordingsTableUI.GetGroupSortKey(descendants, committed,
                RecordingsTableUI.SortColumn.Index, 0);
            Assert.Equal(-1, key);
        }

        [Fact]
        public void IndexSort_GroupBeforeRecording()
        {
            // Groups (key=-1) should sort before recordings (key=row>=0)
            var committed = new List<Recording> { MakeRec(17000, 17100) };
            var descendants = new HashSet<int> { 0 };
            double groupKey = RecordingsTableUI.GetGroupSortKey(descendants, committed,
                RecordingsTableUI.SortColumn.Index, 0);
            double recKey = RecordingsTableUI.GetRecordingSortKey(committed[0],
                RecordingsTableUI.SortColumn.Index, 0, 0);
            Assert.True(groupKey < recKey, "Group should sort before recording in Index sort");
        }

        // ── FindGroupMainRecordingIndex ──

        [Fact]
        public void MainRecording_EmptyDescendants_ReturnsNegativeOne()
        {
            var descendants = new HashSet<int>();
            var committed = new List<Recording>();
            Assert.Equal(-1, RecordingsTableUI.FindGroupMainRecordingIndex(descendants, committed));
        }

        [Fact]
        public void MainRecording_SingleNonDebris_ReturnsThatIndex()
        {
            var committed = new List<Recording> { MakeRec(17000, 17100, "Vessel") };
            var descendants = new HashSet<int> { 0 };
            Assert.Equal(0, RecordingsTableUI.FindGroupMainRecordingIndex(descendants, committed));
        }

        [Fact]
        public void MainRecording_SingleDebris_ReturnsNegativeOne()
        {
            var rec = MakeRec(17000, 17100, "Stage");
            rec.IsDebris = true;
            var committed = new List<Recording> { rec };
            var descendants = new HashSet<int> { 0 };
            Assert.Equal(-1, RecordingsTableUI.FindGroupMainRecordingIndex(descendants, committed));
        }

        [Fact]
        public void MainRecording_AllDebris_ReturnsNegativeOne()
        {
            var d1 = MakeRec(17000, 17100, "Stage1"); d1.IsDebris = true;
            var d2 = MakeRec(17050, 17150, "Stage2"); d2.IsDebris = true;
            var committed = new List<Recording> { d1, d2 };
            var descendants = new HashSet<int> { 0, 1 };
            Assert.Equal(-1, RecordingsTableUI.FindGroupMainRecordingIndex(descendants, committed));
        }

        [Fact]
        public void MainRecording_MixedEarliestIsDebris_SkipsDebrisReturnsEarliestNonDebris()
        {
            var debris = MakeRec(17000, 17100, "Booster"); debris.IsDebris = true;
            var main = MakeRec(17050, 17200, "Rocket");
            var committed = new List<Recording> { debris, main };
            var descendants = new HashSet<int> { 0, 1 };
            Assert.Equal(1, RecordingsTableUI.FindGroupMainRecordingIndex(descendants, committed));
        }

        [Fact]
        public void MainRecording_MultipleNonDebris_ReturnsEarliest()
        {
            var later = MakeRec(17100, 17300, "Second");
            var earlier = MakeRec(17000, 17200, "First");
            var committed = new List<Recording> { later, earlier };
            var descendants = new HashSet<int> { 0, 1 };
            Assert.Equal(1, RecordingsTableUI.FindGroupMainRecordingIndex(descendants, committed));
        }
    }
}
