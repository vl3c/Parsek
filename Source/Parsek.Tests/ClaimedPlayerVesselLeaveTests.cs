using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY, the F9 half: a non-Re-Fly flight load onto a
    /// vessel a committed later flight claims ghosts it as before, then leaves FLIGHT for the
    /// Space Center with one screen message naming the vessel and the date it becomes flyable.
    /// The decision, the chain lookup, the message and the queued notice are pure or headless.
    /// </summary>
    [Collection("Sequential")]
    public class ClaimedPlayerVesselLeaveTests : IDisposable
    {
        private const uint Station = 3620499050u;
        private const uint Depot = 2307686926u;

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();

        public ClaimedPlayerVesselLeaveTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ScreenMessageSinkForTesting = (msg, duration) => screenMessages.Add(msg);
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            RewindContext.ResetForTesting();
            RewindInvokeContext.ResetForTesting();
            ClaimedPlayerVesselLeave.ResetForTesting();
        }

        public void Dispose()
        {
            ClaimedPlayerVesselLeave.ResetForTesting();
            RewindInvokeContext.ResetForTesting();
            RewindContext.ResetForTesting();
            SessionSuppressionState.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static ClaimedPlayerVesselLeave.LeaveDecision Decide(
            uint pid = Station, bool ghosted = true, bool reFly = false, bool rewind = false,
            bool rewatch = false, bool otherActive = false, bool seam = false, bool busy = false)
        {
            return ClaimedPlayerVesselLeave.Decide(pid, ghosted, reFly, rewind, rewatch, otherActive, seam, busy);
        }

        // ---------------------------------------------------------------- the decision

        [Fact]
        public void Decide_GhostedPlayerVesselOutsideReFly_Leaves()
        {
            var d = Decide();
            Assert.Equal(ClaimedPlayerVesselLeave.LeaveAction.Leave, d.Action);
            Assert.Equal(ClaimedPlayerVesselLeave.ReasonLeave, d.Reason);
        }

        [Fact]
        public void Decide_NoPlayerVessel_Stays()
        {
            var d = Decide(pid: 0u);
            Assert.Equal(ClaimedPlayerVesselLeave.LeaveAction.Stay, d.Action);
            Assert.Equal(ClaimedPlayerVesselLeave.ReasonNoPlayerVessel, d.Reason);
        }

        [Fact]
        public void Decide_PlayerVesselNotGhostedByTheFeed_Stays()
        {
            // The ordinary flight load: nothing claimed the player's vessel.
            var d = Decide(ghosted: false);
            Assert.Equal(ClaimedPlayerVesselLeave.LeaveAction.Stay, d.Action);
            Assert.Equal(ClaimedPlayerVesselLeave.ReasonNotGhosted, d.Reason);
        }

        [Fact]
        public void Decide_ReFlySession_StaysEvenWhenTheSeamIsBusy()
        {
            var d = Decide(reFly: true, seam: true, busy: true);
            Assert.Equal(ClaimedPlayerVesselLeave.LeaveAction.Stay, d.Action);
            Assert.Equal(ClaimedPlayerVesselLeave.ReasonReFly, d.Reason);
        }

        [Fact]
        public void Decide_RewindLoad_Stays()
        {
            var d = Decide(rewind: true);
            Assert.Equal(ClaimedPlayerVesselLeave.LeaveAction.Stay, d.Action);
            Assert.Equal(ClaimedPlayerVesselLeave.ReasonRewindLoad, d.Reason);
        }

        [Fact]
        public void Decide_MissionRewatch_Stays()
        {
            var d = Decide(rewatch: true);
            Assert.Equal(ClaimedPlayerVesselLeave.LeaveAction.Stay, d.Action);
            Assert.Equal(ClaimedPlayerVesselLeave.ReasonRewatch, d.Reason);
        }

        [Fact]
        public void Decide_AnotherVesselBecameActive_Stays()
        {
            var d = Decide(otherActive: true, seam: true);
            Assert.Equal(ClaimedPlayerVesselLeave.LeaveAction.Stay, d.Action);
            Assert.Equal(ClaimedPlayerVesselLeave.ReasonOtherVesselActive, d.Reason);
        }

        [Fact]
        public void Decide_SeamStepPending_Defers()
        {
            var d = Decide(seam: true, busy: true);
            Assert.Equal(ClaimedPlayerVesselLeave.LeaveAction.Defer, d.Action);
            Assert.Equal(ClaimedPlayerVesselLeave.ReasonSeamStepPending, d.Reason);
        }

        [Fact]
        public void Decide_SceneBusy_Defers()
        {
            var d = Decide(busy: true);
            Assert.Equal(ClaimedPlayerVesselLeave.LeaveAction.Defer, d.Action);
            Assert.Equal(ClaimedPlayerVesselLeave.ReasonSceneBusy, d.Reason);
        }

        // ---------------------------------------------------------------- the holding chain

        private static GhostChain Chain(uint key, double spawnUT, params uint[] folded)
        {
            var chain = new GhostChain { OriginalVesselPid = key, SpawnUT = spawnUT, GhostStartUT = 100.0 };
            foreach (uint pid in folded)
                chain.AddClaimedVessel(pid, null, 200.0);
            return chain;
        }

        [Fact]
        public void TryFindHoldingChainSpawnUT_ChainKey_ReturnsItsSpawnUT()
        {
            var chains = new Dictionary<uint, GhostChain> { [Station] = Chain(Station, 8951.5) };
            Assert.True(ClaimedPlayerVesselLeave.TryFindHoldingChainSpawnUT(chains, Station, out double ut));
            Assert.Equal(8951.5, ut);
        }

        [Fact]
        public void TryFindHoldingChainSpawnUT_FoldedClaim_ReturnsTheHoldingChain()
        {
            var chains = new Dictionary<uint, GhostChain> { [Station] = Chain(Station, 9000.0, Depot) };
            Assert.True(ClaimedPlayerVesselLeave.TryFindHoldingChainSpawnUT(chains, Depot, out double ut));
            Assert.Equal(9000.0, ut);
        }

        [Fact]
        public void TryFindHoldingChainSpawnUT_TwoChains_EarliestWins()
        {
            var chains = new Dictionary<uint, GhostChain>
            {
                [Station] = Chain(Station, 9500.0),
                [Depot] = Chain(Depot, 9100.0, Station),
            };
            Assert.True(ClaimedPlayerVesselLeave.TryFindHoldingChainSpawnUT(chains, Station, out double ut));
            Assert.Equal(9100.0, ut);
        }

        [Fact]
        public void TryFindHoldingChainSpawnUT_NoChainOrPid_False()
        {
            Assert.False(ClaimedPlayerVesselLeave.TryFindHoldingChainSpawnUT(null, Station, out double a));
            Assert.True(double.IsNaN(a));
            var chains = new Dictionary<uint, GhostChain> { [Depot] = Chain(Depot, 9000.0) };
            Assert.False(ClaimedPlayerVesselLeave.TryFindHoldingChainSpawnUT(chains, Station, out double b));
            Assert.False(ClaimedPlayerVesselLeave.TryFindHoldingChainSpawnUT(chains, 0u, out double c));
        }

        // ---------------------------------------------------------------- the message

        [Fact]
        public void BuildMessage_NamesTheVesselAndTheDate()
        {
            string msg = ClaimedPlayerVesselLeave.BuildMessage("Station A", 8951.5, "Y1, D2, 0:29:11");
            Assert.Equal("Station A is held for a committed later flight and can be flown from Y1, D2, 0:29:11. "
                + "Returned to the Space Center.", msg);
        }

        [Fact]
        public void BuildMessage_FormatterFailed_NamesTheRawUT()
        {
            string msg = ClaimedPlayerVesselLeave.BuildMessage("Station A", 8951.5, null);
            Assert.Contains("can be flown from UT 8952.", msg);
        }

        [Fact]
        public void BuildMessage_NoHoldingChain_NamesNoTime()
        {
            string msg = ClaimedPlayerVesselLeave.BuildMessage(null, double.NaN, null);
            Assert.StartsWith("This vessel is held", msg);
            Assert.Contains("once its committed flight ends.", msg);
        }

        [Fact]
        public void BuildMessage_IsPlainAscii()
        {
            string msg = ClaimedPlayerVesselLeave.BuildMessage("Station A", 8951.5, "Y1, D2");
            foreach (char c in msg)
                Assert.True(c < 128, "non-ASCII char in the leave message: " + (int)c);
        }

        // ---------------------------------------------------------------- the queued notice

        [Fact]
        public void DecideNoticeStep_Table()
        {
            Assert.Equal(ClaimedPlayerVesselLeave.NoticeStep.GiveUp,
                ClaimedPlayerVesselLeave.DecideNoticeStep(false, false, 1, 10));
            Assert.Equal(ClaimedPlayerVesselLeave.NoticeStep.Posted,
                ClaimedPlayerVesselLeave.DecideNoticeStep(true, true, 1, 10));
            Assert.Equal(ClaimedPlayerVesselLeave.NoticeStep.KeepWaiting,
                ClaimedPlayerVesselLeave.DecideNoticeStep(true, false, 9, 10));
            Assert.Equal(ClaimedPlayerVesselLeave.NoticeStep.GiveUp,
                ClaimedPlayerVesselLeave.DecideNoticeStep(true, false, 10, 10));
        }

        [Fact]
        public void TickPendingNotice_Queued_PostsOnceAndLogs()
        {
            ClaimedPlayerVesselLeave.QueueNotice("Station A is held");
            ClaimedPlayerVesselLeave.TickPendingNotice();
            ClaimedPlayerVesselLeave.TickPendingNotice();

            Assert.Equal(new[] { "Station A is held" }, screenMessages);
            Assert.Null(ClaimedPlayerVesselLeave.PendingNoticeForTesting);
            Assert.Contains(logLines, l => l.Contains("[ClaimedLeave]")
                && l.Contains("Leave notice shown at the Space Center frames=1"));
        }

        [Fact]
        public void TickPendingNotice_NothingQueued_IsInert()
        {
            ClaimedPlayerVesselLeave.TickPendingNotice();
            Assert.Empty(screenMessages);
            Assert.DoesNotContain(logLines, l => l.Contains("Leave notice"));
        }

        [Fact]
        public void ResetPendingNotice_DropsAQueuedMessage()
        {
            ClaimedPlayerVesselLeave.QueueNotice("Station A is held");
            ClaimedPlayerVesselLeave.ResetPendingNotice();
            ClaimedPlayerVesselLeave.TickPendingNotice();
            Assert.Empty(screenMessages);
        }

        // ---------------------------------------------------------------- the flight-ready entry

        [Fact]
        public void OnFlightReady_NotGhostedByTheFeed_StaysAndLogs()
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            host.OnFlightReadyClaimedPlayerVesselLeave(Station, ghostedByChainFeed: false);

            Assert.Contains(logLines, l => l.Contains("[ClaimedLeave]")
                && l.Contains("Flight ready: staying pid=3620499050 reason="
                    + ClaimedPlayerVesselLeave.ReasonNotGhosted));
            Assert.DoesNotContain(logLines, l => l.Contains("leave for the Space Center scheduled"));
        }

        [Fact]
        public void OnFlightReady_ReFlyRewindStayBeforeAnyCoroutine()
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            RewindInvokeContext.Pending = true;
            host.OnFlightReadyClaimedPlayerVesselLeave(Station, ghostedByChainFeed: true);

            Assert.Contains(logLines, l => l.Contains("[ClaimedLeave]")
                && l.Contains("reason=" + ClaimedPlayerVesselLeave.ReasonRewindLoad));
            Assert.DoesNotContain(logLines, l => l.Contains("leave for the Space Center scheduled"));
        }

    }
}
