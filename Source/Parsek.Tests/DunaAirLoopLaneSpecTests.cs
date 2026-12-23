using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The pre-flight model of the lane that loops B17A's recorded flight (braking in Duna's air, then an
    /// orbit): the stops are recomputed from the unit the real builder makes of the fixture, for a loop
    /// switched on by this build. The edge and the wait beside Duna are flown by ArrivalHoldSeamTests, the turn
    /// lines are read by DepartureTurnLaneSyncTests.
    /// </summary>
    [Collection("Sequential")]
    public class DunaAirLoopLaneSpecTests : IDisposable
    {
        private const string Fixture = "duna-aerocapture-recorded";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public DunaAirLoopLaneSpecTests(ITestOutputHelper output)
        {
            this.output = output;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        private static double Live(GhostPlaybackLogic.LoopUnit unit, Recording transfer, int window, double loopUT)
        {
            Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                unit.ResolveReaimMemberKey(transfer.RecordingId, transfer.OrbitSegments), transfer.OrbitSegments,
                unit.ReaimPlan.Value, unit.ReaimSchedule.Value, window, out _));
            double from = unit.ReaimSchedule.Value.DepartureUTForWindow(window) + 1.0;
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, from, loopUT, out double live));
            return live;
        }

        [Fact]
        public void Probe()
        {
            using (new StockReaimBodies())
            {
                GhostPlaybackLogic.LoopUnit unit = DepartureTurnLaneSyncTests.Unit(Fixture, 0.0, out Recording transfer, trueWindows: true);
                output.WriteLine("anchor " + unit.PhaseAnchorUT.ToString("R", IC) + " launch " + unit.LaunchUTForCycle(0).ToString("F1", IC) + " " + unit.LaunchUTForCycle(1).ToString("F1", IC)
                    + " cadence " + unit.CadenceSeconds.ToString("R", IC) + " dep " + unit.ReaimSchedule.Value.DepartureUTForWindow(0).ToString("F1", IC) + " members " + unit.MemberIndices.Length);
                foreach (double ut in new[] { 9127699.49, 9142938.0, 9143153.99, 9143199.13, 9161231.7, 9161234.4, 9167973.0, 9167981.0, 9169283.67, 9169414.35, 9169426.97, 9169709.25, 9169774.67, 9175766.4, 9175771.7, 9175787.9, 9175847.0 })
                    output.WriteLine(ut.ToString("F1", IC) + " w0 " + Live(unit, transfer, 0, ut).ToString("F1", IC) + " w1 " + Live(unit, transfer, 1, ut).ToString("F1", IC));
                foreach (string l in lines.Where(l => !l.Contains("[Optimizer]") && !l.Contains("RecordingStore")).Distinct().Take(120)) output.WriteLine(l);
            }
        }
    }
}
