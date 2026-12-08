using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// LOOP-FALL-KSC-TS-SINGLE-COPY, the Space Center half: a falling member of a loop that does not
    /// overlap itself is drawn there as one copy per launch, each to its own impact (the flight engine's
    /// UpdateUnitMemberFallSchedule), and the single fall copy a non-uniform unit keeps gets its ending
    /// where its fall ends inside the wait. Driven through the pure decisions the KSC host reads.
    /// </summary>
    [Collection("Sequential")]
    public class LoopFallKscTests : IDisposable
    {
        public LoopFallKscTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // GS-12 stage 1: recorded span [31, 140.5], the core falls on to 332.4, one launch every 150 s
        // from 200. Member 0 is the stack, member 1 the falling core.
        private const double Anchor = 200, SpanStart = 31, SpanEnd = 140.5, CoreStart = 119, CoreEnd = 332.4;
        private const double SpanLen = SpanEnd - SpanStart;

        private static GhostPlaybackLogic.LoopUnit Unit(
            double cadence = 150, IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts = null)
        {
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(SpanStart, SpanEnd),
                [1] = new GhostPlaybackLogic.LoopUnit.MemberWindow(CoreStart, CoreEnd)
            };
            return new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, 1 }, SpanStart, SpanEnd, cadence, Anchor, cadence, windows,
                null, null, null, cuts, renderSpanEndUT: CoreEnd);
        }

        private static MockTrajectory DestroyedCore() =>
            new MockTrajectory { VesselName = "core", TerminalStateValue = TerminalState.Destroyed }
                .WithTimeRange(CoreStart, CoreEnd);

        // The single-copy reading the Space Center used for every falling member before the fix.
        private static GhostPlaybackLogic.UnitMemberRenderDecision SingleCopyReading(
            in GhostPlaybackLogic.LoopUnit unit, double currentUT, out double loopUT, out long cycle)
        {
            var decision = GhostPlaybackLogic.DecideUnitMemberRender(
                currentUT, unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds,
                CoreStart, CoreEnd, out loopUT, out cycle, out _, unit.RelaunchSchedule, unit.LoiterCuts);
            GhostPlaybackLogic.TryExtendRenderIntoFall(
                unit, 1, currentUT, CoreStart, CoreEnd, cycle, ref decision, ref loopUT);
            return decision;
        }

        [Fact]
        public void SingleCopy_CutsAFallStillInTheAir_AtTheNextRelaunch()
        {
            var unit = Unit();
            // 180 s after launch 0: launch 1 flies its first 30 s, launch 0's core is still falling.
            double now = Anchor + 150 + 30;
            Assert.True(GhostPlaybackLogic.TryComputeFallLoopUT(unit, 0, now, out double fallUT));
            Assert.Equal(SpanEnd + (180 - SpanLen), fallUT, 9);
            Assert.True(fallUT < CoreEnd);
            // The single copy follows launch 1, whose clock is not yet in the core's window: nothing drawn.
            Assert.NotEqual(GhostPlaybackLogic.UnitMemberRenderDecision.Render,
                SingleCopyReading(unit, now, out _, out long cycle));
            Assert.Equal(1, cycle);
        }

        [Fact]
        public void PerLaunchSchedule_KeepsLaunchZerosFall_BesideLaunchOne()
        {
            var unit = Unit();
            Assert.True(GhostPlaybackLogic.MemberFallUsesOverlapSchedule(unit, CoreEnd));
            Assert.False(GhostPlaybackLogic.MemberFallUsesOverlapSchedule(unit, SpanEnd));

            // The schedule UpdateUnitMemberFallScheduleKsc hands UpdateOverlapKsc, as in flight.
            double cadence = GhostPlaybackLogic.UnitLaunchCadenceSeconds(unit);
            double duration = CoreEnd - CoreStart;
            double scheduleStart = GhostPlaybackLogic.ComputeMemberOverlapScheduleStartUT(
                unit.PhaseAnchorUT, unit.SpanStartUT, CoreStart);
            Assert.Equal(150, cadence);
            Assert.Equal(Anchor + (CoreStart - SpanStart), scheduleStart, 9);
            Assert.Equal(cadence, GhostPlaybackLogic.ResolveOverlapCadence(cadence, duration, keepCadence: true));

            double now = Anchor + 150 + 30;
            GhostPlaybackLogic.GetActiveCycles(now, scheduleStart, scheduleStart + duration, cadence,
                GhostPlayback.MaxOverlapGhostsPerRecording, out long first, out long last);
            Assert.Equal(0, first);
            Assert.Equal(0, last); // launch 1's core has not separated yet
            // Launch 0's copy plays its fall on the same clock the fall clock reads.
            Assert.True(GhostPlaybackLogic.TryComputeFallLoopUT(unit, 0, now, out double fallUT));
            Assert.Equal(fallUT, GhostPlaybackLogic.ComputeOverlapCyclePlaybackUT(
                now, scheduleStart, CoreStart, duration, cadence, 0), 9);

            // Later both launches' cores are in the air: two copies.
            double later = scheduleStart + 150 + 20;
            GhostPlaybackLogic.GetActiveCycles(later, scheduleStart, scheduleStart + duration, cadence,
                GhostPlayback.MaxOverlapGhostsPerRecording, out first, out last);
            Assert.Equal(0, first);
            Assert.Equal(1, last);
            Assert.False(GhostPlaybackLogic.HasOverlapCopyEnded(later, 0, scheduleStart, cadence, duration));
            // Launch 0's copy ends at its own impact, not at the relaunch.
            double impact0 = scheduleStart + duration;
            Assert.True(GhostPlaybackLogic.HasOverlapCopyEnded(impact0 + 0.1, 0, scheduleStart, cadence, duration));
        }

        [Fact]
        public void SingleCopy_EndingInTheWait_HadNoEnding_PerLaunchCopyExplodes()
        {
            // A 900 s period: the fall ends inside the wait.
            var unit = Unit(cadence: 900);
            var core = DestroyedCore();
            double impact = Anchor + SpanLen + (CoreEnd - SpanEnd);

            // Before the fix: past the impact the single copy is simply hidden (no ending is decided).
            Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.Render,
                SingleCopyReading(unit, impact - 1, out double loopUT, out _));
            Assert.Equal(CoreEnd - 1, loopUT, 6);
            Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail,
                SingleCopyReading(unit, impact + 1, out _, out _));

            // The per-launch copy (uniform unit) reaches its own end there and explodes.
            var ends = new GhostPlaybackLogic.OverlapCopyEnds(CoreEnd, recorded: false);
            double scheduleStart = GhostPlaybackLogic.ComputeMemberOverlapScheduleStartUT(
                unit.PhaseAnchorUT, unit.SpanStartUT, CoreStart);
            Assert.Equal(impact, scheduleStart + (CoreEnd - CoreStart), 9);
            Assert.True(GhostPlaybackLogic.HasOverlapCopyEnded(
                impact + 1, 0, scheduleStart, 900, CoreEnd - CoreStart));
            Assert.True(GhostPlaybackLogic.OverlapCopyExplodes(ends, core));
            Assert.Equal(CoreEnd, GhostPlaybackLogic.ResolveOverlapCopyEndUT(ends, core));

            // The single-copy ending (non-uniform units) reads the same instant.
            Assert.False(GhostPlaybackLogic.HasSingleCopyFallEnded(unit, 1, impact - 1, CoreEnd, 0, out _));
            Assert.True(GhostPlaybackLogic.HasSingleCopyFallEnded(unit, 1, impact + 1, CoreEnd, 0, out double over));
            Assert.Equal(1, over, 6);
        }

        [Fact]
        public void HasSingleCopyFallEnded_NeedsAFallAndACycleThatReachedItsSpanEnd()
        {
            var unit = Unit(cadence: 900);
            double impact = Anchor + SpanLen + (CoreEnd - SpanEnd);
            // the stack ends with the span: no fall
            Assert.False(GhostPlaybackLogic.HasSingleCopyFallEnded(unit, 0, impact + 1, SpanEnd, 0, out _));
            // no launch
            Assert.False(GhostPlaybackLogic.HasSingleCopyFallEnded(unit, 1, impact + 1, CoreEnd, -1, out _));
            // a cycle whose span end is still ahead
            Assert.False(GhostPlaybackLogic.HasSingleCopyFallEnded(unit, 1, impact + 1, CoreEnd, 1, out double o));
            Assert.True(double.IsNaN(o));
            // a unit with no fall past its span
            var plain = new GhostPlaybackLogic.LoopUnit(0, new[] { 0, 1 }, SpanStart, SpanEnd, 900, Anchor);
            Assert.False(GhostPlaybackLogic.HasSingleCopyFallEnded(plain, 1, impact + 1, CoreEnd, 0, out _));
        }

        [Fact]
        public void NonUniformUnit_KeepsTheSingleCopy_AndItsEndingFollowsTheCutSpan()
        {
            var cuts = new[] { new GhostPlaybackLogic.LoopCut { StartUT = 60, LengthSeconds = 20 } };
            var unit = Unit(cadence: 900, cuts: cuts);
            Assert.False(GhostPlaybackLogic.UnitHasUniformCycles(unit));
            Assert.False(GhostPlaybackLogic.MemberFallUsesOverlapSchedule(unit, CoreEnd));
            // the cut shortens the live span, so the impact comes 20 s earlier
            double impact = Anchor + SpanLen - 20 + (CoreEnd - SpanEnd);
            Assert.False(GhostPlaybackLogic.HasSingleCopyFallEnded(unit, 1, impact - 0.5, CoreEnd, 0, out _));
            Assert.True(GhostPlaybackLogic.HasSingleCopyFallEnded(unit, 1, impact + 0.5, CoreEnd, 0, out double over));
            Assert.Equal(0.5, over, 6);
        }

        [Fact]
        public void SingleCopyEnd_IsDecidedByTheWarpAlone_SoAFarCulledCopyAtLowWarpStillGetsItsEnding()
        {
            var cuts = new[] { new GhostPlaybackLogic.LoopCut { StartUT = 60, LengthSeconds = 20 } };
            var unit = Unit(cadence: 900, cuts: cuts);
            double impact = Anchor + SpanLen - 20 + (CoreEnd - SpanEnd);
            bool ended = GhostPlaybackLogic.HasSingleCopyFallEnded(unit, 1, impact + 0.5, CoreEnd, 0, out _);
            Assert.True(ended);

            // The KSC distance cull (more than 25 km from the camera) deactivates the ghost every drawn
            // frame; its active state is no input, so at 1x the far copy is still placed at its end and
            // gets its end events and explosion.
            Assert.Equal(GhostPlaybackLogic.SingleFallCopyEnd.AtItsEnd,
                GhostPlaybackLogic.ClassifySingleFallCopyEnd(ended, 1f));
            Assert.Equal(GhostPlaybackLogic.SingleFallCopyEnd.AtItsEnd,
                GhostPlaybackLogic.ClassifySingleFallCopyEnd(true, WarpThresholds.GhostHide));
            // Above the ghost-hide rate it ends quietly, as the overlap expiry drops its copies there.
            Assert.Equal(GhostPlaybackLogic.SingleFallCopyEnd.QuietlyAtWarp,
                GhostPlaybackLogic.ClassifySingleFallCopyEnd(true, WarpThresholds.GhostHide * 2f));
            Assert.Equal(GhostPlaybackLogic.SingleFallCopyEnd.NotEnded,
                GhostPlaybackLogic.ClassifySingleFallCopyEnd(false, 1f));
            Assert.Equal(GhostPlaybackLogic.SingleFallCopyEnd.NotEnded,
                GhostPlaybackLogic.ClassifySingleFallCopyEnd(false, WarpThresholds.GhostHide * 2f));
        }

        [Fact]
        public void KscHost_EndsTheSingleFallCopy_AtItsEnd_OnTheWarpSignal_NotTheActiveState()
        {
            string src = ReadKscSource();
            int call = src.IndexOf("TryEndSingleFallCopyKsc(", src.IndexOf("void UpdateUnitMemberKsc(", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.True(call > 0);
            Assert.Contains("unitCycle, warpRate, suppressVisualFx)", src.Substring(call, 200));

            int start = src.IndexOf("void TryEndSingleFallCopyKsc(", StringComparison.Ordinal);
            Assert.True(start > 0);
            int stop = src.IndexOf("double EndKscCopyAtItsEnd(", start, StringComparison.Ordinal);
            Assert.True(stop > start);
            string body = src.Substring(start, stop - start);
            Assert.DoesNotContain("activeSelf", body);
            Assert.DoesNotContain("IsGhostInCullRange", body);
            int classify = body.IndexOf("GhostPlaybackLogic.ClassifySingleFallCopyEnd(fallEnded, warpRate)", StringComparison.Ordinal);
            int branch = body.IndexOf("if (end == GhostPlaybackLogic.SingleFallCopyEnd.AtItsEnd)", StringComparison.Ordinal);
            int ending = body.IndexOf("EndKscCopyAtItsEnd(", StringComparison.Ordinal);
            int destroy = body.IndexOf("DestroyKscGhost(state, i)", StringComparison.Ordinal);
            Assert.True(classify > 0 && branch > classify && ending > branch && destroy > ending);
        }

        private static string ReadKscSource()
        {
            return File.ReadAllText(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "ParsekKSC.cs"));
        }

        [Fact]
        public void KscHost_RoutesAUniformFall_ThroughThePerLaunchSchedule_BeforeTheSingleCopy()
        {
            string src = File.ReadAllText(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "ParsekKSC.cs"));
            int body = src.IndexOf("void UpdateUnitMemberKsc(", StringComparison.Ordinal);
            Assert.True(body > 0);
            int route = src.IndexOf("GhostPlaybackLogic.MemberFallUsesOverlapSchedule(unit, memberEndUT)", body, StringComparison.Ordinal);
            int single = src.IndexOf("GhostPlaybackLogic.TryExtendRenderIntoFall(", body, StringComparison.Ordinal);
            int ending = src.IndexOf("TryEndSingleFallCopyKsc(", body, StringComparison.Ordinal);
            Assert.True(route > body && single > route && ending > single);
            int sched = src.IndexOf("void UpdateUnitMemberFallScheduleKsc(", StringComparison.Ordinal);
            Assert.True(sched > 0);
            string schedBody = src.Substring(sched, src.IndexOf("void TryEndSingleFallCopyKsc(", sched, StringComparison.Ordinal) - sched);
            Assert.Contains("GhostPlaybackLogic.UnitLaunchCadenceSeconds(unit)", schedBody);
            Assert.Contains("keepCadence: true", schedBody);
            Assert.Contains("new GhostPlaybackLogic.OverlapCopyEnds(memberEndUT, recorded: false)", schedBody);
        }
    }
}
