using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Step P5 of the departure turn (docs/dev/plans/plan-reaim-departure-restitch.md): the resolver's
    /// own window build over the committed interplanetary flights, windows 0 to 20, on stock orbit
    /// objects (<see cref="StockReaimBodies"/>). <see cref="OrbitDepartureTurnFixtureTests"/> pins the
    /// pure solve; this class pins that the resolver asks it with the right states, applies the answer to
    /// the segments and the clock, says so once, and leaves a declined window alone bit for bit.
    /// </summary>
    [Collection("Sequential")]
    public class DepartureTurnResolverTests : IDisposable
    {
        private const long Windows = 20;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public DepartureTurnResolverTests(ITestOutputHelper output)
        {
            this.output = output;
            Reset();
        }

        public void Dispose()
        {
            Reset();
            GroundLaunch.OffForTesting = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
        }

        private static void Reset()
        {
            GroundLaunch.OffForTesting = true; // the wait before the edge, which a start whose hour cannot turn it keeps
            OrbitDepartureTurn.SwitchOffForTesting = false;
            ReaimPlaybackResolver.FoldPolicyForTesting = null;
            ReaimPlaybackResolver r = ReaimPlaybackResolver.Shared;
            r.ResetForTesting();
            r.BuilderOverrideForTesting = null;
            r.ArrivalTurnOverrideForTesting = null;
            r.DepartureTurnOverrideForTesting = null;
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        private void Listen()
        {
            lines.Clear();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
        }

        private struct Answer
        {
            internal List<OrbitSegment> Segments;
            internal ReaimPlaybackResolver.WindowDecision Decision;
        }

        private sealed class Loop
        {
            internal OrbitArrivalTurnFixtureTests.LoadedUnit U;
            internal Recording Transfer;
            internal ReaimMemberKey Key;

            internal Answer Ask(long window)
            {
                var a = new Answer();
                ReaimPlaybackResolver r = ReaimPlaybackResolver.Shared;
                if (!r.TryResolveWindowSegments(Key, Transfer.OrbitSegments, U.Plan, U.Schedule, window, out a.Segments, out long w))
                    a.Segments = null;
                else
                    Assert.Equal(window, w);
                Assert.True(r.TryGetWindowDecision(Key, Transfer.OrbitSegments, U.Plan, U.Schedule, window, out a.Decision));
                return a;
            }
        }

        private static Loop Load(string fixture)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(
                fixture, c => CommittedListOptimizer.PopulateLoopSyncParentIndices(c));
            Recording t = u.Committed[u.TransferMemberIndex];
            return new Loop { U = u, Transfer = t, Key = u.Unit.ResolveReaimMemberKey(t.RecordingId, t.OrbitSegments) };
        }

        private static readonly Regex Engaged = new Regex(
            @"departure turn engaged member=(\S+) window=(\d+) psiD=(-?[0-9.]+) left=([0-9.]+) advance=([0-9.]+)$");

        // today / left: the bend at Kerbin's SOI edge in the plan's section 7 table, windows 0 and 9.
        // within30: how many of the 21 windows end within 30 degrees (section 5). The table is the one-arc
        // leg's; every other check runs again on what ships, where a folded leg starts on its first arc and
        // ends on its second (JointTransferResolverTests holds those numbers).
        [Theory]
        [InlineData("duna-direct-recorded", 81, 1, 161, 0, 21, null)]
        [InlineData("duna-direct-landing-recorded", -1, -1, -1, -1, 21, null)]
        [InlineData("duna-one-recorded", -1, -1, -1, -1, 21, null)]
        [InlineData("eve3-landing-stock", 129, 11, 30, 30, 18, null)]
        [InlineData("moho-orbit-recorded", 104, 38, 66, 2, 6, null)]
        [InlineData("eeloo-orbit-recorded", 169, 10, 52, 39, 14, null)]
        [InlineData("jool-orbit-recorded", -1, -1, -1, -1, 16, null)]
        [InlineData("dres-orbit-recorded", 119, 39, -1, -1, 6, "18 departure-vinf-latitude")]
        public void EveryWindow_TurnsTheLaunchSide_AsThePlansTableSays(
            string fixture, int today0, int left0, int today9, int left9, int within30, string declined)
        {
            CheckEveryWindow(fixture, today0, left0, today9, left9, within30, declined, folds: false);
            CheckEveryWindow(fixture, today0, left0, today9, left9, within30, declined, folds: true);
        }

        private void CheckEveryWindow(
            string fixture, int today0, int left0, int today9, int left9, int within30, string declined, bool folds)
        {
            ReaimPlaybackResolver.FoldPolicyForTesting = folds ? (TransferFoldPolicy?)null : TransferFoldPolicy.Never;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            using (var stock = new StockReaimBodies())
            {
                Loop loop = Load(fixture);
                ReaimMissionPlan plan = loop.U.Plan;
                GhostPlaybackLogic.LoopUnit unit = loop.U.Unit;
                CelestialBody kerbin = stock[plan.LaunchBody], target = stock[plan.TargetBody], sun = stock["Sun"];
                double day = unit.LaunchBodyRotationPeriodSeconds;
                Assert.Equal(kerbin.rotationPeriod, day);
                var table = new StringBuilder();
                var declines = new List<string>();
                int small = 0;
                for (long w = 0; w <= Windows; w++)
                {
                    string at = fixture + " window " + w.ToString(IC);
                    Listen();
                    Answer a = loop.Ask(w);
                    loop.Ask(w);
                    Assert.True(a.Decision.Reaimed, at);
                    List<Match> said = lines.Where(l => l.Contains("[Reaim]")).Select(l => Engaged.Match(l)).Where(m => m.Success).ToList();
                    double psi = a.Decision.DepartureTurnDeg;
                    if (psi == 0.0)
                    {
                        Assert.Empty(said);
                        string why = Assert.Single(lines, l => l.Contains("departure turn declined: member=" + loop.Transfer.RecordingId + " window=" + w.ToString(IC) + " "));
                        declines.Add(w.ToString(IC) + " " + Regex.Match(why, @"reason=(\S+)").Groups[1].Value);
                        continue;
                    }
                    Assert.DoesNotContain(lines, l => l.Contains("departure turn declined"));
                    Match line = Assert.Single(said);
                    Assert.Equal(loop.Transfer.RecordingId, line.Groups[1].Value);
                    Assert.Equal(w.ToString(IC), line.Groups[2].Value);
                    Assert.Equal(psi, double.Parse(line.Groups[3].Value, IC), 3);
                    double left = double.Parse(line.Groups[4].Value, IC);
                    double today = double.Parse(Regex.Match(
                        Assert.Single(lines, l => l.Contains("departure turn solved:")), @"today=([0-9.]+)deg").Groups[1].Value, IC);
                    if (left <= 30.0) small++;
                    // The advance the line names is the one the clock launches on.
                    double clock = GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(
                        unit.PhaseAnchorUT, unit.SpanStartUT, w, unit.CadenceSeconds, day, unit.ArrivalTurnSource);
                    Assert.Equal(clock, double.Parse(line.Groups[5].Value, IC), 1);

                    // The drawn list: the launch planet's orbits are the recorded ones with the node moved
                    // by psiD, the Sun leg starts where the turned escape crosses the SOI, and (on a window
                    // whose arrival turned) ends where the turned arrival enters the target's.
                    double shift = plan.RecordedDepartureUT - loop.U.Schedule.DepartureUTForWindow(w);
                    // The resolver joins the recorder's same-orbit fragments in every window it draws.
                    var recordedLaunch = TrajectoryMath.CoalesceSameOrbitFragments(
                            loop.Transfer.OrbitSegments.OrderBy(s => s.startUT).ToList())
                        .Where(s => s.bodyName == plan.LaunchBody).ToList();
                    var drawnLaunch = a.Segments.Where(s => s.bodyName == plan.LaunchBody).ToList();
                    Assert.Equal(recordedLaunch.Count, drawnLaunch.Count);
                    for (int i = 0; i < recordedLaunch.Count; i++)
                    {
                        Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(drawnLaunch[i].longitudeOfAscendingNode
                            - recordedLaunch[i].longitudeOfAscendingNode - psi), 9);
                        Assert.Equal(recordedLaunch[i].startUT, drawnLaunch[i].startUT);
                        Assert.Equal(recordedLaunch[i].endUT, drawnLaunch[i].endUT);
                    }
                    List<OrbitSegment> legs = a.Segments.Where(s => s.bodyName == "Sun").ToList();
                    Assert.InRange(legs.Count, 1, folds ? 2 : 1);
                    double exitUT = plan.RecordedSoiExitUT;
                    Vector3d start = At(legs[0], sun, exitUT);
                    Vector3d shipOut = kerbin.orbit.getRelativePositionAtUT(exitUT - shift)
                        + At(ReaimSegmentAssembler.RotateLanForParkRephase(plan.ParkingOrbit, psi), kerbin, exitUT);
                    double gap = (start - shipOut).magnitude;
                    Assert.True(gap < 1000.0, at + " launch gap " + gap.ToString("F0", IC) + " m");
                    double arriveGap = double.NaN;
                    if (a.Decision.OrbitArrivalTurnDeg != 0.0)
                    {
                        double entryUT = plan.RecordedArrivalUT;
                        Vector3d end = At(legs[legs.Count - 1], sun, entryUT);
                        Vector3d shipIn = target.orbit.getRelativePositionAtUT(entryUT - shift)
                            + At(ReaimSegmentAssembler.RotateLanForParkRephase(plan.ArrivalLeg, a.Decision.OrbitArrivalTurnDeg), target, entryUT);
                        arriveGap = (end - shipIn).magnitude;
                    }
                    if (!folds && w == 0 && today0 >= 0) { Assert.InRange(today, today0 - 1.0, today0 + 1.0); Assert.InRange(left, left0 - 1.0, left0 + 1.0); }
                    if (!folds && w == 9 && today9 >= 0) { Assert.InRange(today, today9 - 1.0, today9 + 1.0); Assert.InRange(left, left9 - 1.0, left9 + 1.0); }
                    table.AppendLine(string.Format(IC, "{0} w{1:D2} psiD={2:F2} today={3:F1} left={4:F1} advance={5:F0} gap={6:F1}m arrivePsi={7:F2} arriveGap={8:F0}m",
                        fixture, w, psi, today, left, clock, gap, a.Decision.OrbitArrivalTurnDeg, arriveGap));
                }
                output.WriteLine(table.ToString());
                Assert.Equal(folds ? "" : declined ?? "", string.Join(";", declines));
                if (!folds) Assert.Equal(within30, small);
            }
        }

        private static Vector3d At(OrbitSegment s, CelestialBody body, double ut)
            => new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body).getRelativePositionAtUT(ut);

        // catches: a declined window that differs from today's anywhere (a segment, a turn, a re-time).
        // Every window of every re-aimed loop the committed saves build: the units that may not turn, and
        // the eligible units' own declined windows.
        [Theory]
        [InlineData(false, 1, 62)] // one arc: Dres window 18 leaves Kerbin too steeply to turn
        [InlineData(true, 0, 63)]  // as shipped: the fold turns it
        public void ADeclinedWindow_IsTodaysBitForBit(bool folds, int expectedWindowDeclines, int expectedTurned)
        {
            ReaimPlaybackResolver.FoldPolicyForTesting = folds ? (TransferFoldPolicy?)null : TransferFoldPolicy.Never;
            int unitDeclines = 0, windowDeclines = 0, turned = 0;
            foreach (string fx in new[] { "duna-park-recorded", "eve-orbit-recorded", "eve-gilly-recorded",
                "dres-orbit-recorded", "duna-direct-recorded", "eve3-landing-stock" })
            {
                using (new StockReaimBodies())
                {
                    OrbitDepartureTurn.SwitchOffForTesting = true;
                    Loop off = Load(fx);
                    ReaimPlaybackResolver.Shared.ResetForTesting();
                    List<Answer> today = Enumerable.Range(0, (int)Windows + 1).Select(w => off.Ask(w)).ToList();
                    OrbitDepartureTurn.SwitchOffForTesting = false;
                    ReaimPlaybackResolver.Shared.ResetForTesting();
                    Loop on = Load(fx);
                    for (int w = 0; w <= Windows; w++)
                    {
                        string at = fx + " window " + w.ToString(IC);
                        Answer a = on.Ask(w);
                        Assert.Equal(0.0, today[w].Decision.DepartureTurnDeg);
                        if (a.Decision.DepartureTurnDeg != 0.0)
                        {
                            Assert.False(Bits(today[w]).SequenceEqual(Bits(a)), at); // the comparison can fail
                            turned++;
                            continue;
                        }
                        Assert.True(Bits(today[w]).SequenceEqual(Bits(a)), at + " declined and is not today's");
                        if (on.U.Plan.DepartureTurnEligible) windowDeclines++;
                        else unitDeclines++;
                    }
                }
            }
            Assert.Equal(63, unitDeclines);
            Assert.Equal(expectedWindowDeclines, windowDeclines);
            Assert.Equal(expectedTurned, turned);
        }

        private static IEnumerable<string> Bits(Answer a)
        {
            yield return a.Decision.Reaimed.ToString();
            yield return B(a.Decision.OrbitArrivalTurnDeg) + B(a.Decision.CaptureShiftSeconds) + B(a.Decision.ArrivalRestitchRotationDeg);
            foreach (OrbitSegment s in a.Segments ?? new List<OrbitSegment>())
                yield return s.bodyName + string.Concat(new[] { s.startUT, s.endUT, s.inclination, s.eccentricity, s.semiMajorAxis,
                    s.longitudeOfAscendingNode, s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch }.Select(B));
        }

        private static string B(double v) => BitConverter.DoubleToInt64Bits(v).ToString("X16", IC) + " ";

        // catches: the early second ghost's map orbit seeded with the first ghost's window: the two copies
        // stand in windows N and N+1, turned by different angles. No committed unit is so tight that the
        // previous copy still flies at the next launch, so the copy's cycle is named here;
        // DepartureTurnClockTests holds when a tight unit shows a second copy.
        [Theory]
        [InlineData("duna-direct-recorded")]
        [InlineData("eeloo-orbit-recorded")]
        public void TheEarlyCopy_IsDrawnWithItsOwnWindow(string fixture)
        {
            using (new StockReaimBodies())
            {
                Loop loop = Load(fixture);
                GhostPlaybackLogic.LoopUnit unit = loop.U.Unit;
                int index = loop.U.TransferMemberIndex;
                var set = new GhostPlaybackLogic.LoopUnitSet(
                    new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                    unit.MemberIndices.ToDictionary(m => m, m => unit.OwnerIndex));
                OrbitSegment recorded = loop.Transfer.OrbitSegments.Where(s => s.bodyName == loop.U.Plan.LaunchBody)
                    .OrderBy(s => s.startUT).First();
                double loopUT = 0.5 * (recorded.startUT + recorded.endUT);
                for (long n = 1; n <= 5; n++)
                {
                    // In flight on window n - 1.
                    double now = unit.PhaseAnchorUT + (n - 1) * unit.CadenceSeconds + 1000.0;
                    Answer first = loop.Ask(n - 1), second = loop.Ask(n);
                    Assert.Same(first.Segments, GhostMapPresence.ResolveEffectiveMapOrbitSegments(index, loop.Transfer, now, set));
                    List<OrbitSegment> own = GhostMapPresence.ResolveCopyWindowSegments(index, loop.Transfer, now, set, n);
                    Assert.Same(second.Segments, own);
                    Assert.True(GhostMapPresence.TrySelectCopyWindowSegment(own, loopUT, recorded, out OrbitSegment seed));
                    Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(seed.longitudeOfAscendingNode
                        - recorded.longitudeOfAscendingNode - second.Decision.DepartureTurnDeg), 6);
                    Assert.True(Math.Abs(second.Decision.DepartureTurnDeg - first.Decision.DepartureTurnDeg) > 0.01);
                }
            }
        }

        // catches: a second ghost seeded from the recorded list inside its own window's trim gap, and a
        // copy that flies the recorded list losing its ghost.
        [Fact]
        public void TheEarlyCopysOrbit_IsItsOwnListsOrNone()
        {
            var recorded = new OrbitSegment { bodyName = "Kerbin", startUT = 0, endUT = 100, semiMajorAxis = 1 };
            var own = new List<OrbitSegment>
            {
                new OrbitSegment { bodyName = "Kerbin", startUT = 0, endUT = 40, semiMajorAxis = 2 },
                new OrbitSegment { bodyName = "Sun", startUT = 60, endUT = 100, semiMajorAxis = 3 },
            };
            Assert.True(GhostMapPresence.TrySelectCopyWindowSegment(null, 50, recorded, out OrbitSegment seed));
            Assert.Equal(1, seed.semiMajorAxis);
            Assert.True(GhostMapPresence.TrySelectCopyWindowSegment(own, 20, recorded, out seed));
            Assert.Equal(2, seed.semiMajorAxis);
            Assert.False(GhostMapPresence.TrySelectCopyWindowSegment(own, 50, recorded, out _));
        }

        // catches: the Space Center drawing the early launch and then clearing it in the same frame, or
        // clearing it on the frame the previous copy's own window hides that member.
        [Fact]
        public void TheSpaceCenter_DrawsTheEarlyLaunchBeforeItsTeardowns()
        {
            string ksc = SourceTextCache.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", "Controllers", "ParsekKSC.cs")));
            int draw = ksc.IndexOf("keepOverlapCopies = UpdateEarlyLaunchCopyKsc(", StringComparison.Ordinal);
            int teardown = ksc.IndexOf("DestroyUnitMemberKscGhostIfActive(i, rec, keepOverlapCopies);", StringComparison.Ordinal);
            Assert.True(draw > 0 && teardown > draw);
            Assert.DoesNotContain("DestroyUnitMemberKscGhostIfActive(i, rec);", ksc.Substring(draw, ksc.IndexOf("bool UpdateEarlyLaunchCopyKsc(", StringComparison.Ordinal) - draw));
        }

        // catches: the in-game cell reading a frame or a sign wrong before it costs a flight. Its
        // measurement runs here on the stock classes, with the world frame and Kerbin standing anywhere.
        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(137.0, 0.0)]
        [InlineData(211.0, 74.0)]
        public void TheInGameCell_MeasuresNoJump(double worldFrameDeg, double planetDeg)
        {
            using (var stock = new StockReaimBodies(worldFrameDeg))
            {
                CelestialBody kerbin = stock["Kerbin"];
                Planetarium.CelestialFrame.PlanetaryFrame(0.0, 90.0, planetDeg, ref kerbin.BodyFrame);
                var m = InGameTests.OrbitDepartureTurnInGameTest.MeasureWindows(kerbin, stock["Duna"], 1.0);
                output.WriteLine(m.Detail);
                Assert.Null(m.FirstFail);
                Assert.Equal(5, m.Turned);
                Assert.InRange(m.WorstGapMeters, 0.0, 1000.0);
                Assert.InRange(m.WorstFrameDeg, 0.0, 1e-3);
                Assert.InRange(m.WorstLaunchMeters, 0.0, 100.0);
                Assert.True(InGameTests.OrbitDepartureTurnInGameTest.MeasureWindows(kerbin, stock["Duna"], -1.0).WorstLaunchMeters > 1e6);
            }
        }

        // catches: a state read in one frame and used in another. Stock turns its world frame with the
        // launch planet, so a solve that mixes frames gives another turn at another hour.
        [Fact]
        public void TheTurn_DoesNotDependOnWhereTheWorldFrameStands()
        {
            double[] psi = new double[2], arrive = new double[2];
            for (int i = 0; i < 2; i++)
            {
                using (new StockReaimBodies(i * 137.0))
                {
                    ReaimPlaybackResolver.Shared.ResetForTesting();
                    ReaimPlaybackResolver.WindowDecision d = Load("duna-direct-recorded").Ask(3).Decision;
                    psi[i] = d.DepartureTurnDeg;
                    arrive[i] = d.OrbitArrivalTurnDeg;
                }
            }
            Assert.NotEqual(0.0, psi[0]);
            Assert.NotEqual(0.0, arrive[0]);
            Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(psi[1] - psi[0]), 4);
            Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(arrive[1] - arrive[0]), 4);
        }

        [Fact]
        public void TheEngagedLine_IsWhatTheLanesMatch()
        {
            Assert.Equal("departure turn engaged member=ab12 window=3 psiD=-81.250 left=0.75 advance=4863.0",
                ReaimPlaybackResolver.FormatDepartureTurnEngaged("ab12", 3, -81.25, 0.75, 4863.0));
        }
    }
}
