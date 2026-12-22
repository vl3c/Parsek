using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="GhostPlaybackSkipReason.HostFiltered"/>, the reason a host gives for leaving an
    /// entry out on its own account: it has its own token and counter, it destroys a live ghost, and
    /// it reports nothing about the flight. The last cell pins that a host which never sets it logs
    /// exactly what it logged before the member existed.
    /// </summary>
    [Collection("Sequential")]
    public class GhostPlaybackSkipReasonTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostPlaybackSkipReasonTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static MockTrajectory PastEndTrajectory(bool playbackEnabled)
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.RecordingId = "r0";
            traj.VesselName = "Skipped";
            traj.PlaybackEnabled = playbackEnabled;
            return traj;
        }

        private static TrajectoryPlaybackFlags Skip(GhostPlaybackSkipReason reason)
            => new TrajectoryPlaybackFlags
                { recordingId = "r0", chainEndUT = 200, skipGhost = true, skipReason = reason };

        private static GhostPlaybackEngine EngineWithLiveGhost(List<int> destroyed)
        {
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
            engine.OnGhostDestroyed += e => destroyed.Add(e.Index);
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = "Skipped", recordingId = "r0" };
            return engine;
        }

        private static int HostFilteredCount(GhostPlaybackEngine engine)
            => (int)typeof(GhostPlaybackEngine)
                .GetField("frameSkipHostFiltered", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(engine);

        [Fact]
        public void HostFiltered_HasItsOwnToken()
        {
            Assert.Equal("host-filtered", GhostPlaybackSkipReason.HostFiltered.ToLogToken());
        }

        [Fact]
        public void EveryReason_HasADistinctValueAndToken()
        {
            string[] names = Enum.GetNames(typeof(GhostPlaybackSkipReason));
            GhostPlaybackSkipReason[] values = names
                .Select(n => (GhostPlaybackSkipReason)Enum.Parse(typeof(GhostPlaybackSkipReason), n)).ToArray();
            // Two members on one value would be two names of the same reason, which a merge of
            // two branches that both took "the next free number" produces without a conflict.
            Assert.Equal(names.Length, values.Distinct().Count());
            string[] tokens = values.Select(v => v.ToLogToken()).ToArray();
            Assert.DoesNotContain("unknown", tokens);
            Assert.Equal(tokens.Length, tokens.Distinct().Count());
        }

        [Fact]
        public void HostFiltered_IsCountedAndTheCountIsPerFrame()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.HandleSkippedPlaybackEntry(0, PastEndTrajectory(true),
                Skip(GhostPlaybackSkipReason.HostFiltered), new FrameContext { currentUT = 150, warpRate = 1f });
            engine.HandleSkippedPlaybackEntry(1, PastEndTrajectory(true),
                Skip(GhostPlaybackSkipReason.HostFiltered), new FrameContext { currentUT = 150, warpRate = 1f });
            Assert.Equal(2, HostFilteredCount(engine));

            // The production reset, not the test-only copy of it.
            typeof(GhostPlaybackEngine)
                .GetMethod("ResetPerFramePlaybackCounters", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(engine, new object[] { false });
            Assert.Equal(0, HostFilteredCount(engine));
        }

        [Fact]
        public void HostFiltered_PastEnd_DestroysTheLiveGhostAndFiresNoCompletion()
        {
            var destroyed = new List<int>();
            GhostPlaybackEngine engine = EngineWithLiveGhost(destroyed);

            engine.HandleSkippedPlaybackEntry(0, PastEndTrajectory(true),
                Skip(GhostPlaybackSkipReason.HostFiltered), new FrameContext { currentUT = 500, warpRate = 1f });

            Assert.Empty(engine.ghostStates);
            Assert.Equal(new[] { 0 }, destroyed);
            Assert.Empty(engine.PendingCompletedEventsForTesting);
            Assert.Contains(logLines, l => l.Contains("[Engine]")
                && l.Contains("Ghost #0 \"Skipped\" destroyed (host-filtered)"));
            Assert.DoesNotContain(logLines, l => l.Contains("Disabled past-end completion"));
        }

        [Fact]
        public void PlaybackDisabled_PastEnd_DoesFireTheCompletion()
        {
            // The contrast the member exists for: the same entry hidden by the player.
            var destroyed = new List<int>();
            GhostPlaybackEngine engine = EngineWithLiveGhost(destroyed);

            engine.HandleSkippedPlaybackEntry(0, PastEndTrajectory(false),
                Skip(GhostPlaybackSkipReason.PlaybackDisabled), new FrameContext { currentUT = 500, warpRate = 1f });

            Assert.Equal(new[] { 0 }, destroyed);
            Assert.Single(engine.PendingCompletedEventsForTesting);
        }

        [Fact]
        public void HostFiltered_FrameSummary_NamesItOnlyWhenAHostFiltered()
        {
            var filtered = new GhostPlaybackFrameCounters { hostFiltered = 3, active = 2 };
            Assert.True(GhostPlaybackEngine.ShouldEmitFrameSummary(filtered));
            Assert.EndsWith("missionLoopUnitInactive=0 hostFiltered=3] active=2",
                GhostPlaybackEngine.BuildFrameSummaryMessage(filtered));

            var plain = new GhostPlaybackFrameCounters { missionLoopUnitInactive = 1, active = 2 };
            Assert.EndsWith("missionLoopUnitInactive=1] active=2",
                GhostPlaybackEngine.BuildFrameSummaryMessage(plain));
        }
    }
}
