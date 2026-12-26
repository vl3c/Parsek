using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    // How long a loop's ship stays docked at a station it leaves again (StationUndock): until that station stands
    // where it stood at the recorded undock. Checked on the stations' orbits, not by the schedule's own sums.
    public partial class StationLoopChainTests
    {
        private static Flight Leaving(string name, double undockB)
        {
            Flight f = Of(name);
            f.UndockB = undockB;
            return f;
        }

        // The docked wait of a stay that short, all of it on rails.
        private static StationLadderStay Short(Flight f, double undockB)
        {
            StationLadderStay stay = f.Stay;
            stay.StartUT = f.DockB + 1.0;
            stay.EndUT = undockB - 1.0;
            stay.HoldUT = 0.5 * (f.DockB + undockB);
            return stay;
        }

        // What the launch's stay at B is longer than recorded, its changed docked laps with it.
        private static double StayChange(in LadderLaunch l)
            => (l.UndockWaits?[0] ?? 0.0)
                + (l.Later ?? new LadderWait[0]).Where(w => w.Kind == WaitKind.DockedLaps).Sum(w => w.Steps * w.StepSeconds);

        // catches: the ship leaving B seconds beside where the recording has it, a step of 7 to 50 km; the stations
        // after it met as if it had left on time; a stay cut to less than nothing; a run over the one before it.
        [Theory]
        [InlineData("back", 9345.0)]
        [InlineData("back", 8400.5)]    // a stay of 5.6 s, too short to leave much out
        [InlineData("back", 8412.0)]
        [InlineData("trio", 6530.0)]
        [InlineData("trio", 6614.0)]
        public void EveryLaunch_LeavesTheSecondStationWhereItWas(string name, double undockB)
        {
            Flight f = Leaving(name, undockB);
            if (undockB < f.Stay.EndUT)
                f.Stay = Short(f, undockB);
            MissionRelaunchSchedule s = f.Build();
            double most = StationUndock.Of(f.DockB, undockB, f.Span, null).MostCutSeconds, previousEnd = f.Floor;
            int longer = 0, shorter = 0;
            foreach (LadderLaunch l in Launches(s, 120))
            {
                Assert.True(l.LaunchUT >= previousEnd - 1e-3, name + " " + l.Cycle + " starts over the run before it");
                double shift = l.LaunchUT - f.UndockA, stay = StayChange(l), extra = s.LadderExtraSeconds(l.Cycle);
                previousEnd = l.LaunchUT + f.Span + extra;
                Assert.InRange((At(f.B, undockB + shift + stay) - At(f.B, undockB)).magnitude, 0.0, 6.0);
                Assert.True(stay >= -most - 1e-6, name + " " + l.Cycle + " leaves out " + -stay + " s of " + most);
                longer += stay > 0.0 ? 1 : 0;
                shorter += stay < 0.0 ? 1 : 0;
                double errorC = f.LastRole == StationRole.Return ? l.ReturnErrorSeconds : l.NextErrorSeconds;
                // A wait or a later launch brings the last station (the trio's drift apart for good after a century):
                // with a lap counted wrong, it does not.
                if (l.LaunchUT < f.Floor + 4.0 * Flight.Longest)
                    Assert.InRange(Math.Abs(errorC), 0.0, f.ToleranceC);
                // The error the schedule says is the one the station's orbit has, the changed stay counted.
                double lap = 2.0 * Math.PI * Math.Sqrt(Math.Pow(f.C.semiMajorAxis, 3) / StationMeetingPointTests.KerbinMu);
                if (Math.Abs(errorC) < 0.1 * lap)
                    Assert.InRange((At(f.C, f.DockC + shift + extra - errorC) - At(f.C, f.DockC)).magnitude, 0.0, 6.0);
            }
            Assert.True(longer > 0 && (shorter > 0 || undockB - f.DockB < 20.0), name + ": " + longer + " longer, " + shorter + " shorter");
        }

        // catches: the clock and the schedule's sum apart (the run then ends, or the next begins, seconds off), a
        // changed lap counted twice, and a hold or cut outside the stay.
        [Theory]
        [InlineData("back", 9345.0)]
        [InlineData("trio", 6530.0)]
        public void TheClockStandsStillInTheStay_ForWhatTheScheduleSays(string name, double undockB)
        {
            Flight f = Leaving(name, undockB);
            MissionRelaunchSchedule s = f.Build();
            foreach (LadderLaunch l in Launches(s, 40))
            {
                Assert.True(s.TryGetLaunchTiming(l.Cycle, out LaunchTimingEntry timing) || (l.Later == null && l.UndockWaits == null));
                List<LoopInsert> inserts = (timing.Inserts ?? new LoopInsert[0]).Where(i => i.AtUT < undockB).ToList();
                List<GhostPlaybackLogic.LoopCut> cuts = (timing.Cuts ?? new GhostPlaybackLogic.LoopCut[0]).Where(c => c.StartUT < undockB).ToList();
                Assert.InRange(inserts.Count + cuts.Count, 0, 1);
                Assert.Equal(StayChange(l), inserts.Sum(i => i.Seconds) - cuts.Sum(c => c.LengthSeconds), 6);
                Assert.All(inserts, i => Assert.True(i.AtUT > f.DockB && i.Holds));
                Assert.All(cuts, c => Assert.True(c.StartUT > f.DockB && c.StartUT + c.LengthSeconds < undockB));
                if (l.Later != null || l.UndockWaits != null)
                    Assert.Equal(f.Span + s.LadderExtraSeconds(l.Cycle), timing.EffectiveSpanSeconds, 6);
            }
        }

        // catches: a ship already docked that leaves at another moment because its station is read a hair differently.
        [Fact]
        public void ARunUnderWay_KeepsItsStay_WhateverTheStationReadsNow()
        {
            Flight f = Leaving("back", 9345.0);
            List<LadderLaunch> all = Launches(f.Build(), 6);
            LadderLaunch flying = all[4];
            Assert.NotNull(flying.UndockWaits);
            MissionRelaunchSchedule was = f.Build(now: flying.LaunchUT + 100.0);
            Launches(was, 6);
            f.BiasB += 0.4;
            MissionRelaunchSchedule s = f.Build(pins: was.ResolvedStationLaunches, now: flying.LaunchUT + 100.0);
            Assert.True(s.TryGetLadderLaunchAfter(flying.LaunchUT - 1.0, out LadderLaunch kept));
            Same(flying, kept);
            Assert.Equal(flying.UndockWaits, kept.UndockWaits);
            Assert.True(s.TryGetLadderLaunchAfter(flying.LaunchUT + 1.0, out LadderLaunch next));
            Assert.True(all[5].UndockWaits != null && next.UndockWaits != null && all[5].UndockWaits[0] != next.UndockWaits[0]);
        }

        // catches: a run launched with its stays as recorded that is given another undock on the way.
        [Fact]
        public void ARunUnderWayThatLeftWithTheRecordedStay_KeepsIt()
        {
            Flight f = Leaving("back", 9345.0);
            double now = Launches(f.Build(), 1)[0].LaunchUT + 100.0;
            LadderLaunch flying = Launches(f.Build(now: now), 1)[0];
            var pin = new StationCommittedLaunch { Cycle = flying.Cycle, LaunchUT = flying.LaunchUT, Rung = flying.Rung };
            MissionRelaunchSchedule s = f.Build(pins: new[] { pin }, now: now);
            Assert.True(s.TryGetLadderLaunchAfter(flying.LaunchUT - 1.0, out LadderLaunch kept));
            Assert.Equal(flying.LaunchUT, kept.LaunchUT);
            Assert.NotNull(flying.UndockWaits);
            Assert.Null(kept.UndockWaits);
        }

        [Theory]
        [InlineData(1000.0, 1600.0, 1300.0, 598.0)]
        [InlineData(1000.0, 1002.0, 1001.0, 1.0)]       // a stay of seconds keeps a quarter of it at both ends
        [InlineData(1000.0, 1000.0, double.NaN, 0.0)]
        [InlineData(1000.0, 990.0, double.NaN, 0.0)]
        public void AStay_IsChangedInItsMiddle(double dockUT, double undockUT, double waitUT, double mostCut)
        {
            StationUndock undock = StationUndock.Of(dockUT, undockUT, 5000.0, null);
            Assert.Equal(waitUT, undock.WaitUT, 6);
            Assert.Equal(mostCut, undock.MostCutSeconds, 6);
            Assert.Equal(-1, undock.Place);
        }

        // Three stations on almost one orbit line up two by two for hundreds of launches in a row and all three only
        // once in years. The first launch that is over soonest with all three met is taken, not the first line-up of two.
        [Fact]
        public void ThreeStationsThatSeldomLineUp_AreWaitedFor()
        {
            Flight f = Leaving("trio", 6530.0);
            List<LadderLaunch> all = Launches(f.Build(), 60);
            Assert.All(all, l => Assert.InRange(Math.Abs(l.NextErrorSeconds), 0.0, f.ToleranceC));
            Assert.All(all.Zip(all.Skip(1), (a, b) => b.LaunchUT - a.LaunchUT), gap => Assert.InRange(gap, f.Span, Flight.Longest));
        }
    }
}
