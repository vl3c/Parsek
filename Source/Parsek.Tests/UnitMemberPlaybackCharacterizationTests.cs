using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Characterization of <see cref="GhostPlaybackEngine"/>'s UpdateUnitMemberPlayback (the loop-unit
    /// follower dispatch), driven one member at a time through
    /// <see cref="GhostPlaybackEngine.UpdateUnitMemberPlaybackForTesting"/>. Covers every headless-reachable
    /// exit: unloaded anchor, unresolved span clock, out of window (destroy, watched keep-alive), inter-cycle
    /// tail, before activation, warp hide, the cycle-change rebuild, the self-overlap branch (zero duration,
    /// first-run handover, warp hide, watched-instance pin), the descent trigger, the descent handoff hide,
    /// the transfer member's hide after the landing, the loiter wrap and the launch-hold boundary secondary. The frame's spawn budget is spent before the first call, so a
    /// render path defers its ghost build instead of reaching Unity; the self-overlap and boundary-secondary
    /// builds take no budget, so those calls end on mono's refusal of the first Unity native call, which
    /// the transcript records.
    ///
    /// UpdateUnitMemberPlayback calls <c>SetActive</c> / <c>activeSelf</c> in its own body, so every cell is
    /// a <see cref="UnityEntryFactAttribute"/>: mono (CI) runs it, a host that refuses such a body on entry
    /// (the Windows .NET Framework test host) skips it.
    ///
    /// The transcript holds every log line, lifecycle / camera event and destroy, the rate-limit keys, the
    /// frame-skip counters and the returned state after each call. Numbers in it are canonicalized to their double bits before
    /// hashing, so the digest does not depend on how a runtime formats "R".
    /// </summary>
    [Collection("Sequential")]
    public class UnitMemberPlaybackCharacterizationTests : IDisposable
    {
        private readonly List<string> transcript = new List<string>();

        public UnitMemberPlaybackCharacterizationTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line =>
            {
                if (!line.Contains("[Settings]"))
                    transcript.Add("LOG " + line);
            };
            ParsekLog.VerboseOverrideForTesting = true;
            GhostRenderTrace.Reset();
            GhostRenderTrace.ForceEnabledForTesting = true;
            GhostRenderTrace.FrameCounterOverrideForTesting = () => 1;
            GhostPlaybackEngine.MeshTraceUTOverrideForTesting = () => 7.0;
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            GhostPlaybackEngine.MeshTraceUTOverrideForTesting = null;
            GhostRenderTrace.ForceEnabledForTesting = false;
            GhostRenderTrace.FrameCounterOverrideForTesting = null;
            GhostRenderTrace.Reset();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        internal sealed class InertPositioner : IGhostPositioner
        {
            private readonly List<string> sink;
            internal InertPositioner(List<string> sink) { this.sink = sink; }

            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx)
                => sink.Add("POS InterpolateAndPosition #" + index);
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target)
                => sink.Add("POS InterpolateAndPositionRelative #" + index);
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double bracketBeforeUT, out double bracketAfterUT)
            {
                sink.Add("POS TryPositionFromBodyFixedPrimary #" + index);
                bracketBeforeUT = double.NaN;
                bracketAfterUT = double.NaN;
                return false;
            }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point)
                => sink.Add("POS PositionAtPoint #" + index);
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state)
                => sink.Add("POS PositionAtSurface #" + index);
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut)
                => sink.Add("POS PositionFromOrbit #" + index);
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx)
                => sink.Add("POS PositionLoop #" + index);
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 worldPosition)
            {
                sink.Add("POS TryResolveExplosionAnchorPosition #" + index);
                worldPosition = default(Vector3);
                return false;
            }
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
            {
                sink.Add("POS ApplyZoneRendering #" + index);
                return default(ZoneRenderingResult);
            }
        }

        private GhostPlaybackEngine NewEngine(GhostPlaybackLogic.LoopUnitSet units)
        {
            var engine = new GhostPlaybackEngine(new InertPositioner(transcript));
            engine.SetLoopUnits(units);
            engine.DestroyGhostResourcesOverrideForTesting = s => transcript.Add(
                "RES destroyed cycle=" + s.loopCycleIndex.ToString(CultureInfo.InvariantCulture));
            engine.OnPlaybackCompleted += e => transcript.Add("EVT Completed #" + e.Index);
            engine.OnGhostDestroyed += e => transcript.Add("EVT Destroyed #" + e.Index);
            engine.OnGhostCreated += e => transcript.Add("EVT Created #" + e.Index);
            engine.OnGhostSpawnPending += e => transcript.Add("EVT SpawnPending #" + e.Index);
            engine.OnLoopCameraAction += e => transcript.Add("EVT LoopCamera #" + e.Index + " " + e.Action);
            engine.OnOverlapCameraAction += e => transcript.Add("EVT OverlapCamera #" + e.Index + " " + e.Action);
            engine.OnLoopRestarted += e => transcript.Add("EVT LoopRestarted #" + e.Index);
            engine.OnOverlapExpired += e => transcript.Add("EVT OverlapExpired #" + e.Index);
            engine.OnSeamMarker += e => transcript.Add("EVT SeamMarker #" + e.Index);
            // The frame's spawn budget is spent up front, so a render path defers its ghost build
            // (logged) instead of reaching Unity: every call stays on managed code.
            while (engine.FrameSpawnCountForTesting < GhostPlayback.MaxSpawnsPerFrame)
                engine.IncrementFrameSpawnCountForTesting();
            return engine;
        }

        private static GhostPlaybackLogic.LoopUnitSet Set(GhostPlaybackLogic.LoopUnit unit)
        {
            var owners = new Dictionary<int, int>();
            for (int k = 0; k < unit.MemberIndices.Length; k++)
                owners[unit.MemberIndices[k]] = unit.OwnerIndex;
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { unit.OwnerIndex, unit } }, owners);
        }

        private static MockTrajectory Traj(string id, double start, double end)
        {
            var t = new MockTrajectory().WithTimeRange(start, end);
            t.RecordingId = id;
            t.VesselName = "V-" + id;
            return t;
        }

        private static TrajectoryPlaybackFlags Flags(string id, double chainEndUT)
            => new TrajectoryPlaybackFlags { recordingId = id, chainEndUT = chainEndUT };

        private static FrameContext Ctx(double ut, float warp, int protectedIndex = -1, long protectedCycle = -1)
            => new FrameContext
            {
                currentUT = ut, warpRate = warp,
                protectedIndex = protectedIndex, protectedLoopCycleIndex = protectedCycle,
            };

        private static readonly string[] SkipCounterNames =
        {
            "frameSkipAnchorMissing", "frameSkipMissionLoopUnitInactive", "frameSkipWarpHidden",
            "frameSkipBeforeActivation",
        };

        private string SkipCounters(GhostPlaybackEngine engine)
        {
            var sb = new StringBuilder("SKIPS");
            for (int k = 0; k < SkipCounterNames.Length; k++)
            {
                FieldInfo field = typeof(GhostPlaybackEngine).GetField(
                    SkipCounterNames[k], BindingFlags.Instance | BindingFlags.NonPublic);
                sb.Append(' ').Append(SkipCounterNames[k].Substring("frameSkip".Length)).Append('=')
                    .Append(field == null ? "?" : Convert.ToString(field.GetValue(engine), CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static string Describe(GhostPlaybackState state)
            => state == null
                ? "null"
                : "cycle=" + state.loopCycleIndex.ToString(CultureInfo.InvariantCulture)
                    + " shift=" + state.bodyFixedShiftSeconds.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>One member call. A non-null <paramref name="state"/> with <paramref name="ghostActive"/>
        /// is installed in the engine's slot first, the way UpdatePlayback finds it.</summary>
        private void Member(
            GhostPlaybackEngine engine, int i, IPlaybackTrajectory traj, FrameContext ctx,
            IReadOnlyList<IPlaybackTrajectory> trajs, bool suppressGhosts,
            GhostPlaybackState state, bool ghostActive, string label)
        {
            ParsekLog.ResetRateLimitsForTesting();
            if (state != null)
                engine.ghostStates[i] = state;
            transcript.Add("CALL " + label + " #" + i.ToString(CultureInfo.InvariantCulture)
                + " ut=" + ctx.currentUT.ToString("R", CultureInfo.InvariantCulture)
                + " warp=" + ctx.warpRate.ToString("R", CultureInfo.InvariantCulture)
                + " sg=" + suppressGhosts + " active=" + ghostActive + " state=" + Describe(state));
            bool hasPoints = traj.Points != null && traj.Points.Count > 0;
            try
            {
                bool member = engine.UpdateUnitMemberPlaybackForTesting(
                    i, traj, Flags(traj.RecordingId, traj.EndUT), ctx, trajs, suppressGhosts, true,
                    hasPoints,
                    ref state, ref ghostActive);
                transcript.Add("RET member=" + member + " active=" + ghostActive + " state=" + Describe(state));
            }
            catch (Exception ex) when (IsHeadlessUnityRefusal(ex))
            {
                transcript.Add("RET unity-native-refused");
            }
            transcript.Add("KEYS " + string.Join(" | ", RateLimitKeys()));
            transcript.Add(SkipCounters(engine)
                + " slots=" + engine.ghostStates.Count.ToString(CultureInfo.InvariantCulture)
                + " overlapSlots=" + engine.overlapGhosts.Count.ToString(CultureInfo.InvariantCulture));
        }

        // The rate-limit keys this call touched (the store is reset before each call), sorted.
        private static List<string> RateLimitKeys()
        {
            PropertyInfo prop = typeof(ParsekLog).GetProperty(
                "rateLimitStateByKey", BindingFlags.Static | BindingFlags.NonPublic);
            var dict = (System.Collections.IDictionary)prop.GetValue(null);
            var keys = new List<string>();
            foreach (object k in dict.Keys)
                keys.Add(ComputeSpanLoopFrameCharacterizationTests.WithReadableAnchor(k.ToString()));
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        private static bool IsHeadlessUnityRefusal(Exception ex)
            => ex is MissingMethodException || ex is SecurityException || ex is MethodAccessException;

        private static readonly Regex NumberPattern = new Regex(
            @"-?\d+(\.\d+)?(E[+-]?\d+)?", RegexOptions.CultureInvariant);

        // Every number becomes the hex of its double bits: formatting differences between runtimes
        // ("R" in particular) cannot move the digest, a changed value still does.
        private static string Canonical(string text)
            => NumberPattern.Replace(text, m =>
            {
                double v = double.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
                return BitConverter.DoubleToInt64Bits(v).ToString("X16", CultureInfo.InvariantCulture);
            });

        private static string Fnv1a64(string s)
        {
            ulong h = 14695981039346656037UL;
            byte[] bytes = Encoding.UTF8.GetBytes(s);
            for (int i = 0; i < bytes.Length; i++)
            {
                h ^= bytes[i];
                h *= 1099511628211UL;
            }
            return h.ToString("X16", CultureInfo.InvariantCulture);
        }

        private void AssertGolden(string expectedDigest, int expectedLines)
        {
            string text = string.Join("\n", transcript);
            string actual = "digest=" + Fnv1a64(Canonical(text)) + " lines=" + transcript.Count;
            string expected = "digest=" + expectedDigest + " lines=" + expectedLines;
            Assert.True(expected == actual, "golden mismatch\nexpected " + expected + "\nactual   " + actual
                + "\n--- transcript ---\n" + text);
        }

        // ------------------------------------------------------------------
        // Unit A: span clock, no self-overlap. Span [1000, 1100], cadence 300 (inter-cycle wait
        // 200 s), anchor 1000. Member 0 [1000, 1050], member 1 [1050, 1100], member 2 [1000, 1100]
        // whose payload starts at 1040 (ExplicitStartUT-style widening).
        // ------------------------------------------------------------------

        private static GhostPlaybackLogic.LoopUnit SpanUnit()
            => new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0, 1, 2 },
                spanStartUT: 1000, spanEndUT: 1100, cadenceSeconds: 300, phaseAnchorUT: 1000);

        private static List<IPlaybackTrajectory> SpanTrajs()
        {
            var t2 = Traj("a2", 1040, 1100);
            t2.StartUTOverride = 1000;
            return new List<IPlaybackTrajectory> { Traj("a0", 1000, 1050), Traj("a1", 1050, 1100), t2 };
        }

        [UnityEntryFact]
        public void UnitMember_SpanClock_HideAndDestroyExits()
        {
            var engine = NewEngine(Set(SpanUnit()));
            var trajs = SpanTrajs();

            var anchored = Traj("a0", 1000, 1050);
            anchored.LoopAnchorVesselId = 77u;
            Member(engine, 0, anchored, Ctx(1320, 1f), trajs, false,
                new GhostPlaybackState { loopCycleIndex = 1 }, true, "anchor-unloaded");
            Member(engine, 0, trajs[0], Ctx(900, 1f), trajs, false,
                new GhostPlaybackState { loopCycleIndex = 1 }, true, "clock-unresolved");
            Member(engine, 1, trajs[1], Ctx(1320, 1f), trajs, false,
                new GhostPlaybackState { loopCycleIndex = 1 }, true, "outside-window");
            Member(engine, 1, trajs[1], Ctx(1320, 1f, protectedIndex: 1), trajs, false,
                new GhostPlaybackState { loopCycleIndex = 1 }, true, "outside-window-watched");
            Member(engine, 1, trajs[1], Ctx(1320, 1f), trajs, false, null, false, "outside-window-no-ghost");
            Member(engine, 0, trajs[0], Ctx(1450, 1f), trajs, false,
                new GhostPlaybackState { loopCycleIndex = 1 }, true, "inter-cycle-tail");
            Member(engine, 2, trajs[2], Ctx(1320, 1f), trajs, false,
                new GhostPlaybackState { loopCycleIndex = 1 }, true, "before-activation");
            Member(engine, 2, trajs[2], Ctx(1320, 1f, protectedIndex: 2), trajs, false,
                new GhostPlaybackState { loopCycleIndex = 1 }, true, "before-activation-watched");
            Member(engine, 2, trajs[2], Ctx(1320, 1f), trajs, false, null, false, "before-activation-no-ghost");

            AssertGolden("614C68A36732C552", 75);
        }

        [UnityEntryFact]
        public void UnitMember_SpanClock_WarpHideAndRender()
        {
            var engine = NewEngine(Set(SpanUnit()));
            var trajs = SpanTrajs();

            engine.overlapGhosts[0] = new List<GhostPlaybackState>();
            Member(engine, 0, trajs[0], Ctx(1320, 1000f), trajs, true,
                new GhostPlaybackState { loopCycleIndex = 1 }, false, "warp-hidden");
            // A stale self-overlap list is cleared, the cycle change rebuilds, then the render
            // path reaches the ghost build.
            engine.overlapGhosts[0] = new List<GhostPlaybackState>();
            Member(engine, 0, trajs[0], Ctx(1320, 1f), trajs, false,
                new GhostPlaybackState { loopCycleIndex = 0 }, true, "cycle-change-render");
            Member(engine, 0, trajs[0], Ctx(1325, 1f), trajs, false, null, false, "render-fresh");

            AssertGolden("0D5935A960A92D21", 21);
        }

        // Unit A, whose member 1 takes the ship over at the very end of member 0.
        private static GhostPlaybackLogic.LoopUnit SeamUnit() => SpanUnit().WithMemberWindows(
            new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                { 0, new GhostPlaybackLogic.LoopUnit.MemberWindow(1000, 1050).TakenOverAtItsEnd(new[] { 1 }) },
            });

        // catches: a ship that waits at the seam of two recordings drawn by both (its lamps count twice), or a watched
        // one taken away before the camera moved on.
        [UnityEntryFact]
        public void UnitMember_AtTheVeryEndOfItsWindow_GoesOffWhereTheNextRecordingDrawsTheShip()
        {
            List<IPlaybackTrajectory> trajs = SpanTrajs();
            string Ask(int watched)
            {
                transcript.Clear();
                GhostPlaybackEngine engine = NewEngine(Set(SeamUnit()));
                Member(engine, 0, trajs[0], Ctx(1350, 1f, protectedIndex: watched), trajs, false, null, false, "at-its-end");
                return string.Join("\n", transcript);
            }
            Assert.Contains("member #0 hidden: loopUT=1050.00", Ask(watched: -1));
            Assert.DoesNotContain("member #0 hidden", Ask(watched: 0));
        }

        // ------------------------------------------------------------------
        // Unit B: mission self-overlap. Span [1000, 1300], overlap cadence 60 < span. Member 0 is
        // the full span; member 1 is trimmed to a zero-length window.
        // ------------------------------------------------------------------

        private static GhostPlaybackLogic.LoopUnit OverlapUnit()
            => new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0, 1 },
                spanStartUT: 1000, spanEndUT: 1300, cadenceSeconds: 300, phaseAnchorUT: 1000,
                overlapCadenceSeconds: 60,
                memberWindows: new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
                {
                    { 1, new GhostPlaybackLogic.LoopUnit.MemberWindow(1100, 1100) },
                });

        [UnityEntryFact]
        public void UnitMember_SelfOverlap_Branches()
        {
            var engine = NewEngine(Set(OverlapUnit()));
            var trajs = new List<IPlaybackTrajectory> { Traj("b0", 1000, 1300), Traj("b1", 1000, 1300) };

            Member(engine, 1, trajs[1], Ctx(1250, 1f), trajs, false,
                new GhostPlaybackState { loopCycleIndex = 2 }, true, "zero-duration");
            Member(engine, 0, trajs[0], Ctx(1250, 1000f), trajs, true,
                new GhostPlaybackState { loopCycleIndex = -1 }, true, "handover-then-warp");
            Member(engine, 0, trajs[0], Ctx(1250, 1000f), trajs, true, null, false, "warp-no-ghost");
            Member(engine, 0, trajs[0], Ctx(1250, 1f), trajs, false, null, false, "newest-instance");
            Member(engine, 0, trajs[0], Ctx(1250, 1f, protectedIndex: 0, protectedCycle: 2), trajs, false,
                null, false, "watched-instance-pin");
            Member(engine, 0, trajs[0], Ctx(1400, 1f, protectedIndex: 0, protectedCycle: 0), trajs, false,
                null, false, "watched-instance-ended");

            AssertGolden("C4DBE98094C4A7A9", 51);
        }

        // ------------------------------------------------------------------
        // Unit C: the re-aim descent trigger fixture shared with DescentTriggerTests (members 0, 5, 7,
        // 49, 50, 51; 49-51 are the descent set, 5 the destination transfer member).
        // ------------------------------------------------------------------

        private const double DescentPa = 1_000_000.0;
        private const double DescentDeorbit = 30_000_000.0;
        private const double DescentCapShift = -2_860_000.0;
        private const double DescentDunaTrot = 65517.859375;
        private const double DescentEntryUT = DescentPa + DescentDeorbit + DescentCapShift;

        private static List<IPlaybackTrajectory> DescentTrajs()
        {
            var trajs = new List<IPlaybackTrajectory>();
            for (int k = 0; k < 52; k++)
                trajs.Add(Traj("c" + k.ToString(CultureInfo.InvariantCulture), 0, 30_002_000));
            return trajs;
        }

        [UnityEntryFact]
        public void UnitMember_DescentTrigger_HandoffAndLoiter()
        {
            var engine = NewEngine(DescentTriggerTests.BuildDescentUnit(engage: true));
            var trajs = DescentTrajs();
            double trigger = DescentTrigger.ComputeRotationAlignedTriggerUT(
                DescentEntryUT, DescentDeorbit, DescentDunaTrot);

            // At warp so a rendering member stops at the warp gate instead of the ghost build.
            Member(engine, 49, trajs[49], Ctx(trigger + 400, 1000f), trajs, true, null, false, "descent-render");
            Member(engine, 50, trajs[50], Ctx(trigger + 400, 1000f), trajs, true,
                new GhostPlaybackState { loopCycleIndex = 0 }, true, "descent-outside-slice");
            Member(engine, 5, trajs[5], Ctx(trigger + 400, 1000f), trajs, true,
                new GhostPlaybackState { loopCycleIndex = 0 }, true, "transfer-handoff-hide");
            Member(engine, 5, trajs[5], Ctx(DescentEntryUT + 10, 1000f), trajs, true, null, false, "transfer-loiter");
            Member(engine, 49, trajs[49], Ctx(DescentEntryUT - 1, 1000f), trajs, true, null, false, "descent-inert");
            Member(engine, 7, trajs[7], Ctx(trigger + 400, 1000f), trajs, true, null, false, "ride-along");
            Assert.Contains(transcript, l => l.Contains("engine transfer/loiter member=7 cycle=0 unitDescentPhase=Descent")
                && l.Contains("-> kept (loiter/normal ghost)"));
            // At normal rate the render path shows the clock each member is driven at (the re-anchored
            // descent head, the wrapped loiter head) before the ghost build is refused.
            Member(engine, 49, trajs[49], Ctx(trigger + 400, 1f), trajs, false, null, false, "descent-render-live");
            Member(engine, 5, trajs[5], Ctx(DescentEntryUT + 10, 1f), trajs, false, null, false, "transfer-loiter-live");

            AssertGolden("063804C88E43175C", 63);
        }

        // ------------------------------------------------------------------
        // Unit D: launch-hold boundary-overlap secondary on the zero-slack fixture of
        // BoundaryOverlapClockTests (span [0, 1000], cadence 1000, anchor 300, T_sid 700, SOI exit
        // 600: the overlap always engages). Member 0 holds the ascent [0, 500], member 1 the rest.
        // ------------------------------------------------------------------

        private static GhostPlaybackLogic.LoopUnit LaunchHoldUnit()
            => new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, 1 }, 0, 1000, 1000, 300, 1000, null, null, null, null,
                loiterCuts: null, arrivalHoldSeconds: 0.0, arrivalHoldAtUT: double.NaN,
                arrivalAlignPeriodSeconds: double.NaN, arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: 700, launchHoldEngaged: true, recordedSoiExitUT: 600);

        [UnityEntryFact]
        public void UnitMember_LaunchHold_BoundarySecondary()
        {
            var engine = NewEngine(Set(LaunchHoldUnit()));
            var trajs = new List<IPlaybackTrajectory> { Traj("d0", 0, 500), Traj("d1", 500, 1000) };

            // 2150 is inside cycle 1's borrow window (instance 2 launching early); 1500 is not.
            foreach (double ut in new[] { 1500.0, 2150.0, 2200.0 })
            {
                Member(engine, 0, trajs[0], Ctx(ut, 1000f), trajs, true, null, false, "launch-hold");
                Member(engine, 1, trajs[1], Ctx(ut, 1000f), trajs, true, null, false, "launch-hold");
            }
            // At normal rate: the secondary carrier drives its secondary while the primary is hidden,
            // and the in-window member renders its primary.
            Member(engine, 0, trajs[0], Ctx(2150, 1f), trajs, false, null, false, "launch-hold-live");
            Member(engine, 1, trajs[1], Ctx(2150, 1f), trajs, false, null, false, "launch-hold-live");

            // The second member is asked at the same instant, so the unit's clock answers it without working it
            // out, and saying it, again.
            AssertGolden("511B4B82014569F7", 64);
        }

        // The early second ghost is copy N+1, so it plays that copy's trajectory, never the slot's.
        [UnityEntryFact]
        public void UnitMember_BoundarySecondary_AsksForItsOwnCyclesTrajectory()
        {
            var engine = NewEngine(Set(LaunchHoldUnit()));
            var trajs = new List<IPlaybackTrajectory> { Traj("d0", 0, 500), Traj("d1", 500, 1000) };
            var asked = new List<string>();
            engine.ResolveCopyTrajectory = (index, slot, cycle) =>
            {
                asked.Add("#" + index + " " + slot.RecordingId + " cycle=" + cycle.ToString(CultureInfo.InvariantCulture));
                return Traj("own-window-" + cycle.ToString(CultureInfo.InvariantCulture), 0, 500);
            };
            // 2150: copy 1 is under way, copy 2 is climbing in member 0's window.
            Member(engine, 0, trajs[0], Ctx(2150, 1000f), trajs, true, null, false, "own-window");
            Assert.Equal(new[] { "#0 d0 cycle=2" }, asked);
            Assert.Contains(transcript, l => l.Contains("boundary-overlap-secondary-warp-hidden") && l.Contains("own-window-2"));
        }

        // ------------------------------------------------------------------
        // The extracted pieces, called directly.
        // ------------------------------------------------------------------

        private static int SkipCount(GhostPlaybackEngine engine, string field)
            => (int)typeof(GhostPlaybackEngine).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(engine);

        [Fact]
        public void DescentOverride_RendersTheMemberOnTheDescentHead_OrForcesTheHide()
        {
            GhostPlaybackLogic.LoopUnit unit = DescentTriggerTests.BuildDescentUnit(engage: true).UnitsByOwner[0];
            double trigger = DescentTrigger.ComputeRotationAlignedTriggerUT(
                DescentEntryUT, DescentDeorbit, DescentDunaTrot);
            var ctx = Ctx(trigger + 400, 1f);

            double loopUT = 123.0;
            var decision = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow;
            GhostPlaybackEngine.ApplyDescentMemberRenderOverride(
                49, unit, ctx, 0, 30_000_000, 30_000_800, ref loopUT, ref decision);
            Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.Render, decision);
            Assert.Equal(30_000_400.0, loopUT, 3);
            Assert.Contains(transcript, l => l.Contains("[ReaimDescent] engine descent trigger member=49 cycle=0 phase=Descent render=True"));

            loopUT = 123.0;
            decision = GhostPlaybackLogic.UnitMemberRenderDecision.Render;
            GhostPlaybackEngine.ApplyDescentMemberRenderOverride(
                50, unit, ctx, 0, 30_000_800, 30_001_500, ref loopUT, ref decision);
            Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow, decision);
            Assert.Equal(123.0, loopUT);
        }

        [Fact]
        public void DescentHandoffHide_HidesTheTransferMemberWhileTheDescentPlays_AndPinsItsLogLine()
        {
            GhostPlaybackLogic.LoopUnit unit = DescentTriggerTests.BuildDescentUnit(engage: true).UnitsByOwner[0];
            var ic = CultureInfo.InvariantCulture;
            double trigger = DescentTrigger.ComputeRotationAlignedTriggerUT(
                DescentEntryUT, DescentDeorbit, DescentDunaTrot);

            // Descent playing: the rendering transfer member hides.
            double liveUT = trigger + 400;
            double loopUT = liveUT - DescentPa;
            var decision = GhostPlaybackLogic.UnitMemberRenderDecision.Render;
            bool hidden = false;
            bool landed = false;
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackEngine.ApplyDescentHandoffHide(
                5, unit, Ctx(liveUT, 1f), 0, loopUT, ref decision, ref hidden, ref landed);
            Assert.True(hidden);
            Assert.False(landed);
            Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow, decision);
            Assert.Contains("[Parsek][VERBOSE][ReaimDescent] engine transfer/loiter member=5 cycle=0"
                + " unitDescentPhase=Descent baseDecision=Render liveUT=" + liveUT.ToString("R", ic)
                + " loopUT=" + loopUT.ToString("R", ic)
                + " -> HIDDEN (descent playing; hand off to descent member, no double ghost)",
                transcript.ConvertAll(l => l.Substring("LOG ".Length)));
            Assert.Contains("ReaimDescent|engine-transfer-handoff." + DescentPa.ToString("R", ic) + ".0.5.Descent.True",
                RateLimitKeys());

            // Loitering: the member keeps rendering, and the line says so.
            transcript.Clear();
            liveUT = DescentEntryUT + 10;
            loopUT = liveUT - DescentPa;
            decision = GhostPlaybackLogic.UnitMemberRenderDecision.Render;
            hidden = false;
            landed = false;
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackEngine.ApplyDescentHandoffHide(
                5, unit, Ctx(liveUT, 1f), 0, loopUT, ref decision, ref hidden, ref landed);
            Assert.False(hidden);
            Assert.False(landed);
            Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.Render, decision);
            Assert.Contains("[Parsek][VERBOSE][ReaimDescent] engine transfer/loiter member=5 cycle=0"
                + " unitDescentPhase=Loiter baseDecision=Render liveUT=" + liveUT.ToString("R", ic)
                + " loopUT=" + loopUT.ToString("R", ic) + " -> kept (loiter/normal ghost)",
                transcript.ConvertAll(l => l.Substring("LOG ".Length)));
            Assert.Contains("ReaimDescent|engine-transfer-handoff." + DescentPa.ToString("R", ic) + ".0.5.Loiter.False",
                RateLimitKeys());
        }

        [Fact]
        public void DescentHandoffHide_KeepsTheTransferMemberHiddenAfterTheLanding_AndPinsItsLogLine()
        {
            GhostPlaybackLogic.LoopUnit unit = DescentTriggerTests.BuildDescentUnit(engage: true).UnitsByOwner[0];
            var ic = CultureInfo.InvariantCulture;
            double trigger = DescentTrigger.ComputeRotationAlignedTriggerUT(
                DescentEntryUT, DescentDeorbit, DescentDunaTrot);

            // Landed (the clip is 2000 s long): the rendering transfer member is forced hidden, and both
            // flags are set so the teardown names the landing.
            double liveUT = trigger + 2050;
            double loopUT = liveUT - DescentPa;
            var decision = GhostPlaybackLogic.UnitMemberRenderDecision.Render;
            bool hidden = false;
            bool landed = false;
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackEngine.ApplyDescentHandoffHide(
                5, unit, Ctx(liveUT, 1f), 0, loopUT, ref decision, ref hidden, ref landed);
            Assert.True(hidden);
            Assert.True(landed);
            Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow, decision);
            Assert.Contains("[Parsek][VERBOSE][ReaimDescent] engine transfer/loiter member=5 cycle=0"
                + " unitDescentPhase=Done baseDecision=Render liveUT=" + liveUT.ToString("R", ic)
                + " loopUT=" + loopUT.ToString("R", ic)
                + " -> HIDDEN (landed; journey over until the next cycle)",
                transcript.ConvertAll(l => l.Substring("LOG ".Length)));
            Assert.Contains("ReaimDescent|engine-transfer-handoff." + DescentPa.ToString("R", ic) + ".0.5.Done.True",
                RateLimitKeys());

            // A non-descent member that is not the transfer member (the ride-along, member 7) keeps
            // rendering after the landing, and its line says so.
            transcript.Clear();
            decision = GhostPlaybackLogic.UnitMemberRenderDecision.Render;
            hidden = false;
            landed = false;
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackEngine.ApplyDescentHandoffHide(
                7, unit, Ctx(liveUT, 1f), 0, loopUT, ref decision, ref hidden, ref landed);
            Assert.False(hidden);
            Assert.False(landed);
            Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.Render, decision);
            Assert.Contains("[Parsek][VERBOSE][ReaimDescent] engine transfer/loiter member=7 cycle=0"
                + " unitDescentPhase=Done baseDecision=Render liveUT=" + liveUT.ToString("R", ic)
                + " loopUT=" + loopUT.ToString("R", ic) + " -> kept (loiter/normal ghost)",
                transcript.ConvertAll(l => l.Substring("LOG ".Length)));
            Assert.Contains("ReaimDescent|engine-transfer-handoff." + DescentPa.ToString("R", ic) + ".0.7.Done.False",
                RateLimitKeys());
        }

        [UnityEntryFact]
        public void UnitMember_DescentTrigger_AfterLanding_TransferHiddenRideAlongRenders_NextCycleRendersAgain()
        {
            var engine = NewEngine(DescentTriggerTests.BuildDescentUnit(engage: true));
            var trajs = DescentTrajs();
            double trigger = DescentTrigger.ComputeRotationAlignedTriggerUT(
                DescentEntryUT, DescentDeorbit, DescentDunaTrot);
            double done = trigger + 2050;

            // Landed, with a live transfer ghost (the skipped-descent step: it was circling the parking
            // conic the frame before): the ghost is destroyed and the loiter wrap never runs.
            Member(engine, 5, trajs[5], Ctx(done, 1f), trajs, false,
                new GhostPlaybackState { loopCycleIndex = 0 }, true, "transfer-landed-hide");
            Assert.Contains(transcript, l => l.Contains(
                "engine transfer/loiter member=5 cycle=0 unitDescentPhase=Done")
                && l.Contains("-> HIDDEN (landed; journey over until the next cycle)"));
            Assert.Contains(transcript, l => l.Contains("member #5 hidden:")
                && l.Contains(" landed (journey over until the next cycle; window ["));
            Assert.Contains(transcript, l => l.Contains("destroyed (landed hide (journey over until the next cycle))"));
            Assert.Contains(transcript, l => l == "EVT Destroyed #5");
            Assert.DoesNotContain(transcript, l => l.Contains("loiter-circle member=5"));
            Assert.Empty(engine.ghostStates);

            // Same instant, no ghost: still hidden, nothing built, nothing wrapped.
            transcript.Clear();
            Member(engine, 5, trajs[5], Ctx(done, 1f), trajs, false, null, false, "transfer-landed-no-ghost");
            Assert.Contains(transcript, l => l.Contains("-> HIDDEN (landed; journey over until the next cycle)"));
            Assert.DoesNotContain(transcript, l => l.Contains("loiter-circle member=5"));
            Assert.DoesNotContain(transcript, l => l.StartsWith("EVT SpawnPending"));
            Assert.Empty(engine.ghostStates);

            // The ride-along is not hidden by the landing: it reaches the render path.
            transcript.Clear();
            Member(engine, 7, trajs[7], Ctx(done, 1f), trajs, false, null, false, "ride-along-after-landing");
            Assert.Contains(transcript, l => l.Contains(
                "engine transfer/loiter member=7 cycle=0 unitDescentPhase=Done")
                && l.Contains("-> kept (loiter/normal ghost)"));
            Assert.DoesNotContain(transcript, l => l.Contains("member #7 hidden:"));

            // Next cycle, before the deorbit point (Inert): the transfer member renders again.
            transcript.Clear();
            Member(engine, 5, trajs[5], Ctx(DescentPa + 60_000_000.0 + 27_050_000.0, 1f), trajs, false,
                null, false, "transfer-next-cycle-inert");
            Assert.Contains(transcript, l => l.Contains(
                "engine transfer/loiter member=5 cycle=1 unitDescentPhase=Inert")
                && l.Contains("-> kept (loiter/normal ghost)"));
            Assert.DoesNotContain(transcript, l => l.Contains("member #5 hidden:"));
        }

        [Fact]
        public void BoundarySecondary_LiveInTheBorrowWindow_NoneWhenNotEngagedOrForADescentMember()
        {
            GhostPlaybackLogic.LoopUnit hold = LaunchHoldUnit();

            var live = GhostPlaybackEngine.DecideUnitMemberBoundarySecondary(
                hold, 2150, 0, 500, descentMember: false, out double loopUT, out long cycle);
            Assert.Equal(GhostPlaybackLogic.BoundaryOverlapSecondaryDecision.Render, live);
            Assert.Equal(50.0, loopUT, 6);
            Assert.Equal(2, cycle);

            var descent = GhostPlaybackEngine.DecideUnitMemberBoundarySecondary(
                hold, 2150, 0, 500, descentMember: true, out loopUT, out cycle);
            Assert.Equal(GhostPlaybackLogic.BoundaryOverlapSecondaryDecision.NoSecondary, descent);
            Assert.Equal(0.0, loopUT);
            Assert.Equal(0, cycle);

            var notEngaged = GhostPlaybackEngine.DecideUnitMemberBoundarySecondary(
                SpanUnit(), 1320, 1000, 1050, descentMember: false, out loopUT, out cycle);
            Assert.Equal(GhostPlaybackLogic.BoundaryOverlapSecondaryDecision.NoSecondary, notEngaged);
            Assert.Equal(1000.0, loopUT);
            Assert.Equal(0, cycle);
        }

        [UnityEntryFact]
        public void HideOutsideWindow_InterCycleTail_LogsTheWaitAndCountsTheSkip()
        {
            var engine = NewEngine(Set(SpanUnit()));
            engine.HideUnitMemberOutsideWindow(
                0, Traj("h0", 1000, 1050), Flags("h0", 1050), Ctx(1450, 1f), SpanUnit(), "unit-0",
                GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail, 1100, 1000, 1050,
                hiddenForDescentHandoff: false, hiddenAfterLanding: false, boundarySecondaryLive: false, 0, 0,
                suppressGhosts: false, suppressVisualFx: true, state: null, ghostActive: false);

            Assert.Contains(transcript, l => l.Contains(
                "[Engine] Chain-loop unit owner=0 in inter-cycle wait at loopUT=1100.00 - all members hidden"));
            Assert.Contains(transcript, l => l.Contains("reason=mission-loop-unit-inactive"));
            Assert.Equal(1, SkipCount(engine, "frameSkipMissionLoopUnitInactive"));
            Assert.DoesNotContain(transcript, l => l.StartsWith("EVT Destroyed"));
        }

        [UnityEntryFact]
        public void HideOutsideWindow_DescentHandoff_NamesTheHandoffAndDestroysTheGhost()
        {
            var engine = NewEngine(Set(SpanUnit()));
            var state = new GhostPlaybackState { loopCycleIndex = 1 };
            engine.ghostStates[1] = state;
            engine.HideUnitMemberOutsideWindow(
                1, Traj("h1", 1050, 1100), Flags("h1", 1100), Ctx(1320, 1f), SpanUnit(), "unit-0",
                GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow, 1060, 1050, 1100,
                hiddenForDescentHandoff: true, hiddenAfterLanding: false, boundarySecondaryLive: false, 0, 0,
                suppressGhosts: false, suppressVisualFx: true, state: state, ghostActive: true);

            Assert.Contains(transcript, l => l.Contains(
                "member #1 hidden: loopUT=1060.00 descent handoff (unit descent playing; window [1050.00,1100.00])"));
            Assert.Contains(transcript, l => l.Contains("destroyed (descent handoff hide (unit descent playing))"));
            Assert.Contains("Engine|unit-0-handoff-hide-1", RateLimitKeys());
            Assert.Empty(engine.ghostStates);
        }

        [UnityEntryFact]
        public void HideOutsideWindow_AfterLanding_NamesTheLandingAndDestroysTheGhost()
        {
            var engine = NewEngine(Set(SpanUnit()));
            var state = new GhostPlaybackState { loopCycleIndex = 1 };
            engine.ghostStates[1] = state;
            engine.HideUnitMemberOutsideWindow(
                1, Traj("h1", 1050, 1100), Flags("h1", 1100), Ctx(1320, 1f), SpanUnit(), "unit-0",
                GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow, 1060, 1050, 1100,
                hiddenForDescentHandoff: true, hiddenAfterLanding: true, boundarySecondaryLive: false, 0, 0,
                suppressGhosts: false, suppressVisualFx: true, state: state, ghostActive: true);

            Assert.Contains(transcript, l => l.Contains(
                "member #1 hidden: loopUT=1060.00 landed (journey over until the next cycle; window [1050.00,1100.00])"));
            Assert.Contains(transcript, l => l.Contains("destroyed (landed hide (journey over until the next cycle))"));
            Assert.Contains("Engine|unit-0-landed-hide-1", RateLimitKeys());
            Assert.DoesNotContain("Engine|unit-0-handoff-hide-1", RateLimitKeys());
            Assert.Empty(engine.ghostStates);
        }

        // ---- the end of the watched line (todo FAR-WATCH-CHAIN-LOOP-END-TRAP) ----

        private static List<IPlaybackTrajectory> LineEndTrajs(string member0Vessel)
        {
            var t0 = Traj("e0", 1000, 1050);
            t0.VesselName = member0Vessel;
            var t1 = Traj("e1", 1050, 1100);
            t1.VesselName = "Lander";
            t1.TerminalStateValue = TerminalState.Landed;
            var t2 = Traj("e2", 1000, 1100);
            t2.VesselName = "Booster";
            return new List<IPlaybackTrajectory> { t0, t1, t2 };
        }

        private void HideWatched(
            GhostPlaybackEngine engine, int i, IReadOnlyList<IPlaybackTrajectory> trajs,
            GhostPlaybackLogic.UnitMemberRenderDecision decision, double ut, double spanLoopUT,
            double memberStart, double memberEnd, long cycle, long protectedCycle, GhostPlaybackState state)
        {
            ParsekLog.ResetRateLimitsForTesting();
            engine.HideUnitMemberOutsideWindow(
                i, trajs[i], Flags(trajs[i].RecordingId, memberEnd), Ctx(ut, 1f, protectedIndex: i, protectedCycle: protectedCycle),
                SpanUnit(), "unit-0", decision, spanLoopUT, memberStart, memberEnd,
                hiddenForDescentHandoff: false, hiddenAfterLanding: false, boundarySecondaryLive: false, 0, 0,
                suppressGhosts: false, suppressVisualFx: true, state: state, ghostActive: true,
                unitCycle: cycle, trajectories: trajs);
        }

        [UnityEntryFact]
        public void WatchedLineEnd_InTheWait_AsksTheHold_HoldsVisible_ThenEndsTheGhost()
        {
            var engine = NewEngine(Set(SpanUnit()));
            var trajs = LineEndTrajs("Booster");
            var state = new GhostPlaybackState { loopCycleIndex = 1 };
            engine.ghostStates[1] = state;
            var tail = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail;

            // The first frame of the wait: the hold is asked on the loop channel, the ghost stays.
            HideWatched(engine, 1, trajs, tail, 1450, 1100, 1050, 1100, 1, protectedCycle: 1, state);
            Assert.Contains(transcript, l => l == "EVT LoopCamera #1 EndHoldStart");
            Assert.Contains(transcript, l => l.Contains(
                "[CameraFollow] unit watch: the watched line ended, holding at its end owner=0 member #1 id=e1 cycle=1 terminal=Landed loopUT=1100.00 endUT=1100.00 wait=inter-cycle anchor=unresolved"));
            Assert.True(engine.ghostStates.ContainsKey(1));
            Assert.True(engine.IsUnitLineEndHeld(1));
            Assert.Equal(1, SkipCount(engine, "frameSkipMissionLoopUnitInactive"));

            // The watch holds (-2): no second ask, the ghost stays at its end.
            transcript.Clear();
            HideWatched(engine, 1, trajs, tail, 1451, 1100, 1050, 1100, 1, GhostPlaybackEngine.WatchHoldCycleIndex, state);
            Assert.DoesNotContain(transcript, l => l.StartsWith("EVT "));
            Assert.True(engine.ghostStates.ContainsKey(1));

            // The hold is over (-1): the ended ghost goes, the hold record with it.
            transcript.Clear();
            HideWatched(engine, 1, trajs, tail, 1455, 1100, 1050, 1100, 1, protectedCycle: -1, state);
            Assert.Contains(transcript, l => l.Contains(
                "[CameraFollow] unit watch: end hold over, the ended member's ghost goes: #1 cycle=1"));
            Assert.Contains(transcript, l => l == "EVT Destroyed #1");
            Assert.False(engine.ghostStates.ContainsKey(1));
            Assert.False(engine.IsUnitLineEndHeld(1));
            Assert.DoesNotContain(transcript, l => l.Contains("still held hidden"));
        }

        // Todo WATCH-HOLD-END-MISSES-RELAUNCHED-COPY: the hold is of the ended copy. The next copy in
        // the slot is what the watch goes on with, not a copy still to wait for.
        [UnityEntryFact]
        public void WatchedLineEnd_TheNextCopyTookTheSlotDuringTheHold_IsNoLongerHeld()
        {
            var engine = NewEngine(Set(SpanUnit()));
            var trajs = LineEndTrajs("Booster");
            var state = new GhostPlaybackState { loopCycleIndex = 1 };
            engine.ghostStates[1] = state;
            HideWatched(engine, 1, trajs, GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail,
                1450, 1100, 1050, 1100, 1, protectedCycle: 1, state);
            Assert.True(engine.IsUnitLineEndHeld(1));

            engine.ghostStates[1] = new GhostPlaybackState { loopCycleIndex = 2 };
            Assert.False(engine.IsUnitLineEndHeld(1));

            // No copy in the slot at all: still the ended line, so the watch waits.
            engine.ghostStates.Remove(1);
            Assert.True(engine.IsUnitLineEndHeld(1));
        }

        [UnityEntryFact]
        public void WatchedLineEnd_HoldNeverTaken_KeepsTheGhostHidden_AndWarns()
        {
            var engine = NewEngine(Set(SpanUnit()));
            var trajs = LineEndTrajs("Booster");
            var state = new GhostPlaybackState { loopCycleIndex = 1 };
            engine.ghostStates[1] = state;
            var tail = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail;

            HideWatched(engine, 1, trajs, tail, 1450, 1100, 1050, 1100, 1, protectedCycle: 1, state);
            transcript.Clear();
            HideWatched(engine, 1, trajs, tail, 1451, 1100, 1050, 1100, 1, protectedCycle: 1, state);
            Assert.Contains(transcript, l => l.Contains("[WARN][CameraFollow]") && l.Contains(
                "unit watch fallback: watched member #1 is past the end of its line and still held hidden (the watch did not take the end hold)"));
            Assert.DoesNotContain(transcript, l => l.StartsWith("EVT "));
            Assert.True(engine.ghostStates.ContainsKey(1));
        }

        [UnityEntryFact]
        public void WatchedLineEnd_PastTheWindow_AsksOnlyWhenNoLaterRowOfTheVesselGoesOn()
        {
            var outside = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow;

            // Member 0 is the lander and member 1 goes on with it: the old keep-alive, no hold.
            var engine = NewEngine(Set(SpanUnit()));
            var trajs = LineEndTrajs("Lander");
            var state = new GhostPlaybackState { loopCycleIndex = 1 };
            engine.ghostStates[0] = state;
            HideWatched(engine, 0, trajs, outside, 1360, 1060, 1000, 1050, 1, protectedCycle: 1, state);
            Assert.DoesNotContain(transcript, l => l.StartsWith("EVT "));
            Assert.False(engine.IsUnitLineEndHeld(0));
            Assert.True(engine.ghostStates.ContainsKey(0));

            // Member 0 is the booster and nothing of it goes on: its line is over.
            transcript.Clear();
            engine = NewEngine(Set(SpanUnit()));
            trajs = LineEndTrajs("Booster2");
            state = new GhostPlaybackState { loopCycleIndex = 1 };
            engine.ghostStates[0] = state;
            HideWatched(engine, 0, trajs, outside, 1360, 1060, 1000, 1050, 1, protectedCycle: 1, state);
            Assert.Contains(transcript, l => l == "EVT LoopCamera #0 EndHoldStart");
            Assert.Contains(transcript, l => l.Contains("member #0 id=e0 cycle=1 terminal=none loopUT=1060.00 endUT=1050.00 wait=past-window"));
        }

        [UnityEntryFact]
        public void WatchedLineEnd_AHoldFromAnEarlierCycle_IsDroppedOnceTheWatchIsNotHolding()
        {
            var engine = NewEngine(Set(SpanUnit()));
            var trajs = LineEndTrajs("Booster");
            var state = new GhostPlaybackState { loopCycleIndex = 1 };
            engine.ghostStates[1] = state;
            HideWatched(engine, 1, trajs, GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail,
                1450, 1100, 1050, 1100, 1, protectedCycle: 1, state);
            Assert.True(engine.IsUnitLineEndHeld(1));

            // The next cycle, before member 1's window: not the end, and the old hold is gone.
            transcript.Clear();
            HideWatched(engine, 1, trajs, GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow,
                1610, 1010, 1050, 1100, 2, protectedCycle: -1, state);
            Assert.False(engine.IsUnitLineEndHeld(1));
            Assert.DoesNotContain(transcript, l => l.StartsWith("EVT "));
            Assert.True(engine.ghostStates.ContainsKey(1));
        }

        [Fact]
        public void DescribeUnitMemberHide_PicksLandedThenHandoffThenOutsideWindow()
        {
            Assert.Equal("out", GhostPlaybackEngine.DescribeUnitMemberHide(false, false, "landed", "handoff", "out"));
            // The landed flag is only meaningful together with the handoff flag.
            Assert.Equal("out", GhostPlaybackEngine.DescribeUnitMemberHide(false, true, "landed", "handoff", "out"));
            Assert.Equal("handoff", GhostPlaybackEngine.DescribeUnitMemberHide(true, false, "landed", "handoff", "out"));
            Assert.Equal("landed", GhostPlaybackEngine.DescribeUnitMemberHide(true, true, "landed", "handoff", "out"));
        }

        [UnityEntryFact]
        public void BeforeActivation_HidesBelowThePayloadStart_AndPassesAtIt()
        {
            var engine = NewEngine(Set(SpanUnit()));
            var traj = SpanTrajs()[2];

            Assert.True(engine.TryHideUnitMemberBeforeActivation(
                2, traj, Flags("a2", 1100), Ctx(1320, 1f), SpanUnit(), "unit-0", 1020, null, false));
            Assert.Contains(transcript, l => l.Contains("below member activation UT=1040.00"));
            Assert.Equal(1, SkipCount(engine, "frameSkipMissionLoopUnitInactive"));

            transcript.Clear();
            Assert.False(engine.TryHideUnitMemberBeforeActivation(
                2, traj, Flags("a2", 1100), Ctx(1340, 1f), SpanUnit(), "unit-0", 1040, null, false));
            Assert.Empty(transcript);
        }

        [UnityEntryFact]
        public void SelfOverlap_ZeroDurationMember_DestroysAndKeepsTheCallerState()
        {
            var engine = NewEngine(Set(OverlapUnit()));
            var state = new GhostPlaybackState { loopCycleIndex = 2 };
            engine.ghostStates[1] = state;
            var trajs = new List<IPlaybackTrajectory> { Traj("b0", 1000, 1300), Traj("b1", 1000, 1300) };
            bool active = true;

            engine.UpdateUnitMemberSelfOverlap(
                1, trajs[1], Flags("b1", 1300), Ctx(1250, 1f), trajs, OverlapUnit(), "unit-0", 300, 1100, 1100,
                suppressGhosts: false, suppressVisualFx: true, ref state, ref active);

            Assert.Contains(transcript, l => l.Contains("reason=unit-overlap-member-zero-duration"));
            Assert.Contains(transcript, l => l.Contains("destroyed (unit overlap member zero duration)"));
            Assert.Equal(1, SkipCount(engine, "frameSkipMissionLoopUnitInactive"));
            Assert.True(active);
            Assert.NotNull(state);
        }
    }
}
