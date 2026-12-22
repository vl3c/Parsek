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
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
        }

        private static void Reset()
        {
            OrbitDepartureTurn.SwitchOffForTesting = false;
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
        // within30: how many of the 21 windows end within 30 degrees (section 5).
        [Theory]
        [InlineData("duna-direct-recorded", 81, 1, 161, 0, 21, null)]
        [InlineData("duna-direct-landing-recorded", -1, -1, -1, -1, 21, null)]
        [InlineData("duna-one-recorded", -1, -1, -1, -1, 21, null)]
        [InlineData("eve3-landing-stock", 129, 11, 30, 30, 19, null)]
        [InlineData("moho-orbit-recorded", 104, 38, 68, 12, 10, null)]
        [InlineData("eeloo-orbit-recorded", 169, 10, 52, 39, 14, null)]
        [InlineData("jool-orbit-recorded", -1, -1, -1, -1, 16, null)]
        [InlineData("dres-orbit-recorded", 119, 39, -1, -1, 6, "18 departure-vinf-latitude")]
        public void EveryWindow_TurnsTheLaunchSide_AsThePlansTableSays(
            string fixture, int today0, int left0, int today9, int left9, int within30, string declined)
        {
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
                    OrbitSegment leg = Assert.Single(a.Segments, s => s.bodyName == "Sun");
                    double exitUT = plan.RecordedSoiExitUT;
                    Vector3d start = At(leg, sun, exitUT);
                    Vector3d shipOut = kerbin.orbit.getRelativePositionAtUT(exitUT - shift)
                        + At(ReaimSegmentAssembler.RotateLanForParkRephase(plan.ParkingOrbit, psi), kerbin, exitUT);
                    double gap = (start - shipOut).magnitude;
                    Assert.True(gap < 1000.0, at + " launch gap " + gap.ToString("F0", IC) + " m");
                    double arriveGap = double.NaN;
                    if (a.Decision.OrbitArrivalTurnDeg != 0.0)
                    {
                        double entryUT = plan.RecordedArrivalUT;
                        Vector3d end = At(leg, sun, entryUT);
                        Vector3d shipIn = target.orbit.getRelativePositionAtUT(entryUT - shift)
                            + At(ReaimSegmentAssembler.RotateLanForParkRephase(plan.ArrivalLeg, a.Decision.OrbitArrivalTurnDeg), target, entryUT);
                        arriveGap = (end - shipIn).magnitude;
                    }
                    if (w == 0 && today0 >= 0) { Assert.InRange(today, today0 - 1.0, today0 + 1.0); Assert.InRange(left, left0 - 1.0, left0 + 1.0); }
                    if (w == 9 && today9 >= 0) { Assert.InRange(today, today9 - 1.0, today9 + 1.0); Assert.InRange(left, left9 - 1.0, left9 + 1.0); }
                    table.AppendLine(string.Format(IC, "{0} w{1:D2} psiD={2:F2} today={3:F1} left={4:F1} advance={5:F0} gap={6:F1}m arrivePsi={7:F2} arriveGap={8:F0}m",
                        fixture, w, psi, today, left, clock, gap, a.Decision.OrbitArrivalTurnDeg, arriveGap));
                }
                output.WriteLine(table.ToString());
                Assert.Equal(declined ?? "", string.Join(";", declines));
                Assert.Equal(within30, small);
            }
        }

        private static Vector3d At(OrbitSegment s, CelestialBody body, double ut)
            => new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body).getRelativePositionAtUT(ut);

        // catches: a declined window that differs from today's anywhere (a segment, a turn, a re-time).
        // Every window of every re-aimed loop the committed saves build: the units that may not turn, and
        // the eligible units' own declined windows.
        [Fact]
        public void ADeclinedWindow_IsTodaysBitForBit()
        {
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
            Assert.Equal(1, windowDeclines);
            Assert.Equal(62, turned);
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
