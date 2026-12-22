using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REC3-4 / REC4-4: MergeInto leaves the merged row with the absorbed (later) row's
    /// end-of-flight data.
    /// </summary>
    [Collection("Sequential")]
    public class MergeIntoEndFieldsTests : IDisposable
    {
        public MergeIntoEndFieldsTests() { ParsekLog.SuppressLogging = true; }
        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static Recording Segment(int index, double startUT, double endUT)
        {
            var rec = new Recording
            {
                ChainId = "chain1", ChainIndex = index, ChainBranch = 0,
                SegmentPhase = "exo", SegmentBodyName = "Mun", PlaybackEnabled = true,
                LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, altitude = 50000 });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, altitude = 50000 });
            return rec;
        }

        private static Recording Merged(Action<Recording> setEnd, Action<Recording> setStart = null)
        {
            Recording a = Segment(0, 17000, 17030), b = Segment(1, 17030, 17060);
            setStart?.Invoke(a);
            setEnd(b);
            Assert.True(RecordingOptimizer.CanAutoMerge(a, b), "the pair must really merge");
            Assert.NotNull(RecordingOptimizer.MergeInto(a, b));
            return a;
        }

        [Fact]
        public void DestroyedEnd_KeepsVesselDestroyed()
        {
            Recording m = Merged(b => b.MarkDestroyedAtTerminal(17060, "test"));
            Assert.Equal(TerminalState.Destroyed, m.TerminalStateValue);
            Assert.True(m.VesselDestroyed);
        }

        [Fact]
        public void EndBiome_IsCarried()
            => Assert.Equal("Midlands", Merged(b => b.EndBiome = "Midlands", a => a.EndBiome = "Highlands").EndBiome);

        [Fact]
        public void VesselSituation_IsCarried()
            => Assert.Equal("Landed on Mun", Merged(b => b.VesselSituation = "Landed on Mun").VesselSituation);

        [Fact]
        public void ABlankLaterEnd_ReplacesTheSeamsOwnText()
        {
            Recording merged = Merged(
                b => { b.EndBiome = null; b.VesselSituation = null; },
                a => { a.EndBiome = "Highlands"; a.VesselSituation = "Orbiting Mun"; });

            Assert.Null(merged.EndBiome);
            Assert.Null(merged.VesselSituation);
        }

        [Fact]
        public void TransferTarget_IsCarried()
            => Assert.Equal(777u, Merged(b => b.TransferTargetVesselPid = 777u).TransferTargetVesselPid);

        [Fact]
        public void RouteWindows_AreAppended()
            => Assert.Equal(2, Merged(
                b => b.RouteConnectionWindows = new List<RouteConnectionWindow> { new RouteConnectionWindow() },
                a => a.RouteConnectionWindows = new List<RouteConnectionWindow> { new RouteConnectionWindow() })
                .RouteConnectionWindows.Count);

        [Fact]
        public void SpawnSupersededBy_IsCarried()
            => Assert.Equal("later", Merged(b => b.TerminalSpawnSupersededByRecordingId = "later")
                .TerminalSpawnSupersededByRecordingId);
    }
}
