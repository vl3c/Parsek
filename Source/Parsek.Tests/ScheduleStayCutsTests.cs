using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A supply route's docked time on the ground left out of a relaunch schedule
    /// (docs/dev/plans/plan-one-wait-schedule.md 4.5): the run starts later by what is left out before
    /// the flight, so every later instant is the one the schedule computes without it.
    /// The recorded run: docked on the ground 200..500, a parking coast 1100..2350, a locked station
    /// met at 2500, docked on the ground again 2600..2700, the end at 3000.
    /// </summary>
    [Collection("Sequential")]
    public class ScheduleStayCutsTests : IDisposable
    {
        private const double PadPeriod = 21600.0;
        private const double Span = 3000.0;
        private const double Station = 2500.0;
        private const double Lead = 300.0;
        private const double Tail = 100.0;

        public ScheduleStayCutsTests()
        {
            MissionPeriodicity.SuppressLogging = true;
        }

        public void Dispose()
        {
            MissionPeriodicity.SuppressLogging = false;
        }

        private static GhostPlaybackLogic.LoopCut Cut(double start, double seconds)
            => new GhostPlaybackLogic.LoopCut { StartUT = start, LengthSeconds = seconds };

        private static MissionRelaunchSchedule.StayCuts StayCuts()
            => new MissionRelaunchSchedule.StayCuts(new[] { Cut(200.0, Lead), Cut(2600.0, Tail) }, 1, Span);

        private static List<PhaseConstraint> PadAndStation(double bias)
        {
            return new List<PhaseConstraint>
            {
                new PhaseConstraint
                {
                    Kind = ConstraintKind.Rotation, BodyName = "Kerbin", PeriodSeconds = PadPeriod,
                },
                new PhaseConstraint
                {
                    Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin", PeriodSeconds = 2000.0,
                    PhaseOffsetSeconds = Station, AnchorVesselPid = 42, StationLocked = true,
                    LivePhaseBiasSeconds = bias, StationToleranceSeconds = 2000.0 * 3.0 / 360.0,
                },
            };
        }

        private static MissionRelaunchSchedule Build(bool knob, double bias, MissionRelaunchSchedule.StayCuts stayCuts, double spacing = 0.0)
        {
            PhasingKnobInput input = !knob ? null : new PhasingKnobInput
            {
                RunStartUT = 1100.0, RunEndUT = 2350.0, PeriodSeconds = 250.0, RecordedRevs = 5,
                StaticCuts = new List<GhostPlaybackLogic.LoopCut> { Cut(700.0, 150.0) }, SpanSeconds = Span,
            };
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                PadAndStation(bias), Support.Supported, 0.0, 5000.0, new RouteBodies(), out MissionRelaunchSchedule sched,
                spacing, "Kerbin", TransitedBodyRotationMode.Tight, input, stayCuts: stayCuts));
            Assert.Equal(knob, sched.HasPhasingKnob);
            Assert.True(sched.IsStationLocked);
            return sched;
        }

        private sealed class RouteBodies : IBodyInfo
        {
            public double RotationPeriod(string body) => PadPeriod;
            public double OrbitPeriod(string body) => double.NaN;
            public string ReferenceBodyName(string body) => null;
            public double SoiRadius(string body) => 8.4e7;
            public double Radius(string body) => 6.0e5;
            public double OrbitalVelocity(string body) => 9285.0;
            public double GravParameter(string body) => 3.5316e12;
            public bool TryGetVesselOrbit(uint pid, string guid, out double period, out string body)
            {
                period = double.NaN;
                body = null;
                return false;
            }
        }

        private static List<double> Launches(MissionRelaunchSchedule sched, int count)
        {
            var launches = new List<double>();
            double ut = 0.0;
            for (int i = 0; i < count; i++)
                launches.Add(ut = sched.NextLaunchAfter(ut));
            Assert.All(launches, l => Assert.False(double.IsNaN(l)));
            return launches;
        }

        private static double LoopUT(MissionRelaunchSchedule sched, double ut, out bool parked)
        {
            Assert.True(GhostPlaybackLogic.TryComputeSpanLoopUT(
                ut, 5000.0, 0.0, Span, Span, out double loopUT, out _, out parked, schedule: sched));
            return loopUT;
        }

        // The seconds from a launch of `sched` to the recorded instant `eventUT`.
        private static double After(MissionRelaunchSchedule sched, long launch, double eventUT)
        {
            sched.TryGetLaunchEventShiftSeconds(launch, eventUT, out double shift);
            return eventUT + shift;
        }

        // catches: a launch, a meeting or anything after the docked time moved by leaving it out; a
        // launch without its cuts (the clock reads only the launch's own entry); the cuts in another
        // order than the clock walks them.
        [Theory]
        [InlineData(false, 0.0)]
        [InlineData(false, 1203.0)]
        [InlineData(true, 0.0)]
        [InlineData(true, 1203.0)]
        public void FiftyLaunches_StartLater_AndMeetEverythingAtTheSameInstant(bool knob, double bias)
        {
            MissionRelaunchSchedule whole = Build(knob, bias, null);
            MissionRelaunchSchedule cut = Build(knob, bias, StayCuts());
            List<double> was = Launches(whole, 50);
            List<double> now = Launches(cut, 50);
            Assert.False(whole.CarriesStayCuts);
            Assert.True(cut.CarriesStayCuts);
            Assert.Equal(Station, cut.LastTimedEventUT);

            for (int i = 0; i < 50; i++)
            {
                Assert.Equal(was[i] + Lead, now[i], 6);
                foreach (double eventUT in new[] { 500.0, 1100.0, 2400.0, Station, 2600.0 })
                    Assert.Equal(was[i] + After(whole, i, eventUT), now[i] + After(cut, i, eventUT), 6);
                Assert.Equal(-Lead - Tail,
                    now[i] + After(cut, i, 2900.0) - (was[i] + After(whole, i, 2900.0)) - Lead, 6);

                Assert.True(cut.TryGetLaunchTiming(i, out LaunchTimingEntry entry));
                double wholeRun = whole.TryGetLaunchTiming(i, out LaunchTimingEntry e) ? e.EffectiveSpanSeconds : Span;
                Assert.Equal(wholeRun - Lead - Tail, entry.EffectiveSpanSeconds, 6);
                Assert.Equal(entry.Cuts.OrderBy(c => c.StartUT).Select(c => c.StartUT), entry.Cuts.Select(c => c.StartUT));
            }
        }

        // catches: the ghost at another place than today at any instant after the stop, a jump other
        // than the time left out, the station's leftover changed, or the orbit legs turned against
        // the body by the seconds left out.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Clock_AfterTheStop_ReadsWhatItReadsToday(bool knob)
        {
            MissionRelaunchSchedule whole = Build(knob, 1203.0, null);
            MissionRelaunchSchedule cut = Build(knob, 1203.0, StayCuts());
            List<double> launches = Launches(whole, 12);
            for (int i = 0; i < launches.Count; i++)
            {
                double launch = launches[i];
                Assert.True(whole.TryGetStationLeftoverSeconds(i, out double leftover));
                Assert.True(cut.TryGetStationLeftoverSeconds(i, out double leftoverCut));
                Assert.Equal(leftover, leftoverCut, 9);

                // The drive to the stop and the kept pause: later by the time left out.
                for (double t = 1.0; t < 200.0; t += 7.0)
                    Assert.Equal(t, LoopUT(cut, launch + Lead + t, out _), 6);
                Assert.InRange(LoopUT(cut, launch + 500.0 + 1e-3, out _), 500.0, 500.01);

                // The shift accessor models the knob's laps, not its own lap cut at 700.
                double toTail = After(whole, i, 2600.0) - (knob ? 150.0 : 0.0);
                for (double t = 500.5; t < toTail; t += 13.0)
                {
                    double at = LoopUT(whole, launch + t, out _);
                    Assert.Equal(at, LoopUT(cut, launch + t, out _), 6);
                    Assert.Equal(
                        GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(whole, 0, 0, launch + t, launch, at, 0.0),
                        GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(cut, 0, 0, launch + t, launch + Lead, at, 0.0), 6);
                }
                // The later stop only ends the run sooner.
                Assert.Equal(2800.0, LoopUT(cut, launch + toTail + 100.0, out bool parked), 6);
                Assert.False(parked);
                Assert.Equal(Span, LoopUT(cut, launch + toTail + 301.0, out parked), 6);
                Assert.True(parked);
            }
        }

        // catches: a schedule nobody handed cuts to answering differently than before.
        [Fact]
        public void WithoutCuts_NothingIsAdded()
        {
            MissionRelaunchSchedule plain = Build(false, 1203.0, null);
            double first = plain.FirstLaunchUT;
            Assert.False(plain.TryGetLaunchTiming(0, out _));
            Assert.False(plain.TryGetLaunchEventShiftSeconds(0, 2900.0, out double shift));
            Assert.Equal(0.0, shift);
            Assert.Equal(0.0, plain.StayCutSecondsBefore(2900.0));
            Assert.Equal(
                GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(first + 700.1, first, 700.0, 0.0),
                GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(plain, 0, 0, first + 700.1, first, 700.0, 0.0));
            Assert.False(Build(true, 1203.0, StayCuts()).TryGetLaunchTiming(-1, out _));
            Assert.False(Build(false, 1203.0, StayCuts()).TryGetLaunchTiming(-1, out _));
            Assert.False(Build(false, 1203.0, StayCuts()).TryGetLaunchTiming(long.MaxValue, out _));
        }

        // catches: the time left out counted whole for an instant inside it.
        [Theory]
        [InlineData(200.0, 0.0)]
        [InlineData(350.0, 150.0)]
        [InlineData(500.0, 300.0)]
        [InlineData(2650.0, 350.0)]
        [InlineData(3000.0, 400.0)]
        public void TimeLeftOutBefore_AnInstant(double ut, double seconds)
        {
            Assert.Equal(seconds, Build(false, 0.0, StayCuts()).StayCutSecondsBefore(ut), 9);
        }

        // catches: a wait left out before something the schedule times, one on a ladder, or one taken
        // while the timed instants are not known.
        [Fact]
        public void Refusals()
        {
            var cuts = new[] { Cut(200.0, 300.0), Cut(2600.0, 100.0) };
            string Refuse(int lead, double timed, bool ladder = false)
                => MissionRelaunchSchedule.StayCuts.Refuse(cuts, lead, ladder, timed, 0.0, Span);
            Assert.Null(Refuse(1, Station));
            Assert.Null(Refuse(1, 2600.0));
            Assert.Null(Refuse(2, double.NaN));
            Assert.Null(Refuse(0, double.NegativeInfinity));
            Assert.Equal(MissionRelaunchSchedule.StayCuts.RefusalTimedLater, Refuse(0, Station));
            Assert.Equal(MissionRelaunchSchedule.StayCuts.RefusalTimedLater, Refuse(1, 2601.0));
            Assert.Equal(MissionRelaunchSchedule.StayCuts.RefusalTimedLater, Refuse(1, double.NaN));
            Assert.Equal(MissionRelaunchSchedule.StayCuts.RefusalLadder, Refuse(1, Station, ladder: true));
            Assert.Equal(MissionRelaunchSchedule.StayCuts.RefusalInvalid,
                MissionRelaunchSchedule.StayCuts.Refuse(cuts, 1, false, Station, 300.0, Span));
        }
    }
}
