using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Display;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.DockBranchStationConstraintTests;
using L = Parsek.Tests.LoopedDockFlightFixTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A flight from the ground to a station round the same body leaves whenever the station passes
    /// the launch site as recorded, the whole flight turned with the planet (<see cref="StationOverhead"/>,
    /// docs/dev/plans/plan-route-catch-up-hop.md section 9): on made-up orbits, and over the recorded
    /// pad-to-depot route (`depot-route-recorded`).
    /// </summary>
    [Collection("Sequential")]
    public class StationOverheadTests : IDisposable
    {
        private const string Leaf = "depot-route-recorded";
        private const string BackingTree = "c9ef80ee91b34de2b3717a4fb8bd1226";
        private const uint DepotPid = 3620499050u;
        private const double KerbinTurnSeconds = 21549.425;
        private const double Tau = 2.0 * Math.PI;

        public StationOverheadTests() => Reset();

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            StationLadder.GroundLaunchesTurnForTesting = null;
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            TrajectoryMath.FrameTransform.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        // ---- made-up orbits ----

        private static StationLiveOrbit Station(double altitude, double e = 0.0, double inclination = 0.0)
            => new StationLiveOrbit
            {
                Found = true, LaunchGuid = "g", Packed = true,
                BodyGravParameter = StationMeetingPointTests.KerbinMu,
                BodyRadius = StationMeetingPointTests.KerbinRadius,
                BodyHasAtmosphere = true, BodyAtmosphereDepth = 70000.0,
                Elements = new OrbitSegment
                {
                    bodyName = "Kerbin", semiMajorAxis = StationMeetingPointTests.KerbinRadius + altitude,
                    eccentricity = e, inclination = inclination, longitudeOfAscendingNode = 40.0,
                    argumentOfPeriapsis = 25.0, meanAnomalyAtEpoch = 0.7, epoch = 100.0,
                },
            };

        private const double MeetingUT = 6000.0;

        // A flight that met this very station at MeetingUT.
        private static StationMeetingPoint MeetingOf(StationLiveOrbit s)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                s.Elements, s.BodyGravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit));
            return new StationMeetingPoint
            {
                BodyName = "Kerbin", UT = MeetingUT, Inertial = orbit.GetPositionAtUT(MeetingUT),
            };
        }

        private static StationOverhead Build(StationLiveOrbit s, double bias = 0.0, double lead = 600.0)
        {
            StationOverhead o = StationOverhead.TryBuild(
                MeetingOf(s), s, StationMeetingPointTests.Bodies("Kerbin").Value, bias, 20.0, lead, out string reason);
            Assert.True(o != null, reason);
            return o;
        }

        // catches: a grid on the station's own lap, or one that counts the planet's turn the wrong
        // way. A station 150 km up passes the launch site every 40 minutes, not every 36.
        [Fact]
        public void ARoundStationOverTheEquator_PassesOncePerLapPlusTheTurn_AndEveryPassIsGood()
        {
            StationOverhead o = Build(Station(150000.0));
            double lap = Tau * Math.Sqrt(Math.Pow(750000.0, 3) / StationMeetingPointTests.KerbinMu);
            Assert.Equal(1.0 / (1.0 / lap - 1.0 / KerbinTurnSeconds), o.PeriodSeconds, 3);
            Assert.InRange(o.PeriodSeconds, 2380.0, 2450.0);
            Assert.Equal(1.0, o.UsableShare);
            for (int k = 0; k < 500; k++)
            {
                Assert.True(o.TryReadPass(k * o.PeriodSeconds, out double leftover, out double miss));
                Assert.InRange(leftover, -1e-3, 1e-3);
                Assert.InRange(miss, 0.0, 1.0);
            }
        }

        // catches: a station right over the poles whose passes are counted one way or the other, or not at all, by the last digit of its
        // orbit: the next launch then moved by 29 days after a load.
        [Fact]
        public void AStationOverThePoles_PassesTheSameWhateverItsLastDigitSays()
        {
            StationOverhead exact = Build(Station(150000.0, inclination: 90.0));
            double lap = Tau * Math.Sqrt(Math.Pow(750000.0, 3) / StationMeetingPointTests.KerbinMu);
            Assert.Equal(1.0 / (1.0 / lap - 1.0 / KerbinTurnSeconds), exact.PeriodSeconds, 3);
            foreach (double off in new[] { -1e-12, -1e-13, 1e-13, 1e-12 })
                for (int place = 0; place < 8; place++)
                {
                    StationLiveOrbit s = Station(150000.0, inclination: 90.0 + off);
                    s.Elements.meanAnomalyAtEpoch = place * Tau / 8.0;
                    Assert.Equal(exact.PeriodSeconds, Build(s).PeriodSeconds, 6);
                }
            Assert.True(Build(Station(150000.0, inclination: 91.0)).PeriodSeconds < lap);
        }

        // A flight that waits docked for its window goes up on the last usable pass before it.
        // catches: a pass after the undock, one left out in between, a wait longer than the planner makes room for, and a
        // pass a tilted or stretched station does not make as recorded.
        [Theory]
        [InlineData(0.0, 0.0, 0.0)]
        [InlineData(0.0, 180.0, 500.0)]
        [InlineData(0.04, 0.0, -300.0)]
        [InlineData(0.02, 5.0, 0.0)]
        [InlineData(0.0, 50.0, 900.0)]
        public void TheLastPassBeforeAnUndock_IsTheLatestUsableOne_AndTheWaitFitsItsRoom(double e, double inclination, double bias)
        {
            StationLiveOrbit s = Station(200000.0, e, inclination);
            StationMeetingPoint meeting = MeetingOf(s);
            s.Elements.epoch -= bias;
            StationOverhead o = StationOverhead.TryBuild(meeting, s, StationMeetingPointTests.Bodies("Kerbin").Value, bias, 20.0, 600.0, out string reason);
            Assert.True(o != null, reason);
            double room = o.LongestGapSeconds();
            Assert.False(double.IsInfinity(room));
            var climb = new Parsek.Reaim.ClimbToStation(StationMeetingPointTests.Bodies("Kerbin").Value, MeetingUT, MeetingUT + 5000.0, MeetingUT + 5005.0,
                4990.0, room, o.PeriodSeconds, o.BiasSeconds, o.LastPassBefore);
            for (int i = 0; i < 60; i++)
            {
                double undock = 3.7e7 + i * 7321.0, launch = climb.LaunchShiftSeconds(undock);
                Assert.InRange(climb.WaitSeconds(undock), 0.0, room);
                Assert.True(o.TryReadPass(launch, out double late, out double miss));
                Assert.InRange(late, -0.01, 0.01);
                Assert.InRange(miss, 0.0, o.MissLimitMeters);
                for (long k = (long)Math.Floor((launch + o.BiasSeconds) / o.PeriodSeconds) + 2; k * o.PeriodSeconds - o.BiasSeconds < undock + 4990.0 - 60.0; k++)
                    Assert.False(o.ExactPass(k, out bool usable) <= undock + 4990.0 && usable, "a later pass at " + k);
            }
        }

        // A flight turned into the station's own orbit meets it, whatever its tilt.
        // catches: a tilt said about the path after its turn about the pole, which leads as far past the station as none; one
        // that meets the station's place and crosses its path; and a stretched orbit met at another height.
        [Theory]
        [InlineData(0.0, 3.0, true)]
        [InlineData(0.0, 10.0, true)]
        [InlineData(0.0, 60.0, true)]
        [InlineData(0.05, 0.0, false)]
        public void AFlightTurnedIntoTheStationsOrbit_MeetsATiltedOne(double e, double inclination, bool meets)
        {
            StationLiveOrbit s = Station(150000.0, e, inclination);
            StationMeetingPoint meeting = MeetingOf(s);
            StationOverhead o = Build(s);
            int Usable() => Enumerable.Range(1, 299).Count(k => { o.ExactPass(k, out bool good); return good; });
            int before = Usable();
            Assert.Null(o.TiltAt(o.PeriodSeconds, o.TurnRadians(o.PeriodSeconds)));
            Assert.Equal(meets, o.TryAllowTurnIntoOrbit());
            Assert.Equal(meets, o.TurnsIntoOrbit);
            if (!meets)
                return;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                s.Elements, s.BodyGravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit));
            orbit.GetStateAtUT(MeetingUT, out Vector3d _, out Vector3d flown);
            int tilted = 0;
            for (int k = 1; k < 300; k++)
            {
                double at = o.ExactPass(k, out bool usable), turn = o.TurnRadians(at);
                if (!usable || !(o.TiltAt(at, turn) is TrajectoryMath.AxisTurn tilt))
                    continue;
                tilted++;
                orbit.GetStateAtUT(MeetingUT + at, out Vector3d position, out Vector3d velocity);
                TrajectoryMath.AxisTurn whole = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), turn * 180.0 / Math.PI).After(tilt);
                Assert.InRange((whole.Rotate(meeting.Inertial) - position).magnitude, 0.0, 5.0);
                Assert.InRange((whole.Rotate(flown) - velocity).magnitude, 0.0, 0.01);
            }
            // Far over, a station that keeps to no even step is out of reach of some.
            Assert.InRange(Usable(), inclination > 45.0 ? before + 100 : 299, 299);
            Assert.InRange(tilted, 100, 299 - before);
        }

        [Fact]
        public void AStationFlyingTheOtherWay_PassesMoreOften()
        {
            StationOverhead o = Build(Station(150000.0, 0.0, 180.0));
            double lap = Tau * Math.Sqrt(Math.Pow(750000.0, 3) / StationMeetingPointTests.KerbinMu);
            Assert.Equal(1.0 / (1.0 / lap + 1.0 / KerbinTurnSeconds), o.PeriodSeconds, 3);
            Assert.True(o.TryReadPass(7 * o.PeriodSeconds, out double leftover, out double miss));
            Assert.InRange(leftover, -1e-3, 1e-3);
            Assert.InRange(miss, 0.0, 1.0);
        }

        // catches: the station's head start on the recording read with the wrong sign or left on the
        // station's own clock. Here it runs 300 s ahead of the flight that met it.
        [Theory]
        [InlineData(0.0)]
        [InlineData(180.0)]
        public void AStationAheadOfTheRecording_IsMetWhereItReallyIs(double inclination)
        {
            StationLiveOrbit s = Station(150000.0, 0.0, inclination);
            StationMeetingPoint meeting = MeetingOf(s);
            double n = Math.Sqrt(s.BodyGravParameter / Math.Pow(s.Elements.semiMajorAxis, 3));
            s.Elements.meanAnomalyAtEpoch += 300.0 * n;
            StationOverhead o = StationOverhead.TryBuild(
                meeting, s, StationMeetingPointTests.Bodies("Kerbin").Value, 300.0, 20.0, 600.0, out _);
            Assert.NotNull(o);
            for (int k = -3; k < 40; k++)
            {
                Assert.True(o.TryReadPass(k * o.PeriodSeconds - o.BiasSeconds, out double leftover, out double miss));
                Assert.InRange(leftover, -1e-3, 1e-3);
                Assert.InRange(miss, 0.0, 1.0);
            }
        }

        // The pass read here is the one the "station moved" rule reads: the same turned meeting
        // point, handed to that rule, gives the same distance and the same head start.
        [Theory]
        [InlineData(0.0103, 0.09)]
        [InlineData(0.003, 0.6)]
        public void TheReadPass_IsTheOneTheMovedRuleReads(double e, double inclination)
        {
            StationLiveOrbit s = Station(110000.0, e, inclination);
            StationMeetingPoint meeting = MeetingOf(s);
            StationOverhead o = Build(s);
            for (int k = 1; k < 25; k++)
            {
                double offset = k * o.PeriodSeconds;
                double a = Tau * offset / KerbinTurnSeconds;
                StationMeetingPoint turned = meeting;
                turned.UT += offset;
                turned.Inertial = new Vector3d(
                    Math.Cos(a) * meeting.Inertial.x - Math.Sin(a) * meeting.Inertial.y,
                    Math.Sin(a) * meeting.Inertial.x + Math.Cos(a) * meeting.Inertial.y, meeting.Inertial.z);
                StationOrbitMatchResult m = StationOrbitMatch.Classify(turned, "g", s);
                Assert.True(o.TryReadPass(offset, out double leftover, out double miss));
                Assert.InRange(leftover - m.BiasSeconds, -0.05, 0.05);
                Assert.InRange(miss - m.MissDistanceMeters, -5.0, 5.0);
            }
        }

        // catches: a tilted or stretched station taken on every pass, the ship then docking where
        // it is not.
        [Fact]
        public void ATiltedStation_IsLeftOutWhereItPassesTooFarAway()
        {
            StationOverhead slightly = Build(Station(150000.0, 0.0, 0.1));
            Assert.Equal(1.0, slightly.UsableShare);
            StationOverhead steeply = Build(Station(150000.0, 0.0, 20.0));
            Assert.InRange(steeply.UsableShare, 0.0, 0.2);
            Assert.Contains(Enumerable.Range(1, 60), k => double.IsNaN(steeply.LeftoverOrNaN(k * steeply.PeriodSeconds)));
            // No time to move across: only the passes a moved station would still count as in place.
            StationOverhead noLead = Build(Station(150000.0, 0.0, 0.1), 0.0, 0.0);
            Assert.InRange(noLead.MissLimitMeters, 300.0, 900.0);
            Assert.InRange(noLead.UsableShare, 0.01, 0.8);
        }

        // catches: a pass at the right place and time taken with the station flying another way than the
        // ship comes in. A station tilted by 30 degrees and met over the equator going north crosses the
        // turned point again half a turn of the planet on, going south.
        [Fact]
        public void APassTheOtherWay_IsNoPass()
        {
            StationLiveOrbit s = Station(150000.0, 0.0, 30.0);
            double n = Math.Sqrt(s.BodyGravParameter / Math.Pow(s.Elements.semiMajorAxis, 3));
            s.Elements.meanAnomalyAtEpoch = -s.Elements.argumentOfPeriapsis * Math.PI / 180.0 - n * (MeetingUT - s.Elements.epoch);
            StationOverhead o = Build(s);
            bool otherWay = false;
            for (int k = 0; k < 900; k++)
            {
                double offset = k * KerbinTurnSeconds / 900.0;
                Assert.True(o.TryReadPass(offset, out _, out double miss, out double slant));
                Assert.Equal(double.IsNaN(o.LeftoverOrNaN(offset)), miss > o.MissLimitMeters || slant > StationOverhead.SlantLimit);
                otherWay |= miss <= o.MissLimitMeters && slant > 0.4;
            }
            Assert.True(otherWay);
        }

        // catches: the pass of a station of a later leg, which can be anywhere on its orbit, read on the far
        // side or not at all: always the nearest one, at most about half a lap away.
        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(0.0, 180.0)]
        [InlineData(0.05, 10.0)]
        public void AStationAnywhereOnItsOrbit_IsReadAtItsNearestPass(double e, double inclination)
        {
            StationOverhead o = Build(Station(150000.0, e, inclination));
            double lap = Tau * Math.Sqrt(Math.Pow(750000.0, 3) / StationMeetingPointTests.KerbinMu);
            for (int k = 0; k < 200; k++)
            {
                double offset = 137.0 * k;
                Assert.True(o.TryReadPass(offset, out double leftover, out double miss));
                Assert.InRange(leftover, -0.55 * lap, 0.55 * lap);
                Assert.InRange(miss, 0.0, inclination == 10.0 ? 400000.0 : 1.0);
                double k0 = Math.Round(offset / o.PeriodSeconds);
                if (e == 0.0 && Math.Abs(offset / o.PeriodSeconds - k0) < 0.4)
                    Assert.Equal((offset - k0 * o.PeriodSeconds) * (lap / o.PeriodSeconds), Math.Abs(leftover) * Math.Sign(offset - k0 * o.PeriodSeconds), 0);
            }
        }

        private static PhaseConstraint Ground(string body) => new PhaseConstraint
        {
            Kind = ConstraintKind.Rotation, BodyName = body, PeriodSeconds = KerbinTurnSeconds,
        };

        private static PhaseConstraint Orbiting(string body) => new PhaseConstraint
        {
            Kind = ConstraintKind.VesselOrbital, BodyName = body, PeriodSeconds = 2400.0, AnchorVesselPid = DepotPid,
            StationLocked = true, StationToleranceSeconds = 20.0, PhaseOffsetSeconds = 5000.0,
        };

        [Fact]
        public void OnlyALaunchToOneStationRoundTheSameBody_Turns()
        {
            bool Is(params PhaseConstraint[] c) => StationOverhead.IsGroundLaunchToStation(c, "Kerbin", out _);
            Assert.True(Is(Ground("Kerbin"), Orbiting("Kerbin")));
            Assert.True(StationOverhead.IsGroundLaunchToStation(
                new[] { Orbiting("Kerbin"), Ground("Kerbin") }, "Kerbin", out PhaseConstraint station));
            Assert.Equal(DepotPid, station.AnchorVesselPid);
            Assert.False(Is(Orbiting("Kerbin")));
            Assert.False(Is(Ground("Kerbin"), Orbiting("Mun")));
            Assert.False(Is(Ground("Mun"), Orbiting("Mun")));
            Assert.False(Is(Orbiting("Kerbin"), Orbiting("Kerbin")));
            Assert.False(Is(Ground("Kerbin"), Orbiting("Kerbin"), Orbiting("Kerbin")));
            PhaseConstraint free = Orbiting("Kerbin");
            free.StationLocked = false;
            Assert.False(Is(Ground("Kerbin"), free));
        }

        // catches: a chain with no good pass timed to the station alone, from a launch site that is
        // not under it. It waits, and searches on once the clock is there.
        [Fact]
        public void WithNoGoodPass_TheChainWaitsAndSearchesOn()
        {
            // Ten kilometres higher than the flight met it, and no time to move across: no pass fits.
            StationLiveOrbit s = Station(160000.0);
            StationOverhead o = StationOverhead.TryBuild(
                MeetingOf(Station(150000.0)), s, StationMeetingPointTests.Bodies("Kerbin").Value, 0.0, 1e-9, 0.0, out _);
            Assert.NotNull(o);
            PhaseConstraint station = Orbiting("Kerbin");
            Assert.True(StationLadder.TryBuildOverheadSchedule(
                station, o, 1000.0, 9000.0, out MissionRelaunchSchedule sched, 5000.0, null, default, "t"));
            Assert.True(sched.IsPendingNoLaunch);
            double again = sched.NoLaunchScannedUntilUT;
            Assert.False(sched.TryGetLadderLaunchAfter(again + 1.0, out _));
            Assert.True(sched.NoLaunchScannedUntilUT > again);
        }

        // A loop from the ground (docs/dev/route-and-loop-rules.md, loops): the same passes, counted from
        // the loop's own anchor. catches: a chain another build, a warp or a rewind changes, one that
        // ends after 65536 launches, a launch on a pass that is too far off or over the run before it.
        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(0.0, 180.0)]
        [InlineData(0.01, 2.0)]
        public void ALoopsLaunches_FollowFromItsAnchorAlone(double e, double inclination)
        {
            const double span = 7000.0, floor = 9000.0;
            StationOverhead o = Build(Station(150000.0, e, inclination));
            PhaseConstraint station = Orbiting("Kerbin");
            MissionRelaunchSchedule New()
            {
                Assert.True(StationLadder.TryBuildOverheadSchedule(
                    station, o, 1000.0, floor, out MissionRelaunchSchedule s, span, null, default, "t", loopChain: true));
                return s;
            }
            MissionRelaunchSchedule played = New();
            var all = new List<LadderLaunch>();
            for (double ut = 0.0; ut < floor + 2.1 * played.LoopEraSeconds; ut = all[all.Count - 1].LaunchUT)
            {
                Assert.True(played.TryGetLadderLaunchAfter(ut, out LadderLaunch l));
                Assert.True(o.TryReadPass(l.LaunchUT - 1000.0, out double leftover, out double miss));
                Assert.InRange(leftover, -20.0, 20.0);
                Assert.InRange(miss, 0.0, o.MissLimitMeters);
                Assert.True(l.LaunchUT >= (all.Count == 0 ? floor : ut + span) - 1e-3);
                Assert.True(all.Count == 0 || l.Cycle > all[all.Count - 1].Cycle);
                all.Add(l);
            }
            Assert.True(all.Count > 200);
            for (int i = 0; i < all.Count - 1; i += 1 + all.Count / 50)
                foreach (MissionRelaunchSchedule s in new[] { New(), played })
                {
                    double ut = 0.5 * (all[i].LaunchUT + all[i + 1].LaunchUT);
                    Assert.True(s.TryResolveActiveLaunch(ut, out double launchUT, out long cycle));
                    Assert.Equal(all[i].LaunchUT, launchUT);
                    Assert.Equal(all[i].Cycle, cycle);
                    Assert.Equal(all[i + 1].LaunchUT, s.NextLaunchAfter(ut));
                }
            Assert.True(New().TryResolveActiveLaunch(1e10, out double late, out _));
            Assert.InRange(1e10 - late, 0.0, 20.0 * span);
        }

        // ---- the recorded route ----

        internal static MissionRelaunchSchedule Schedule(
            out GhostPlaybackLogic.LoopUnit unit, out StationLiveOrbit depot,
            Action<Route> change = null, Func<StationLiveOrbit, StationLiveOrbit> move = null)
            => Schedule(out unit, out depot, out _, out _, change, move);

        private static MissionRelaunchSchedule Schedule(
            out GhostPlaybackLogic.LoopUnit unit, out StationLiveOrbit depot,
            out GhostPlaybackLogic.LoopUnitSet set, out IReadOnlyList<Recording> committed,
            Action<Route> change = null, Func<StationLiveOrbit, StationLiveOrbit> move = null)
        {
            L.LoadedFixture f = L.Load(Leaf, BackingTree);
            Assert.NotNull(f);
            if (move != null)
                f.Source.Live[DepotPid] = move(f.Source.Live[DepotPid]);
            depot = f.Source.Live[DepotPid];
            ConfigNode root = ConfigNode.Load(Path.Combine(F.FixtureDir(Leaf), "persistent.sfs"));
            Route route = Route.DeserializeFrom(F.FindNodeWithChild(root, "ROUTES").GetNode("ROUTES").GetNode("ROUTE"));
            change?.Invoke(route);
            RecordingStore.AddCommittedTreeForTesting(f.Tree);
            Mission mission = RouteBackingMission.BuildMission(route, f.SaveUT);
            committed = f.Committed;
            set = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed,
                LoopTiming.DefaultLoopIntervalSeconds, f.Source, ParsekSettings.LandingBodyAlignmentMode, false);
            unit = set.UnitsByOwner.Values.Single();
            return unit.RelaunchSchedule;
        }

        // catches: a pad route left waiting for the day launch site and station both stand as
        // recorded (this one: 40 days without a launch after its fourth).
        [Fact]
        public void TheRecordedPadRoute_LeavesOnEveryPassItHasTimeFor()
        {
            StationLadder.GroundLaunchesTurnForTesting = true;
            MissionRelaunchSchedule s = Schedule(out GhostPlaybackLogic.LoopUnit unit, out StationLiveOrbit depot);
            Assert.True(s.IsStationLadder);
            Assert.False(s.TryGetLadderStartStation(out _, out _, out _));
            double lap = Tau * Math.Sqrt(Math.Pow(depot.Elements.semiMajorAxis, 3) / depot.BodyGravParameter);
            double pass = 1.0 / (1.0 / lap - 1.0 / KerbinTurnSeconds);
            double span = unit.SpanEndUT - unit.SpanStartUT;
            double previous = double.NaN;
            for (long cycle = s.LadderFirstCycle; cycle < s.LadderFirstCycle + 200; cycle++)
            {
                Assert.True(s.TryGetLadderLaunch(cycle, out LadderLaunch l));
                Assert.Equal((byte)1, l.Rung);
                Assert.InRange(l.DestinationErrorSeconds, -20.3, 20.3);
                Assert.True(s.TryGetStationLeftoverSeconds(cycle, out double leftover));
                Assert.Equal(l.DestinationErrorSeconds, leftover);
                if (!double.IsNaN(previous))
                {
                    double gap = l.LaunchUT - previous, passes = gap / pass;
                    Assert.Equal(Math.Round(passes), passes, 6);
                    Assert.InRange(gap, span, span + 3.0 * pass);
                }
                previous = l.LaunchUT;
            }
        }

        private static Vector3d PlaceAt(OrbitSegment seg, double mu, double ut)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                seg, mu, out BallisticExtrapolator.TwoBodyOrbit orbit));
            return orbit.GetPositionAtUT(ut);
        }

        internal static Vector3d TurnedBy(Vector3d v, double seconds)
        {
            double a = Tau * seconds / KerbinTurnSeconds;
            return new Vector3d(v.x * Math.Cos(a) - v.y * Math.Sin(a), v.x * Math.Sin(a) + v.y * Math.Cos(a), v.z);
        }

        // catches: a launch timed for the turned flight and drawn on the recorded orbits, or on orbits
        // turned the other way. Every recorded orbit of every launch stands over the ground it was
        // recorded over, on each surface that draws it, and the last one before the dock leads to the
        // live station as closely as the recorded one did to the recorded station.
        [Fact]
        public void EveryOrbitOfEveryLaunch_KeepsItsPlaceOverTheGround_AndLeadsToTheLiveStation()
        {
            StationLadder.GroundLaunchesTurnForTesting = true;
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => KerbinTurnSeconds;
            MissionRelaunchSchedule s = Schedule(out GhostPlaybackLogic.LoopUnit unit, out StationLiveOrbit depot,
                out GhostPlaybackLogic.LoopUnitSet set, out IReadOnlyList<Recording> committed);
            Assert.NotNull(s.PathTurn);
            double mu = depot.BodyGravParameter;
            var body = (CelestialBody)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(CelestialBody));
            var cache = new LoopTurnBackBodiesCache();
            double meetUT = unit.StationApproach.DockUT;
            double closest = double.PositiveInfinity;
            int orbits = 0;
            for (long cycle = s.LadderFirstCycle; cycle < s.LadderFirstCycle + 40; cycle++)
            {
                Assert.True(s.TryGetLadderLaunch(cycle, out LadderLaunch l));
                double offset = l.LaunchUT - unit.SpanStartUT;
                OrbitSegment last = default;
                foreach (int m in unit.MemberIndices)
                {
                    Recording rec = committed[m];
                    foreach (OrbitSegment seg in rec.OrbitSegments)
                    {
                        if (seg.startUT < unit.SpanStartUT || seg.endUT > unit.SpanEndUT)
                            continue;
                        LoopTurnBack back = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                            m, seg.endUT + offset, seg.endUT, committed, set, cache);
                        Assert.True(back.TurnsWithGround);
                        Assert.True(back.BodyFixedShiftFor("Kerbin").IsNone);
                        OrbitSegment drawn = GhostPlaybackLogic.TurnMapTailSegment(rec, seg, offset, body, "test", back);
                        Vector3d want = TurnedBy(PlaceAt(seg, mu, seg.endUT), offset);
                        Assert.InRange((PlaceAt(drawn, mu, seg.endUT) - want).magnitude, 0.0, 0.5);
                        // A burn's samples between two such orbits on the map: turned about the pole by the
                        // orbit's own turn before they are fitted, so nothing is left for the fit to bend.
                        Vector3d sample = PlaceAt(seg, mu, seg.endUT);
                        double pole = GhostTrajectoryPolylineRenderer.LegPoleTurnDegrees(rec, null, seg, drawn);
                        Assert.InRange((TurnedBy(sample, pole / 360.0 * KerbinTurnSeconds) - want).magnitude, 0.0, 0.5);
                        // The flight ghost's own turn, on an orbit section and past one, and the Space Center's.
                        Assert.Equal(-offset, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(back, "Kerbin").Seconds, 6);
                        Assert.Equal(-offset, GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                            rec, seg, true, seg.endUT, seg.endUT + offset, 0.0, back.PathTurn), 6);
                        double kscTurn = double.NaN;
                        ParsekKSC.ResolveKscTailTurn(rec, seg, seg.endUT,
                            (string n, BodyFixedTurn shift, out GhostPlaybackLogic.TailPlanetTurn t) =>
                            {
                                kscTurn = shift.Seconds;
                                t = default;
                                return false;
                            }, -offset, 0.0, back.PathTurn);
                        Assert.Equal(-offset, kscTurn, 6);
                        orbits++;
                        if (seg.endUT <= meetUT + 1.0 && seg.endUT > last.endUT)
                            last = drawn;
                    }
                }
                Vector3d station = PlaceAt(depot.Elements, mu, meetUT + offset);
                double gap = (PlaceAt(last, mu, meetUT) - station).magnitude;
                // Within what the ship may move across on the way in (StationOverhead.MissLimitMeters).
                Assert.InRange(gap, 0.0, 17000.0);
                closest = Math.Min(closest, gap);
            }
            Assert.InRange(closest, 0.0, 500.0);
            Assert.True(orbits >= 40);
        }

        [Fact]
        public void WithTheRuleOff_NoRecordedOrbitTurns()
        {
            StationLadder.GroundLaunchesTurnForTesting = false;
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => KerbinTurnSeconds;
            Schedule(out GhostPlaybackLogic.LoopUnit unit, out _,
                out GhostPlaybackLogic.LoopUnitSet set, out IReadOnlyList<Recording> committed);
            foreach (int m in unit.MemberIndices)
            {
                LoopTurnBack back = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                    m, unit.SpanStartUT + 90000.0, unit.SpanStartUT, committed, set, new LoopTurnBackBodiesCache());
                Assert.False(back.TurnsWithGround);
                foreach (OrbitSegment seg in committed[m].OrbitSegments)
                    if (!seg.isPredicted)
                        Assert.Equal(0.0, GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(committed[m], seg, 90000.0, back));
            }
        }

        [Fact]
        public void WithTheRuleOff_OrWithASecondStop_ThePadRouteKeepsItsWindows()
        {
            StationLadder.GroundLaunchesTurnForTesting = false;
            MissionRelaunchSchedule today = Schedule(out _, out _);
            Assert.False(today != null && today.IsStationLadder);
            Reset();
            StationLadder.GroundLaunchesTurnForTesting = true;
            Assert.False(Schedule(out _, out _, r => r.Stops.Insert(0, new RouteStop())).IsStationLadder);
        }
    }
}
