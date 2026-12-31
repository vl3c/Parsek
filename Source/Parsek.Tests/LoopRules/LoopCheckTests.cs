using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// <see cref="LoopCheck"/> passes a committed flight with nothing wrong and catches each fault planted in the same flight
    /// (<see cref="LoopFlight.Planted"/>), so an ok of the career sweep means something was measured.
    /// </summary>
    [Collection("Sequential")]
    public class LoopCheckTests : IDisposable
    {
        private const string MunLanding = "mun-landing-recorded", EvaFlight = "duna-park-recorded", Docks = "bdock-origin-redock-recorded", Rovers = "rover-relay-recorded", RoverC = "87fba47a";

        private readonly LoopWorld world;

        public LoopCheckTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Looped(string fixture) => LoopFlight.Fixture(world, fixture).Loop(m => m.LoopRules107FromUT = m.LoopAnchorUT);

        private LoopCheckReport Checked(string fixture, Func<LoopFlight, Func<ProbeGhost, double, ProbeGhost?>> plant = null, int launches = 1)
        {
            LoopFlight f = Looped(fixture);
            f.Planted = plant?.Invoke(f);
            LoopCheckReport report = LoopCheck.Run(f, launches);
            Assert.Null(report.Refusal);
            return report;
        }

        private static void AssertFault(LoopCheckReport report, string check, string what)
            => Assert.True(report.Of(check).Any(x => x.Verdict == CheckVerdict.Fault && x.What.Contains(what)), check + " did not catch it:\n" + report.Details());

        // The recorded time a share of the way through the flight.
        private static double Through(LoopFlight f, double share)
        {
            double from = f.Members.Min(f.StartOf), to = f.Members.Max(f.EndOf);
            return from + share * (to - from);
        }

        private static ProbeGhost Moved(ProbeGhost g, Vector3d to)
        {
            g.Pos = to;
            return g;
        }

        // catches: a checker that finds fault with a flight that has none, or that says ok of what it did not measure.
        [Fact]
        public void AFlightWithNothingWrong_PassesEveryCheck()
        {
            LoopCheckReport report = Checked(MunLanding, launches: 3);
            Assert.All(LoopCheckReport.Checks, c => Assert.True(report.Verdict(c) == CheckVerdict.Ok, c + "\n" + report.Details()));
            Assert.Equal(3, report.Launches.Count);
            Assert.All(report.Ships.Where(s => !s.IsDroppedStage), s => Assert.True(s.Measured > 0.99, s.Name + " " + s.Measured));
            Assert.Contains(report.Events, e => e.Kind == "Landing" && e.Body == "Mun" && e.LiveUT > e.RecordedUT);
        }

        [Fact]
        public void ALaunchBeforeTheLoopWasSwitchedOn_IsCaught()
        {
            LoopFlight f = Looped(MunLanding);
            f.Mission.LoopAnchorUT = LaunchTable.First(f.Unit, 1)[0].UT + 3600.0;
            AssertFault(LoopCheck.Run(f, 1), "A1", "before the loop was switched on");
        }

        [Fact]
        public void APartLeftOut_IsCaught()
        {
            LoopCheckReport report = Checked(MunLanding, f =>
            {
                double from = Through(f, 0.4), to = Through(f, 0.5);
                return (g, live) => g.ReplayUT > from && g.ReplayUT < to ? (ProbeGhost?)null : g;
            });
            AssertFault(report, "A2", "a recorded part is not shown");
            AssertFault(report, "A8", "not drawn");
        }

        [Fact]
        public void AStretchTurnedOneDegree_IsCaughtAtTheLanding()
        {
            double c = Math.Cos(Math.PI / 180.0), s = Math.Sin(Math.PI / 180.0);
            AssertFault(Checked(MunLanding, f => (g, live) =>
            {
                if (g.Body != "Mun" || !g.Placed)
                    return g;
                Vector3d mun = world.BodyPos("Mun", live), d = g.Pos - mun;
                return Moved(g, mun + new Vector3d(d.x * c - d.z * s, d.y, d.x * s + d.z * c));
            }), "A3", "Landing");
        }

        [Fact]
        public void AMissedMoon_IsCaughtAtItsEdge()
        {
            double off = 0.05 * world["Mun"].sphereOfInfluence;
            AssertFault(Checked(MunLanding, f => (g, live) => g.Body == "Mun" && g.Placed ? Moved(g, g.Pos + new Vector3d(0.0, off, 0.0)) : g), "A4", "Mun");
        }

        [Fact]
        public void ACornerAtAnEdge_IsCaught()
        {
            // Sideways ever farther from the edge on: no step there, but another way.
            AssertFault(Checked(MunLanding, f =>
            {
                double edge = RuleAudit.ReadEvents(f).First(e => e.Kind == LoopEventKind.Edge && e.Body == "Mun").UT;
                return (g, live) => g.Body == "Mun" && g.Placed ? Moved(g, g.Pos + new Vector3d(0.0, 2000.0 * (g.ReplayUT - edge), 0.0)) : g;
            }), "A5", "Mun");
        }

        [Fact]
        public void AJumpOfAKilometreAwayFromAnEdge_IsCaught()
        {
            LoopCheckReport report = Checked(MunLanding, f =>
            {
                double middle = Through(f, 0.3), from = f.Members.SelectMany(m => f.Committed[m].TrackSections).Select(s => s.startUT).OrderBy(ut => Math.Abs(ut - middle)).First();
                return (g, live) => g.ReplayUT >= from && g.Placed ? Moved(g, g.Pos + new Vector3d(0.0, 1000.0, 0.0)) : g;
            });
            AssertFault(report, "A6", "jumps away from an edge");
            AssertFault(report, "A9", "the map puts it elsewhere");
        }

        [Fact]
        public void AFlightFlownInHalfItsTime_IsCaught()
            => AssertFault(Checked(MunLanding, f =>
            {
                double from = Through(f, 0.0), to = Through(f, 1.0);
                return (g, live) =>
                {
                    g.ReplayUT = Math.Min(to, from + 2.0 * (g.ReplayUT - from));
                    return g;
                };
            }), "A7", "the whole flight");

        [Fact]
        public void AKerbalThatIsMissing_IsCaught()
        {
            Assert.DoesNotContain(Checked(EvaFlight).Of("A8"), x => x.Verdict == CheckVerdict.Fault);
            LoopFlight.ResetProduct();
            LoopCheckReport report = Checked(EvaFlight, f => (g, live) => f.Committed[g.Member].EvaCrewName != null ? (ProbeGhost?)null : g);
            string kerbal = report.Ships.Single(s => s.IsKerbal).Name;
            Assert.Contains(report.Of("A8"), x => x.Verdict == CheckVerdict.Fault && x.ShipName == kerbal);
            Assert.DoesNotContain(report.Of("A8"), x => x.Verdict == CheckVerdict.Fault && x.ShipName != kerbal);
        }

        [Fact]
        public void APathThroughAPlanet_IsCaught()
        {
            AssertFault(Checked(MunLanding, f =>
            {
                double from = Through(f, 0.3), to = Through(f, 0.4);
                return (g, live) =>
                {
                    if (!g.Placed || g.ReplayUT < from || g.ReplayUT > to)
                        return g;
                    Vector3d centre = world.BodyPos(g.Body, live);
                    return Moved(g, centre + (g.Pos - centre).normalized * (world[g.Body].Radius - 1000.0));
                };
            }), "A10", "goes through");
        }

        // catches: a probe called hundreds of metres from the ship it leaves far round the Sun, though both are drawn at one place: the
        // ship's stored orbit lies 2e-8 rad beside the samples of both, and the launch waits, or leaves laps out, from that moment on.
        // The other way round, a probe that is drawn 50 m aside has to be found. So has one whose first sample is stamped a physics frame
        // beside its place, which is no fault of the launch.
        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(50.0, 0.0)]
        [InlineData(0.0, 0.02)]
        [InlineData(50.0, 0.02)]
        public void AProbeLetGoFarRoundTheSun_IsHeldToWhereItWasRecorded(double aside, double frame)
        {
            const double Beside = 2e-8;
            ForgedFlight made = ForgedFlights.Make(world, "kerbin-past-eve-moho");
            made.PutInStore();
            Recording ship = made.Committed.First(r => r.OrbitSegments.Any(s => s.bodyName == "Sun"));
            OrbitSegment coast = ship.OrbitSegments.First(s => s.bodyName == "Sun"), before = coast, after = coast;
            double parts = 0.5 * (coast.startUT + coast.endUT);
            Recording probe = ProbeLetGo.Add(world, made, parts, 0.0, ProbeLetGo.Faster(1.0), 2e6, 340.0).Recording;
            made.Tree.BranchPoints.Last().ParentContinues = true;
            // The ship is on its orbit when it lets the probe go and on its samples soon after; the probe has samples alone at first.
            before.endUT = parts + 1.0;
            after.startUT = parts + 340.0;
            int at = ship.OrbitSegments.IndexOf(coast);
            ship.OrbitSegments[at] = before;
            ship.OrbitSegments.Insert(at + 1, after);
            TrajectoryMath.BoundaryFrame.BodyRotation sun = ((IStationGeometrySource)world.Bodies).BodyRotationOf("Sun").Value;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(coast, sun.GravParameter, out BallisticExtrapolator.TwoBodyOrbit way));
            void Sampled(Recording rec, double from, double stray)
            {
                var frames = new List<TrajectoryPoint>();
                for (double ut = from; ut <= after.startUT; ut += ut < from + 1.0 ? 0.25 : 1.0)
                {
                    way.GetStateAtUT(ut > from ? ut : ut + stray, out Vector3d p, out Vector3d v);
                    p = new Vector3d(p.x - Beside * p.y, p.y + Beside * p.x, p.z);
                    Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(p, sun, ut, out double lat, out double lon, out double alt));
                    frames.Add(new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = "Sun", rotation = UnityEngine.Quaternion.identity,
                        velocity = new UnityEngine.Vector3((float)v.x, (float)v.z, (float)v.y) });
                }
                rec.TrackSections.Add(new TrackSection { referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoPropulsive, startUT = from, endUT = after.startUT, frames = frames });
                rec.TrackSections.Sort((x, y) => x.startUT.CompareTo(y.startUT));
                rec.Points.AddRange(frames);
                rec.Points.Sort((x, y) => x.ut.CompareTo(y.ut));
            }
            Sampled(ship, before.endUT, 0.0);
            Sampled(probe, parts, frame);
            probe.ExplicitStartUT = parts;
            LoopFlight f = LoopFlight.FromStore(world, "parts").Loop();
            Assert.Single(f.Unit.Parted);
            if (aside > 0.0)
                f.Planted = (g, live) => f.Committed[g.Member].RecordingId == probe.RecordingId && g.Placed ? Moved(g, g.Pos + new Vector3d(0.0, aside, 0.0)) : g;
            List<CheckFinding> places = LoopCheck.Run(f, 3).Of("A3").Where(x => x.What.Contains("place to each other")).ToList();
            Assert.Equal(3, places.Count);
            Assert.All(places, x => Assert.True(x.Verdict == (aside > 0.0 ? CheckVerdict.Fault : CheckVerdict.Ok), x.Verdict + " " + x.Value + " " + x.Why));
        }

        // The ship is as far from the station as it was, but on the other side of it.
        [Fact]
        public void ADockOnTheWrongSide_IsCaught()
        {
            bool OtherSide(CheckFinding x) => x.What.StartsWith("Dock", StringComparison.Ordinal) && x.What.Contains("side of the station");
            LoopCheckReport clean = Checked(Docks);
            Assert.Contains(clean.Of("A3"), x => OtherSide(x) && x.Verdict == CheckVerdict.Ok);
            Assert.DoesNotContain(clean.Of("A3"), x => OtherSide(x) && x.Verdict == CheckVerdict.Fault);
            LoopFlight.ResetProduct();
            LoopCheckReport report = Checked(Docks, f => (g, live) => g.Beside != 0 && g.Placed ? Moved(g, 2.0 * world.StationPos(g.Beside, live) - g.Pos) : g);
            Assert.True(report.Of("A3").Any(x => OtherSide(x) && x.Verdict == CheckVerdict.Fault), string.Join("\n", report.Of("A3").Select(x => x.Verdict + " " + x.What + " " + x.Value + " " + x.Why)));
        }

        // Rover C docks with rover B of another mission and undocks. B is recorded for 17 s more, and the flight goes on for two
        // minutes. The undock gave B a new id; the save says it is the same vehicle, which this older one does not yet.
        [Theory]
        [InlineData(true, false, true)]
        [InlineData(false, false, true)]
        [InlineData(true, true, true)]
        [InlineData(false, true, false)]
        public void AnotherMissionsRover_IsMissedAfterItsUndock_OnlyBeforeALaterRecordingWhileTheRealOneIsGone(bool there, bool recordedAgain, bool accepted)
        {
            LoopFlight f = LoopFlight.Fixture(world, Rovers, RoverC);
            Recording b = f.Committed.Single(r => r.RecordingId.StartsWith("49eaec92", StringComparison.Ordinal));
            BranchPoint dock = f.Tree.BranchPoints.Where(p => p.Type == BranchPointType.Dock).OrderBy(p => p.UT).First();
            dock.TargetVesselGuid = f.Committed.First(r => r.TreeId != f.Tree.Id && r.VesselPersistentId == dock.TargetVesselPersistentId).RecordedVesselGuid;
            b.RecordedVesselGuid = "e5d9adf8032c420a94ebb18fc78574fa"; // of the rover B in the save
            Assert.True(VesselNameStore.AddLink(b.RecordedVesselGuid, dock.TargetVesselGuid, VesselIdentityLinkKind.UndockReturn, "test"));
            Assert.True(world.TryFindStation(b.VesselPersistentId, b.RecordedVesselGuid, out _));
            if (!there)
                world.RemoveStation(b.VesselPersistentId);
            if (recordedAgain)
            {
                double end = f.Tree.Recordings.Values.Max(r => r.EndUT);
                RecordAgain(f.Tree, b, end - 20.0, end);
                f = LoopFlight.FromStore(world, Rovers, RoverC);
            }
            f.Loop(m => m.LoopRules107FromUT = m.LoopAnchorUT);
            // Whatever the loop draws of it between or after its recordings.
            f.Planted = (g, live) => ShipRowId.Recorded(f.Committed[g.Member].RecordingId) == b.RecordingId && g.ReplayUT > b.EndUT ? (ProbeGhost?)null : g;
            LoopCheckReport report = LoopCheck.Run(f, 1);
            Assert.Null(report.Refusal);
            List<CheckFinding> gaps = report.Of("A8").Where(x => x.Ship == b.RecordingId && x.What.StartsWith("not drawn", StringComparison.Ordinal) && x.Value > 10.0).ToList();
            Assert.True(gaps.Count == 1, report.Details());
            Assert.True(gaps[0].Verdict == (accepted ? CheckVerdict.Accepted : CheckVerdict.Fault), report.Details());
            Assert.Equal(accepted, gaps[0].Why.Contains("The ship is always drawn"));
        }

        // The player goes back to a vehicle that stands where the flight left it.
        private static void RecordAgain(RecordingTree tree, Recording left, double from, double to)
        {
            SurfacePosition at = left.TerminalPosition.Value;
            TrajectoryPoint Stands(double ut) => new TrajectoryPoint
            {
                ut = ut, bodyName = at.body, latitude = at.latitude, longitude = at.longitude, altitude = at.altitude, rotation = at.rotation, recordedGroundClearance = double.NaN,
            };
            var again = new Recording
            {
                RecordingId = "0123456789abcdef0123456789abcdef", TreeId = tree.Id, VesselName = left.VesselName, VesselPersistentId = left.VesselPersistentId,
                RecordedVesselGuid = left.RecordedVesselGuid, ExplicitStartUT = from, ExplicitEndUT = to, TerminalStateValue = TerminalState.Landed, TerminalPosition = at,
                StartBodyName = at.body, ParentBranchPointId = "0123456789abcdef0123456789abcde0",
            };
            again.TrackSections = new List<TrackSection>
            {
                new TrackSection
                {
                    environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute, startUT = from, endUT = to,
                    frames = new List<TrajectoryPoint> { Stands(from), Stands(to) }, checkpoints = new List<OrbitSegment>(),
                },
            };
            again.Points.AddRange(again.TrackSections[0].frames);
            var back = new BranchPoint { Id = again.ParentBranchPointId, Type = BranchPointType.VesselSwitchContinuation, UT = from };
            back.ParentRecordingIds.Add(left.RecordingId);
            back.ChildRecordingIds.Add(again.RecordingId);
            left.ChildBranchPointId = back.Id;
            tree.BranchPoints.Add(back);
            tree.AddOrReplaceRecording(again);
            RecordingStore.AddRecordingWithTreeForTesting(again);
        }

        // Every ship of a flight is followed alone by LoopFlight.AuditedShip: each is found where it was recorded at its own dock,
        // on the ground and where it went on EVA.
        [Theory]
        [InlineData(Docks, "side of the station", 1)]
        [InlineData(Rovers, "place to each other", 2)]
        [InlineData(EvaFlight, "EVA of", 1)]
        public void EachShipFollowedAlone_IsWhereItWasRecorded(string fixture, string what, int ships)
        {
            LoopCheckReport report = Checked(fixture);
            List<CheckFinding> places = report.Of("A3").Where(x => x.What.Contains(what)).ToList();
            Assert.True(places.Where(x => x.Verdict == CheckVerdict.Ok).Select(x => x.Ship).Distinct().Count() >= ships, report.Details());
            Assert.DoesNotContain(places, x => x.Verdict == CheckVerdict.Fault);
            Assert.True(report.Ships.Count(s => !s.IsDroppedStage) > 1);
        }
    }
}
