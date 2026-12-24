using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.LoopRules;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    using D = StationMeetingDiagnosticTests;
    using MemberWindow = GhostPlaybackLogic.LoopUnit.MemberWindow;

    /// <summary>
    /// A vessel met on the ground is no station: it turns with its body, so a loop that meets it waits for the ground it
    /// stands on and nothing else (<see cref="MissionPeriodicity.LeaveOutBases"/>). Held on the recorded rover and miner
    /// flights, whose second after an undock is written relative to the vessel left behind, and on built shapes for the
    /// meetings that no recording holds: both sides of a pair, in space, on the ground and both.
    /// </summary>
    [Collection("Sequential")]
    public class BasesOnTheGroundTests : IDisposable
    {
        private const uint ShipPid = 11u, BasePid = 22u, OtherPid = 33u;
        private const string ShipGuid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", BaseGuid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        private const double Start = 100.0, Met = 200.0;
        private const string Kerbin = "Kerbin";
        private readonly ITestOutputHelper output;

        public BasesOnTheGroundTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            VesselNameStore.ResetForTesting();
        }

        public void Dispose()
        {
            VesselNameStore.ResetForTesting();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ================================================================== the recorded flights

        private static Dictionary<int, MemberWindow> WholeFlight(RouteDestinationLockTests.Loaded f)
            => D.Windows(Enumerable.Range(0, f.Committed.Count).Where(i => !f.Committed[i].IsDebris)
                .Select(i => (i, f.Committed[i].StartUT, f.Committed[i].EndUT)).ToArray());

        // catches: a drive or a lift-off from a parked partner refused as a meeting in orbit, which left the loop with
        // no time of day at all. The base may be anywhere since, or gone: the recording alone says it stood.
        [Theory]
        [InlineData("rover-relay-c-recorded", "88c012a6eed94bf09ff73397a4a31410")]
        [InlineData("rover-relay-recorded", "87fba47a981e4c86a598fe855a6e8113")]
        [InlineData("rover-route-recorded", "73e50f1e3aa24c299919016cd9e92269")]
        [InlineData("miner-launch-recorded", "e7f855565a644118b4ba71f36f23bf99")]
        public void ARecordedMeetingOnTheGround_AsksForNoStation(string fixture, string treeId)
        {
            RouteDestinationLockTests.Loaded f = RouteDestinationLockTests.Load(fixture, treeId);
            Dictionary<int, MemberWindow> windows = WholeFlight(f);
            foreach (bool gone in new[] { false, true })
            {
                IBodyInfo world = gone ? new LoopedDockFlightFixTests.SaveStations() : f.Source;
                ConstraintExtraction now = MissionPeriodicity.ExtractConstraints(null, windows, f.Committed, world);
                Assert.Equal(Support.Supported, now.Support);
                Assert.True(now.BasesLeftOut > 0);
                // A drive never leaves the ground, so not even the time of day matters to it.
                Assert.Empty(now.Constraints);

                // The runs that an older build started are finished on its reading.
                ConstraintExtraction before = MissionPeriodicity.ExtractConstraints(
                    null, windows, f.Committed, world, leavesOutBases: false);
                output.WriteLine(before.Support + " " + before.UnsupportedReason);
                Assert.Equal(Support.UnsupportedRendezvous, before.Support);
                Assert.Equal(0, before.BasesLeftOut);
            }
        }

        // catches: the first load of an older save cutting the run of an untimed loop short, or the loop staying untimed.
        // Its ship used to start for a base on the Mun at any hour; that run is flown to its end, and the next one starts
        // when the pad and the Mun are where they were.
        [Fact]
        public void ALoopThatRanUntimed_FinishesItsRun_ThenLaunchesAtItsTime()
        {
            LoopFlight.ResetProduct();
            LoopWorld world = LoopWorld.Stock();
            try
            {
                LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-mun-base", false);
                Assert.True(f.Unit.LeavesOutBases);
                Assert.Null(f.Unit.EarlierRun);
                double run = f.Unit.SpanEndUT - f.Unit.SpanStartUT;
                Mission Ran(double timedFromUT) => new Mission("ran", f.Tree.Id, "ran")
                {
                    LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = 1.3 * run, // one ship at a time
                    LoopAnchorUT = f.NowUT, LoopTrueWindowsFromUT = timedFromUT,
                };
                Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(Ran(double.NaN), f.Trees, f.Committed, 30.0,
                    world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit old));
                Assert.False(old.LeavesOutBases);
                double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, f.NowUT + 1e6), loadUT = launchUT + 0.5 * run;
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(old, loadUT, out _, out double endUT));

                Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(Ran(loadUT), f.Trees, f.Committed, 30.0,
                    world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit unit));
                Assert.NotNull(unit.EarlierRun);
                Assert.Equal(endUT, unit.EarlierRun.UntilUT, 2);
                double next = GhostPlaybackLogic.NextLoopLaunchUT(unit, endUT);
                Assert.True(next >= endUT);
                // Timed as the same loop switched on today is, on the pad and the Mun together.
                Assert.Equal(LaunchTable.Kind(f.Unit), LaunchTable.Kind(unit));
                Assert.NotEqual(LaunchTable.Kind(old), LaunchTable.Kind(unit));
                Assert.Equal(new[] { ConstraintKind.Rotation, ConstraintKind.Orbital }, MissionPeriodicity.ExtractConstraints(
                    null, D.Windows(Enumerable.Range(0, f.Committed.Count).Select(i => (i, f.Committed[i].StartUT, f.Committed[i].EndUT)).ToArray()),
                    f.Committed, world.Bodies).Constraints.Select(c => c.Kind).Distinct().OrderBy(k => k));
            }
            finally
            {
                world.Dispose();
                LoopFlight.ResetProduct();
            }
        }

        // ================================================================== built meetings

        private static readonly IBodyInfo Bodies = new LoopedDockFlightFixTests.SaveStations();

        private static TrajectoryPoint At(double ut, double lat, double lon, double alt)
            => new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = Kerbin,
                rotation = new UnityEngine.Quaternion(0f, 0f, 0f, 1f),
            };

        private static Vector3d Place(double lat, double lon, double alt)
            => StationMeetingPointMath.BodyLocalPosition(lat, lon, alt, Bodies.Radius(Kerbin));

        // A section of a ship that flies along the equator and the vessel beside it that moves from one place to another.
        private static TrackSection Beside(SegmentEnvironment env, double seconds, double shipDegrees, double anchorDegrees, string anchorId)
        {
            var sec = new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative, environment = env, startUT = Met, endUT = Met + seconds,
                anchorRecordingId = anchorId,
                frames = new List<TrajectoryPoint>(), bodyFixedFrames = new List<TrajectoryPoint>(),
            };
            for (int i = 0; i <= 1; i++)
            {
                double ut = Met + i * seconds;
                TrajectoryPoint ship = At(ut, 0.0, 10.0 + i * shipDegrees, 100.0);
                Vector3d off = Place(ship.latitude, ship.longitude, ship.altitude) - Place(0.0, 10.0 + i * anchorDegrees, 70.0);
                TrajectoryPoint local = At(ut, off.x, off.y, off.z);
                sec.bodyFixedFrames.Add(ship);
                sec.frames.Add(local);
            }
            return sec;
        }

        // Whose body-fixed samples the section holds, how far each of the two went in how long, and whether the vessel met
        // stood still. 0.001 degrees of Kerbin's equator are 10.5 m.
        [Theory]
        [InlineData(false, 10.0, 0.01, 0.0, true)]      // the ship flies past, the base stands
        [InlineData(false, 10.0, 0.0, 0.01, false)]     // the ship stands, the other one goes
        [InlineData(false, 10.0, 0.01, 0.0009, true)]   // under a metre a second
        [InlineData(false, 10.0, 0.01, 0.0011, false)]  // over it
        [InlineData(true, 10.0, 0.0, 0.01, true)]       // the base's own samples: it is the one that stands
        [InlineData(true, 10.0, 0.01, 0.0, false)]
        [InlineData(false, 0.5, 0.0, 0.0, false)]       // too short to tell
        public void StoodStill_ReadsTheVesselMet(bool ownerIsStation, double seconds, double shipDegrees, double anchorDegrees, bool stood)
        {
            TrackSection sec = Beside(SegmentEnvironment.Atmospheric, seconds, shipDegrees, anchorDegrees, "base");
            Assert.Equal(stood, MissionPeriodicity.StoodStill(sec, ownerIsStation, Bodies));
        }

        [Fact]
        public void StoodStill_NothingToRead_IsNo()
        {
            TrackSection Good() => Beside(SegmentEnvironment.Atmospheric, 10.0, 0.01, 0.0, "base");
            Assert.True(MissionPeriodicity.StoodStill(Good(), false, Bodies));
            Assert.False(MissionPeriodicity.StoodStill(Good(), false, null));
            TrackSection s = Good();
            s.bodyFixedFrames = null;
            Assert.False(MissionPeriodicity.StoodStill(s, false, Bodies));
            s = Good();
            s.frames = null;
            Assert.False(MissionPeriodicity.StoodStill(s, false, Bodies));
            Assert.True(MissionPeriodicity.StoodStill(Beside(SegmentEnvironment.Atmospheric, 10.0, 0.0, 0.0, "base"), true, Bodies));
            // The two surfaces do not pair up, or lie over two bodies.
            s = Good();
            s.frames[1] = At(Met + 9.0, 0.0, 0.0, 0.0);
            Assert.False(MissionPeriodicity.StoodStill(s, false, Bodies));
            s = Good();
            TrajectoryPoint p = s.bodyFixedFrames[1];
            p.bodyName = "Mun";
            s.bodyFixedFrames[1] = p;
            Assert.False(MissionPeriodicity.StoodStill(s, false, Bodies));
        }

        [Fact]
        public void StandsAt_ReadsTheSectionThere_ThenTheEnds()
        {
            Assert.False(MissionPeriodicity.StandsAt(null, Met));
            Recording r = D.Leg("r", BasePid, Start, Met);
            Assert.False(MissionPeriodicity.StandsAt(r, Start));
            foreach (string situation in new[] { "Landed", "Splashed", "Prelaunch" })
            {
                r.StartSituation = situation;
                Assert.True(MissionPeriodicity.StandsAt(r, Start));
                Assert.False(MissionPeriodicity.StandsAt(r, Met));
            }
            r.StartSituation = "Orbiting";
            Assert.False(MissionPeriodicity.StandsAt(r, Start));
            foreach (TerminalState end in new[] { TerminalState.Landed, TerminalState.Splashed })
            {
                r.TerminalStateValue = end;
                Assert.True(MissionPeriodicity.StandsAt(r, Met));
                Assert.False(MissionPeriodicity.StandsAt(r, Start));
                Assert.False(MissionPeriodicity.StandsAt(r, 0.5 * (Start + Met)));
            }
            r.TerminalStateValue = TerminalState.Orbiting;
            Assert.False(MissionPeriodicity.StandsAt(r, Met));
            // What was recorded there goes before what the ends say.
            r.TerminalStateValue = TerminalState.Landed;
            r.TrackSections.Add(new TrackSection { environment = SegmentEnvironment.Atmospheric, startUT = 150.0, endUT = Met });
            Assert.False(MissionPeriodicity.StandsAt(r, Met));
            r.TrackSections[0] = new TrackSection { environment = SegmentEnvironment.SurfaceStationary, startUT = 150.0, endUT = Met };
            r.TerminalStateValue = TerminalState.Orbiting;
            Assert.True(MissionPeriodicity.StandsAt(r, Met));
            // The recorder closes a row's last section a sample before its end, and a row cut by an undock has no ending.
            r.TrackSections[0] = new TrackSection { environment = SegmentEnvironment.SurfaceStationary, startUT = 150.0, endUT = Met - 0.1 };
            Assert.False(MissionPeriodicity.StandsAt(r, Met));
            r.TerminalStateValue = null;
            Assert.True(MissionPeriodicity.StandsAt(r, Met));
            r.TrackSections[0] = new TrackSection { environment = SegmentEnvironment.SurfaceStationary, startUT = 150.0, endUT = Met - 5.0 };
            Assert.False(MissionPeriodicity.StandsAt(r, Met));
        }

        // The ship's row with its meetings, the row of the vessel it met, and what the filter makes of them.
        private static bool IsLeftOut(List<Recording> committed, params TrackSection[] meetings)
        {
            Recording ship = committed[0];
            ship.TrackSections.AddRange(meetings);
            var windows = D.Windows((0, ship.StartUT, ship.EndUT));
            ConstraintExtraction x = MissionPeriodicity.ExtractConstraints(null, windows, committed, Bodies);
            Assert.Equal(x.BasesLeftOut > 0, x.Support == Support.Supported);
            return x.BasesLeftOut > 0;
        }

        private static List<Recording> ShipAndAnchor(Action<Recording> anchor = null)
        {
            Recording ship = D.Leg("ship", ShipPid, Start, 1000.0, ShipGuid);
            ship.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.SurfaceStationary,
                startUT = Start, endUT = Met, frames = new List<TrajectoryPoint> { At(Start, 0, 10, 70), At(Met, 0, 10, 70) },
            });
            Recording met = D.Leg("met", BasePid, Start, 1000.0, BaseGuid);
            anchor?.Invoke(met);
            return new List<Recording> { ship, met };
        }

        private static TrackSection Later(TrackSection sec, double by)
        {
            sec.startUT += by;
            sec.endUT += by;
            return sec;
        }

        // catches: a station in orbit dropped because the ship once stood beside it, or because it hangs over one place
        // (that rule needs the vessel met low over the ground); and a base kept because the ship lifted off from it.
        [Fact]
        public void AVessel_IsABase_WhereItWasMet()
        {
            const SegmentEnvironment Air = SegmentEnvironment.Atmospheric, Orbit = SegmentEnvironment.ExoBallistic;
            Assert.True(IsLeftOut(ShipAndAnchor(), Beside(SegmentEnvironment.SurfaceMobile, 0.2, 0.0, 0.0, "met")));
            Assert.True(IsLeftOut(ShipAndAnchor(), Beside(Air, 10.0, 0.01, 0.0, "met")));
            Assert.True(IsLeftOut(ShipAndAnchor(), Beside(SegmentEnvironment.Approach, 10.0, 0.01, 0.0, "met")));
            // An aircraft met in flight.
            Assert.False(IsLeftOut(ShipAndAnchor(), Beside(Air, 10.0, 0.01, 0.01, "met")));
            // Too short to read, but the vessel's own row says that it stood.
            Assert.False(IsLeftOut(ShipAndAnchor(), Beside(Air, 0.2, 0.0, 0.0, "met")));
            Assert.True(IsLeftOut(ShipAndAnchor(r => r.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceStationary, startUT = Start, endUT = 1000.0 })), Beside(Air, 0.2, 0.0, 0.0, "met")));

            // A station, moving and hanging over one place.
            Assert.False(IsLeftOut(ShipAndAnchor(), Beside(Orbit, 10.0, 0.5, 0.5, "met")));
            Assert.False(IsLeftOut(ShipAndAnchor(), Beside(Orbit, 10.0, 0.0, 0.0, "met")));
            // Met in orbit and, brought down, on the ground: the meeting in orbit still needs its time.
            Assert.False(IsLeftOut(ShipAndAnchor(), Beside(Orbit, 10.0, 0.5, 0.5, "met"),
                Later(Beside(SegmentEnvironment.SurfaceStationary, 10.0, 0.0, 0.0, "met"), 500.0)));
            // Flown high over a base that stands: no meeting in orbit.
            Assert.True(IsLeftOut(ShipAndAnchor(), Beside(Orbit, 10.0, 0.5, 0.0, "met"),
                Later(Beside(SegmentEnvironment.SurfaceStationary, 10.0, 0.0, 0.0, "met"), 500.0)));
            // Outside the part of the flight that loops.
            Assert.False(IsLeftOut(ShipAndAnchor(), Beside(Orbit, 10.0, 0.5, 0.5, "met"),
                Later(Beside(SegmentEnvironment.SurfaceStationary, 10.0, 0.0, 0.0, "met"), 5000.0)));
        }

        // catches: a vessel nobody can name taken for a base, which would hide a real station.
        [Fact]
        public void AVesselThatCannotBeNamed_IsRefusedAsBefore()
        {
            Assert.False(IsLeftOut(ShipAndAnchor(), Beside(SegmentEnvironment.SurfaceStationary, 10.0, 0.0, 0.0, "nobody")));
            Assert.False(IsLeftOut(ShipAndAnchor(r => r.VesselPersistentId = 0), Beside(SegmentEnvironment.SurfaceStationary, 10.0, 0.0, 0.0, "met")));
        }

        // catches: the base's meeting refusing or hiding the station's, whichever of the two comes first.
        [Theory]
        [InlineData(0.0, 500.0)]
        [InlineData(500.0, 0.0)]
        public void ABaseAndAStation_OnlyTheStationCounts(double baseAt, double stationAt)
        {
            List<Recording> rows = ShipAndAnchor();
            rows.Add(D.Leg("station", OtherPid, Start, 1000.0));
            rows[0].TrackSections.Add(Later(Beside(SegmentEnvironment.SurfaceStationary, 10.0, 0.0, 0.0, "met"), baseAt));
            rows[0].TrackSections.Add(Later(Beside(SegmentEnvironment.ExoBallistic, 10.0, 0.5, 0.5, "station"), stationAt));
            var x = MissionPeriodicity.ExtractConstraints(null, D.Windows((0, Start, 1000.0)), rows, Bodies);
            Assert.Equal(1, x.BasesLeftOut);
            Assert.Equal(Support.UnsupportedRendezvous, x.Support); // this world holds no vessel
            Assert.Contains("pid=" + OtherPid, x.UnsupportedReason);
            Assert.DoesNotContain("multi", x.UnsupportedReason);
        }

        // catches: a lander that comes straight down onto the port, or lifts off out of it, and never stands itself; and
        // the mirror, a dock with a stack that is in orbit.
        [Theory]
        [InlineData(true, SegmentEnvironment.SurfaceStationary, true)]
        [InlineData(false, SegmentEnvironment.SurfaceStationary, true)]
        [InlineData(true, SegmentEnvironment.ExoBallistic, false)]
        [InlineData(false, SegmentEnvironment.ExoBallistic, false)]
        public void AShipThatNeverStands_IsAtABase_WhenTheDockedStackStands(bool docks, SegmentEnvironment stack, bool isBase)
        {
            List<Recording> rows = ShipAndAnchor();
            Recording docked = D.Leg("docked", BasePid, docks ? 1000.0 : 0.0, docks ? 2000.0 : Start, BaseGuid);
            docked.TrackSections.Add(new TrackSection { environment = stack, startUT = docked.StartUT, endUT = docked.EndUT });
            rows[0].ChildBranchPointId = docks ? "bp" : null;
            rows[0].ParentBranchPointId = docks ? null : "bp";
            docked.ParentBranchPointId = docks ? "bp" : null;
            docked.ChildBranchPointId = docks ? null : "bp";
            rows.Add(docked);
            Assert.Equal(isBase, IsLeftOut(rows, Beside(SegmentEnvironment.Atmospheric, 0.2, 0.0, 0.0, "met")));
        }

        // ================================================================== the choice of the station to lock

        [Theory]
        [InlineData(SegmentEnvironment.SurfaceStationary, SegmentEnvironment.SurfaceStationary, true)]
        [InlineData(SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary, true)] // straight onto the port
        [InlineData(SegmentEnvironment.Atmospheric, SegmentEnvironment.Atmospheric, false)]
        [InlineData(SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoBallistic, false)]
        public void ADockAtABase_IsReadFromEitherSide(SegmentEnvironment ship, SegmentEnvironment stack, bool isBase)
        {
            Recording a = D.Leg("a", ShipPid, Start, Met), b = D.Leg("b", BasePid, Met, 300.0);
            a.TrackSections.Add(new TrackSection { environment = ship, startUT = Start, endUT = Met });
            b.TrackSections.Add(new TrackSection { environment = stack, startUT = Met, endUT = 300.0 });
            var dock = new StationMeetingCandidate { Origin = StationMeetingOrigin.DockBranchPoint, Carrier = a, DockedStack = b, UT = Met };
            Assert.Equal(isBase, StationLoopCancel.IsDockAtBase(dock));
            dock.DockedStack = null;
            Assert.Equal(isBase && ship == SegmentEnvironment.SurfaceStationary, StationLoopCancel.IsDockAtBase(dock));
        }
    }
}
