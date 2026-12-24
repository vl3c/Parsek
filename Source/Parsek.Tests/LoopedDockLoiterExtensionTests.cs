using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;
using L = Parsek.Tests.LoopedDockFlightFixTests;

namespace Parsek.Tests
{
    /// <summary>
    /// The looped station dock on the real harness fixtures with the phasing knob's loiter
    /// extension (todo LOOPED-DOCK-LIVE-STATION, the LSD-1 / LSD-2 flights of 874219eba). Both
    /// station-locked launches keep extra parking revs (LSD-2 launch#0 d=9, LSD-1 d=3): the loop
    /// clock plays the last parking rev d more times, so it runs d * T_park (1915.86 s per rev)
    /// behind launch + (recorded UT - span start) from the wrapped rev on. That is the intended
    /// wait (the station lock's leftover counts it), and the ghost meets the live station on
    /// time; the approach (lead, hand-over, final) runs once, on the pass that meets it.
    /// </summary>
    [Collection("Sequential")]
    public class LoopedDockLoiterExtensionTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();

        private const string Lsd2Tree = "8c677bba0ec04e558c6ebec4ad8c3c9f";
        private const string Lsd1Tree = "55111233ca554938af70def7a82db7a5";
        private const uint StationPid = 3620499050u;

        public LoopedDockLoiterExtensionTests(ITestOutputHelper output)
        {
            this.output = output;
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            // These cells are about the launch windows and the laps the phasing knob adds, which a
            // launch from the ground that turns onto the station's pass has no use for.
            StationLadder.GroundLaunchesTurnForTesting = false;
            StationLaunchCommitment.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        public void Dispose()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            StationLadder.GroundLaunchesTurnForTesting = null;
            StationLaunchCommitment.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        private GhostPlaybackLogic.LoopUnit BuildUnit(L.LoadedFixture f, string treeId)
        {
            var mission = new Mission("fx", treeId, "BDock Loop")
            {
                LoopPlayback = true,
                LoopTimeUnit = LoopTimeUnit.Auto,
                LoopAnchorUT = f.SaveUT,
            };
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            Assert.Equal(1, set.Count);
            foreach (var kv in set.UnitsByOwner)
                return kv.Value;
            return default(GhostPlaybackLogic.LoopUnit);
        }

        private static GhostPlaybackLogic.SpanLoopFrame Clock(in GhostPlaybackLogic.LoopUnit unit, double ut)
            => GhostPlaybackLogic.ComputeSpanLoopFrame(
                ut, unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds,
                unit.RelaunchSchedule, unit.LoiterCuts, unit.ArrivalHoldSeconds, unit.ArrivalHoldAtUT,
                unit.ArrivalAlignPeriodSeconds, unit.LaunchBodyRotationPeriodSeconds, unit.LaunchHoldEngaged,
                unit.RecordedSoiExitUT, unit.ArrivalJointSecondaryPeriodSeconds,
                unit.ArrivalJointSecondaryToleranceSeconds, unit.ArrivalJointMaxWholeHoldPeriods);

        private struct Transition
        {
            internal StationApproachStretch From, To;
            internal double Rel;
            internal double LoopUT;
        }

        // Walks the first cycle in quarter seconds (launch to the span end): the stretch
        // transitions and the largest skew step (a skew that restarts at an extension wrap jumps
        // there). Every drawn UT is the loop clock plus the skew, give or take whole parking
        // revs (the wrap the skewed instant crossed), and the body-fixed shift follows it.
        private static List<Transition> WalkCycle(in GhostPlaybackLogic.LoopUnit unit, double launch,
            out double maxSkewStep, out double dockedRel)
        {
            var transitions = new List<Transition>();
            maxSkewStep = 0.0;
            dockedRel = double.NaN;
            StationApproachStretch prev = StationApproachStretch.None;
            double prevSkew = double.NaN;
            double tPark = unit.RelaunchSchedule.TryGetLaunchTiming(0, out LaunchTimingEntry wrapTiming)
                ? wrapTiming.Inserts[0].LapSeconds : double.NaN;
            double end = unit.RelaunchSchedule.TryGetLaunchTiming(0, out LaunchTimingEntry t)
                ? t.EffectiveSpanSeconds : unit.SpanEndUT - unit.SpanStartUT;
            for (double rel = 0.0; rel <= end; rel += 0.25)
            {
                GhostPlaybackLogic.SpanLoopFrame clock = Clock(unit, launch + rel);
                Assert.True(clock.Resolved);
                LoopStationApproachFrame frame = GhostPlaybackEngine.ResolveStationApproachFrame(
                    unit, unit.StationApproach.CarrierIndex, launch + rel, clock.LoopUT);
                if (frame.Stretch != prev)
                {
                    transitions.Add(new Transition { From = prev, To = frame.Stretch, Rel = rel, LoopUT = clock.LoopUT });
                    if (frame.Stretch == StationApproachStretch.Docked && double.IsNaN(dockedRel))
                        dockedRel = rel;
                    prev = frame.Stretch;
                }
                if (frame.Stretch == StationApproachStretch.Docked)
                    continue;
                if (!double.IsNaN(prevSkew))
                {
                    double step = Math.Abs(frame.SkewSeconds - prevSkew);
                    if (step > maxSkewStep)
                        maxSkewStep = step;
                }
                prevSkew = frame.SkewSeconds;
                double wrap = frame.PositionUT - clock.LoopUT - frame.SkewSeconds;
                Assert.Equal(wrap, frame.WrapSeconds, 6);
                if (Math.Abs(wrap) > 1e-6)
                    Assert.Equal(0.0, Math.Abs(Math.IEEERemainder(wrap, tPark)), 6);
            }
            return transitions;
        }

        private static string Describe(List<Transition> ts)
            => string.Join("; ", ts.Select(t => t.From + "->" + t.To + " @rel "
                + t.Rel.ToString("F2", CultureInfo.InvariantCulture) + " loopUT "
                + t.LoopUT.ToString("F2", CultureInfo.InvariantCulture)));

        // The live station's signed phase (seconds, in (-P/2, P/2]) against the ghost at recorded
        // instant `recordedUT` drawn at absolute `absUT`: 0 = the station is where it was recorded
        // relative to the ghost. From the build's StationMeeting line (the live pass of the
        // recorded meeting point and the live period).
        private double StationPhaseAgainstGhost(double recordedUT, double absUT)
        {
            string line = logLines.Last(l => l.Contains("StationMeeting:"));
            Match m = Regex.Match(line, @"meeting=Kerbin@([0-9.]+) .*passUT=([0-9.]+) period=([0-9.]+)s");
            Assert.True(m.Success, line);
            double meetUT = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            double passUT = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            double period = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            return MissionPeriodicity.SignedPhaseWrap(absUT - (passUT + (recordedUT - meetUT)), period);
        }

        private sealed class LiveStation : IStationApproachLiveQuery
        {
            public bool IsStationLive(LoopStationApproachPlan plan, double frameUT) => true;
        }

        // catches: the map and Tracking Station icon of the docking ship passing the dock the
        // launch's leftover away from the live station (3.34 s and 5.73 s here, about 8 and 13 km),
        // on the real recordings with the knob's extra parking laps.
        [Theory]
        [InlineData("bdock-recorded", Lsd2Tree, true)]
        [InlineData("bdock-relative-recorded", Lsd1Tree, false)]
        public void MapClock_TheShipMeetsTheLiveStation(string leaf, string treeId, bool pinStation)
        {
            L.LoadedFixture f = L.Load(leaf, treeId);
            Assert.True(f != null, "the committed fixture " + leaf + " must be found");
            if (pinStation)
                L.SetStation(f, StationPid, 1997.26, 0.0, f.Source.Live[StationPid]);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, treeId);
            double launch = unit.RelaunchSchedule.NextLaunchAfter(f.SaveUT);
            Assert.True(unit.RelaunchSchedule.TryGetLaunchTiming(0, out LaunchTimingEntry timing));
            LoopStationApproachPlan plan = unit.StationApproach;
            var owner = new Dictionary<int, int>();
            foreach (int m in unit.MemberIndices)
                owner[m] = unit.OwnerIndex;
            var set = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { unit.OwnerIndex, unit } }, owner);
            Recording carrier = f.Committed[plan.CarrierIndex];

            double worst = 0.0;
            int drawn = 0;
            double Rel(double recorded) => recorded - unit.SpanStartUT + GhostPlaybackLogic.TotalInsertLength(timing.Inserts);
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = new LiveStation();
            try
            {
                for (double rel = Rel(plan.MeetingUT) + 10.0 - (plan.MeetingUT >= plan.DockUT ? 60.0 : 0.0);
                     rel < Rel(plan.DockUT); rel += 0.5)
                {
                    double ut = launch + rel;
                    double effUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                        plan.CarrierIndex, carrier.StartUT, carrier.EndUT, ut, set, out bool hidden);
                    if (hidden)
                        continue;
                    drawn++;
                    worst = Math.Max(worst, Math.Abs(StationPhaseAgainstGhost(effUT, ut)));
                }
            }
            finally
            {
                GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = null;
            }
            output.WriteLine(leaf + " worst=" + worst.ToString("F3", CultureInfo.InvariantCulture)
                + " drawn=" + drawn.ToString(CultureInfo.InvariantCulture));
            Assert.True(drawn > 20, "drawn " + drawn);
            Assert.True(worst < 0.25, "station phase against the map ghost " + worst.ToString("R"));
        }

        // catches: the station lock of a timing-only recording (LSD-2) with no station velocity, so
        // only the miss distance decides whether the station has moved.
        [Fact]
        public void Lsd2_TheLockReadsTheStationSpeed()
        {
            L.LoadedFixture f = L.Load("bdock-recorded", Lsd2Tree);
            Assert.True(f != null, "the committed fixture bdock-recorded must be found");
            BuildUnit(f, Lsd2Tree);
            string line = logLines.Last(l => l.Contains("StationMeeting:"));
            output.WriteLine(line);
            Assert.Contains("source=relative", line);
            double speed = DockBranchStationConstraintTests.ParseSpeedDelta(line, out StationVelocitySource from);
            Assert.Equal(StationVelocitySource.SectionSamples, from);
            Assert.InRange(speed, 0.0, StationOrbitMatch.StationMoveToleranceSpeedMetersPerSecond);
        }

        // catches: a loop clock that drops the knob's loiter extension (the ghost a parking orbit
        // or more early at the station), and a timing-only approach whose skew restarts on each
        // pass of the wrapped rev (a drawn-UT jump at every wrap).
        [Fact]
        public void Lsd2_KnobExtension_LagsTheClockByWholeRevs_AndTheShipDocksOnTheStation()
        {
            L.LoadedFixture f = L.Load("bdock-recorded", Lsd2Tree);
            Assert.True(f != null, "the committed fixture bdock-recorded must be found");
            L.SetStation(f, StationPid, 1997.26, 0.0, f.Source.Live[StationPid]);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, Lsd2Tree);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            double launch = s.NextLaunchAfter(f.SaveUT);
            Assert.Equal(65039.35, launch, 2);
            Assert.True(s.TryGetLaunchTiming(0, out LaunchTimingEntry timing));
            Assert.Equal(12L, timing.KeptRevs); // R=3 recorded + d=9
            double tPark = timing.Inserts[0].LapSeconds;
            Assert.Equal(1915.86, tPark, 2);
            Assert.Equal(9.0 * tPark, GhostPlaybackLogic.TotalInsertLength(timing.Inserts), 6);
            Assert.True(s.TryGetStationLeftoverSeconds(0, out double leftover));
            Assert.Equal(3.34, leftover, 2);

            // The flight's stop at relaunchUt + 8640: one rev into the extension, loopUT 7115.21
            // (the flight read 7114.09 off its own reach UT), not 9031.07.
            Assert.Equal(7115.21, Clock(unit, launch + 8640.0).LoopUT, 2);
            Assert.Equal(launch + 8640.0 - unit.SpanStartUT + unit.SpanStartUT - tPark,
                Clock(unit, launch + 8640.0).LoopUT + launch - unit.SpanStartUT, 2);

            // The timeline the approach reads plays the clock's loopUT; any other loopUT (a
            // member drawn at another loop time) falls back to the recorded axis.
            GhostPlaybackLogic.LoopApproachTimeline tl = GhostPlaybackLogic.ResolveLaunchApproachTimeline(
                unit.Launches, launch + 8640.0, unit.SpanStartUT, unit.SpanEndUT, 7115.21);
            Assert.False(tl.Active); // 7115.21 is the rounded reading, off by more than 1 ms
            tl = GhostPlaybackLogic.ResolveLaunchApproachTimeline(
                unit.Launches, launch + 8640.0, unit.SpanStartUT, unit.SpanEndUT, Clock(unit, launch + 8640.0).LoopUT);
            Assert.True(tl.Active);
            Assert.Equal(unit.SpanStartUT + 8640.0, tl.NowUT, 6);

            List<Transition> ts = WalkCycle(unit, launch, out double maxSkewStep, out double dockedRel);
            string all = Describe(ts);
            output.WriteLine(all);
            Assert.True(ts.Count == 2, all);
            Assert.Equal(StationApproachStretch.Lead, ts[0].To);
            Assert.Equal(StationApproachStretch.Docked, ts[1].To);
            Assert.True(maxSkewStep < 0.01, "skew step " + maxSkewStep.ToString("R") + "; " + all);

            // The dock: recorded 8949.27 on the launch's timeline is launch + 8558.20 + 9 revs
            // = launch + 25800.93; the skewed clock docks the leftover earlier.
            double dockRel = unit.StationApproach.DockUT - unit.SpanStartUT + GhostPlaybackLogic.TotalInsertLength(timing.Inserts);
            Assert.Equal(25800.93, dockRel, 2);
            Assert.InRange(dockedRel, dockRel - leftover - 0.01, dockRel - leftover + 0.26);

            // At the dock instant the live station is where the recorded one was at the dock (the
            // lock's leftover, not a parking orbit, is what the skew absorbs).
            double unskewed = StationPhaseAgainstGhost(unit.StationApproach.DockUT, launch + dockRel);
            Assert.Equal(leftover, unskewed, 1);
            double skewed = StationPhaseAgainstGhost(unit.StationApproach.DockUT, launch + dockRel - leftover);
            Assert.True(Math.Abs(skewed) < 0.05, "station phase at the skewed dock " + skewed.ToString("R"));
        }

        // catches: a live approach whose lead ramp sits inside the wrapped rev (LSD-1: rampStart
        // 6487.49 in [5662.38, 7578.25)) running the lead on every pass and snapping the skew
        // back to 0 at each wrap, instead of once, on the pass that meets the station.
        [Fact]
        public void Lsd1_KnobExtension_RunsTheApproachOnceOnThePassThatMeetsTheStation()
        {
            L.LoadedFixture f = L.Load("bdock-relative-recorded", Lsd1Tree);
            Assert.True(f != null, "the committed fixture bdock-relative-recorded must be found");
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, Lsd1Tree);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            double launch = s.NextLaunchAfter(f.SaveUT);
            Assert.Equal(86587.75, launch, 2);
            Assert.True(s.TryGetLaunchTiming(0, out LaunchTimingEntry timing));
            Assert.Equal(6L, timing.KeptRevs); // R=3 + d=3
            Assert.Equal(3.0 * timing.Inserts[0].LapSeconds, GhostPlaybackLogic.TotalInsertLength(timing.Inserts), 6);
            Assert.True(s.TryGetStationLeftoverSeconds(0, out double leftover));
            Assert.Equal(-5.73, leftover, 2);
            LoopStationApproachPlan plan = unit.StationApproach;
            Assert.InRange(plan.RampStartUT, timing.Inserts[0].AtUT, timing.Inserts[0].AtUT + timing.Inserts[0].LapSeconds);

            // The flight's stop at relaunchUt + 8480: loopUT 6954.18, one rev behind.
            Assert.Equal(6954.18, Clock(unit, launch + 8480.0).LoopUT, 2);

            List<Transition> ts = WalkCycle(unit, launch, out double maxSkewStep, out _);
            string all = Describe(ts);
            output.WriteLine(all);
            double ext = GhostPlaybackLogic.TotalInsertLength(timing.Inserts);
            double Rel(double recorded) => recorded - unit.SpanStartUT + ext;
            Assert.True(ts.Count == 3, all);
            // Each transition is seen at the first 0.25 s walk step at or past its instant.
            Assert.Equal(StationApproachStretch.Lead, ts[0].To);
            Assert.InRange(ts[0].Rel, Rel(plan.RampStartUT) - 0.01, Rel(plan.RampStartUT) + 0.26);
            Assert.Equal(StationApproachStretch.HandOver, ts[1].To);
            Assert.InRange(ts[1].Rel, Rel(plan.MeetingUT - leftover) - 0.01, Rel(plan.MeetingUT - leftover) + 0.26);
            Assert.Equal(StationApproachStretch.Final, ts[2].To);
            Assert.InRange(ts[2].Rel, Rel(plan.HandOverEndUT - leftover) - 0.01, Rel(plan.HandOverEndUT - leftover) + 0.26);
            Assert.True(maxSkewStep < 0.05, "skew step " + maxSkewStep.ToString("R") + "; " + all);

            // The seeds the LSD-1 spec pins (the plan meets at the approach run's first piece,
            // 8486.43, fable review R1): lead from launch + 11845.06, meeting + 13843.99 (the
            // hand-over at + 13849.72 on the skewed clock), the final at + 13995.38, dock
            // + 14209.11.
            Assert.Equal(11845.06, Rel(plan.RampStartUT), 2);
            Assert.Equal(13843.99, Rel(plan.MeetingUT), 2);
            Assert.Equal(13849.72, Rel(plan.MeetingUT - leftover), 2);
            Assert.Equal(13995.38, Rel(plan.HandOverEndUT - leftover), 2);
            Assert.Equal(14209.11, Rel(plan.DockUT), 2);

            // The station passes the meeting point when the skewed ghost reaches it.
            double atMeeting = StationPhaseAgainstGhost(plan.MeetingUT, launch + Rel(plan.MeetingUT) - leftover);
            Assert.True(Math.Abs(atMeeting) < 0.5, "station phase at the meeting " + atMeeting.ToString("R"));
        }

        // Lanes LSD-1 and LSD-2 as the game flies them: the first launch is the station's first pass
        // after the save that the ship can meet, no lap is added, and the lanes' warps fall where
        // their headers say. The seconds are the launch's own (its UT follows the live station).
        [Theory]
        [InlineData("bdock-relative-recorded", Lsd1Tree, 9203.52, "LSD-1-looped-dock-live-station.toml")]
        [InlineData("bdock-recorded", Lsd2Tree, 20220.17, "LSD-2-looped-dock-timing-only.toml")]
        public void TheLanesFlyTheTurnedLaunch(string leaf, string treeId, double launchUT, string spec)
        {
            StationLadder.GroundLaunchesTurnForTesting = null;
            L.LoadedFixture f = L.Load(leaf, treeId);
            Assert.True(f != null, "the committed fixture " + leaf + " must be found");
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, treeId);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.NotNull(s.PathTurn);
            double launch = s.NextLaunchAfter(f.SaveUT);
            unit.Launches.TryGetActive(launch, out long n);
            s.TryGetStationLeftoverSeconds(n, out double leftover);
            LoopStationApproachPlan plan = unit.StationApproach;
            double Rel(double recorded) => recorded - unit.SpanStartUT;
            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0} launch={1:F2} next={2:F2} leftover={3:F2} mode={4} ramp={5:F2} meeting={6:F2} handOverEnd={7:F2} dock={8:F2} end={9:F2}",
                spec, launch, s.NextLaunchAfter(launch), leftover, plan.Mode, Rel(plan.RampStartUT), Rel(plan.MeetingUT),
                Rel(plan.HandOverEndUT), Rel(plan.DockUT), Rel(unit.SpanEndUT)));
            Assert.Equal(launchUT, launch, 2);
            Assert.False(s.TryGetLaunchTiming(n, out LaunchTimingEntry t) && GhostPlaybackLogic.TotalInsertLength(t.Inserts) > 0.0);

            List<double> warps = Regex.Matches(SpecText(spec), "^\\s*\\{ cmd = \"WarpToUT\", args = \\{ ut = \"\\$\\{slp\\.relaunchUt\\+([0-9.]+)\\}\"",
                RegexOptions.Multiline).Cast<Match>().Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
            double first = plan.Mode == StationApproachMode.LiveApproach ? plan.MeetingUT : plan.DockUT;
            double atFirst = Rel(first) - Math.Abs(leftover);
            Assert.InRange(atFirst - warps.Last(w => w < atFirst), 5.0, 60.0);
            if (warps.Count == 4) // LSD-1: a map dump before the dock and one between it and the span end
            {
                double dockOnTheClock = Rel(plan.DockUT);
                Assert.InRange(dockOnTheClock - warps[1], 10.0, 40.0);
                Assert.InRange(warps[2] - dockOnTheClock, 1.0, Rel(unit.SpanEndUT) - dockOnTheClock - 2.0);
            }
            Assert.InRange(warps[warps.Count - 1] - Rel(unit.SpanEndUT), 5.0, 20.0);
        }

        private static string SpecText(string spec) => System.IO.File.ReadAllText(System.IO.Path.GetFullPath(
            System.IO.Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..", "scenarios", spec)));
    }
}
