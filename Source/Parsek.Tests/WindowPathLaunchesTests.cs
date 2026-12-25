using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The clock of a loop whose every window flies a path of its own (<see cref="WindowPathLaunches"/>, rule G7), read off
    /// recorded flights built the way the game builds them.
    /// </summary>
    [Collection("Sequential")]
    public class WindowPathLaunchesTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const long Launches = 5;
        private readonly ITestOutputHelper output;

        public WindowPathLaunchesTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        private static WindowPaths PathsOf(ReplayLaneModel m)
        {
            Assert.True(m.Built);
            Assert.NotNull(m.Unit.PathClock);
            return m.Unit.ReaimSchedule.Value.Paths;
        }

        private static double Head(ReplayLaneModel m, double ut, out long launch)
        {
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(m.Unit, ut, out double head, out launch), "no loop time at " + ut.ToString("R", IC));
            return head;
        }

        [Theory]
        [InlineData("duna-direct-recorded")]
        [InlineData("duna-long-park-landing-recorded")]
        [InlineData("dres-orbit-recorded")]
        [InlineData("eeloo-orbit-recorded")]
        [InlineData("moho-orbit-recorded")]
        public void EveryLaunchFliesItsOwnTime_AndTheClockKeepsToIt(string fixture)
        {
            using (var m = new ReplayLaneModel(fixture))
            {
                WindowPaths paths = PathsOf(m);
                LaunchTimings launches = m.Unit.Launches;
                double departsUT = m.Unit.ReaimPlan.Value.RecordedDepartureUT, arrivesUT = m.Unit.AimedArrivalUT;
                Assert.True(launches.LaunchUT(0) >= m.SwitchOnUT, "the first launch is before the switch-on");
                double lastEndUT = m.SwitchOnUT;
                bool anyDiffers = false;
                for (long k = 0; k < Launches; k++)
                {
                    WindowPath path = paths.At(k);
                    double launchUT = launches.LaunchUT(k), endUT = launches.EndUT(k);
                    output.WriteLine($"{k} launch={launchUT.ToString("F1", IC)} end={endUT.ToString("F1", IC)} {paths.Describe(k)}");
                    Assert.NotEqual(WindowPathKind.AsRecorded, path.Kind);
                    anyDiffers |= Math.Abs(path.FlightTimeChangeSeconds) > 1.0;

                    // Never two ships of one loop.
                    Assert.True(launchUT >= lastEndUT - 1e-6, $"launch {k} meets the one before it");
                    lastEndUT = endUT;

                    // Whoever asks is told the same launch.
                    Assert.True(launches.TryGetActive(launchUT + 0.01, out long active));
                    Assert.Equal(k, active);
                    Assert.Equal(launchUT, launches.NextLaunchUT(launchUT - 10.0), 6);
                    Assert.Equal(launches.LaunchUT(k + 1), launches.NextLaunchUT(launchUT + 10.0), 6);
                    Assert.Equal(m.Unit.SpanStartUT + 0.01, Head(m, launchUT + 0.01, out active), 3);
                    Assert.Equal(k, active);

                    // The ship is under way from the planet's edge to the target's for the time of its own path, and what
                    // the target still has to turn when it flies that on too.
                    double leaves = m.LiveAt(k, departsUT), arrives = m.LiveAt(k, arrivesUT);
                    double later = m.Unit.PathClock.ArrivesLaterSeconds(k);
                    Assert.Equal(arrivesUT - departsUT + later, arrives - leaves, 1);
                    Assert.True(later >= path.FlightTimeChangeSeconds - 1e-6);
                    Assert.True(later - path.FlightTimeChangeSeconds <= Math.Max(0.0, m.Unit.ArrivalAlignPeriodSeconds) + 1e-6
                        || double.IsNaN(m.Unit.ArrivalAlignPeriodSeconds));

                    // The loop time runs with the live clock, stands still, or, at the target's edge alone, goes over what
                    // the shorter way leaves out.
                    double before = Head(m, launchUT, out _), wentOver = 0.0, step = (endUT - launchUT) / 4000.0;
                    for (double ut = launchUT + step; ut < endUT; ut += step)
                    {
                        double head = Head(m, ut, out active), moved = head - before;
                        Assert.Equal(k, active);
                        Assert.True(moved >= -1e-6, $"launch {k}: the loop time goes back at {ut.ToString("R", IC)}");
                        if (moved > step + 1e-3 && before < arrivesUT && head >= arrivesUT)
                            wentOver = moved;
                        else if (m.Unit.LoiterCuts == null || m.Unit.LoiterCuts.Count == 0)
                            Assert.True(moved <= step + 1e-3, $"launch {k}: the loop time jumps {moved.ToString("F1", IC)} s at {ut.ToString("R", IC)}");
                        before = head;
                    }
                    if (later < -step)
                        Assert.InRange(wentOver, -later - 1.0, -later + step + 1.0);
                    else
                        Assert.InRange(wentOver, 0.0, step + 1.0 - Math.Min(0.0, later));
                }
                Assert.True(anyDiffers, "every window flies the recorded time: nothing was tested");
            }
        }

        // catches: the map check of a looped arrival (MapRenderProbe.ComputeSeamEndpointGeometry) that reads nothing from
        // a window that flies longer or shorter than recorded: the leg looked up past its end while the loop time
        // stands (V4 2026-12-25_1349, evaluated=0), and a shorter leg refused because it ends before the recorded one.
        [Theory]
        [InlineData("duna-direct-recorded")]
        [InlineData("dres-orbit-recorded")]
        [InlineData("moho-orbit-recorded")]
        public void TheMapCheckOfTheArrival_ReadsEveryLaunch_AllTheWay(string fixture)
        {
            using (var m = new ReplayLaneModel(fixture))
            {
                PathsOf(m);
                Recording ship = m.Committed[m.Unit.TransferMemberIndex];
                double arrivesUT = m.Unit.AimedArrivalUT;
                int longer = 0, shorter = 0, read = 0;
                double worst = 0.0;
                for (long k = 0; k < Launches; k++)
                {
                    double leaves = m.LiveAt(k, m.Unit.ReaimPlan.Value.RecordedDepartureUT), arrives = m.LiveAt(k, arrivesUT);
                    double later = m.Unit.PathClock.ArrivesLaterSeconds(k);
                    longer += later > 1.0 ? 1 : 0;
                    shorter += later < -1.0 ? 1 : 0;
                    foreach (double at in new[] { leaves + 10.0, 0.5 * (leaves + arrives), arrives - Math.Max(0.5 * later, 100.0), arrives - 100.0, arrives - 0.5 })
                    {
                        double loopUT = Head(m, at, out long active);
                        Assert.Equal(k, active);
                        double shift = GhostMapPresence.ResolveMapLoopEpochShift(m.Unit.TransferMemberIndex, ship,
                            GhostMapPresence.TrackingStationGhostSource.Segment, at, loopUT, m.Units);
                        OrbitSegment seed = m.Drawn(ship, k).Last(l => l.startUT <= loopUT && loopUT <= l.endUT && l.bodyName == "Sun");
                        // The first of the two arcs of a window that bends on the way does not lead to the target.
                        if (seed.endUT < arrivesUT + Math.Min(0.0, later) - 1.0)
                            continue;
                        string where = $"{fixture} launch {k} later={later.ToString("F0", IC)} at arrival {(at - arrives).ToString("F1", IC)}";
                        List<OrbitSegment> legs = MapRenderProbe.DrawnLegs(ship);
                        int covering = MapRenderProbe.FindCoveringOrbitSegmentIndex(legs, MapRenderProbe.ResolveSeamLookupUT(m.Unit, at, shift));
                        Assert.True(covering >= 0 && legs[covering].bodyName == "Sun", where + ": no leg");
                        int next = MapRenderProbe.FindCrossBodySuccessorIndex(legs, covering, "Sun");
                        // A new map orbit carries the epoch of the recorded clock for one frame (LCO-2 2026-12-25_1351).
                        foreach (double epochShift in new[] { shift, 0.0 })
                        {
                            string notRead = MapRenderProbe.ResolveSeamInstants(seed.epoch + epochShift, legs, covering, next, legs[next].startUT,
                                shift, at, seed, m.Unit, true, out double seamUT, out double liveSeamUT, out _, out _);
                            Assert.True(notRead == null, where + ": " + notRead);
                            // The planet is read when the ship gets there, and the ship at the end of its own arc.
                            Assert.InRange(liveSeamUT - arrives, -1.0, 1.0);
                            Assert.InRange(seamUT - epochShift - (arrivesUT + later), -1.0, 1.0);
                            string target = legs[next].bodyName;
                            Vector3d end = new Orbit(seed.inclination, seed.eccentricity, seed.semiMajorAxis, seed.longitudeOfAscendingNode,
                                seed.argumentOfPeriapsis, seed.meanAnomalyAtEpoch, seed.epoch + epochShift, m.World["Sun"]).getRelativePositionAtUT(seamUT);
                            double spheres = (end + m.World.BodyPos("Sun", liveSeamUT) - m.World.BodyPos(target, liveSeamUT)).magnitude
                                / m.World.Bodies.SoiRadius(target);
                            worst = Math.Max(worst, spheres);
                            Assert.True(spheres <= 1.005, where + $": {spheres.ToString("F3", IC)} spheres from {target}, epoch moved by {epochShift.ToString("F0", IC)}");
                        }
                        read++;
                    }
                }
                output.WriteLine($"{fixture} longer {longer} shorter {shorter} read {read} worst {worst.ToString("F4", IC)}");
                Assert.True(longer + shorter > 0 && read >= 3 * Launches);
            }
        }

        // The window whose even step is over leaves on its own path some days later: a loop switched on in between flies it.
        [Theory]
        [InlineData("moho-orbit-recorded")]
        [InlineData("dres-orbit-recorded")]
        public void ALoopSwitchedOnShortlyBeforeAWindowLeaves_TakesThatWindow(string fixture)
        {
            double launchUT = double.NaN, day = double.NaN;
            using (var m = new ReplayLaneModel(fixture))
            {
                WindowPaths paths = PathsOf(m);
                day = m.World.Bodies.RotationPeriod(m.Unit.ReaimPlan.Value.LaunchBody);
                for (long k = 1; k < 12 && double.IsNaN(launchUT); k++)
                    if (paths.At(k).Kind == WindowPathKind.NearTheRecordedTime && paths.At(k).DepartureOffsetSeconds > 4.0 * day)
                        launchUT = m.Unit.Launches.LaunchUT(k);
            }
            Assert.False(double.IsNaN(launchUT), "no window leaves after its even step");
            double on = launchUT - 2.5 * day;
            using (var m = new ReplayLaneModel(fixture, null, on))
            {
                double first = m.Unit.Launches.LaunchUT(0);
                output.WriteLine($"on={on.ToString("F1", IC)} window={launchUT.ToString("F1", IC)} first={first.ToString("F1", IC)} {PathsOf(m).Describe(0)}");
                Assert.InRange(first, on, launchUT + 1.5 * day);
                Assert.Equal(WindowPathKind.NearTheRecordedTime, PathsOf(m).At(0).Kind);
                Assert.True(m.Unit.Launches.LaunchUT(1) > m.Unit.Launches.EndUT(0));
            }
            // Once it has left, the next one is a window on.
            using (var m = new ReplayLaneModel(fixture, null, launchUT + 60.0 * day))
                Assert.True(m.Unit.Launches.LaunchUT(0) > launchUT + 0.5 * m.Unit.ReaimSchedule.Value.SynodicPeriodSeconds);
        }
    }
}
