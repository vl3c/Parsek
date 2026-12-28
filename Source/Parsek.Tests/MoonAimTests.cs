using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Display;
using Parsek.Logistics;
using Parsek.Reaim;
using Parsek.Tests.Generators;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Loops to a moon on a tilted or stretched orbit: the ship is aimed at it on the way
    /// (<see cref="MoonBends"/>). Recorded flights and made-up round trips, launch by launch, in metres: the
    /// path holds together, the grounds keep their places, and the burn stays small.
    /// </summary>
    [Collection("Sequential")]
    public class MoonAimTests : MoonLoopTestBase
    {
        private MoonSystemBodies at;

        public MoonAimTests() => at = bodies;

        private Loop Fly(MoonFlight flight) => Fly(flight, flight.Build());

        private Loop Fly(MoonFlight flight, Recording ship, params Recording[] others)
        {
            var tree = new RecordingTree
                { Id = "t-" + flight.Id, TreeName = flight.Id, RootRecordingId = ship.RecordingId, ActiveRecordingId = ship.RecordingId };
            var committed = new List<Recording> { ship };
            committed.AddRange(others);
            foreach (Recording rec in committed)
            {
                rec.TreeId = tree.Id;
                tree.AddOrReplaceRecording(rec);
            }
            var loop = new Loop
            {
                Tree = tree, Committed = committed,
                Mission = new Mission("m", tree.Id, flight.Id) { LoopPlayback = true },
            };
            OneAtATime(loop.Mission);
            loop.Mission.LoopIntervalSeconds = ship.EndUT - ship.StartUT + 100.0;
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                loop.Mission, new List<RecordingTree> { tree }, committed, 30.0, at,
                TransitedBodyRotationMode.Loose, false, out loop.Unit), Why());
            GhostPlaybackLogic.LoopUnit unit = loop.Unit;
            loop.Units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
            return loop;
        }

        // The state a recorded orbit is drawn with on a launch: turned as its body's orbits are.
        private OrbitSegment Drawn(Loop loop, int member, OrbitSegment seg, double offset, LoopTurnBackBodiesCache cache)
        {
            var body = (CelestialBody)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(CelestialBody));
            body.bodyName = seg.bodyName;
            LoopTurnBack back = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                member, seg.startUT + offset, seg.startUT, loop.Committed, loop.Units, cache);
            return GhostPlaybackLogic.TurnMapTailSegment(loop.Committed[member], seg, offset, body, "test", back);
        }

        private void State(OrbitSegment seg, double ut, out Vector3d position, out Vector3d velocity)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                seg, at.GravParameter(seg.bodyName), out BallisticExtrapolator.TwoBodyOrbit orbit));
            orbit.GetStateAtUT(ut, out position, out velocity);
        }

        // Where a sample is drawn, from the body's centre, in the frame the orbits are in.
        private Vector3d Drawn(Loop loop, int member, TrajectoryPoint p, double offset, LoopTurnBackBodiesCache cache)
        {
            BodyFixedTurn shift = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                member, p.ut + offset, p.ut, loop.Committed, loop.Units, cache).BodyFixedShiftFor(p.bodyName);
            double spin = Tau / at.RotationPeriod(p.bodyName), lat = p.latitude * Math.PI / 180.0;
            double lon = p.longitude * Math.PI / 180.0 + spin * (p.ut + offset - shift.Seconds);
            return (at.Radius(p.bodyName) + p.altitude)
                * new Vector3d(Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat));
        }

        private static bool AtABurn(MoonTurn moon, double ut) => moon.Bends.All.Any(b => LoopPathTurn.IsAt(b.JointUT, ut));

        // Every launch: what is drawn between the bends is the recorded flight turned; at a burn the path goes
        // on where it was, and turns by no more than the burn; at the moon's edge the ship is where the
        // recording had it against the moon; the samples lie on the orbits; every ground touched is under the
        // flight as recorded.
        private void AssertEveryLaunchHoldsTogether(Loop loop, int count, double burnLimit)
        {
            if (loop.Schedule?.LadderGrid is MoonMeeting meeting)
            {
                Assert.True(meeting.MeetsGroundsAlone && meeting.Moon.Bends != null, Why());
                AssertPlayedWhole(loop, count);
                return;
            }
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => at.RotationPeriod(b.bodyName);
            MoonTurn moon = loop.Moon;
            Assert.True(moon?.Bends != null, Why());
            var cache = new LoopTurnBackBodiesCache();
            int burns = 0, edges = 0, moved = 0, grounds = 0;
            for (long cycle = 0; cycle < count; cycle++)
            {
                Assert.True(loop.Schedule.TryGetLadderLaunch(cycle, out LadderLaunch launch));
                double offset = launch.LaunchUT - loop.Unit.SpanStartUT, live = launch.LaunchUT + 10.0;
                var trajectories = new List<IPlaybackTrajectory>(loop.Committed);
                Assert.True(GhostPlaybackLogic.SubstituteAimedLaunch(loop.Unit, live, trajectories) > 0);
                for (int m = 0; m < loop.Committed.Count; m++)
                {
                    Recording rec = loop.Committed[m];
                    IPlaybackTrajectory drawn = trajectories[m];
                    List<OrbitSegment> onMap = drawn.OrbitSegments;
                    // The map draws the same list. A dropped stage has no line there.
                    if (loop.Unit.MemberIndices.Contains(m))
                    {
                        Assert.Same(onMap, GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                            m, rec.RecordingId, rec.OrbitSegments, live, loop.Units, out long window));
                        Assert.Equal(ReferenceEquals(drawn, rec) ? -1 : cycle, window);
                    }
                    if (ReferenceEquals(drawn, rec))
                        continue;
                    Assert.Equal(rec.Points.Count, drawn.Points.Count);
                    Assert.Equal(rec.TrackSections.Count, drawn.TrackSections.Count);
                    Assert.True(moon.TryGetAimedSegments(rec.RecordingId, rec.OrbitSegments, new MoonLaunch(offset), out _, out List<OrbitSegment> coasts));
                    string planet = coasts[0].bodyName;
                    List<OrbitSegment> turned = onMap.Select(s => Drawn(loop, m, s, offset, cache)).ToList();
                    List<OrbitSegment> atPlanet = onMap.Where(o => o.bodyName == planet).ToList();
                    for (int s = 1; s < atPlanet.Count; s++)
                        Assert.True(atPlanet[s].startUT >= atPlanet[s - 1].endUT);
                    foreach (MoonBend bend in moon.Bends.All)
                    {
                        if (bend.Ship != rec.VesselPersistentId || !coasts.Any(c => c.startUT == bend.StartUT))
                            continue;
                        // The burn, where the recorded path is left or met again.
                        int joint = onMap.FindIndex(o => bend.Arrives ? o.startUT == bend.JointUT : o.endUT == bend.JointUT);
                        if (joint >= 0)
                        {
                            int recordedAt = rec.OrbitSegments.FindIndex(
                                o => o.startUT <= bend.JointUT && o.endUT >= bend.JointUT && o.bodyName == planet);
                            State(turned[joint], bend.JointUT, out Vector3d a, out Vector3d va);
                            State(Drawn(loop, m, rec.OrbitSegments[recordedAt], offset, cache), bend.JointUT,
                                out Vector3d b, out Vector3d vb);
                            Assert.InRange((a - b).magnitude, 0.0, 5.0);
                            Assert.InRange((va - vb).magnitude, 0.0, burnLimit);
                            burns++;
                        }
                        // The moon's edge.
                        int coast = onMap.FindIndex(o => bend.Arrives ? o.endUT == bend.CrossingUT : o.startUT == bend.CrossingUT);
                        int beside = coast + (bend.Arrives ? 1 : -1);
                        if (coast < 0 || beside < 0 || beside >= onMap.Count)
                            continue;
                        Assert.NotEqual(planet, onMap[beside].bodyName);
                        StationLiveOrbit orbit = at.ReadBodyOrbit(onMap[beside].bodyName);
                        Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                            orbit.Elements, orbit.BodyGravParameter, out BallisticExtrapolator.TwoBodyOrbit moonPath));
                        State(turned[coast], bend.CrossingUT, out Vector3d fromPlanet, out _);
                        State(turned[beside], bend.CrossingUT, out Vector3d fromMoon, out _);
                        double gap = (moonPath.GetPositionAtUT(bend.CrossingUT + offset) + fromMoon - fromPlanet).magnitude;
                        Assert.True(gap <= 200.0, "launch " + cycle + ": " + gap.ToString("R") + " m apart at the edge");
                        edges++;
                    }
                    for (int i = 0; i < rec.Points.Count; i++)
                    {
                        TrajectoryPoint p = drawn.Points[i];
                        // The samples in the hole at the moon's end of a coast are on it too. At its other end, the burn, a
                        // sample stays where it was recorded: the path goes through there (the burn above).
                        int near = coasts.FindIndex(c => p.bodyName == c.bodyName
                            && (AtABurn(moon, c.startUT) ? p.ut > c.startUT + LoopPathTurn.JustBeforeSeconds : p.ut >= c.startUT - TrajectoryMath.EdgeHoleSeconds)
                            && (AtABurn(moon, c.endUT) ? p.ut < c.endUT - LoopPathTurn.JustBeforeSeconds : p.ut <= c.endUT + TrajectoryMath.EdgeHoleSeconds));
                        bool onCoast = near >= 0;
                        if (!onCoast)
                            Assert.True(rec.Points[i].latitude == p.latitude && rec.Points[i].longitude == p.longitude && rec.Points[i].altitude == p.altitude);
                        else
                        {
                            OrbitSegment coast = turned[onMap.FindIndex(o => o.bodyName == p.bodyName
                                && p.ut >= o.startUT - TrajectoryMath.EdgeHoleSeconds && p.ut <= o.endUT + TrajectoryMath.EdgeHoleSeconds)];
                            State(coast, p.ut, out Vector3d want, out _);
                            Assert.InRange((Drawn(loop, m, p, offset, cache) - want).magnitude, 0.0, 20.0);
                            moved++;
                        }
                    }
                    foreach (TrackSection section in rec.TrackSections.Where(t => t.environment == SegmentEnvironment.SurfaceStationary
                        || t.environment == SegmentEnvironment.SurfaceMobile || t.environment == SegmentEnvironment.Atmospheric))
                        foreach (TrajectoryPoint p in section.frames)
                        {
                            double spin = Tau / at.RotationPeriod(p.bodyName), lat = p.latitude * Math.PI / 180.0;
                            double lon = p.longitude * Math.PI / 180.0 + spin * (p.ut + offset);
                            Vector3d spot = (at.Radius(p.bodyName) + p.altitude)
                                * new Vector3d(Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat));
                            Assert.InRange((Drawn(loop, m, p, offset, cache) - spot).magnitude, 0.0, 1.0);
                            grounds++;
                        }
                }
            }
            Assert.True(burns >= count && edges >= count, burns + " " + edges + " " + moved + " " + grounds + " " + Why());
        }

        // The bodies of this test as the game's own, to play a flight on the live clock.
        private LoopWorld World()
        {
            LoopWorldBody[] rows = LoopWorld.StockTable().Where(r => at[r.Name] != null || r.Parent == null).ToArray();
            return LoopWorld.From(rows.Where(r => r.Parent == null).Concat(at.Names.Where(n => at[n].Parent != null).Select(n =>
            {
                MoonSystemBodies.Body b = at[n];
                return new LoopWorldBody
                {
                    Name = n, Parent = b.Parent, Sma = b.Sma, Ecc = b.Ecc, IncDeg = b.Inc, LanDeg = b.Lan, ArgPeDeg = b.ArgPe,
                    MeanAnomalyAtEpoch = b.MeanAnomaly, Radius = b.Radius, Mu = b.GravParameter, RotationPeriod = b.RotationPeriod,
                    Soi = b.SoiRadius, TidallyLocked = b.Locked,
                };
            })).ToArray());
        }

        // The same for a flight that waits on its way for the ground of its moon (MissionLoopUnitBuilder.TwoGrounds): its launches
        // stand on no even grid, so they are played on the live clock. No step in the path that was not recorded, every ground
        // touched where it was, and every dropped stage beside the ship, whose path it was given, as long as both fly.
        private void AssertPlayedWhole(Loop loop, int count, double[] alsoAtUT = null)
        {
            using (LoopWorld world = World())
            {
                var flight = new LoopFlight
                {
                    World = world, Name = loop.Tree.TreeName, Tree = loop.Tree, Trees = new List<RecordingTree> { loop.Tree },
                    Committed = loop.Committed, Mission = loop.Mission, Unit = loop.Unit, Units = loop.Units, NowUT = loop.Unit.SpanEndUT,
                };
                RuleAudit.Film film = RuleAudit.Play(flight, count);
                AuditResult audit = film.Result;
                Assert.True(audit.Launches.Count == count && audit.WorstJump < 200.0 && audit.WorstEdgeFraction < 0.001, audit.Table() + Why());
                Assert.True(audit.Launches.All(l => l.Missing.Count == 0 && l.Unplaced.Count == 0), audit.Table());

                // Asked while it stands there: these made-up flights are on the ground the instant their last orbit ends.
                int[] cycles = audit.Launches.Select(l => (int)l.Cycle).ToArray();
                foreach (int m in loop.Unit.MemberIndices)
                    foreach (TrackSection stay in loop.Committed[m].TrackSections.Where(t => t.environment == SegmentEnvironment.SurfaceStationary))
                        foreach (int cycle in cycles)
                        {
                            TrajectoryPoint p = stay.frames[0];
                            Assert.True(film.When(cycle, 0.5 * (stay.startUT + stay.endUT), out double live, out _), "launch " + cycle + " never stands at " + p.bodyName);
                            Assert.True(film.Where(cycle, live, out ProbeGhost ship), ship.Reason);
                            Assert.InRange((ship.Pos - world.SurfacePos(p.bodyName, p.latitude, p.longitude, p.altitude, live)).magnitude, 0.0, 5.0);
                        }

                alsoAtUT = alsoAtUT ?? new double[0];
                var probe = new ReplayProbe(flight);
                int beside = 0;
                foreach (int s in Enumerable.Range(0, loop.Committed.Count).Where(i => loop.Committed[i].IsDebris))
                    foreach (int cycle in cycles)
                        for (int i = 1; i < 20 + alsoAtUT.Length; i++)
                        {
                            Recording stage = loop.Committed[s];
                            double ut = i < 20 ? stage.StartUT + i / 20.0 * (stage.EndUT - stage.StartUT) : alsoAtUT[i - 20];
                            if (!film.When(cycle, ut, out double live, out _))
                                continue;
                            var shown = new List<ProbeGhost>();
                            probe.DroppedStage(s, live, shown);
                            ProbeGhost dropped = Assert.Single(shown);
                            Assert.True(film.Where(cycle, live, out ProbeGhost ship) && dropped.Placed, dropped.Reason);
                            double apart = (dropped.Pos - ship.Pos).magnitude;
                            Assert.True(apart < 20.0, stage.RecordingId + " launch " + cycle + " at " + ut.ToString("R") + ": " + apart.ToString("R") + " m\n" + Why());
                            beside++;
                        }
                Assert.True(beside >= 10 * count * loop.Committed.Count(r => r.IsDebris), beside.ToString());
            }
        }

        // The five recorded flights to moons that no turn alone brings back to their places.
        [Theory]
        [InlineData("minmus-orbit-recorded", 33.0)]
        [InlineData("gilly-orbit-recorded", 210.0)]
        [InlineData("bop-orbit-recorded", 230.0)]
        [InlineData("pol-orbit-recorded", 105.0)]
        [InlineData("ike-orbit-recorded", 50.0)]
        public void ARecordedFlight_IsAimedAtItsMoonOnEveryLaunch(string fixture, double burnLimit)
        {
            Loop loop = Load(fixture, null, OneAtATime);
            AssertEveryLaunchHoldsTogether(loop, 25, burnLimit);
        }

        // catches: a loop to Minmus still waiting 50 days for its place in the sky.
        [Fact]
        public void ALoopToMinmus_LeavesOnEveryStepItHasTimeFor()
        {
            Loop loop = Load("minmus-orbit-recorded");
            Assert.True(loop.Moon?.Bends != null, Why());
            double step = loop.Moon.PeriodSeconds, span = loop.Unit.SpanEndUT - loop.Unit.SpanStartUT;
            Assert.InRange(step, 21980.0, 22000.0);
            List<double> launches = Launches(loop, 200);
            for (int i = 1; i < launches.Count; i++)
                Assert.InRange(launches[i] - launches[i - 1], span, span + step + 1.0);
        }

        public static IEnumerable<object[]> RoundTrips()
        {
            foreach (string moon in new[] { "Minmus", "Gilly", "Bop", "Pol", "Ike",
                "Hale", "Ovok", "Eeloo", "Tekto", "Priax", "Thatmo", "Nissee" })
                foreach (bool fromGround in new[] { true, false })
                    foreach (bool lands in new[] { true, false })
                        yield return new object[] { moon, fromGround, lands };
        }

        [Theory]
        [MemberData(nameof(RoundTrips))]
        public void ARoundTrip_IsAimedBothWays(string moon, bool fromGround, bool lands)
        {
            at = MoonSystemBodies.WithOuterPlanets();
            Loop loop = Fly(new MoonFlight(at, moon) { FromGround = fromGround, Lands = lands, ComesBack = true, LandsHome = fromGround });
            AssertEveryLaunchHoldsTogether(loop, 8, loop.Moon?.Bends?.Limit.BurnMetersPerSecond ?? 0.0);
        }

        // catches: a flight home with a big burn soon after the moon aimed on the few minutes before that burn alone, which cannot
        // turn it, so that it waits years for the moon to come back; the burn left out, moved or made twice.
        [Theory]
        [InlineData("Minmus", 1200.0, true)]
        [InlineData("Minmus", 1200.0, false)]
        [InlineData("Minmus", 6000.0, true)]
        [InlineData("Pol", 600.0, true)]
        public void ABurnSoonAfterTheMoon_Stays_AndTheCoastAfterItIsAimed(string moon, double after, bool lands)
        {
            var flight = new MoonFlight(at, moon) { Lands = lands, ComesBack = true, BurnsAfterSeconds = after };
            Loop loop = Fly(flight);
            Assert.True(loop.Moon?.Bends != null, Why());
            MoonBend home = Assert.Single(loop.Moon.Bends.All, b => !b.Arrives);
            Assert.True(home.Burn != null, Why());
            Assert.Equal(home.CrossingUT + after, home.Burn.UT, 6);
            Assert.InRange(home.Burn.Recorded.magnitude, loop.Moon.Bends.Limit.BurnMetersPerSecond, 1000.0);
            AssertEveryLaunchHoldsTogether(loop, 8, loop.Moon.Bends.Limit.BurnMetersPerSecond);

            List<double> launches = Launches(loop, 8);
            Assert.InRange((launches[7] - launches[0]) / 7.0, 0.0, 60 * 21600.0 + loop.Unit.SpanEndUT - loop.Unit.SpanStartUT);
            Recording ship = loop.Committed[0];
            foreach (double launchUT in launches)
            {
                Assert.True(loop.Moon.TryGetAimedSegments(
                    ship.RecordingId, ship.OrbitSegments, new MoonLaunch(launchUT - loop.Unit.SpanStartUT), out List<OrbitSegment> drawn, out _));
                int then = drawn.FindIndex(o => o.startUT == home.Burn.UT);
                Assert.True(then > 0 && drawn[then - 1].startUT == home.CrossingUT && drawn[then - 1].endUT == home.Burn.UT);
                State(drawn[then - 1], home.Burn.UT, out Vector3d a, out Vector3d before);
                State(drawn[then], home.Burn.UT, out Vector3d b, out Vector3d burned);
                Assert.InRange((a - b).magnitude, 0.0, 5.0);
                Assert.InRange((burned - before - home.Burn.Recorded).magnitude, 0.0, MoonBend.MaxEdgeStep * home.EdgeSpeed);
            }
        }

        // catches: a burn that needs no such care treated like one, which would change the launches of every flight home.
        [Fact]
        public void AFlightThatCanBeAimedFromTheEdge_KeepsNoBurnApart()
        {
            Loop loop = Fly(new MoonFlight(at, "Minmus") { Lands = false, ComesBack = true });
            Assert.All(loop.Moon.Bends.All, b => Assert.Null(b.Burn));
        }

        // A flight that begins at the moon, on its ground or in low orbit there.
        [Theory]
        [MemberData(nameof(RoundTrips))]
        public void TheWayBackAlone_IsAimed(string moon, bool toGround, bool fromGround)
        {
            at = MoonSystemBodies.WithOuterPlanets();
            var flight = new MoonFlight(at, moon) { Lands = fromGround, ComesBack = true, LandsHome = toGround };
            Recording ship = flight.Build();
            Loop loop = Fly(flight, MoonFlight.Part(ship, "back", 77u, flight.DownUT, ship.EndUT));
            AssertEveryLaunchHoldsTogether(loop, 8, loop.Moon?.Bends?.Limit.BurnMetersPerSecond ?? 0.0);
        }

        private static Recording Dropped(Recording stage)
        {
            stage.IsDebris = true;
            stage.LoopSyncParentIdx = 0;
            return stage;
        }

        // A stage dropped in low orbit stays there; one dropped halfway goes to the moon by itself. Both ships
        // leave the recorded path only after they have parted, so they part where they did.
        [Theory]
        [InlineData("Minmus")]
        [InlineData("Gilly")]
        [InlineData("Bop")]
        [InlineData("Ike")]
        public void AStageDroppedOnTheWay_IsAimedByItself(string moon)
        {
            var flight = new MoonFlight(at, moon) { SampledOnTheWay = false };
            Recording ship = flight.Build();
            double parting = 0.5 * (flight.LeaveUT + flight.EdgeUT);
            Loop loop = Fly(flight, ship,
                Dropped(MoonFlight.Part(ship, "tank", 11u, flight.LeaveUT - 500.0, flight.LeaveUT - 1.0)),
                Dropped(MoonFlight.Part(ship, "stage", 12u, parting, ship.EndUT - 3000.0)));
            AssertEveryLaunchHoldsTogether(loop, 8, loop.Moon?.Bends?.Limit.BurnMetersPerSecond ?? 0.0);
            MoonTurn moonTurn = loop.Moon ?? ((MoonMeeting)loop.Schedule.LadderGrid).Moon;
            Assert.Equal(new[] { 4242u, 12u }, moonTurn.Bends.All.Select(b => b.Ship).OrderByDescending(p => p));
            Assert.All(moonTurn.Bends.All, b => Assert.True(b.StartUT >= parting));
        }

        // How a stage is let go close to the edge of the moon's space, and where it goes from there.
        public enum LetGo { OnTheWayThere, OnTheWayThereAndEndsThere, OnTheWayHome, OnTheWayHomeAndEndsThere }

        // catches: the ship held to its recorded path by a stage it drops an hour or two before the moon's edge, or after it: too
        // near to be aimed from there on, so the loop left whole months of the moon apart and stepped at its edge. The stage goes
        // along on the new coast: beside the ship as recorded when they part and after, on every launch.
        [Theory]
        [InlineData("Minmus", LetGo.OnTheWayThere, false)]
        [InlineData("Minmus", LetGo.OnTheWayThere, true)]
        [InlineData("Minmus", LetGo.OnTheWayThereAndEndsThere, true)]
        [InlineData("Minmus", LetGo.OnTheWayHome, false)]
        [InlineData("Minmus", LetGo.OnTheWayHome, true)]
        [InlineData("Minmus", LetGo.OnTheWayHomeAndEndsThere, true)]
        [InlineData("Gilly", LetGo.OnTheWayThere, true)]
        public void AStageLetGoNearTheMoon_GoesAlongOnTheNewCoast(string moon, LetGo how, bool besideFirst)
        {
            var flight = new MoonFlight(at, moon) { Lands = false, ComesBack = true };
            Recording ship = flight.Build();
            OrbitSegment last = ship.OrbitSegments.Last(o => o.bodyName == moon);
            bool home = how >= LetGo.OnTheWayHome;
            double way = home ? ship.OrbitSegments.Last().endUT - last.endUT : flight.EdgeUT - flight.LeaveUT;
            double parting = home ? last.endUT + 0.01 * way : flight.EdgeUT - 0.01 * way;
            double end = how == LetGo.OnTheWayThereAndEndsThere || how == LetGo.OnTheWayHomeAndEndsThere ? parting + 0.005 * way
                : home ? ship.EndUT - 400.0 : last.endUT - 100.0;
            double ownOrbitUT = parting + (besideFirst ? 30.0 : 0.0);
            Recording stage = Dropped(MoonFlight.Part(ship, "stage", 12u, ownOrbitUT, end));
            stage.ParentAnchorRecordingId = ship.RecordingId;
            stage.TerminalStateValue = TerminalState.Orbiting;
            if (besideFirst)
                FlyBesideFirst(stage, ship, parting, ownOrbitUT, default, default);
            Loop loop = Fly(flight, ship, stage);
            Assert.True(loop.Moon?.Bends != null, Why());
            MoonBend rides = Assert.Single(loop.Moon.Bends.All, b => b.Carrier != null);
            Assert.Equal(12u, rides.Ship);
            Assert.Equal(4242u, rides.Carrier.Ship);
            Assert.InRange(parting, rides.Carrier.StartUT, rides.Carrier.EndUT);
            AssertPlayedWhole(loop, 6, besideFirst ? new[] { parting + 1.0, ownOrbitUT - 1.0, ownOrbitUT + 1.0 } : new[] { ownOrbitUT + 1.0 });
        }

        // catches: a stage that is put where the ship is, or left behind until its own orbit begins. It drifts off as recorded.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStageLetGoNearTheMoon_DriftsOffAsRecorded(bool there)
        {
            var flight = new MoonFlight(at, "Minmus") { Lands = false, ComesBack = true, SampledOnTheWay = false };
            Recording ship = flight.Build();
            double parting = there ? flight.EdgeUT - 4000.0 : ship.OrbitSegments.Last(o => o.bodyName == "Minmus").endUT + 4000.0;
            double ownOrbitUT = parting + 30.0, end = parting + 2000.0;
            Vector3d apart = new Vector3d(20.0, -10.0, 15.0), push = new Vector3d(0.4, 0.3, -0.5);
            Recording stage = Dropped(MoonFlight.Part(ship, "stage", 12u, ownOrbitUT, end));
            stage.ParentAnchorRecordingId = ship.RecordingId;
            OrbitSegment on = Assert.Single(stage.OrbitSegments);
            State(on, ownOrbitUT, out Vector3d position, out Vector3d velocity);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(position + apart + 30.0 * push, velocity + push,
                at.GravParameter("Kerbin"), ownOrbitUT, out BallisticExtrapolator.TwoBodyOrbit own));
            OrbitSegment drifts = BallisticExtrapolator.CreateSegmentStoredFrame(own, "Kerbin", ownOrbitUT, end);
            stage.OrbitSegments[0] = drifts;
            TrackSection coasts = Assert.Single(stage.TrackSections);
            coasts.checkpoints = new List<OrbitSegment> { drifts };
            stage.TrackSections[0] = coasts;
            FlyBesideFirst(stage, ship, parting, ownOrbitUT, apart, push);
            Loop loop = Fly(flight, ship, stage);
            Assert.True(loop.Moon?.Bends != null, Why());

            using (LoopWorld world = World())
            {
                var played = new LoopFlight
                {
                    World = world, Name = "drifts", Tree = loop.Tree, Trees = new List<RecordingTree> { loop.Tree },
                    Committed = loop.Committed, Mission = loop.Mission, Unit = loop.Unit, Units = loop.Units, NowUT = loop.Unit.SpanEndUT,
                };
                RuleAudit.Film film = RuleAudit.Play(played, 4);
                var probe = new ReplayProbe(played);
                foreach (AuditLaunch launch in film.Result.Launches)
                    foreach (double after in new[] { 0.5, 15.0, 29.5, 30.5, 200.0, 1900.0 })
                    {
                        double ut = parting + after;
                        double recorded = (apart + after * push).magnitude;
                        if (ut > ownOrbitUT)
                        {
                            State(ship.OrbitSegments.Last(o => o.startUT <= ut && o.endUT >= ut), ut, out Vector3d a, out _);
                            State(drifts, ut, out Vector3d b, out _);
                            recorded = (a - b).magnitude;
                        }
                        Assert.True(film.When((int)launch.Cycle, ut, out double live, out _));
                        var shown = new List<ProbeGhost>();
                        probe.DroppedStage(1, live, shown);
                        ProbeGhost dropped = Assert.Single(shown);
                        Assert.True(film.Where((int)launch.Cycle, live, out ProbeGhost flies) && dropped.Placed, dropped.Reason);
                        double off = Math.Abs((dropped.Pos - flies.Pos).magnitude - recorded);
                        Assert.True(off < 2.0, "launch " + launch.Cycle + " after " + after + " s: " + off.ToString("R") + " m of " + recorded.ToString("R"));
                    }
            }
        }

        // catches: a stage that falls to its end on the way flown somewhere else, and its ship aimed away from it.
        [Fact]
        public void AStageThatEndsOnTheWay_KeepsTheShipOnItsPath()
        {
            var flight = new MoonFlight(at, "Minmus") { Lands = false, ComesBack = true };
            Recording ship = flight.Build();
            Recording stage = Dropped(MoonFlight.Part(ship, "stage", 12u, flight.EdgeUT - 4000.0, flight.EdgeUT - 2000.0));
            stage.ParentAnchorRecordingId = ship.RecordingId;
            stage.TerminalStateValue = TerminalState.Destroyed;
            Loop loop = Fly(flight, ship, stage);
            Assert.Null(loop.Moon);
            Assert.Contains("cannot be aimed", Why());
        }

        // catches: a stage that falls to its end, dropped long before the one near the moon, that stops the ship from being aimed at
        // all: the new coast has to begin after it.
        [Fact]
        public void AnEarlierStageThatEndsOnTheWay_OnlyPutsTheBurnAfterIt()
        {
            var flight = new MoonFlight(at, "Minmus") { Lands = false, ComesBack = true };
            Recording ship = flight.Build();
            double way = flight.EdgeUT - flight.LeaveUT, early = flight.LeaveUT + 0.3 * way, parting = flight.EdgeUT - 0.01 * way;
            Recording falls = Dropped(MoonFlight.Part(ship, "falls", 13u, early, early + 0.02 * way));
            falls.TerminalStateValue = TerminalState.Destroyed;
            Recording stage = Dropped(MoonFlight.Part(ship, "stage", 12u, parting, ship.OrbitSegments.Last(o => o.bodyName == "Minmus").endUT - 100.0));
            stage.TerminalStateValue = TerminalState.Orbiting;
            falls.ParentAnchorRecordingId = stage.ParentAnchorRecordingId = ship.RecordingId;
            Loop loop = Fly(flight, ship, falls, stage);
            Assert.True(loop.Moon?.Bends != null, Why());
            Assert.True(loop.Moon.Bends.All.Where(b => b.Arrives).Min(b => b.StartUT) >= early, Why());
            AssertPlayedWhole(loop, 4);
        }

        // The first seconds as the recorder leaves them: metres from the ship, and the places over the ground.
        private void FlyBesideFirst(Recording stage, Recording ship, double fromUT, double untilUT, Vector3d apart, Vector3d push)
        {
            OrbitSegment on = ship.OrbitSegments.Last(o => o.startUT <= fromUT && o.endUT >= untilUT);
            var section = new TrackSection
            {
                startUT = fromUT, endUT = untilUT, referenceFrame = ReferenceFrame.Relative, environment = SegmentEnvironment.ExoBallistic,
                anchorRecordingId = ship.RecordingId, source = TrackSectionSource.Background, sampleRateHz = 1f,
                frames = new List<TrajectoryPoint>(), bodyFixedFrames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>(),
            };
            for (double ut = fromUT; ut <= untilUT; ut += 1.0)
            {
                State(on, ut, out Vector3d position, out _);
                Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                    position + apart + (ut - fromUT) * push, at.BodyRotationOf(on.bodyName).Value, ut, out double lat, out double lon, out double alt));
                section.frames.Add(new TrajectoryPoint { ut = ut, bodyName = on.bodyName, rotation = UnityEngine.Quaternion.identity });
                section.bodyFixedFrames.Add(new TrajectoryPoint
                    { ut = ut, bodyName = on.bodyName, latitude = lat, longitude = lon, altitude = alt, rotation = UnityEngine.Quaternion.identity });
            }
            stage.TrackSections.Insert(0, section);
            stage.Points.InsertRange(0, section.frames);
            stage.ExplicitStartUT = fromUT;
        }

        // catches: a ship recorded against the one beside it, aimed away from it. Such a flight keeps its windows.
        [Fact]
        public void ShipsThatFlyBesideEachOther_AreNotAimed()
        {
            var flight = new MoonFlight(at, "Minmus") { SampledOnTheWay = false };
            Recording ship = flight.Build();
            Recording beside = MoonFlight.Part(ship, "escort", 12u, flight.LeaveUT + 100.0, ship.EndUT - 3000.0);
            for (int i = 0; i < beside.TrackSections.Count; i++)
            {
                TrackSection section = beside.TrackSections[i];
                section.referenceFrame = ReferenceFrame.Relative;
                beside.TrackSections[i] = section;
            }
            Loop loop = Fly(flight, ship, Dropped(beside));
            Assert.Null(loop.Moon);
            Assert.Contains("cannot be aimed", Why());
        }

        // catches: the map icon of a ship on its way back drawn for one frame at the recorded edge of the moon's space.
        // One that stays in orbit there leaves when the moon stands as recorded; one that lands waits for the ground of both.
        [Theory]
        [InlineData("Minmus", true)]
        [InlineData("Gilly", true)]
        [InlineData("Minmus", false)]
        [InlineData("Gilly", false)]
        public void AtTheMoonsEdge_OneOrbitIsDrawnUpToTheNext(string moon, bool lands)
        {
            var flight = new MoonFlight(at, moon) { ComesBack = true, Lands = lands };
            Recording ship = flight.Build();
            int holes = 0;
            for (int i = 1; i < ship.OrbitSegments.Count; i++)
                if (ship.OrbitSegments[i].bodyName != ship.OrbitSegments[i - 1].bodyName)
                {
                    // As the recorder leaves it: the older orbit ends a physics frame early.
                    OrbitSegment before = ship.OrbitSegments[i - 1];
                    before.endUT = ship.OrbitSegments[i].startUT - 0.02;
                    ship.OrbitSegments[i - 1] = before;
                    holes++;
                }
            Assert.True(holes >= 2);
            Loop loop = Fly(flight, ship);
            MoonTurn aimed = lands ? (loop.Schedule?.LadderGrid as MoonMeeting)?.Moon : loop.Moon;
            Assert.True(aimed?.Bends != null, Why());
            for (long cycle = 0; cycle < 6; cycle++)
            {
                Assert.True(loop.Schedule.TryGetLadderLaunch(cycle, out LadderLaunch launch));
                Assert.True(aimed.TryGetAimedSegments(ship.RecordingId, ship.OrbitSegments,
                    launch.Meeting?.OfTheMoon ?? new MoonLaunch(launch.LaunchUT - loop.Unit.SpanStartUT), out List<OrbitSegment> drawn, out _));
                for (int i = 1; i < drawn.Count; i++)
                    if (drawn[i].bodyName != drawn[i - 1].bodyName)
                        Assert.Equal(drawn[i].startUT, drawn[i - 1].endUT);
            }
        }

        // catches: one launch's coasts drawn for another. Two copies of one flight are each aimed at where the
        // moon is for them.
        [Fact]
        public void EveryLaunch_HasCoastsOfItsOwn()
        {
            Loop loop = Load("minmus-orbit-recorded", null, OneAtATime);
            int m = loop.Unit.MemberIndices.First(i => loop.Moon.TryGetAimedSegments(
                loop.Committed[i].RecordingId, loop.Committed[i].OrbitSegments, new MoonLaunch(0.0), out _, out _));
            Recording rec = loop.Committed[m];
            Assert.True(loop.Schedule.TryGetLadderLaunch(4, out LadderLaunch fourth));
            double live = fourth.LaunchUT + 10.0;
            List<OrbitSegment> Of(long cycle) => GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                m, rec.RecordingId, rec.OrbitSegments, live, loop.Units, out _, cycle);
            Assert.Same(Of(GhostPlaybackLogic.PrimaryCopyCycle), Of(4));
            Assert.NotSame(Of(4), Of(3));
            Assert.Same(Of(3), GhostPlaybackLogic.AimedCopyTrajectory(loop.Unit, rec, live, 3).OrbitSegments);
            // The map vessel of a launch starts on that launch's coast, not on the recorded one.
            int late = rec.OrbitSegments.FindLastIndex(o => o.bodyName == "Kerbin");
            OrbitSegment coast = rec.OrbitSegments[late];
            double onIt = 0.5 * (coast.startUT + coast.endUT);
            live = fourth.LaunchUT + onIt - loop.Unit.SpanStartUT;
            Assert.True(GhostMapPresence.TryResolveReaimedCoveringSegment(
                m, rec.RecordingId, rec.OrbitSegments, live, onIt, loop.Units, coast, out OrbitSegment start));
            Assert.Contains(start, Of(4));
            Assert.NotEqual(coast.longitudeOfAscendingNode, start.longitudeOfAscendingNode);
        }

        // ---- supply routes: one rule for both ----

        // catches: a route told apart from a loop, and cargo dated by another launch than the one drawn.
        [Theory]
        [InlineData("minmus-orbit-recorded", "Minmus")]
        [InlineData("gilly-orbit-recorded", "Gilly")]
        public void ARouteToATiltedMoon_LeavesWhenTheLoopDoes(string fixture, string moon)
        {
            Loop loop = Load(fixture, null, OneAtATime);
            loop.Mission.LoopIntervalSeconds = 1.0;
            Rebuild(loop);
            List<double> asLoop = Launches(loop, 30);
            Route route = GroundRoute(loop, moon);
            BuildRoute(loop, route, loop.Unit.SpanEndUT);
            Assert.True(loop.Moon?.Bends != null, Why());
            Assert.Equal(asLoop, Launches(loop, 30));
            Assert.True(loop.Unit.Launches.TryGetEventUT(7, route.RecordedDockUT, out double dock));
            Assert.Equal(asLoop[7] + route.RecordedDockUT - loop.Unit.SpanStartUT, dock, 3);
            AssertEveryLaunchHoldsTogether(loop, 8, loop.Moon.Bends.Limit.BurnMetersPerSecond);
        }

        // catches: a lander that parted from its ship drawn on the recorded coast on the map and on the aimed
        // one in flight.
        [Fact]
        public void ALanderThatParted_IsOnTheMapWhereItFlies()
        {
            var flight = new MoonFlight(at, "Minmus") { SampledOnTheWay = false };
            Recording ship = flight.Build();
            Recording lander = MoonFlight.Part(
                ship, "lander", 12u, 0.5 * (flight.LeaveUT + flight.EdgeUT), ship.EndUT - 3000.0);
            lander.ParentAnchorRecordingId = ship.RecordingId;
            lander.LoopSyncParentIdx = 0;
            Loop loop = Fly(flight, ship, lander);
            Assert.Contains(1, loop.Unit.MemberIndices);
            Assert.True(GhostPlaybackLogic.DrawsOwnOrbits(loop.Units, 1));
            Assert.True(loop.Schedule.TryGetLadderLaunch(3, out LadderLaunch launch));
            List<OrbitSegment> effective = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                1, lander.RecordingId, lander.OrbitSegments, launch.LaunchUT + 10.0, loop.Units, out _);
            Assert.NotSame(lander.OrbitSegments, effective);
            double ut = flight.EdgeUT - 100.0;
            double sma = effective.Single(o => o.startUT <= ut && o.endUT > ut).semiMajorAxis;
            foreach (bool aimed in new[] { true, false })
            {
                Parsek.MapRender.PhaseChain chain = Parsek.MapRender.PhaseFactory.BuildPhaseChain(
                    lander, 1, 0, lander.StartUT, lander.EndUT, orbitSegmentsOverride: effective, overrideIsLaunchPath: aimed);
                double drawn = chain.Phases.SelectMany(p => p.Emit(new Parsek.MapRender.SampleContext(ut, "Kerbin")))
                    .First(s => s.StartUT <= ut && s.EndUT > ut).Payload.Conic.semiMajorAxis;
                Assert.Equal(aimed, sma == drawn);
            }
        }

        // catches: a hole in the recording of the low orbit drawn straight through the planet again, for the
        // launches that are aimed (todo REWATCH-COAST-THROUGH-BODY).
        [Fact]
        public void AHoleInTheRecording_KeepsItsOrbit()
        {
            var flight = new MoonFlight(at, "Minmus") { FromGround = false, SampledOnTheWay = false };
            Recording ship = flight.Build();
            OrbitSegment parking = ship.OrbitSegments[0];
            TrackSection before = SampledOrbit(parking, parking.startUT), after = SampledOrbit(parking, parking.endUT - 60.0);
            ship.OrbitSegments.RemoveAt(0);
            ship.TrackSections[0] = after;
            ship.TrackSections.Insert(0, before);
            ship.Points.InsertRange(0, before.frames.Concat(after.frames));
            Assert.Single(CoastBridgePlayback.Bridges(ship, n => new UnrecordedCoastBridge.BridgeBody
                { Rotation = at.BodyRotationOf(n).Value, InverseRotThresholdAltitude = 1.0e5 }));
            Loop loop = Fly(flight, ship);
            Assert.True(loop.Schedule.TryGetLadderLaunch(3, out LadderLaunch launch));
            double live = launch.LaunchUT + 10.0, ut = 0.5 * (before.endUT + after.startUT);
            var list = new List<IPlaybackTrajectory>(loop.Committed);
            Assert.Equal(1, GhostPlaybackLogic.SubstituteAimedLaunch(loop.Unit, live, list));
            Assert.True(CoastBridgePlayback.TryGetBridgeAtUT(list[0], ut, out OrbitSegment bridge, out _));
            Assert.Contains(GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                0, ship.RecordingId, ship.OrbitSegments, live, loop.Units, out _), o => o.startUT <= ut && o.endUT > ut);
            State(bridge, ut, out Vector3d drawn, out _);
            State(parking, ut, out Vector3d flown, out _);
            Assert.InRange((drawn - flown).magnitude, 0.0, 5000.0);
        }

        // A minute of the orbit at normal speed.
        private TrackSection SampledOrbit(OrbitSegment orbit, double fromUT)
        {
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i <= 240; i++)
            {
                double ut = fromUT + 0.25 * i;
                State(orbit, ut, out Vector3d position, out Vector3d velocity);
                Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                    position, at.BodyRotationOf(orbit.bodyName).Value, ut, out double lat, out double lon, out double alt));
                frames.Add(new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = orbit.bodyName,
                    rotation = UnityEngine.Quaternion.identity, recordedGroundClearance = double.NaN,
                    velocity = new UnityEngine.Vector3((float)velocity.x, (float)velocity.z, (float)velocity.y) });
            }
            return new TrackSection
            {
                startUT = fromUT, endUT = fromUT + 60.0, referenceFrame = ReferenceFrame.Absolute, source = TrackSectionSource.Background,
                environment = SegmentEnvironment.ExoBallistic, frames = frames, checkpoints = new List<OrbitSegment>(),
                minAltitude = float.NaN, maxAltitude = float.NaN,
            };
        }
    }
}
