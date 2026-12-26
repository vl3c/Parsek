using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Parsek.Tests.Generators;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The turned windows of a looped flight from the Mun (plan-reaim-moon-launch.md step 7, owner
    /// rulings 2026-12-22 "No jump" and "the ship leaves the moon where the moon is"): the recorded
    /// flight through the real unit builder, clock and resolver on stock orbit objects, windows 0 to 20,
    /// then the rules for everything that keeps its whole moon orbits.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimMoonTurnTests : IDisposable
    {
        private const long Windows = 20;
        private const string MunFixture = "mun-duna-recorded", MinmusFixture = "minmus-duna-recorded",
            MinmusParkFixture = "minmus-kpark-duna-recorded";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public ReaimMoonTurnTests(ITestOutputHelper output) { this.output = output; Reset(); }

        public void Dispose()
        {
            Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
        }

        private static void Reset()
        {
            OrbitDepartureTurn.SwitchOffForTesting = false;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            OptimizerRepeatPassSweepTests.Reset();
        }

        private void Listen()
        {
            lines.Clear();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        private static OrbitArrivalTurnFixtureTests.LoadedUnit Load(string fixture)
            => OrbitArrivalTurnFixtureTests.BuildUnit(fixture,
                c => CommittedListOptimizer.PopulateLoopSyncParentIndices(c),
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true));

        private static List<OrbitSegment> Ask(OrbitArrivalTurnFixtureTests.LoadedUnit u, long window,
            out ReaimPlaybackResolver.WindowDecision decision)
        {
            Recording t = u.Committed[u.TransferMemberIndex];
            ReaimMemberKey key = u.Unit.ResolveReaimMemberKey(t.RecordingId, t.OrbitSegments);
            Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                key, t.OrbitSegments, u.Plan, u.Schedule, window, out List<OrbitSegment> segments, out long w));
            Assert.Equal(window, w);
            Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                key, t.OrbitSegments, u.Plan, u.Schedule, window, out decision));
            return segments;
        }

        private static Vector3d At(OrbitSegment s, CelestialBody body, double ut)
            => new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body).getRelativePositionAtUT(ut);

        // The recordings that turn with the transfer member, as the flight scene hands them to the ghosts.
        private static List<IPlaybackTrajectory> TurnedPieces(OrbitArrivalTurnFixtureTests.LoadedUnit u, long window)
        {
            List<IPlaybackTrajectory> all = u.Committed.Cast<IPlaybackTrajectory>().ToList();
            Assert.Equal(u.Unit.ReaimPlan.Value.LaunchPieces.TurnedIds.Length, ParsekFlightPlaybackHost.SubstituteLaterPieces(
                u.Unit, u.Unit.LaunchUTForCycle(window) + 100.0, all));
            return all.OfType<ReaimedPieceTrajectory>().Cast<IPlaybackTrajectory>().ToList();
        }

        private static double Wrap(double degrees) => OrbitArrivalTurn.Wrap180(degrees);

        private static GhostPlaybackLogic.LoopUnitSet SetOf(GhostPlaybackLogic.LoopUnit u)
            => new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [u.OwnerIndex] = u },
                u.MemberIndices.ToDictionary(i => i, i => u.OwnerIndex));

        // Where the drawn path hands over from one body to the next, and that the ship is at its moon when
        // it leaves it. Minmus's orbit is tilted 6 degrees, so its windows turn about that orbit's own
        // normal. The world frame's own angle must not matter.
        // catches: the 84,000 km jump at Kerbin's edge, a turn that leaves the Mun behind, and a launch
        // time and a window build that disagree about the turn.
        [Theory]
        [InlineData(MunFixture, "Mun", 0.0, 2.0)]
        [InlineData(MunFixture, "Mun", 137.0, 2.0)]
        [InlineData(MinmusFixture, "Minmus", 0.0, 6.0)]
        [InlineData(MinmusFixture, "Minmus", 137.0, 6.0)]
        [InlineData(MinmusParkFixture, "Minmus", 0.0, 6.0)]
        [InlineData(MinmusParkFixture, "Minmus", 137.0, 6.0)]
        public void EveryWindow_JoinsAtTheMoonAtKerbinsEdgeAndAtDuna(
            string fixture, string moonName, double zupAngleDeg, double mostBend)
        {
            using (var stock = new StockReaimBodies(zupAngleDeg))
            {
                Listen();
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load(fixture);
                GhostPlaybackLogic.LoopUnit unit = u.Unit;
                ReaimMissionPlan plan = u.Plan;
                Assert.True(plan.MoonTurnEligible, string.Join("\n", lines.Where(l => l.Contains("turn"))));
                bool tilted = moonName == "Minmus";
                Assert.Equal(tilted, plan.MoonTurnAxis != null);
                Assert.Single(lines, l => l.Contains("moon turn ELIGIBLE (" + moonName + (tilted ? ", about its own orbit" : "") + "): window 0 turn="));
                Assert.Equal(unit.PhaseAnchorUT, u.Schedule.PhaseAnchorUT);
                CelestialBody mun = stock[moonName], kerbin = stock["Kerbin"], duna = stock["Duna"], sun = stock["Sun"];
                double moonExitUT = unit.MoonLaunch.MoonExitUT, exitUT = plan.RecordedSoiExitUT, entryUT = plan.RecordedArrivalUT;
                double period = mun.orbit.period, worstMoon = 0, worstEdge = 0, worstDuna = 0, worstOff = 0, worstBend = 0, bends = 0;
                var turns = new List<double>();
                for (long w = 0; w <= Windows; w++)
                {
                    string at = "window " + w.ToString(IC);
                    lines.Clear();
                    List<OrbitSegment> drawn = Ask(u, w, out ReaimPlaybackResolver.WindowDecision d);
                    double psi = d.DepartureTurnDeg;
                    MoonWindow window = unit.MoonLaunch.WindowAt(w);
                    Assert.NotEqual(0.0, psi);
                    Assert.Equal(psi, window.TurnDegrees, 6);
                    string said = Assert.Single(lines, l => l.Contains("departure turn engaged member="));
                    Assert.Contains(" window=" + w.ToString(IC) + " psiD=" + psi.ToString("F3", IC) + " left=", said);
                    Assert.Contains(" moon=" + moonName + " offBest=" + unit.MoonLaunch.OffBestSeconds(w).ToString("F1", IC), said);
                    double left = double.Parse(System.Text.RegularExpressions.Regex.Match(said, @"left=([0-9.]+)").Groups[1].Value, IC);
                    worstBend = Math.Max(worstBend, left);
                    bends += left;

                    // One launch: the clock leaves the moon, Kerbin and the Sun leg where the build says.
                    double shift = plan.RecordedDepartureUT - u.Schedule.DepartureUTForWindow(w);
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(
                        unit, unit.LaunchUTForCycle(w) + 1.0, moonExitUT, out double liveMoonExit));
                    // The moon is as far round Kerbin as the path is turned.
                    Assert.True(Math.Abs(Wrap((liveMoonExit - moonExitUT) / period * 360.0 - psi)) < 1e-4, at);

                    // With a Kerbin parking orbit the first recording holds the moon and the fall from it.
                    List<OrbitSegment> path = TurnedPieces(u, w).SelectMany(p => p.OrbitSegments).Concat(drawn)
                        .OrderBy(s => s.startUT).ToList();
                    OrbitSegment last = path.Last(s => s.bodyName == moonName);
                    OrbitSegment fall = path.First(s => s.bodyName == "Kerbin" && s.startUT >= last.startUT);
                    Vector3d fromMun = mun.orbit.getRelativePositionAtUT(liveMoonExit) + At(last, mun, moonExitUT);
                    worstMoon = Math.Max(worstMoon, (At(fall, kerbin, moonExitUT) - fromMun).magnitude);

                    OrbitSegment escape = drawn.Last(s => s.bodyName == "Kerbin");
                    List<OrbitSegment> legs = drawn.Where(s => s.bodyName == "Sun").ToList();
                    Vector3d ship = kerbin.orbit.getRelativePositionAtUT(exitUT - shift) + At(escape, kerbin, exitUT);
                    worstEdge = Math.Max(worstEdge, (At(legs[0], sun, exitUT) - ship).magnitude);

                    OrbitSegment arrive = drawn.First(s => s.bodyName == "Duna");
                    Vector3d met = duna.orbit.getRelativePositionAtUT(entryUT - shift) + At(arrive, duna, entryUT);
                    worstDuna = Math.Max(worstDuna, (At(legs[legs.Count - 1], sun, entryUT) - met).magnitude);
                    worstOff = Math.Max(worstOff, Math.Abs(unit.MoonLaunch.OffBestSeconds(w)));
                    turns.Add(psi);
                }
                output.WriteLine(string.Format(IC,
                    "{6}: gap at the moon's edge {0:F0} m, at Kerbin's {1:F0} m, at Duna's {2:F0} m, bend {3:F1} deg (mean {7:F1}), off the best day {4:F2} d; turns {5}",
                    worstMoon, worstEdge, worstDuna, worstBend, worstOff / 21600.0, string.Join(" ", turns.Select(t => t.ToString("F0", IC))),
                    fixture + " " + zupAngleDeg.ToString(IC), bends / (Windows + 1)));
                Assert.True(worstMoon < 100.0, worstMoon.ToString("R", IC));
                Assert.True(worstEdge < 100.0, worstEdge.ToString("R", IC));
                Assert.True(worstDuna < 100.0, worstDuna.ToString("R", IC));
                Assert.True(worstBend < mostBend);
                Assert.True(worstOff <= period / 2.0 * 1.02);
                Assert.True(turns.Max() - turns.Min() > 180.0); // or the turn is no question here
            }
        }

        // catches: a reader that still launches on the whole Mun orbit, or finds a window by the other's times.
        [Theory]
        [InlineData(MunFixture)]
        [InlineData(MinmusFixture)]
        [InlineData(MinmusParkFixture)]
        public void EveryClockReader_AgreesOnTheTurnedLaunches(string fixture)
        {
            using (new StockReaimBodies())
            {
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load(fixture);
                GhostPlaybackLogic.LoopUnit unit = u.Unit;
                double off = GhostPlaybackLogic.CompressSpanUT(u.Plan.RecordedDepartureUT, unit.LoiterCuts) - unit.SpanStartUT;
                Assert.Equal(0.0, unit.MoonLaunch.LaunchOffsetSeconds(0));
                for (long k = 0; k <= Windows; k++)
                {
                    double launch = unit.LaunchUTForCycle(k);
                    Assert.Equal(unit.PhaseAnchorUT + k * unit.CadenceSeconds + unit.MoonLaunch.LaunchOffsetSeconds(k), launch, 4);
                    Assert.Equal(launch + off, u.Schedule.DepartureUTForWindow(k), 2);
                    Assert.Equal(u.Schedule.DepartureUTForWindow(k), u.Schedule.RelaunchUTForWindow(k));
                    Assert.True(unit.MoonLaunch.TryResolveWindow(launch + 1e-3 - unit.PhaseAnchorUT, out long now) && now == k);
                    Assert.Equal(k > 0, unit.MoonLaunch.TryResolveWindow(launch - 1.0 - unit.PhaseAnchorUT, out long before));
                    Assert.Equal(Math.Max(0, k - 1), before);
                    Assert.Equal(k, GhostPlaybackLogic.ResolveReaimWindow(unit, launch + 1.0));
                    Assert.Equal(launch, MissionsWindowUI.ComputeNextRelaunchUT(unit, launch - 1.0), 3);
                    Assert.Equal(unit.LaunchUTForCycle(k + 1), MissionsWindowUI.ComputeNextRelaunchUT(unit, launch + 1.0), 3);
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, launch + 100.0, out double loopUT, out long cycle));
                    Assert.Equal(k, cycle);
                    Assert.Equal(unit.SpanStartUT + 100.0, loopUT, 3);
                    Assert.Same(unit.LaunchCutForCycle(k), unit.LaunchCutAt(launch + 100.0));
                    Assert.Equal(unit.MoonLaunch.WindowAt(k).TurnDegrees, unit.LaunchCutForCycle(k).Turn.Degrees);
                    Assert.Null(unit.LaunchCutForCycle(k).TurnAt(u.Plan.RecordedSoiExitUT));
                }
            }
        }

        // The burns are recorded as points over the ground: the ground has turned since, so the point goes
        // back by the time and forward by the window's turn, onto the turned orbits either side of it.
        // catches: a burn drawn at its recorded place in space, the whole turn off its orbit, in any reader.
        [Fact]
        public void ABurnRecordedOverTheGround_LiesOnTheTurnedOrbits()
        {
            using (var stock = new StockReaimBodies())
            {
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load(MunFixture);
                GhostPlaybackLogic.LoopUnit unit = u.Unit;
                GhostPlaybackLogic.LoopUnitSet set = SetOf(unit);
                List<IPlaybackTrajectory> all = u.Committed.Cast<IPlaybackTrajectory>().ToList();
                int index = u.TransferMemberIndex, checkedPoints = 0;
                double Compressed(double ut) => GhostPlaybackLogic.CompressSpanUT(ut, unit.LoiterCuts);
                double exitUT = u.Plan.RecordedSoiExitUT;
                List<TrajectoryPoint> before = u.Committed[index].Points.Where(p => p.ut < exitUT).ToList();
                Assert.Contains(before, p => p.bodyName == "Mun");
                for (long k = 0; k <= 5; k++)
                {
                    double psi = unit.MoonLaunch.WindowAt(k).TurnDegrees;
                    foreach (TrajectoryPoint p in before.Where((_, i) => i % 7 == 0))
                    {
                        double day = stock[p.bodyName].rotationPeriod;
                        if (Compressed(p.ut + 0.01) - Compressed(p.ut) < 0.005)
                            continue; // inside a cut: never drawn
                        double live = unit.LaunchUTForCycle(k) + Compressed(p.ut) - unit.SpanStartUT;
                        double map = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                            index, live, p.ut, all, set, new LoopTurnBackBodiesCache()).BodyFixedShiftFor(p.bodyName).Seconds;
                        // How much further round the pole than recorded.
                        double turned = Wrap((live - p.ut - map) / day * 360.0);
                        Assert.True(Math.Abs(Wrap(turned - psi)) < 1e-4,
                            p.bodyName + " " + p.ut.ToString("R", IC) + " turned " + turned.ToString("R", IC) + " want " + psi.ToString("R", IC));

                        var state = new GhostPlaybackState();
                        GhostPlaybackLogic.StampLoopTurnBack(state,
                            GhostPlaybackLogic.ResolveLoopTurnBackBodies(new LoopTurnBackBodiesCache(), index, all, set), live);
                        state.launchCut = unit.LaunchCutForCycle(k);
                        state.bodyFixedShiftSeconds = GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(index, live, p.ut, set);
                        Assert.Equal(map, GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, p.ut).BodyFixedShiftFor(p.bodyName).Seconds, 3);
                        Assert.Equal(map, GhostPlaybackLogic.ResolveStateBodyFixedShiftSeconds(state, p.bodyName).Seconds, 3);
                        Assert.Equal(map, ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(state, p.ut).BodyFixedShiftFor(p.bodyName).Seconds, 3);
                        checkedPoints++;
                    }
                }
                output.WriteLine(checkedPoints.ToString(IC) + " points of " + string.Join(" ", before.Select(p => p.bodyName).Distinct()));
                Assert.True(checkedPoints > 12, checkedPoints.ToString(IC));

                // The map anchors a burn's line to the orbits either side of it: the turned ones, of both bodies.
                Recording t = u.Committed[index];
                List<OrbitSegment> mapList = GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments(
                    index, t.RecordingId, t.OrbitSegments, unit.LaunchUTForCycle(2) + 100.0, set,
                    out TurnedBodies bodies);
                Assert.Same(Ask(u, 2, out _), mapList);
                Assert.True(bodies.Covers("Mun") && bodies.Covers("Kerbin"));
                Assert.False(bodies.Covers("Duna") || bodies.Covers("Sun") || bodies.Covers(null));
            }
        }

        // A moon on an oval orbit goes round at an uneven pace: no turn follows it, and these bodies answer nothing
        // about its orbit, so the ship cannot be aimed on the way either (MoonLaunchAimTests has those that can).
        // catches: any change to a unit that may not turn, and a silent one.
        [Theory]
        [InlineData(MinmusFixture)]
        [InlineData(MinmusParkFixture)]
        public void FromAMoonNoTurnFollows_NothingTurns_BitForBit_AndTheLogSaysWhy(string fixture)
        {
            using (var stock = new StockReaimBodies())
            {
                Orbit round = stock["Minmus"].orbit;
                stock["Minmus"].orbitDriver.orbit = new Orbit(round.inclination, 0.05, round.semiMajorAxis, round.LAN,
                    round.argumentOfPeriapsis, round.meanAnomalyAtEpoch, round.epoch, round.referenceBody);
                OrbitDepartureTurn.SwitchOffForTesting = true;
                OrbitArrivalTurnFixtureTests.LoadedUnit off = Load(fixture);
                List<string> today = Enumerable.Range(0, (int)Windows + 1).Select(w => Bits(off, w)).ToList();
                OrbitDepartureTurn.SwitchOffForTesting = false;
                ReaimPlaybackResolver.Shared.ResetForTesting();
                Listen();
                OrbitArrivalTurnFixtureTests.LoadedUnit on = Load(fixture);
                Assert.False(on.Plan.MoonTurnEligible);
                Assert.Null(on.Plan.MoonTurnAxis);
                Assert.Null(on.Plan.MoonExitAim);
                Assert.Null(on.Unit.MoonLaunch.Turns);
                Assert.Single(lines, l => l.Contains("moon turn not eligible reason=moon-orbit-not-round at=miss=")
                    && l.EndsWith("km; not aimed: the bodies' orbits are not known: leaves Minmus on whole orbits of it", StringComparison.Ordinal));
                Assert.Equal(today, Enumerable.Range(0, (int)Windows + 1).Select(w => Bits(on, w)));
            }
        }

        // The Mun goes round Kerbin's pole and is asked nothing more; Minmus's own normal is found from its
        // elements and carries it, wherever the world frame stands.
        [Theory]
        [InlineData(0.0)]
        [InlineData(137.0)]
        public void OnlyATiltedMoon_IsGivenItsOwnAxis(double zupAngleDeg)
        {
            using (var stock = new StockReaimBodies(zupAngleDeg))
            {
                Assert.Null(ReaimPlaybackResolver.MoonTurnMissesTheMoon("Mun", "Kerbin", 5.0e6, stock["Mun"].orbit.period, out LaunchTurnAxis none, out _));
                Assert.Null(none);
                Assert.Null(ReaimPlaybackResolver.MoonTurnMissesTheMoon("Minmus", "Kerbin", 5.0e6, stock["Minmus"].orbit.period, out LaunchTurnAxis axis, out _));
                Assert.Equal(Math.Cos(6.0 * Math.PI / 180.0), axis.Normal.z, 9);
                Assert.Equal((90.0, 230.0), (axis.PlanetInitialRotationDeg, axis.MoonInitialRotationDeg));
                Assert.Equal(ReaimPlaybackResolver.MoonTurnNoBodies,
                    ReaimPlaybackResolver.MoonTurnMissesTheMoon("Gilly", "Eve", 5.0e6, 1.0e5, out _, out _));
            }
        }

        // catches: a pad lifted off its ground by a turn no ground makes.
        [Fact]
        public void ATiltedTurn_NeedsAFlightThatTouchesNeitherBody()
        {
            string Asked(params string[] touched) => MoonLaunchPlanner.DecideTiltedTurnDecline(
                new HashSet<string>(touched), "Minmus", "Kerbin", false, out string body) + " " + body;
            Assert.Equal(" ", Asked());
            Assert.Equal(" ", Asked("Duna"));
            Assert.Equal("touches-ground-a-tilted-turn-would-move Minmus", Asked("Minmus", "Kerbin"));
            Assert.Equal("touches-ground-a-tilted-turn-would-move Kerbin", Asked("Kerbin", "Duna"));
            // Timed to Minmus's own ground, that ground may be touched; Kerbin's still may not.
            string From(params string[] touched) => MoonLaunchPlanner.DecideTiltedTurnDecline(
                new HashSet<string>(touched), "Minmus", "Kerbin", true, out string body) + " " + body;
            Assert.Equal(" ", From("Minmus", "Duna"));
            Assert.Equal("touches-ground-a-tilted-turn-would-move Kerbin", From("Minmus", "Kerbin"));
        }

        // From Minmus's ground the launches are the times its ground and Minmus have turned alike, and what was
        // flown round each body turns about its own axis.
        // catches: a launch the pad is not back under the climb for, a wait beside a turn, a moon turned with the
        // ship it leaves behind.
        [Fact]
        public void FromTheGroundOfMinmus_EveryWindowTurnsWithTheGround()
        {
            using (var stock = new StockReaimBodies())
            {
                MoonLaunchFixture.Chain c = MoonLaunchFixture.BuildChain(new MoonLaunchFixture.Options { Moon = "Minmus", StartFrom = MoonLaunchFixture.Start.Surface });
                Listen();
                Assert.True(BuildCommitted(c, "minmusground", out GhostPlaybackLogic.LoopUnit unit));
                Assert.Contains(lines, l => l.Contains("moon turn ELIGIBLE (Minmus, about its own orbit, from its ground): window 0 turn="));
                MoonPadWait pad = unit.MoonLaunch.Pad;
                double day = pad.PadDaySeconds, period = unit.MoonLaunch.MoonPeriodSeconds;
                LaunchTurnAxis axis = unit.ReaimPlan.Value.MoonTurnAxis;
                Assert.Equal("Minmus", axis.GroundMoon);
                Vector3d leaves = new Vector3d(axis.MoonAtExit.x + axis.ShipAtExit.x, axis.MoonAtExit.y + axis.ShipAtExit.y, axis.MoonAtExit.z + axis.ShipAtExit.z);
                for (long k = 0; k <= 10; k++)
                {
                    MoonWindow w = unit.MoonLaunch.WindowAt(k);
                    Assert.Equal(0.0, w.WaitSeconds);
                    Assert.NotEqual(0.0, w.TurnDegrees);
                    double shift = unit.LaunchUTForCycle(k) - unit.SpanStartUT;
                    Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(shift / day * 360.0 - w.TurnDegrees), 5);
                    Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(shift / period * 360.0 - w.TurnDegrees), 5);
                    // The orbit round Kerbin starts straight under the point the ship leaves Minmus at; only the
                    // distance from Kerbin differs, by a few hundredths of Minmus's sphere at most.
                    Vector3d want = TrajectoryMath.AxisTurn.About(axis.Normal, w.TurnDegrees).Rotate(axis.MoonAtExit)
                        + TrajectoryMath.AxisTurn.About(new Vector3d(0, 0, 1), w.TurnDegrees).Rotate(axis.ShipAtExit);
                    Vector3d starts = axis.Turn(w.TurnDegrees, "Kerbin").Rotate(leaves);
                    double off = (starts - want).magnitude / stock["Minmus"].sphereOfInfluence;
                    Assert.InRange(OrbitDepartureTurn.AngleDeg(starts, want), 0.0, 1e-5);
                    Assert.True(off < 0.05, "window " + k + " starts " + off.ToString("R", CultureInfo.InvariantCulture) + " SOI off");
                    Assert.True(k == 0 || unit.LaunchUTForCycle(k) > unit.LaunchUTForCycle(k - 1));
                }
            }
        }

        // The wanted launch goes to the nearest step the ground allows, then to the next nearest, then declines.
        [Theory]
        [InlineData(1040.0, 0, 1000.0, 10)]
        [InlineData(1060.0, 0, 1100.0, 11)]
        [InlineData(1040.0, 1, 1100.0, 11)]
        [InlineData(1060.0, 1, 1000.0, 10)]
        [InlineData(1040.0, 2, double.NaN, 0)]
        public void OnStep_TakesTheNearestLaunchTheGroundAllows(double wantedShift, int refused, double launch, int step)
        {
            const double whole = 300.0, period = 5000.0;
            var asked = new List<double>();
            var ground = new MoonGroundSteps(100.0, k => whole, ut =>
            {
                asked.Add(ut);
                return asked.Count <= refused ? new MoonTurnAnswer { Decline = "no-" + asked.Count } : new MoonTurnAnswer { PsiDeg = 1.0 };
            });
            MoonWindowTurn got = MoonLaunchTurns.OnStep(
                new MoonWindowTurn { TurnDegrees = 9.0, ShiftSeconds = wantedShift - whole }, 70000.0, whole, period, ground);
            if (double.IsNaN(launch))
            {
                Assert.Equal("no-1", got.Decline);
                Assert.Equal(0.0, got.TurnDegrees);
                Assert.Equal(new[] { 70700.0, 70800.0 }, asked);
                return;
            }
            Assert.Null(got.Decline);
            Assert.Equal(launch - whole, got.ShiftSeconds, 9);
            Assert.Equal(OrbitArrivalTurn.Wrap180(step * 100.0 / period * 360.0), got.TurnDegrees, 9);
            Assert.Equal(70000.0 + launch - whole, asked[asked.Count - 1], 9);
        }

        // catches: the step taken for a moon that turns the other way, or its own day for the planet's.
        [Theory]
        [InlineData(40400.0, 1077310.52, 41974.0)]
        [InlineData(-40400.0, 1077310.52, 38939.8)]
        public void TurnStep_IsTheMoonsDayAsThePlanetSeesIt(double day, double period, double step)
        {
            var pad = new MoonPadWait(day, 3000.0, 10.0, 20.0);
            Assert.Equal(Math.Abs(day), pad.PadDaySeconds);
            double s = pad.TurnStepSeconds(period);
            Assert.InRange(s, step - 1.0, step + 1.0);
            Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(s / day * 360.0 - s / period * 360.0), 6);
        }

        [Fact]
        public void TheShortestSwing_AndAFrameTurned()
        {
            var x = new Vector3d(1, 0, 0);
            var z = new Vector3d(0, 0, 1);
            var to = new Vector3d(0, 3, 0);
            TrajectoryMath.AxisTurn swing = TrajectoryMath.AxisTurn.Shortest(x, to);
            Assert.InRange((swing.Rotate(x) - new Vector3d(0, 1, 0)).magnitude, 0.0, 1e-12);
            Assert.InRange((swing.Rotate(z) - z).magnitude, 0.0, 1e-12);
            Assert.InRange((TrajectoryMath.AxisTurn.Shortest(x, x * 2.0).Rotate(to) - to).magnitude, 0.0, 1e-12);
            // A turn about x, read in a frame that itself stands turned 90 degrees about the pole, is about -y.
            Vector3d seen = TrajectoryMath.AxisTurn.About(x, 90.0).InFrameAt(90.0).Rotate(z);
            Vector3d want = TrajectoryMath.AxisTurn.About(new Vector3d(0, -1, 0), 90.0).Rotate(z);
            Assert.InRange((seen - want).magnitude, 0.0, 1e-12);
        }

        // catches: a way laid along the wrong half of a plane, and the turn between opposite planes, which has no shortest one.
        [Theory]
        [InlineData(0.0, 1.0, 0.0, -1.0, 0.0, 0.0)]
        [InlineData(0.0, 0.6, 0.8, -1.0, 0.0, 0.0)]
        [InlineData(1.0, 0.0, 0.0, 0.0, 0.0, 1.0)]
        [InlineData(1.0, 0.0, 0.0, 0.0, -1.0, 0.0)]
        [InlineData(-1.0, 0.0, 0.0, 0.0, 1.0, 0.0)]
        public void OneOrbitLaidOntoAnother_KeepsPlaceAndWay(double px, double py, double pz, double vx, double vy, double vz)
        {
            Vector3d position = new Vector3d(2, 0, 0), velocity = new Vector3d(0.1, 1, 0);
            Vector3d to = new Vector3d(px, py, pz), way = new Vector3d(vx, vy, vz);
            TrajectoryMath.AxisTurn onto = TrajectoryMath.AxisTurn.Onto(position, velocity, to * 3.0, way);
            Assert.InRange((onto.Rotate(position) - to * 2.0).magnitude, 0.0, 1e-9);
            Assert.InRange((onto.Rotate(velocity) - (way + to * 0.1)).magnitude, 0.0, 1e-9);
        }

        private static bool BuildCommitted(MoonLaunchFixture.Chain c, string id, out GhostPlaybackLogic.LoopUnit unit)
        {
            Recording rec = MoonLaunchFixture.BuildRecording(c, id);
            var tree = new RecordingTree { Id = "t-" + id, TreeName = id, RootRecordingId = rec.RecordingId, ActiveRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            rec.TreeId = tree.Id;
            Assert.True(TreeCommitService.CommitTree(tree));
            var mission = new Mission("m-" + id, tree.Id, id)
            { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0 };
            return MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                mission, RecordingStore.CommittedTrees.ToList(), RecordingStore.CommittedRecordings.ToList(), 30.0, new MoonLaunchBodies(),
                TransitedBodyRotationMode.Loose, false, out unit);
        }

        // A window that cannot turn leaves on its whole Mun orbit, exactly as before, and says so once.
        // catches: a half-applied turn (the launch moved and the path not, or the other way round).
        [Fact]
        public void AWindowThatDoesNotTurn_IsTodaysBitForBit_AndTheLogSaysWhy()
        {
            using (new StockReaimBodies())
            {
                OrbitDepartureTurn.SwitchOffForTesting = true;
                OrbitArrivalTurnFixtureTests.LoadedUnit off = Load(MunFixture);
                Assert.Null(off.Unit.MoonLaunch.Turns);
                List<string> today = Enumerable.Range(0, 6).Select(w => Bits(off, w)).ToList();
                double period = off.Unit.MoonLaunch.MoonPeriodSeconds;
                for (long k = 0; k <= Windows; k++)
                {
                    double orbits = (off.Unit.LaunchUTForCycle(k) - off.Unit.SpanStartUT) / period;
                    Assert.True(Math.Abs(orbits - Math.Round(orbits)) * period < 1e-2); // the pre-turn launches
                }
                OrbitDepartureTurn.SwitchOffForTesting = false;
                ReaimPlaybackResolver.Shared.ResetForTesting();
                Assert.True(Load(MunFixture).Plan.MoonTurnEligible);

                // The eligible unit's own plan, with every window's solve refused.
                OrbitArrivalTurnFixtureTests.LoadedUnit none = off;
                none.Plan.MoonTurnEligible = true;
                none.Schedule.MoonLaunch = off.Schedule.MoonLaunch.WithTurns(off.Schedule.MoonLaunch.TurnsFrom(
                    off.Schedule.FirstDepartureUT, (w, ut, fixedExit) => new MoonTurnAnswer { Decline = "some-reason", Detail = "why" }));
                Recording t = none.Committed[none.TransferMemberIndex];
                ReaimMemberKey key = ReaimMemberKey.Compute(t.RecordingId, t.OrbitSegments, none.Plan, none.Schedule);
                Listen();
                for (long w = 0; w < today.Count; w++)
                {
                    lines.Clear();
                    Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                        key, t.OrbitSegments, none.Plan, none.Schedule, w, out List<OrbitSegment> segments, out _));
                    Assert.Equal(today[(int)w], Bits(none.Schedule.MoonLaunch.WindowAt(w), segments));
                    Assert.Single(lines, l => l.Contains("departure turn declined: member=" + t.RecordingId + " window=" + w.ToString(IC)
                        + " reason=some-reason (why) - leaves Mun on a whole orbit of it this window"));
                    Assert.DoesNotContain(lines, l => l.Contains("departure turn engaged"));
                }
            }
        }

        private static string Bits(OrbitArrivalTurnFixtureTests.LoadedUnit u, long w)
        {
            List<OrbitSegment> segments = Ask(u, w, out ReaimPlaybackResolver.WindowDecision d);
            Assert.Equal(0.0, d.DepartureTurnDeg);
            return B(u.Unit.PhaseAnchorUT) == B(u.Schedule.PhaseAnchorUT) ? Bits(u.Unit.MoonLaunch.WindowAt(w), segments) : "anchor";
        }

        private static string Bits(MoonWindow m, List<OrbitSegment> segments)
            => B(m.LaunchOffsetSeconds) + B(m.DepartureOffsetSeconds) + B(m.TurnDegrees)
                + string.Join("|", segments.Select(s => s.bodyName + string.Concat(new[] { s.startUT, s.endUT, s.inclination, s.eccentricity,
                    s.semiMajorAxis, s.longitudeOfAscendingNode, s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch }.Select(B))));

        private static string B(double v) => BitConverter.DoubleToInt64Bits(v).ToString("X16", IC) + " ";

        // From the Mun's ground: the Mun keeps one face to Kerbin, so the pad has turned with the orbit.
        // catches: a second turn of the climb, which would lift the ship off beside its pad.
        [Fact]
        public void FromTheGroundOfTheMun_ThePadStaysUnderTheClimb()
        {
            using (var stock = new StockReaimBodies())
            {
                MoonLaunchFixture.Chain c = MoonLaunchFixture.BuildChain(new MoonLaunchFixture.Options { Moon = "Mun", StartFrom = MoonLaunchFixture.Start.Surface });
                Listen();
                Assert.True(BuildCommitted(c, "munground", out GhostPlaybackLogic.LoopUnit unit));
                Assert.True(unit.ReaimPlan.Value.MoonTurnEligible, string.Join("\n", lines.Where(l => l.Contains("turn"))));
                List<IPlaybackTrajectory> all = RecordingStore.CommittedRecordings.Cast<IPlaybackTrajectory>().ToList();
                double day = new MoonLaunchBodies().RotationPeriod("Mun"), kerbinDay = new MoonLaunchBodies().RotationPeriod("Kerbin");
                int turned = 0;
                for (long k = 0; k <= 8; k++)
                {
                    double psi = unit.MoonLaunch.WindowAt(k).TurnDegrees, launch = unit.LaunchUTForCycle(k);
                    if (psi == 0.0) continue;
                    turned++;
                    double climbUT = c.LaunchUT + 100.0, live = launch + climbUT - unit.SpanStartUT;
                    LoopTurnBack climb = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                        unit.OwnerIndex, live, climbUT, all, SetOf(unit), new LoopTurnBackBodiesCache());
                    Assert.False(climb.Bodies.IsOrbitOnly("Mun"));
                    Assert.Equal(0.0, climb.BodyFixedShiftFor("Mun").Seconds);
                    // The ground stands where the turned orbits are.
                    Assert.True(Math.Abs(Wrap((live - climbUT) / day * 360.0 - psi)) < 1e-3);
                    // Kerbin, only ever orbited, is turned back and forward by the turn.
                    double kUT = c.MoonExitUT + 100.0;
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, launch + 1.0, kUT, out double kLive));
                    double shift = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                        unit.OwnerIndex, kLive, kUT, all, SetOf(unit), new LoopTurnBackBodiesCache()).ShiftFor("Kerbin", 0.0).Seconds;
                    Assert.True(Math.Abs(Wrap((kLive - kUT - shift) / kerbinDay * 360.0 - psi)) < 1e-2);
                }
                Assert.True(turned > 6, turned.ToString(IC));
            }
        }

        // ------------------------------------------------------------------ the settling, on plain numbers

        private const double Orbit = 138984.0;

        // The wanted turn drifts with the day at the planet's own pace.
        [Theory]
        [InlineData(0.0, 10.0)]
        [InlineData(-60000.0, 170.0)]
        [InlineData(60000.0, -170.0)]
        [InlineData(1234.0, 180.0)]
        public void TheShift_TurnsTheMoonAsFarAsItsOwnDayAsks_NearestTheBestDay(double offBest, double psi0)
        {
            Func<double, double> want = ut => Wrap(psi0 + (ut - 5.0e6) / 9203545.0 * 360.0);
            MoonWindowTurn t = MoonLaunchTurns.Settle(5.0e6, offBest, Orbit, ut => new MoonTurnAnswer { PsiDeg = want(ut) });
            Assert.Null(t.Decline);
            Assert.True(Math.Abs(Wrap(t.ShiftSeconds / Orbit * 360.0 - want(5.0e6 + t.ShiftSeconds))) < 1e-5);
            Assert.True(Math.Abs(Wrap(t.TurnDegrees - want(5.0e6 + t.ShiftSeconds))) < 1e-5);
            Assert.True(Math.Abs(offBest + t.ShiftSeconds) <= Orbit / 2.0 * 1.02);
        }

        // catches: a refused or never-ending solve that still moves the launch.
        [Fact]
        public void ARefusedOrUnsettledSolve_KeepsTheWholeOrbit()
        {
            MoonWindowTurn refused = MoonLaunchTurns.Settle(5.0e6, 0.0, Orbit, ut => new MoonTurnAnswer { Decline = "x", Detail = "y", PsiDeg = 40.0 });
            Assert.Equal(("x", "y", 0.0, 0.0), (refused.Decline, refused.Detail, refused.ShiftSeconds, refused.TurnDegrees));
            int n = 0;
            MoonWindowTurn wild = MoonLaunchTurns.Settle(5.0e6, 0.0, Orbit, ut => new MoonTurnAnswer { PsiDeg = n++ % 2 == 0 ? 10.0 : 50.0 });
            Assert.Equal((MoonWindowTurn.ReasonNotSettled, 0.0, 0.0), (wild.Decline, wild.ShiftSeconds, wild.TurnDegrees));
            Assert.Equal(MoonLaunchTurns.MaxRounds, n);
            Assert.NotNull(MoonLaunchTurns.Settle(5.0e6, 0.0, Orbit, ut => new MoonTurnAnswer { PsiDeg = double.NaN }).Decline);

            // From the ground of a planet it leaves at the hour, of the two or halfway, that bends its path least there.
            foreach (string bendsLeast in new[] { "halfway", "one", "none" })
            {
                n = 0;
                double one = 10.0 / 360.0 * Orbit, other = 50.0 / 360.0 * Orbit, least = bendsLeast == "one" ? one : 0.5 * (one + other);
                MoonWindowTurn between = MoonLaunchTurns.Settle(5.0e6, 0.0, Orbit, ut => new MoonTurnAnswer { PsiDeg = n++ % 2 == 0 ? 10.0 : 50.0 },
                    solveFixedAt: ut => bendsLeast == "none" ? new MoonTurnAnswer { Decline = "x" }
                        : new MoonTurnAnswer { BendMetersPerSecond = Math.Abs(ut - 5.0e6 - least) });
                bool leaves = bendsLeast != "none";
                Assert.Equal((leaves ? null : MoonWindowTurn.ReasonNotSettled, leaves), (between.Decline, between.ExitFixed));
                Assert.Equal(leaves ? least : 0.0, between.ShiftSeconds, 3);
                Assert.Equal(leaves ? least / Orbit * 360.0 : 0.0, between.TurnDegrees, 6);
            }

            // From a moon too, where the window solves with that moon as it stands then, and the turn is how far it has gone.
            foreach (bool solves in new[] { true, false })
            {
                n = 0;
                MoonWindowTurn there = new MoonLaunchTurns(w => 5.0e6, w => 0.0, Orbit, (w, ut) => new MoonTurnAnswer { PsiDeg = n++ % 2 == 0 ? 10.0 : 50.0 },
                    solveFixedAt: (w, ut) => solves ? new MoonTurnAnswer() : new MoonTurnAnswer { Decline = "x" }).For(0);
                Assert.Equal(solves ? null : MoonWindowTurn.ReasonNotSettled, there.Decline);
                Assert.Equal(solves, there.ShiftSeconds > 0.0);
                Assert.Equal(there.ShiftSeconds / Orbit * 360.0, there.TurnDegrees, 6);
                Assert.InRange(there.TurnDegrees, solves ? 10.0 : 0.0, 50.0);
            }

            // One refused window among turned ones: its own launch is the whole orbit, counted from the
            // unit's turned first launch, and each window is solved once.
            var whole = new MoonLaunchTiming("Mun", Orbit, 19645699.0, 20000.0);
            const double first = 5.0e6;
            int asked = 0;
            double third = first + 3 * 19645699.0 + whole.DepartureOffsetSeconds(3);
            var turns = whole.TurnsFrom(first, (w, ut, fixedExit) =>
            {
                asked++;
                return Math.Abs(ut - third) < 1.0 ? new MoonTurnAnswer { Decline = "x" } : new MoonTurnAnswer { PsiDeg = 36.0 };
            });
            MoonLaunchTiming t = whole.WithTurns(turns);
            double shift0 = turns.For(0).ShiftSeconds;
            Assert.Equal(0.1 * Orbit, shift0, 6);
            Assert.Equal(0.0, t.LaunchOffsetSeconds(0));
            Assert.Equal(whole.LaunchOffsetSeconds(3), t.LaunchOffsetSeconds(3) + shift0, 6);
            Assert.Equal(whole.OffBestSeconds(3), t.OffBestSeconds(3), 6);
            Assert.Equal(0.0, t.WindowAt(3).TurnDegrees);
            Assert.Equal(36.0, t.WindowAt(4).TurnDegrees);
            int before = asked;
            t.WindowAt(3); t.WindowAt(4); t.WindowAt(0);
            Assert.Equal(before, asked);
        }

        // catches: a first launch turned back to before the loop was switched on.
        [Fact]
        public void AFirstWindowTurnedTooEarly_GivesWayToTheNext()
        {
            var s = new ReaimWindowPlanner.ReaimWindowSchedule
            {
                Valid = true, FirstDepartureUT = 9.0e6, PhaseAnchorUT = 8.9e6, CadenceSeconds = 19645699.0, SynodicPeriodSeconds = 19645699.0,
                MoonLaunch = new MoonLaunchTiming("Mun", Orbit, 19645699.0, 20000.0, notBeforeUT: 8.95e6, moonExitUT: 5.0e6),
            };
            ReaimWindowPlanner.ReaimWindowSchedule later = MoonLaunchPlanner.StartOneWindowLater(s);
            Assert.Equal(s.DepartureUTForWindow(1), later.DepartureUTForWindow(0), 3);
            Assert.Equal(s.DepartureUTForWindow(7), later.DepartureUTForWindow(6), 3);
            Assert.Equal(s.MoonLaunch.OffBestSeconds(4), later.MoonLaunch.OffBestSeconds(3), 3);
            Assert.Equal(later.FirstDepartureUT - later.PhaseAnchorUT, s.FirstDepartureUT - s.PhaseAnchorUT, 3);
            Assert.Equal((5.0e6, 8.95e6), (later.MoonLaunch.MoonExitUT, later.MoonLaunch.NotBeforeUT));
        }
    }
}
