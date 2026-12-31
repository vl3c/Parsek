using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>A probe that leaves a ship on its way past other planets and goes round the Sun by itself: in every launch it leaves
    /// that ship from where it is then, with the burns it made.</summary>
    [Collection("Sequential")]
    public class ShipsThatPartTests : IDisposable
    {
        private const string PastEve = "kerbin-past-eve-moho", There = "kerbin-duna-and-back";
        private readonly LoopWorld world;

        public ShipsThatPartTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private ForgedFlight Forged(string name)
        {
            ForgedFlight f = ForgedFlights.Make(world, name);
            f.PutInStore();
            return f;
        }

        private MissionTour Read(out string reason, Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> rotations = null) => ReadTour(world, out reason, rotations);

        internal static MissionTour ReadTour(LoopWorld world, out string reason, Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> rotations = null)
        {
            LoopFlight f = LoopFlight.FromStore(world, "parts");
            MissionStructure structure = MissionStructureBuilder.Build(f.Tree);
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows = MissionMemberWindows.ComputeTrimmedMemberWindows(view,
                MissionCompositionBuilder.Build(structure), f.Committed, new HashSet<string>(), null, out _, out _, -1.0);
            return MissionTour.Read(view, f.Committed, windows, (ITourBodies)world.Bodies, windows.Values.Min(w => w.StartUT),
                MissionMemberWindows.ComputeTimingSpanEndUT(windows, f.Committed, out _), out reason, null, rotations);
        }

        private static OrbitSegment First(ForgedFlight f, Func<OrbitSegment, bool> which) => f.Committed.SelectMany(r => r.OrbitSegments).First(which);

        // The orbit round the Sun a launch draws the ship on at a recorded time, the later of two, and the live time that is. A time the
        // launch leaves out is over as soon as it begins.
        private static double Place(TourLaunch launch, double recordedUT, double mu, out TwoBodyOrbit orbit)
        {
            OrbitSegment[] round = launch.Segments.Where(x => x.bodyName == "Sun").OrderBy(x => x.startUT).ToArray();
            OrbitSegment s = round.Any(x => x.startUT <= recordedUT && x.endUT > recordedUT)
                ? round.Last(x => x.startUT <= recordedUT) : round.First(x => x.startUT > recordedUT);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, mu, out orbit));
            orbit.Epoch += s.aimedClockSeconds;
            return Math.Max(recordedUT, s.startUT) + s.aimedClockSeconds;
        }

        private void LeavesWithItsBurnFromWhereTheOtherIs(MissionTour tour, ProbeLetGo probe, int launches = 3)
        {
            // What a ship flew before its own record begins nobody can see: it leaves the other one where that record begins.
            double leavesUT = Math.Max(probe.PartsUT, probe.Recording.StartUT), recordedUT = Math.Max(probe.BurnUT, leavesUT);
            double mu = tour.Plan.RootMu, coasts = recordedUT - leavesUT, push = probe.Burn.magnitude;
            var all = new TourLaunches(tour, tour.Plan.EndUT, 0.0);
            while (all.Count < launches && !all.Ended)
                all.Step();
            Assert.Equal(launches, all.Count);
            for (int i = 0; i < launches; i++)
            {
                double burnsUT = Place(all[i], leavesUT, mu, out TwoBodyOrbit other) + coasts;
                TourLaunch own = all.PartedLaunch(i, 0);
                Assert.Equal(burnsUT, Place(own, recordedUT, mu, out TwoBodyOrbit after), 2);
                other.GetStateAtUT(burnsUT, out Vector3d at, out Vector3d before);
                after.GetStateAtUT(burnsUT, out Vector3d p, out Vector3d v);
                Assert.InRange((p - at).magnitude, 0.0, 1.0);
                Assert.InRange((v - before).magnitude, push - 1.0, push + 1.0);
                if (coasts <= 0.0)
                    continue;
                // Until it burns it is with the ship it left.
                Assert.Equal(burnsUT - coasts, Place(own, leavesUT, mu, out TwoBodyOrbit with), 2);
                with.GetStateAtUT(burnsUT, out p, out v);
                Assert.InRange((p - at).magnitude, 0.0, 1.0);
                Assert.InRange((v - before).magnitude, 0.0, 0.01);
            }
        }

        // catches: a probe drawn on the orbit it had after its burn from the moment it was let go, 400 m/s beside the ship.
        [Theory]
        [InlineData(100.0, 0.0, 0.0)]
        [InlineData(100.0, 1.0, 0.0)]
        [InlineData(400.0, 0.0, 0.0)]
        [InlineData(400.0, 5000.0, 0.0)]
        // Its own record begins after the burn: only the ship it left says where it was.
        [InlineData(100.0, 60.0, 600.0)]
        [InlineData(400.0, 60.0, 600.0)]
        public void AProbeThatBurnsAsItIsLetGo_LeavesWithItsBurn(double push, double burnsAfter, double recordedAfter)
        {
            ForgedFlight f = Forged(PastEve);
            OrbitSegment coast = First(f, s => s.bodyName == "Sun");
            ProbeLetGo probe = ProbeLetGo.Add(world, f, 0.5 * (coast.startUT + coast.endUT), burnsAfter, ProbeLetGo.Faster(push), 2e6, recordedAfter);
            MissionTour tour = Read(out string reason);
            Assert.Null(reason);
            Assert.True(Assert.Single(tour.Parted).Plan.StartsAtThePoint);
            LeavesWithItsBurnFromWhereTheOtherIs(tour, probe);
        }

        // catches: a probe let go at 1 m/s that shoots away from its ship at 200 m/s and more, for the arc to its own planet was aimed from
        // that very place on. It leaves as it was flown and bends when the ship is out of sight, with no jump, and meets the arc.
        [Fact]
        public void AProbeWithItsOwnPlanetToGoTo_LeavesItsShipAsFlown()
        {
            var made = new ProbesToJool(world, ProbesToJool.All);
            made.Flight.PutInStore();
            MissionTour tour = Read(out string reason);
            Assert.Null(reason);
            double mu = tour.Plan.RootMu;
            var all = new TourLaunches(tour, tour.Plan.EndUT, 0.0);
            while (all.Count < 3 && !all.Ended)
                all.Step();
            var aimedAway = new List<double>();
            foreach (int i in Enumerable.Range(0, 3))
                foreach (int ship in Enumerable.Range(0, tour.Parted.Count))
                {
                    TourPlan plan = tour.Parted[ship].Plan;
                    double partsUT = tour.Parted[ship].PartsUT;
                    ForgedShip probe = made.LetGo.Single(x => Math.Abs(x.ReleaseUT - partsUT) < 0.01);
                    TourLaunch own = all.PartedLaunch(i, ship);
                    Assert.True(plan.StartsAtThePoint && plan.Pieces[0].ExitUT == partsUT);
                    Vector3d At(TourLaunch launch, double ut, out Vector3d speed)
                    {
                        double live = Place(launch, ut, mu, out TwoBodyOrbit orbit);
                        orbit.GetStateAtUT(live, out Vector3d p, out speed);
                        return p;
                    }
                    At(all[i], partsUT, out Vector3d was);
                    aimedAway.Add((own.Aim.StartVel[0] - was).magnitude);
                    foreach (double after in new[] { 0.02, 1.0, 30.0, 61.0, 100.0, 1000.0, 3600.0 })
                    {
                        FlightForge.Piece with = made.Carrier.Pieces.Last(), by = probe.Pieces.Last(x => x.StartUT <= partsUT + after);
                        double flown = (by.Conic.Pos(partsUT + after) - with.Conic.Pos(partsUT + after)).magnitude;
                        // A burn is known by the orbit that is recorded after it, some seconds late.
                        double late = by.StartUT > partsUT ? 15.0 * (by.Conic.Vel(by.StartUT) - with.Conic.Vel(by.StartUT)).magnitude : 0.0;
                        if (flown < 15000.0)
                            Assert.InRange((At(own, partsUT + after, out _) - At(all[i], partsUT + after, out _)).magnitude, 0.98 * flown - late - 0.1, 1.02 * flown + 0.1);
                    }
                    OrbitSegment[] way = own.Segments.Where(x => x.bodyName == "Sun" && x.startUT < plan.Pieces[1].FromUT).OrderBy(x => x.startUT).ToArray();
                    Assert.Equal(partsUT, way[0].startUT);
                    for (int k = 1; k < way.Length; k++)
                    {
                        if (way[k].aimedClockSeconds != way[0].aimedClockSeconds)
                            break; // the clock waits here, or leaves something out
                        Assert.Equal(way[k - 1].endUT, way[k].startUT);
                        Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(way[k - 1], mu, out TwoBodyOrbit before) & TwoBodyOrbit.TryCreateFromSegmentStoredFrame(way[k], mu, out TwoBodyOrbit next));
                        before.GetStateAtUT(way[k].startUT, out Vector3d p, out Vector3d v);
                        next.GetStateAtUT(way[k].startUT, out Vector3d q, out Vector3d w);
                        Assert.InRange((p - q).magnitude, 0.0, 1.0);
                        // The small burns it made, up to 26 m/s, are not part of the arc, and that has a bend of its own.
                        double bend = (own.Aim.Bend[0].HingeVelOut - own.Aim.Bend[0].HingeVelIn).magnitude;
                        Assert.InRange((v - w).magnitude, 0.0, Math.Max(1.1 * aimedAway.Last(), bend) + 30.0);
                    }
                }
            Assert.True(aimedAway.Max() > 100.0, string.Join(" ", aimedAway));
        }

        // catches: a clock that waits while the probe is on the orbit that takes it back to its arc. That one meets the arc and does not
        // stay on it, so after a wait of weeks the probe jumped by up to 36,000 km.
        [Theory]
        [InlineData(213e6)]
        [InlineData(215e6)]
        public void AWaitSoonAfterItLeft_IsFlownOnTheArc(double releaseUT)
        {
            ProbesToJool.LetGoLate(world, releaseUT, 1e6).PutInStore();
            LoopFlight f = LoopFlight.FromStore(world, "parts").Loop();
            Assert.Single(f.Unit.Parted);
            LoopCheckReport report = LoopCheck.Run(f, 4);
            Assert.NotEmpty(report.Of("A6"));
            Assert.DoesNotContain(report.Of("A6"), x => x.Verdict == CheckVerdict.Fault);
        }

        // Samples on an orbit round the Sun, or so many metres farther out and moving on outwards.
        private TrackSection Sampled(in OrbitSegment on, double aside, double faster)
        {
            var frames = new List<TrajectoryPoint>();
            TrajectoryMath.BoundaryFrame.BodyRotation sun = ((IStationGeometrySource)world.Bodies).BodyRotationOf("Sun").Value;
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(on, sun.GravParameter, out TwoBodyOrbit way));
            for (double ut = on.startUT; ut <= on.endUT; ut += 0.5)
            {
                way.GetStateAtUT(ut, out Vector3d p, out _);
                Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(p + p.normalized * (aside + faster * (ut - on.startUT)), sun, ut, out double lat, out double lon, out double alt));
                frames.Add(new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = "Sun", rotation = UnityEngine.Quaternion.identity });
            }
            return new TrackSection { referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoBallistic, startUT = on.startUT, endUT = on.endUT,
                frames = frames, checkpoints = new List<OrbitSegment>() };
        }

        // catches: the empty carrier inside the last probe for weeks, for both are drawn on one arc, and then thrown on by millions of km where
        // the launch leaves laps of the probe's way out: it was drawn on the clock from before that.
        [Theory]
        [InlineData("carrier-probe-vall")]
        [InlineData(ProbesToJool.All)]
        public void TheShipLeftByTheOneOfTheLaunch_StaysBehindAsFlown(string name)
        {
            const double Step = 50000.0;
            ProbesToJool.Make(world, name).PutInStore();
            LoopFlight f = LoopFlight.FromStore(world, "parts").Loop();
            Recording first = f.Committed.First(r => r.VesselName == "Vall Probe"), carrier = f.Committed.Last(r => r.VesselName == f.Committed[0].VesselName);
            double partsUT = first.StartUT, burnUT = first.EndUT, mu = world["Sun"].gravParameter;
            OrbitSegment after = f.Committed.Where(r => r.VesselName == "Vall Probe").SelectMany(r => r.OrbitSegments).First(s => s.startUT >= burnUT);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(after, mu, out TwoBodyOrbit flies));
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(carrier.OrbitSegments[0], mu, out TwoBodyOrbit stays));
            int left = f.Committed.IndexOf(carrier), probe = f.Committed.IndexOf(first), on = f.Committed.FindIndex(r => r.VesselName == "Vall Probe" && r.StartUT >= burnUT);
            var draws = new ReplayProbe(f);
            foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 3))
            {
                ProbeGhost? Drawn(int member, double live)
                {
                    var now = new List<ProbeGhost>();
                    draws.Member(member, live, now);
                    return now.Where(g => g.Cycle == launch.Cycle && g.Placed).Cast<ProbeGhost?>().FirstOrDefault();
                }
                double parted = double.NaN;
                for (double live = launch.UT; double.IsNaN(parted); live += 5000.0)
                    if (Drawn(left, live) is ProbeGhost g && g.ReplayUT >= partsUT)
                        parted = live - (g.ReplayUT - partsUT);
                Assert.InRange((Drawn(left, parted + 600.0).Value.Pos - Drawn(probe, parted + 600.0).Value.Pos).magnitude, 0.0, 0.5);
                foreach (double later in new[] { 2000.0, 5000.0 })
                {
                    flies.GetStateAtUT(partsUT + later, out Vector3d p, out _);
                    stays.GetStateAtUT(partsUT + later, out Vector3d q, out _);
                    double apart = (p - q).magnitude;
                    Assert.InRange((Drawn(left, parted + later).Value.Pos - Drawn(on, parted + later).Value.Pos).magnitude, 0.9 * apart, 1.1 * apart);
                }
                // Nothing round the Sun out there is faster than this.
                Vector3d was = Drawn(left, parted).Value.Pos;
                for (double live = parted + Step; live < parted + 2e7; live += Step)
                {
                    Vector3d now = Drawn(left, live).Value.Pos;
                    Assert.InRange((now - was).magnitude / Step, 0.0, 12500.0);
                    was = now;
                }
            }
        }

        // catches: a carrier on the clock from before the laps a launch leaves out, when the probe left it in just those: it stood 10 million km
        // off as both came on screen again, and jumped there at the next bend of the way.
        [Theory]
        [InlineData(190.2e6)]
        [InlineData(205e6)]
        public void TheShipLeftInTheLapsALaunchLeavesOut_StandsWithTheOtherWhenBothAreBack(double releaseUT)
        {
            const double Step = 50000.0;
            ProbesToJool.LetGoOnTheWay(world, releaseUT, 1.0, (2000.0, 1.0)).PutInStore();
            LoopFlight f = LoopFlight.FromStore(world, "parts").Loop();
            int left = f.Committed.FindLastIndex(r => r.VesselName == "Carrier");
            int[] probes = Enumerable.Range(0, f.Committed.Count).Where(i => f.Committed[i].VesselName == "Probe").ToArray();
            var draws = new ReplayProbe(f);
            foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 3))
            {
                ProbeGhost? Drawn(int member, double live)
                {
                    var now = new List<ProbeGhost>();
                    draws.Member(member, live, now);
                    return now.Where(g => g.Cycle == launch.Cycle && g.Placed).Cast<ProbeGhost?>().FirstOrDefault();
                }
                ProbeGhost? Probe(double live) => probes.Select(i => Drawn(i, live)).FirstOrDefault(g => g != null);
                double seen = launch.UT;
                while (Probe(seen) == null)
                    seen += 5000.0;
                Assert.True(Probe(seen).Value.ReplayUT > releaseUT + 1e6, "the launch shows them part");
                Assert.InRange((Drawn(left, seen).Value.Pos - Probe(seen).Value.Pos).magnitude, 0.0, 20000.0);
                Vector3d was = Drawn(left, seen).Value.Pos;
                for (double live = seen + Step; live < seen + 1e7 && Drawn(left, live) is ProbeGhost now; live += Step)
                {
                    Assert.InRange((now.Pos - was).magnitude / Step, 0.0, 12500.0);
                    was = now.Pos;
                }
            }
        }

        // catches: the first part of a big burn taken from the carrier for good, though the arc it is on until the burn has none of it.
        [Fact]
        public void TheShipLeftBeforeABigBurnInTwoParts_KeepsItsOrbit()
        {
            ProbesToJool.LetGoOnTheWay(world, 205e6, 0.93, (100.0, 0.8), (20000.0, 1.0)).PutInStore();
            MissionTour tour = Read(out _);
            Recording carrier = LoopFlight.FromStore(world, "parts").Committed.Last(r => r.VesselName == "Carrier");
            Assert.Single(tour.Plan.FarBurns);
            TourParting.Drift drift = tour.StaysBehind(carrier.RecordingId).Value;
            Assert.True(drift.Later.Exists(burn => burn.Value.magnitude > 500.0));
            var all = new TourLaunches(tour, tour.Plan.EndUT, 0.0);
            while (all.Count < 2)
                all.Step();
            for (int i = 0; i < 2; i++)
            {
                OrbitSegment arc = all[i].Segments.Where(s => s.bodyName == "Sun" && s.startUT <= 205e6 && s.endUT > 205e6).OrderBy(s => s.startUT).First();
                arc.endUT = 205e6 + 1e7;
                var drawn = new List<OrbitSegment> { arc };
                TourParting.StayBehind(tour.Plan, all[i].Segments, drift, 205e6, drawn);
                Assert.True(drawn.Count > 1);
                Assert.InRange(drawn.Last().eccentricity, arc.eccentricity - 0.002, arc.eccentricity + 0.002);
                Assert.Equal(arc.endUT, drawn.Last().endUT, 1);
            }
        }

        // The drift of the ship that is left, from the samples of the first seconds of both.
        [Fact]
        public void TheShipLeftByTheOneOfTheLaunch_IsPushedBackAsRecorded()
        {
            ForgedFlight made = ProbesToJool.Make(world, "carrier-probe-vall");
            made.PutInStore();
            Recording probe = made.Committed.First(r => r.VesselName == "Vall Probe"), carrier = made.Committed.Last(r => r.VesselName == made.Committed[0].VesselName);
            OrbitSegment on = probe.OrbitSegments[0];
            on.endUT = on.startUT + 5.0;
            probe.TrackSections.Insert(0, Sampled(on, 2.0, 0.5));
            carrier.TrackSections.Add(Sampled(on, 0.0, 0.0));
            TrackSection beside = probe.TrackSections[1];
            beside.startUT = on.endUT;
            probe.TrackSections[1] = beside;
            TourParting.Drift drift = Read(out _, ((IStationGeometrySource)world.Bodies).BodyRotationOf).StaysBehind(carrier.RecordingId).Value;
            Assert.InRange((drift.Place - new Vector3d(-2.0, 0.0, 0.0)).magnitude, 0.0, 0.01);
            Assert.InRange((drift.Speed - new Vector3d(-0.5, 0.0, 0.0)).magnitude, 0.0, 0.01);
        }

        // catches: a probe that has its own orbit on record only from its first burn on and leaves with the speed after that burn at once. The
        // samples of its first seconds say how it left.
        [Fact]
        public void ABurnBeforeItsFirstOrbit_IsNotMadeAsItLeaves()
        {
            ForgedFlight made = ProbesToJool.LetGoLate(world, 213e6, 100.0);
            Recording probe = made.Committed.First(r => r.VesselName == "Probe");
            OrbitSegment first = probe.OrbitSegments[0];
            var rotations = (IStationGeometrySource)world.Bodies;
            // The probe is two metres outside and moves away at half a metre a second.
            probe.OrbitSegments.RemoveAt(0);
            probe.TrackSections[0] = Sampled(first, 2.0, 0.5);
            foreach (Recording carrier in made.Committed.Where(r => r.VesselName == "Carrier"))
                carrier.TrackSections.Add(Sampled(first, 0.0, 0.0));
            made.PutInStore();
            TourParting.Drift drift = Read(out _, rotations.BodyRotationOf).Parted.Single().Plan.LeavesWith.Value;
            Assert.InRange((drift.Place - new Vector3d(2.0, 0.0, 0.0)).magnitude, 0.0, 0.01);
            Assert.InRange((drift.Speed - new Vector3d(0.5, 0.0, 0.0)).magnitude, 0.0, 0.01);
            Assert.InRange(drift.Later[0].Key - 213e6, 99.0, 120.0);
            Assert.InRange(drift.Later[0].Value.magnitude, 5.0, 20.0);
        }

        // Near a planet the probe is turned and timed with the ship until it has left.
        private void IsWithTheOtherUntilItLeft(MissionTour tour, ProbeLetGo probe, int launches = 3)
        {
            var all = new TourLaunches(tour, tour.Plan.EndUT, 0.0);
            while (all.Count < launches && !all.Ended)
                all.Step();
            Assert.Equal(launches, all.Count);
            int at = tour.Plan.PieceAt(probe.PartsUT);
            int ship = tour.Parted.Select(t => t.PartsUT).ToList().IndexOf(probe.PartsUT);
            TourPlan own = tour.Parted[ship].Plan;
            for (int i = 0; i < launches; i++)
            {
                TourLaunch parted = all.PartedLaunch(i, ship);
                double left = all[i].Aim.AnchorUT[at] + tour.Plan.Pieces[at].PlayedSinceAnchor(probe.PartsUT);
                Assert.Equal(left, parted.LaunchUT, 3);
                TourLaunch.TurnedPart with = all[i].Parts.First(p => probe.PartsUT >= p.FromUT && probe.PartsUT <= p.UntilUT);
                var way = new Vector3d(0.3, 0.5, 0.8);
                Assert.InRange((with.Turn.Rotate(way) - parted.Parts[0].Turn.Rotate(way)).magnitude, 0.0, 1e-9);
                Assert.Equal(left + own.Pieces[0].ExitUT - probe.PartsUT, parted.Aim.AnchorUT[0], 3);
            }
        }

        // catches: laps left out or added, or a wait made longer, at the time the probe leaves: it would be let go twice or never.
        [Theory]
        [InlineData(0.05)]
        [InlineData(0.5)]
        [InlineData(0.95)]
        public void AProbeLetGoInLaps_LeavesInTheLapItLeftIn(double share)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin", -0.0972, -74.5577),
                Stop.Orbit("Duna", 80e3, 40), Stop.Ground("Kerbin", waitSeconds: 60.0));
            f.Name = "laps at Duna";
            f.PutInStore();
            OrbitSegment laps = First(f, s => s.bodyName == "Duna" && s.eccentricity < 0.1);
            ProbeLetGo probe = ProbeLetGo.Add(world, f, laps.startUT + share * (laps.endUT - laps.startUT), 0.0, ProbeLetGo.Away(900.0), 3e6);
            MissionTour tour = Read(out string reason);
            Assert.Null(reason);
            Assert.Single(tour.Parted);
            foreach (TourPiece piece in tour.Plan.Pieces)
                Assert.DoesNotContain(piece.Cuts, c => probe.PartsUT > c.StartUT && probe.PartsUT < c.StartUT + c.LengthSeconds);
            foreach (TourArc arc in tour.Plan.Arcs.Where(a => a.Stay != null))
                Assert.False(probe.PartsUT > arc.Stay.FromUT && probe.PartsUT < arc.Stay.UntilUT);
            IsWithTheOtherUntilItLeft(tour, probe);
        }

        // catches: Duna left out of the way of the ship as a pass that hardly turned it, though a probe was let go there.
        [Fact]
        public void APlanetAProbeWasLetGoAt_IsNotLeftOut()
        {
            ForgedFlight f = Forged("kerbin-past-duna-jool");
            Assert.Equal(new[] { "Duna" }, Read(out _).Plan.LeftOut);
            OrbitSegment pass = First(f, s => s.bodyName == "Duna");
            ProbeLetGo probe = ProbeLetGo.Add(world, f, pass.startUT + 0.3 * (pass.endUT - pass.startUT), 10.0, ProbeLetGo.Faster(50.0), 3e6);
            MissionTour tour = Read(out string reason);
            Assert.Null(reason);
            Assert.Empty(tour.Plan.LeftOut);
            Assert.Single(tour.Parted);
            IsWithTheOtherUntilItLeft(tour, probe);
        }

        // catches: a carrier that coasts off wherever Pol sends it, while the probe it lets go behind Pol starts from the recorded path.
        [Fact]
        public void AProbeLetGoAfterTheLastMoon_LeavesFromWhereTheOtherIs()
        {
            ForgedFlight f = new ProbesToJool(world, "carrier-probe-pol").Flight;
            f.PutInStore();
            Assert.NotNull(Read(out _).Plan.MoonAims.Last());
            OrbitSegment coast = f.Committed.SelectMany(r => r.OrbitSegments).Where(s => s.bodyName == "Jool").OrderBy(s => s.startUT).Last();
            ProbeLetGo probe = ProbeLetGo.Add(world, f, 0.5 * (coast.startUT + coast.endUT), 10.0, ProbeLetGo.Away(3000.0), 5e6);
            MissionTour tour = Read(out string reason);
            Assert.Null(reason);
            Assert.Null(tour.Plan.MoonAims.Last());
            IsWithTheOtherUntilItLeft(tour, probe, 2);
        }

        // catches: the first window taken for good, whatever the way of the probe or of its ship looks like in it: this flight goes to one
        // planet and no further, so each look at the sky ends with the best of one window.
        [Fact]
        public void AWindowThatDoesNotSuitThemAll_IsPassedOver()
        {
            ForgedFlight f = Forged("kerbin-moho-direct-landing");
            OrbitSegment coast = First(f, s => s.bodyName == "Sun");
            ProbeLetGo.Add(world, f, 0.7 * coast.startUT + 0.3 * coast.endUT, 10.0, ProbeLetGo.Faster(50.0), 2e6);
            MissionTour tour = Read(out string reason);
            Assert.Null(reason);
            Assert.Single(tour.Parted);
            var search = new TourSearch(tour.Plan, tour.Bodies);
            search.Start(tour.Plan.EndUT, 20.0 * 9203545.0);
            while (!search.Step()) { }
            Assert.False(TourSearch.Fits(search.Found), "corner " + search.Found.CornerDeg);
            var all = new TourLaunches(tour, tour.Plan.EndUT, 0.0);
            while (all.Count < 1 && !all.Ended)
                all.Step();
            Assert.True(TourSearch.Fits(all[0].Aim) && TourSearch.Fits(all.PartedLaunch(0, 0).Aim), "corner " + all[0].Aim.CornerDeg);
        }

        // catches: a coast past the last moon that leads through the planet, taken as no lower than the recorded orbit, which would have
        // come lower still had the ship flown it on to its lowest point.
        [Theory]
        [InlineData("carrier-probe-pol", 25)]
        [InlineData(ProbesToJool.All, 4)]
        public void NoProbe_FliesThroughJoolAfterItsLastMoon(string flight, int launches)
        {
            new ProbesToJool(world, flight).Flight.PutInStore();
            TourBody jool = ((ITourBodies)world.Bodies).Find("Jool");
            MissionTour tour = Read(out string reason);
            Assert.True(tour != null, reason);
            var all = new TourLaunches(tour, tour.Plan.EndUT, 0.0);
            while (all.Count < launches && !all.Ended)
                all.Step();
            Assert.Equal(launches, all.Count);
            IReadOnlyList<Recording> committed = LoopFlight.FromStore(world, "parts").Committed;
            int past = 0;
            for (int i = 0; i < launches; i++)
                for (int ship = 0; ship <= tour.Parted.Count; ship++)
                    foreach (int member in (ship == 0 ? tour : tour.Parted[ship - 1]).Members)
                        foreach (OrbitSegment coast in all.PathOf(i, ship).OrbitsOf(member, committed[member].OrbitSegments))
                        {
                            if (coast.bodyName != "Jool")
                                continue;
                            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(coast, jool.Mu, out TwoBodyOrbit orbit));
                            double lowest = Enumerable.Range(0, 2001).Min(k => orbit.GetPositionAtUT(coast.startUT + k * (coast.endUT - coast.startUT) / 2000.0).magnitude);
                            Assert.True(lowest > jool.ClearRadius, "launch " + i + ", ship " + ship + " comes down to " + lowest + " m from Jool's middle");
                            past++;
                        }
            Assert.True(past >= launches);
        }

        // catches: a probe and its ship that part, each aimed for itself, and never meet where they docked.
        [Fact]
        public void ShipsThatDockAgain_AreNoSuchFlight()
        {
            ForgedFlight f = Forged(PastEve);
            OrbitSegment coast = First(f, s => s.bodyName == "Sun");
            ProbeLetGo probe = ProbeLetGo.Add(world, f, 0.5 * (coast.startUT + coast.endUT), 0.0, ProbeLetGo.Faster(100.0), 2e6);
            Assert.NotNull(Read(out _));
            Recording last = f.Committed.Where(r => r.RecordingId != "probe").OrderBy(r => r.EndUT).Last();
            probe.Recording.ChildBranchPointId = last.ChildBranchPointId = "dock";
            Assert.Null(Read(out string reason));
            Assert.Equal(MissionTour.ReasonShipsMeetAgain, reason);
        }

        // catches: a supply route that flies one of two ships and tells the map and the window about that one alone.
        [Fact]
        public void ARouteIsOneShips_ALoopFliesThemAll()
        {
            ForgedFlight f = Forged(PastEve);
            OrbitSegment coast = First(f, s => s.bodyName == "Sun");
            ProbeLetGo.Add(world, f, 0.5 * (coast.startUT + coast.endUT), 0.0, ProbeLetGo.Faster(100.0), 2e6);
            Assert.Single(LoopFlight.FromStore(world, "parts").Loop().Unit.Parted);
            Assert.Empty(LoopFlight.FromStore(world, "parts").Loop(m => m.IsRouteOwned = true).Unit.Parted);
        }

        // catches: a loop there and back with a ship for every window that also lets a probe go: launch n of the flight taken for launch n
        // of its second ship, the probe drawn once for two ships, or the next launch before all of them are home.
        [Fact]
        public void AFlightThatLetsAProbeGo_StaysAtOneShip_ForEveryWindowToo()
        {
            ForgedFlight f = Forged("kerbin-duna-base-and-back");
            Assert.Equal(2, new TourLaunches(Read(out _), 0.0, 0.0).Ships);
            OrbitSegment coast = First(f, s => s.bodyName == "Sun");
            ProbeLetGo.Add(world, f, 0.5 * (coast.startUT + coast.endUT), 0.0, ProbeLetGo.Faster(100.0), 2e6);
            MissionTour tour = Read(out string reason);
            Assert.Null(reason);
            var all = new TourLaunches(tour, tour.Plan.EndUT, 0.0);
            Assert.Equal(1, all.Ships);
            while (all.Count < 3 && !all.Ended)
                all.Step();
            Assert.Equal(3, all.Count);
            for (int i = 1; i < 3; i++)
                Assert.True(all[i].LaunchUT >= all[i - 1].LaunchUT + all[i - 1].Timing.EffectiveSpanSeconds
                    && all[i].LaunchUT >= all.PartedLaunch(i - 1, 0).LaunchUT + all.PartedLaunch(i - 1, 0).Timing.EffectiveSpanSeconds);
        }

        // catches: the ships of a loop's windows built for a flight that lets a probe go, on rows that know nothing of the probe's unit.
        [Fact]
        public void ALoopThereAndBackThatLetsAProbeGo_HasNoSecondShip()
        {
            ForgedFlight f = Forged(There);
            Assert.Equal(2, LoopFlight.FromStore(world, "parts").Loop().Ships);
            OrbitSegment coast = First(f, s => s.bodyName == "Sun");
            ProbeLetGo.Add(world, f, 0.5 * (coast.startUT + coast.endUT), 0.0, ProbeLetGo.Faster(100.0), 2e6);
            var said = new List<string>();
            ParsekLog.TestSinkForTesting = said.Add;
            LoopFlight loop = LoopFlight.FromStore(world, "parts").Loop();
            Assert.True(loop.Refusal == null && loop.Ships == 1 && loop.Unit.Parted.Count == 1, "ships " + loop.Ships + ", parted "
                + loop.Unit.Parted.Count + "\n" + string.Join("\n", said.Where(l => l.Contains("tour") || l.Contains("refused"))));
        }

        // The base stays on its planet and goes round the Sun only aboard the ship that docked with it, which then flies home.
        // catches: the launches timed for the base, so that the ship comes home hundreds of spheres beside Kerbin.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ALoopToABaseAndBackThatLetsAProbeGo_FliesTheWayHomeToo(bool onTheWayOut)
        {
            ForgedFlight f = Forged("kerbin-duna-base-and-back");
            OrbitSegment[] coasts = f.Committed.SelectMany(r => r.OrbitSegments).Where(s => s.bodyName == "Sun").OrderBy(s => s.startUT).ToArray();
            OrbitSegment coast = onTheWayOut ? coasts.First() : coasts.Last();
            string probe = ProbeLetGo.Add(world, f, 0.5 * (coast.startUT + coast.endUT), 0.0, ProbeLetGo.Faster(100.0), 2e6).Recording.RecordingId;

            LoopFlight loop = LoopFlight.FromStore(world, "parts").Loop();

            Assert.Null(loop.Refusal);
            Assert.True(loop.Unit.DrawsEachLaunch);
            Assert.Equal(1, loop.Ships);
            GhostPlaybackLogic.LoopUnit parted = Assert.Single(loop.Unit.Parted);
            // Everything but the probe, the base too, is the ship's.
            Assert.Equal(new[] { probe }, parted.MemberIndices.Select(i => loop.Committed[i].RecordingId));
            Assert.Equal(loop.Committed.Count - 1, loop.Unit.MemberIndices.Length);
            AuditResult audit = RuleAudit.Run(loop, 4);
            Assert.Equal(4, audit.Of(LoopEventKind.Edge).Count(r => r.Event.Name == "into Kerbin"));
            Assert.True(audit.WorstEdgeFraction < 0.001 && audit.WorstJump < 10.0 && audit.Worst(LoopEventKind.Edge) < 1000.0, audit.Table());
        }

        private const string BaseAndBack = "kerbin-duna-base-and-back", PastEveToABaseAndBack = "past Eve to a base and back";

        // 1.0.6 took the base for the flight: on the straight way there it then aimed at the planet alone, with all ships on one clock,
        // and past another planet the ship on its way home was one that parts, if the probe went on the way out, so that other recordings are on each clock today.
        // catches: the probe, the base or the ship on its way home gone or drawn elsewhere at the update; and a loop that goes on without
        // the way home, or never.
        [Theory]
        [InlineData(BaseAndBack, true, 0.05)]
        [InlineData(BaseAndBack, true, 0.35)]
        [InlineData(BaseAndBack, true, 0.6)]
        [InlineData(BaseAndBack, true, 0.9)]
        [InlineData(BaseAndBack, false, 0.35)]
        [InlineData(BaseAndBack, false, 0.9)]
        [InlineData(PastEveToABaseAndBack, true, 0.05)]
        [InlineData(PastEveToABaseAndBack, true, 0.35)]
        [InlineData(PastEveToABaseAndBack, true, 0.6)]
        [InlineData(PastEveToABaseAndBack, true, 0.85)]
        [InlineData(PastEveToABaseAndBack, false, 0.35)]
        [InlineData(PastEveToABaseAndBack, false, 0.85)]
        public void ALoopToABaseAndBackThatLetsAProbeGo_FliesItsRunToTheEndAtTheUpdate(string trip, bool onTheWayOut, double share)
        {
            FlyToABaseAndBack(trip, onTheWayOut);
            LoopFlight loop = LoopFlight.FromStore(world, "parts").Loop();
            double onUT = loop.Mission.LoopAnchorUT, lasts = loop.EndUT - loop.Unit.SpanStartUT;

            LoopFlight old = LoopFlight.FromStore(world, "parts");
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(loop.Mission, loop.Trees, loop.Committed, 30.0, world.Bodies, loop.Mode, loop.Faithful,
                out GhostPlaybackLogic.LoopUnit before, of106: true));
            old.SetUnit(before);
            Assert.Equal(trip == PastEveToABaseAndBack && onTheWayOut ? 2 : 0, before.Parted.Count);
            Assert.Equal(loop.Members.OrderBy(i => i), old.Members.OrderBy(i => i));
            double leftUT = GhostPlaybackLogic.NextLoopLaunchUT(before, onUT + lasts), loadUT = leftUT + share * lasts;

            loop.Mission.LoopTrueWindowsFromUT = onUT;
            loop.Mission.LoopRules107FromUT = loadUT;
            LoopFlight now = loop.Reload(loadUT);
            Assert.True(now.Refusal == null, now.Refusal);
            double untilUT = now.Unit.EarlierRun.UntilUT;
            Assert.InRange(untilUT, leftUT + 0.9 * lasts, leftUT + 1.5 * lasts);
            Dictionary<int, Vector3d> PlacesOf(LoopFlight l, double ut)
                => new ReplayProbe(world, l.Units.LiveAt(ut), l.Committed).Flight(ut).Where(g => g.Placed).ToDictionary(g => g.Member, g => g.Pos);
            var seen = new HashSet<int>();
            for (double ut = loadUT + 1.0; ut < untilUT; ut += lasts / 61.0)
            {
                Dictionary<int, Vector3d> was = PlacesOf(old, ut), shown = PlacesOf(now, ut);
                Assert.Equal(was.Keys.OrderBy(i => i), shown.Keys.OrderBy(i => i));
                foreach (int i in was.Keys)
                    Assert.InRange((was[i] - shown[i]).magnitude, 0.0, 1.0);
                seen.UnionWith(was.Keys);
            }
            // Early in its flight every ship of it is still to be seen.
            foreach (GhostPlaybackLogic.LoopUnit ship in before.Parted.Append(before))
                Assert.True(share > 0.1 || ship.MemberIndices.Any(seen.Contains), "not drawn: the ship of recording " + ship.OwnerIndex);
            Assert.NotEmpty(seen);

            // Every ghost is another launch's from then on.
            Assert.Equal(now.Members.OrderBy(i => i),
                GhostPlaybackLogic.MembersHandedOver(now.Units.LiveAt(untilUT - 1.0), now.Units.TimedAt(untilUT + 1.0)).OrderBy(i => i));
            Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(now.Unit, untilUT) >= untilUT);
            Assert.Single(now.Unit.Parted);
            AuditResult audit = RuleAudit.Run(now, 2);
            Assert.Equal(2, audit.Of(LoopEventKind.Edge).Count(r => r.Event.Name == "into Kerbin"));
            Assert.True(audit.WorstEdgeFraction < 0.001 && audit.WorstJump < 10.0, audit.Table());
        }

        private void FlyToABaseAndBack(string trip, bool onTheWayOut)
        {
            ForgedFlight f = trip == BaseAndBack ? Forged(trip)
                : FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.FlyBy("Eve", 120e3), Stop.AtBase("Duna Base", "Duna"), Stop.Ground("Kerbin"));
            f.Name = trip;
            f.PutInStore();
            OrbitSegment[] coasts = f.Committed.SelectMany(r => r.OrbitSegments).Where(s => s.bodyName == "Sun").OrderBy(s => s.startUT).ToArray();
            OrbitSegment coast = onTheWayOut ? coasts.First() : coasts.Last();
            ProbeLetGo.Add(world, f, 0.5 * (coast.startUT + coast.endUT), 0.0, ProbeLetGo.Faster(100.0), 2e6);
        }

        // 1.0.6 aimed the flight at the planet alone, and so sent a ship in every window, two of them under way for a part of each
        // flight; today it has one ship at a time, as each finds its own launches with those of the probe.
        // catches: the second ship gone at the update; and one that leaves again after the run it was to finish.
        [Theory]
        [InlineData(BaseAndBack, true, 0.05, true)]
        [InlineData(BaseAndBack, true, 0.5, false)]
        [InlineData(BaseAndBack, true, 0.9, true)]
        [InlineData(BaseAndBack, true, 1.2, true)]
        [InlineData(BaseAndBack, false, 0.05, true)]
        [InlineData(PastEveToABaseAndBack, false, 0.05, true)]
        [InlineData(PastEveToABaseAndBack, false, 0.9, true)]
        public void TheSecondShipOfALoopThatHasOneAtATimeSinceTheUpdate_FliesItsRunToTheEnd(string trip, bool onTheWayOut, double share, bool underWay)
        {
            FlyToABaseAndBack(trip, onTheWayOut);
            LoopFlight loop = LoopFlight.FromStore(world, "parts").Loop();
            double onUT = loop.Mission.LoopAnchorUT, lasts = loop.EndUT - loop.Unit.SpanStartUT;
            Assert.Empty(loop.OnlyFinishing);
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(loop.Mission, loop.Trees, loop.Committed, 30.0, world.Bodies, loop.Mode, loop.Faithful,
                out GhostPlaybackLogic.LoopUnit before, of106: true));
            Assert.Equal(2, MissionLoopUnitBuilder.PlannedShips(before, out _, out _));
            double window = before.CadenceSeconds / 2.0;
            LoopFlight Updated(double ut)
            {
                loop.Mission.LoopTrueWindowsFromUT = onUT;
                loop.Mission.LoopRules107FromUT = ut;
                LoopFlight l = loop.Reload(ut);
                Assert.True(l.Refusal == null, l.Refusal);
                Assert.Equal(1, l.Ships);
                return l;
            }

            // Whose second ship is under way at a much later update has it on all its launches before.
            double lateUT = GhostPlaybackLogic.NextLoopLaunchUT(before, onUT + 9.0 * lasts) + 0.05 * lasts;
            GhostPlaybackLogic.LoopUnit second = Assert.Single(Updated(lateUT).OnlyFinishing).At(lateUT);
            double loadUT = GhostPlaybackLogic.NextLoopLaunchUT(before, onUT + 3.0 * lasts) + share * lasts;
            Assert.True(second.Launches.TryGetActive(loadUT, out long launch));
            double leftUT = second.Launches.LaunchUT(launch);
            // One window from the launches of the first one.
            Assert.InRange(Math.Abs(GhostPlaybackLogic.NextLoopLaunchUT(before, leftUT) - leftUT), 0.9 * window, 1.1 * window);

            LoopFlight now = Updated(loadUT);
            List<Recording> rows = PlaybackRows.All.ToList();
            Assert.Equal(underWay ? 1 : 0, now.OnlyFinishing.Count);
            Assert.True(now.Unit.EarlierRun != null, "the recorded flight's ship has no run to finish");
            if (!underWay)
                return;
            GhostPlaybackLogic.LoopUnit ship = now.OnlyFinishing[0];
            Assert.All(ship.MemberIndices, i => Assert.NotNull(rows[i].ShipRowOf));
            Assert.Equal(now.Members.Count(), ship.MemberIndices.Length);
            double untilUT = ship.EarlierRun.UntilUT;
            Assert.InRange(untilUT, leftUT + 0.9 * lasts, leftUT + 1.5 * lasts);
            var alone = new GhostPlaybackLogic.LoopUnitSet(new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [ship.OwnerIndex] = ship }, ship.MemberIndices.ToDictionary(i => i, i => ship.OwnerIndex));
            var asItWas = new GhostPlaybackLogic.LoopUnitSet(new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [second.OwnerIndex] = second }, second.MemberIndices.ToDictionary(i => i, i => second.OwnerIndex));
            Dictionary<int, Vector3d> PlacesOf(GhostPlaybackLogic.LoopUnitSet units, double ut)
                => units.LiveAt(ut).Count == 0 ? new Dictionary<int, Vector3d>() : new ReplayProbe(world, units.LiveAt(ut), rows).Flight(ut).Where(g => g.Placed).ToDictionary(g => g.Member, g => g.Pos);
            int seen = 0;
            for (double ut = loadUT + 1.0; ut < untilUT; ut += lasts / 61.0)
            {
                Dictionary<int, Vector3d> was = PlacesOf(asItWas, ut), shown = PlacesOf(alone, ut);
                Assert.Equal(was.Keys.OrderBy(i => i), shown.Keys.OrderBy(i => i));
                foreach (int i in was.Keys)
                    Assert.InRange((was[i] - shown[i]).magnitude, 0.0, 1.0);
                seen += was.Count;
            }
            Assert.True(seen > 0, "nothing was drawn");
            for (double ut = untilUT + 1.0; ut < untilUT + 3.0 * before.CadenceSeconds; ut += lasts / 23.0)
                Assert.Empty(PlacesOf(alone, ut));
            Assert.True(double.IsNaN(GhostPlaybackLogic.NextLoopLaunchUT(ship, untilUT + 1.0)));
        }

        // In the game the launches of a tour take a search of seconds, so after a load it is not known at once which ship of 1.0.6 is
        // under way, and the loop is built again only when its signature changes.
        // catches: a loop that finds nothing under way then and drops all its ships; and one built again in every frame meanwhile.
        [Theory]
        [InlineData(0.35)]
        [InlineData(0.6)]
        public void TheRunUnderWay_IsStillFinished_WhereItsLaunchesAreFoundAfterTheLoad(double share)
        {
            FlyToABaseAndBack(PastEveToABaseAndBack, onTheWayOut: true);
            LoopFlight loop = LoopFlight.FromStore(world, "parts").Loop();
            double onUT = loop.Mission.LoopAnchorUT, lasts = loop.EndUT - loop.Unit.SpanStartUT;
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(loop.Mission, loop.Trees, loop.Committed, 30.0, world.Bodies, loop.Mode, loop.Faithful,
                out GhostPlaybackLogic.LoopUnit before, of106: true));
            double loadUT = GhostPlaybackLogic.NextLoopLaunchUT(before, onUT + lasts) + share * lasts;
            loop.Mission.LoopTrueWindowsFromUT = onUT;
            loop.Mission.LoopRules107FromUT = loadUT;
            LoopFlight atOnce = loop.Reload(loadUT);
            double untilUT = atOnce.Unit.EarlierRun.UntilUT, nextUT = GhostPlaybackLogic.NextLoopLaunchUT(atOnce.Unit, untilUT);
            Dictionary<int, Vector3d> PlacesOf(LoopFlight l, double ut)
                => new ReplayProbe(world, l.Units.LiveAt(ut), l.Committed).Flight(ut).Where(g => g.Placed).ToDictionary(g => g.Member, g => g.Pos);
            var uts = Enumerable.Range(1, 12).Select(i => loadUT + (untilUT - loadUT) * i / 13.0).ToList();
            List<Dictionary<int, Vector3d>> want = uts.ConvertAll(ut => PlacesOf(atOnce, ut));
            Assert.Contains(want, places => places.Count > 0);

            MissionRelaunchSchedule.SearchesAtOnceForTesting = false;
            LoopFlight now = loop.Reload(loadUT);
            string Signature() => MissionLoopUnitBuilder.BuildSignature(new List<Mission> { now.Mission }, now.Trees, now.Committed, 30.0, world.Bodies, now.Mode, now.Faithful);
            string waits = Signature();
            Assert.True(now.Mission.AwaitsRunOf106.Launches != null && now.Unit.EarlierRun == null, "found at once");
            now.Build();
            Assert.Equal(waits, Signature());
            // The frames that follow do the work.
            MissionRelaunchSchedule.SearchesAtOnceForTesting = true;
            void AllAreDrawn(LoopFlight l)
            {
                for (int i = 0; i < uts.Count; i++)
                {
                    Dictionary<int, Vector3d> shown = PlacesOf(l, uts[i]);
                    Assert.Equal(want[i].Keys.OrderBy(m => m), shown.Keys.OrderBy(m => m));
                    foreach (int m in shown.Keys)
                        Assert.InRange((want[i][m] - shown[m]).magnitude, 0.0, 1.0);
                }
            }
            AllAreDrawn(now);
            Assert.NotEqual(waits, Signature());
            string known = Signature();
            now.Build();
            Assert.Equal(known, Signature());
            Assert.Equal(untilUT, now.Unit.EarlierRun.UntilUT, 3);
            Assert.Equal(nextUT, GhostPlaybackLogic.NextLoopLaunchUT(now.Unit, untilUT), 3);
            AllAreDrawn(now);
        }

        // The lander goes down and docks with its mother ship again before both fly home, and a probe was let go on the way there.
        // Neither of the two goes round the Sun without the other, and the way home is theirs.
        // catches: the probe taken for the flight, which leaves the way home untimed.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AMotherShipAndItsLander_ThatLetAProbeGo_ComeHome(bool pastEve)
        {
            Stop[] Stops(double stay) => new[]
            {
                Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Kerbin", 90e3, 3), Stop.FlyBy("Eve", 120e3), Stop.Orbit("Duna", 80e3, 3),
                Stop.Ground("Duna", waitSeconds: stay), Stop.Orbit("Duna", 80e3, 3), Stop.Ground("Kerbin"),
            }.Where((stop, i) => pastEve || i != 2).ToArray();
            int lander = pastEve ? 4 : 3;
            double meets = MotherShip.StayToMeet(Stops, lander, 3600.0, s => FlightForge.Forge(world, ForgedFlights.FromUT, s));
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Stops(meets));
            MotherShip.Part(f, Stops(meets), lander, 0.9);
            LetAProbeGoOnTheWayOut(f);
            ComesHome(1);
        }

        // The lander flies home by itself. The ship it came with stays in orbit and changes it later: timed for the lander, a launch would
        // cut that short.
        // catches: a flight left with no timing past other planets at all, where the ship that stays can be the one it is timed for.
        [Theory]
        [InlineData(false, 1)]
        [InlineData(true, 2)]
        public void AShipThatStaysInOrbit_AndBurnsLater_LeavesTheOneThatFliesHomeItsWay(bool burns, int parted)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Kerbin", 90e3, 3), Stop.FlyBy("Eve", 120e3),
                Stop.Orbit("Duna", 80e3, 3), Stop.Ground("Duna", waitSeconds: 3600.0), Stop.Orbit("Duna", 80e3, 3), Stop.Ground("Kerbin"));
            List<Recording> ship = LandingCompanionTests.ShipRows(f);
            OrbitSegment park = First(f, s => s.bodyName == "Duna" && s.eccentricity < 0.1);
            LandingCompanionTests.LetGo(f, 0.5 * (park.startUT + park.endUT));
            LandingCompanionTests.StayInOrbit(f, ship, park.endUT - 60.0);
            Recording stays = f.Tree.Recordings.Values.Where(r => r.VesselName != "Mate" && !r.IsDebris).OrderBy(r => r.StartUT).Last();
            if (burns)
            {
                double leaves = f.Committed.SelectMany(r => r.OrbitSegments).Where(s => s.bodyName == "Sun").Max(s => s.startUT), burnUT = leaves + 0.1 * (stays.EndUT - leaves);
                void Burn(List<OrbitSegment> orbits)
                {
                    OrbitSegment was = orbits[orbits.Count - 1], then = was;
                    was.endUT = then.startUT = burnUT;
                    then.semiMajorAxis *= 1.5;
                    orbits[orbits.Count - 1] = was;
                    orbits.Add(then);
                }
                Burn(stays.OrbitSegments);
                List<OrbitSegment> held = stays.TrackSections[stays.TrackSections.Count - 1].checkpoints;
                if (!ReferenceEquals(held, stays.OrbitSegments))
                    Burn(held);
            }
            f.Tree.RebuildBackgroundMap();
            LetAProbeGoOnTheWayOut(f);
            ComesHome(parted);
        }

        private void LetAProbeGoOnTheWayOut(ForgedFlight f)
        {
            // A decoupler lets the ships go: an undock may leave a station.
            foreach (BranchPoint b in f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Undock))
            {
                b.Type = BranchPointType.JointBreak;
                b.SplitCause = "DECOUPLE";
            }
            f.PutInStore();
            OrbitSegment coast = f.Committed.SelectMany(r => r.OrbitSegments).Where(s => s.bodyName == "Sun").OrderBy(s => s.startUT).First();
            ProbeLetGo.Add(world, f, 0.5 * (coast.startUT + coast.endUT), 0.0, ProbeLetGo.Faster(100.0), 2e6);
        }

        private void ComesHome(int parted)
        {
            LoopFlight loop = LoopFlight.FromStore(world, "parts").Loop();
            Assert.True(loop.Refusal == null, loop.Refusal);
            AuditResult audit = RuleAudit.Run(loop, 2);
            Assert.True(loop.Unit.DrawsEachLaunch, "not timed as a tour");
            Assert.Equal(parted, loop.Unit.Parted.Count);
            Assert.True(audit.WorstEdgeFraction < 0.001 && audit.WorstJump < 10.0, audit.Table());
        }
    }
}
