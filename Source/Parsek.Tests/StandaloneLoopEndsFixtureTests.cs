using System;
using System.Linq;
using Parsek;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Headless guards for the <c>standalone-loop-ends</c> preset behind lane SLE-1
    /// (<see cref="StandaloneLoopEndsFixture"/>): a drift that would keep either loop off the
    /// reuse path (an overlap, a loop the engine refuses, a crash that does not end the pass)
    /// reds here instead of flying a vacuous lane.
    /// </summary>
    [Collection("Sequential")]
    public class StandaloneLoopEndsFixtureTests : IDisposable
    {
        public StandaloneLoopEndsFixtureTests()
        {
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static Recording Load(RecordingBuilder b, TerminalState terminal)
        {
            var rec = new Recording
            {
                LoopPlayback = b.GetLoopPlayback(),
                LoopIntervalSeconds = b.GetLoopIntervalSeconds(),
                LoopTimeUnit = LoopTimeUnit.Sec,
                TerminalStateValue = terminal,
            };
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(b.BuildTrajectoryNode(), rec);
            return rec;
        }

        [Fact]
        public void TheCrash_FillsItsWholePeriodAndNeverOverlaps()
        {
            Recording rec = Load(StandaloneLoopEndsFixture.BuildCrashRecording(), TerminalState.Destroyed);
            double duration = rec.EndUT - rec.StartUT;
            Assert.Equal(StandaloneLoopEndsFixture.CrashPeriodSeconds, duration);
            Assert.True(GhostPlaybackEngine.ShouldLoopPlayback(rec));
            Assert.False(GhostPlaybackLogic.IsOverlapLoop(rec.LoopIntervalSeconds, duration));
            Assert.True(GhostPlaybackLogic.ShouldTriggerExplosionAtPlaybackUT(
                rec, GhostPlaybackEngine.ResolveLoopPlaybackEndpointUT(rec)));
        }

        [Fact]
        public void TheWait_PausesBetweenRuns()
        {
            Recording rec = Load(StandaloneLoopEndsFixture.BuildWaitRecording(), TerminalState.Landed);
            double duration = rec.EndUT - rec.StartUT;
            Assert.True(GhostPlaybackEngine.ShouldLoopPlayback(rec));
            Assert.Equal(10.0, rec.LoopIntervalSeconds - duration);
            Assert.False(GhostPlaybackLogic.IsOverlapLoop(rec.LoopIntervalSeconds, duration));
            Assert.False(GhostPlaybackLogic.ShouldTriggerExplosionAtPlaybackUT(
                rec, GhostPlaybackEngine.ResolveLoopPlaybackEndpointUT(rec)));
        }

        [Fact]
        public void BothRunsLieBeforeTheSaveAndCarryAWholeCraft()
        {
            foreach (RecordingBuilder b in new[]
                { StandaloneLoopEndsFixture.BuildCrashRecording(), StandaloneLoopEndsFixture.BuildWaitRecording() })
            {
                Assert.True(b.GetStartUT() + StandaloneLoopEndsFixture.DurationSeconds
                    < StandaloneLoopEndsFixture.HostSaveUT);
                ConfigNode node = b.Build();
                ConfigNode snapshot = node.GetNodes().Single(n => n.name == "GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(StandaloneLoopEndsFixture.GhostPartCount, snapshot.GetNodes("PART").Length);
            }
        }
    }
}
