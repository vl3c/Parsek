using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;
using N = Parsek.Tests.StationLadderNextStationTests;
using S = Parsek.Tests.StationLadderStayTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A loop unit whose ship docks at two live stations (docs/dev/plans/plan-one-wait-schedule.md
    /// 4.4): the way on from Station B to Station C, and the way back to Station A. Pure entry
    /// points; the engine cells are in StationApproachPlanTests.SecondDock.cs.
    /// </summary>
    [Collection("Sequential")]
    public class StationApproachSecondDockTests : IDisposable
    {
        private const double SecondDockUT = 958.55;
        private readonly List<string> logLines = new List<string>();

        public StationApproachSecondDockTests()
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

        private sealed class LiveStations : IStationApproachLiveQuery
        {
            internal readonly HashSet<uint> Pids = new HashSet<uint>();
            public bool IsStationLive(LoopStationApproachPlan plan, double frameUT) => Pids.Contains(plan.StationPid);
        }

        private static LiveStations Live(params uint[] pids)
        {
            var live = new LiveStations();
            live.Pids.UnionWith(pids);
            return live;
        }

        internal static LoopStationApproachPlan Plan(
            uint station, int carrier, double ramp, double meeting, double handOverEnd, double dock,
            bool later, params int[] hidden) => new LoopStationApproachPlan
            {
                Mode = StationApproachMode.LiveApproach, StationPid = station, CarrierIndex = carrier,
                CarrierRecordingId = "m" + carrier, RampStartUT = ramp, MeetingUT = meeting, HandOverEndUT = handOverEnd,
                DockUT = dock, SectionIndex = 0, SectionStartUT = meeting, SectionEndUT = dock,
                DockBranchPointId = "bp" + carrier, IsLaterDock = later, HiddenAfterDockMembers = hidden,
            };

        // Members: 0 flies to the first dock, 1 is the docked stay, 2 the station's piece the
        // undock leaves behind, 3 flies to the second dock, 4 is docked there.
        internal static GhostPlaybackLogic.LoopUnit UnitOf(
            MissionRelaunchSchedule s, LoopStationApproachPlan first, double start, double dock1, double undock,
            double dock2, double end)
        {
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                { 0, new GhostPlaybackLogic.LoopUnit.MemberWindow(start, dock1) },
                { 1, new GhostPlaybackLogic.LoopUnit.MemberWindow(dock1, undock) },
                { 2, new GhostPlaybackLogic.LoopUnit.MemberWindow(undock, end) },
                { 3, new GhostPlaybackLogic.LoopUnit.MemberWindow(undock, dock2) },
                { 4, new GhostPlaybackLogic.LoopUnit.MemberWindow(dock2, end) },
            };
            double span = end - start;
            return new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, 1, 2, 3, 4 }, start, end, 2 * span, s.FirstLaunchUT, 2 * span, windows, s,
                null, null, stationApproach: first);
        }

        // Case 3 of the plan: docked at B until C lines up, or a lap of the coast after it.
        internal static GhostPlaybackLogic.LoopUnit OnToC(
            MissionRelaunchSchedule s, double ramp = 12300.0, double meeting = 13000.0)
        {
            LoopStationApproachPlan first = Plan(N.B, 0, 7800.0, 8200.0, 8300.0, N.DockB, false, 1, 2);
            first.Next = Plan(N.C, 3, ramp, meeting, 13150.0, N.DockC, true, 4);
            return UnitOf(s, first, N.UT0, N.DockB, N.StayEnd, N.DockC, N.DockC);
        }

        private static LoopStationApproachFrame Frame(in GhostPlaybackLogic.LoopUnit u, int member, double ut)
            => GhostPlaybackEngine.ResolveStationApproachFrame(u, member, ut, Clock(u, ut));

        private static double Clock(in GhostPlaybackLogic.LoopUnit u, double ut)
            => GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(
                ut, u.RelaunchSchedule.FirstLaunchUT, u.SpanStartUT, u.SpanEndUT, u.RelaunchSchedule, null, 0.0).LoopUT;

        // Walks the leg of `plan`'s carrier in 0.1 s steps from live UT `from` to `to`: the time
        // correction starts at 0, never moves faster than the lead's rate, and is the leftover (or
        // what the lead absorbs of it) when the drawn ship is at the meeting. Returns that frame.
        private static LoopStationApproachFrame AssertLegCloses(
            in GhostPlaybackLogic.LoopUnit u, LoopStationApproachPlan plan, double from, double to, double error)
        {
            const double step = 0.1;
            LoopStationApproachFrame last = Frame(u, plan.CarrierIndex, from), meeting = default;
            Assert.Equal(0.0, last.SkewSeconds, 6);
            bool met = false;
            for (double ut = from + step; ut < to; ut += step)
            {
                LoopStationApproachFrame f = Frame(u, plan.CarrierIndex, ut);
                if (!f.IsActive)
                {
                    Assert.False(last.IsActive, "the approach ended at " + ut);
                    Assert.Equal(0.0, f.SkewSeconds);
                    continue;
                }
                Assert.True(Clock(u, ut) >= plan.RampStartUT, "early at " + ut);
                Assert.Equal(plan.StationPid, f.StationPid);
                Assert.Equal(error, f.LeftoverSeconds, 9);
                // The final stretch gives the correction back at up to MaxFinalReturnRate.
                double rate = f.Stretch == StationApproachStretch.Final
                    ? LoopStationAnchor.MaxFinalReturnRate : LoopStationAnchor.MaxApproachSkewRate;
                Assert.True(Math.Abs(f.SkewSeconds - last.SkewSeconds) <= rate * step + 1e-6,
                    "skew " + last.SkewSeconds + " -> " + f.SkewSeconds + " at " + ut);
                if (!met && f.PositionUT >= plan.MeetingUT)
                {
                    met = true;
                    meeting = f;
                }
                last = f;
            }
            Assert.True(met, "the ship never reached the meeting");
            Assert.Equal(StationApproachStretch.HandOver, meeting.Stretch);
            Assert.Equal(meeting.AppliedLeftoverSeconds, meeting.SkewSeconds, 6);
            return meeting;
        }

        // ---------------- which approach ----------------

        [Theory]
        [InlineData(-1, 0u)]
        [InlineData(0, 200u)]
        [InlineData(1, 0u)] // docked at the first station
        [InlineData(2, 0u)] // the first station's own piece
        [InlineData(3, 300u)]
        [InlineData(4, 0u)]
        [InlineData(99, 0u)]
        public void TheMember_DecidesTheApproach(int member, uint station)
        {
            GhostPlaybackLogic.LoopUnit u = OnToC(N.Build(N.Ladder(N.TC), null));
            Assert.Equal(station, u.StationApproachOf(member)?.StationPid ?? 0u);
            Assert.Null(LoopStationApproachPlan.ForCarrier(null, member));
            // The first dock can have no approach of its own while the second one has.
            LoopStationApproachPlan alone = u.StationApproach.Next;
            Assert.Equal(member == 3 ? alone : null, LoopStationApproachPlan.ForCarrier(alone, member));
        }

        // catches: a second approach that changes a frame, a hide or a map sample of the first.
        [Fact]
        public void TheFirstDock_IsDrawnBitForBit_WithASecondBehindIt()
        {
            F.Loaded f = F.Load();
            GhostPlaybackLogic.LoopUnit two = N.Unit(f, N.Backing(f, SecondDockUT, F.StationBPid));
            Assert.NotNull(two.StationApproach.Next);
            LoopStationApproachPlan next = two.StationApproach.Next;
            int carrier = two.StationApproach.CarrierIndex;
            LiveStations live = Live(F.StationBPid);
            LadderLaunch l = N.Get(two.RelaunchSchedule, 1);
            for (double t = 0.0; t < 486.0; t += 0.7)
            {
                double ut = l.LaunchUT + t, clock = Clock(two, ut);
                two.StationApproach.Next = next;
                LoopStationApproachFrame a = Frame(two, carrier, ut);
                double mapA = GhostPlaybackLogic.ResolveStationApproachMapUT(two, carrier, ut, clock, live, out bool dockedA, out _);
                bool hiddenA = GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(two, 5, ut, clock, live);
                two.StationApproach.Next = null;
                LoopStationApproachFrame b = Frame(two, carrier, ut);
                double mapB = GhostPlaybackLogic.ResolveStationApproachMapUT(two, carrier, ut, clock, live, out bool dockedB, out _);
                Assert.Equal(b.Stretch, a.Stretch);
                Assert.Equal(BitConverter.DoubleToInt64Bits(b.SkewSeconds), BitConverter.DoubleToInt64Bits(a.SkewSeconds));
                Assert.Equal(BitConverter.DoubleToInt64Bits(b.PositionUT), BitConverter.DoubleToInt64Bits(a.PositionUT));
                Assert.Equal(b.Weight, a.Weight);
                Assert.Equal(mapB, mapA);
                Assert.Equal(dockedB, dockedA);
                Assert.Equal(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(two, 5, ut, clock, live), hiddenA);
            }
        }

        // A route with one dock carries one approach, and nothing about it is a later one's.
        [Fact]
        public void ARouteWithOneDock_HasOneApproach_LoggedOnce()
        {
            F.Loaded f = F.Load();
            Mission m = RouteBackingMission.BuildMission(RouteStationLadderFixtureTests.Lsd6Route(f), 4201.57);
            GhostPlaybackLogic.LoopUnit u = N.Unit(f, m);
            Assert.NotNull(u.StationApproach);
            Assert.Null(u.StationApproach.Next);
            Assert.False(u.StationApproach.IsLaterDock);
            Assert.Single(logLines, x => x.Contains("station approach plan: "));
            Assert.DoesNotContain(logLines, x => x.Contains("later dock"));
        }

        // ---------------- the time correction ----------------

        // catches: the leg to C drawn on B's time error, a correction that starts before the undock
        // or carries B's over it, and a jump anywhere between: with the wait docked at B, with a
        // lap of the coast to C, and with that lap inside the lead itself.
        [Theory]
        [InlineData(false, 12300.0)]
        [InlineData(true, 12300.0)]
        [InlineData(true, 9400.0)]
        public void OnTheWayToC_TheShipClosesOnCsOwnError(bool coastLap, double ramp)
        {
            MissionRelaunchSchedule s = N.Build(N.Ladder(N.TC), coastLap ? N.OnToC() : null);
            GhostPlaybackLogic.LoopUnit u = OnToC(s, ramp);
            LadderLaunch l = N.Get(s, 0);
            Assert.True(s.LadderExtraSeconds(0) > 1000.0);
            Assert.True(Math.Abs(l.NextErrorSeconds - l.DestinationErrorSeconds) > 1.0);

            LoopStationApproachPlan toB = u.StationApproach, toC = toB.Next;
            LoopStationApproachFrame atB = AssertLegCloses(
                u, toB, l.LaunchUT + 1.0, l.LaunchUT + (N.DockB - N.UT0) - 0.2, l.DestinationErrorSeconds);
            Assert.False(atB.LeftoverClamped);

            double dockC = l.LaunchUT + (N.DockC - N.UT0) + s.LadderExtraSeconds(0);
            double undock = l.LaunchUT + (N.StayEnd - N.UT0) + (coastLap ? 0.0 : s.LadderExtraSeconds(0));
            Assert.Equal(N.StayEnd, Clock(u, undock + 1e-6), 4);
            LoopStationApproachFrame atC = AssertLegCloses(u, toC, undock + 0.05, dockC - 0.2, l.NextErrorSeconds);
            Assert.False(atC.LeftoverClamped);
            Assert.Equal(l.NextErrorSeconds, atC.SkewSeconds, 1);

            // The ship is drawn at C's recorded meeting where C itself stands then: the live time
            // and the drawn one differ by whole laps of C.
            double at = dockC - (N.DockC - toC.MeetingUT);
            double off = (at - Frame(u, 3, at).PositionUT) % N.TC;
            Assert.InRange(Math.Min(off, N.TC - off), 0.0, 0.05);
        }

        // catches: the way back drawn on the destination's error, or closing on a start station
        // the launch does not meet (the destination's grid, where nothing brought the return in):
        // that one is drawn as recorded, docked pair included.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OnTheWayBack_TheShipClosesOnTheStartStation_OnlyWhenTheLaunchMeetsIt(bool met)
        {
            // Each lap of 1950 s left out closes 50 s of the 100.6 s the recorded way back misses by.
            List<PhaseConstraint> trip = S.RoundTrip(biasBack: -100.6);
            MissionRelaunchSchedule s = S.Build(trip, met ? S.Stay(lap: 1950.0) : default);
            LadderLaunch l = S.Get(s, 0);
            Assert.Equal(met ? 1 : 4, l.Rung);
            LoopStationApproachPlan first = Plan(200u, 0, 4500.0, 4800.0, 4900.0, S.DockB, false, 1, 2);
            first.Next = Plan(100u, 3, 18000.0, 18500.0, 18800.0, S.DockA, true, 4);
            GhostPlaybackLogic.LoopUnit u = UnitOf(s, first, 0.0, S.DockB, 15900.0, S.DockA, S.Span);
            double extra = s.LadderExtraSeconds(0), undock = l.LaunchUT + 15900.0 + extra;
            double docked = l.LaunchUT + 19500.0 + extra;
            LiveStations live = Live(100u, 200u);

            Assert.Equal(met, s.TryGetLaterStationLeftoverSeconds(0, out double leftover));
            Assert.Equal(met, GhostPlaybackLogic.LaunchMeetsStation(u, first.Next, docked));
            Assert.Equal(met, GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(u, 4, docked, Clock(u, docked), live));
            Assert.Equal(met, GhostPlaybackEngine.ResolveCarrierStartStationPhase(u, 3, undock + 100.0).IsSet);
            Assert.True(GhostPlaybackEngine.ResolveCarrierStartStationPhase(u, 0, l.LaunchUT + 100.0).IsSet);
            if (met)
            {
                Assert.InRange(Math.Abs(leftover), 0.5, 0.7);
                Assert.Equal(l.ReturnErrorSeconds, leftover);
                AssertLegCloses(u, first.Next, undock + 0.05, undock + 3100.0 - 0.2, l.ReturnErrorSeconds);
                return;
            }
            double lead = undock + 2500.0;
            Assert.False(Frame(u, 3, lead).IsActive);
            Assert.Equal(Clock(u, lead), GhostPlaybackLogic.ResolveStationApproachMapUT(
                u, 3, lead, Clock(u, lead), live, out bool gone, out _));
            Assert.False(gone);
        }

        // No later dock timed, a cycle that does not resolve: no error to hand out.
        [Fact]
        public void TheLaterDocksError_IsOnlyThatDocksOwn()
        {
            MissionRelaunchSchedule s = N.Build(N.Ladder(N.TC).Take(2).ToList(), null);
            Assert.True(s.TryGetStationLeftoverSeconds(0, out _));
            Assert.False(s.TryGetLaterStationLeftoverSeconds(0, out double none));
            Assert.True(double.IsNaN(none));
            s = N.Build(N.Ladder(N.TC), null);
            Assert.False(s.TryGetLaterStationLeftoverSeconds(-5, out _));
            Assert.True(s.TryGetLaterStationLeftoverSeconds(3, out double error));
            Assert.Equal(N.Get(s, 3).NextErrorSeconds, error);
        }

        // ---------------- hidden while docked ----------------

        // catches: B's "docked, so hidden" following the ship to C, B's own piece shown beside live
        // B once the ship left, and one station's absence showing or hiding the other's pair.
        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void EachDockedPair_IsHiddenByItsOwnStation_AndTheShipFliesOn(bool liveB, bool liveC)
        {
            MissionRelaunchSchedule s = N.Build(N.Ladder(N.TC), null);
            GhostPlaybackLogic.LoopUnit u = OnToC(s);
            LiveStations live = Live();
            if (liveB)
                live.Pids.Add(N.B);
            if (liveC)
                live.Pids.Add(N.C);
            LadderLaunch l = N.Get(s, 0);
            double extra = s.LadderExtraSeconds(0);
            foreach (double ut in new[] { 8500.0 - N.UT0, 9000.0 - N.UT0 + extra, 12800.0 - N.UT0 + extra })
            {
                double now = l.LaunchUT + ut;
                bool Hidden(int member, out LoopStationApproachPlan by) => GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                    u, member, now, Clock(u, now), live, out by);
                Assert.Equal(liveB, Hidden(1, out LoopStationApproachPlan byB));
                Assert.Equal(liveB ? N.B : 0u, byB?.StationPid ?? 0u);
                Assert.Equal(liveB, Hidden(2, out _));
                Assert.False(Hidden(0, out _));
                Assert.False(Hidden(3, out _));
                Assert.Equal(liveC, Hidden(4, out LoopStationApproachPlan byC));
                Assert.Equal(liveC ? N.C : 0u, byC?.StationPid ?? 0u);
            }
        }

        // ---------------- the map ----------------

        // catches: the map, Tracking Station and Space Center drawing the ship on the plain clock
        // on its way to C, so it docks beside C there.
        [Fact]
        public void TheMap_FollowsTheSecondApproachToo()
        {
            MissionRelaunchSchedule s = N.Build(N.Ladder(N.TC), N.OnToC());
            GhostPlaybackLogic.LoopUnit u = OnToC(s);
            LadderLaunch l = N.Get(s, 0);
            double meeting = l.LaunchUT + (13000.0 - N.UT0) + s.LadderExtraSeconds(0);
            for (double t = -600.0; t <= 0.0; t += 5.0)
            {
                double map = GhostPlaybackLogic.ResolveStationApproachMapUT(
                    u, 3, meeting + t, Clock(u, meeting + t), Live(N.C), out bool docked, out _);
                Assert.False(docked);
                Assert.InRange(Math.Abs(map - Frame(u, 3, meeting + t).PositionUT), 0.0, 0.26);
            }
            Assert.True(Math.Abs(Frame(u, 3, meeting).SkewSeconds) > 5.0);
        }

        // ---------------- a save on the way ----------------

        // catches: a load on the leg to C that forgets the wait or C's error, so the ship jumps.
        [Fact]
        public void SavedOnTheWayToC_TheShipIsDrawnWhereItWas()
        {
            MissionRelaunchSchedule a = N.Build(N.Ladder(N.TC), N.OnToC());
            GhostPlaybackLogic.LoopUnit before = OnToC(a);
            LadderLaunch l = N.Get(a, 0);
            double mid = l.LaunchUT + (12700.0 - N.UT0) + a.LadderExtraSeconds(0);
            var route = new Route { Id = "r-second", Stops = new List<RouteStop> { new RouteStop() } };
            Assert.True(RouteOrchestrator.RecordLadderBase(route, a, mid));
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Route loaded = RouteCodec.DeserializeFrom(node);
            MissionRelaunchSchedule b = N.Build(
                N.Ladder(N.TC), N.OnToC(), RouteLadderChain.StoredBase(loaded), null, mid);
            GhostPlaybackLogic.LoopUnit after = OnToC(b);
            for (double t = 0.0; t < 600.0; t += 25.0)
            {
                LoopStationApproachFrame x = Frame(before, 3, mid + t), y = Frame(after, 3, mid + t);
                Assert.True(x.IsActive);
                Assert.Equal(x.Stretch, y.Stretch);
                Assert.Equal(x.PositionUT, y.PositionUT, 5);
                Assert.Equal(x.SkewSeconds, y.SkewSeconds, 5);
            }
        }

        // ---------------- the plan ----------------

        // The LSD-6 host's tug docks at B, leaves it and docks there again: the second dock stands
        // for C. Its recordings, its sections, its live station.
        [Fact]
        public void TheUnit_CarriesTheApproachAtItsLaterDock()
        {
            F.Loaded f = F.Load();
            GhostPlaybackLogic.LoopUnit u = N.Unit(f, N.Backing(f, SecondDockUT, F.StationBPid));
            LoopStationApproachPlan first = u.StationApproach, later = first.Next;
            Assert.False(first.IsLaterDock);
            Assert.True(later.IsLaterDock);
            Assert.Null(later.Next);
            Assert.Equal(F.IndexOf(f, "7377d37224ef4c5c8e2ccf53568d9649"), later.CarrierIndex);
            Assert.NotEqual(first.CarrierIndex, later.CarrierIndex);
            Assert.Equal(SecondDockUT, later.DockUT, 1);
            Assert.Equal(StationApproachMode.LiveApproach, later.Mode);
            Assert.InRange(later.RampStartUT, 640.41, later.MeetingUT - 1.0); // the undock from B
            Assert.Equal(2, logLines.Count(x => x.Contains("station approach plan: mode=LiveApproach station=" + F.StationBPid + " ")));

            MissionRelaunchSchedule s = u.RelaunchSchedule;
            for (long c = 0; c < 6; c++)
            {
                LadderLaunch l = N.Get(s, c);
                Assert.Equal(0.0, s.LadderExtraSeconds(c), 6);
                AssertLegCloses(u, later, l.LaunchUT + (640.42 - 471.57), l.LaunchUT + (958.0 - 471.57), l.NextErrorSeconds);
            }
        }

        // Read as a trip from B back to B, that second dock is the return dock. Refused: a station
        // that moved, and a docking ship that never left the station before.
        [Fact]
        public void TheReturnDock_GetsItsApproach_FromItsOwnReading()
        {
            F.Loaded f = F.Load();
            int tug = F.IndexOf(f, "7377d37224ef4c5c8e2ccf53568d9649");
            var windows = StationMeetingDiagnosticTests.Windows((tug, f.Committed[tug].StartUT, f.Committed[tug].EndUT));
            var trip = new Mission
            {
                Id = "trip" + StationLoopCancel.RouteBackingIdSuffix,
                RouteOriginStationPid = F.StationBPid, RouteOriginUndockUT = 640.41, RouteReturnDockUT = SecondDockUT,
            };
            StationLockResult reading = StationOriginLock.ReadReturn(trip, f.Tree, windows, f.Committed, f.Source);
            Assert.True(reading.LeadSeconds > 0.0);
            LoopStationApproachPlan Later(LoopStationApproachPlan previous, out string why)
                => StationApproachPlanBuilder.TryBuildLater(reading, previous, f.Tree, windows, f.Committed, out why);

            LoopStationApproachPlan plan = Later(null, out _);
            Assert.True(plan.IsLaterDock);
            Assert.Equal(tug, plan.CarrierIndex);
            Assert.Equal(F.StationBPid, plan.StationPid);

            Assert.NotNull(Later(Plan(1u, 77, 500.0, 550.0, 580.0, 633.95, false, 4), out _));
            Assert.Null(Later(Plan(1u, 77, 500.0, 550.0, 580.0, 700.0, false), out string early));
            Assert.Contains("does not leave the previous station", early);
            Assert.Null(Later(Plan(1u, 77, 500.0, 550.0, 580.0, 633.95, false, tug), out string kept));
            Assert.Contains("does not leave the previous station", kept);

            F.MoveStation(f, F.StationBPid, 5000.0);
            StationLockMemo.ResetForTesting();
            reading = StationOriginLock.ReadReturn(trip, f.Tree, windows, f.Committed, f.Source);
            Assert.Null(Later(null, out string moved));
            Assert.Contains("does not match", moved);
        }
    }
}
