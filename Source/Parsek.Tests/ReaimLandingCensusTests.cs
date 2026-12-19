using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// W1 landings PR A census (todo REAIM-DIRECT-DESCENT-TRIGGER-EARLY): every re-aimed loop
    /// unit the committed harness fixtures build, through the REAL builder over stock bodies,
    /// with its path (parking or direct), whether the descent trigger engages, the arrival
    /// hold's align period, what the direct-path fence said, the unit's cadence (whole seconds)
    /// and whether the landing room reserve raised it (W1 landings PR M). Pinned so a change that
    /// moves any committed re-aim unit onto or off the trigger, or changes its hold or its
    /// cadence, is seen here.
    /// The one committed direct-path trigger unit is the interbody route's dock to its Duna
    /// depot (5-revolution parking orbit, cut): no station hold applies (review F1, the dock
    /// hold is PR A2's), so the fence keeps today's trigger and says so.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimLandingCensusTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public ReaimLandingCensusTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static readonly string[] Expected =
        {
            "dres-orbit-recorded f0c17a69 direct trig=False T=none fence=- cad=22785808 reserved=False",
            "duna-direct-recorded ccb5e4af direct trig=False T=none fence=- cad=19653076 reserved=False",
            "duna-ike-recorded ccb5e4af direct trig=False T=65517.862 fence=- cad=19653076 reserved=False",
            "duna-ike-recorded-career ccb5e4af direct trig=False T=65517.862 fence=- cad=19653076 reserved=False",
            "duna-ike-recorded-replay-scope ccb5e4af direct trig=False T=65517.862 fence=- cad=19653076 reserved=False",
            "duna-one-recorded 1ccdb192 direct trig=False T=65517.859 fence=- cad=19653076 reserved=False",
            "duna-park-recorded ced78481 park trig=True T=65517.859 fence=- cad=39291398 reserved=False",
            "eeloo-orbit-recorded d4ce5c45 direct trig=False T=none fence=- cad=48883484 reserved=False",
            "eve-gilly-recorded 16af6b5e direct trig=False T=388587.42 fence=- cad=29374070 reserved=False",
            "eve-orbit-recorded 16af6b5e direct trig=False T=none fence=- cad=29374070 reserved=False",
            "interbody-route-recorded 54c5efe5 direct trig=False T=none fence=- cad=19653076 reserved=False",
            "interbody-route-recorded 3daf0cff direct trig=True T=none fence=kept-no-hold cad=19653076 reserved=False",
            "jool-bop-recorded 6ec68e87 direct trig=False T=544507.43 fence=- cad=30272707 reserved=False",
            "jool-laythe-bop-recorded 6ec68e87 direct trig=False T=none fence=- cad=30272707 reserved=False",
            "jool-laythe-recorded 6ec68e87 direct trig=False T=52980.879 fence=- cad=30272707 reserved=False",
            "jool-orbit-recorded 6ec68e87 direct trig=False T=none fence=- cad=30272707 reserved=False",
            "jool-pol-recorded 6ec68e87 direct trig=False T=901902.62 fence=- cad=30272707 reserved=False",
            "jool-tour-recorded 6ec68e87 direct trig=False T=211923.516 fence=- cad=30272707 reserved=False",
            "jool-tylo-recorded 6ec68e87 direct trig=False T=211926.36 fence=- cad=30272707 reserved=False",
            "jool-vall-recorded 6ec68e87 direct trig=False T=105962.09 fence=- cad=30272707 reserved=False",
            "moho-orbit-recorded da917056 direct trig=False T=none fence=- cad=2909172 reserved=False",
        };

        [Fact]
        public void EveryCommittedReaimUnit_PathTriggerHoldFenceAndCadence_ArePinned()
        {
            var ic = CultureInfo.InvariantCulture;
            var rows = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionLoopUnitBuilder.SuppressLogging = false;
            foreach (string fx in FixtureCorpus.FixturesWithTrees())
            {
                OptimizerRepeatPassSweepTests.Reset();
                ParsekLog.TestSinkForTesting = line => logLines.Add(line);
                MissionLoopUnitBuilder.SuppressLogging = false;
                OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fx));
                var trees = RecordingStore.CommittedTrees.ToList();
                var committed = RecordingStore.CommittedRecordings.ToList();
                foreach (RecordingTree tree in trees)
                {
                    logLines.Clear();
                    var mission = new Mission("m-" + tree.Id, tree.Id, fx)
                    {
                        LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0
                    };
                    if (!MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0,
                            new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose,
                            false, out GhostPlaybackLogic.LoopUnit unit))
                        continue;
                    if (!unit.IsReaim)
                        continue;
                    var plan = unit.ReaimPlan.Value;
                    string fence = "-";
                    if (logLines.Any(l => l.Contains("descent trigger kept path=direct reason=no-hold")))
                        fence = "kept-no-hold";
                    else if (logLines.Any(l => l.Contains("descent trigger kept path=direct reason=no-room")))
                        fence = "kept-no-room";
                    else if (logLines.Any(l => l.Contains("descent trigger left path=direct")))
                        fence = "left-hold";
                    string t = unit.ArrivalHoldSeconds > 0.0
                        ? unit.ArrivalAlignPeriodSeconds.ToString("R", ic) : "none";
                    rows.Add(fx + " " + tree.Id.Substring(0, 8) + " "
                        + (plan.DepartedFromHeliocentricPark ? "park" : "direct")
                        + " trig=" + unit.HasDescentTrigger + " T=" + t + " fence=" + fence
                        + " cad=" + unit.CadenceSeconds.ToString("F0", ic)
                        + " reserved=" + unit.IsCadenceReserved);
                }
            }
            Assert.True(Expected.SequenceEqual(rows),
                "census changed:\n" + string.Join("\n", rows));
        }

        /// <summary>
        /// W1 landings PR A2: which committed re-aim units the whole-loiter hold retry touches,
        /// over stock bodies (no live station) and with the interbody route's Duna depot live.
        /// Over stock bodies it engages on none, so the pinned rows above do not move; with the
        /// depot live the committed direct dock (5-revolution parking orbit) takes the station
        /// hold with its loiter whole and leaves the trigger (review F1).
        /// </summary>
        [Fact]
        public void WholeLoiterHoldRetry_CommittedUnitsItTouches_ArePinned()
        {
            var rows = new List<string>();
            foreach (string fx in FixtureCorpus.FixturesWithTrees())
            {
                OptimizerRepeatPassSweepTests.Reset();
                OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fx));
                var trees = RecordingStore.CommittedTrees.ToList();
                var committed = RecordingStore.CommittedRecordings.ToList();
                foreach (RecordingTree tree in trees)
                {
                    IBodyInfo[] bodySets = fx == "interbody-route-recorded"
                        ? new IBodyInfo[]
                        {
                            new OrbitArrivalTurnFixtureTests.RotatingStockBodies(),
                            new DescentTriggerDirectPathHazardTests.LiveStationBodies(1413036399u, 5400.0, "Duna"),
                        }
                        : new IBodyInfo[] { new OrbitArrivalTurnFixtureTests.RotatingStockBodies() };
                    foreach (IBodyInfo bodies in bodySets)
                    {
                        logLines.Clear();
                        ParsekLog.TestSinkForTesting = line => logLines.Add(line);
                        MissionLoopUnitBuilder.SuppressLogging = false;
                        var mission = new Mission("m-" + tree.Id, tree.Id, fx)
                        {
                            LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0
                        };
                        if (!MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0,
                                bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit unit)
                            || !unit.IsReaim)
                            continue;
                        string line = logLines.FirstOrDefault(l => l.Contains("whole-loiter hold"));
                        if (line == null)
                            continue;
                        string verdict = line.Contains("keeps the destination loiter whole") ? "kept-whole"
                            : line.Contains("reason=no-room") ? "declined-no-room" : "declined-no-hold";
                        rows.Add(fx + " " + tree.Id.Substring(0, 8)
                            + (bodies is DescentTriggerDirectPathHazardTests.LiveStationBodies ? " live-station" : " stock")
                            + " " + verdict + " trig=" + unit.HasDescentTrigger
                            + " T=" + unit.ArrivalAlignPeriodSeconds.ToString("R", CultureInfo.InvariantCulture));
                    }
                }
            }
            var expected = new[]
            {
                "interbody-route-recorded 3daf0cff live-station kept-whole trig=False T=5400",
            };
            Assert.True(expected.SequenceEqual(rows), "whole-loiter census changed:\n" + string.Join("\n", rows));
        }
    }
}
