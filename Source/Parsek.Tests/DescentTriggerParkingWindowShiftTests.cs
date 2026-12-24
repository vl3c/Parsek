using System;
using System.Collections.Generic;
using System.IO;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// W1 landings PR A3 (todo REAIM-PARKING-CAPTURE-SHIFT-PER-WINDOW, review R4): on the heliocentric
    /// PARKING path the descent trigger used the capture shift the builder computed once from
    /// geometry (the circular Hohmann time minus the recorded time), while each window's re-aim
    /// answer applies its own shift to the drawn capture conics: newArrival - recordedArrival of
    /// that window's solved transfer, and 0 when the window falls back faithful (a declined park
    /// re-phase, a Lambert miss, clocks that do not coincide). A faithful window therefore drew the
    /// recorded, unshifted arrival while the trigger fired the descent off a conic end about a
    /// month earlier, while the ship was still between the planets. The trigger and the loiter
    /// clamps now read the window's applied shift from the resolver entry that draws it.
    ///
    /// <para>Built on the committed <c>duna-park-recorded</c> fixture through the real builder
    /// (<see cref="OrbitArrivalTurnFixtureTests.BuildUnit"/>); the window answers come from the
    /// resolver's test builder, so a cell chooses whether window N re-aimed and by what shift.</para>
    /// </summary>
    [Collection("Sequential")]
    public class DescentTriggerParkingWindowShiftTests : IDisposable
    {
        private const long Cycle = 1;
        private readonly List<string> logLines = new List<string>();

        public DescentTriggerParkingWindowShiftTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = null;
        }

        public void Dispose()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = null;
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private sealed class Fixture
        {
            internal OrbitArrivalTurnFixtureTests.LoadedUnit U;
            internal GhostPlaybackLogic.LoopUnit Unit => U.Unit;
            internal int DescentMember;
            internal double MemberStart, MemberEnd;
        }

        private static Fixture Load()
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u =
                OrbitArrivalTurnFixtureTests.BuildUnit("duna-park-recorded");
            Assert.True(u.Plan.DepartedFromHeliocentricPark);
            Assert.True(u.Unit.HasDescentTrigger);
            Assert.True(u.Unit.CaptureShiftSeconds < 0.0);
            int d = u.Unit.DescentMemberIndices[0];
            return new Fixture
            {
                U = u,
                DescentMember = d,
                MemberStart = u.Unit.MemberStartUT(d, u.Committed[d].StartUT),
                MemberEnd = u.Unit.MemberEndUT(d, u.Committed[d].EndUT),
            };
        }

        // Every window answers faithful (the resolver's own miss: a null list, shift 0).
        private static List<OrbitSegment> BuildFaithful(
            string memberId, IReadOnlyList<OrbitSegment> memberSegments, ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, long window, out double captureShiftSeconds)
        {
            captureShiftSeconds = 0.0;
            return null;
        }

        // Every window re-aims with the given capture shift.
        private static ReaimPlaybackResolver.WindowSegmentsBuilderForTesting BuildShifted(double shift)
            => (string memberId, IReadOnlyList<OrbitSegment> memberSegments, ReaimMissionPlan plan,
                ReaimWindowPlanner.ReaimWindowSchedule schedule, long window, out double captureShiftSeconds) =>
            {
                captureShiftSeconds = shift;
                return new List<OrbitSegment>(memberSegments ?? new List<OrbitSegment>());
            };

        private static void Timing(GhostPlaybackLogic.LoopUnit unit, long cycle, double shift,
            out double conicEnd, out double entryUT, out double triggerUT)
        {
            DescentTrigger.ComputeDescentTiming(
                cycle, unit.PhaseAnchorUT, unit.CadenceSeconds, unit.SpanStartUT, unit.RecordedDeorbitUT,
                unit.DestinationBodyRotationPeriodSeconds, shift, unit.LoiterCuts,
                out conicEnd, out entryUT, out triggerUT);
        }

        private static DescentTrigger.DescentHeadPhase Phase(Fixture f, double liveUT)
        {
            Assert.True(GhostPlaybackLogic.TryGetDescentUnitRenderPhase(
                f.Unit, f.DescentMember, liveUT, f.MemberStart, f.MemberEnd,
                out DescentTrigger.DescentHeadPhase phase));
            return phase;
        }

        private static long CycleAt(Fixture f, double liveUT)
        {
            Assert.True(GhostPlaybackLogic.TryResolveDescentUnitCycle(
                f.Unit, f.DescentMember, liveUT, f.MemberStart, f.MemberEnd, out long c));
            return c;
        }

        /// <summary>A parking-path window that falls back faithful draws the recorded arrival, so
        /// its descent fires off the unshifted conic: not at the geometric-shift trigger (about
        /// 33 days early, while the faithful ship is between the planets), but at the first
        /// rotation-aligned moment after the recorded deorbit point of that window.</summary>
        [Fact]
        public void FaithfulWindow_FiresTheDescentOffTheUnshiftedConic()
        {
            Fixture f = Load();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = BuildFaithful;
            double buildShift = f.Unit.CaptureShiftSeconds;

            Timing(f.Unit, Cycle, buildShift, out _, out double entryBuild, out double triggerBuild);
            Timing(f.Unit, Cycle, 0.0, out _, out double entryFaithful, out double triggerFaithful);
            Assert.True(entryFaithful - entryBuild > 30.0 * 86400.0);
            Assert.Equal(Cycle, CycleAt(f, triggerBuild + 1.0));
            Assert.Equal(Cycle, CycleAt(f, triggerFaithful + 1.0));

            // At the geometric-shift trigger the faithful ship has not reached Duna's parking
            // orbit: the descent must not play.
            Assert.Equal(DescentTrigger.DescentHeadPhase.Inert, Phase(f, triggerBuild + 1.0));
            // It plays at the trigger of the unshifted conic.
            Assert.Equal(DescentTrigger.DescentHeadPhase.Loiter, Phase(f, triggerFaithful - 1.0));
            Assert.Equal(DescentTrigger.DescentHeadPhase.Descent, Phase(f, triggerFaithful + 1.0));

            // The flight engine's descent member reads the same answer.
            GhostPlaybackLogic.DescentMemberEngineRender early =
                GhostPlaybackLogic.ResolveDescentMemberEngineRender(
                    f.Unit, f.DescentMember, triggerBuild + 1.0, Cycle, f.MemberStart, f.MemberEnd);
            Assert.False(early.Render);
        }

        /// <summary>A supply route on the unit delivers when the drawn descent touches down: on a
        /// faithful window the route clock must not run the descent off the geometric shift
        /// either (todo REAIM-PARKING-SHIFT-ROUTE-DELIVERY).</summary>
        [Fact]
        public void FaithfulWindow_RouteDeliveryClockReadsTheAppliedShift()
        {
            Fixture f = Load();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = BuildFaithful;
            Timing(f.Unit, Cycle, f.Unit.CaptureShiftSeconds, out _, out _, out double triggerBuild);
            Timing(f.Unit, Cycle, 0.0, out _, out _, out double triggerFaithful);
            double raw = f.Unit.RecordedDeorbitUT - 1000.0;

            // At the geometric-shift trigger the faithful window has no descent yet: raw clock.
            Assert.Equal(raw, Parsek.Logistics.RouteLoopClock.ResolveDescentDeliveryLoopUT(
                f.Unit, triggerBuild + 1.0, raw, Cycle));
            // After the unshifted trigger the route clock runs the descent from the deorbit point.
            Assert.Equal(f.Unit.RecordedDeorbitUT + 1.0, Parsek.Logistics.RouteLoopClock.ResolveDescentDeliveryLoopUT(
                f.Unit, triggerFaithful + 1.0, raw, Cycle), 3);
        }

        /// <summary>A re-aimed window whose solved transfer lands two hours off the geometric
        /// estimate fires off ITS shifted conic, and the loiter clamp and the deorbit head read
        /// the same shift.</summary>
        [Fact]
        public void ShiftedWindow_FiresOffItsOwnShift()
        {
            Fixture f = Load();
            double buildShift = f.Unit.CaptureShiftSeconds;
            double windowShift = buildShift + 7200.0;
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = BuildShifted(windowShift);

            Assert.Equal(windowShift, GhostPlaybackLogic.ResolveDescentCaptureShiftSeconds(f.Unit, Cycle));
            Assert.Equal(f.Unit.ParkingConicEndUT + 7200.0,
                GhostPlaybackLogic.ResolveDescentParkingConicEndUT(f.Unit, Cycle), 3);

            Timing(f.Unit, Cycle, windowShift, out double conicEnd, out double entry, out double trigger);
            Assert.Equal(DescentTrigger.DescentHeadPhase.Inert, Phase(f, entry - 1.0));
            Assert.Equal(DescentTrigger.DescentHeadPhase.Loiter, Phase(f, trigger - 1.0));
            Assert.Equal(DescentTrigger.DescentHeadPhase.Descent, Phase(f, trigger + 1.0));

            int tm = f.Unit.TransferMemberIndex;
            Assert.True(GhostPlaybackLogic.TryResolveTransferDeorbitHeadForMember(
                f.Unit, tm, trigger - 1.0, f.U.Committed[tm].StartUT, f.U.Committed[tm].EndUT,
                out double deorbitHead, out double conicEndUT, out _));
            Assert.Equal(conicEnd, conicEndUT);
            Assert.Equal(f.Unit.RecordedDeorbitUT - 1.0, deorbitHead, 3);
        }

        /// <summary>A window that applies exactly the geometric shift keeps today's clock bit for
        /// bit: the trigger and the parking-conic end are the build values.</summary>
        [Fact]
        public void WindowWithTheBuildShift_KeepsTodaysClock()
        {
            Fixture f = Load();
            double buildShift = f.Unit.CaptureShiftSeconds;
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = BuildShifted(buildShift);
            Assert.Equal(buildShift, GhostPlaybackLogic.ResolveDescentCaptureShiftSeconds(f.Unit, Cycle));
            Assert.Equal(f.Unit.ParkingConicEndUT,
                GhostPlaybackLogic.ResolveDescentParkingConicEndUT(f.Unit, Cycle));
            Timing(f.Unit, Cycle, buildShift, out _, out _, out double trigger);
            Assert.Equal(DescentTrigger.DescentHeadPhase.Descent, Phase(f, trigger + 1.0));
        }

        /// <summary>On a faithful window the transfer member's loop clock passes the geometric
        /// parking-conic end about a month before the recorded ship gets there; the loiter clamp
        /// must not wrap it into a parking orbit it has not reached. The build value (cycle -1)
        /// still answers the old boundary.</summary>
        [Fact]
        public void FaithfulWindow_LoiterClampUsesTheUnshiftedParkingEnd()
        {
            Fixture f = Load();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = BuildFaithful;
            int tm = f.Unit.TransferMemberIndex;
            double buildEnd = f.Unit.ParkingConicEndUT;
            double faithfulEnd = GhostPlaybackLogic.ResolveDescentParkingConicEndUT(f.Unit, Cycle);
            Assert.Equal(buildEnd - f.Unit.CaptureShiftSeconds, faithfulEnd, 3);

            double midTransfer = buildEnd + 86400.0;
            Assert.True(GhostPlaybackLogic.IsDescentTransferMemberInLoiterGap(f.Unit, tm, midTransfer));
            Assert.False(GhostPlaybackLogic.IsDescentTransferMemberInLoiterGap(f.Unit, tm, midTransfer, Cycle));
            Assert.Equal(midTransfer,
                GhostPlaybackLogic.ClampTransferMemberHeadToLoiterGap(f.Unit, tm, midTransfer, Cycle));
            Assert.True(GhostPlaybackLogic.IsDescentTransferMemberInLoiterGap(
                f.Unit, tm, faithfulEnd + 1.0, Cycle));
        }

        /// <summary>The direct path keeps PR A's fence (no source), and so does a unit with no
        /// engaged descent or no re-aim plan.</summary>
        [Fact]
        public void BuildSource_OnlyForAnEngagedParkingPathDescent()
        {
            Fixture f = Load();
            Assert.NotNull(f.Unit.DescentCaptureShiftSource);
            Assert.Equal(f.Unit.CaptureShiftSeconds, f.Unit.DescentCaptureShiftSource.BuildShiftSeconds);

            ReaimMissionPlan direct = f.U.Plan;
            direct.DepartedFromHeliocentricPark = false;
            var keys = new Dictionary<string, ReaimMemberKey>
            {
                { f.U.Committed[f.Unit.TransferMemberIndex].RecordingId,
                  new ReaimMemberKey(f.U.Committed[f.Unit.TransferMemberIndex].RecordingId, true, 1UL) },
            };
            Assert.Null(MissionLoopUnitBuilder.BuildDescentCaptureShiftSource(
                "m", f.U.Committed, f.Unit.TransferMemberIndex, f.Unit.DescentMemberIndices,
                -1000.0, direct, f.U.Schedule, keys));
            Assert.Null(MissionLoopUnitBuilder.BuildDescentCaptureShiftSource(
                "m", f.U.Committed, f.Unit.TransferMemberIndex, null,
                -1000.0, f.U.Plan, f.U.Schedule, keys));
            Assert.Null(MissionLoopUnitBuilder.BuildDescentCaptureShiftSource(
                "m", f.U.Committed, f.Unit.TransferMemberIndex, f.Unit.DescentMemberIndices,
                -1000.0, null, f.U.Schedule, keys));
            Assert.NotNull(MissionLoopUnitBuilder.BuildDescentCaptureShiftSource(
                "m", f.U.Committed, f.Unit.TransferMemberIndex, f.Unit.DescentMemberIndices,
                -1000.0, f.U.Plan, f.U.Schedule, keys));
        }

        [Fact]
        public void Source_AnswersBuildForNoWindow_AndFaithfulForAThrowOrNonFinite()
        {
            var thrower = new GhostPlaybackLogic.DescentCaptureShiftSource("x", -500.0,
                w => { throw new InvalidOperationException("boom"); });
            Assert.Equal(-500.0, thrower.AppliedShiftSeconds(-1));
            Assert.Equal(0.0, thrower.AppliedShiftSeconds(3));
            var nan = new GhostPlaybackLogic.DescentCaptureShiftSource("x", -500.0,
                w => new GhostPlaybackLogic.DescentWindowShift { Reaimed = true, Seconds = double.NaN });
            Assert.Equal(0.0, nan.AppliedShiftSeconds(3));
            var none = new GhostPlaybackLogic.DescentCaptureShiftSource("x", -500.0, null);
            Assert.Equal(-500.0, none.AppliedShiftSeconds(3));
        }

        /// <summary>One line per window names the shift the trigger applied there.</summary>
        [Fact]
        public void EachWindowLogsItsAppliedShiftOnce()
        {
            Fixture f = Load();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = BuildFaithful;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GhostPlaybackLogic.ResolveDescentCaptureShiftSeconds(f.Unit, Cycle);
            GhostPlaybackLogic.ResolveDescentCaptureShiftSeconds(f.Unit, Cycle);
            GhostPlaybackLogic.ResolveDescentCaptureShiftSeconds(f.Unit, Cycle + 1);
            Assert.Single(logLines, l => l.Contains("[ReaimDescent]")
                && l.Contains("descent trigger window=1 ") && l.Contains("appliedShift=0s (faithful)")
                && l.Contains("buildShift=" + f.Unit.CaptureShiftSeconds.ToString("R",
                    System.Globalization.CultureInfo.InvariantCulture) + "s"));
            Assert.Single(logLines, l => l.Contains("descent trigger window=2 "));
        }

        // --- Source gates: every production reader takes the window's shift ---

        [Theory]
        [InlineData("Ghost/GhostPlaybackLogic.SpanClock.cs", "ResolveDescentCaptureShiftSeconds(unit, unitCycle)")]
        [InlineData("MapRender/CrossMemberSeamStitcher.cs",
            "GhostPlaybackLogic.ResolveDescentCaptureShiftSeconds(unit, unitCycle)")]
        public void EveryDescentTriggerCallSite_PassesTheWindowShift(string relPath, string expectedArg)
        {
            // Comments blanked first: a needle quoted in a comment must not satisfy the gate.
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                FixtureCorpus.RepoRoot(), "Source", "Parsek", relPath.Replace('/', Path.DirectorySeparatorChar))));
            string[] calls =
            {
                "Parsek.Reaim.DescentTrigger.TryResolveDescentMemberHead(",
                "Parsek.Reaim.DescentTrigger.ComputeDescentMemberHead(",
                "Parsek.Reaim.DescentTrigger.ComputeDescentTiming(",
                "Parsek.Reaim.DescentTrigger.TryComputeTransferDeorbitHead(",
            };
            int found = 0;
            foreach (string call in calls)
            {
                int i = 0;
                while ((i = src.IndexOf(call, i, StringComparison.Ordinal)) >= 0)
                {
                    int k = i + call.Length;
                    int depth = 1;
                    while (depth > 0 && k < src.Length)
                    {
                        char c = src[k];
                        if (c == '(') depth++;
                        else if (c == ')') depth--;
                        k++;
                    }
                    string callText = src.Substring(i, k - i);
                    Assert.True(callText.Contains(expectedArg),
                        $"a {call.TrimEnd('(')} call does not pass the window's capture shift:\n{callText}");
                    Assert.DoesNotContain("unit.CaptureShiftSeconds", callText);
                    // And the window's own launch: a moon launch is not on the even steps.
                    Assert.Contains("unit.PhaseAnchorForCycle(unitCycle)", callText);
                    Assert.DoesNotContain("unit.PhaseAnchorUT", callText);
                    found++;
                    i = k;
                }
            }
            Assert.True(found > 0);
        }

        [Fact]
        public void DescentTraceNote_CarriesTheWindowShift_ToTheRenderManifest()
        {
            // The render-composition verifier recomputes triggerUT / entryUT from the event's own
            // shift (detailE); the trace must hand it the value the timing call used.
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                FixtureCorpus.RepoRoot(), "Source", "Parsek", "Ghost", "GhostPlaybackLogic.SpanClock.cs")));
            const string call = "Parsek.Reaim.DescentRenderTrace.Note(";
            int i = src.IndexOf(call, StringComparison.Ordinal);
            Assert.True(i >= 0);
            Assert.Equal(-1, src.IndexOf(call, i + call.Length, StringComparison.Ordinal));
            int k = i + call.Length;
            int depth = 1;
            while (depth > 0 && k < src.Length)
            {
                if (src[k] == '(') depth++;
                else if (src[k] == ')') depth--;
                k++;
            }
            Assert.Contains("ResolveDescentCaptureShiftSeconds(unit, unitCycle)", src.Substring(i, k - i));
            // The S4 site-align offset (detailF) is in the same trigger, so it rides the same way.
            Assert.Contains("ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle)", src.Substring(i, k - i));
            // And a moon launch's own window (detailG), on such a unit only.
            Assert.Contains("unit.MoonLaunch != null ? unit.WindowAnchorOffsetSeconds(unitCycle) : double.NaN",
                src.Substring(i, k - i));
        }

        [Fact]
        public void LoiterClampReaders_PassTheirCycleOrLiveUT()
        {
            string root = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek");
            string Read(string rel) => SourceScanText.StripCSharpComments(
                SourceScanText.ReadSourceText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))));
            Assert.Contains("IsDescentTransferMemberInLoiterGap(unit, i, loopUT, unitCycle)",
                Read("Ghost/GhostPlaybackLogic.SpanClock.cs"));
            Assert.Contains("ClampTransferMemberHeadToLoiterGap(unit, i, loopUT, unitCycle)",
                Read("Ghost/GhostPlaybackLogic.SpanClock.cs"));
            string engine = Read("Ghost/GhostPlaybackEngine.LoopUnits.cs");
            Assert.Contains("unit, i, spanLoopUT, unitCycle);", engine);
            foreach (string rel in new[] { "Ghost/GhostMapPresence.FlightMapLifecycle.cs",
                                           "Ghost/GhostMapPresence.TrackingStationLifecycle.cs" })
            {
                string src = Read(rel);
                Assert.Contains("IsDescentTransferMemberInLoiterGap(loopUnits, idx, effUT, currentUT)", src);
                Assert.Contains("ResolveLoiterGapConicEndUT(loopUnits, idx, currentUT)", src);
            }
            string patch = Read("Patches/GhostOrbitLinePatch.cs");
            Assert.Contains("ResolveDescentShiftCycleAt(loiterUnit, currentUT)", patch);
            Assert.Contains("loiterUnit, rec, rawEffUT, loiterCycle", patch);
            string poly = Read("Display/GhostTrajectoryPolylineRenderer.cs");
            Assert.Contains("member.rec.EndUT, member.index, loopUnits, currentUT);", poly);
            Assert.Contains("winStop, chainRunMemberScratch[mi].index, loopUnits, currentUT);", poly);
        }
    }
}
