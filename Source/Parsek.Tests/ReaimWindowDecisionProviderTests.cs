using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The on-demand per-window re-aim answer (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE): a reader
    /// that never drew a window (the route delivery clock, a scene that draws nothing, an evicted
    /// window) builds the SAME resolver entry the renderer draws, so the S4 site-align offset is the
    /// same cold, warm, after a loop-unit rebuild and after eviction; a first build inside a hidden
    /// walk still prints its lines once; a failed build is not memoized. The production window build
    /// is Unity-bound, so every cell runs the resolver's synthetic-builder seam. Touches
    /// ReaimPlaybackResolver.Shared and ParsekLog, so Sequential.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimWindowDecisionProviderTests : IDisposable
    {
        // The RouteDescentDeliveryClockTests timing (cycle 0, anchor 0): shifted conic end 200, deorbit
        // 1200, Trot 300, so with no offset the trigger is live 300 and the recorded dock 1250 renders
        // at live 350. A 90 deg S4 rotation adds a quarter day (75 s): trigger 375, dock at live 425.
        private const double RecDeorbit = 1200.0;
        private const double DescentEnd = 1300.0;
        private const double DockUT = 1250.0;
        private const double CaptureShift = -1000.0;
        private const double Trot = 300.0;
        private const double Tpark = 80.0;
        private const double SpanStart = 0.0;
        private const double SpanEnd = 2000.0;
        private const double Cadence = 4000.0;
        private const string XferId = "xfer-cold-cache-test";
        private const double RotationDeg = 90.0;

        private readonly List<string> logLines = new List<string>();
        private int buildCount;
        private Func<long, double> rotationForWindow = w => RotationDeg;
        private bool throwOnBuild;
        private string buildLogLine;

        public ReaimWindowDecisionProviderTests()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = Build;
            ReaimPlaybackResolver.Shared.RestitchRotationOverrideForTesting = (id, w) => rotationForWindow(w);
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = null;
            ReaimPlaybackResolver.Shared.RestitchRotationOverrideForTesting = null;
            ParsekLog.ResetTestOverrides();
        }

        private List<OrbitSegment> Build(
            string memberId, IReadOnlyList<OrbitSegment> memberSegments, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, long window, out double captureShiftSeconds)
        {
            buildCount++;
            captureShiftSeconds = CaptureShift;
            if (buildLogLine != null)
                ParsekLog.Verbose("ReaimPlayback", buildLogLine + " window=" + window);
            if (throwOnBuild)
                throw new InvalidOperationException("bodies not ready");
            return new List<OrbitSegment>
            {
                new OrbitSegment
                {
                    startUT = 100.0, endUT = 1100.0, bodyName = "Sun", semiMajorAxis = 1.0e10 + window,
                },
            };
        }

        private static ReaimMissionPlan Plan() => new ReaimMissionPlan
        {
            Supported = true,
            LaunchBody = "Kerbin",
            TargetBody = "Duna",
            CommonAncestor = "Sun",
            RecordedDepartureUT = 100.0,
            RecordedArrivalUT = 1100.0,
            RecordedTransferTofSeconds = 1000.0,
            ArrivalRestitchEligible = true,
        };

        private static ReaimWindowPlanner.ReaimWindowSchedule Schedule(double tof = 1000.0) =>
            new ReaimWindowPlanner.ReaimWindowSchedule
            {
                Valid = true,
                FirstDepartureUT = 100.0,
                SynodicPeriodSeconds = Cadence,
                TofSeconds = tof,
                PhaseAnchorUT = 0.0,
                CadenceSeconds = Cadence,
                Prograde = true,
            };

        private static List<OrbitSegment> MemberSegments(double sma = 1.5e10) => new List<OrbitSegment>
        {
            new OrbitSegment { startUT = 0.0, endUT = 100.0, bodyName = "Kerbin", semiMajorAxis = 7.0e5 },
            new OrbitSegment { startUT = 100.0, endUT = 1100.0, bodyName = "Sun", semiMajorAxis = sma },
            new OrbitSegment { startUT = 1100.0, endUT = 1200.0, bodyName = "Duna", semiMajorAxis = 4.0e5 },
        };

        // A descent-trigger unit whose transfer member is XferId. withSegments=false is the shape every
        // unit had before the fix: the offset can only read an already-drawn cache entry.
        private static GhostPlaybackLogic.LoopUnit DescentUnit(
            bool withSegments = true, List<OrbitSegment> segments = null,
            ReaimWindowPlanner.ReaimWindowSchedule? schedule = null,
            IReadOnlyDictionary<string, ReaimMemberKey> reaimMemberKeys = null)
        {
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 1, memberIndices: new[] { 0, 1 },
                spanStartUT: SpanStart, spanEndUT: SpanEnd, cadenceSeconds: Cadence, phaseAnchorUT: 0.0,
                overlapCadenceSeconds: Cadence, memberWindows: null, relaunchSchedule: null,
                reaimPlan: Plan(), reaimSchedule: schedule ?? Schedule(),
                loiterCuts: null, arrivalHoldSeconds: 0.0, arrivalHoldAtUT: double.NaN,
                arrivalAlignPeriodSeconds: double.NaN, arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: double.NaN, launchHoldEngaged: false,
                recordedSoiExitUT: double.NaN,
                descentMemberIndices: new[] { 0 }, recordedDeorbitUT: RecDeorbit,
                descentEndUT: DescentEnd, destinationBodyRotationPeriodSeconds: Trot,
                loiterPeriodSeconds: Tpark, captureShiftSeconds: CaptureShift,
                transferMemberIndex: 1,
                transferMemberRecordingId: XferId,
                transferMemberSegments: withSegments ? (segments ?? MemberSegments()) : null,
                reaimMemberKeys: reaimMemberKeys);
        }

        private static ReaimMemberKey XferKey(
            List<OrbitSegment> segments = null, ReaimWindowPlanner.ReaimWindowSchedule? schedule = null)
            => ReaimMemberKey.Compute(XferId, segments ?? MemberSegments(), Plan(), schedule ?? Schedule());

        // A read with no loop unit: the token is computed from the inputs, as a unit build does.
        private static bool Decide(
            List<OrbitSegment> segments, ReaimMissionPlan plan, long window,
            out ReaimPlaybackResolver.WindowDecision decision)
            => ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                ReaimMemberKey.Compute(XferId, segments, plan, Schedule()), segments, plan, Schedule(),
                window, out decision);

        // The renderer's read: the drawn path resolves the window at a live UT inside cycle 0.
        private bool DrawWindowZero()
        {
            return ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                XferId, MemberSegments(), Plan(), Schedule(),
                0.0, SpanStart, SpanEnd, Cadence, 50.0, out _, out long w) && w == 0;
        }

        private static double Offset(GhostPlaybackLogic.LoopUnit unit, long cycle = 0)
            => GhostPlaybackLogic.ResolveDescentSiteAlignOffsetSeconds(unit, cycle);

        private const double QuarterDay = Trot / 4.0;

        // ------------------------------------------------------------------
        // The cold read
        // ------------------------------------------------------------------

        // catches: the cold read the todo describes. Before the fix the offset read only the render
        // cache (the read-only accessor below, still the only path for a unit without segments), so a
        // window no scene drew gave 0; now it builds the entry and gives the exact offset.
        [Fact]
        public void ColdRead_WasZero_IsNowTheExactOffset()
        {
            Assert.False(ReaimPlaybackResolver.Shared.TryGetArrivalRestitchRotationDeg(XferKey(), 0, out _));
            Assert.Equal(0.0, Offset(DescentUnit(withSegments: false)), 9);

            Assert.Equal(QuarterDay, Offset(DescentUnit()), 9);
            Assert.Equal(1, buildCount);
        }

        // catches: two answers for one window (cold, warm, after a loop-unit rebuild, and the drawn
        // path) or a rebuild of an entry within the session.
        [Fact]
        public void ColdWarmRebuiltAndDrawn_AllReadOneEntry()
        {
            double cold = Offset(DescentUnit());
            double warm = Offset(DescentUnit());
            ReaimPlaybackResolver.Shared.OnLoopUnitsRebuilt();
            double afterRebuild = Offset(DescentUnit());
            Assert.True(DrawWindowZero());
            Assert.Equal(QuarterDay, cold, 9);
            Assert.Equal(cold, warm);
            Assert.Equal(cold, afterRebuild);
            Assert.Equal(1, buildCount);

            // The drawn path first, then the clock: still one build.
            ReaimPlaybackResolver.Shared.ResetForTesting();
            buildCount = 0;
            Assert.True(DrawWindowZero());
            Assert.Equal(cold, Offset(DescentUnit()));
            Assert.Equal(1, buildCount);
        }

        // catches: an entry keyed by member and window only, which would hand a route's own unit
        // (another schedule) or an edited recording the other unit's window.
        [Fact]
        public void PlanDigest_SeparatesAnotherScheduleAndAnEditedRecording()
        {
            Offset(DescentUnit());
            Assert.Equal(1, buildCount);
            Offset(DescentUnit(schedule: Schedule(tof: 1001.0)));
            Assert.Equal(2, buildCount);
            Offset(DescentUnit(segments: MemberSegments(sma: 1.6e10)));
            Assert.Equal(3, buildCount);
            // An equal copy of the original inputs (a new list instance) reads the first entry.
            Offset(DescentUnit(segments: MemberSegments()));
            Assert.Equal(3, buildCount);
        }

        // catches: the +-1 band that evicted every window but the drawn one, and an unbounded cache.
        [Fact]
        public void Eviction_IsLruPerMember_AndAnEvictedWindowReadsTheSameAnswer()
        {
            rotationForWindow = w => 10.0 * w;
            var unit = DescentUnit();
            double first = Offset(unit, 1);
            for (long w = 2; w <= ReaimPlaybackResolver.MaxWindowsPerMember + 1; w++)
                Offset(unit, w);
            Assert.Equal(ReaimPlaybackResolver.MaxWindowsPerMember, ReaimPlaybackResolver.Shared.CachedWindowCount);
            int builds = buildCount;
            // Window 1 was the least recently used: evicted, rebuilt on demand, same answer.
            Assert.Equal(first, Offset(unit, 1));
            Assert.Equal(builds + 1, buildCount);
            Assert.Equal(ArrivalRestitch.SiteAlignOffsetSeconds(10.0, Trot), first, 9);
        }

        // ------------------------------------------------------------------
        // The per-member token: computed once per unit build, never per read
        // ------------------------------------------------------------------

        // The committed list a builder sees: member 0 is a Duna lander (no heliocentric leg, so
        // ineligible), member 1 the transfer.
        private static List<Recording> Committed(List<OrbitSegment> transferSegments)
        {
            return new List<Recording>
            {
                new Recording
                {
                    RecordingId = "lander-cold-cache-test",
                    OrbitSegments = new List<OrbitSegment>
                    {
                        new OrbitSegment { startUT = 1200.0, endUT = 1300.0, bodyName = "Duna" },
                    },
                },
                new Recording { RecordingId = XferId, OrbitSegments = transferSegments },
            };
        }

        private static GhostPlaybackLogic.LoopUnit BuiltUnit(List<Recording> committed)
        {
            Dictionary<string, ReaimMemberKey> keys = MissionLoopUnitBuilder.BuildReaimMemberKeys(
                committed, new[] { 0, 1 }, Plan(), Schedule());
            return DescentUnit(segments: committed[1].OrbitSegments, reaimMemberKeys: keys);
        }

        // catches: a digest (about 170 bytes per segment hashed, plus the eligibility walk) paid on
        // every read: the span clock alone reads the offset about fifteen times per member per frame,
        // and the flight substitution, the map and the route clock read the same window again.
        [Fact]
        public void Digest_IsComputedOncePerEligibleMemberPerBuild_NotPerRead()
        {
            List<Recording> committed = Committed(MemberSegments());
            long before = ReaimWindowDigest.ComputeCountForTesting;
            GhostPlaybackLogic.LoopUnit unit = BuiltUnit(committed);
            Assert.Equal(1, ReaimWindowDigest.ComputeCountForTesting - before); // the lander is not hashed
            Assert.True(unit.HasReaimMemberKey(XferId));
            Assert.True(unit.HasReaimMemberKey("lander-cold-cache-test"));
            Assert.False(unit.ResolveReaimMemberKey("lander-cold-cache-test", null).Eligible);

            long afterBuild = ReaimWindowDigest.ComputeCountForTesting;
            ReaimMemberKey key = unit.ResolveReaimMemberKey(XferId, committed[1].OrbitSegments);
            for (int i = 0; i < 50; i++)
            {
                Assert.Equal(QuarterDay, Offset(unit), 9);
                Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                    unit.ResolveReaimMemberKey(XferId, committed[1].OrbitSegments),
                    committed[1].OrbitSegments, Plan(), Schedule(),
                    0.0, SpanStart, SpanEnd, Cadence, 50.0, out _, out long w));
                Assert.Equal(0, w);
                RouteLoopUT(unit, 150.0 + i);
                Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowRetimedArrivalUT(key, 0, out _, out _));
            }
            Assert.Equal(afterBuild, ReaimWindowDigest.ComputeCountForTesting);
            Assert.Equal(1, buildCount);

            // A rebuild over an edited recording computes a new token (one digest again), and its key
            // reaches a new entry.
            List<Recording> edited = Committed(MemberSegments(sma: 1.6e10));
            GhostPlaybackLogic.LoopUnit rebuilt = BuiltUnit(edited);
            Assert.Equal(afterBuild + 1, ReaimWindowDigest.ComputeCountForTesting);
            ReaimMemberKey editedKey = rebuilt.ResolveReaimMemberKey(XferId, edited[1].OrbitSegments);
            Assert.NotEqual(key.Digest, editedKey.Digest);
            Assert.Equal(QuarterDay, Offset(rebuilt), 9);
            Assert.Equal(2, buildCount);
            Assert.Equal(afterBuild + 1, ReaimWindowDigest.ComputeCountForTesting);
        }

        // catches: the read-only lookup (the render manifest's re-timed arrival) answering with
        // whichever unit read the member last, when two units (the flight render's and a route's own,
        // with another schedule) share one member id.
        [Fact]
        public void TwoUnitsSharingAMember_EachReadTheirOwnEntry_InAnyOrder()
        {
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> segs, ReaimMissionPlan p,
                 ReaimWindowPlanner.ReaimWindowSchedule sc, long w, out double shift) =>
                {
                    buildCount++;
                    shift = -sc.TofSeconds;
                    return new List<OrbitSegment> { new OrbitSegment { startUT = 100.0, endUT = 1100.0, bodyName = "Sun" } };
                };
            ReaimWindowPlanner.ReaimWindowSchedule scheduleB = Schedule(tof: 1001.0);
            GhostPlaybackLogic.LoopUnit unitA = DescentUnit();
            GhostPlaybackLogic.LoopUnit unitB = DescentUnit(schedule: scheduleB);
            ReaimMemberKey keyA = unitA.ResolveReaimMemberKey(XferId, MemberSegments());
            ReaimMemberKey keyB = unitB.ResolveReaimMemberKey(XferId, MemberSegments());
            Assert.NotEqual(keyA.Digest, keyB.Digest);

            Offset(unitA);
            Offset(unitB);
            Assert.Equal(2, buildCount);
            for (int order = 0; order < 2; order++)
            {
                Offset(order == 0 ? unitB : unitA); // the last reader differs per pass
                Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowRetimedArrivalUT(keyA, 0, out _, out double shiftA));
                Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowRetimedArrivalUT(keyB, 0, out _, out double shiftB));
                Assert.Equal(-1000.0, shiftA);
                Assert.Equal(-1001.0, shiftB);
            }
        }

        // catches: the previous save's cached windows, failed builds or held-back lines surviving a
        // Cold load (the held lines would print in the next save's log as if they were its own).
        [Fact]
        public void ResetForColdLoad_DropsWindowsFailuresAndHeldLines()
        {
            buildLogLine = "fake-window-decision-line";
            using (ParsekLog.SuppressScope())
                Offset(DescentUnit());
            throwOnBuild = true;
            using (ParsekLog.SuppressScope())
                Offset(DescentUnit(), 1);
            Assert.Equal(1, ReaimPlaybackResolver.Shared.CachedWindowCount);
            Assert.Equal(1, ReaimPlaybackResolver.Shared.FailedBuildCount);
            Assert.Equal(3, ReaimPlaybackResolver.Shared.PendingLogLineCount);

            ReaimPlaybackResolver.Shared.ResetForColdLoad("save-file");

            Assert.Equal(0, ReaimPlaybackResolver.Shared.CachedWindowCount);
            Assert.Equal(0, ReaimPlaybackResolver.Shared.FailedBuildCount);
            Assert.Equal(0, ReaimPlaybackResolver.Shared.PendingLogLineCount);
            Assert.Contains(logLines, l => l.Contains("[ReaimPlayback]")
                && l.Contains("cold load (save-file): dropped 1 cached window(s), 1 failed build(s) and 3 held-back log line(s)"));
            Assert.DoesNotContain(logLines, l => l.Contains("fake-window-decision-line"));
            Assert.DoesNotContain(logLines, l => l.Contains("reaim window build failed"));
        }

        // ------------------------------------------------------------------
        // Logging
        // ------------------------------------------------------------------

        // catches: a first build inside the clock's suppressed inverse search losing its lines
        // (the entry is memoized, so they would never print).
        [Fact]
        public void BuildInsideASuppressScope_PrintsItsLinesOnce_AtTheNextVisibleRead()
        {
            buildLogLine = "fake-window-decision-line";
            using (ParsekLog.SuppressScope())
                Assert.Equal(QuarterDay, Offset(DescentUnit()), 9);
            Assert.DoesNotContain(logLines, l => l.Contains("fake-window-decision-line"));

            Offset(DescentUnit());
            Assert.Single(logLines, l => l.Contains("[ReaimPlayback]") && l.Contains("fake-window-decision-line window=0"));
            Offset(DescentUnit());
            Assert.True(DrawWindowZero());
            Assert.Single(logLines, l => l.Contains("fake-window-decision-line"));
            Assert.Equal(1, buildCount);
        }

        // catches: a visible first build printing twice (once now, once replayed).
        [Fact]
        public void VisibleBuild_PrintsItsLinesOnce()
        {
            buildLogLine = "fake-window-decision-line";
            Offset(DescentUnit());
            Offset(DescentUnit());
            Assert.Single(logLines, l => l.Contains("fake-window-decision-line"));
        }

        // ------------------------------------------------------------------
        // A failed build
        // ------------------------------------------------------------------

        // catches: a thrown build retried on every read (fifteen span clock reads per member per
        // frame would re-run the Lambert solve each time), or a Warn per read.
        [Fact]
        public void ThrowingBuild_IsMemoizedAsNoAnswer_AndWarnsOnce_UntilANewDigest()
        {
            throwOnBuild = true;
            Assert.Equal(0.0, Offset(DescentUnit()), 9);
            Assert.Equal(0.0, Offset(DescentUnit()), 9);
            Assert.False(Decide(MemberSegments(), Plan(), 0, out _));
            Assert.Equal(1, buildCount);
            Assert.Equal(0, ReaimPlaybackResolver.Shared.CachedWindowCount);
            Assert.Equal(1, ReaimPlaybackResolver.Shared.FailedBuildCount);
            Assert.Single(logLines, l => l.Contains("[WARN][ReaimPlayback]")
                && l.Contains("reaim window build failed: member=" + XferId + " window=0")
                && l.Contains("InvalidOperationException: bodies not ready")
                && l.Contains("for the session"));

            // The builder recovers, but the negative entry still answers for these inputs.
            throwOnBuild = false;
            Assert.Equal(0.0, Offset(DescentUnit()), 9);
            Assert.Equal(1, buildCount);

            // Another window, or the same window under a new digest, builds.
            Assert.Equal(ArrivalRestitch.SiteAlignOffsetSeconds(RotationDeg, Trot), Offset(DescentUnit(), 1), 9);
            Assert.Equal(2, buildCount);
            Assert.Equal(QuarterDay, Offset(DescentUnit(segments: MemberSegments(sma: 1.6e10))), 9);
            Assert.Equal(3, buildCount);

            // A cold load forgets the failure: the original inputs build again.
            ReaimPlaybackResolver.Shared.ResetForColdLoad("test");
            Assert.Equal(0, ReaimPlaybackResolver.Shared.FailedBuildCount);
            Assert.Equal(QuarterDay, Offset(DescentUnit()), 9);
            Assert.Equal(4, buildCount);
        }

        // catches: the failure Warn swallowed by the suppress scope it happened in.
        [Fact]
        public void ThrowingBuildInsideASuppressScope_WarnsOnceAtTheNextVisibleRead()
        {
            throwOnBuild = true;
            using (ParsekLog.SuppressScope())
                Offset(DescentUnit());
            Assert.DoesNotContain(logLines, l => l.Contains("reaim window build failed"));
            Offset(DescentUnit());
            Assert.Single(logLines, l => l.Contains("[WARN][ReaimPlayback]") && l.Contains("reaim window build failed"));
        }

        // catches: a faithful window answered as re-aimed, or its rotation read through.
        [Fact]
        public void FaithfulWindow_AnswersNotReaimed_AndOffsetZero()
        {
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> s, ReaimMissionPlan p,
                 ReaimWindowPlanner.ReaimWindowSchedule sc, long w, out double shift) =>
                {
                    buildCount++;
                    shift = 0.0;
                    return null;
                };
            Assert.True(Decide(MemberSegments(), Plan(), 0, out var decision));
            Assert.False(decision.Reaimed);
            Assert.Equal(0.0, Offset(DescentUnit()), 9);
            Assert.Equal(1, buildCount);
        }

        // catches: a window built for a member with no heliocentric leg, a negative window, or an
        // unsupported plan (the drawn path never builds those either).
        [Fact]
        public void IneligibleReads_BuildNothing()
        {
            var noHelio = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 0.0, endUT = 2000.0, bodyName = "Kerbin" },
            };
            Assert.False(Decide(noHelio, Plan(), 0, out _));
            Assert.False(Decide(MemberSegments(), Plan(), -1, out _));
            var unsupported = Plan();
            unsupported.Supported = false;
            Assert.False(Decide(MemberSegments(), unsupported, 0, out _));
            Assert.Equal(0, buildCount);
        }

        // ------------------------------------------------------------------
        // The route delivery clock
        // ------------------------------------------------------------------

        private static double RouteLoopUT(GhostPlaybackLogic.LoopUnit unit, double liveUT)
        {
            Assert.True(RouteLoopClock.TryGetRouteLoopState(unit, liveUT, out double loopUT, out _, out _));
            return loopUT;
        }

        // catches: the delivery clock reading another clock than the drawn ghost when the window was
        // never drawn: cargo delivered up to one destination day early or late.
        [Fact]
        public void RouteDeliveryClock_IsTheSameColdAndWarm_AndFollowsTheOffset()
        {
            var unit = DescentUnit();
            var sampleUTs = new[] { 150.0, 250.0, 340.0, 360.0, 380.0, 410.0, 430.0, 900.0 };

            var cold = new List<double>();
            foreach (double ut in sampleUTs)
            {
                ReaimPlaybackResolver.Shared.ResetForTesting();
                cold.Add(RouteLoopUT(unit, ut));
            }

            ReaimPlaybackResolver.Shared.ResetForTesting();
            Assert.True(DrawWindowZero());
            for (int i = 0; i < sampleUTs.Length; i++)
                Assert.Equal(cold[i], RouteLoopUT(unit, sampleUTs[i]));

            // The recorded dock 1250 is reached at live 425 (trigger 300 + a quarter day + 50), not at
            // live 350 where the offset-0 clock of the old cold read put it.
            Assert.True(RouteLoopUT(unit, 424.0) < DockUT);
            Assert.True(RouteLoopUT(unit, 426.0) >= DockUT);
            ReaimPlaybackResolver.Shared.ResetForTesting();
            Assert.True(RouteLoopUT(DescentUnit(withSegments: false), 351.0) >= DockUT);
        }

        // catches: the warp catch-up still refusing a descent-trigger unit, or bisecting to an
        // instant that differs cold and warm.
        [Fact]
        public void DockInstant_DescentTriggerUnit_BisectsToTheSameInstantColdAndWarm()
        {
            var unit = DescentUnit();
            Assert.True(RouteLoopClock.TryGetDockInstant(
                unit, DockUT, 0, 0.0, 1000.0, out double coldUT, out DockInstantMethod method,
                out DockInstantRefusal refusal));
            Assert.Equal(DockInstantMethod.Bisection, method);
            Assert.Equal(DockInstantRefusal.None, refusal);
            Assert.InRange(coldUT, 425.0 - RouteLoopClock.DockInstantToleranceSeconds - 1e-6,
                425.0 + RouteLoopClock.DockInstantToleranceSeconds + 1e-6);

            ReaimPlaybackResolver.Shared.ResetForTesting();
            Assert.True(DrawWindowZero());
            Assert.True(RouteLoopClock.TryGetDockInstant(
                unit, DockUT, 0, 0.0, 1000.0, out double warmUT, out _, out _));
            Assert.Equal(coldUT, warmUT);

            // The bisection's precondition on this unit kind: the dock cycle index never decreases.
            long last = -1;
            for (double ut = -100.0; ut <= 20100.0; ut += 3.7)
            {
                long c = RouteLoopClock.DockCycleIndexAt(unit, DockUT, ut);
                Assert.True(c >= last, $"dock cycle index fell at ut={ut}: {last} -> {c}");
                last = c;
            }
        }
    }
}
