using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Step 2a of the route destination lock (docs/dev/plans/plan-route-destination-lock.md
    /// gap 5, rung 4 and owner ruling Q6): a locked station that is a looped mission's only
    /// constraint builds a schedule anchored on that station (leftover 0 at every launch, never
    /// pending, the first station window at or after each run's due time), and nothing else
    /// changes: the flag off, an unlocked station, a supply route's backing mission and every
    /// two-constraint shape build exactly as before. Pure, no fixture.
    /// </summary>
    [Collection("Sequential")]
    public class LoneStationScheduleTests : IDisposable
    {
        private const double StationPeriod = 2000.0;
        private const double PadPeriod = 21600.0;
        private const double Bias = 37.5;
        private readonly List<string> logLines = new List<string>();

        public LoneStationScheduleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionPeriodicity.SuppressLogging = false;
            MissionLoopUnitBuilder.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            MissionPeriodicity.SuppressLogging = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        private sealed class PadBodies : IBodyInfo
        {
            public double RotationPeriod(string bodyName) => bodyName == "Kerbin" ? PadPeriod : double.NaN;
            public double OrbitPeriod(string bodyName) => bodyName == "Mun" ? 138984.38 : double.NaN;
            public string ReferenceBodyName(string bodyName) => bodyName == "Mun" ? "Kerbin" : null;
            public double SoiRadius(string bodyName) => bodyName == "Mun" ? 2429559.1 : 8.4e7;
            public double Radius(string bodyName) => 6.0e5;
            public double OrbitalVelocity(string bodyName) => bodyName == "Mun" ? 542.5 : 9285.0;
            public double GravParameter(string bodyName) => bodyName == "Kerbin" ? 3.5316e12 : double.NaN;
            public bool TryGetVesselOrbit(
                uint vesselPid, string recordedVesselGuid,
                out double periodSeconds, out string orbitBodyName)
            {
                periodSeconds = double.NaN;
                orbitBodyName = null;
                return false;
            }
        }

        private static PhaseConstraint Station(bool locked = true, double bias = Bias,
            double period = StationPeriod, double tolerance = 5.0)
        {
            return new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin",
                PeriodSeconds = period, PhaseOffsetSeconds = 160.0, AnchorVesselPid = 2710513000u,
                StationLocked = locked,
                LivePhaseBiasSeconds = locked ? bias : 0.0,
                StationToleranceSeconds = locked ? tolerance : 0.0,
            };
        }

        private static PhaseConstraint Pad() => new PhaseConstraint
        {
            Kind = ConstraintKind.Rotation, BodyName = "Kerbin", PeriodSeconds = PadPeriod, PhaseOffsetSeconds = 0.0,
        };

        private static PhaseConstraint Mun() => new PhaseConstraint
        {
            Kind = ConstraintKind.Orbital, BodyName = "Mun", PeriodSeconds = 138984.38, PhaseOffsetSeconds = 21000.0,
        };

        private static MissionRelaunchSchedule BuildLone(
            double ut0, double floor, double minSpacing,
            IReadOnlyList<StationCommittedLaunch> committed = null, PhaseConstraint? station = null)
        {
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                new List<PhaseConstraint> { station ?? Station() }, Support.Supported, ut0, floor, new PadBodies(),
                out MissionRelaunchSchedule sched, minSpacing, "Kerbin",
                TransitedBodyRotationMode.Tight, null, committed, loneStation: true));
            Assert.NotNull(sched);
            return sched;
        }

        // The launches a schedule resolves, read the way the UI and the span clock walk it.
        private static List<double> Launches(MissionRelaunchSchedule sched, int count)
        {
            var list = new List<double>();
            double t = double.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                double next = sched.NextLaunchAfter(i == 0 ? double.NaN : t);
                Assert.False(double.IsNaN(next), "no launch after " + t.ToString("R", CultureInfo.InvariantCulture));
                list.Add(next);
                t = next;
            }
            return list;
        }

        // catches: the lone station not building a schedule, a launch off the live station's
        // grid (UT0 - bias + k * T), a non-zero leftover, or the pending state on a schedule that
        // has a station window every lap.
        [Fact]
        public void LoneLockedStation_BuildsAStationSchedule_OnTheLiveStationGrid_LeftoverZero()
        {
            const double ut0 = 640.41;
            const double floor = 4000.0;
            MissionRelaunchSchedule sched = BuildLone(ut0, floor, minSpacing: 318.14);

            Assert.True(sched.IsStationLocked);
            Assert.True(sched.IsLoneStation);
            Assert.False(sched.HasPhasingKnob);
            Assert.False(sched.IsPendingNoLaunch);
            Assert.True(double.IsNaN(sched.NoLaunchScannedUntilUT));
            Assert.True(sched.AllLaunchesWithinTolerance);

            double gridUT0 = ut0 - Bias;
            long firstK = (long)Math.Ceiling((floor - gridUT0) / StationPeriod);
            Assert.Equal(gridUT0 + firstK * StationPeriod, sched.FirstLaunchUT, 9);
            Assert.True(sched.FirstLaunchUT >= floor);
            Assert.True(sched.FirstLaunchUT - StationPeriod < floor, "the first launch is not the first window at the floor");

            // A spacing under one lap: one launch per station lap, every one on the grid.
            List<double> launches = Launches(sched, 40);
            for (int i = 0; i < launches.Count; i++)
            {
                Assert.Equal(gridUT0 + (firstK + i) * StationPeriod, launches[i], 6);
                Assert.True(sched.TryGetStationLeftoverSeconds(i, out double leftover));
                Assert.Equal(0.0, leftover);
            }
            Assert.False(sched.IsPendingNoLaunch);
            Assert.Equal(StationPeriod, sched.MinIntervalSeconds, 6);
            Assert.Equal(StationPeriod, sched.MaxIntervalSeconds, 6);

            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("lone station schedule: station=2710513000 T=2000.00s bias=37.50s")
                && l.Contains("leftover=0.00s "));
        }

        // catches: the owner's cap ruling R-1 read as a wait. On rung 4 (the lone station) a run
        // flies at the first station window at or after it is due: the previous launch plus the
        // spacing. A spacing of 3.4 laps flies on the 4th lap, never later; a due time exactly on
        // a window flies on it.
        [Fact]
        public void LoneStation_RunFliesAtTheFirstStationWindowAtOrAfterItsDueTime()
        {
            const double ut0 = 0.0;
            MissionRelaunchSchedule sched = BuildLone(ut0, floor: 1.0, minSpacing: 3.4 * StationPeriod);
            List<double> launches = Launches(sched, 12);
            for (int i = 1; i < launches.Count; i++)
            {
                double due = launches[i - 1] + 3.4 * StationPeriod;
                Assert.True(launches[i] >= due - 1e-6);
                Assert.True(launches[i] - StationPeriod < due, "launch " + i + " waited a whole lap past its due time");
                Assert.Equal(4.0 * StationPeriod, launches[i] - launches[i - 1], 6);
            }

            // Due exactly on a window (spacing = whole laps): that window, not the next.
            MissionRelaunchSchedule whole = BuildLone(ut0, floor: 1.0, minSpacing: 2.0 * StationPeriod);
            List<double> w = Launches(whole, 6);
            for (int i = 1; i < w.Count; i++)
                Assert.Equal(2.0 * StationPeriod, w[i] - w[i - 1], 6);

            // A floor exactly on a window takes it.
            double onWindow = ut0 - Bias + 7 * StationPeriod;
            Assert.Equal(onWindow, BuildLone(ut0, onWindow, 0.0).FirstLaunchUT, 9);
        }

        // catches: the pending state on a lone station schedule after a far query (the rolling
        // horizon of a strict search, which a lone station never enters), or an active-launch
        // resolve that disagrees with the stepped walk.
        [Fact]
        public void LoneStation_NeverPending_FarQueryEqualsTheSteppedWalk()
        {
            MissionRelaunchSchedule far = BuildLone(100.0, 500.0, 2500.0);
            MissionRelaunchSchedule stepped = BuildLone(100.0, 500.0, 2500.0);
            double farUT = 500.0 + 3000.0 * StationPeriod;
            Assert.True(far.TryResolveActiveLaunch(farUT, out double farLaunch, out long farCycle));
            Assert.False(far.IsPendingNoLaunch);

            List<double> walk = Launches(stepped, (int)farCycle + 2);
            Assert.Equal(walk[(int)farCycle], farLaunch, 6);
            Assert.True(walk[(int)farCycle + 1] > farUT);
            Assert.True(far.TryGetStationLeftoverSeconds(farCycle, out double leftover));
            Assert.Equal(0.0, leftover);
            Assert.Equal(walk[(int)farCycle + 1], far.NextLaunchAfter(farUT), 6);
        }

        // catches: a rebuild moving a launch the previous build announced (the commitment), or
        // keeping one a re-read moved off the station's grid. The lone schedule publishes its
        // build prefix (here the first launch; every later launch follows from it by the
        // spacing), and a rebuild keeps it and so every launch after it.
        [Fact]
        public void LoneStation_Commitment_KeepsAnnouncedLaunches_ReleasesAMovedGrid()
        {
            MissionRelaunchSchedule first = BuildLone(0.0, 1000.0, 2500.0);
            List<double> announced = Launches(first, 5);
            var committed = new List<StationCommittedLaunch>(first.ResolvedStationLaunches);
            Assert.Single(committed);
            Assert.Equal(announced[0], committed[0].LaunchUT, 9);

            MissionRelaunchSchedule same = BuildLone(0.0, 1000.0, 2500.0, committed);
            List<double> again = Launches(same, 5);
            for (int i = 0; i < 5; i++)
                Assert.Equal(announced[i], again[i], 9);
            Assert.Equal(committed.Count, same.CommittedLaunchesKept);

            // A rebuild whose floor came earlier keeps the announced launches (without the
            // commitment it would launch at the earlier floor's window).
            MissionRelaunchSchedule late = BuildLone(0.0, 9000.0, 2500.0);
            List<double> lateLaunches = Launches(late, 5);
            var lateCommitted = new List<StationCommittedLaunch>(late.ResolvedStationLaunches);
            Assert.NotEqual(lateLaunches[0], BuildLone(0.0, 1000.0, 2500.0).FirstLaunchUT, 3);
            MissionRelaunchSchedule earlier = BuildLone(0.0, 1000.0, 2500.0, lateCommitted);
            Assert.Equal(lateCommitted.Count, earlier.CommittedLaunchesKept);
            List<double> kept = Launches(earlier, 5);
            for (int i = 0; i < 5; i++)
                Assert.Equal(lateLaunches[i], kept[i], 9);

            // The station re-read 0.4 s further ahead: the grid moved by 0.4 s, so every
            // announced launch is off it and released, and the new launches are on the new grid.
            MissionRelaunchSchedule moved = BuildLone(0.0, 1000.0, 2500.0, committed, Station(bias: Bias + 0.4));
            List<double> rebuilt = Launches(moved, 5);
            Assert.Equal(0, moved.CommittedLaunchesKept);
            for (int i = 0; i < 5; i++)
                Assert.Equal(announced[i] - 0.4, rebuilt[i], 6);
        }

        // The cached iteration the lone schedule ran before its closed form, verbatim (the first
        // launch at the floor, then each launch the first station window at or after the
        // previous one plus the spacing): the reference the closed form must equal launch for
        // launch.
        private static List<double> IteratedGrid(
            double ut0, double bias, double period, double floor, double spacing, int count)
        {
            double g = ut0 - bias;
            long k = (long)Math.Ceiling((floor - g) / period - 1e-6);
            if (k < 1)
                k = 1;
            var list = new List<double>(count) { g + k * period };
            for (int i = 1; i < count; i++)
            {
                long throttleK = (long)Math.Ceiling((list[i - 1] + spacing - g) / period - 1e-9);
                k = Math.Max(k + 1, throttleK);
                list.Add(g + k * period);
            }
            return list;
        }

        private static readonly (double ut0, double bias, double period, double floor, double spacing)[] GridShapes =
        {
            (640.41, -0.18, 2000.0, 4000.0, 318.14),           // the review repro (one launch per lap)
            (0.0, 37.5, 2000.0, 1.0, 3.4 * 2000.0),            // a run every 4th lap
            (0.0, 37.5, 2000.0, 1.0, 2.0 * 2000.0),            // spacing exactly whole laps
            (4386.01, 12.3, 1957.13, 4201.57, 0.0),            // no spacing
            (1.5e7, 88.0, 1997.26, 1.6e7, 2.0 * 1997.26),      // a late game, whole-lap spacing
            (100.0, -500.0, 5400.7, 100.0, 5400.7 * 0.999),    // spacing just under a lap
        };

        // catches: the closed form moving any launch the cached schedule resolved (inside the
        // old 8192-launch cache every launch, index and interval is byte-identical), for a
        // fresh build and for a rebuild that keeps the previous build's launches.
        [Fact]
        public void LoneStation_ClosedForm_ByteIdenticalToTheIteratedGrid_ForTheFirst8192Launches()
        {
            const int count = MissionPeriodicity.MaxScheduleSteps;
            MissionPeriodicity.SuppressLogging = true;
            foreach (var shape in GridShapes)
            {
                List<double> reference = IteratedGrid(
                    shape.ut0, shape.bias, shape.period, shape.floor, shape.spacing, count);
                PhaseConstraint station = Station(bias: shape.bias, period: shape.period);
                MissionRelaunchSchedule fresh = BuildLone(shape.ut0, shape.floor, shape.spacing, null, station);
                var committed = new List<StationCommittedLaunch>(fresh.ResolvedStationLaunches);
                MissionRelaunchSchedule rebuilt = BuildLone(
                    shape.ut0, shape.floor, shape.spacing, committed, station);
                foreach (MissionRelaunchSchedule sched in new[] { fresh, rebuilt })
                {
                    string name = "shape ut0=" + shape.ut0.ToString("R", CultureInfo.InvariantCulture)
                        + " T=" + shape.period.ToString("R", CultureInfo.InvariantCulture);
                    Assert.Equal(reference[0], sched.FirstLaunchUT);
                    double min = double.PositiveInfinity, max = double.NegativeInfinity;
                    for (int i = 1; i <= 8; i++)
                    {
                        double gap = reference[i] - reference[i - 1];
                        min = Math.Min(min, gap);
                        max = Math.Max(max, gap);
                    }
                    Assert.Equal(min, sched.MinIntervalSeconds);
                    Assert.Equal(max, sched.MaxIntervalSeconds);
                    Assert.Equal((reference[8] - reference[0]) / 8, sched.AverageIntervalSeconds);
                    Assert.Equal(reference[0], sched.NextLaunchAfter(double.NaN));
                    for (int i = 1; i < count; i++)
                    {
                        double next = sched.NextLaunchAfter(reference[i - 1]);
                        Assert.True(reference[i] == next, name + " launch " + i + ": " +
                            reference[i].ToString("R", CultureInfo.InvariantCulture) + " != " +
                            next.ToString("R", CultureInfo.InvariantCulture));
                    }
                    for (int i = 0; i < count; i++)
                    {
                        Assert.True(sched.TryGetLaunchUT(i, out double launchUT));
                        Assert.True(reference[i] == launchUT, name + " TryGetLaunchUT " + i);
                        Assert.True(sched.TryResolveActiveLaunch(reference[i], out double active, out long idx));
                        Assert.True(idx == i && active == reference[i], name + " active at launch " + i);
                        if (i > 0)
                        {
                            double mid = 0.5 * (reference[i - 1] + reference[i]);
                            Assert.True(sched.TryResolveActiveLaunch(mid, out active, out idx));
                            Assert.True(idx == i - 1 && active == reference[i - 1], name + " active before launch " + i);
                        }
                        Assert.True(sched.TryGetStationLeftoverSeconds(i, out double leftover));
                        Assert.Equal(0.0, leftover);
                    }
                    Assert.True(sched.AllLaunchesWithinTolerance);
                    Assert.Equal(0.0, sched.WorstResidualSeconds);
                }
                Assert.Equal(committed.Count, rebuilt.CommittedLaunchesKept);
            }
        }

        // catches: the lone schedule stopping after 8192 launches (the cached schedule's safety
        // cap, about 1.7 Kerbin years of one launch per lap): past it the active launch stayed
        // the last cached one, the span clock sat in the inter-cycle tail for good and the next
        // launch read NaN ("not aligned").
        [Fact]
        public void LoneStation_PastTheOldCap_KeepsLaunching_AndTheSpanClockLoops()
        {
            const double ut0 = 640.41, floor = 4000.0, spanStart = 640.41, spanEnd = 958.55;
            foreach (double spacing in new[] { 318.14, 3.4 * StationPeriod })
            {
                PhaseConstraint station = Station(bias: -0.18);
                MissionRelaunchSchedule sched = BuildLone(ut0, floor, spacing, null, station);
                double g = ut0 + 0.18;
                long k0 = (long)Math.Ceiling((floor - g) / StationPeriod - 1e-6);
                long step = spacing < StationPeriod ? 1 : 4;
                Assert.Equal(g + k0 * StationPeriod, sched.FirstLaunchUT, 9);
                foreach (long laps in new[] { 8200L, 10000L, 100000L, 1000000L })
                {
                    double q = floor + laps * StationPeriod;
                    long expectIdx = (long)Math.Floor((q - sched.FirstLaunchUT) / (step * StationPeriod));
                    double expectLaunch = g + (k0 + expectIdx * step) * StationPeriod;
                    Assert.True(sched.TryResolveActiveLaunch(q, out double launchUT, out long idx));
                    Assert.Equal(expectIdx, idx);
                    Assert.True(idx >= MissionPeriodicity.MaxScheduleSteps || laps < 8192 * step,
                        "the query is past the old cache");
                    Assert.Equal(expectLaunch, launchUT, 6);
                    Assert.True(launchUT <= q && q - launchUT < step * StationPeriod);
                    double next = sched.NextLaunchAfter(q);
                    Assert.False(double.IsNaN(next), "no next launch after lap " + laps);
                    Assert.True(next > q);
                    Assert.Equal(launchUT + step * StationPeriod, next, 6);
                    Assert.True(sched.TryGetLaunchUT(idx + 1, out double nextByIndex));
                    Assert.Equal(next, nextByIndex);
                    Assert.True(sched.TryGetStationLeftoverSeconds(idx, out double leftover));
                    Assert.Equal(0.0, leftover);

                    // The span clock plays the launch from its start, parks in the tail after
                    // the span, and plays the next launch from its start again.
                    GhostPlaybackLogic.SpanLoopFrame playing = GhostPlaybackLogic.ComputeSpanLoopFrame(
                        launchUT + 100.0, sched.FirstLaunchUT, spanStart, spanEnd, spacing, sched);
                    Assert.True(playing.Resolved);
                    Assert.False(playing.IsInInterCycleTail);
                    Assert.Equal(idx, playing.CycleIndex);
                    Assert.Equal(spanStart + 100.0, playing.LoopUT, 6);
                    GhostPlaybackLogic.SpanLoopFrame tail = GhostPlaybackLogic.ComputeSpanLoopFrame(
                        launchUT + 500.0, sched.FirstLaunchUT, spanStart, spanEnd, spacing, sched);
                    Assert.True(tail.IsInInterCycleTail);
                    GhostPlaybackLogic.SpanLoopFrame again = GhostPlaybackLogic.ComputeSpanLoopFrame(
                        next + 10.0, sched.FirstLaunchUT, spanStart, spanEnd, spacing, sched);
                    Assert.True(again.Resolved);
                    Assert.False(again.IsInInterCycleTail);
                    Assert.Equal(idx + 1, again.CycleIndex);
                    Assert.Equal(spanStart + 10.0, again.LoopUT, 6);
                }
            }
            Assert.DoesNotContain(logLines, l => l.Contains("reached MaxScheduleSteps"));
        }

        // catches: the lone branch reaching a shape that is not one locked station.
        [Fact]
        public void IsLoneStationConstraint_TruthTable()
        {
            Assert.True(MissionPeriodicity.IsLoneStationConstraint(new[] { Station() }));
            Assert.False(MissionPeriodicity.IsLoneStationConstraint(null));
            Assert.False(MissionPeriodicity.IsLoneStationConstraint(new PhaseConstraint[0]));
            Assert.False(MissionPeriodicity.IsLoneStationConstraint(new[] { Station(locked: false) }));
            Assert.False(MissionPeriodicity.IsLoneStationConstraint(new[] { Station(period: double.NaN) }));
            Assert.False(MissionPeriodicity.IsLoneStationConstraint(new[] { Station(period: 0.0) }));
            Assert.False(MissionPeriodicity.IsLoneStationConstraint(new[] { Station(bias: double.NaN) }));
            Assert.False(MissionPeriodicity.IsLoneStationConstraint(new[] { Station(), Pad() }));
            Assert.False(MissionPeriodicity.IsLoneStationConstraint(new[] { Pad() }));
            PhaseConstraint lockedOrbital = Mun();
            lockedOrbital.StationLocked = true;
            Assert.False(MissionPeriodicity.IsLoneStationConstraint(new[] { lockedOrbital }));
        }

        // catches: a supply route's backing mission taking the lone schedule in step 2a (its
        // cursors count the station-period cadence until the route ladder), or a player
        // mission not taking it.
        [Fact]
        public void ShouldBuildLoneStationSchedule_PlayerMissionsOnly()
        {
            var lone = new List<PhaseConstraint> { Station() };
            var player = new Mission("m1", "t1", "Loopy");
            var backing = new Mission("route-ab" + StationLoopCancel.RouteBackingIdSuffix, "t1", "A to B");
            Assert.True(MissionLoopUnitBuilder.ShouldBuildLoneStationSchedule(player, lone));
            Assert.False(MissionLoopUnitBuilder.ShouldBuildLoneStationSchedule(backing, lone));
            Assert.False(MissionLoopUnitBuilder.ShouldBuildLoneStationSchedule(null, lone));
            Assert.False(MissionLoopUnitBuilder.ShouldBuildLoneStationSchedule(
                player, new List<PhaseConstraint> { Station(locked: false) }));
            Assert.False(MissionLoopUnitBuilder.ShouldBuildLoneStationSchedule(
                player, new List<PhaseConstraint> { Pad(), Station() }));
        }

        // A one-line digest of everything a schedule resolves over its first launches: the
        // query surface every consumer reads.
        private static string Digest(MissionRelaunchSchedule s, int count)
        {
            if (s == null)
                return "none";
            var ic = CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append("first=").Append(s.FirstLaunchUT.ToString("R", ic))
                .Append(" min=").Append(s.MinIntervalSeconds.ToString("R", ic))
                .Append(" avg=").Append(s.AverageIntervalSeconds.ToString("R", ic))
                .Append(" max=").Append(s.MaxIntervalSeconds.ToString("R", ic))
                .Append(" locked=").Append(s.IsStationLocked)
                .Append(" lone=").Append(s.IsLoneStation)
                .Append(" pending=").Append(s.IsPendingNoLaunch)
                .Append(" knob=").Append(s.HasPhasingKnob);
            if (s.IsPendingNoLaunch)
                return sb.ToString();
            double t = double.NaN;
            for (int i = 0; i < count; i++)
            {
                double next = s.NextLaunchAfter(t);
                if (double.IsNaN(next))
                    break;
                sb.Append(" L").Append(i.ToString(ic)).Append('=').Append(next.ToString("R", ic));
                if (s.TryGetStationLeftoverSeconds(i, out double left))
                    sb.Append('/').Append(left.ToString("R", ic));
                if (s.TryGetLaunchTiming(i, out LaunchTimingEntry e))
                    sb.Append("/k").Append(e.KeptRevs.ToString(ic));
                t = next;
            }
            sb.Append(" within=").Append(s.AllLaunchesWithinTolerance)
                .Append(" worst=").Append(s.WorstResidualSeconds.ToString("R", ic));
            return sb.ToString();
        }

        private static string BuildDigest(List<PhaseConstraint> constraints, bool loneStation,
            PhasingKnobInput knob = null, TransitedBodyRotationMode mode = TransitedBodyRotationMode.Tight)
        {
            bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, 0.0, 100.0, new PadBodies(),
                out MissionRelaunchSchedule sched, 3000.0, "Kerbin", mode, knob, null, loneStation);
            return ok + " " + Digest(sched, 12);
        }

        // catches: the lone flag changing any unit that is not a lone locked station. Every
        // existing schedule shape (pad + Mun, pad + station locked and unlocked, the station as
        // the anchor, a pending station lock, pad + station with the phasing knob, a lone
        // unlocked station, a lone pad, no constraint) builds the same schedule, launch for
        // launch, with the flag on and off.
        [Fact]
        public void EveryOtherShape_ByteIdenticalWithTheFlagOnAndOff()
        {
            var knob = new PhasingKnobInput
            {
                RunStartUT = 100.0, RunEndUT = 1350.0, PeriodSeconds = 200.0, RecordedRevs = 5,
                StaticCuts = new List<GhostPlaybackLogic.LoopCut>(), SpanSeconds = 2000.0,
            };
            var shapes = new List<(string name, Func<List<PhaseConstraint>> make, PhasingKnobInput knob)>
            {
                ("pad+mun", () => new List<PhaseConstraint> { Pad(), Mun() }, null),
                ("pad+station-unlocked", () => new List<PhaseConstraint> { Pad(), Station(locked: false) }, null),
                ("pad+station-locked", () => new List<PhaseConstraint> { Pad(), Station(bias: 0.0, tolerance: 400.0) }, null),
                ("pad+station-pending", () => new List<PhaseConstraint> { Pad(), Station(bias: 200.0, tolerance: 1.0) }, null),
                ("station-anchor+pad", () =>
                {
                    PhaseConstraint wide = Pad();
                    wide.PeriodSeconds = 3601.0;
                    return new List<PhaseConstraint> { wide, Station(bias: 123.0, tolerance: 1.0) };
                }, null),
                ("pad+station-knob", () =>
                {
                    PhaseConstraint s = Station(bias: 200.0, tolerance: 5.0);
                    s.PhaseOffsetSeconds = 1500.0;
                    return new List<PhaseConstraint> { Pad(), s };
                }, knob),
                ("lone-unlocked", () => new List<PhaseConstraint> { Station(locked: false) }, null),
                ("lone-pad", () => new List<PhaseConstraint> { Pad() }, null),
                ("none", () => new List<PhaseConstraint>(), null),
            };
            foreach (var shape in shapes)
            {
                string off = BuildDigest(shape.make(), false, shape.knob);
                string on = BuildDigest(shape.make(), true, shape.knob);
                Assert.True(off == on, shape.name + ": off=" + off + " on=" + on);
            }
            // Drop mode filtering a transited rotation down to one locked station is not a lone
            // station (the guard reads the constraint list as given): unchanged too.
            PhaseConstraint munRotation = new PhaseConstraint
            {
                Kind = ConstraintKind.Rotation, BodyName = "Mun", PeriodSeconds = 138984.38, PhaseOffsetSeconds = 9000.0,
            };
            Assert.Equal(
                BuildDigest(new List<PhaseConstraint> { munRotation, Station() }, false, null, TransitedBodyRotationMode.Drop),
                BuildDigest(new List<PhaseConstraint> { munRotation, Station() }, true, null, TransitedBodyRotationMode.Drop));
            // And the lone locked station itself without the flag: no schedule, today's rule.
            Assert.StartsWith("False none", BuildDigest(new List<PhaseConstraint> { Station() }, false));
            Assert.StartsWith("True first=", BuildDigest(new List<PhaseConstraint> { Station() }, true));
        }
    }
}
