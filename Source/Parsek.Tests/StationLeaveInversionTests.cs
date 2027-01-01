using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Parsek.Tests.LoopRules;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship that left a station while the player stayed with it was recorded on its own path and the station
    /// relative to it. Such a stretch is read the other way round (<see cref="StationLeaveInversion"/>), so the
    /// ship is drawn beside the live station as it is in a recording made since <see cref="UndockStationHalf"/>.
    /// </summary>
    [Collection("Sequential")]
    public class StationLeaveInversionTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> logLines = new List<string>();

        public StationLeaveInversionTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ the maths

        private static Quaternion Turn(float x, float y, float z, float w)
            => TrajectoryMath.PureNormalize(new Quaternion(x, y, z, w));

        // catches: the offset negated in the ship's axes only, or turned by the station's attitude the wrong way.
        [Theory]
        [InlineData(0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f)]
        [InlineData(0.3f, -0.5f, 0.1f, 0.8f, -0.7f, 0.2f, 0.4f, 0.1f)]
        [InlineData(0f, 1f, 0f, 0f, 0.5f, 0.5f, 0.5f, 0.5f)]
        public void TurnedRound_TheShipStandsWhereItWas(
            float ax, float ay, float az, float aw, float bx, float by, float bz, float bw)
        {
            Quaternion ship = Turn(ax, ay, az, aw), station = Turn(bx, by, bz, bw);
            var shipAt = new Vector3d(1000.5, -2000.25, 300.0);
            var stationAt = new Vector3d(1040.5, -1990.0, 212.0);
            Vector3d p = TrajectoryMath.ComputeRelativeLocalOffset(stationAt, shipAt, ship);
            var recorded = new TrajectoryPoint
            {
                ut = 12.0, bodyName = "Mun", latitude = p.x, longitude = p.y, altitude = p.z, velocity = new Vector3(1, 2, 3),
                rotation = TrajectoryMath.ComputeRelativeLocalRotation(station, ship),
            };

            TrajectoryPoint turned = StationLeaveInversion.Invert(recorded);

            Vector3d back = TrajectoryMath.ResolveRelativePlaybackPosition(
                stationAt, station, turned.latitude, turned.longitude, turned.altitude);
            Assert.True((back - shipAt).magnitude < 1e-3, (back - shipAt).magnitude + " m off");
            SameAttitude(ship, TrajectoryMath.PureMultiply(station, turned.rotation));
            Assert.Equal(12.0, turned.ut);
            Assert.Equal("Mun", turned.bodyName);
            Assert.Equal(new Vector3(1, 2, 3), turned.velocity);

            TrajectoryPoint again = StationLeaveInversion.Invert(turned);
            Assert.Equal(recorded.latitude, again.latitude, 3);
            Assert.Equal(recorded.longitude, again.longitude, 3);
            Assert.Equal(recorded.altitude, again.altitude, 3);
            SameAttitude(recorded.rotation, again.rotation);
        }

        private static void SameAttitude(Quaternion a, Quaternion b)
            => Assert.InRange(Math.Abs(a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w), 0.99999, 1.00001);

        // ------------------------------------------------------------------ the recorded flights

        [Fact]
        public void RecordedFlights_OnlyThoseInSpaceWithTheShipFlownAreTurned()
        {
            var turned = new SortedSet<string>(StringComparer.Ordinal);
            var refused = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string fixture in FixtureCorpus.FixturesWithTrees())
            {
                OptimizerRepeatPassSweepTests.Reset();
                string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture);
                OptimizerRepeatPassSweepTests.LoadFixture(dir);
                foreach (RecordingTree tree in RecordingStore.CommittedTrees.Where(
                    t => t.BranchPoints.Exists(b => b.Type == BranchPointType.Undock)))
                {
                    UndockStationHalfTests.LoadSnapshots(dir, tree);
                    foreach (Recording rec in tree.Recordings.Values)
                    {
                        StationLeaveStretch s = StationLeaveInversion.Derive(tree, rec, out string refusal);
                        string name = Path.GetFileName(dir) + ": " + rec.VesselName;
                        if (s != null)
                            turned.Add(FormattableString.Invariant($"{name} beside {s.Station.VesselName} {s.StartUT:F2}..{s.EndUT:F2} ({s.Rule})"));
                        else if (refusal != null && refusal != StationLeaveInversion.NotRecordedBesideShip)
                            refused.Add(name + ": " + refusal);
                    }
                }
            }
            output.WriteLine(string.Join("\n", turned) + "\n--\n" + string.Join("\n", refused));
            const string Rule = " (" + UndockStationHalf.RuleOutsidePartner + ")";
            Assert.Equal(new[]
            {
                "bdock-relative-recorded: Kerbal X beside Kerbal X 8854.71..8855.65" + Rule,
                // The depot is no station by its vessel type and the ship is the first of its mission, so the
                // order they joined in is all that speaks. In the uncut flight the ship's piece came later.
                "depot-route-two-missions: Depot beside Transporter 17594.51..17606.19 (" + UndockStationHalf.RuleDockOrder + ")",
                "duna-two-stations-recorded: Duna Supply 1 beside Duna Station II 72353590.14..72353604.96" + Rule,
                "ike-station-recorded: Duna Supply 1 beside Ike Station 72365455.01..72365470.07" + Rule,
                "minmus-station-recorded: Kerbal X beside Minmus Station 279579.93..279595.09" + Rule,
            }, turned);
            Assert.DoesNotContain(refused, r => r.EndsWith(StationLeaveInversion.NoEvidence, StringComparison.Ordinal));
            Assert.Contains(refused, r => r.EndsWith(StationLeaveInversion.NotInSpace, StringComparison.Ordinal));
        }

        // The live station stands 3 km from where the recording had it. The ship is where the station's own
        // samples put it, moved by the same 3 km.
        // catches: the stretch still drawn on the recorded path (3 km off the station).
        [Theory]
        [InlineData("bdock-relative-recorded", 8854.71)]
        [InlineData("duna-two-stations-recorded", 72353590.14)]
        [InlineData("minmus-station-recorded", 279579.93)]
        [InlineData("ike-station-recorded", 72365455.01)]
        public void RecordedFlights_ADisplacedStationTakesTheShipWithIt(string fixture, double undockUT)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture);
            (Recording ship, StationLeaveStretch s) = Turned(f.Committed);
            Assert.InRange(s.StartUT, undockUT - 0.02, undockUT + 0.02);
            TrackSection stored = s.Station.TrackSections.First(x => x.referenceFrame == ReferenceFrame.Relative);
            string before = Describe(f.Committed);
            string body = ship.TrackSections[0].frames[0].bodyName;
            var moved = new Vector3d(1800.0, -2000.0, 1300.0);
            Quaternion attitude = Turn(0.1f, 0.6f, -0.3f, 0.7f);
            ParsekFlightGhostPositioner today = ReplayProbe.NewPositioner(null, out _), live = ReplayProbe.NewPositioner(null, out _);
            Vector3d Recorded(double ut) => Read(today, ship, ut, body);
            // The live station as the recording had it beside the ship, in a made-up attitude, and moved.
            live.LiveAnchorPoseForTesting = (r, ut) =>
            {
                if (r.VesselPersistentId != s.Station.VesselPersistentId)
                    return null;
                Assert.True(LoopStationAnchor.TryInterpolateRelativeOffset(stored.frames, ut, out Vector3d p, out Quaternion q));
                Quaternion shipAttitude = TrajectoryMath.PureMultiply(attitude, TrajectoryMath.PureInverse(TrajectoryMath.PureNormalize(q)));
                return (TrajectoryMath.ResolveRelativePlaybackPosition(Recorded(ut), shipAttitude, p.x, p.y, p.z) + moved, attitude);
            };
            double worstBefore = 0.0, worstAfter = 0.0;
            for (int n = 0; n <= 60; n++)
            {
                double ut = s.StartUT + (s.EndUT - s.StartUT) * n / 60.0;
                Vector3d want = Recorded(ut) + moved;
                worstBefore = Math.Max(worstBefore, (Recorded(ut) - want).magnitude);
                worstAfter = Math.Max(worstAfter, (Read(live, ship, ut, body) - want).magnitude);
            }
            output.WriteLine(fixture + ": " + worstBefore + " m off before, " + worstAfter + " m after");
            Assert.InRange(worstBefore, 2988.0, 2989.0);
            Assert.InRange(worstAfter, 0.0, 0.01);
            Assert.Equal(before, Describe(f.Committed));
            Assert.Contains(logLines, l => l.Contains("[StationApproach]") && l.Contains("station leave drawn beside the live station: rec="));
            Assert.Contains(logLines, l => l.Contains("[StationApproach]") && l.Contains("rule=" + UndockStationHalf.RuleOutsidePartner));
        }

        [Theory]
        [InlineData("bdock-relative-recorded")]
        [InlineData("duna-two-stations-recorded")]
        [InlineData("minmus-station-recorded")]
        [InlineData("ike-station-recorded")]
        public void NoLiveStation_TheShipIsDrawnExactlyAsRecorded(string fixture)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture);
            (Recording ship, StationLeaveStretch s) = Turned(f.Committed);
            string body = ship.TrackSections[0].frames[0].bodyName;
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(null, out _);
            positioner.LiveAnchorPoseForTesting = (r, ut) => null;
            double At(int n) => s.StartUT + (s.EndUT - s.StartUT) * n / 40.0;
            Vector3d[] Places() => Enumerable.Range(0, 41).Select(n => Read(positioner, ship, At(n), body)).ToArray();
            Assert.False(positioner.TryGetStationLeaveTarget(ship, At(20), out _));
            Vector3d[] gone = Places();
            // With no tree to find the station in, there is nothing to turn.
            RecordingStore.ResetForTesting();
            RecordingStore.BumpStateVersion();
            positioner.LiveAnchorPoseForTesting = (r, ut) => (Vector3d.zero, Quaternion.identity);
            Assert.False(positioner.TryGetStationLeaveTarget(ship, At(20), out _));
            Assert.Equal(Places().Select(Bits), gone.Select(Bits));
        }

        private static string Bits(Vector3d v)
            => string.Join("/", new[] { v.x, v.y, v.z }.Select(BitConverter.DoubleToInt64Bits));

        // catches: a looped ship that leaves the port of the live station and stands on its own path a frame later.
        [Theory]
        [InlineData("bdock-relative-recorded")]
        [InlineData("minmus-station-recorded")]
        public void InALoop_TheShipLeavesBesideTheSavesOwnStation(string flight)
        {
            double Miss(bool withParts)
            {
                LoopFlight f = LoopFlight.Fixture(world, flight);
                if (!withParts) // nothing says which half is the station: as every such flight was drawn before
                    f.Committed.ForEach(r => r.GhostVisualSnapshot = r.VesselSnapshot = null);
                return RuleAudit.Run(f.Loop(), 1).Rows.Last(r => r.Event.Kind == LoopEventKind.Undock).MissMeters;
            }
            double before = Miss(false), after = Miss(true);
            output.WriteLine(before + " m from the station before, " + after + " m after");
            Assert.True(before > 5.0, before + " m");
            Assert.InRange(after, 2.5, 3.5); // recorded 3.0 m away, both
        }

        // catches: samples turned into a tilted station's orbit are another list than the recorded one, so the turned
        // leave is not found and the ship jumps 98 m off the station's port (LSD-24, 2026-12-25).
        [Fact]
        public void ALaunchTurnedIntoTheStationsOrbit_LeavesBesideItToo()
        {
            LoopFlight l = LoopFlight.Fixture(world, "minmus-station-recorded").Loop();
            MoonTurn moon = ((LowOrbitMeeting)l.Unit.RelaunchSchedule.LadderGrid).Moon;
            int tilted = LaunchTable.First(l.Unit, 4).Count(launch =>
                l.Unit.Launches.TryGetAimedLaunch(launch.Cycle, out _, out MoonLaunch flown) && moon.TiltsOf(flown) != null);
            List<AuditRow> undocks = RuleAudit.Run(l, 4).Rows.Where(r => r.Event.Kind == LoopEventKind.Undock).ToList();
            output.WriteLine(tilted + " turned; " + string.Join(" ", undocks.Select(r => r.MissMeters)));
            Assert.True(tilted > 0 && undocks.Count >= 4, tilted + " turned, " + undocks.Count + " undocks");
            Assert.All(undocks, r => Assert.InRange(r.MissMeters, 2.5, 3.5));
        }

        private static (Recording, StationLeaveStretch) Turned(List<Recording> committed)
        {
            foreach (Recording rec in committed)
            {
                RecordingTree tree = RecordingStore.CommittedTrees.First(t => t.Id == rec.TreeId);
                StationLeaveStretch s = StationLeaveInversion.Derive(tree, rec, out _);
                if (s != null)
                    return (rec, s);
            }
            throw new InvalidOperationException("nothing turned");
        }

        // Relative to the world's origin, which stands at the body.
        // The live station as the made-up flight had it beside the ship, turned with Kerbin as both were recorded, and moved.
        private (Vector3d, Quaternion) Station(ParsekFlightGhostPositioner own, Recording ship, double ut, Vector3d moved)
        {
            Vector3d at = Read(own, ship, ut, "Kerbin");
            Quaternion attitude = world.GroundAttitude("Kerbin", ut);
            return (at + (Vector3d)TrajectoryMath.PureRotateVector(attitude, new Vector3(5f, 0f, (float)(10.0 + 2.0 * (ut - Undock)))) + moved, attitude);
        }

        private Vector3d Read(ParsekFlightGhostPositioner positioner, Recording rec, double ut, string body)
        {
            world.StandAt(ut, body);
            Assert.True(positioner.TryResolvePlaybackWorldPosition(0, rec, new GhostPlaybackState(), ut, out Vector3d at), "refused at " + ut);
            return at;
        }

        internal static string Describe(IEnumerable<Recording> recordings)
            => string.Join("\n", recordings.Select(r => r.RecordingId + " " + string.Join(";", (r.TrackSections ?? new List<TrackSection>()).Select(
                s => s.referenceFrame + " " + s.startUT.ToString("R") + " " + s.endUT.ToString("R") + " " + s.anchorRecordingId + " "
                    + Points(s.frames) + " " + Points(s.bodyFixedFrames)))));

        private static string Points(List<TrajectoryPoint> points)
            => points == null ? "-" : string.Join(",", points.Select(
                p => p.ut.ToString("R") + "/" + p.latitude.ToString("R") + "/" + p.longitude.ToString("R") + "/" + p.altitude.ToString("R")
                    + "/" + p.rotation.x.ToString("R") + "/" + p.rotation.w.ToString("R")));

        // ------------------------------------------------------------------ a made-up flight

        private const double Undock = 1000.0;

        private static ConfigNode Snapshot(string type, uint part, string sit = "ORBITING")
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddValue("type", type);
            vessel.AddValue("sit", sit);
            vessel.AddNode("PART").AddValue("persistentId", part.ToString());
            return vessel;
        }

        // Kerbin, 100 km up, still over the ground; the station drifts off along the ship's axis at 2 m/s.
        private static List<TrajectoryPoint> OwnPath(double from, double to, double step)
        {
            var points = new List<TrajectoryPoint>();
            for (double ut = from; ut <= to + 1e-6; ut += step)
                points.Add(new TrajectoryPoint
                {
                    ut = ut, bodyName = "Kerbin", latitude = 0.0, longitude = (ut - Undock) * 0.01, altitude = 100000.0,
                    rotation = Quaternion.identity, velocity = new Vector3(100f, 0f, 0f),
                });
            return points;
        }

        private static List<TrajectoryPoint> Offsets(double from, double to, double step)
        {
            var points = new List<TrajectoryPoint>();
            for (double ut = from; ut <= to + 1e-6; ut += step)
                points.Add(new TrajectoryPoint
                { ut = ut, bodyName = "Kerbin", latitude = 5.0, longitude = 0.0, altitude = 10.0 + 2.0 * (ut - Undock), rotation = Quaternion.identity });
            return points;
        }

        private static TrackSection Section(ReferenceFrame frame, double from, double to, List<TrajectoryPoint> frames,
            string anchor = null, SegmentEnvironment env = SegmentEnvironment.ExoBallistic)
            => new TrackSection
            {
                referenceFrame = frame, startUT = from, endUT = to, frames = frames, anchorRecordingId = anchor, environment = env,
                checkpoints = new List<OrbitSegment>(), source = TrackSectionSource.Active,
            };

        private sealed class Flight
        {
            internal RecordingTree Tree;
            internal Recording Docked, Ship, Station;
            internal StationLeaveStretch Derive(out string refusal) => StationLeaveInversion.Derive(Tree, Ship, out refusal);
        }

        /// <summary>Undocked at 1000, the station recorded relative to the ship for 100 s, the ship on its own path for 300.</summary>
        private static Flight MadeUp(double stationFrom = Undock + 0.5, double stationTo = Undock + 100.0,
            string shipType = "Ship", string stationType = "Station", SegmentEnvironment env = SegmentEnvironment.ExoBallistic,
            string sit = "ORBITING")
        {
            var tree = new RecordingTree { Id = "t", TreeName = "made up", RootRecordingId = "docked", ActiveRecordingId = "ship" };
            Recording Add(string id, string bp, uint pid, ConfigNode snapshot)
            {
                var rec = new Recording
                {
                    RecordingId = id, TreeId = "t", VesselName = id, VesselPersistentId = pid, ParentBranchPointId = bp,
                    GhostVisualSnapshot = snapshot, TrackSections = new List<TrackSection>(),
                };
                tree.AddOrReplaceRecording(rec);
                return rec;
            }
            var f = new Flight
            {
                Tree = tree,
                Docked = Add("docked", null, 1u, Snapshot("Station", 1u, sit)),
                Ship = Add("ship", "undock", 1u, Snapshot(shipType, 1u, sit)),
                Station = Add("station", "undock", 2u, Snapshot(stationType, 2u, sit)),
            };
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "undock", UT = Undock, Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { "docked" }, ChildRecordingIds = new List<string> { "ship", "station" },
            });
            f.Ship.TrackSections.Add(Section(ReferenceFrame.Absolute, Undock, Undock + 300.0, OwnPath(Undock, Undock + 300.0, 2.0), env: env));
            f.Ship.Points = OwnPath(Undock, Undock + 300.0, 2.0);
            f.Station.TrackSections.Add(Section(ReferenceFrame.Relative, stationFrom, stationTo, Offsets(stationFrom, stationTo, 1.5), "ship", env));
            return f;
        }

        [Fact]
        public void ALongerFlight_IsSplitWhereTheStationsSamplesEnd()
        {
            Flight f = MadeUp();
            StationLeaveStretch s = f.Derive(out string refusal);
            Assert.Null(refusal);
            Assert.Same(f.Station, s.Station);
            Assert.Equal(UndockStationHalf.RuleVesselType, s.Rule);
            Assert.Equal(2, s.Sections.Count);
            Assert.Equal(Undock, s.StartUT);
            Assert.Equal(s.EndUT, s.Sections[0].endUT);
            Assert.InRange(s.EndUT, Undock + 98.0, Undock + 100.0);
            Assert.Equal("station", s.Sections[0].anchorRecordingId);
            Assert.Equal(ReferenceFrame.Relative, s.Sections[0].referenceFrame);
            Assert.Same(f.Ship.TrackSections[0].frames, s.Sections[0].bodyFixedFrames);
            Assert.Equal(ReferenceFrame.Absolute, s.Sections[1].referenceFrame);
            Assert.Equal(s.EndUT, s.Sections[1].startUT);
            Assert.Equal(ReferenceFrame.Absolute, f.Ship.TrackSections.Single().referenceFrame);
            Assert.Null(StationLeaveInversion.Derive(f.Tree, f.Station, out _));
            Assert.Null(StationLeaveInversion.Derive(f.Tree, f.Docked, out refusal));
            Assert.Null(refusal);
        }

        // The live station stands 800 m off its recorded place.
        // catches: a jump at the undock before the station's first sample, a step at the end of the stretch, a read past
        // the end still on the station.
        [Fact]
        public void TheShipLeavesBesideTheLiveStation_AndComesOntoItsOwnPathWithoutAStep()
        {
            Flight f = MadeUp();
            RecordingStore.AddCommittedTreeForTesting(f.Tree);
            var moved = new Vector3d(480.0, 0.0, 640.0);
            ParsekFlightGhostPositioner own = ReplayProbe.NewPositioner(null, out _), live = ReplayProbe.NewPositioner(null, out _);
            double end = f.Derive(out _).EndUT;
            live.LiveAnchorPoseForTesting = (r, ut) => r.RecordingId != "station" ? ((Vector3d, Quaternion)?)null
                : Station(own, f.Ship, ut, moved);
            double Off(double after) => (Read(live, f.Ship, Undock + after, "Kerbin") - Read(own, f.Ship, Undock + after, "Kerbin")).magnitude;

            Assert.InRange(Off(0.0), 799.0, 801.0);
            Assert.InRange(Off(0.5), 799.0, 801.0);
            Assert.InRange(Off(70.0), 799.0, 801.0);
            Assert.InRange(Off(end - Undock - 0.01), 0.0, 0.5);
            Assert.Equal(0.0, Off(end - Undock + 0.01), 6);
            Assert.Equal(0.0, Off(250.0), 6);
            double worst = 0.0;
            for (double after = 0.0; after < 110.0; after += 0.1)
                worst = Math.Max(worst, Math.Abs(Off(after + 0.1) - Off(after)));
            output.WriteLine("worst step " + worst + " m in 0.1 s");
            Assert.True(worst < 8.0, worst + " m in 0.1 s"); // 800 m over 20 s, 1.5 times as fast half way
            Assert.Contains(logLines, l => l.Contains("[StationApproach]") && l.Contains("handing over to its own path"));
        }

        // The live station stands away from its recorded place. What comes before and after the stretch is drawn as recorded, so
        // the ship takes no part of that way: on a plain replay from 50 km on, where the station is at another phase of its orbit,
        // and in a loop or route out of docking range, unless that one brought it there or starts there.
        // catches: a ship that jumps to the far station at its undock and back at the end of the stretch.
        [Theory]
        [InlineData(null, 40000.0, true)]
        [InlineData(null, 60000.0, false)]
        [InlineData("another", 150.0, true)]
        [InlineData("another", 5000.0, false)]
        [InlineData("another", 60000.0, false)]
        [InlineData("moved", 5000.0, false)]
        [InlineData("moved", 60000.0, false)]
        [InlineData("flown to", 5000.0, true)]
        [InlineData("flown to", 60000.0, true)]
        [InlineData("start", 60000.0, true)]
        // The second of a flight's ships under way, on rows of its own, asks for its own launch.
        [InlineData("another", 5000.0, false, 1)]
        [InlineData("flown to", 60000.0, true, 1)]
        public void AStationAwayFromItsRecordedPlace_TakesNoPart_UnlessTheShipIsBroughtToIt(string plan, double away, bool beside, int furtherShip = 0)
        {
            Flight f = MadeUp();
            RecordingStore.AddCommittedTreeForTesting(f.Tree);
            Recording drawn = furtherShip == 0 ? f.Ship : f.Ship.CreateShipRow(furtherShip);
            RelativeAnchorResolver.ResetForTesting();
            string stationRow = furtherShip == 0 ? "station" : ShipRowId.Of("station", furtherShip);
            GhostPlaybackLogic.LoopUnitSet units = null;
            if (plan != null)
            {
                RecordingStore.InsertCommittedAt(0, f.Ship);
                RecordingStore.InsertCommittedAt(1, f.Station);
                if (furtherShip > 0)
                    PlaybackRows.Publish(new ShipRows(new List<Recording> { drawn, f.Station.CreateShipRow(furtherShip) }));
                int ship = PlaybackRows.All.ToList().FindIndex(r => r.RecordingId == drawn.RecordingId);
                drawn = PlaybackRows.All[ship]; // the rows are made anew after a change of the list
                double from = plan == "start" ? Undock : Undock - 300.0;
                var unit = new GhostPlaybackLogic.LoopUnit(ship, new[] { ship }, from, Undock + 300.0, 1e5, from, 1e5, null, null, null, null,
                    stationApproach: new LoopStationApproachPlan { StationPid = plan == "flown to" || plan == "moved" ? 2u : 9u, AsRecorded = plan == "moved" });
                units = new GhostPlaybackLogic.LoopUnitSet(
                    new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { ship, unit } }, new Dictionary<int, int> { { ship, ship } });
            }
            ParsekFlightGhostPositioner own = ReplayProbe.NewPositioner(null, out _), live = ReplayProbe.NewPositioner(units, out _);
            live.LiveAnchorPoseForTesting = (r, ut) => r.RecordingId != "station" ? ((Vector3d, Quaternion)?)null
                : Station(own, f.Ship, ut, new Vector3d(0.0, away, 0.0));
            foreach (double after in new[] { 0.0, 0.5, 40.0 })
            {
                double off = (Read(live, drawn, Undock + after, "Kerbin") - Read(own, f.Ship, Undock + after, "Kerbin")).magnitude;
                // A station drawn as recorded is no double of the real one, and one that the ship stands beside is.
                Assert.Equal(beside, RelativeAnchorResolver.IsLiveBoundThisFrame(stationRow));
                Assert.InRange(off, beside ? away - 1.0 : 0.0, beside ? away + 1.0 : 1e-3);
            }
            Assert.Equal(!beside, logLines.Any(l => l.Contains("leaving a station: rec=ship") && l.Contains("the ship stays on its own path")));
            Assert.Equal(beside && away > 50000.0, logLines.Any(l => l.Contains("the ship is at it on this launch, stays beside it")));
        }

        [Fact]
        public void AStretchThatReachesIntoTheNextPiece_IsTurnedInBoth()
        {
            Flight f = MadeUp();
            Recording later = new Recording
            {
                RecordingId = "later", TreeId = "t", VesselPersistentId = 1u, ChainId = "c", ChainIndex = 1,
                TrackSections = new List<TrackSection>
                { Section(ReferenceFrame.Absolute, Undock + 40.0, Undock + 300.0, OwnPath(Undock + 40.0, Undock + 300.0, 2.0)) },
            };
            f.Ship.ChainId = "c";
            f.Ship.ChainIndex = 0;
            f.Ship.TrackSections[0] = Section(ReferenceFrame.Absolute, Undock, Undock + 40.0, OwnPath(Undock, Undock + 40.0, 2.0));
            f.Station.TrackSections[0] = Section(ReferenceFrame.Relative, Undock + 0.5, Undock + 40.0, Offsets(Undock + 0.5, Undock + 40.0, 0.5), "ship");
            f.Station.TrackSections.Add(Section(ReferenceFrame.Relative, Undock + 40.0, Undock + 100.0, Offsets(Undock + 40.5, Undock + 100.0, 0.5), "later"));
            f.Tree.AddOrReplaceRecording(later);

            StationLeaveStretch first = f.Derive(out _), second = StationLeaveInversion.Derive(f.Tree, later, out _);

            Assert.Equal(Undock + 40.0, first.EndUT);
            Assert.Single(first.Sections);
            Assert.Equal(Undock + 40.0, second.StartUT);
            Assert.Equal(Undock + 100.0, second.EndUT);
            Assert.Equal(2, second.Sections.Count);
        }

        [Fact]
        public void WhatIsNotAShipLeavingAStationInSpace_StaysAsRecorded()
        {
            void Refused(Flight f, string why)
            {
                Assert.Null(f.Derive(out string refusal));
                Assert.Equal(why, refusal);
            }
            Refused(MadeUp(shipType: "Station", stationType: "Ship"), StationLeaveInversion.IsTheStation);
            Refused(MadeUp(shipType: "Ship", stationType: "Ship"), StationLeaveInversion.NoEvidence);
            Refused(MadeUp(env: SegmentEnvironment.SurfaceStationary), StationLeaveInversion.NotInSpace);
            Refused(MadeUp(env: SegmentEnvironment.Atmospheric), StationLeaveInversion.NotInSpace);
            Refused(MadeUp(sit: "LANDED"), StationLeaveInversion.NotInSpace);
            Refused(MadeUp(stationFrom: Undock + 5.0), StationLeaveInversion.StartsLate);
            Refused(MadeUp(stationTo: Undock + 1.0), StationLeaveInversion.TooFewSamples);

            Flight f1 = MadeUp();
            f1.Ship.ParentAnchorRecordingId = "docked";
            Refused(f1, null);
            f1 = MadeUp();
            f1.Station.IsDebris = true;
            Refused(f1, StationLeaveInversion.NotRecordedBesideShip);
            f1 = MadeUp();
            f1.Tree.BranchPoints[0].Type = BranchPointType.JointBreak;
            Refused(f1, null);
            // The shape since the station joins the tree first: the ship is stored relative to it.
            f1 = MadeUp();
            f1.Ship.TrackSections.Insert(0, Section(ReferenceFrame.Relative, Undock, Undock + 100.0, Offsets(Undock, Undock + 100.0, 1.0), "station"));
            f1.Station.TrackSections[0] = Section(ReferenceFrame.Absolute, Undock, Undock + 100.0, OwnPath(Undock, Undock + 100.0, 2.0));
            Refused(f1, StationLeaveInversion.NotRecordedBesideShip);
        }

        [Fact]
        public void TheAnswer_IsKeptUntilTheCommittedRecordingsChange()
        {
            Flight f = MadeUp();
            RecordingStore.AddCommittedTreeForTesting(f.Tree);
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(null, out _);
            positioner.LiveAnchorPoseForTesting = (r, ut) => (Vector3d.zero, Quaternion.identity);
            Assert.True(positioner.TryGetStationLeaveTarget(f.Ship, Undock + 10.0, out RelativeSectionPlaybackTarget a));
            Assert.True(positioner.TryGetStationLeaveTarget(f.Ship, Undock + 20.0, out RelativeSectionPlaybackTarget b));
            Assert.Same(a.Section.frames, b.Section.frames);
            Assert.True(positioner.TryGetStationLeaveTarget(f.Ship.CreateShipRow(2), Undock + 20.0, out _));
            Assert.True(positioner.IsStationOfTurnedLeave("station#ship2", "ship"));
            Assert.False(positioner.TryGetStationLeaveTarget(f.Ship, Undock + 200.0, out _));
            Assert.Single(logLines, l => l.Contains("station leave turned round: rec=ship"));
            int index = a.SectionIndex;
            Assert.Equal(1, index);
            Assert.Same(a.Section.frames, positioner.SectionsOf(f.Ship, ref index)[index].frames);

            f.Station.TrackSections.Clear();
            RecordingStore.BumpStateVersion();
            Assert.False(positioner.TryGetStationLeaveTarget(f.Ship, Undock + 10.0, out _));
        }

        // ------------------------------------------------------------------ the draw

        private sealed class Drawn : IGhostPositioner, IStationLeavePositioner
        {
            internal readonly List<string> Calls = new List<string>();
            internal bool Live = true, Retires;
            public bool TryGetStationLeaveSection(IPlaybackTrajectory traj, double ut, out int sectionIndex, out TrackSection section)
            {
                sectionIndex = 7;
                section = new TrackSection { anchorRecordingId = "station" };
                return Live;
            }
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target)
            {
                Calls.Add("relative " + target.SectionIndex);
                state.anchorRetiredThisFrame = Retires;
            }
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) => Calls.Add("own");
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double a, out double b) { a = b = double.NaN; return false; }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) => Calls.Add("point");
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) => Calls.Add("surface");
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) => Calls.Add("orbit");
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) => Calls.Add("loop");
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 at) { at = default(Vector3); return false; }
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex) => default(ZoneRenderingResult);
        }

        // catches: the draw and the read place asking different questions, or a refused anchor hiding the ship.
        [Theory]
        [InlineData(true, false, false, "relative 7", true)]
        [InlineData(false, false, false, "", false)]
        [InlineData(true, true, false, "", false)]
        [InlineData(true, false, true, "relative 7", false)]
        public void TheEngine_DrawsTheTurnedStretch(bool live, bool shadow, bool retires, string calls, bool handled)
        {
            Flight f = MadeUp();
            foreach (bool loop in new[] { false, true })
            {
                var to = new Drawn { Live = live, Retires = retires };
                var state = new GhostPlaybackState { shadowSections = shadow };
                MethodInfo draw = typeof(GhostPlaybackEngine).GetMethod(
                    loop ? "PositionLoopAtPlaybackUT" : "TryPositionRelativeSectionAtPlaybackUT", BindingFlags.Instance | BindingFlags.NonPublic);
                object result = draw.Invoke(new GhostPlaybackEngine(to), new object[]
                    { 0, f.Ship, state, Undock + 10.0, true, loop ? (object)"test" : null });
                string want = !loop || handled ? calls : calls.Length == 0 ? "loop" : calls + ",loop";
                Assert.Equal(want, string.Join(",", to.Calls));
                Assert.False(state.anchorRetiredThisFrame);
                if (!loop)
                    Assert.Equal(handled, (bool)result);
            }
        }
    }
}
