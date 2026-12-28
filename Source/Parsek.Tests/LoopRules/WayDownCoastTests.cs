using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Display;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    // The way down after a wait that ends beside the recorded place (WayDownCoast): it begins where the ship is, and comes
    // down on the recorded ground.
    [Collection("Sequential")]
    public class WayDownCoastTests : IDisposable
    {
        private const double Wait = 5000.0, BurnEnd = 5020.0, AirUT = 5400.0, GroundUT = 5700.0;
        private static readonly BodyRotation Kerbin = StationMeetingPointTests.Kerbin;
        private static readonly double Air = Kerbin.Radius + 70e3;
        private readonly List<string> log = new List<string>();

        public WayDownCoastTests()
        {
            LoopFlight.ResetProduct();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ flown loops and routes

        // catches: a ship that steps onto its way down as its wait ends (2,283 m, 606 m, 433 m), one that is off its orbit all
        // through the wait, a wait whose clock stands a rounding step before the way down (the last flight's second launch), a
        // landing moved by the aimed coast, and a map whose line of the burn is still pinned to the orbit before the wait (up to
        // 63 km beside the ship).
        [Theory]
        [InlineData("kerbin-ground-orbit-stretched-station-landing", false)]
        [InlineData("kerbin-ground-minmus-station-base", true)]
        [InlineData("kerbin-ground-minmus-station-base-station-home", false)]
        [InlineData("kerbin-station-minmus-station-ground-and-back", false)]
        public void ItGoesDownFromWhereItIs_OntoItsRecordedGround(string name, bool route)
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = ForgedFlights.Play(world, name, route);
                MissionRelaunchSchedule schedule = f.Unit.RelaunchSchedule;
                IWayDown way = Assert.Single(schedule.WaysDown);
                var probe = new ReplayProbe(f);
                int aimed = 0;
                foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 3))
                {
                    double end = LiveAt(f.Unit, way.WaitUT + 1e-3, launch);
                    double landed = LiveAt(f.Unit, way.EndUT + 1.0, launch);
                    Vector3d At(double live) => Shown(world, probe, live, way.WaitUT);
                    Vector3d before = At(end - 0.01) - At(end - 0.02), after = At(end + 0.02) - At(end + 0.01);
                    Assert.True((At(end + 0.01) - At(end - 0.01) - before - after).magnitude < 1.0, name + ": it steps as its wait ends");
                    Vector3d ground = At(landed);

                    // The map's head on each leg of the burn between the wait and the coast. The line ends some seconds before the
                    // coast and is laid on it read back to there, so it may be 14 m/s of aiming times that beside the ship.
                    foreach (int i in f.Unit.MemberIndices)
                        foreach (GhostTrajectoryPolylineRenderer.LegPolyline leg in GhostTrajectoryPolylineRenderer.BuildLegsForRecording(
                                     probe.DrawnOnTheMap(i, end + 5.0)).Where(l => l.endUT > way.WaitUT && l.startUT < way.WaitUT + 20.0))
                            foreach (double ut in leg.recordedUTs.Take(leg.PointCount - 1).Where(ut => ut > way.WaitUT))
                            {
                                double live = LiveAt(f.Unit, ut + 0.01, launch);
                                ProbeGhost ship = probe.Flight(live).SingleOrDefault(g => g.Member == i);
                                if (ship.Body == null)
                                    continue;
                                double off = (MapHead(world, f, probe, i, leg, ut + 0.01, live) - ship.Pos).magnitude;
                                Assert.True(off < 50.0, string.Format(CultureInfo.InvariantCulture,
                                    "{0}: launch {1}, the map's line is {2:F0} m beside the ship at {3:F2}", name, launch.Cycle, off, ut));
                                aimed++;
                            }

                    // Launches and times are those of the recorded way down, and so is the place from the coast's end on.
                    IReadOnlyList<IWayDown> ways = schedule.WaysDown;
                    schedule.WaysDown = new IWayDown[0];
                    Assert.Equal(end, LiveAt(f.Unit, way.WaitUT + 1e-3, launch));
                    Assert.True((At(landed) - ground).magnitude < 0.01, name + ": the coast moves what follows it");
                    schedule.WaysDown = ways;
                }
                Assert.True(aimed >= 10, name + ": only " + aimed + " places of the burn on the map");
                Assert.Contains(log, l => l.Contains("[MissionPeriodicity]") && l.Contains("way down after the wait: rec=" + way.RecordingId)
                    && l.Contains("taken up by the coast"));
            }
        }

        // The ship at a live time, round the body it waits at: the member that is nearest the wait's recorded instant.
        private static Vector3d Shown(LoopWorld world, ReplayProbe probe, double live, double waitUT)
        {
            ProbeGhost g = probe.Flight(live).Where(x => x.Placed).OrderBy(x => Math.Abs(x.ReplayUT - waitUT)).First();
            return g.Pos - world.BodyPos(g.Body, live);
        }

        private static Vector3d MapHead(LoopWorld world, LoopFlight f, ReplayProbe probe, int i,
            GhostTrajectoryPolylineRenderer.LegPolyline leg, double ut, double live)
        {
            Recording drawn = probe.DrawnOnTheMap(i, live);
            world.StandAt(live, leg.bodyName);
            LoopTurnBack turnBack = GhostPlaybackLogic.ResolveSampleLoopTurnBack(i, live, ut, f.Committed, f.Units, new LoopTurnBackBodiesCache());
            Orbit before = null, after = null;
            return GhostTrajectoryPolylineRenderer.ComputeLegHead(drawn, leg, 0, world[leg.bodyName], ut, double.NaN, double.NaN, 1,
                ref before, ref after, GhostPlaybackLogic.MapBodyFixedShiftSeconds(turnBack, leg.bodyName), turnBack)
                .BodyRelative.xzy + world.BodyPos(leg.bodyName, live);
        }

        private static double LiveAt(GhostPlaybackLogic.LoopUnit unit, double ut, LaunchTable.Launch launch)
        {
            double lo = launch.UT, hi = launch.EndUT - 1e-3;
            for (int k = 0; k < 60; k++)
            {
                double mid = 0.5 * (lo + hi);
                if (!GhostPlaybackLogic.TryComputeUnitLoopUT(unit, mid, out double head, out _) || head < ut)
                    lo = mid;
                else
                    hi = mid;
            }
            return hi;
        }

        // ------------------------------------------------------------------ one way down

        private static readonly TwoBodyOrbit Last = Orbit(100e3, 0.0, 0.5);
        private static readonly TwoBodyOrbit Down = Orbit(100e3, -60.0, 0.5);

        // Over the x axis at the wait's end, so much faster than round and so tilted.
        private static TwoBodyOrbit Orbit(double altitude, double faster, double tiltDeg)
        {
            double r = Kerbin.Radius + altitude, v = Math.Sqrt(Kerbin.GravParameter / r) + faster, tilt = tiltDeg * Math.PI / 180.0;
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(r, 0, 0), new Vector3d(0, v * Math.Cos(tilt), v * Math.Sin(tilt)),
                Kerbin.GravParameter, Wait, out TwoBodyOrbit orbit));
            return orbit;
        }

        private static TrajectoryPoint Sample(double ut)
        {
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(Down.GetPositionAtUT(ut), Kerbin, ut,
                out double lat, out double lon, out double alt));
            return new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = "Kerbin" };
        }

        private static Vector3d PlaceOf(TrajectoryPoint p) => TrajectoryMath.BoundaryFrame.BodyFixedCartesian(
            p.latitude, p.longitude + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(Kerbin, p.ut), p.altitude, Kerbin.Radius);

        // An orbit up to the wait, a burn of 20 s in samples, a coast (an orbit or samples) to the air, samples to the ground.
        private static Recording Ship(bool coasts, SegmentEnvironment way = SegmentEnvironment.ExoBallistic, bool beside = false)
        {
            var rec = new Recording { RecordingId = "ship", VesselPersistentId = 7 };
            void Section(double from, double to, SegmentEnvironment environment, OrbitSegment? orbit = null)
            {
                var section = new TrackSection
                {
                    startUT = from, endUT = to, environment = environment, frames = new List<TrajectoryPoint>(),
                    referenceFrame = orbit.HasValue ? ReferenceFrame.OrbitalCheckpoint : ReferenceFrame.Absolute,
                };
                if (orbit.HasValue)
                {
                    rec.OrbitSegments.Add(orbit.Value);
                    section.checkpoints = new List<OrbitSegment> { orbit.Value };
                }
                else
                    for (double ut = from; ut <= to; ut += 10.0)
                        section.frames.Add(Sample(ut));
                rec.Points.AddRange(section.frames);
                rec.TrackSections.Add(section);
            }
            Section(1000.0, Wait, SegmentEnvironment.ExoBallistic, BallisticExtrapolator.CreateSegmentStoredFrame(Last, "Kerbin", 1000.0, Wait));
            Section(Wait, BurnEnd, SegmentEnvironment.ExoPropulsive);
            Section(BurnEnd, AirUT, way, coasts
                ? BallisticExtrapolator.CreateSegmentStoredFrame(Down, "Kerbin", BurnEnd, AirUT) : (OrbitSegment?)null);
            Section(AirUT, GroundUT, SegmentEnvironment.Atmospheric);
            if (beside)
                rec.TrackSections.Add(new TrackSection { referenceFrame = ReferenceFrame.Relative, startUT = BurnEnd + 5.0, endUT = AirUT });
            rec.ExplicitStartUT = 1000.0;
            rec.ExplicitEndUT = GroundUT;
            return rec;
        }

        private static WayDownCoast Build(Recording rec, out string reason, List<BranchPoint> splits = null)
            => WayDownCoast.TryBuild(Wait, 7, Kerbin, Air, new[] { rec }, splits, null, out reason);

        // How long the ship waits, and how far its path turns with it, for `gap` metres beside the recorded place: it goes round
        // whole laps and that much further.
        private static double WaitFor(double gap)
        {
            Last.GetStateAtUT(Wait, out Vector3d p, out Vector3d v);
            return 2.0 * Math.PI * p.magnitude / v.magnitude + gap / v.magnitude;
        }

        // catches: a burn after the wait bent to meet its coast, a step at either end of the coast, and a way down through the
        // air or onto the ground that is not the recorded one. The recording itself is never written on.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheBurnMovesAlong_TheCoastTakesTheStepUp_AndTheAirIsAsRecorded(bool coasts)
        {
            Recording rec = Ship(coasts);
            string was = string.Join(";", rec.Points.Select(PlaceOf));
            WayDownCoast way = Build(rec, out string reason);
            Assert.True(way != null, reason);
            const double Gap = 3000.0;
            double wait = WaitFor(Gap);
            IAimedLaunch launch = way.ForLaunch(100.0, wait, 0.0, null);
            Assert.NotNull(launch);
            Assert.Same(launch, way.ForLaunch(100.0, wait, 0.0, null));
            IPlaybackTrajectory now = launch.AimedTrajectory(rec, 100.0);

            Vector3d ship = Last.GetPositionAtUT(Wait + wait);
            Assert.InRange((ship - Last.GetPositionAtUT(Wait)).magnitude, Gap - 5.0, Gap + 5.0);
            Assert.True((PlaceOf(now.Points[0]) - ship).magnitude < 0.01, "it does not begin where the ship is");
            Assert.Equal(rec.Points.Count, now.Points.Count);
            var steps = new List<double>();
            for (int i = 0; i < rec.Points.Count; i++)
            {
                double off = (PlaceOf(now.Points[i]) - PlaceOf(rec.Points[i])).magnitude;
                Assert.Equal(rec.Points[i].ut, now.Points[i].ut);
                if (rec.Points[i].ut >= way.EndUT)
                    Assert.Equal(PlaceOf(rec.Points[i]).ToString(), PlaceOf(now.Points[i]).ToString());
                else
                    steps.Add(off);
            }
            if (coasts)
            {
                Assert.All(steps, off => Assert.InRange(off, Gap - 60.0, Gap + 60.0));
                OrbitSegment coast = now.OrbitSegments.Single(s => s.startUT == BurnEnd);
                Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(coast, Kerbin.GravParameter, out TwoBodyOrbit aimed));
                Assert.True((aimed.GetPositionAtUT(AirUT) - Down.GetPositionAtUT(AirUT)).magnitude < 1.0, "it leaves its coast beside the air");
                TrajectoryPoint burnt = now.Points.Last(p => p.ut == BurnEnd);
                Assert.True((aimed.GetPositionAtUT(BurnEnd) - PlaceOf(burnt)).magnitude < 1.0, "it steps onto its coast");
            }
            else
            {
                // Seen every 10 s it is never faster than the limit, and less and less beside its path.
                Assert.All(steps.Zip(steps.Skip(1), (a, b) => a - b), d => Assert.InRange(d, -200.0, 1000.0));
                Assert.True(steps.Last() < 100.0, "it steps onto its recorded path");
            }
            Assert.Equal(was, string.Join(";", rec.Points.Select(PlaceOf)));
            Assert.Contains(log, l => l.Contains("way down after the wait: rec=ship") && l.Contains(coasts ? "taken up by the coast" : "spread over the samples"));
        }

        // What aims a launch that waits and then begins its way down 3 km beside the recorded one, after `first`.
        internal static IAimedLaunch WayDownAfter(IAimedLaunch first)
            => Build(Ship(coasts: true), out _).ForLaunch(7.0, WaitFor(3000.0), 0.0, first);

        // catches: a friend shown the burn of the way down, or the samples it is spread over, anywhere but where its owner sees
        // them, and one told to move what stays: the wait, the coast, the air, another vessel.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WhatIsTold_IsWhereTheOwnGameDrawsIt(bool coasts)
        {
            Recording rec = Ship(coasts);
            WayDownCoast way = Build(rec, out _);
            IAimedLaunch launch = way.ForLaunch(100.0, WaitFor(3000.0), 0.0, null);
            IPlaybackTrajectory shown = launch.AimedTrajectory(rec, 100.0);
            int told = 0;
            for (int i = 0; i < rec.Points.Count; i++)
            {
                double ut = rec.Points[i].ut;
                Vector3d place = PlaceOf(rec.Points[i]);
                if (WayDownCoast.TryTellMove(launch, "ship", ut, out OrbitSegment now, out OrbitSegment then, out bool isSpread))
                {
                    Assert.Equal(!coasts, isSpread);
                    told++;
                    if (isSpread)
                        continue;
                    Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(now, Kerbin.GravParameter, out TwoBodyOrbit nowOrbit));
                    Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(then, Kerbin.GravParameter, out TwoBodyOrbit thenOrbit));
                    place += nowOrbit.GetPositionAtUT(ut) - thenOrbit.GetPositionAtUT(ut);
                }
                else if (coasts && ut == BurnEnd)
                {
                    // The coast begins there, and the orbits of the launch have it.
                    OrbitSegment coast = shown.OrbitSegments.Single(s => s.startUT == BurnEnd);
                    Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(coast, Kerbin.GravParameter, out TwoBodyOrbit aimed));
                    place = aimed.GetPositionAtUT(ut);
                }
                Assert.True((place - PlaceOf(shown.Points[i])).magnitude < 0.05, "at " + ut.ToString("F0", CultureInfo.InvariantCulture));
            }
            Assert.True(told >= 2, "only " + told + " samples told to move");
            bool Moves(IAimedLaunch aim, string id, double ut) => WayDownCoast.TryTellMove(aim, id, ut, out _, out _, out _);
            Assert.True(Moves(launch, "ship", Wait));
            Assert.False(Moves(launch, "ship", Wait - 1.0));
            Assert.False(Moves(launch, "ship", AirUT + 1.0));
            Assert.Equal(!coasts, Moves(launch, "ship", BurnEnd + 1.0));
            Assert.False(Moves(launch, "stage", Wait));
            Assert.False(Moves(launch, null, Wait));
            Assert.False(Moves(null, "ship", Wait));
        }

        // catches: the way down flown another way for a step nobody sees, one hidden that no wait leaves, one that costs more
        // than the limit, and a flight already turned into its station's orbit.
        [Fact]
        public void AStepItCannotOrNeedNotTakeUp_IsFlownAsRecorded()
        {
            WayDownCoast way = Build(Ship(coasts: true), out _);
            Assert.Null(way.ForLaunch(1.0, WaitFor(0.5), 0.0, null));
            Assert.Null(way.ForLaunch(2.0, WaitFor(30e3), 0.0, null));
            Assert.Null(way.ForLaunch(3.0, 0.0, 0.0, null));
            Assert.Null(way.ForLaunch(4.0, WaitFor(3000.0), double.NaN, null));
            WayDownCoast samples = Build(Ship(coasts: false), out _);
            Assert.NotNull(samples.ForLaunch(5.0, WaitFor(3000.0), 0.0, null));
            var tilted = new Tilted();
            Assert.Same(tilted, way.ForLaunch(6.0, WaitFor(3000.0), 0.0, tilted));
            Assert.Contains(log, l => l.Contains("way down after the wait: rec=ship") && l.Contains("flown as recorded"));
        }

        // catches: a ship moved while another vessel is drawn by its recorded place, and a way down that is all burn or all air.
        [Fact]
        public void AWayDownWithNothingToTakeItUp_IsNone()
        {
            Assert.Null(Build(Ship(coasts: true, beside: true), out string reason));
            Assert.Contains("no coast", reason);
            Assert.Null(Build(Ship(coasts: false, way: SegmentEnvironment.Approach), out _));
            var parts = new List<BranchPoint> { new BranchPoint { Id = "b", UT = Wait + 10.0, ParentRecordingIds = new List<string> { "ship" } } };
            Assert.Null(Build(Ship(coasts: true), out _, parts));
            Assert.Null(WayDownCoast.TryBuild(Wait, 8, Kerbin, Air, new[] { Ship(coasts: true) }, null, null, out _));
        }

        // catches: a short coast between two burns left at its recorded place while the ship around it is carried along, which
        // makes two steps of the one at the wait's end.
        [Fact]
        public void AShortCoastBetweenTwoBurns_IsFlownAsRecorded()
        {
            Recording rec = Ship(coasts: true);
            Assert.NotNull(Build(rec, out _));
            OrbitSegment coast = rec.OrbitSegments[1];
            OrbitSegment first = BallisticExtrapolator.CreateSegmentStoredFrame(
                Orbit(100e3, -30.0, 0.5), "Kerbin", BurnEnd, BurnEnd + 20.0);
            coast.startUT = BurnEnd + 30.0;
            rec.OrbitSegments[1] = first;
            rec.OrbitSegments.Add(coast);
            Assert.Null(Build(rec, out string reason));
            Assert.Contains("two burns", reason);
        }

        // catches: a dropped stage that waits with the ship carried from where the ship's way down begins, up to 14 km beside it,
        // and the Space Center, which draws the recorded path, doing the same.
        [Fact]
        public void OnlyTheShipIsCarriedFromWhereItsWayDownBegins()
        {
            double wait = WaitFor(3000.0);
            IAimedLaunch launch = Build(Ship(coasts: true), out _).ForLaunch(100.0, wait, 0.0, null);
            Assert.Null(launch.OrbitLeftOn("stage", Wait));
            Assert.Null(launch.OrbitLeftOn("ship", Wait + 1.0));
            OrbitSegment left = launch.OrbitLeftOn("ship", Wait).Value;
            OrbitSegment round = BallisticExtrapolator.CreateSegmentStoredFrame(Last, "Kerbin", Wait, Wait + wait);
            var insert = new LoopInsert { AtUT = Wait, Seconds = wait, LapSeconds = wait, Holds = true, Circling = true, Orbit = round };
            var ship = new LoopCircling(insert, 100.0, null, left);
            var turn = default(GhostPlaybackLogic.TailPlanetTurn);
            Vector3d Drawn(TwoBodyOrbit orbit, double ut) => orbit.GetPositionAtUT(ut).xzy;
            Assert.True(GhostPlaybackLogic.TryCreateCirclingCarry(ship, Kerbin.GravParameter, turn, out LoopCirclingCarry carry));
            Assert.True(GhostPlaybackLogic.TryCreateCirclingCarry(ship, Kerbin.GravParameter, turn, out LoopCirclingCarry space, drawsTheRecording: true));
            Vector3d now = Drawn(Last, Wait + 100.0);
            Assert.True((carry.Place(Vector3d.zero, Drawn(Last, Wait + wait)) - now).magnitude < 1.0);
            Assert.True((space.Place(Vector3d.zero, Drawn(Last, Wait)) - now).magnitude < 1.0);
        }

        private sealed class Tilted : IAimedLaunch
        {
            public bool TryGetAimedSegments(string recordingId, List<OrbitSegment> recorded, double offsetSeconds,
                out List<OrbitSegment> segmentsNow, out List<OrbitSegment> coastsNow)
            {
                segmentsNow = coastsNow = null;
                return false;
            }

            public IPlaybackTrajectory AimedTrajectory(IPlaybackTrajectory recorded, double offsetSeconds) => recorded;
            public Recording DrawnRecording(Recording recorded, double offsetSeconds) => recorded;
            public TrajectoryMath.AxisTurn? TiltAt(string bodyName) => TrajectoryMath.AxisTurn.About(new Vector3d(1, 0, 0), 1.0);
            public OrbitSegment? OrbitLeftOn(string recordingId, double waitUT) => null;
        }
    }
}
