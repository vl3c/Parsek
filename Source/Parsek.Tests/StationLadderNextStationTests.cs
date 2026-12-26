using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A route from Station A to Station B and on to Station C (docs/dev/plans/plan-one-wait-schedule.md
    /// 4.4): the ship waits docked at B, and on the coast after it, until C lines up. The numbers
    /// are the plan's case 3. Pure entry points; the approach at C is in
    /// StationApproachSecondDockTests.
    /// </summary>
    [Collection("Sequential")]
    public class StationLadderNextStationTests : IDisposable
    {
        internal const double TA = 1957.1271, TB = 1894.1222, UT0 = 2952.55, DockB = 8394.93, BiasB = -0.18;
        internal const double TC = 2435.48, CoastC = 2159.0;
        internal const double StayStart = 8400.0, StayEnd = 9340.0, DockC = 13341.99, Span = DockC - UT0;
        internal const uint A = 100u, B = 200u, C = 300u;
        private const double Floor = 20000.0;
        private readonly List<string> logLines = new List<string>();

        public StationLadderNextStationTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            MissionPeriodicity.SuppressLogging = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        private static PhaseConstraint Station(StationRole role, double period, double dockUT, double bias, uint pid)
            => new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin", PeriodSeconds = period,
                PhaseOffsetSeconds = dockUT - UT0, AnchorVesselPid = pid, StationLocked = true, LivePhaseBiasSeconds = bias,
                StationToleranceSeconds = MissionPeriodicity.ComputeStationToleranceSeconds(period, double.NaN), Role = role,
            };

        // Null period: C gone, moved or unread, the way the loop builder appends it.
        internal static List<PhaseConstraint> Ladder(double? tC, double biasC = 0.0)
        {
            var x = new ConstraintExtraction
            {
                UT0 = UT0,
                Constraints = new List<PhaseConstraint>
                {
                    Station(StationRole.Destination, TB, DockB, BiasB, B), Station(StationRole.Origin, TA, UT0, 0.0, A),
                },
            };
            var next = new StationLockFocus { StationPid = C, StationGuid = "c", DockUT = DockC };
            if (tC.HasValue)
                x.Constraints.Add(Station(StationRole.Next, tC.Value, DockC, biasC, C));
            else
                Assert.False(StationLadder.AppendNextConstraint(
                    ref x, new StationLockResult { State = StationLockState.NotMatched, LiveRead = true, Reason = "gone" }, next));
            return x.Constraints;
        }

        internal static StationLadderStay Stay(double hold = 8870.0) => new StationLadderStay
        {
            StationPid = B, StartUT = StayStart, EndUT = StayEnd, LapSeconds = TB, SpanSeconds = Span, HoldUT = hold,
        };

        internal static StationLadderCoast OnToC(double lap = CoastC) => new StationLadderCoast
        {
            StartUT = 9500.0, EndUT = 11000.0, PeriodSeconds = lap, HoldUT = 10250.0, SpanSeconds = Span,
        };

        private static bool TryBuild(
            List<PhaseConstraint> constraints, out MissionRelaunchSchedule s, StationLadderStay stay, StationLadderCoast onToC,
            StationLadderBase ladderBase = default, IReadOnlyList<StationCommittedLaunch> pins = null, double now = double.NaN)
            => MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, UT0, Floor, null, out s, Span, committedLaunches: pins,
                ladderBase: ladderBase, ladderTag: "m-next", ladderBuildUT: now, ladderStay: stay, ladderCoastBack: onToC);

        internal static MissionRelaunchSchedule Build(List<PhaseConstraint> constraints, StationLadderCoast onToC,
            StationLadderBase ladderBase = default, IReadOnlyList<StationCommittedLaunch> pins = null, double now = double.NaN)
        {
            Assert.True(TryBuild(constraints, out MissionRelaunchSchedule s, Stay(), onToC, ladderBase, pins, now));
            Assert.True(s.IsStationLadder);
            return s;
        }

        internal static LadderLaunch Get(MissionRelaunchSchedule s, long cycle)
        {
            Assert.True(s.TryGetLadderLaunch(cycle, out LadderLaunch l), "cycle " + cycle + " resolves");
            return l;
        }

        private static long Laps(in LadderLaunch l, WaitKind kind)
            => l.Later?.Where(w => w.Kind == kind).Sum(w => w.Steps) ?? 0;

        // Where live C is at the instant the clock shows its dock, against the recorded one: the
        // error, from the drawn clock alone.
        private static double ErrorAtC(MissionRelaunchSchedule s, in LadderLaunch l, double tC)
        {
            double at = l.LaunchUT + (DockC - UT0) + s.LadderExtraSeconds(l.Cycle);
            GhostPlaybackLogic.SpanLoopFrame f = GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(
                at - 1e-3, s.FirstLaunchUT, UT0, DockC, s, null, 0.0);
            Assert.Equal(DockC - 1e-3, f.LoopUT, 4);
            double error = (at - DockC) % tC;
            return error > 0.5 * tC ? error - tC : error < -0.5 * tC ? error + tC : error;
        }

        // Case 3's first run: docked laps alone, or one lap of the coast after them.
        [Fact]
        public void TheFirstRun_WaitsAsThePlanSays()
        {
            MissionRelaunchSchedule both = Build(Ladder(TC), OnToC());
            LadderLaunch l = Get(both, 0);
            Assert.Equal(61666.36, l.LaunchUT, 1);
            Assert.Equal(1, l.Rung);
            Assert.Equal(0L, Laps(l, WaitKind.DockedLaps));
            Assert.Equal(1L, Laps(l, WaitKind.CoastLaps));
            Assert.Equal(-14.2, l.NextErrorSeconds, 1);
            Assert.True(double.IsNaN(l.ReturnErrorSeconds));
            Assert.Contains(logLines, x => x.Contains("next=[300 dock=13341.99 T=2435.48s bias=0.00s tol=20.30s]"));
            Assert.Contains(logLines, x => x.Contains(" nextErr=-14.19 "));

            MissionRelaunchSchedule docked = Build(Ladder(TC), null);
            l = Get(docked, 0);
            Assert.Equal(61666.36, l.LaunchUT, 1);
            Assert.Equal(5L, Laps(l, WaitKind.DockedLaps));
            Assert.Equal(-9.0, l.NextErrorSeconds, 1);
            // The dock at B stands: the wait is after it, and the clock holds at B while it lasts.
            Assert.Equal(-4.16, l.DestinationErrorSeconds, 2);
            Assert.True(docked.TryGetLaunchTiming(0, out LaunchTimingEntry t));
            Assert.Equal(Span + 5 * TB, t.EffectiveSpanSeconds, 6);
            Assert.Equal(8870.0, Assert.Single(t.Inserts).AtUT);
        }

        // catches: a launch that reaches C off its place, on either grid, or a wait that ends too
        // early because of a cap. Nine laps of B are seven of C less 1.3 s, so that pair waits for
        // weeks where the other one needs under two days.
        [Theory]
        [InlineData(TC, CoastC, 5.0, 40.0)]
        [InlineData(2349.0, 2115.6, 0.1, 2.0)]
        public void EveryLaunch_MeetsC_HoweverLongTheWaitAtB(double tC, double coast, double leastDays, double mostDays)
        {
            MissionRelaunchSchedule s = Build(Ladder(tC), OnToC(coast));
            double longest = 0.0, tolerance = tC / 120.0;
            for (long cycle = 0; cycle < 60; cycle++)
            {
                LadderLaunch l = Get(s, cycle);
                Assert.InRange(Math.Abs(l.NextErrorSeconds), 0.0, tolerance);
                Assert.Equal(l.NextErrorSeconds, ErrorAtC(s, l, tC), 1);
                Assert.InRange(Math.Abs(l.DestinationErrorSeconds), 0.0, TB / 120.0);
                longest = Math.Max(longest, s.LadderExtraSeconds(cycle));
                if (cycle > 0)
                    Assert.True(l.LaunchUT >= Get(s, cycle - 1).LaunchUT + Span + s.LadderExtraSeconds(cycle - 1) - 1e-3);
            }
            Assert.InRange(longest / 21600.0, leastDays, mostDays);
        }

        // catches: a save made while the ship waits at B that forgets how long, or announces
        // another next run; and a C that moves away meanwhile pulling the ship out of its wait.
        [Fact]
        public void ASaveWhileDockedAtB_KeepsTheWaits_EvenWithCGone()
        {
            MissionRelaunchSchedule a = Build(Ladder(TC), null);
            LadderLaunch first = Get(a, 0), second = Get(a, 1);
            var route = new Route { Id = "r-next", Stops = new List<RouteStop> { new RouteStop() } };
            double docked = first.LaunchUT + (8870.0 - UT0) + 2 * TB; // two of the five laps flown
            Assert.True(RouteOrchestrator.RecordLadderBase(route, a, docked));
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Route loaded = RouteCodec.DeserializeFrom(node);
            var pins = new[]
            {
                new StationCommittedLaunch
                {
                    LaunchUT = loaded.LadderNextUT, Cycle = loaded.LadderNextCycle, Rung = loaded.LadderNextRung,
                    GridOriginUT = double.NaN, Later = loaded.LadderNextWaits,
                },
            };

            MissionRelaunchSchedule b = Build(Ladder(TC), null, RouteLadderChain.StoredBase(loaded), pins, docked);
            Assert.True(StationLadder.SameWaits(first.Later, Get(b, 0).Later));
            Assert.Equal(a.LadderExtraSeconds(0), b.LadderExtraSeconds(0), 6);
            Assert.Equal(second.LaunchUT, Get(b, 1).LaunchUT, 6);
            Assert.True(StationLadder.SameWaits(second.Later, Get(b, 1).Later));
            Assert.Equal(LadderLaunchSource.Commitment, Get(b, 1).Source);

            MissionRelaunchSchedule gone = Build(Ladder(null), null, RouteLadderChain.StoredBase(loaded), pins, docked);
            Assert.True(StationLadder.SameWaits(first.Later, Get(gone, 0).Later));
            Assert.Equal(a.LadderExtraSeconds(0), gone.LadderExtraSeconds(0), 6);
            Assert.False(gone.TryGetLadderLaunch(1, out _));
            Assert.True(gone.LadderIsParked);
            Assert.True(double.IsNaN(gone.NextLaunchAfter(docked)));
        }

        // catches: a run that leaves for a station that is not there. No launch at all, "no launch
        // scheduled yet" with its recheck date, and one search per stretch however often it is asked.
        [Fact]
        public void CUnread_NoRunLeaves()
        {
            MissionRelaunchSchedule s = Build(Ladder(null), OnToC(), now: Floor);
            Assert.True(s.IsPendingNoLaunch);
            Assert.True(double.IsNaN(s.FirstLaunchUT));
            Assert.False(s.TryGetLadderLaunch(0, out _));
            Assert.True(double.IsNaN(s.NextLaunchAfter(Floor)));
            Assert.True(s.TryGetNoLaunchRecheckUT(Floor, out double recheck));
            Assert.Equal(Floor + StationLadder.WaitCapSeconds, recheck, 6);
            Assert.Equal(recheck, s.NoLaunchScannedUntilUT);
            Assert.False(s.TryResolveActiveLaunch(Floor + 1000.0, out _, out _));
            Assert.Contains(logLines, x => x.Contains("no launch: meeting-not-read") && x.Contains("the next station is not met"));
            Assert.Contains(logLines, x => x.Contains("next=[300 dock=13341.99 unread]") && x.Contains(" firstLaunch=none "));

            Assert.True(double.IsNaN(s.NextLaunchAfter(recheck + 1.0)));
            Assert.True(s.TryGetNoLaunchRecheckUT(recheck + 1.0, out double later));
            Assert.Equal(recheck + StationLadder.WaitCapSeconds, later, 6);
        }

        // catches: a chain that parks and never finds the launch once one exists. C never lines up
        // with a coast of its own length and no docked laps, so only the start of the run can bring
        // it in: a wide stretch without one, then one.
        [Fact]
        public void AParkedChain_FindsItsLaunchWhenTheClockGetsThere()
        {
            Assert.True(TryBuild(Ladder(7 * 21600.0), out MissionRelaunchSchedule s, default, OnToC(7 * 21600.0)));
            Assert.True(s.IsPendingNoLaunch);
            double ut = Floor, launch = double.NaN;
            for (int i = 0; i < 200 && double.IsNaN(launch); i++)
            {
                Assert.True(s.TryGetNoLaunchRecheckUT(ut, out double next));
                Assert.True(next > ut);
                ut = next;
                launch = s.NextLaunchAfter(ut);
            }
            Assert.False(double.IsNaN(launch));
            Assert.True(launch >= ut);
            Assert.False(s.IsPendingNoLaunch);
            Assert.Equal(launch, s.FirstLaunchUT);
            Assert.InRange(Math.Abs(Get(s, 0).NextErrorSeconds), 0.0, 7 * 21600.0 / 120.0);
        }

        // A recording with nowhere to wait before C flies there as it always did: the station
        // changes nothing, read or not.
        [Fact]
        public void NowhereToWaitBeforeC_FliesAsToday()
        {
            List<PhaseConstraint> today = Ladder(TC).Take(2).ToList();
            Assert.True(TryBuild(today, out MissionRelaunchSchedule plain, default, null));
            foreach (double? tC in new double?[] { TC, null })
            {
                Assert.True(TryBuild(Ladder(tC), out MissionRelaunchSchedule s, Stay(hold: 0.0), null));
                Assert.False(s.IsPendingNoLaunch);
                for (long c = 0; c < 10; c++)
                {
                    Assert.Equal(Get(plain, c).LaunchUT, Get(s, c).LaunchUT);
                    Assert.Null(Get(s, c).Later);
                    Assert.True(double.IsNaN(Get(s, c).NextErrorSeconds));
                }
            }
            Assert.Contains(logLines, x => x.Contains(" nowhere-to-wait]"));
        }

        // ---------------- the loop unit ----------------

        // The LSD-6 host's tug leaves Station A at 471.57, docks at B at 633.95 and, after leaving
        // it, at B again at 958.55: that second dock stands for C here. The recording says it is B, so
        // only a route whose recording cannot be read is timed to it.
        private const double SecondDockUT = 958.55;

        internal static Mission Backing(F.Loaded f, double nextDockUT, uint nextPid)
        {
            Route route = RouteStationLadderFixtureTests.Lsd6Route(f);
            route.DockMemberRecordingId = null;
            route.RecordedDockUT = SecondDockUT;
            route.Stops[0].RecordedDockUT = F.FirstBDockUT;
            route.ExcludedIntervalKeys = RouteBackingMission.ComputeExcludedIntervalKeys(f.Tree, SecondDockUT, 471.57);
            route.DispatchInterval = route.TransitDuration = SecondDockUT - 471.57;
            Mission m = RouteBackingMission.BuildMission(route, 4201.57);
            Assert.True(double.IsNaN(m.RouteNextDockUT));
            m.RouteLadderStay = new StationLadderStay
            {
                StationPid = F.StationBPid, StartUT = 634.5, EndUT = 640.0, HoldUT = 637.0, LapSeconds = 1957.13,
            };
            m.RouteNextDockUT = nextDockUT;
            m.KnownTrip.Stops.Add(new MissionTripStop
            {
                Station = new MissionTripStation(nextPid, null), StationPid = nextPid, DockUT = nextDockUT,
            });
            MissionTripTestSupport.MakeUnreadable(f.Tree);
            return m;
        }

        internal static GhostPlaybackLogic.LoopUnit Unit(F.Loaded f, Mission m)
            => Assert.Single(MissionLoopUnitBuilder.Build(
                new List<Mission> { m }, new[] { f.Tree }, f.Committed, 30.0, f.Source).UnitsByOwner.Values);

        private static string Signature(F.Loaded f, Mission m)
            => MissionLoopUnitBuilder.BuildSignature(new List<Mission> { m }, new[] { f.Tree }, f.Committed, 30.0, f.Source);

        // catches: the station never read or never put into the unit's ladder, its reading missing
        // from the signature or from the hold.
        [Fact]
        public void TheUnit_ReadsC_AndTimesEveryRunToIt()
        {
            F.Loaded f = F.Load();
            Mission m = Backing(f, SecondDockUT, F.StationBPid);
            MissionRelaunchSchedule s = Unit(f, m).RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            Assert.False(s.IsPendingNoLaunch);
            for (long c = 0; c < 20; c++)
                Assert.InRange(Math.Abs(Get(s, c).NextErrorSeconds), 0.0, 1957.13 / 120.0);
            Assert.True(StationLoopCancel.TryGetRouteBackingNextReading(m.Id, out StationLoopReading r));
            Assert.False(r.NotMatched);
            Assert.Contains(logLines, x => x.Contains("station ladder: base=") && x.Contains(" next=NoConstraint "));

            string sig = Signature(f, m);
            Assert.Contains("NS:958.55=634.5+640/1957.13/637@", sig);
            Assert.Contains(",s" + F.StationBPid + "//958.55@", sig);
            m.RouteNextDockUT = double.NaN;
            Assert.DoesNotContain("NS:", Signature(f, m));
            Unit(f, m);
            Assert.False(StationLoopCancel.TryGetRouteBackingNextReading(m.Id, out _));
            m.RouteNextDockUT = SecondDockUT;
            m.RouteLadderStay.HoldUT = 638.0;
            Assert.NotEqual(sig, Signature(f, m));
        }

        // catches: a route parked for ever, with no message, by a dock the recording cannot name.
        [Fact]
        public void TheUnit_WhoseDockAtCCannotBeTold_FliesOnAsRecorded()
        {
            F.Loaded f = F.Load();
            Mission m = Backing(f, 900.0, 2710519999u);
            GhostPlaybackLogic.LoopUnit unit = Unit(f, m);
            Assert.True(unit.RelaunchSchedule.IsStationLadder);
            Assert.False(unit.RelaunchSchedule.IsPendingNoLaunch);
            Assert.True(Get(unit.RelaunchSchedule, 0).Later == null);
            Assert.Contains(logLines, x => x.Contains(" next station pid=2710519999 not told from the recording: NoStation "));
            Assert.DoesNotContain(logLines, x => x.Contains("station ladder: base=") && x.Contains(" next="));
        }

        // catches: a run that comes back to B, with nothing before that dock to wait at, given a wait on its way
        // out, which takes B off the place it is met at.
        [Fact]
        public void TheUnit_ThatComesBackWithNowhereToWait_FliesAsRecorded()
        {
            F.Loaded f = F.Load();
            Mission m = Backing(f, SecondDockUT, F.StationBPid);
            m.RouteLadderStay = default;
            m.KnownTrip.Stops[1].Station = m.KnownTrip.Stops[0].Station;
            MissionRelaunchSchedule s = Unit(f, m).RelaunchSchedule;
            Assert.Contains(logLines, x => x.Contains(" no waits: a station the run comes back to would be off its place"));
            for (long c = 0; c < 5; c++)
                Assert.Null(Get(s, c).Later);
        }

        // catches: a moved or gone C that does not hold the route the way A and B do, or a release
        // without the resumed message (the reading that held it forgotten).
        [Fact]
        public void CMoved_HoldsTheRouteAtItsStop()
        {
            var route = F.TwoStationRoute();
            route.Stops[0].RecordedDockUT = F.FirstBDockUT;
            route.Stops.Add(new RouteStop { Endpoint = new RouteEndpoint { VesselPersistentId = C }, RecordedDockUT = 900.0 });
            var m = new Mission { Id = RouteBackingMission.MissionIdFor(route), Name = "A to B to C" };
            void Read(StationOrbitClass cls) => StationLoopCancel.ObserveRouteBackingNext(m, new StationLockResult
            {
                State = cls == StationOrbitClass.Match ? StationLockState.NoConstraint : StationLockState.NotMatched,
                HaveCandidate = true, LiveRead = true, Candidate = new StationMeetingCandidate { StationPid = C, UT = 900.0 },
                Match = new StationOrbitMatchResult { Class = cls },
            }, null);

            Read(StationOrbitClass.Match);
            Assert.False(RouteStationOrbitGate.TryGetHold(route, m.Id, out _, out _, out _));
            Read(StationOrbitClass.Gone);
            Assert.True(RouteStationOrbitGate.TryGetHold(route, m.Id, out string detail, out int stop, out _));
            Assert.Equal(1, stop);
            Assert.StartsWith("stop-1-endpoint-station-off-orbit:Gone", detail);
            RouteStationOrbitGate.ObserveHold(route, m.Id);
            Read(StationOrbitClass.Match);
            Assert.False(RouteStationOrbitGate.TryGetHold(route, m.Id, out _, out _, out _));
            Assert.False(RouteStationOrbitGate.ShouldForgetHoldSilently(route, m.Id));
            StationLoopCancel.ResetForLoad();
            Assert.False(StationLoopCancel.TryGetRouteBackingNextReading(m.Id, out _));
        }
    }
}
