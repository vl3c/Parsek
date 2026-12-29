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

        // catches: PAT-2, a ghost past the cull distance switched on to be placed and off again by the
        // cull check on every frame. SetActive cannot run headless.
        [Fact]
        public void KscHost_NeverSwitchesOnAGhostTheCullWillHide()
        {
            string src = ReadKscSource();
            string place = Body(src, "internal bool InterpolateAndPositionKsc(", "ShouldHideKscRelativeAnchorUnresolvedGhost(GhostPlaybackState");
            Assert.Contains("if (!ghost.activeSelf && !IsPastKscCullDistance(ghost)) ghost.SetActive(true);", place);
            Assert.Equal(1, place.Split(new[] { "SetActive(true)" }, StringSplitOptions.None).Length - 1);
            Assert.Contains("else if (!state.ghost.activeSelf && !IsPastKscCullDistance(state.ghost))", src);
            Assert.Equal(3, src.Split(new[] { "SetActive(true)" }, StringSplitOptions.None).Length - 1);
        }

        private static string ReadKscSource()
        {
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "ParsekKSC.cs")));
        }

        [Fact]
        public void KscHost_RoutesAUniformFall_ThroughThePerLaunchSchedule_BeforeTheSingleCopy()
        {
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "ParsekKSC.cs")));
            int body = src.IndexOf("void UpdateUnitMemberKsc(", StringComparison.Ordinal);
            Assert.True(body > 0);
            int route = src.IndexOf("GhostPlaybackLogic.MemberFallUsesOverlapSchedule(unit, memberEndUT)", body, StringComparison.Ordinal);
            int nonUniform = src.IndexOf("UpdateNonUniformFallKsc(", body, StringComparison.Ordinal);
            int ending = src.IndexOf("TryEndSingleFallCopyKsc(", body, StringComparison.Ordinal);
            Assert.True(route > body && nonUniform > route && ending > nonUniform);
            // the non-uniform path still reads the single-copy extension first, as flight's does
            int nonUniformBody = src.IndexOf("bool UpdateNonUniformFallKsc(", StringComparison.Ordinal);
            Assert.True(nonUniformBody > 0);
            Assert.True(src.IndexOf("GhostPlaybackLogic.TryExtendRenderIntoFall(", nonUniformBody, StringComparison.Ordinal) > nonUniformBody);
            int sched = src.IndexOf("void UpdateUnitMemberFallScheduleKsc(", StringComparison.Ordinal);
            Assert.True(sched > 0);
            string schedBody = src.Substring(sched, src.IndexOf("void TryEndSingleFallCopyKsc(", sched, StringComparison.Ordinal) - sched);
            Assert.Contains("GhostPlaybackLogic.UnitLaunchCadenceSeconds(unit)", schedBody);
            Assert.Contains("keepCadence: true", schedBody);
            Assert.Contains("new GhostPlaybackLogic.OverlapCopyEnds(memberEndUT, recorded: false)", schedBody);
        }

        // ---- a unit whose cycles are not uniform: each launch's fall to its own end ----

        // A 150 s period with a 20 s loiter cut: the cut shortens the live span, so launch n reaches
        // the span end at Anchor + 150 n + SpanLen - 20, and the core falls on for CoreEnd - SpanEnd.
        private static GhostPlaybackLogic.LoopUnit CutUnit() =>
            Unit(cadence: 150, cuts: new[] { new GhostPlaybackLogic.LoopCut { StartUT = 60, LengthSeconds = 20 } });

        [Fact]
        public void NonUniform_SlotFalls_OnlyForAnOlderCycle_OrThisCyclesInTheWait()
        {
            Assert.True(GhostPlaybackLogic.NonUniformSlotFalls(0, 1, inWait: false));
            Assert.True(GhostPlaybackLogic.NonUniformSlotFalls(1, 1, inWait: true));
            Assert.False(GhostPlaybackLogic.NonUniformSlotFalls(1, 1, inWait: false));
            Assert.False(GhostPlaybackLogic.NonUniformSlotFalls(2, 1, inWait: true));
        }

        [Theory]
        [InlineData(0L, 1L, false, "HiddenOutsideWindow", true)]
        [InlineData(0L, 1L, false, "Render", true)]
        [InlineData(1L, 1L, true, "HiddenInterCycleTail", true)]
        [InlineData(1L, 1L, true, "Render", false)]
        [InlineData(1L, 1L, false, "HiddenOutsideWindow", false)]
        [InlineData(-1L, 1L, false, "HiddenOutsideWindow", false)]
        [InlineData(-3L, 1L, true, "HiddenInterCycleTail", false)]
        public void NonUniform_SlotJoinsTheFallCopies_ForAnOlderFall_OrOnePastItsEnd(
            long slotCycle, long unitCycle, bool inWait, string decision, bool expected)
        {
            var parsed = (GhostPlaybackLogic.UnitMemberRenderDecision)Enum.Parse(
                typeof(GhostPlaybackLogic.UnitMemberRenderDecision), decision);
            Assert.Equal(expected,
                GhostPlaybackLogic.NonUniformSlotJoinsFallCopies(slotCycle, unitCycle, inWait, parsed));
        }

        [Fact]
        public void NonUniform_LaunchZerosFall_OutlivesTheRelaunch_AndEndsAtItsOwnImpact()
        {
            var unit = CutUnit();
            Assert.False(GhostPlaybackLogic.UnitHasUniformCycles(unit));
            Assert.False(GhostPlaybackLogic.MemberFallUsesOverlapSchedule(unit, CoreEnd));
            Assert.True(GhostPlaybackLogic.MemberHasLoopFall(unit, CoreEnd));
            double duration = CoreEnd - CoreStart;
            double spanEnd0 = Anchor + SpanLen - 20;
            double impact0 = spanEnd0 + (CoreEnd - SpanEnd);

            // 30 s after launch 1: the single copy (the old reading) follows launch 1 and draws nothing.
            double now = Anchor + 150 + 30;
            Assert.True(now < impact0);
            Assert.NotEqual(GhostPlaybackLogic.UnitMemberRenderDecision.Render,
                SingleCopyReading(unit, now, out _, out long cycle));
            Assert.Equal(1, cycle);

            // The KSC now moves launch 0's copy into the fall copies (an older cycle) ...
            Assert.True(GhostPlaybackLogic.NonUniformSlotJoinsFallCopies(
                0, cycle, false, GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow));
            // ... where it plays on the fall clock, inside its own window ...
            double phase = GhostPlaybackLogic.OverlapCopyPhaseSeconds(now, 0, double.NaN, 0.0, CoreStart, unit);
            Assert.True(GhostPlaybackLogic.TryComputeFallLoopUT(unit, 0, now, out double fallUT));
            Assert.Equal(fallUT - CoreStart, phase, 9);
            Assert.True(phase > 0 && phase <= duration);
            // ... and expires (placed at its end, its explosion) once its fall passes its impact.
            Assert.True(GhostPlaybackLogic.OverlapCopyPhaseSeconds(
                impact0 + 0.5, 0, double.NaN, 0.0, CoreStart, unit) > duration);
            Assert.True(GhostPlaybackLogic.OverlapCopyExplodes(
                new GhostPlaybackLogic.OverlapCopyEnds(CoreEnd, recorded: false), DestroyedCore()));
            // One launch's copies are capped like flight's: launch 0 is drawn while launch 1 is newest.
            Assert.False(GhostPlaybackLogic.IsFallCopyPastCap(0, GhostPlaybackLogic.OldestDrawnFallCycle(cycle)));
        }

        [Fact]
        public void NonUniform_FallCopy_StampedOnItsOwnClock_IsNotStale_AndAMovedClockIs()
        {
            var unit = CutUnit();
            double duration = CoreEnd - CoreStart;
            Assert.True(GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(unit, 0, out double spanEndLive0));
            double now = Anchor + 150 + 30;
            var copy = new GhostPlaybackState { loopCycleIndex = 0, fallClockOffsetUT = spanEndLive0 - SpanEnd };
            Assert.False(GhostPlaybackEngine.IsStaleFallCopyNow(
                now, copy, 1, false, duration, 0.0, CoreStart, double.NaN, unit));
            // a period edit moves cycle 0's span end: the copy ends quietly
            copy.fallClockOffsetUT += 30;
            Assert.True(GhostPlaybackEngine.IsStaleFallCopyNow(
                now, copy, 1, false, duration, 0.0, CoreStart, double.NaN, unit));
            // the first run's kept fall is never stale
            var firstRun = new GhostPlaybackState
                { loopCycleIndex = GhostPlaybackLogic.FirstRunFallCycleIndex, fallClockOffsetUT = 0.0 };
            Assert.False(GhostPlaybackEngine.IsStaleFallCopyNow(
                now, firstRun, 1, false, duration, 0.0, CoreStart, double.NaN, unit));
        }

        // ---- the first run's fall at the unit's handover ----

        [Fact]
        public void FirstRun_OrdinaryGhost_IsTheDefaultCycle_AndIsKeptWhileItsRecordingRuns()
        {
            Assert.Equal(GhostPlaybackLogic.OrdinaryGhostCycleIndex, new GhostPlaybackState().loopCycleIndex);
            var ordinary = new GhostPlaybackState { loopCycleIndex = GhostPlaybackLogic.OrdinaryGhostCycleIndex };
            Assert.True(GhostPlaybackEngine.ShouldRetireOrdinaryStateAtUnitHandover(ordinary));
            Assert.True(GhostPlaybackEngine.ShouldKeepFirstRunFall(ordinary, CoreEnd - 1, CoreEnd));
            Assert.True(GhostPlaybackEngine.ShouldKeepFirstRunFall(ordinary, CoreEnd, CoreEnd));
            Assert.False(GhostPlaybackEngine.ShouldKeepFirstRunFall(ordinary, CoreEnd + 0.01, CoreEnd));
            // cycle 0's copy (what the old KSC stamp made of the first run) is never handed over
            var cycle0 = new GhostPlaybackState { loopCycleIndex = 0 };
            Assert.False(GhostPlaybackEngine.ShouldRetireOrdinaryStateAtUnitHandover(cycle0));
            Assert.False(GhostPlaybackEngine.ShouldKeepFirstRunFall(cycle0, CoreStart, CoreEnd));
            Assert.False(GhostPlaybackEngine.ShouldKeepFirstRunFall(null, CoreStart, CoreEnd));
        }

        [Fact]
        public void FirstRun_KeptFall_PlaysOnTheRealClock_BesideCycleZero_ToItsOwnEnd()
        {
            var unit = Unit();
            double scheduleStart = GhostPlaybackLogic.ComputeMemberOverlapScheduleStartUT(
                unit.PhaseAnchorUT, unit.SpanStartUT, CoreStart);
            double duration = CoreEnd - CoreStart;
            // At the anchor the first run's core (recorded on the real clock, [119, 332.4]) still falls.
            double now = Anchor + 5;
            Assert.True(now < CoreEnd && now < scheduleStart);
            double phase = GhostPlaybackLogic.OverlapCopyPhaseSeconds(
                now, GhostPlaybackLogic.FirstRunFallCycleIndex, scheduleStart, 150, CoreStart);
            Assert.Equal(now - CoreStart, phase, 9);
            // cycle 0's copy is drawn at its own clock, not at the first run's
            double cycle0 = GhostPlaybackLogic.OverlapCopyPhaseSeconds(scheduleStart + 10, 0, scheduleStart, 150, CoreStart);
            Assert.Equal(10, cycle0, 9);
            Assert.True(GhostPlaybackLogic.OverlapCopyPhaseSeconds(
                CoreEnd + 0.5, GhostPlaybackLogic.FirstRunFallCycleIndex, scheduleStart, 150, CoreStart) > duration);
            // the cap counts it as the oldest copy
            Assert.False(GhostPlaybackLogic.IsFallCopyPastCap(
                GhostPlaybackLogic.FirstRunFallCycleIndex, GhostPlaybackLogic.OldestDrawnFallCycle(0)));
            Assert.True(GhostPlaybackLogic.IsFallCopyPastCap(
                GhostPlaybackLogic.FirstRunFallCycleIndex,
                GhostPlaybackLogic.OldestDrawnFallCycle(GhostPlayback.MaxOverlapGhostsPerRecording - 1)));
        }

        private static string Body(string src, string signature, string nextSignature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start > 0, signature);
            int stop = src.IndexOf(nextSignature, start + signature.Length, StringComparison.Ordinal);
            Assert.True(stop > start, nextSignature);
            return src.Substring(start, stop - start);
        }

        private static void AssertInOrder(string body, params string[] needles)
        {
            int at = -1;
            foreach (string needle in needles)
            {
                int next = body.IndexOf(needle, at + 1, StringComparison.Ordinal);
                Assert.True(next > at, "out of order or missing: " + needle);
                at = next;
            }
        }

        [Fact]
        public void KscHost_NonUniformFall_KeepsEachLaunchsCopy_OnFlightsDecisions()
        {
            string src = ReadKscSource();
            string body = Body(src, "bool UpdateNonUniformFallKsc(", "void DestroyUnitMemberKscGhostIfActive(");
            AssertInOrder(body,
                "GhostPlaybackLogic.IsDescentDrivenMember(unit, i)",
                "GhostPlaybackLogic.TryExtendRenderIntoFall(",
                "if (unit.LaunchHoldEngaged || GhostPlaybackLogic.StaysAfterTheSpan(unit, i))",
                "if (suppressGhosts)",
                "HandOverFirstRunKsc(i, rec, unit, currentUT, keepFall: true)",
                "GhostPlaybackLogic.NonUniformSlotFalls(state.loopCycleIndex, unitCycle, inWait)",
                "GhostPlaybackEngine.IsStaleFallCopyNow(",
                "GhostPlaybackLogic.NonUniformSlotJoinsFallCopies(",
                "new GhostPlaybackLogic.OverlapCopyEnds(memberEndUT, recorded: false);",
                "AddMissingOlderCopyKsc(",
                "GhostPlaybackLogic.OldestDrawnFallCycle(unitCycle), ends, unit);");

            // The member's hide and render paths spare the fall copies while they live (the
            // out-of-window hide, the station approach hide and the pre-activation hide).
            string member = Body(src, "void UpdateUnitMemberKsc(", "void UpdateUnitMemberFallScheduleKsc(");
            Assert.Equal(3, CountOf(member, "DestroyUnitMemberKscGhostIfActive(i, rec, keepOverlapCopies)"));
            Assert.Contains("if (!keepOverlapCopies)\n                DestroyAllKscOverlapGhosts(i);",
                member.Replace("\r\n", "\n"));
            string hide = Body(src, "void DestroyUnitMemberKscGhostIfActive(", "void LogUnitTransitionKscIfChanged(");
            Assert.Contains("if (!keepOverlapCopies)", hide);

            // Every KSC overlap copy reads the flight engine's copy clock (fall clock included).
            string copies = Body(src, "void UpdateKscOverlapCopies(", "bool PositionGhostAtLoopEndpoint(");
            Assert.Contains("GhostPlaybackLogic.OverlapCopyPhaseSeconds(\n                    currentUT, cycle, scheduleStartUT, cycleDuration, playbackStartUT, fallUnit)",
                copies.Replace("\r\n", "\n"));
            Assert.DoesNotContain("currentUT - (scheduleStartUT + cycle * cycleDuration)", copies);
        }

        [Fact]
        public void KscHost_FirstRunFall_IsHandedOverOnEveryUnitPath_AndKeptBeforeTheFirstCopy()
        {
            string src = ReadKscSource();
            // The ordinary (non-loop) ghost carries no loop cycle, as flight's does, so the handover sees
            // it; stamped 0 it was read as cycle 0's copy and the first run's fall was never kept.
            string flat = src.Replace("\r\n", "\n");
            string oneLine = System.Text.RegularExpressions.Regex.Replace(flat, @"\s+", " ");
            Assert.Contains("UpdateSingleGhostKsc(i, rec, currentUT, targetUT, GhostPlaybackLogic.OrdinaryGhostCycleIndex, inRange, false,", oneLine);
            Assert.DoesNotContain("UpdateSingleGhostKsc(i, rec, currentUT, targetUT, 0,", flat);
            string member = Body(src, "void UpdateUnitMemberKsc(", "void UpdateUnitMemberFallScheduleKsc(");
            AssertInOrder(member,
                "HandOverFirstRunKsc(i, rec, unit, currentUT, keepFall: memberHasFall)",
                "UpdateOverlapKsc(",
                "HandOverFirstRunKsc(i, rec, unit, currentUT, keepFall: false)",
                "UpdateSingleGhostKsc(i, rec, currentUT, spanLoopUT, unitCycle,");
            string sched = Body(src, "void UpdateUnitMemberFallScheduleKsc(", "void TryEndSingleFallCopyKsc(");
            AssertInOrder(sched, "HandOverFirstRunKsc(i, rec, unit, currentUT, keepFall: true)", "UpdateOverlapKsc(");

            string handover = Body(src, "bool HandOverFirstRunKsc(", "bool UpdateNonUniformFallKsc(");
            AssertInOrder(handover,
                "GhostPlaybackEngine.ShouldRetireOrdinaryStateAtUnitHandover(state)",
                "GhostPlaybackEngine.ShouldKeepFirstRunFall(state, currentUT, rec.EndUT)",
                "DestroyKscGhost(state, i)",
                "state.loopCycleIndex = GhostPlaybackLogic.FirstRunFallCycleIndex;",
                "overlaps.Add(state);");

            string overlap = Body(src, "void UpdateOverlapKsc(", "bool UpdateFirstRunFallBeforeFirstCopyKsc(");
            AssertInOrder(overlap,
                "if (currentUT < scheduleStartUT)",
                "UpdateFirstRunFallBeforeFirstCopyKsc(",
                "DestroyAllKscOverlapGhosts(recIdx);");
            string before = Body(src, "bool UpdateFirstRunFallBeforeFirstCopyKsc(", "void DestroyStaleFallCopyKsc(");
            AssertInOrder(before,
                "copy.loopCycleIndex == GhostPlaybackLogic.FirstRunFallCycleIndex",
                "UpdateKscOverlapCopies(");
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            for (int at = text.IndexOf(needle, StringComparison.Ordinal); at >= 0;
                 at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
                n++;
            return n;
        }
    }
}
