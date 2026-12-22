using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    // The "Map presence retained through the continuation gap" line is Info once per recording.
    // Its key carries a prefix, and the reseed pass prunes keys of recordings no longer committed;
    // a prune that compared the raw key dropped it every pass, so the Info printed again on every
    // reseed (2,577 lines in one Steam session, up to 841 a minute).
    [Collection("Sequential")]
    public class ContinuationRetentionLogOnceTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public ContinuationRetentionLogOnceTests()
        {
            GhostMapPresence.ClearFlightMapPresenceState();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = false;
        }

        public void Dispose()
        {
            GhostMapPresence.ClearFlightMapPresenceState();
            ParsekLog.ResetTestOverrides();
        }

        private static Recording Rec(string id)
        {
            return new Recording { RecordingId = id, VesselName = "Duna 2 - Fly-by" };
        }

        private int ContinuationInfoCount()
        {
            int n = 0;
            foreach (string l in logLines)
                if (l.Contains("[INFO][Policy]")
                    && l.Contains("Map presence retained through the continuation gap"))
                    n++;
            return n;
        }

        [Fact]
        public void ContinuationRetention_LogsInfoOnce_AcrossReseedPrunes()
        {
            var rec = Rec("e2434f54");
            var committed = new List<Recording> { Rec("other"), rec };

            GhostMapPresence.LogFlightContinuationMapRetention(rec, 1, 100.0, 200.0, "carrier");
            for (int pass = 0; pass < 5; pass++)
            {
                GhostMapPresence.PruneTerminalMapRetentionLogKeys(committed);
                GhostMapPresence.LogFlightContinuationMapRetention(rec, 1, 100.0 + pass, 200.0, "carrier");
            }

            Assert.Equal(1, ContinuationInfoCount());
        }

        [Fact]
        public void ContinuationRetention_KeyDropped_WhenRecordingLeavesCommittedList()
        {
            var rec = Rec("gone");
            GhostMapPresence.LogFlightContinuationMapRetention(rec, 0, 1.0, 2.0, null);
            Assert.Contains(GhostMapPresence.ContinuationRetentionLogKeyPrefix + "gone",
                GhostMapPresence.flightTerminalMapRetentionLoggedIds);

            GhostMapPresence.PruneTerminalMapRetentionLogKeys(new List<Recording> { Rec("other") });

            Assert.DoesNotContain(GhostMapPresence.ContinuationRetentionLogKeyPrefix + "gone",
                GhostMapPresence.flightTerminalMapRetentionLoggedIds);
        }

        [Fact]
        public void ContinuationRetention_NullIdKeyedByIndex_SurvivesPrune()
        {
            var rec = new Recording { RecordingId = null, VesselName = "x" };
            var committed = new List<Recording> { Rec("a"), rec };

            GhostMapPresence.LogFlightContinuationMapRetention(rec, 1, 1.0, 2.0, null);
            GhostMapPresence.PruneTerminalMapRetentionLogKeys(committed);
            GhostMapPresence.LogFlightContinuationMapRetention(rec, 1, 1.0, 2.0, null);

            Assert.Equal(1, ContinuationInfoCount());
        }

        [Theory]
        [InlineData("continuation|abc", "abc")]
        [InlineData("abc", "abc")]
        [InlineData("continuation|", "")]
        [InlineData(null, null)]
        public void RetentionLogKeyRecordingPart_StripsOnlyTheContinuationPrefix(string key, string expected)
        {
            Assert.Equal(expected, GhostMapPresence.RetentionLogKeyRecordingPart(key));
        }
    }
}
