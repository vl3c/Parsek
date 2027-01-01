using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo WARP-FLICKER-FLOODS-RECORDING, the recordings made before the fix: a walk that starts in
    /// the middle of tens of thousands of glow events sets each part's glow once.
    /// </summary>
    [Collection("Sequential")]
    public class GlowEventCatchUpTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GlowEventCatchUpTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static List<PartEvent> Swings(int count, int parts)
        {
            PartEventType[] types =
            {
                PartEventType.ThermalAnimationHot, PartEventType.ThermalAnimationMedium,
                PartEventType.ThermalAnimationCold
            };
            var events = new List<PartEvent>(count);
            for (int i = 0; i < count; i++)
                events.Add(new PartEvent
                {
                    ut = 1000.0 + 20.0 * (i / parts), partPersistentId = (uint)(100 + i % parts),
                    eventType = types[i / parts % 3], partName = "radiator", moduleIndex = 2
                });
            return events;
        }

        [Fact]
        public void LastOfEachPart_UpToTheTime()
        {
            List<PartEvent> events = Swings(600, 6);
            events[300] = new PartEvent
            { ut = events[300].ut, partPersistentId = 9u, eventType = PartEventType.LightOn };
            double ut = events[500].ut;
            Dictionary<uint, int> last = GhostPlaybackLogic.FindLastHeatEvents(events, 0, ut);
            Assert.Equal(new[] { 100u, 101u, 102u, 103u, 104u, 105u }, last.Keys.OrderBy(k => k));
            Assert.All(last, pair =>
            {
                Assert.True(events[pair.Value].ut <= ut);
                Assert.DoesNotContain(events.Skip(pair.Value + 1).TakeWhile(e => e.ut <= ut),
                    e => e.partPersistentId == pair.Key);
            });
        }

        [Fact]
        public void ShortWalk_LooksForNothing()
        {
            List<PartEvent> events = Swings(600, 6);
            Assert.Null(GhostPlaybackLogic.FindLastHeatEvents(events, 0, events[30].ut));
            Assert.Null(GhostPlaybackLogic.FindLastHeatEvents(events, 590, double.MaxValue));
            Assert.Null(GhostPlaybackLogic.FindLastHeatEvents(null, 0, 1.0));
        }

        [UnityEntryFact]
        public void Walk_AppliesOneGlowPerPart_AndEveryOtherEvent()
        {
            List<PartEvent> events = Swings(48000, 6);
            events.Insert(24000, new PartEvent
            { ut = events[24000].ut, partPersistentId = 9u, eventType = PartEventType.Docked, partName = "port" });
            var rec = new Recording { RecordingId = "swings" };
            rec.PartEvents.AddRange(events);
            var state = new GhostPlaybackState
            {
                ghost = PartEventApplyCharacterizationTests.FakeLiveGhost(),
                heatInfos = new Dictionary<uint, HeatGhostInfo>()
            };
            for (uint pid = 100; pid < 106; pid++)
                state.heatInfos[pid] = new HeatGhostInfo
                { partPersistentId = pid, transforms = new List<HeatTransformState>() };

            GhostPlaybackLogic.ApplyPartEvents(3, rec, double.MaxValue, state);

            Assert.Equal(events.Count, state.partEventIndex);
            string heat = Assert.Single(logLines, l => l.Contains("surface=heat"));
            Assert.Contains("family=" + events[events.Count - 1].eventType, heat);
            Assert.Contains("applied=0 skipped=6 ", heat);
            Assert.Contains(logLines, l => l.Contains("family=Docked"));
            Assert.Contains(logLines, l => l.Contains("passed over 47994 glow events"));
        }
    }
}
