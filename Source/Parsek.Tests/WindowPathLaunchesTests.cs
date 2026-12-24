using System;
using System.Globalization;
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
        [InlineData("eve-orbit-recorded")]
        [InlineData("dres-orbit-recorded")]
        [InlineData("eeloo-orbit-recorded")]
        [InlineData("jool-fast-trip-recorded")]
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

        // The window whose even step is over leaves on its own path some days later: a loop switched on in between flies it.
        [Theory]
        [InlineData("moho-orbit-recorded")]
        [InlineData("dres-orbit-recorded")]
        [InlineData("eve-orbit-recorded")]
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
