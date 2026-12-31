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

        // catches: a probe that has its own orbit on record only from its first burn on and leaves with the speed after that burn at once. The
        // samples of its first seconds say how it left.
        [Fact]
        public void ABurnBeforeItsFirstOrbit_IsNotMadeAsItLeaves()
        {
            ForgedFlight made = ProbesToJool.LetGoLate(world, 213e6, 100.0);
            Recording probe = made.Committed.First(r => r.VesselName == "Probe");
            OrbitSegment first = probe.OrbitSegments[0];
            var rotations = (IStationGeometrySource)world.Bodies;
            TrajectoryMath.BoundaryFrame.BodyRotation sun = rotations.BodyRotationOf("Sun").Value;
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(first, sun.GravParameter, out TwoBodyOrbit way));
            // The probe is two metres outside and moves away at half a metre a second.
            TrackSection Sampled(double aside, double faster)
            {
                var frames = new List<TrajectoryPoint>();
                for (double ut = first.startUT; ut <= first.endUT; ut += 0.5)
                {
                    way.GetStateAtUT(ut, out Vector3d p, out _);
                    Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(p + p.normalized * (aside + faster * (ut - first.startUT)), sun, ut, out double lat, out double lon, out double alt));
                    frames.Add(new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = "Sun", rotation = UnityEngine.Quaternion.identity });
                }
                return new TrackSection { referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoBallistic, startUT = first.startUT, endUT = first.endUT,
                    frames = frames, checkpoints = new List<OrbitSegment>() };
            }
            probe.OrbitSegments.RemoveAt(0);
            probe.TrackSections[0] = Sampled(2.0, 0.5);
            foreach (Recording carrier in made.Committed.Where(r => r.VesselName == "Carrier"))
                carrier.TrackSections.Add(Sampled(0.0, 0.0));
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
    }
}
