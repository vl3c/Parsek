using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The first loop instance of a launch-hold re-aim unit (todo WATCH-LANE-REAIM-LAUNCH-NO-GHOST-AT-RELAUNCH):
    /// instance 0 launches its launch advance BEFORE the anchor, floored at the recorded span's end, and the
    /// unit goes live at that launch in every scene (<see cref="GhostPlaybackLogic.IsLoopUnitBeforeFirstInstance"/>),
    /// so the Missions countdown (<see cref="MissionsWindowUI.ComputeNextRelaunchUT"/>) names a launch that
    /// actually renders on the pad. The fixture numbers are those of <c>duna-park-recorded</c> (tree ced78481,
    /// the save's UT, the flown StartLoopPlayback anchor and relaunchUt of flights 2026-11-22_2116 / _2123).
    /// </summary>
    [Collection("Sequential")]
    public class LaunchHoldFirstInstanceTests : IDisposable
    {
        // duna-park-recorded: the tree root "Kerbal X" pad launch [SpanStart, RootEnd], the probe's end as the
        // span end, the flown phaseAnchorUt / relaunchUt and the save's UT.
        private const double SpanStart = 2547277477.4306364;
        private const double RootEnd = 2547277637.2482719;
        private const double SpanEnd = 2570562894.315805;
        private const double Anchor = 5336966486.9446144;
        private const double FlownRelaunchUt = 5336958314.5075293;
        private const double SaveUt = 5336112610.6518345;
        private const double KerbinSiderealDay = 21549.425183089825;
        private const double Cadence = 2.0 * 19645724.0; // two Kerbin-Duna synodic periods (cadence >= span)
        private const double SoiExit = SpanStart + 30000.0;

        private readonly List<string> logLines = new List<string>();

        public LaunchHoldFirstInstanceTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GhostPlaybackLogic.ResetForTesting();
        }

        private static GhostPlaybackLogic.LoopUnit Unit(
            double spanStart, double spanEnd, double anchor, double cadence, double tSid, double soiExit,
            bool launchHold = true)
        {
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: spanStart, spanEndUT: spanEnd,
                cadenceSeconds: cadence, phaseAnchorUT: anchor,
                overlapCadenceSeconds: cadence,
                memberWindows: null, relaunchSchedule: null, reaimPlan: null, reaimSchedule: null,
                loiterCuts: null, arrivalHoldSeconds: 0.0, arrivalHoldAtUT: double.NaN,
                arrivalAlignPeriodSeconds: double.NaN, arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: launchHold ? tSid : double.NaN,
                launchHoldEngaged: launchHold, recordedSoiExitUT: launchHold ? soiExit : double.NaN);
        }

        private static GhostPlaybackLogic.LoopUnit Fixture()
            => Unit(SpanStart, SpanEnd, Anchor, Cadence, KerbinSiderealDay, SoiExit);

        private static GhostPlaybackLogic.SpanLoopFrame Frame(in GhostPlaybackLogic.LoopUnit u, double ut)
            => GhostPlaybackLogic.ComputeSpanLoopFrame(
                ut, u.PhaseAnchorUT, u.SpanStartUT, u.SpanEndUT, u.CadenceSeconds, null, null,
                0.0, double.NaN, double.NaN, u.LaunchBodyRotationPeriodSeconds, u.LaunchHoldEngaged,
                u.RecordedSoiExitUT);

        [Fact]
        public void Fixture_CountdownNamesTheFlownRelaunchUt()
        {
            // The countdown before the anchor names window 0's launch: anchor - delta_0, delta_0 =
            // (anchor - spanStart) mod T_sid = 8172.437 s; the room before the anchor is decades, so no floor.
            double relaunch = MissionsWindowUI.ComputeNextRelaunchUT(Fixture(), SaveUt);
            Assert.Equal(FlownRelaunchUt, relaunch, 4);
            Assert.Equal(8172.437, Anchor - relaunch, 2);
            Assert.Equal(relaunch, GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(Fixture()), 4);
        }

        [Fact]
        public void Fixture_GhostOnThePadFiveSecondsAfterRelaunch()
        {
            // Fails on the old clock: before the anchor the unit was not live and the clock did not resolve, so
            // relaunch + 5 s had no ghost at all (EnterWatchMode no-watchable-ghost, ghost=F on all 14 members).
            var unit = Fixture();
            double ut = FlownRelaunchUt + 5.0;

            Assert.False(GhostPlaybackLogic.IsLoopUnitBeforeFirstInstance(ut, unit));
            var frame = Frame(unit, ut);
            Assert.True(frame.Resolved);
            Assert.Equal(0L, frame.CycleIndex);
            Assert.False(frame.HasSecondary);
            Assert.False(frame.IsInInterCycleTail);
            Assert.Equal(SpanStart + 5.0, frame.LoopUT, 3); // 5 s into the recorded pad launch

            // The root member (the pad launch, [SpanStart, RootEnd]) renders: the watch camera has a ghost.
            var decision = GhostPlaybackLogic.DecideUnitMemberRender(
                ut, unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds,
                SpanStart, RootEnd, out double loopUT, out long cycle, out bool tail,
                null, null, 0.0, double.NaN, double.NaN,
                unit.LaunchBodyRotationPeriodSeconds, unit.LaunchHoldEngaged, unit.RecordedSoiExitUT);
            Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.Render, decision);
            Assert.Equal(SpanStart + 5.0, loopUT, 3);
            Assert.Equal(0L, cycle);
            Assert.False(tail);
        }

        [Fact]
        public void Fixture_UnitGoesLiveAtTheLaunchInEveryScene()
        {
            // LiveAt is the per-frame unit set every scene publishes (flight, KSC, Tracking Station, map presence,
            // watch): the unit joins it at the launch, not at the anchor.
            var unit = Fixture();
            var set = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                new Dictionary<int, int> { { 0, 0 } });

            Assert.True(GhostPlaybackLogic.IsLoopUnitBeforeFirstInstance(FlownRelaunchUt - 1.0, unit));
            Assert.Equal(0, set.LiveAt(FlownRelaunchUt - 1.0).Count);
            Assert.False(Frame(unit, FlownRelaunchUt - 1.0).Resolved);

            Assert.Equal(1, set.LiveAt(FlownRelaunchUt + 1.0).Count);
            Assert.True(set.LiveAt(FlownRelaunchUt + 1.0).TryGetUnitForMember(0, out _));
        }

        [Fact]
        public void Fixture_ContinuousAcrossTheAnchor_AndPostSoiOnBaseline()
        {
            var unit = Fixture();
            double delta0 = Anchor - FlownRelaunchUt;

            // The pre-anchor stretch hands off to cycle 0 with no jump: at the anchor the replay is delta_0 in.
            var before = Frame(unit, Anchor - 0.5);
            var at = Frame(unit, Anchor);
            Assert.Equal(0L, before.CycleIndex);
            Assert.Equal(0L, at.CycleIndex);
            Assert.Equal(SpanStart + delta0 - 0.5, before.LoopUT, 2);
            Assert.Equal(SpanStart + delta0, at.LoopUT, 2);

            // Past the SOI-exit repay the instance is on the baseline (no launch hold) schedule.
            var plain = Unit(SpanStart, SpanEnd, Anchor, Cadence, KerbinSiderealDay, SoiExit, launchHold: false);
            double late = Anchor + 200000.0;
            Assert.Equal(Frame(plain, late).LoopUT, Frame(unit, late).LoopUT, 2);
        }

        [Fact]
        public void Fixture_InFlightBeforeTheAnchor_CountdownNamesTheNextWindow()
        {
            // Once instance 0 has launched, the next launch is window 1's.
            var unit = Fixture();
            double now = FlownRelaunchUt + 100.0;
            double next = MissionsWindowUI.ComputeNextRelaunchUT(unit, now);
            Assert.True(next > Anchor + Cadence - KerbinSiderealDay && next <= Anchor + Cadence,
                "expected window 1's advanced launch, got " + next);
        }

        [Fact]
        public void Floor_FirstLaunchWaitsForTheRealFirstRunToEnd()
        {
            // span [0, 1000], T_sid 700, anchor 1100: delta_0 = 1100 mod 700 = 400, but only 100 s lie between
            // the first run's end and the anchor. Instance 0 launches from the pad at the span end (1000) with a
            // 100 s advance, never while the first run still flies.
            var unit = Unit(0.0, 1000.0, 1100.0, 5000.0, 700.0, 600.0);
            double first = GhostPlaybackLogic.ComputeFirstInstanceLaunchAdvanceSeconds(
                1100.0, 0.0, 1000.0, 5000.0, 700.0, null, 0.0, double.NaN, out bool early);
            Assert.True(early);
            Assert.Equal(100.0, first, 9);
            Assert.Equal(1000.0, GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(unit), 9);

            Assert.True(GhostPlaybackLogic.IsLoopUnitBeforeFirstInstance(999.0, unit));
            Assert.False(Frame(unit, 999.0).Resolved);
            var launch = Frame(unit, 1001.0);
            Assert.True(launch.Resolved);
            Assert.Equal(1.0, launch.LoopUT, 9);                    // on the pad
            Assert.Equal(100.0, Frame(unit, 1100.0).LoopUT, 9);     // continuous at the anchor
            Assert.Equal(800.0, Frame(unit, 1900.0).LoopUT, 9);     // past the 100 s SOI repay: baseline

            Assert.Equal(1000.0, MissionsWindowUI.ComputeNextRelaunchUT(unit, 500.0), 9);
        }

        [Fact]
        public void Floor_LogsInfoNotTheCappedWarn()
        {
            var unit = Unit(0.0, 1000.0, 1100.0, 5000.0, 700.0, 600.0);
            Frame(unit, 1050.0);
            Assert.Contains(logLines, l => l.Contains("[INFO][Reaim]")
                && l.Contains("first loop launch advance floored at the recorded span end")
                && l.Contains("deltaN=100s") && l.Contains("rawDeltaN=400s"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") && l.Contains("still CAPPED"));
        }

        [Fact]
        public void NoLaunchHold_StartsAtTheAnchor()
        {
            var unit = Unit(0.0, 1000.0, 1100.0, 5000.0, 700.0, 600.0, launchHold: false);
            Assert.Equal(1100.0, GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(unit), 9);
            Assert.True(GhostPlaybackLogic.IsLoopUnitBeforeFirstInstance(1099.0, unit));
            Assert.False(GhostPlaybackLogic.IsLoopUnitBeforeFirstInstance(1100.0, unit));
            Assert.False(Frame(unit, 1099.0).Resolved);
            Assert.Equal(1100.0, MissionsWindowUI.ComputeNextRelaunchUT(unit, 500.0), 9);
        }

        [Fact]
        public void AnchorInsideTheSpan_NoEarlyLaunch()
        {
            // An anchor at or before the span end (rare: the planner floors the departure, not the anchor) leaves no room:
            // nothing launches before the anchor and cycle 0 keeps its advance.
            var unit = Unit(0.0, 1000.0, 300.0, 2000.0, 700.0, 600.0);
            double first = GhostPlaybackLogic.ComputeFirstInstanceLaunchAdvanceSeconds(
                300.0, 0.0, 1000.0, 2000.0, 700.0, null, 0.0, double.NaN, out bool early);
            Assert.False(early);
            Assert.Equal(300.0, first, 9);
            Assert.Equal(300.0, GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(unit), 9);
            Assert.False(Frame(unit, 299.0).Resolved);
            Assert.Equal(300.0, Frame(unit, 300.0).LoopUT, 9);
        }
    }
}
