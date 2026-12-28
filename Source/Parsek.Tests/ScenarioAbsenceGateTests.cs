using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Space Center and Tracking Station hosts stand down while the scene is being left and
    /// its scenario is gone (lane LX-4, todo LOOP-BUILT-WHILE-LEAVING). Their Update is a
    /// MonoBehaviour callback that cannot run headless, so the gate is driven here and its place
    /// ahead of the work is read from the source.
    /// </summary>
    [Collection("Sequential")]
    public class ScenarioAbsenceGateTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public ScenarioAbsenceGateTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Fact]
        public void ScenarioThere_EveryFrameRuns_AndNothingIsLogged()
        {
            var gate = new ScenarioAbsenceGate("KSC");
            for (int i = 0; i < 3; i++) Assert.False(gate.SkipFrame(true));
            Assert.Empty(logLines);
        }

        [Fact]
        public void ScenarioGone_FramesAreSkipped_WithOneLineForEachTime()
        {
            var gate = new ScenarioAbsenceGate("KSC");
            for (int i = 0; i < 3; i++) Assert.True(gate.SkipFrame(false));
            Assert.Single(logLines, l => l.Contains("[KSC]") && l.Contains("No ParsekScenario instance"));

            Assert.False(gate.SkipFrame(true));
            Assert.False(gate.SkipFrame(true));
            Assert.Single(logLines, l => l.Contains("ParsekScenario is back after 3 skipped frame(s)"));

            Assert.True(gate.SkipFrame(false));
            Assert.Equal(2, logLines.Count(l => l.Contains("No ParsekScenario instance")));
        }

        [Theory]
        [InlineData("ParsekKSC.cs", "kscLedgerClock.Advance(", "DriveMissionLoopUnits(", "UpdateKscRecordingPlayback(")]
        [InlineData("ParsekTrackingStation.cs", "tsLedgerClock.Advance(", "DriveMissionLoopUnits(",
            "UpdateTrackingStationGhostLifecycle(")]
        public void Update_AsksTheGateBeforeAnythingThatReadsTheTimeline(string file, params string[] work)
        {
            string src = Code(file);
            int update = src.IndexOf("void Update()", StringComparison.Ordinal);
            int gate = src.IndexOf("if (scenarioGate.SkipFrame(!object.ReferenceEquals(null, ParsekScenario.Instance))) return;", update, StringComparison.Ordinal);
            Assert.True(update > 0 && gate > update);
            foreach (string call in work.Concat(new[] { "VesselNameStore.SelfHealTick(", "RecordingStore.CommittedRecordings" }))
            {
                int at = src.IndexOf(call, update, StringComparison.Ordinal);
                Assert.True(at > gate, call + " runs before the gate in " + file);
            }
        }

        [Fact]
        public void TrackingStationMarkers_AreNotDrawnWithoutTheScenario()
        {
            string src = Code("ParsekTrackingStation.cs");
            int onGui = src.IndexOf("void OnGUI()", StringComparison.Ordinal);
            int gate = src.IndexOf("if (object.ReferenceEquals(null, ParsekScenario.Instance))", onGui, StringComparison.Ordinal);
            int draw = src.IndexOf("DrawAtmosphericMarkers();", onGui, StringComparison.Ordinal);
            Assert.True(onGui > 0 && gate > onGui && draw > gate);
        }

        private static string Code(string file) => SourceScanText.ReadCode(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
            "Source", "Parsek", "Controllers", file));
    }
}
