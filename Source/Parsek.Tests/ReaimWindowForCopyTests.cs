using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The re-aim window every reader draws is the drawn copy's (todo REAIM-WINDOW-PICK-IGNORES-EARLY-LAUNCH,
    /// plan-reaim-departure-restitch.md step P1): <see cref="GhostPlaybackLogic.ResolveReaimWindow"/> against
    /// the span clock at the instants either side of an early launch, at the nominal start and before the
    /// anchor, through the map reader and the flight host's copy pick, and over every committed re-aim unit.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimWindowForCopyTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string MemberId = "reaim-copy-member";
        private const double WindowSma = 1.0e10;
        private readonly List<string> logLines = new List<string>();

        public ReaimWindowForCopyTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            GhostPlaybackLogic.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ReaimPlaybackResolver.Shared.ResetForTesting();
        }

        public void Dispose()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            GhostPlaybackLogic.ResetForTesting();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // Launch body day 700. Copy N launches ((anchor + N * cadence) mod 700) early.
        // Roomy: cadence 2000 over a span of 1000, so the early launch fits the idle tail and the clock's one
        // output flips to it: anchor 1550 -> advances 150, 50, 650 (5550 mod 700), so copy 2 launches at 4900.
        // Tight: cadence 1000 = span, no idle tail, so copy N stays the primary and copy N+1 is the second
        // ghost (the fixture of BoundaryOverlapClockTests): anchor 300 -> copy 1 launches 600 early, at 700.
        private static GhostPlaybackLogic.LoopUnit Unit(double cadence, double anchor, bool launchHold = true)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit eeloo = Eeloo.Value;
            return new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, 0, 1000, cadence, anchor, cadence, null, null, eeloo.Plan, eeloo.Schedule,
                launchBodyRotationPeriodSeconds: launchHold ? 700 : double.NaN,
                launchHoldEngaged: launchHold, recordedSoiExitUT: launchHold ? 650 : double.NaN);
        }

        private static readonly Lazy<OrbitArrivalTurnFixtureTests.LoadedUnit> Eeloo =
            new Lazy<OrbitArrivalTurnFixtureTests.LoadedUnit>(
                () => OrbitArrivalTurnFixtureTests.BuildUnit("eeloo-orbit-recorded"));

        private static List<OrbitSegment> Recorded => Eeloo.Value.Committed[Eeloo.Value.TransferMemberIndex].OrbitSegments;

        private static GhostPlaybackLogic.LoopUnitSet SetOf(GhostPlaybackLogic.LoopUnit unit)
            => new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));

        private static void FakeWindows()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> segs, ReaimMissionPlan plan,
                    ReaimWindowPlanner.ReaimWindowSchedule schedule, long window, out double shift) =>
                {
                    shift = 0.0;
                    return new List<OrbitSegment>
                    {
                        new OrbitSegment { bodyName = "Sun", startUT = 650, endUT = 900, semiMajorAxis = WindowSma + window },
                    };
                };
        }

        // The window the map reader draws, read off the segments (not only the reported index).
        private static long MapWindow(
            GhostPlaybackLogic.LoopUnit unit, double ut, long copyCycle = GhostPlaybackLogic.PrimaryCopyCycle)
        {
            List<OrbitSegment> recorded = Recorded;
            List<OrbitSegment> drawn = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                0, MemberId, recorded, ut, SetOf(unit), out long reported, copyCycle);
            long window = ReferenceEquals(drawn, recorded) ? -1 : (long)(drawn[0].semiMajorAxis - WindowSma);
            Assert.Equal(window, reported);
            return window;
        }

        [Theory]
        // Roomy: copy 2 launches at 4900 for a nominal start of 5550.
        [InlineData(2000, 1550, 4899.999, 1)]
        [InlineData(2000, 1550, 4900.001, 2)]
        [InlineData(2000, 1550, 5200, 2)]
        [InlineData(2000, 1550, 5549.999, 2)]
        [InlineData(2000, 1550, 5550, 2)]
        [InlineData(2000, 1550, 5550.001, 2)]
        [InlineData(2000, 1550, 6400, 2)]
        // Tight: the primary stays the flight that is still under way until the nominal start.
        [InlineData(1000, 300, 699.999, 0)]
        [InlineData(1000, 300, 700.001, 0)]
        [InlineData(1000, 300, 1299.999, 0)]
        [InlineData(1000, 300, 1300, 1)]
        [InlineData(1000, 300, 1300.001, 1)]
        public void PrimaryCopy_DrawsItsOwnWindow_AcrossTheEarlyLaunchAndTheWrap(
            double cadence, double anchor, double ut, long expected)
        {
            FakeWindows();
            GhostPlaybackLogic.LoopUnit unit = Unit(cadence, anchor);
            Assert.Equal(expected, GhostPlaybackLogic.ResolveReaimWindow(unit, ut));
            Assert.Equal(expected, MapWindow(unit, ut));
        }

        [Fact]
        public void OverlappingCopies_EachAskForTheirOwnWindow()
        {
            FakeWindows();
            GhostPlaybackLogic.LoopUnit unit = Unit(1000, 300);
            foreach (double ut in new[] { 700.001, 1000.0, 1299.999 })
            {
                GhostPlaybackLogic.SpanLoopFrame f = Frame(unit, ut);
                Assert.True(f.HasSecondary, ut.ToString("R", IC));
                Assert.Equal(0, MapWindow(unit, ut));
                Assert.Equal(1, MapWindow(unit, ut, f.SecondaryCycleIndex));
            }
            // The second ghost keeps its window when it becomes the primary.
            Assert.False(Frame(unit, 1300.001).HasSecondary);
            Assert.Equal(1, MapWindow(unit, 1300.001));
            // A copy still falling from the launch before, and the first run's kept fall.
            Assert.Equal(4, MapWindow(unit, 300 + 5 * 1000 + 50, 4));
            Assert.Equal(-1, GhostPlaybackLogic.ResolveReaimWindow(
                unit, 310, GhostPlaybackLogic.FirstRunFallCycleIndex));
        }

        [Fact]
        public void BeforeTheAnchor_TheFirstCopyIsWindowZero_DrawnFromTheRecording()
        {
            FakeWindows();
            GhostPlaybackLogic.LoopUnit unit = Unit(2000, 1500); // copy 0 launches 100 early, at 1400
            Assert.Equal(-1, GhostPlaybackLogic.ResolveReaimWindow(unit, 1399.999));
            Assert.False(Frame(unit, 1399.999).Resolved);
            foreach (double ut in new[] { 1400.001, 1499.999 })
            {
                Assert.Equal(0, GhostPlaybackLogic.ResolveReaimWindow(unit, ut));
                Assert.True(GhostPlaybackLogic.DrawsRecordedLaunchBeforeAnchor(unit, ut));
                Assert.Equal(-1, MapWindow(unit, ut));
            }
            Assert.Equal(0, MapWindow(unit, 1500));
        }

        [Fact]
        public void UnitThatIsNotReaimed_HasNoWindow()
        {
            var unit = new GhostPlaybackLogic.LoopUnit(0, new[] { 0 }, 0, 1000, 2000, 1500);
            Assert.Equal(-1, GhostPlaybackLogic.ResolveReaimWindow(unit, 5000));
            Assert.Equal(-1, GhostPlaybackLogic.ResolveReaimWindow(unit, 5000, 1));
            Assert.False(GhostPlaybackLogic.DrawsRecordedLaunchBeforeAnchor(unit, 1450));
        }

        [Fact]
        public void WithoutALaunchHold_TheWindowIsThePlainCycle()
        {
            GhostPlaybackLogic.LoopUnit unit = Unit(2000, 1500, launchHold: false);
            for (double ut = 1000; ut < 12000; ut += 12.5) // meets every nominal start exactly
                Assert.Equal(Plain(unit, ut), GhostPlaybackLogic.ResolveDrawnReaimWindow(unit, ut));
        }

        [Fact]
        public void FlightCopyPick_GivesEachCopyItsWindow_AndTheSlotsObjectForTheSlotsOwn()
        {
            FakeWindows();
            GhostPlaybackLogic.LoopUnit unit = Unit(1000, 300);
            Recording rec = Eeloo.Value.Committed[Eeloo.Value.TransferMemberIndex];
            const double ut = 1000.0; // copy 0 under way, copy 1 launched 300 s ago
            IPlaybackTrajectory slot = ReaimPlaybackResolver.Shared.ResolveForFrame(
                unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments), rec,
                unit.ReaimPlan.Value, unit.ReaimSchedule.Value,
                GhostPlaybackLogic.ResolveDrawnReaimWindow(unit, ut), out long slotWindow);
            Assert.Equal(0, slotWindow);
            Assert.Equal(WindowSma, slot.OrbitSegments[0].semiMajorAxis);

            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            Assert.Same(slot, ParsekFlightPlaybackHost.SelectReaimCopyTrajectory(unit, 0, slot, ut, 0));
            Assert.DoesNotContain(logLines, l => l.Contains("re-aim copy"));
            IPlaybackTrajectory early = ParsekFlightPlaybackHost.SelectReaimCopyTrajectory(unit, 0, slot, ut, 1);
            Assert.Equal(WindowSma + 1, early.OrbitSegments[0].semiMajorAxis);
            Assert.Same(rec, ReaimedTrajectory.UnwrapRecorded(early));
            Assert.Contains(logLines, l => l.Contains("[Reaim]")
                && l.Contains(" cycle=1 window=1 slotWindow=0 surface=window"));
            Assert.Same(rec, ParsekFlightPlaybackHost.SelectReaimCopyTrajectory(
                unit, 0, slot, ut, GhostPlaybackLogic.FirstRunFallCycleIndex));

            var plain = new GhostPlaybackLogic.LoopUnit(0, new[] { 0 }, 0, 1000, 1000, 300);
            Assert.Same(slot, ParsekFlightPlaybackHost.SelectReaimCopyTrajectory(plain, 0, slot, ut, 1));
        }

        // Every committed re-aim unit, windows 0 to 20: the drawn window is the plain cycle's (what the
        // resolver answered before) everywhere but between a copy's early launch and its nominal start,
        // where it is the next one. There the copy is still inside the launch body's SOI, on segments that are
        // the same in every window, so no picture moves. early: the longest such stretch; short: the least
        // recorded time left to the SOI exit in it; seconds: instants with a second ghost.
        [Fact]
        public void EveryCommittedReaimUnit_DiffersFromThePlainCycleOnlyInTheEarlyLaunch_ShortOfTheSoiExit()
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
                    var mission = new Mission("m-" + tree.Id, tree.Id, fx)
                    { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0 };
                    if (!MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0,
                            new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose,
                            false, out GhostPlaybackLogic.LoopUnit unit) || !unit.IsReaim)
                        continue;
                    if (unit.MoonLaunch != null)
                        continue; // its launches are not on even steps: ReaimMoonLaunchLoopTests reads them
                    Sweep(fx, unit, committed, rows);
                }
            }
            Assert.Equal(new[]
            {
                "dres-orbit-recorded early=21135 short=33527 seconds=0",
                "duna-park-recorded early=20969 short=270098 seconds=0",
                "eeloo-orbit-recorded early=20590 short=17134 seconds=0",
                "eve-gilly-recorded early=21401 short=88558 seconds=0",
                "eve-orbit-recorded early=21401 short=88558 seconds=0",
            }.Concat(new[] { "bop", "laythe-bop", "laythe", "orbit", "pol", "tour", "tylo", "vall" }
                .Select(m => "jool-" + m + "-recorded early=21181 short=18354 seconds=0")), rows);
        }

        private static void Sweep(
            string fx, GhostPlaybackLogic.LoopUnit unit, List<Recording> committed, List<string> rows)
        {
            double longest = 0.0, shortOfExit = double.PositiveInfinity;
            int seconds = 0;
            for (long k = 0; k <= 20; k++)
            {
                double start = unit.PhaseAnchorUT + k * unit.CadenceSeconds;
                double advance = k == 0
                    ? unit.PhaseAnchorUT - GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(unit)
                    : unit.LaunchHoldEngaged ? Advance(unit, k) : 0.0;
                string tag = fx + " k=" + k.ToString(IC);
                foreach (double ut in new[]
                {
                    start - advance - 1.0, start, start + 0.01, start + 5000.0, start + 0.37 * unit.CadenceSeconds,
                    start + 0.89 * unit.CadenceSeconds,
                })
                {
                    if (unit.LaunchHoldEngaged && ut == start)
                        continue; // the clock's own answer at the wrap: checked below
                    Assert.True(Plain(unit, ut) == GhostPlaybackLogic.ResolveDrawnReaimWindow(unit, ut),
                        tag + " ut=" + ut.ToString("R", IC));
                }
                if (!(advance > 1.0))
                    continue;
                Assert.Equal(k, GhostPlaybackLogic.ResolveReaimWindow(unit, start));
                longest = Math.Max(longest, advance);
                foreach (double ut in new[] { start - advance + 0.01, start - 0.5 * advance, start - 0.01 })
                {
                    Assert.Equal(k, GhostPlaybackLogic.ResolveReaimWindow(unit, ut));
                    Assert.Equal(k == 0 ? -1 : k, GhostPlaybackLogic.ResolveDrawnReaimWindow(unit, ut));
                    Assert.Equal(k - 1, Plain(unit, ut)); // the pick before the fix
                    GhostPlaybackLogic.SpanLoopFrame f = Frame(unit, ut);
                    if (f.HasSecondary)
                        seconds++;
                    shortOfExit = Math.Min(shortOfExit, unit.RecordedSoiExitUT - f.LoopUT);
                }
            }
            if (!(longest > 0.0))
                return;
            rows.Add(string.Format(IC, "{0} early={1:F0} short={2:F0} seconds={3}", fx, longest, shortOfExit, seconds));

            // Whatever the transfer, windows carry the same segments short of the SOI exit.
            ReaimMissionPlan plan = unit.ReaimPlan.Value;
            List<OrbitSegment> recorded = committed[unit.TransferMemberIndex].OrbitSegments;
            List<OrbitSegment> Window(double sma, double turn) => ReaimSegmentAssembler.ReplaceHeliocentricLeg(
                recorded, new OrbitSegment { semiMajorAxis = sma }, plan.CommonAncestor,
                plan.RecordedDepartureUT, plan.RecordedArrivalUT, double.NaN, double.NaN,
                parkDeltaLonDeg: turn, captureRetimeShiftSeconds: -turn, targetBody: plan.TargetBody,
                arrivalRestitchRotationDeg: turn);
            List<OrbitSegment> one = Window(1.0e10, 0.0), other = Window(2.0e10, 33.0);
            Assert.NotEqual(one, other);
            double limit = unit.RecordedSoiExitUT - shortOfExit;
            List<OrbitSegment> Launch(List<OrbitSegment> l) => l.Where(s => s.startUT <= limit).ToList();
            Assert.NotEmpty(Launch(one));
            Assert.Equal(Launch(one), Launch(other));
        }

        // Why the first copy keeps the recording before the anchor: on the four one-recording missions a
        // window's flight trajectory starts at the first recorded orbit, 150 to 200 s after liftoff.
        [Theory]
        [InlineData("dres-orbit-recorded", 198.5)]
        [InlineData("eeloo-orbit-recorded", 198.6)]
        [InlineData("eve-orbit-recorded", 152.6)]
        [InlineData("jool-orbit-recorded", 198.5)]
        public void AWindowsFlightTrajectory_HasNoClimbFromThePad(string fixture, double firstOrbitSeconds)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            Recording rec = u.Committed[u.TransferMemberIndex];
            Assert.Equal(u.Unit.SpanStartUT, rec.StartUT, 3);
            var window = new ReaimedTrajectory(rec, rec.OrbitSegments);
            Assert.Equal(firstOrbitSeconds, window.StartUT - rec.StartUT, 1);
            Assert.Empty(window.TrackSections);
            // Copy 1, 60 s after its liftoff: its window has nothing recorded there.
            double ut = u.Unit.PhaseAnchorUT + u.Unit.CadenceSeconds - Advance(u.Unit, 1) + 60.0;
            Assert.Equal(1, GhostPlaybackLogic.ResolveReaimWindow(u.Unit, ut));
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(u.Unit, ut, out double loopUT, out long _));
            Assert.InRange(loopUT, rec.StartUT + 59.9, window.StartUT - 60.0);
        }

        // A reader that takes a re-aimed surface names the window through the helper; the resolver itself
        // never sees a UT.
        [Fact]
        public void EveryReaderOfAReaimedSurface_NamesTheWindowThroughTheHelper_SourceGate()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
            var call = new Regex(@"\.(?:ResolveForFrame|TryResolveWindowSegments|ResolvePieceForFrame|TryResolvePieceWindowSegments)\(");
            var callers = new List<string>();
            foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(root.Length + 1).Replace('\\', '/');
                if (rel.StartsWith("InGameTests/") || rel.StartsWith("obj/") || rel.StartsWith("bin/"))
                    continue;
                string text = Regex.Replace(SourceTextCache.ReadAllText(path), @"//[^\n]*", "");
                if (rel.StartsWith("Reaim/ReaimPlaybackResolver"))
                    Assert.DoesNotMatch(@"TryComputeSpanLoopUT|ComputeSpanLoopFrame|TryComputeUnitLoopUT|GetUniversalTime", text);
                else if (call.IsMatch(text))
                {
                    callers.Add(rel);
                    Assert.Contains("ResolveDrawnReaimWindow(", text);
                }
            }
            callers.Sort(StringComparer.Ordinal);
            Assert.Equal(new[]
                { "Controllers/ParsekFlightPlaybackHost.cs", "Ghost/GhostMapPresence.OrbitLines.cs" }, callers);
        }

        // The window pick before the fix: the plain cycle, with no launch hold.
        private static long Plain(in GhostPlaybackLogic.LoopUnit unit, double ut)
            => ReaimResolverClockTestExtensions.PlainWindow(
                unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds, ut);

        private static double Advance(in GhostPlaybackLogic.LoopUnit unit, long k)
            => GhostPlaybackLogic.ComputeBoundaryOverlapAdvanceSeconds(
                unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds, k,
                unit.LaunchBodyRotationPeriodSeconds, unit.LoiterCuts, unit.ArrivalHoldSeconds,
                unit.ArrivalAlignPeriodSeconds, unit.ArrivalHoldAtUT, unit.ArrivalJointSecondaryPeriodSeconds,
                unit.ArrivalJointSecondaryToleranceSeconds, unit.ArrivalJointMaxWholeHoldPeriods, unit.ArrivalTurnSource);

        private static GhostPlaybackLogic.SpanLoopFrame Frame(in GhostPlaybackLogic.LoopUnit unit, double ut)
            => GhostPlaybackLogic.ComputeSpanLoopFrame(
                ut, unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds,
                unit.RelaunchSchedule, unit.LoiterCuts,
                unit.ArrivalHoldSeconds, unit.ArrivalHoldAtUT, unit.ArrivalAlignPeriodSeconds,
                unit.LaunchBodyRotationPeriodSeconds, unit.LaunchHoldEngaged, unit.RecordedSoiExitUT,
                unit.ArrivalJointSecondaryPeriodSeconds, unit.ArrivalJointSecondaryToleranceSeconds,
                unit.ArrivalJointMaxWholeHoldPeriods, unit.ArrivalTurnSource);
    }
}
