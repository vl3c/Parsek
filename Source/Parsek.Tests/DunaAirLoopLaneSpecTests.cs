using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The pre-flight model of lanes V3A (B17A's recorded flight: slowed down in Duna's air, then an orbit) and
    /// V3P (B17P's: 24 turns round Duna, then the landing): the stops are recomputed from the unit the real
    /// builder makes of each fixture, for a loop switched on by this build. The edge and the wait beside Duna are flown by ArrivalHoldSeamTests, the turn
    /// lines are read by DepartureTurnLaneSyncTests.
    /// </summary>
    [Collection("Sequential")]
    public class DunaAirLoopLaneSpecTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();
        private readonly double[] turn = new double[2];
        private GhostPlaybackLogic.LoopUnit unit;
        private Recording transfer;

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

        // Every stop of a lane, read back as the recorded instant it stands at: the lane's own script against the
        // unit's clock, so a moved clock or a mistyped stop fails here and not in a flight.
        private void Check(string specName, string fixture, long windowEnd, (double Rec, double By, int MaxRate)[] want, int onNextLaunch = 0)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(specName);
            Assert.Contains("fixtures/saves/" + fixture + "\"", spec);
            List<(double Ut, int Rate)> stops = Regex.Matches(spec, "\\n  \\{ cmd = \"WarpToUT\", args = \\{ ut = \"([0-9]+)\", maxRate = \"([0-9]+)\"")
                .Cast<Match>().Select(m => (double.Parse(m.Groups[1].Value, IC), int.Parse(m.Groups[2].Value, IC))).ToList();
            using (LoopWorld world = LoopWorld.StockAsTheGameReadsIt())
            {
                unit = DepartureTurnLaneSyncTests.Unit(fixture, 0.0, out transfer, bodies: world.Bodies);
                Assert.NotNull(unit.PathClock);
                Assert.Equal(want.Length + 3, stops.Count);
                Assert.Equal(stops.Select(s => s.Ut).OrderBy(x => x), stops.Select(s => s.Ut));
                Assert.InRange(stops[0].Ut, unit.ReaimSchedule.Value.DepartureUTForWindow(0) + 100000.0, stops[1].Ut);
                for (int i = 0; i < want.Length; i++)
                {
                    double live = Live(i < want.Length - onNextLaunch ? 0 : 1, want[i].Rec) + want[i].By;
                    output.WriteLine(stops[i + 2].Ut.ToString("F0", IC) + " wanted " + live.ToString("F1", IC));
                    Assert.InRange(stops[i + 2].Ut - live, -1.0, 1.0);
                    Assert.Equal(want[i].MaxRate, stops[i + 2].Rate);
                }
                double span = unit.LaunchUTForCycle(1) + (Live(1, windowEnd) - unit.LaunchUTForCycle(1));
                Assert.InRange(stops.Last().Ut - span, 60.0, 600.0);
                // The lines the build and the windows write.
                foreach (int w in new[] { 0, 1 })
                    Assert.NotNull(ReaimPlaybackResolver.Shared.ResolveForFrame(unit.ResolveReaimMemberKey(transfer.RecordingId, transfer.OrbitSegments),
                        transfer, unit.ReaimPlan.Value, unit.ReaimSchedule.Value, w, out long _));
                List<string> built = DepartureTurnLaneSyncTests.Patterns(spec, "required").Where(p => p.Contains("MissionLoopUnit: ")).ToList();
                Assert.True(built.Count >= 3);
                foreach (string p in built)
                    Assert.True(lines.Any(l => Regex.IsMatch(l, p)), "no line for " + p);
                foreach (string p in DepartureTurnLaneSyncTests.Patterns(spec, "forbidden"))
                    Assert.False(lines.Any(l => Regex.IsMatch(l, p)), "a good run writes " + p + "\n" + lines.FirstOrDefault(l => Regex.IsMatch(l, p)));
            }
        }

        private double Live(int window, double loopUT)
        {
            Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                unit.ResolveReaimMemberKey(transfer.RecordingId, transfer.OrbitSegments), transfer.OrbitSegments,
                unit.ReaimPlan.Value, unit.ReaimSchedule.Value, window, out ReaimPlaybackResolver.WindowDecision d));
            turn[window] = d.OrbitArrivalTurnDeg;
            double from = unit.ReaimSchedule.Value.DepartureUTForWindow(window) + 1.0;
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, from, loopUT, out double live));
            return live;
        }

        // The later row's line, with the angle the window is drawn with.
        private void CheckPiece(string specName, string piece)
        {
            List<string> pins = DepartureTurnLaneSyncTests.Patterns(DepartureTurnLaneSyncTests.ReadSpec(specName), "required")
                .Where(p => p.Contains("later piece turned: ")).ToList();
            Assert.Equal(2, pins.Count);
            for (int w = 0; w < 2; w++)
            {
                string line = "[Parsek][INFO][Reaim] later piece turned: piece=" + piece + " use=landing window=" + w.ToString(IC) + " psi=" + turn[w].ToString("F3", IC);
                Assert.True(Regex.IsMatch(line, pins[w]), line + "\n" + pins[w]);
            }
        }

        [Fact]
        public void V3A_StopsAtTheBurns_TheAirPass_AndTheParkingBurn()
        {
            const string spec = "V3A-duna-aerocapture-loop.toml";
            // stands: the clock's last second before the edge, where it stands while the ship flies on round the Sun.
            const double leaves = 9127699.4885, stands = leaves - GhostPlaybackLogic.AimedArrivalStandSeconds - 0.01;
            Check(spec, "duna-aerocapture-recorded", 9175849, new[] {
                (stands, -300.0, 10000), (stands, 300.0, 50), (leaves, -300.0, 100000), (leaves, 300.0, 50),
                (9142923.51, -60.0, 10000), (9143199.13, 60.0, 50),    // the burn at the edge and the orbit inside it
                (9161231.71, -60.0, 10000), (9161234.41, 60.0, 50),    // the first trim
                (9167973.03, -60.0, 10000),                            // the watch starts before the last trim
                (9169283.67, -13.0, 50), (9169774.67, 36.0, 10),       // 150 km down to 73 km up
                (9175771.71, -60.0, 100), (9175787.93, 49.0, 10) });     // the burn that parks it
            CheckPiece(spec, "bcfd8682d34f48baade1a27e60f068ef");
        }

        [Fact]
        public void V3P_StopsAroundTheCaptureBurn_AndTheLanding_AndPinsTheShift()
        {
            const string spec = "V3P-duna-long-park-landing-loop.toml";
            const double leaves = 9127624.9235, stands = leaves - GhostPlaybackLogic.AimedArrivalStandSeconds - 0.01;
            Check(spec, "duna-long-park-landing-recorded", 9523349, new[] {
                (stands, -300.0, 10000), (stands, 300.0, 50), (leaves, -300.0, 100000), (leaves, 300.0, 50),
                (9159540.94, -598.0, 10000), (9159540.94, -60.0, 50), (9159728.09, 120.0, 10), // trim, capture burn, the cut
                (9519708.08, -60.0, 10000),
                (9523008.72, 0.0, 50), (9523347.86, -10.0, 10),
                // Launch 1 just inside Duna's space: above 50x the flight view draws no ghost, so nothing shifts it.
                (leaves, 60.0, 100000), (leaves, 120.0, 50) }, onNextLaunch: 2);
            CheckPiece(spec, "74a0cbecbf614cf99cfa3f3ee5e5589c");
            GhostPlaybackLogic.LoopCut cut = Assert.Single(unit.LoiterCuts);
            Assert.InRange(cut.StartUT, 9159728.0, 9159729.0);
            List<string> pins = DepartureTurnLaneSyncTests.Patterns(DepartureTurnLaneSyncTests.ReadSpec(spec), "required")
                .Where(p => p.Contains("target side before a cut")).ToList();
            Assert.Equal(2, pins.Count);
            for (int w = 0; w < 2; w++)
            {
                double shift = GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(unit, 9159700.0, w, unit.TransferMemberIndex);
                string line = "[Parsek][VERBOSE][Engine] target side before a cut parking orbit: #2 rec=x cycle=" + w.ToString(IC)
                    + " bodyFixedShift=" + shift.ToString("F1", IC) + "s keeps the recorded samples on their orbit, loopUT=9159700.0";
                Assert.True(Regex.IsMatch(line, pins[w]), line + "\n" + pins[w]);
                Assert.Equal(0.0, GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(unit, 9519720.0, w, unit.TransferMemberIndex));
            }
        }
    }
}
