using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// W1 landings PR A census (todo REAIM-DIRECT-DESCENT-TRIGGER-EARLY): every re-aimed loop
    /// unit the committed harness fixtures build, through the REAL builder over stock bodies,
    /// with its path (parking or direct), whether the descent trigger engages, the arrival
    /// hold's align period, what the direct-path fence said, the unit's cadence (whole seconds),
    /// whether the landing room reserve raised it (W1 landings PR M) and the landing turn's answer
    /// (W1 landings PR E1: "-" for an orbit-turn unit, which the landing gate never reads, else
    /// ELIGIBLE or the first declining reason). Pinned so a change that moves any committed re-aim
    /// unit onto or off the trigger, or changes its hold, its cadence or its landing turn, is seen
    /// here. A landing that passes a moon on the way in turns too (duna-one, past Ike); duna-park
    /// departs from a solar parking orbit, the Duna-Ike, Eve-Gilly and Jool-moon lines end on a
    /// moon or in orbit and the interbody route ends docked (not-landing), and the stock Eve
    /// landing copy (eve3-landing-stock) drops two stages at Eve that this census load leaves
    /// unlinked (debris-unlinked; with the optimizer's loop-sync links, as the game loads it,
    /// both stages turn with the ship, see LandingTurnTests.DroppedStage). The stock Duna landing copy (duna3-landing-stock) builds
    /// no re-aimed unit, so it is not listed.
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
            Parsek.Reaim.OrbitDepartureTurn.SwitchOffForTesting = false;
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static readonly string[] Expected =
        {
            "dres-orbit-recorded f0c17a69 direct trig=False T=none fence=- cad=22785808 reserved=False landingTurn=-",
            "duna-aerocapture-recorded 70723b19 direct trig=False T=65517.859 fence=- cad=19653076 reserved=False landingTurn=ELIGIBLE",
            "duna-depot-undocked 3daf0cff direct trig=True T=none fence=kept-no-hold cad=19645699 reserved=False landingTurn=not-landing",
            "duna-direct-landing-recorded d7c1c298 direct trig=False T=65517.859 fence=- cad=19653076 reserved=False landingTurn=ELIGIBLE",
            "duna-direct-recorded ccb5e4af direct trig=False T=none fence=- cad=19653076 reserved=False landingTurn=-",
            "duna-ike-recorded ccb5e4af direct trig=False T=65517.862 fence=- cad=19653076 reserved=False landingTurn=moon-off-the-turn:the moons' orbits are not known",
            "duna-ike-recorded-career ccb5e4af direct trig=False T=65517.862 fence=- cad=19653076 reserved=False landingTurn=moon-off-the-turn:the moons' orbits are not known",
            "duna-ike-recorded-replay-scope ccb5e4af direct trig=False T=65517.862 fence=- cad=19653076 reserved=False landingTurn=moon-off-the-turn:the moons' orbits are not known",
            "duna-long-park-landing-recorded 5d738093 direct trig=False T=65517.859 fence=- cad=19653076 reserved=False landingTurn=ELIGIBLE",
            "duna-one-recorded 1ccdb192 direct trig=False T=65517.859 fence=- cad=19645699 reserved=False landingTurn=ELIGIBLE",
            "duna-park-recorded ced78481 direct trig=False T=65517.859 fence=left-hold cad=19645699 reserved=False landingTurn=debris-unlinked",
            "duna-second-station 3daf0cff direct trig=True T=none fence=kept-no-hold cad=19645699 reserved=False landingTurn=not-landing",
            // 1.6 turns round the Sun: the whole one is left out, the rest is aimed.
            "duna-slow-trip-recorded bdb939d1 direct trig=False T=none fence=- cad=19645699 reserved=False landingTurn=-",
            // The same flight on to Ike: its wait at Duna follows Ike, as duna-ike-recorded's does.
            "duna-station-ike-recorded 3daf0cff direct trig=False T=65517.862 fence=- cad=19645699 reserved=False landingTurn=debris-unlinked",
            // The same flight, landed at Duna after a lap: timed by the landing, as the flights with no station are.
            "duna-station-landing-recorded 3daf0cff direct trig=False T=65517.859 fence=- cad=19645699 reserved=False landingTurn=ELIGIBLE",
            // The same flight, but nobody recorded it between its two docks at Duna (188 s), so what follows the
            // first is no unbroken way in and the trigger stays off.
            "duna-two-stations-recorded 3daf0cff direct trig=False T=none fence=- cad=19645699 reserved=False landingTurn=not-landing",
            "eeloo-orbit-recorded d4ce5c45 direct trig=False T=none fence=- cad=48883484 reserved=False landingTurn=-",
            "eve-gilly-recorded 16af6b5e direct trig=False T=388587.42 fence=- cad=29374070 reserved=False landingTurn=moon-off-the-turn:the moons' orbits are not known",
            "eve-orbit-recorded 16af6b5e direct trig=False T=none fence=- cad=29374070 reserved=False landingTurn=-",
            "eve3-landing-stock 2361705a direct trig=False T=80500 fence=- cad=14687035 reserved=False landingTurn=debris-unlinked",
            "ike-first-station 3daf0cff direct trig=False T=65517.862 fence=- cad=19645699 reserved=False landingTurn=debris-unlinked",
            "ike-station-recorded 3daf0cff direct trig=False T=65517.862 fence=- cad=19645699 reserved=False landingTurn=debris-unlinked",
            "interbody-route-recorded 54c5efe5 direct trig=False T=none fence=- cad=19653076 reserved=False landingTurn=not-landing",
            "interbody-route-recorded 3daf0cff direct trig=True T=none fence=kept-no-hold cad=19645699 reserved=False landingTurn=not-landing",
            "jool-bop-recorded 6ec68e87 direct trig=False T=544507.43 fence=- cad=30272707 reserved=False landingTurn=moon-off-the-turn:the moons' orbits are not known",
            "jool-fast-trip-recorded 2187e593 direct trig=False T=none fence=- cad=10090902 reserved=False landingTurn=-",
            "jool-laythe-bop-recorded 6ec68e87 direct trig=False T=none fence=- cad=30272707 reserved=False landingTurn=not-landing",
            "jool-laythe-recorded 6ec68e87 direct trig=False T=52980.879 fence=- cad=30272707 reserved=False landingTurn=moon-off-the-turn:the moons' orbits are not known",
            "jool-orbit-recorded 6ec68e87 direct trig=False T=none fence=- cad=30272707 reserved=False landingTurn=-",
            "jool-pol-recorded 6ec68e87 direct trig=False T=901902.62 fence=- cad=30272707 reserved=False landingTurn=moon-off-the-turn:the moons' orbits are not known",
            // The hold's shared period, with each moon's tolerance from its real orbital speed as in the game.
            "jool-tour-recorded 6ec68e87 direct trig=False T=211924.18 fence=- cad=30272707 reserved=False landingTurn=not-landing",
            "jool-tylo-recorded 6ec68e87 direct trig=False T=211926.36 fence=- cad=30272707 reserved=False landingTurn=moon-off-the-turn:the moons' orbits are not known",
            "jool-vall-recorded 6ec68e87 direct trig=False T=105962.09 fence=- cad=30272707 reserved=False landingTurn=moon-off-the-turn:the moons' orbits are not known",
            "kerbin-return-recorded 6c0002fe direct trig=False T=none fence=- cad=40363609 reserved=False landingTurn=-",
            // The four flights that start at a moon leave when it is back in place, on the exact window
            // spacing (no snap to Kerbin's day); their arrivals are orbits.
            "minmus-duna-recorded d06940fe direct trig=False T=none fence=- cad=19645699 reserved=False landingTurn=-",
            "minmus-ground-duna-recorded 6a3e28e5 direct trig=False T=none fence=- cad=19645699 reserved=False landingTurn=-",
            "minmus-kpark-duna-recorded 3f264913 direct trig=False T=none fence=- cad=19645699 reserved=False landingTurn=-",
            "moho-orbit-recorded da917056 direct trig=False T=none fence=- cad=2909172 reserved=False landingTurn=-",
            "mun-duna-recorded 8ce4f418 direct trig=False T=none fence=- cad=19645699 reserved=False landingTurn=-",
        };

        [Fact]
        public void EveryCommittedReaimUnit_PathTriggerHoldFenceAndCadence_ArePinned()
        {
            var ic = CultureInfo.InvariantCulture;
            var rows = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionLoopUnitBuilder.SuppressLogging = false;
            using (new StockReaimBodies())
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
                        + " reserved=" + unit.IsCadenceReserved
                        + " landingTurn=" + (plan.OrbitArrivalTurnEligible ? "-"
                            : plan.LandingTurnEligible ? "ELIGIBLE" : (plan.LandingTurnDecline ?? "?")));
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
            using (new StockReaimBodies())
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

        internal static readonly string[] MoonLaunchFixtures =
            { "minmus-duna-recorded", "minmus-kpark-duna-recorded", "mun-duna-recorded" };
        private const string MoonGroundFixture = "minmus-ground-duna-recorded";

        /// <summary>
        /// W1 landings PR C (still true after PR E1, which turns only the landing-turn eligible units
        /// and the census above has none): no committed unit carries an arrival turn source, and every clock
        /// reader of every committed looped unit (the span clock, the dual-clock frame, the route
        /// delivery clock, the Tracking Station sample, the loop falls, the Missions T- and the first
        /// launch instant) reads the same bits it read before the source was plumbed through. The
        /// pinned digest was computed by this cell, less its two reads of the source, on the parent
        /// commit (origin/main 98a302537), with every reading rounded to the millisecond. The
        /// departure turn, which gives its own units a source, is off here: DepartureTurnClockTests
        /// holds those units against the same readings.
        /// </summary>
        [Fact]
        public void EveryCommittedLoopUnit_ClockReadings_AreByteIdenticalWithTheTurnPlumbing()
        {
            Parsek.Reaim.OrbitDepartureTurn.SwitchOffForTesting = true;
            // Bank 0: every other unit. Bank 1: the flights that start at a moon, so a change made for
            // them (plan-reaim-moon-launch.md) shows on its own and cannot hide one to the rest. Bank 2: the
            // one from the ground of Minmus, which waits in orbit there.
            var digests = new[] { 14695981039346656037UL, 14695981039346656037UL, 14695981039346656037UL };
            var units = new int[3];
            int bank = 0;
            var turned = new List<string>();
            void Mix(double v)
            {
                // Millisecond rounding keeps the pin stable across the mono and .NET Framework
                // maths libraries (last-digit differences in the planners' trig) while any real
                // clock change (a hold, a turn, a shifted window) still moves the digest.
                if (!double.IsNaN(v) && !double.IsInfinity(v))
                    v = Math.Round(v, 3, MidpointRounding.AwayFromZero);
                ulong bits = (ulong)BitConverter.DoubleToInt64Bits(v);
                for (int b = 0; b < 8; b++)
                {
                    digests[bank] ^= (bits >> (8 * b)) & 0xFF;
                    digests[bank] *= 1099511628211UL;
                }
            }
            double B(bool v) => v ? 1.0 : 0.0;
            using (new StockReaimBodies())
            foreach (string fx in FixtureCorpus.FixturesWithTrees())
            {
                bank = MoonLaunchFixtures.Contains(fx) ? 1 : fx == MoonGroundFixture ? 2 : 0;
                OptimizerRepeatPassSweepTests.Reset();
                OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fx));
                var trees = RecordingStore.CommittedTrees.ToList();
                var committed = RecordingStore.CommittedRecordings.ToList();
                foreach (RecordingTree tree in trees)
                {
                    var mission = new Mission("m-" + tree.Id, tree.Id, fx)
                    {
                        LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0
                    };
                    if (!MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0,
                            new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose,
                            false, out GhostPlaybackLogic.LoopUnit unit))
                        continue;
                    // Bank 0 reads the clock of a run started before today's launch timing, which no later change
                    // of the launch rules may move: the digest is the one pinned before they changed.
                    if (bank == 0 && unit.ArrivalTurnSource == null)
                        Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(mission, trees, committed, 30.0,
                            new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose,
                            false, out unit), fx);
                    // A unit whose landing turns waits the turn by design; the pin is on every other.
                    if (unit.ArrivalTurnSource != null)
                    {
                        turned.Add(fx);
                        continue;
                    }
                    units[bank]++;
                    var set = new GhostPlaybackLogic.LoopUnitSet(
                        new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                        unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
                    double cadence = unit.CadenceSeconds > 0.0 ? unit.CadenceSeconds : 1.0;
                    Mix(GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(unit));
                    for (long k = -1; k <= 20; k++)
                    {
                        Mix(GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(unit, Math.Max(0, k), out double fall)
                            ? fall : -1.0);
                        foreach (double frac in new[] { 0.0, 0.13, 0.37, 0.61, 0.89, 0.99 })
                        {
                            double ut = unit.PhaseAnchorUT + (k + frac) * cadence;
                            Mix(B(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out double loopUT, out long c)));
                            Mix(loopUT); Mix(c);
                            GhostPlaybackLogic.SpanLoopFrame f = GhostPlaybackLogic.ComputeSpanLoopFrame(
                                ut, unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds,
                                unit.RelaunchSchedule, unit.LoiterCuts,
                                unit.ArrivalHoldSeconds, unit.ArrivalHoldAtUT, unit.ArrivalAlignPeriodSeconds,
                                unit.LaunchBodyRotationPeriodSeconds, unit.LaunchHoldEngaged, unit.RecordedSoiExitUT,
                                unit.ArrivalJointSecondaryPeriodSeconds, unit.ArrivalJointSecondaryToleranceSeconds,
                                unit.ArrivalJointMaxWholeHoldPeriods, unit.ArrivalTurnSource, unit.MoonLaunch);
                            Mix(B(f.Resolved)); Mix(f.LoopUT); Mix(f.CycleIndex); Mix(B(f.IsInInterCycleTail));
                            Mix(B(f.HasSecondary)); Mix(f.HasSecondary ? f.SecondaryLoopUT : 0.0);
                            Mix(f.HasSecondary ? f.SecondaryCycleIndex : 0);
                            Mix(B(Parsek.Logistics.RouteLoopClock.TryGetRouteLoopState(
                                unit, ut, out double rLoop, out long rc, out bool rTail)));
                            Mix(rLoop); Mix(rc); Mix(B(rTail));
                            Mix(MissionsWindowUI.ComputeNextRelaunchUT(unit, ut));
                            foreach (int i in unit.MemberIndices)
                            {
                                if (i < 0 || i >= committed.Count)
                                    continue;
                                double at = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                                    i, committed[i].StartUT, committed[i].EndUT, ut, set, out bool hidden);
                                // A ship drawn past its recording (owner, 2026-12-26) was hidden there; no clock moved for it.
                                if (!hidden && unit.TryGetDrawnTail(i, out _, out _)
                                    && at > unit.MemberFlownEndUT(i, committed[i]))
                                {
                                    at = ut;
                                    hidden = true;
                                }
                                Mix(at);
                                Mix(B(hidden));
                            }
                        }
                    }
                }
            }
            string Got(int b) => units[b].ToString(CultureInfo.InvariantCulture) + " units digest="
                + digests[b].ToString("x16", CultureInfo.InvariantCulture);
            // 135 units since the derived fixture depot-route-ground-stop-derived (its two trees);
            // without it the other 133 read the earlier digest unchanged.
            // 133 units since the committed fixture station-direct-recorded (its one tree); without
            // it the other 132 read the earlier digest unchanged.
            // 132 units since the derived fixture rover-relay-c-trimmed-only (a unit for each of its
            // three trees); without it the other 129 read the earlier digest unchanged.
            // 129 units since the committed fixture moho2-landing-stock (a faithful unit: its
            // transfer leaves a five-revolution solar park); the other 128 read the earlier digest
            // unchanged, and the landing piece switch moves nothing here (same digest off and on).
            // Until 2026-12-22 the stock table gave no orbital speed, so a moon's tolerance was a
            // fraction of its period and not its sphere over its speed: b4ad9adfe13b5649 (129 units), ecd303999551630e (133). The game's
            // own values move 19 loops that wait for a moon (a Mun trip repeats every 280,143 s, not
            // every 15,149,246 s); the others read the same bits.
            // 134 units since the derived fixture career-earned-ksc-jeb-home (one pad flight); without it
            // the other 133 read 7546e10a8b9535d5 unchanged.
            // 136 units since the derived fixture depot-route-ground-stop-derived (its two trees, a unit each);
            // without it the other 134 read eadb8c6e86301036 unchanged.
            // 140 units since the four recorded station flights (bdock-origin-redock, bdock-station-flown,
            // station-stay, station-trio, a unit each); without them the other 136 read b10e77286a3b21fc unchanged.
            // 141 units since the derived fixture duna-depot-undocked (the Duna station flight of
            // interbody-route-recorded alone); without it the other 140 read 53b972905ff89de2 unchanged.
            // 142 units since duna-second-station (duna-depot-undocked plus one vessel); without it the
            // other 141 read 51f1b4d98a96c6fe unchanged.
            // 144 units since the flown duna-two-stations-recorded and minmus-dock-ship-recorded (a unit each); without
            // them the other 142 read cd8f38fe51231466 unchanged.
            // 145 units since minmus-first-station (the Minmus ship with a station beside it).
            // 146 units since the flown duna-station-ike-recorded; without it the other 145 read 5a61f9c094ac9834 unchanged.
            // 148 units since the flown minmus-station-recorded and miner-launch-recorded (a unit each); without them
            // the other 146 read a137199bc36f1358 unchanged.
            // 149 units since ike-first-station (duna-station-ike-recorded plus one vessel); without it the
            // other 148 read cbaad3b11f98115a unchanged.
            // 150 units since the flown sun-orbit-dres-recorded; without it the other 149 read d1cb1358fd0addba unchanged.
            // 151 units since the flown duna-slow-trip-recorded; without it the other 150 read 054bc22d844791d6 unchanged.
            // 152 units since the flown ike-station-recorded; without it the other 151 read 998f6863f69c6960 unchanged.
            // 153 units since the flown jool-fast-trip-recorded; without it the other 152 read 9887ae62b282699b unchanged.
            // 156 units since the derived fixture rover-relay-c-parts-only (a unit for each of its three trees);
            // without it the other 153 read 6b1c5eed9f3073e1 unchanged.
            // 155 units since a landing past a moon turns (duna-one-recorded has one); the other 155 read
            // f95e04fbed4d1ea1 before it too.
            // 156 units since the derived fixture rover-two-flights-unmarked; without it the other 155 read
            // f95e04fbed4d1ea1 unchanged.
            // 158 units since dkn-dock-rewound (one for each of its two trees); without it the other 156 read
            // 721ee5a1f3fdf7da unchanged.
            // 159 units since the derived fixture put-back-pod-career (the Kerbal X splashdown flight); without it
            // the other 158 read c6034803a126c5fa unchanged.
            // 162 units since the derived fixture depot-route-two-missions (a unit for each of its three trees);
            // without it the other 159 read b4fa88a95d2cccfe unchanged.
            // 163 units since the derived fixture miner-launch-lost-record (miner-launch-recorded without its mining
            // record); without it the other 162 read 23271da4eb8ede86 unchanged.
            Assert.Equal("163 units digest=882e94ce2a2ba323", Got(0));
            // All three on the moon-timed clock (4aa2bd078d20ff5f before it: two refused flights on the
            // bare recorded span and one aimed as a Kerbin launch); the route clock reads that clock too
            // (9c8970cf06b233d2 with the route readings on the even windows).
            Assert.Equal("3 units digest=d83a976238b8abeb", Got(1));
            Assert.Equal("1 units digest=82c3737b7bde8628", Got(2));
            Assert.Equal(new[] { "duna-aerocapture-recorded", "duna-direct-landing-recorded", "duna-long-park-landing-recorded",
                "duna-one-recorded", "duna-station-landing-recorded" }, turned.Distinct());
        }
    }
}
