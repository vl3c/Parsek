using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Display;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// Loops from a moon no turn carries along to another planet: the ships are aimed on the way from the moon's
    /// edge (<see cref="MoonLaunchAim"/>). Made-up flights through the real unit builder, launch by launch; what
    /// the player sees of them is in the loop rule matrix.
    /// </summary>
    [Collection("Sequential")]
    public class MoonLaunchAimTests : IDisposable
    {
        private const string FromBop = "bop-ground-kerbin-orbit", FromPol = "pol-orbit-kerbin-orbit",
            FromIke = "ike-ground-kerbin-orbit", FromGilly = "gilly-orbit-duna-orbit",
            FromTal = "tal-ground-kerbin-orbit", FromLowTal = "tal-orbit-kerbin-orbit";
        private readonly List<string> lines = new List<string>();
        private LoopWorld world = LoopWorld.Stock();

        public MoonLaunchAimTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
        }

        public void Dispose()
        {
            world.Dispose();
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            MissionStore.ResetForTesting();
            ReaimPlaybackResolver.Shared.ResetForTesting();
        }

        private LoopFlight Play(string name) => ForgedFlights.Play(world, name, false);

        // The flight, in the system it is flown in.
        private ForgedFlight Make(string name)
        {
            if (!OuterPlanetsFlights.All.Any(e => e.Name == name))
                return ForgedFlights.Make(world, name);
            world.Dispose();
            world = OuterPlanetsTable.World();
            return OuterPlanetsFlights.Make(world, name);
        }

        private MoonLaunchAim AimOf(LoopFlight f)
        {
            Assert.True(f.Unit.ReaimPlan.Value.MoonTurnEligible, lines.LastOrDefault(l => l.Contains("moon turn not eligible")));
            Assert.Null(f.Unit.ReaimPlan.Value.MoonTurnAxis);
            Assert.NotNull(f.Unit.ReaimPlan.Value.MoonExitAim);
            return f.Unit.ReaimPlan.Value.MoonExitAim;
        }

        private static void State(OrbitSegment seg, double mu, double ut, out Vector3d position, out Vector3d velocity)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, mu, out TwoBodyOrbit orbit));
            orbit.GetStateAtUT(ut, out position, out velocity);
        }

        // catches: a launch that falls back to whole moon orbits, a course change or a step at the moon's edge past
        // its limit, a coast that ends beside the recorded path, and a ship that leaves the moon beside the moon.
        [Theory]
        [InlineData(FromIke, "Ike", "Duna", true)]
        [InlineData("ike-orbit-kerbin-landing", "Ike", "Duna", false)]
        [InlineData(FromGilly, "Gilly", "Eve", false)]
        [InlineData("gilly-ground-kerbin-orbit", "Gilly", "Eve", true)]
        [InlineData(FromBop, "Bop", "Jool", true)]
        [InlineData(FromPol, "Pol", "Jool", false)]
        public void EveryLaunch_LeavesTheMoonWhereItIs_AndJoinsTheRecordedWayOut(
            string flight, string moon, string planet, bool fromGround)
        {
            LoopFlight f = Play(flight);
            MoonLaunchAim aim = AimOf(f);
            StationLiveOrbit moonOrbit = ((IMoonOrbitSource)world.Bodies).ReadBodyOrbit(moon);
            double mu = moonOrbit.BodyGravParameter, day = world.Bodies.RotationPeriod(moon);
            Recording ship = f.Committed.First(r => r.OrbitSegments.Any(s => s.bodyName == planet));
            MoonBend bend = Assert.Single(aim.Bends.All);
            for (long k = 0; k < 40; k++)
            {
                MoonWindowTurn turn = f.Unit.MoonLaunch.Turns.For(k);
                Assert.Null(turn.Decline);
                MoonBend.Aim a = turn.Exit.AimOf(0);
                Assert.InRange(a.BurnMetersPerSecond, 0.0, aim.Bends.Limit.BurnMetersPerSecond);
                Assert.InRange(a.EdgeStep, 0.0, aim.Bends.Limit.EdgeStep);
                // How much later than recorded everything past the moon is flown; whole laps left out before it do not count.
                double launchShift = f.Unit.ReaimSchedule.Value.DepartureUTForWindow(k) - f.Unit.ReaimPlan.Value.RecordedDepartureUT;
                double moonSide = turn.TurnDegrees + turn.Exit.ExtraDegreesOn(moon);
                if (fromGround)
                {
                    Assert.Equal(f.Unit.LaunchUTForCycle(k) - f.Unit.SpanStartUT, launchShift, 3);
                    Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(moonSide - launchShift / day * 360.0), 4);
                }
                else
                    Assert.Equal(0.0, turn.Exit.ExtraDegreesOn(moon));

                IReadOnlyList<OrbitSegment> drawn = turn.Exit.Segments(ship.RecordingId, ship.OrbitSegments);
                OrbitSegment coast = drawn.First(s => s.bodyName == planet), climb = drawn.Last(s => s.bodyName == moon);
                Assert.Equal(bend.CrossingUT, coast.startUT, 3);
                double psi = turn.TurnDegrees * Math.PI / 180.0;
                State(coast, mu, bend.CrossingUT, out Vector3d fromPlanet, out _);
                State(climb, world.Bodies.GravParameter(moon), bend.CrossingUT, out Vector3d fromMoon, out _);
                State(moonOrbit.Elements, mu, bend.CrossingUT + launchShift, out Vector3d moonAt, out _);
                Assert.InRange((MoonBend.Turn(fromPlanet - fromMoon, psi) - moonAt).magnitude, 0.0, 100.0);
                State(coast, mu, bend.JointUT, out Vector3d joint, out Vector3d arriving);
                OrbitSegment recorded = ship.OrbitSegments.Last(s => s.bodyName == planet && s.startUT <= bend.JointUT + 1e-3);
                State(recorded, mu, bend.JointUT, out Vector3d wanted, out Vector3d leaving);
                Assert.InRange((joint - wanted).magnitude, 0.0, 10.0);
                Assert.InRange((arriving - leaving).magnitude - a.BurnMetersPerSecond, -0.1, 0.1);
            }
            Assert.Contains(lines, l => l.Contains("[Reaim]") && l.Contains("moon turn ELIGIBLE (" + moon + ", aimed on the way ["));
        }

        // The recorder ends one orbit a physics frame before it starts the next at a sphere's edge. On an aimed or
        // turned path the samples in that hole are not where the ship passes.
        // catches: a map icon that jumps away for one frame at Bop's or Jool's edge (FFL-17, 2026-12-24).
        [Theory]
        [InlineData(FromIke)]
        [InlineData(FromGilly)]
        [InlineData(FromBop)]
        [InlineData(FromPol)]
        [InlineData(FromTal)]
        [InlineData("minmus-ground-duna-orbit")]
        public void AtEverySpheresEdge_OneOrbitIsDrawnUpToTheNext(string flight)
        {
            ForgedFlight made = Make(flight);
            LoopFlight f = PlayWith(world, made);
            int recordedHoles = 0;
            for (long k = 0; k < 3; k++)
                foreach (int m in f.Unit.MemberIndices)
                {
                    Recording rec = f.Committed[m];
                    List<OrbitSegment> drawn = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                        m, rec.RecordingId, rec.OrbitSegments, f.Unit.LaunchUTForCycle(k) + 10.0, f.Units, out _);
                    recordedHoles += EdgeHoles(rec.OrbitSegments);
                    Assert.Equal(0, EdgeHoles(drawn));
                }
            Assert.True(recordedHoles >= 3 * 2, "the flight has no such hole to close: " + recordedHoles);
        }

        private static int EdgeHoles(IReadOnlyList<OrbitSegment> list)
            => Enumerable.Range(1, Math.Max(0, list.Count - 1)).Count(i =>
                list[i].bodyName != list[i - 1].bodyName && list[i].startUT > list[i - 1].endUT);

        // catches: an orbit drawn on over a burn or a wide unrecorded part, and the recording's own list changed.
        [Fact]
        public void OnlyAHoleOfAFrameAtASpheresEdge_IsClosed()
        {
            OrbitSegment Orbit(string body, double from, double to) => new OrbitSegment { bodyName = body, startUT = from, endUT = to };
            var list = new List<OrbitSegment>
            {
                Orbit("Bop", 0.0, 10.0), Orbit("Bop", 10.02, 20.0), Orbit("Jool", 20.02, 30.0), Orbit("Sun", 31.0, 40.0), Orbit("Kerbin", 40.0, 50.0),
            };
            List<OrbitSegment> closed = TrajectoryMath.CloseEdgeHoles(list);
            Assert.Equal(new[] { 10.0, 20.02, 30.0, 40.0, 50.0 }, closed.Select(s => s.endUT));
            Assert.Equal(new[] { 0.0, 10.02, 20.02, 31.0, 40.0 }, closed.Select(s => s.startUT));
            Assert.Equal(20.0, list[1].endUT);
            Assert.Same(closed, TrajectoryMath.CloseEdgeHoles(closed));
            Assert.Null(TrajectoryMath.CloseEdgeHoles(null));
        }

        // catches: the samples in that hole left at the recorded place, for whoever draws the ship by its samples.
        [Fact]
        public void TheSamplesAtTheMoonsEdge_AreOnTheAimedCoast()
        {
            LoopFlight f = Play(FromBop);
            Recording ship = f.Committed.First(r => r.OrbitSegments.Any(s => s.bodyName == "Jool"));
            TrajectoryPoint[] edge = ship.Points.Where(p => p.bodyName == "Jool").ToArray();
            Assert.True(edge.Length >= 2);
            TrajectoryMath.BoundaryFrame.BodyRotation jool = ((IStationGeometrySource)world.Bodies).BodyRotationOf("Jool").Value;
            for (long k = 1; k < 4; k++)
            {
                AimedMoonExit exit = f.Unit.MoonLaunch.Turns.For(k).Exit;
                OrbitSegment coast = exit.Segments(ship.RecordingId, ship.OrbitSegments).First(s => s.bodyName == "Jool");
                Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(coast, jool.GravParameter, out TwoBodyOrbit orbit));
                TrajectoryPoint[] drawn = exit.Points(ship.RecordingId, ship.Points).Where(p => p.bodyName == "Jool").ToArray();
                for (int i = 0; i < edge.Length; i++)
                {
                    Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                        orbit.GetPositionAtUT(edge[i].ut), jool, edge[i].ut, out double lat, out double lon, out double alt));
                    Assert.Equal((lat, lon, alt), (drawn[i].latitude, drawn[i].longitude, drawn[i].altitude));
                }
            }
        }

        // The windows ask Bop for every direction, and its own speed changes by a quarter on the way round: the step
        // at its edge reaches 0.87 of the ship's speed there.
        // catches: one launch in three from Bop to Dres left on a whole orbit, with a jump of one sphere.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FromBopToDres_EveryLaunchIsAimed(bool fromGround)
        {
            LoopFlight f = PlayWith(world, FlightForge.Forge(world, ForgedFlights.FromUT,
                fromGround ? Stop.Ground("Bop", waitSeconds: 60.0) : Stop.Orbit("Bop", 40e3, 2), Stop.Orbit("Dres", 60e3, 2)));
            AimOf(f);
            double most = 0.0;
            for (long k = 0; k < 40; k++)
            {
                MoonWindowTurn turn = f.Unit.MoonLaunch.Turns.For(k);
                Assert.True(turn.Decline != MoonLaunchAim.ReasonTooDear, "launch " + k + ": " + turn.Decline);
                // From the ground launch 17 finds no flight time at all.
                if (turn.Decline == null)
                    most = Math.Max(most, turn.Exit.AimOf(0).EdgeStep);
                else
                    Assert.Equal(17, k);
            }
            Assert.InRange(most, fromGround ? 0.0 : MoonBends.MaxEdgeStep, MoonLaunchAim.MaxEdgeStep);
        }

        // A window without an aimed way out keeps its aimed arrival: neither path turns with the other there.
        // catches: a landing that begins beside the path to it because the ship left its moon on a whole orbit.
        [Fact]
        public void AWindowOnAWholeOrbit_StillArrivesAtItsLandingPlace()
        {
            LoopFlight f = PlayWith(world, FlightForge.Forge(world, ForgedFlights.FromUT,
                Stop.Orbit("Bop", 40e3, 2), Stop.Ground("Duna", waitSeconds: 60.0)));
            AimOf(f);
            ReaimMissionPlan plan = f.Unit.ReaimPlan.Value;
            ReaimWindowPlanner.ReaimWindowSchedule whole = MoonLaunchPlanner.OnWholeOrbits(f.Unit.ReaimSchedule.Value);
            whole = MoonLaunchPlanner.WithTurns(whole, whole.MoonLaunch.TurnsFrom(whole.FirstDepartureUT,
                (w, ut, fixedExit) => new MoonTurnAnswer { Decline = "no-way-out" }, plan.MoonExitAim));
            Recording ship = f.Committed[f.Unit.TransferMemberIndex];
            int landings = 0;
            for (long k = 0; k < 8; k++)
            {
                lines.Clear();
                ReaimPlaybackResolver.Shared.ResetForTesting();
                ReaimPlaybackResolver.Shared.ResolveForFrame(
                    ReaimMemberKey.Compute(ship.RecordingId, ship.OrbitSegments, plan, whole), ship, plan, whole, k, out _);
                Assert.Contains(lines, l => l.Contains("reason=no-way-out"));
                Assert.DoesNotContain(lines, l => l.Contains("landing place:") && l.Contains("why=departure-"));
                landings += lines.Count(l => l.Contains("landing place:") && l.Contains("way=arrives-later"));
            }
            Assert.True(landings > 0, string.Join("\n", lines));
        }

        // catches: committed recordings changed by a launch, and a recording that takes no part drawn from a copy.
        [Fact]
        public void TheRecordingIsReadAndNeverChanged()
        {
            LoopFlight f = Play(FromBop);
            AimedMoonExit exit = null;
            for (long k = 0; exit == null || Math.Abs(exit.ExtraDegreesOn("Bop")) < 1.0; k++)
                exit = f.Unit.MoonLaunch.Turns.For(k).Exit;
            Recording ship = f.Committed.First(r => r.OrbitSegments.Any(s => s.bodyName == "Jool"));
            string Bits(IEnumerable<OrbitSegment> list) => string.Join("|", list.Select(s =>
                s.bodyName + s.startUT.ToString("R") + s.endUT.ToString("R") + s.longitudeOfAscendingNode.ToString("R") + s.eccentricity.ToString("R")));
            string before = Bits(ship.OrbitSegments), sections = string.Join("#", ship.TrackSections.Select(s => Bits(s.checkpoints ?? new List<OrbitSegment>())));
            IReadOnlyList<OrbitSegment> drawn = exit.Segments(ship.RecordingId, ship.OrbitSegments);
            List<TrackSection> drawnSections = exit.Sections(ship.RecordingId, ship.TrackSections);
            exit.Points(ship.RecordingId, ship.Points);
            Assert.NotEqual(before, Bits(drawn));
            Assert.NotSame(ship.TrackSections, drawnSections);
            Assert.Equal(before, Bits(ship.OrbitSegments));
            Assert.Equal(sections, string.Join("#", ship.TrackSections.Select(s => Bits(s.checkpoints ?? new List<OrbitSegment>()))));

            // A recording with no coast there and nothing at the moon.
            var other = new List<OrbitSegment> { new OrbitSegment { bodyName = "Jool", startUT = 1.0, endUT = 2.0, semiMajorAxis = 1e8 } };
            var otherSections = new List<TrackSection> { new TrackSection { checkpoints = other } };
            var points = new List<TrajectoryPoint>();
            Assert.Equal(Bits(other), Bits(exit.Segments("other", other)));
            Assert.Same(otherSections, exit.Sections("other", otherSections));
            Assert.Same(points, exit.Points("other", points));
            Assert.Null(exit.Sections("other", null));
        }

        // The turn the solve asks for depends on when the ship leaves, and that on the turn.
        // catches: a window flown with the turn of another launch time, and rounds that never end.
        [Fact]
        public void TheTurnFlown_IsTheOneOfTheTimeFlown()
        {
            MoonLaunchAim aim = AimOf(Play(FromPol));
            const double whole = 1.0e9;
            double lap = ((IMoonOrbitSource)world.Bodies).ReadBodyOrbit("Pol").Elements.semiMajorAxis;
            lap = 2.0 * Math.PI * Math.Sqrt(lap * lap * lap / world.Bodies.GravParameter("Jool"));
            for (int i = 0; i < 24; i++)
            {
                double at0 = 15.0 * i;
                int asked = 0;
                MoonTurnAnswer Solve(double ut)
                {
                    asked++;
                    return new MoonTurnAnswer { PsiDeg = OrbitArrivalTurn.Wrap180(at0 + 360.0 * (ut - whole) / (40.0 * lap)) };
                }
                MoonWindowTurn t = aim.Settle(whole, 0.0, 0.0, Solve);
                Assert.Null(t.Decline);
                Assert.InRange(asked, 1, 7);
                Assert.Equal(Solve(whole + t.ShiftSeconds).PsiDeg, t.TurnDegrees, 9);
                // Never more than half a lap from the best day: launches further apart from theirs may overlap.
                Assert.InRange(Math.Abs(t.ShiftSeconds), 0.0, 0.5 * lap + 1.0);
                double off = 0.3 * lap;
                t = aim.Settle(whole, off, 0.0, Solve);
                Assert.InRange(Math.Abs(t.ShiftSeconds + off), 0.0, 0.5 * lap + 1.0);
                t = aim.Settle(whole, 0.0, 0.0, Solve);
                // Pol goes round once a lap, so the launch moves with the turn; its oval makes the rest.
                Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180(360.0 * t.ShiftSeconds / lap - t.TurnDegrees)), 0.0, 45.0);
            }
        }

        // catches: a window with no answer launched anyway, and one aimed past the limit.
        [Fact]
        public void AWindowWithoutAnAnswer_LaunchesOnAWholeOrbit_AndSaysWhy()
        {
            MoonLaunchAim aim = AimOf(Play(FromPol));
            MoonWindowTurn t = aim.Settle(1.0e9, 0.0, 0.0, _ => new MoonTurnAnswer { Decline = "no-psi", Detail = "why" });
            Assert.Equal(("no-psi", "why", 0.0, 0.0), (t.Decline, t.Detail, t.TurnDegrees, t.ShiftSeconds));
            Assert.Null(t.Exit);
            t = aim.Settle(1.0e9, 0.0, 0.0, _ => new MoonTurnAnswer { PsiDeg = double.NaN });
            Assert.Equal(MoonWindowTurn.ReasonNotSettled, t.Decline);
        }

        // catches: a cached window that outlives a change of the moon's coasts.
        [Fact]
        public void TheWindowDigest_ReadsWhatIsAimed()
        {
            double[] pol = AimOf(Play(FromPol)).DigestValues().ToArray();
            Reset();
            double[] again = AimOf(Play(FromPol)).DigestValues().ToArray();
            Reset();
            double[] bop = AimOf(Play(FromBop)).DigestValues().ToArray();
            Assert.Equal(pol, again);
            Assert.NotEqual(pol, bop);
            Assert.True(pol.Length >= 8);
        }

        // From a moon the coast out may fall past the planet lower than the recorded path would have, had it come
        // from there: only the planet itself is in the way. Between a planet and its own moon the recorded low point
        // is what the ship is known to survive.
        // catches: Bop's and Pol's launches refused for a dip far above Jool, and a moon path that starts to dive.
        [Fact]
        public void ACoastMayDipLower_OnlyFarFromThePlanet()
        {
            const double mu = 3.5316e12;
            var joint = new Vector3d(1.2e7, 0.0, 0.0);
            var jointVelocity = new Vector3d(0.0, Math.Sqrt(mu / 1.2e7), 0.0);
            MoonBend Bend(double clear) => new MoonBend(1, true, 9000.0, 0.0, mu, joint, jointVelocity,
                Vector3d.zero, new Vector3d(1.0, 0.0, 0.0)) { ClearRadius = clear };
            // A quarter turn on, a little further in: a path that falls to it dips under the round one.
            bool any = false;
            for (double r = 6.0e6; r < 1.2e7; r += 2.5e5)
                for (double a = 0.5; a < 5.5; a += 0.1)
                {
                    var at = new Vector3d(r * Math.Cos(a), r * Math.Sin(a), 0.0);
                    if (Bend(double.PositiveInfinity).TryAim(0.0, 0.0, at, Vector3d.zero, out _)
                        || !Bend(1.2e6).TryAim(0.0, 0.0, at, Vector3d.zero, out MoonBend.Aim aim))
                        continue;
                    any = true;
                    Assert.True(TwoBodyOrbit.TryCreate(aim.Position, aim.Velocity, mu, 0.0, out TwoBodyOrbit orbit));
                    Assert.True(orbit.SemiMajorAxis * (1.0 - orbit.Eccentricity) >= 1.2e6);
                }
            Assert.True(any);
        }

        private static LoopFlight PlayWith(LoopWorld world, ForgedFlight f)
        {
            LoopFlight l = ForgedFlights.Play(world, f, false);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        // catches: a start at a moon of a moon that leaves with one of the two beside its place, a launch that is not
        // the cheapest of those where both suit (they come round every 51,361 s, in a time shorter than a step of
        // the search), launches closer together than the wait at the other end counts on, and samples round either
        // moon turned like those round the planet.
        [Theory]
        [InlineData(FromTal)]
        [InlineData(FromLowTal)]
        public void AStartAtAMoonOfAMoon_IsAimedPastBoth(string name)
        {
            ForgedFlight f = Make(name);
            LoopFlight l = PlayWith(world, f);
            MoonLaunchAim aim = AimOf(l);
            Assert.Equal("Wal", aim.MoonName);
            Assert.Equal("Tal", aim.Inner.MoonName);
            Assert.Null(aim.Inner.Inner);
            ReaimMissionPlan plan = l.Unit.ReaimPlan.Value;
            TurnedBodies bodies = plan.LaunchBodies(l.Unit.MoonLaunch.LaunchMoon);
            Assert.True(bodies.Covers("Urlum") && bodies.Covers("Wal") && bodies.Covers("Tal") && !bodies.Covers("Kerbin"));
            double walLap = world.Bodies.OrbitPeriod("Wal"), talLap = world.Bodies.OrbitPeriod("Tal"), most = 0.0;
            // Laps round Tal left out before the ship leaves it: the launch is that much later.
            double left = GhostPlaybackLogic.TotalCutLength((l.Unit.LoiterCuts ?? new GhostPlaybackLogic.LoopCut[0]).Where(c => c.EndUT < l.Unit.MoonLaunch.MoonExitUT).ToList());
            double closest = l.Unit.CadenceSeconds - l.Unit.MoonLaunch.SpreadSeconds;
            for (long k = 0; k < 40; k++)
            {
                MoonWindowTurn turn = l.Unit.MoonLaunch.Turns.For(k);
                Assert.Null(turn.Decline);
                Assert.InRange(turn.Exit.AimOf(0).BurnMetersPerSecond, 0.0, 30.0);
                Assert.InRange(turn.Exit.Inner.AimOf(0).BurnMetersPerSecond, 0.0, 15.0);
                double round = OrbitArrivalTurn.Wrap180(turn.TurnDegrees + turn.Exit.ExtraDegreesOn("Wal")), later = l.Unit.LaunchUTForCycle(k) - l.Unit.SpanStartUT - left;
                Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(later / talLap % 1.0 * 360.0 - round), 3);
                Assert.InRange(OrbitArrivalTurn.Wrap180(later / walLap % 1.0 * 360.0 - turn.TurnDegrees), -13.0, 13.0);
                Assert.Equal(round, OrbitArrivalTurn.Wrap180(turn.TurnDegrees + turn.Exit.ExtraDegreesOn("Tal")), 6);
                Assert.Equal(0.0, turn.Exit.ExtraDegreesOn("Urlum"));
                LaunchSideTurn samples = l.Unit.LaunchCutForCycle(k).Turn;
                Assert.Equal(-(turn.TurnDegrees + turn.Exit.ExtraDegreesOn("Wal")) / 360.0 * world.Bodies.RotationPeriod("Wal"), samples.ShiftSecondsFor("Wal"), 6);
                Assert.Equal(-turn.TurnDegrees / 360.0 * world.Bodies.RotationPeriod("Urlum"), samples.ShiftSecondsFor("Urlum"), 6);
                Assert.InRange(l.Unit.LaunchUTForCycle(k + 1) - l.Unit.LaunchUTForCycle(k), closest, double.PositiveInfinity);
                most = Math.Max(most, Math.Abs(turn.Exit.ExtraDegreesOn("Wal")));
            }
            Assert.True(most > 0.5);
        }

        // A second ship stays in orbit round Tal and leaves one lap of Tal later, long after the first has left Wal:
        // Tal is back where it was then, so it flies the same way out to Wal.
        // catches: only the ships that leave before the first one is out of Wal's space aimed, and the others turned
        // with Wal but drawn beside Tal when they leave it.
        [Fact]
        public void AShipThatLeavesTheInnerMoonLater_IsAimedToo()
        {
            ForgedFlight f = Make(FromLowTal);
            double lap = 2.0 * Math.PI / Math.Sqrt(world.Bodies.GravParameter("Wal") / Math.Pow(((IMoonOrbitSource)world.Bodies).ReadBodyOrbit("Tal").Elements.semiMajorAxis, 3.0));
            Recording first = f.Tree.Recordings.Values.OrderBy(r => r.StartUT).First(r => r.OrbitSegments.Any(s => s.bodyName == "Wal"));
            OrbitSegment low = first.OrbitSegments.First(s => s.bodyName == "Tal"), wal = first.OrbitSegments.First(s => s.bodyName == "Wal");
            double split = low.startUT + 0.5 * (low.endUT - low.startUT);
            List<Recording> mates = LandingCompanionTests.LetGo(f, split);
            foreach (Recording m in mates.Skip(1).ToList())
                LandingCompanionTests.Drop(f, m);
            Recording mate = mates[0];
            BranchPoint parting = f.Tree.BranchPoints.Last();
            parting.Type = BranchPointType.JointBreak;
            mate.ParentAnchorRecordingId = parting.ParentRecordingIds[0];
            LandingCompanionTests.Until(mate, wal.startUT + 0.6 * (wal.endUT - wal.startUT));
            OrbitSegment Later(OrbitSegment s)
            {
                s.startUT = s.startUT <= split ? split : s.startUT + lap;
                s.endUT += lap;
                s.epoch += lap;
                return s;
            }
            mate.OrbitSegments = mate.OrbitSegments.Select(Later).ToList();
            mate.TrackSections = mate.TrackSections.Where(s => s.checkpoints != null && s.checkpoints.Count > 0).Select(s =>
            {
                s.startUT = s.startUT <= split ? split : s.startUT + lap;
                s.endUT += lap;
                s.checkpoints = s.checkpoints.Select(Later).ToList();
                return s;
            }).ToList();
            mate.Points = new List<TrajectoryPoint>();
            mate.ExplicitEndUT += lap;
            mate.TerminalStateValue = TerminalState.SubOrbital;
            mate.EndpointBodyName = "Wal";
            mate.TerminalPosition = null;
            mate.TerminalOrbitBody = null;

            LoopFlight l = PlayWith(world, f);
            MoonLaunchAim aim = AimOf(l);
            Assert.Equal(2, aim.Inner.Bends.All.Count);
            Assert.Single(aim.Bends.All);
            double crossing = mate.OrbitSegments.First(s => s.bodyName == "Wal").startUT;
            Assert.True(crossing > l.Unit.MoonLaunch.MoonExitUT);
            StationLiveOrbit tal = ((IMoonOrbitSource)world.Bodies).ReadBodyOrbit("Tal");
            for (long k = 0; k < 20; k++)
            {
                MoonWindowTurn turn = l.Unit.MoonLaunch.Turns.For(k);
                Assert.Null(turn.Decline);
                double shift = l.Unit.ReaimSchedule.Value.DepartureUTForWindow(k) - l.Unit.ReaimPlan.Value.RecordedDepartureUT;
                IReadOnlyList<OrbitSegment> drawn = turn.Exit.Segments(mate.RecordingId, mate.OrbitSegments);
                State(drawn.First(s => s.bodyName == "Wal"), tal.BodyGravParameter, crossing, out Vector3d fromWal, out _);
                State(drawn.Last(s => s.bodyName == "Tal"), world.Bodies.GravParameter("Tal"), crossing, out Vector3d fromTal, out _);
                State(tal.Elements, tal.BodyGravParameter, crossing + shift, out Vector3d talAt, out _);
                Assert.InRange((MoonBend.Turn(fromWal - fromTal, turn.TurnDegrees * Math.PI / 180.0) - talAt).magnitude, 0.0, 100.0);
            }
        }

        // A stage dropped at the moon rides along: its orbit there turns with the moon's ground, and so does the
        // orbit it is left in, but a predicted fall to that ground is turned by whoever draws it.
        // catches: a stage that comes down beside the place it fell on (up to 60 degrees off at Gilly), and one
        // left in orbit handed on turned like the path past the planet.
        [Theory]
        [InlineData(FromIke, "Ike", true)]
        [InlineData("gilly-ground-kerbin-orbit", "Gilly", true)]
        [InlineData(FromBop, "Bop", true)]
        [InlineData(FromBop, "Bop", false)]
        [InlineData(FromTal, "Tal", true)]
        [InlineData(FromTal, "Tal", false)]
        [InlineData(FromTal, "Wal", false)]
        [InlineData(FromLowTal, "Wal", false)]
        public void AStageDroppedAtTheMoon_TurnsWithItsGroundOnce(string name, string moon, bool falls)
        {
            ForgedFlight f = Make(name);
            Recording ship = f.Tree.Recordings.Values.Where(r => r.OrbitSegments.Any(s => s.bodyName == moon)).OrderBy(r => r.StartUT).First();
            OrbitSegment at = ship.OrbitSegments.First(s => s.bodyName == moon);
            double mid = at.startUT + 0.3 * (at.endUT - at.startUT), end = at.startUT + 0.6 * (at.endUT - at.startUT);
            Recording stage = LandingCompanionTests.From(ship, at.startUT + 1.0, "stage-1");
            LandingCompanionTests.Until(stage, end);
            OrbitSegment orbit = stage.OrbitSegments.First(s => s.bodyName == moon), fall = orbit;
            orbit.endUT = fall.startUT = mid;
            fall.endUT = end;
            fall.isPredicted = falls;
            stage.OrbitSegments = new List<OrbitSegment> { orbit, fall };
            TrackSection section = stage.TrackSections.First(s => s.checkpoints != null && s.checkpoints.Any(c => c.bodyName == moon));
            section.checkpoints = new List<OrbitSegment> { orbit };
            section.startUT = orbit.startUT;
            section.endUT = mid;
            stage.TrackSections = new List<TrackSection> { section };
            stage.Points = new List<TrajectoryPoint>();
            stage.VesselPersistentId = 990077u;
            stage.RecordedVesselGuid = "stage-launch";
            stage.IsDebris = true;
            stage.ChainId = stage.ChildBranchPointId = null;
            stage.TerminalStateValue = falls ? TerminalState.Destroyed : TerminalState.Orbiting;
            stage.TerminalPosition = null;
            stage.EndpointBodyName = moon;
            stage.TerminalOrbitBody = falls ? null : moon;
            stage.TerminalOrbitLAN = orbit.longitudeOfAscendingNode;
            stage.ExplicitEndUT = end;
            var drop = new BranchPoint { Id = "drop", UT = at.startUT + 1.0, Type = BranchPointType.JointBreak, SplitCause = "DECOUPLE" };
            drop.ParentRecordingIds.Add(ship.RecordingId);
            drop.ChildRecordingIds.Add(stage.RecordingId);
            stage.ParentBranchPointId = drop.Id;
            f.Tree.BranchPoints.Add(drop);
            f.Tree.AddOrReplaceRecording(stage);
            f.Committed.Add(stage);

            LoopFlight l = PlayWith(world, f);
            AimOf(l);
            Assert.Contains(stage.RecordingId, l.Unit.ReaimPlan.Value.LaunchPieces.TurnedIds);
            double most = 0.0;
            for (long k = 0; k < 6; k++)
            {
                IPlaybackTrajectory drawn = ReaimPlaybackResolver.Shared.ResolvePieceForFrame(
                    l.Unit.ResolveReaimMemberKey(l.Unit.LaterPieceTransferRecordingId, l.Unit.LaterPieceTransferSegments),
                    l.Unit.LaterPieceTransferSegments, stage, l.Unit.ReaimPlan.Value, l.Unit.ReaimSchedule.Value, k, out _);
                MoonWindowTurn turn = l.Unit.MoonLaunch.Turns.For(k);
                double ground = turn.TurnDegrees + turn.Exit.ExtraDegreesOn(moon);
                double By(double lan) => OrbitArrivalTurn.Wrap180(lan - orbit.longitudeOfAscendingNode - ground);
                Assert.Equal(0.0, By(drawn.OrbitSegments[0].longitudeOfAscendingNode), 6);
                if (falls)
                {
                    Assert.True(GhostPlaybackLogic.IsGroundEndingPredictedTail(drawn, drawn.OrbitSegments[1]));
                    Assert.Equal(fall.longitudeOfAscendingNode, drawn.OrbitSegments[1].longitudeOfAscendingNode, 9);
                }
                else
                {
                    Assert.Equal(0.0, By(drawn.OrbitSegments[1].longitudeOfAscendingNode), 6);
                    Assert.Equal(0.0, By(drawn.TerminalOrbitLAN), 6);
                }
                most = Math.Max(most, Math.Abs(turn.Exit.ExtraDegreesOn(moon)));
            }
            Assert.True(most > 0.1);
        }

        // catches: samples recorded on the coast that is aimed again still drawn on the map, beside the coast the
        // ship flies, and samples of a burn past it taken off the map with them.
        [Theory]
        [InlineData(FromIke, "Duna")]
        [InlineData(FromBop, "Jool")]
        [InlineData(FromPol, "Jool")]
        [InlineData(FromGilly, "Eve")]
        [InlineData(FromTal, "Wal")]
        [InlineData(FromTal, "Urlum")]
        public void SamplesOnTheAimedCoast_AreNotDrawnOnTheMap(string name, string planet)
        {
            ForgedFlight f = Make(name);
            Recording ship = f.Tree.Recordings.Values.First(r => r.OrbitSegments.Any(s => s.bodyName == planet));
            int si = ship.OrbitSegments.FindIndex(s => s.bodyName == planet);
            OrbitSegment coast = ship.OrbitSegments[si], before = coast, after = coast;
            double from = coast.startUT + 0.05 * (coast.endUT - coast.startUT), to = from + 300.0;
            before.endUT = from;
            after.startUT = to;
            ship.OrbitSegments[si] = before;
            ship.OrbitSegments.Insert(si + 1, after);
            int ti = ship.TrackSections.FindIndex(s => s.checkpoints != null && s.checkpoints.Any(c => c.bodyName == planet));
            TrackSection whole = ship.TrackSections[ti], first = whole, last = whole;
            int ci = whole.checkpoints.FindIndex(c => c.bodyName == planet);
            first.checkpoints = whole.checkpoints.Take(ci).Concat(new[] { before }).ToList();
            first.endUT = from;
            last.checkpoints = new[] { after }.Concat(whole.checkpoints.Skip(ci + 1)).ToList();
            last.startUT = to;
            TrajectoryMath.BoundaryFrame.BodyRotation rotation = ((IStationGeometrySource)world.Bodies).BodyRotationOf(planet).Value;
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(coast, world.Bodies.GravParameter(planet), out TwoBodyOrbit orbit));
            var samples = new List<TrajectoryPoint>();
            for (int i = 0; i <= 30; i++)
            {
                double ut = from + 10.0 * i;
                TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(orbit.GetPositionAtUT(ut), rotation, ut,
                    out double latitude, out double longitude, out double altitude);
                samples.Add(new TrajectoryPoint { ut = ut, bodyName = planet, latitude = latitude, longitude = longitude,
                    altitude = altitude, rotation = UnityEngine.Quaternion.identity });
            }
            var sampled = new TrackSection { startUT = from, endUT = to, referenceFrame = ReferenceFrame.Absolute,
                environment = SegmentEnvironment.ExoBallistic, frames = samples, checkpoints = new List<OrbitSegment>(),
                source = TrackSectionSource.Active };
            ship.TrackSections.RemoveAt(ti);
            ship.TrackSections.InsertRange(ti, new[] { first, sampled, last });
            ship.Points = ship.Points.Concat(samples).OrderBy(p => p.ut).ToList();

            LoopFlight l = PlayWith(world, f);
            MoonLaunchAim aim = AimOf(l);
            MoonBend bend = Assert.Single((planet == "Wal" ? aim.Inner : aim).Bends.All);
            Assert.InRange(bend.EndUT, to, double.PositiveInfinity);
            int index = l.Committed.FindIndex(r => r.RecordingId == ship.RecordingId);
            Recording drawn = l.Committed[index];
            for (long k = 0; k < 8; k++)
            {
                double live = l.Unit.LaunchUTForCycle(k) + from + 150.0 - l.Unit.SpanStartUT;
                Assert.True(GhostTrajectoryPolylineRenderer.TryResolveReaimedLegFilter(
                    index, drawn, live, l.Units, out ReaimedLegFilter filter));
                Assert.True(filter.Supersedes(drawn.OrbitSegments, planet, from, to));
                Assert.Equal("Sun", filter.TransferBody);
                // The orbit past the course change is only turned: what was recorded there is still on it.
                Assert.False(filter.Supersedes(drawn.OrbitSegments, planet, bend.EndUT + 1.0, bend.EndUT + 2.0));
                // In flight the same samples lie on the coast as it is flown, turned with the planet's ground.
                IPlaybackTrajectory flown = ReaimPlaybackResolver.Shared.ResolveForFrame(
                    l.Unit.ResolveReaimMemberKey(drawn.RecordingId, drawn.OrbitSegments), drawn,
                    l.Unit.ReaimPlan.Value, l.Unit.ReaimSchedule.Value, k, out _);
                OrbitSegment own = flown.OrbitSegments.First(s => s.bodyName == planet && s.startUT <= from && s.endUT >= to - 1e-3);
                State(own, world.Bodies.GravParameter(planet), from + 150.0, out Vector3d onOrbit, out _);
                State(coast, world.Bodies.GravParameter(planet), from + 150.0, out Vector3d asRecorded, out _);
                Assert.True((onOrbit - asRecorded).magnitude > 1000.0);
            }
        }

        // catches: a lander that leaves the moon with its ship drawn on its recorded orbits on the map and on the
        // aimed ones in flight, and one handed a solved path round the Sun.
        [Theory]
        [InlineData(FromPol, "Pol", "Jool")]
        [InlineData(FromBop, "Bop", "Jool")]
        public void AShipLetGoAtTheMoon_IsOnTheMapWhereItFlies(string name, string moon, string planet)
        {
            ForgedFlight f = Make(name);
            List<OrbitSegment> all = f.Tree.Recordings.Values.SelectMany(r => r.OrbitSegments).OrderBy(s => s.startUT).ToList();
            OrbitSegment atMoon = all.Last(s => s.bodyName == moon), way = all.First(s => s.bodyName == planet && s.startUT >= atMoon.endUT - 5.0);
            double end = way.startUT + 0.6 * (way.endUT - way.startUT);
            List<Recording> mates = LandingCompanionTests.LetGo(f, atMoon.startUT + 0.5 * (atMoon.endUT - atMoon.startUT));
            BranchPoint parting = f.Tree.BranchPoints.Last();
            parting.Type = BranchPointType.JointBreak;
            foreach (Recording m in mates.ToList())
            {
                if (m.StartUT >= end)
                {
                    LandingCompanionTests.Drop(f, m);
                    mates.Remove(m);
                    continue;
                }
                m.ParentAnchorRecordingId = parting.ParentRecordingIds[0];
                m.TerminalPosition = null;
                if (!(m.EndUT > end))
                    continue;
                LandingCompanionTests.Until(m, end);
                m.TerminalStateValue = TerminalState.SubOrbital;
                m.EndpointBodyName = planet;
                m.TerminalOrbitBody = null;
            }
            LoopFlight l = PlayWith(world, f);
            Assert.Equal(2, AimOf(l).Bends.All.Count);
            Recording mate = mates.Last(m => m.OrbitSegments.Any(s => s.bodyName == planet));
            int index = l.Committed.FindIndex(r => r.RecordingId == mate.RecordingId);
            List<OrbitSegment> recorded = l.Committed[index].OrbitSegments;
            List<OrbitSegment> effective = GhostMapPresence.ResolveEffectiveMapOrbitSegments(index, mate.RecordingId, recorded,
                l.Unit.LaunchUTForCycle(1) + (way.startUT + 100.0 - l.Unit.SpanStartUT), l.Units, out _);
            Assert.NotSame(recorded, effective);
            Assert.True(GhostPlaybackLogic.DrawsOwnOrbits(l.Units, index));
            bool Refused(List<OrbitSegment> list)
            {
                lines.Clear();
                Parsek.MapRender.PhaseFactory.BuildPhaseChain(l.Committed[index], index, 0, mate.StartUT, mate.EndUT,
                    orbitSegmentsOverride: list, reaimAncestorBody: l.Unit.ReaimPlan.Value.CommonAncestor, overrideIsLaunchPath: true);
                return lines.Exists(s => s.Contains("handed a re-aimed segment override"));
            }
            Assert.False(Refused(effective));
            var solved = new List<OrbitSegment>(effective) { new OrbitSegment { bodyName = "Sun", startUT = end, endUT = end + 1e6, semiMajorAxis = 2e10 } };
            Assert.True(Refused(solved));
        }
    }
}
