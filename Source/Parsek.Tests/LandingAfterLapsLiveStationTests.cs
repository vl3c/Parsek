using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;
using L = Parsek.Tests.LoopedDockFlightFixTests;
using W = Parsek.Tests.LoopedDockLeadDerotationTests;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// A landing after changed laps, built whole with a station that is there: the recorded pad flight of
    /// `bdock-relative-recorded` (parking laps, dock with the live station, undock), flown on in memory
    /// through one more orbit to a landing, as a supply route and as a loop.
    /// </summary>
    [Collection("Sequential")]
    public class LandingAfterLapsLiveStationTests : IDisposable
    {
        private const string Carrier = "be48cb1e00854ae99cb77045cd996d56";
        private const double Day = 21549.425, LastStart = 8900.0;

        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public LandingAfterLapsLiveStationTests(ITestOutputHelper output)
        {
            this.output = output;
            Reset();
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.TestSinkForTesting = line => lines.Add(line);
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
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            GhostPlaybackLogic.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        private sealed class Flight
        {
            public L.LoadedFixture F;
            public Mission Mission;
            public int Ship, Carrier;
            public double DockUT, LastEnd, TouchdownUT, EndUT;
            public GhostPlaybackLogic.LoopUnitSet Units;
            public GhostPlaybackLogic.LoopUnit Unit;
            public MissionRelaunchSchedule Schedule => Unit.RelaunchSchedule;

            public void Build()
            {
                Units = MissionLoopUnitBuilder.Build(
                    new List<Mission> { Mission }, new[] { F.Tree }, F.Committed, 30.0, F.Source);
                Unit = Assert.Single(Units.UnitsByOwner.Values);
            }

            public double Launch(long k)
            {
                Assert.True(Schedule.TryGetLaunchUT(k, out double ut));
                return ut;
            }

            // The live time at which launch k reads a recorded instant that lies after its wait.
            public double LiveAfterWait(long k, double ut)
            {
                Assert.True(Schedule.TryGetLaunchTiming(k, out LaunchTimingEntry t));
                return Launch(k) + t.EffectiveSpanSeconds - (Unit.SpanEndUT - ut);
            }

            public double Wait(long k)
            {
                Assert.True(Schedule.TryGetLaunchTiming(k, out LaunchTimingEntry t));
                return t.Inserts?.Where(i => i.Holds).Sum(i => i.Seconds) ?? 0.0;
            }

            public double ShiftAt(double live, double loopUT)
                => GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(Ship, live, loopUT, Units);

            public double Clock(double live)
            {
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, live, out double loopUT, out _));
                return loopUT;
            }
        }

        private static Flight Fly(bool route)
        {
            L.LoadedFixture f = L.Load("bdock-relative-recorded", L.Lsd1Tree);
            Assert.True(f != null, "the committed bdock-relative-recorded fixture is missing");
            Recording ship = f.Tree.Recordings.Values.Single(r => r.RecordingId.StartsWith("7f40e4ac", StringComparison.Ordinal));
            Recording carrier = f.Tree.Recordings[Carrier];
            OrbitSegment last = carrier.OrbitSegments[carrier.OrbitSegments.Count - 1];
            double lap = 2.0 * Math.PI * Math.Sqrt(Math.Pow(last.semiMajorAxis, 3.0) / StationMeetingPointTests.KerbinMu);
            last.startUT = LastStart;
            last.endUT = LastStart + 1.6 * lap;
            ship.OrbitSegments.Add(last);
            double down = last.endUT + 400.0, touchdown = down + 500.0, end = touchdown + 100.0;
            foreach (TrackSection s in new[]
            {
                Section(SegmentEnvironment.Atmospheric, down, touchdown),
                Section(SegmentEnvironment.SurfaceStationary, touchdown, end),
            })
            {
                ship.TrackSections.Add(s);
                ship.Points.AddRange(s.frames);
            }
            ship.ExplicitEndUT = end;
            ship.TerminalStateValue = TerminalState.Landed;
            double dockUT = f.Tree.BranchPoints.Single(b => b.Type == BranchPointType.Dock).UT;
            return new Flight
            {
                F = f,
                Ship = f.Committed.IndexOf(ship),
                Carrier = f.Committed.IndexOf(carrier),
                DockUT = dockUT, LastEnd = last.endUT, TouchdownUT = touchdown, EndUT = end,
                Mission = new Mission(route ? "r" + StationLoopCancel.RouteBackingIdSuffix : "m", L.Lsd1Tree, "laps")
                {
                    LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopAnchorUT = f.SaveUT,
                    KnownTrip = route ? MissionTripTestSupport.Trip(0u, double.NaN, (L.StationPid, dockUT)) : null,
                },
            };
        }

        private static TrackSection Section(SegmentEnvironment kind, double start, double end)
            => new TrackSection
            {
                startUT = start, endUT = end, environment = kind, referenceFrame = ReferenceFrame.Absolute,
                frames = new List<TrajectoryPoint> { At(start), At(end) }, checkpoints = new List<OrbitSegment>(),
            };

        private static TrajectoryPoint At(double ut)
            => new TrajectoryPoint { ut = ut, bodyName = "Kerbin", latitude = 0.1, longitude = -74.0 };

        private string N(double v) => v.ToString("F1", CultureInfo.InvariantCulture);

        // What the approach leaves open at the dock: there the ship is held on the live station, which passed the
        // recorded dock `leftover` seconds earlier, so the rest is the station's distance from it back then.
        private static double DockGapMeters(Flight f, long k, out double leftover)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                f.F.Source.Live[L.PiecePid].Elements, StationMeetingPointTests.KerbinMu, out TwoBodyOrbit station));
            double plain = f.LiveAfterWait(k, f.DockUT) - f.Wait(k);
            for (double live = plain - 60.0; live < plain + 60.0; live += 0.05)
            {
                LoopStationApproachFrame frame = GhostPlaybackEngine.ResolveStationApproachFrame(
                    f.Unit, f.Carrier, live, f.Clock(live));
                if (!(frame.PositionUT >= f.DockUT - 0.05))
                    continue;
                Assert.True(frame.IsLiveStretch);
                Assert.False(frame.LeftoverClamped);
                Assert.Equal(1.0, frame.Weight);
                leftover = frame.AppliedLeftoverSeconds;
                List<TrajectoryPoint> frames = f.F.Committed[f.Carrier].TrackSections.Last().bodyFixedFrames;
                Assert.True(W.SampleBodyFixed(frames, f.DockUT, live - f.DockUT, 1.0, out Vector3d dock));
                Assert.True(W.InertialToBodyFixedAt(station.GetPositionAtUT(live - leftover), live, out Vector3d there));
                return (dock - there).magnitude;
            }
            throw new Xunit.Sdk.XunitException("launch " + k + " never reaches its dock");
        }

        // catches: a wait worked out only on made-up schedules: with a live station the approach has to
        // close the dock of every launch, and the same launch has to come down on its place.
        [Fact]
        public void ARoute_DocksWithTheLiveStation_ThenLandsOnItsPlace()
        {
            Flight f = Fly(route: true);
            f.Build();
            Assert.True(f.Schedule.IsStationLocked);
            Assert.True(f.Schedule.HasPhasingKnob);
            Assert.NotNull(f.Schedule.Landing?.Wait);
            Assert.Equal(StationApproachMode.LiveApproach, f.Unit.StationApproach.Mode);
            Assert.InRange(f.LastEnd - f.Schedule.Landing.Wait.HoldUT, 0.0, 0.01);
            var laps = new HashSet<double>();
            for (long k = 0; k < 6; k++)
            {
                double gap = DockGapMeters(f, k, out double leftover);
                double live = f.LiveAfterWait(k, f.TouchdownUT);
                f.Schedule.TryGetLaunchTiming(k, out LaunchTimingEntry t);
                double before = f.ShiftAt(f.LiveAfterWait(k, LastStart + 100.0) - f.Wait(k), LastStart + 100.0);
                laps.Add(t.KeptRevs);
                output.WriteLine("launch " + k + " at " + N(f.Launch(k)) + " laps " + t.KeptRevs + " moved by " + N(before)
                    + " s, dock gap " + N(gap) + " m after " + N(leftover) + " s, wait " + N(f.Wait(k)) + " s, landing shift "
                    + f.ShiftAt(live, f.TouchdownUT).ToString("R", CultureInfo.InvariantCulture));
                Assert.True(gap < 3000.0, "launch " + k + " dock gap " + N(gap) + " m");
                Assert.Equal(f.TouchdownUT, f.Clock(live), 3);
                Assert.Equal(0.0, f.ShiftAt(live, f.TouchdownUT), 3);
                Assert.False(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                    f.Unit, f.Ship, live, f.TouchdownUT, new AlwaysLive()));
                if (k > 0)
                    Assert.True(f.Launch(k) >= f.LiveAfterWait(k - 1, f.EndUT) - 1e-3);
            }
            Assert.True(laps.Count > 1, "the launches change their laps");
        }

        private sealed class AlwaysLive : IStationApproachLiveQuery
        {
            public bool IsStationLive(LoopStationApproachPlan plan, double frameUT) => true;
        }

        // catches: a loop held for a landing that needs no wait: it leaves when the station passes over the pad, turned
        // with the ground and with its recorded laps. And its landing not drawn, or beside its place.
        [Fact]
        public void ALoop_LeavesUnderTheStation_AndLandsOnItsPlaceWithoutAWait()
        {
            Flight f = Fly(route: false);
            f.Build();
            Assert.True(f.Schedule.IsLoopChain);
            Assert.Null(f.Schedule.Landing);
            for (long k = 0; k < 4; k++)
            {
                double live = f.Launch(k) + f.TouchdownUT - f.Unit.SpanStartUT;
                Assert.Equal(f.TouchdownUT, f.Clock(live), 3);
                Assert.Equal(0.0, f.ShiftAt(live, f.TouchdownUT), 3);
                Assert.False(GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                    f.Unit, f.Ship, live, f.TouchdownUT, new AlwaysLive()));
            }
        }

        // catches: a run finished on the clock of 1.0.5 given a wait it was not started with.
        [Fact]
        public void TheEarlierRules_WaitForNoLanding()
        {
            Flight f = Fly(route: true);
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                f.Mission, new[] { f.F.Tree }, f.F.Committed, 30.0, f.F.Source, TransitedBodyRotationMode.Loose, false,
                out GhostPlaybackLogic.LoopUnit earlier));
            Assert.True(earlier.RelaunchSchedule.HasPhasingKnob);
            Assert.Null(earlier.RelaunchSchedule.Landing);
            Assert.False(earlier.Launches.PlaysOnAfterWait(f.F.Committed[f.Carrier].RecordingId, out _));
            Assert.Null(earlier.Launches.ConicsTurnFromUT(f.Ship));
            f.Build();
            Assert.Equal(f.Schedule.Landing.ConicsTurnFromUT(f.Ship), f.Unit.Launches.ConicsTurnFromUT(f.Ship));
            Assert.True(f.Unit.Launches.ConicsTurnFromUT(f.Ship) > f.Schedule.Landing.Wait.HoldUT);
        }

        // catches: a rebuild in the middle of a launch that times it anew, before, in or after its wait,
        // with what the last build left in memory and, as after a load, without it.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARebuildWhileALaunchIsInTheAir_KeepsItsTimes(bool afterALoad)
        {
            Flight f = Fly(route: true);
            f.Build();
            long k = Enumerable.Range(0, 6).First(i => f.Wait(i) > 60.0);
            double launch = f.Launch(k), wait = f.Wait(k), down = f.LiveAfterWait(k, f.TouchdownUT);
            double holds = f.LiveAfterWait(k, f.Schedule.Landing.Wait.HoldUT);
            foreach (double now in new[] { launch + 100.0, holds - wait - 50.0, holds - 0.5 * wait, holds + 50.0, down + 10.0 })
            {
                double clock = f.Clock(now);
                if (afterALoad)
                {
                    StationLockMemo.ResetForTesting();
                    StationLaunchCommitment.ResetForTesting();
                    StationLoopCancel.ResetForTesting();
                }
                f.Build();
                Assert.True(f.Schedule.TryResolveActiveLaunch(now, out double active, out long cycle));
                Assert.Equal(launch, active, 6);
                Assert.Equal(wait, f.Wait(cycle), 6);
                Assert.Equal(down, f.LiveAfterWait(cycle, f.TouchdownUT), 6);
                Assert.Equal(clock, f.Clock(now), 6);
            }
        }

        // catches: a launch in the air when the wait before a landing arrives with a new version getting that wait added
        // to its flight, and a first launch of the new timing that does not wait.
        [Theory]
        [InlineData(0.3)]
        [InlineData(0.9)]
        public void ARunUnderWay_WhenTheWaitArrives_IsFinishedWithoutIt(double share)
        {
            Flight f = Fly(route: true);
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                f.Mission, new[] { f.F.Tree }, f.F.Committed, 30.0, f.F.Source, TransitedBodyRotationMode.Loose, false,
                out GhostPlaybackLogic.LoopUnit old));
            Assert.True(old.RelaunchSchedule.TryGetLaunchUT(2, out double launch));
            double from = launch + share * (old.SpanEndUT - old.SpanStartUT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(old, from, out double flying, out double until));
            Assert.Equal(launch, flying, 3);
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            f.Mission.LoopTrueWindowsFromUT = from;
            f.Build();
            Assert.NotNull(f.Schedule.Landing?.Wait);
            Assert.NotNull(f.Unit.EarlierRun);
            Assert.Equal(until, f.Unit.EarlierRun.UntilUT, 3);
            for (int i = 0; i < 40; i++)
            {
                double ut = from + (until - from - 0.01) * i / 40.0;
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(old, ut, out double was, out long wasCycle));
                GhostPlaybackLogic.LoopUnit now = f.Unit.At(ut);
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(now, ut, out double at, out long cycle));
                Assert.Equal((was, wasCycle), (at, cycle));
            }
            Assert.True(f.Launch(0) >= until - 0.01);
            for (long k = 0; k < 3; k++)
                Assert.Equal(0.0, f.ShiftAt(f.LiveAfterWait(k, f.TouchdownUT), f.TouchdownUT), 3);
        }

        // catches: a stage that comes down beside its place after changed laps, one that stops in the air
        // while the ship waits, and one left out that lands where it did.
        [Fact]
        public void ADroppedStage_IsDrawnOnlyByLaunchesThatBringItDownOnItsPlace()
        {
            Flight f = Fly(route: true);
            int ascent = f.F.Committed.FindIndex(r => r.IsDebris && r.StartUT > 400.0 && r.StartUT < 410.0);
            f.F.Committed[ascent].LoopSyncParentIdx = f.F.Committed.FindIndex(r => r.RecordingId.StartsWith("0f8785cf", StringComparison.Ordinal));
            int between = AddStage(f, 8860.0, 10500.0), across = AddStage(f, 8860.0, f.LastEnd + 300.0),
                after = AddStage(f, f.LastEnd + 50.0, f.LastEnd + 600.0), stays = AddStage(f, 8860.0, 10500.0, lands: false);
            f.Build();
            int left = 0;
            for (long k = 0; k < 6; k++)
            {
                f.Schedule.TryGetLaunchTiming(k, out LaunchTimingEntry t);
                f.Schedule.TryGetLaunchEventShiftSeconds(k, 9000.0, out double moved);
                bool changed = Math.Abs(moved) > 1.0;
                left += changed ? 1 : 0;
                Assert.Equal(changed, f.Unit.Launches.LeavesOutDroppedStage(between, k));
                Assert.Equal(changed, f.Unit.Launches.LeavesOutDroppedStage(across, k));
                foreach (int drawn in new[] { after, stays, ascent })
                    Assert.False(f.Unit.Launches.LeavesOutDroppedStage(drawn, k));
                double live = f.LiveAfterWait(k, f.LastEnd + 600.0);
                Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(
                    f.Ship, live, f.LastEnd + 600.0, f.Units, after), 3);
            }
            Assert.True(left > 0, "some launch changes its laps");

            // The engine takes such a stage away, and its census does not expect it.
            var engine = new GhostPlaybackEngine(null);
            engine.SetLoopUnits(f.Units);
            List<IPlaybackTrajectory> all = f.F.Committed.Cast<IPlaybackTrajectory>().ToList();
            var ctx = new FrameContext
            {
                currentUT = f.LiveAfterWait(0, 9500.0) - f.Wait(0), warpRate = 1f, protectedIndex = -1,
                protectedLoopCycleIndex = -1, autoLoopIntervalSeconds = 30,
            };
            Assert.Equal(9500.0, f.Clock(ctx.currentUT), 3);
            Assert.True(engine.TryResolveCensusExpectedUT(stays, all, ctx, out _));
            Assert.False(engine.TryResolveCensusExpectedUT(between, all, ctx, out _));
            // The clock the watch camera and the far watch follow says the same.
            Assert.True(engine.TryResolveLoopRiderPlaybackUT(stays, all, ctx.currentUT, 30.0, -1, out _, out _));
            Assert.False(engine.TryResolveLoopRiderPlaybackUT(between, all, ctx.currentUT, 30.0, -1, out _, out _));
            engine.DestroyGhostResourcesOverrideForTesting = _ => { };
            var state = new GhostPlaybackState { vesselName = "stage", loopCycleIndex = 0 };
            engine.ghostStates[between] = state;
            bool active = true;
            Assert.True(engine.TryUpdateLoopSyncedDebris(
                between, all[between], default(TrajectoryPlaybackFlags), ctx, all, false, false,
                8860.0, true, true, false, false, ref state, ref active));
            Assert.False(engine.ghostStates.ContainsKey(between));
            Assert.Contains(lines, l => l.Contains("dropped stage #" + between) && l.Contains("not drawn"));
        }

        // The recorded depot route (lane LSD-13): the ship brings its depot, docks another ship at it, leaves
        // it in orbit. Here it also flies home after the undock, or stays up.
        private static long DepotRouteLaunches(bool flyHome, double depotSeenFor, out MissionRelaunchSchedule schedule)
        {
            RouteDestinationLockTests.Loaded f = RouteDestinationLockTests.Load(
                "depot-route-recorded", "c9ef80ee91b34de2b3717a4fb8bd1226");
            Recording ship = f.Committed.Single(r => r.RecordingId.StartsWith("efb9be71", StringComparison.Ordinal));
            Recording depot = f.Committed.Single(r => r.RecordingId.StartsWith("ef23bb0d", StringComparison.Ordinal));
            OrbitSegment on = depot.OrbitSegments[0];
            on.semiMajorAxis = 809204.0;
            on.eccentricity = 0.0072;
            on.inclination = 0.11;
            on.startUT = 17650.0;
            on.endUT = 21650.0;
            ship.OrbitSegments.Add(on);
            if (flyHome)
            {
                foreach (TrackSection s in new[]
                {
                    Section(SegmentEnvironment.Atmospheric, 22000.0, 22500.0),
                    Section(SegmentEnvironment.SurfaceStationary, 22500.0, 22600.0),
                })
                {
                    ship.TrackSections.Add(s);
                    ship.Points.AddRange(s.frames);
                }
                ship.TerminalStateValue = TerminalState.Landed;
            }
            ship.ExplicitEndUT = 22600.0;
            if (depotSeenFor > 0.0)
            {
                on.endUT = 17623.0 + depotSeenFor;
                depot.OrbitSegments.Add(on);
                depot.ExplicitEndUT = on.endUT;
            }
            BranchPoint dock = f.Tree.BranchPoints.Single(b => b.Type == BranchPointType.Dock);
            var mission = new Mission("r" + StationLoopCancel.RouteBackingIdSuffix, f.Tree.Id, "depot")
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopAnchorUT = 23000.0,
                KnownTrip = MissionTripTestSupport.Trip(0u, double.NaN, (dock.TargetVesselPersistentId, dock.UT)),
            };
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            schedule = Assert.Single(set.UnitsByOwner.Values).RelaunchSchedule;
            Assert.True(schedule.TryResolveActiveLaunch(23000.0 + 1000.0 * 21549.425, out _, out long last));
            return last + 1;
        }

        // catches: a route that brings its own depot launching 16 times in 1000 days instead of 133, because the
        // depot left in orbit was recorded on past the ship's wait.
        [Fact]
        public void ADepotLeftInOrbit_DoesNotForbidTheWait()
        {
            long up = DepotRouteLaunches(false, 0.0, out _);
            long gone = DepotRouteLaunches(true, 0.0, out MissionRelaunchSchedule without);
            long seen = DepotRouteLaunches(true, 4970.0, out MissionRelaunchSchedule with);
            output.WriteLine("launches in 1000 days: no landing " + up + ", landing " + gone + ", with the depot beside " + seen);
            Assert.NotNull(without.Landing?.Wait);
            Assert.NotNull(with.Landing?.Wait);
            Assert.Contains("playsOn=1", with.Landing.ToString());
            Assert.True(up > 100);
            Assert.True(seen >= 0.95 * up);
        }

        private static int AddStage(Flight f, double start, double end, bool lands = true)
        {
            var stage = new Recording
            {
                RecordingId = "stage" + f.F.Committed.Count, VesselName = "stage", IsDebris = true,
                LoopSyncParentIdx = f.Ship, ExplicitStartUT = start, ExplicitEndUT = end,
                TerminalStateValue = lands ? TerminalState.Destroyed : TerminalState.Orbiting,
            };
            TrackSection s = Section(lands ? SegmentEnvironment.Atmospheric : SegmentEnvironment.ExoBallistic, start, end);
            stage.TrackSections.Add(s);
            stage.Points.AddRange(s.frames);
            f.F.Committed.Add(stage);
            return f.F.Committed.Count - 1;
        }
    }
}
