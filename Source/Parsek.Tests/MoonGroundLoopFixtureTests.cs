using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The recorded flight from Minmus's ground to Duna (B49G, `minmus-ground-duna-recorded`) looped by
    /// the real unit builder, clock and window resolver on stock orbit objects, windows 0 to 10
    /// (plan-reaim-moon-launch.md sections 11 and 12): pad and climb over the ground they were flown
    /// over, the wait on the recorded parking orbit, the burns on the orbits either side of them, and the
    /// gaps where the ship passes from one body to the next.
    /// </summary>
    [Collection("Sequential")]
    public class MoonGroundLoopFixtureTests : IDisposable
    {
        internal const string Fixture = "minmus-ground-duna-recorded";
        private const long Windows = 20;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public MoonGroundLoopFixtureTests(ITestOutputHelper output) { this.output = output; Reset(); }

        public void Dispose()
        {
            Reset();
            OrbitDepartureTurn.SwitchOffForTesting = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
        }

        private static void Reset()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            OptimizerRepeatPassSweepTests.Reset();
        }

        private static Vector3d OnOrbit(OrbitSegment s, CelestialBody body, double ut)
            => new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body).getRelativePositionAtUT(ut);

        // A place over the ground as it stands in space at ut, in the frame of OnOrbit.
        private static Vector3d InSpace(CelestialBody b, double lat, double lon, double alt, double ut, double zup)
        {
            double la = lat * Math.PI / 180.0, lo = (lon + b.initialRotation + 360.0 * (ut / b.rotationPeriod % 1.0) - zup) * Math.PI / 180.0;
            return new Vector3d(Math.Cos(la) * Math.Cos(lo), Math.Cos(la) * Math.Sin(lo), Math.Sin(la)) * (b.Radius + alt);
        }

        private OrbitArrivalTurnFixtureTests.LoadedUnit Load(StockReaimBodies stock)
        {
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            MissionLoopUnitBuilder.SuppressLogging = false;
            return OrbitArrivalTurnFixtureTests.BuildUnit(Fixture,
                c => CommittedListOptimizer.PopulateLoopSyncParentIndices(c),
                stock.AsInTheGame());
        }

        // The build: timed to Minmus, every window turned with its ground, and the one whole revolution flown on
        // rails kept for a window that cannot turn.
        // catches: the flight refused, or aimed as a launch from Kerbin.
        [Fact]
        public void TheRecordedFlight_IsTimedToMinmus_AndTurnsWithItsGround()
        {
            using (var stock = new StockReaimBodies())
            {
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load(stock);
                MoonPadWait pad = u.Unit.MoonLaunch.Pad;
                Assert.Single(lines, l => l.Contains("moon launch Minmus->Kerbin->Duna TIMED to the moon (moonExit=5301701.76")
                    && l.Contains(" padDay=40400.0s parkOrbit=4587.2s waitRevs0=9 "));
                Assert.Contains(lines, l => l.Contains("ENGAGED re-aim Kerbin->Duna via Sun; ") && l.Contains("moon launch: moon=Minmus "));
                string line = Assert.Single(lines, l => l.Contains("moon turn "));
                Assert.Contains("moon turn ELIGIBLE (Minmus, aimed on the way [from ship=2708531065 ", line);
                Assert.Contains(", from its ground): window 0 turn=62.179deg ", line);
                Assert.DoesNotContain(lines, l => l.Contains("PAD-ALIGN") || l.Contains("LAUNCH HOLD engaged"));
                Assert.Equal(3, u.Unit.MemberIndices.Length);
                Assert.Equal(5285597.1878161235, pad.ParkEndUT, 3);
                OrbitSegment lap = u.Committed.SelectMany(r => r.OrbitSegments).Single(s => Math.Abs(s.endUT - pad.ParkEndUT) < 1e-3);
                Assert.True(lap.startUT <= pad.RevolutionStartUT);
                Assert.Empty(u.Unit.LoiterCuts ?? new List<GhostPlaybackLogic.LoopCut>());
            }
        }

        // Turned, the ship lifts off when the ground stands right for its way to Kerbin's edge and never waits:
        // it joins at Minmus's edge, Kerbin's and Duna's, with a bend at the first two. With the turn switched
        // off it is on a whole Minmus day and waits in orbit until Minmus is back, and Kerbin's edge is a step.
        // catches: a climb off its ground, a turn that parts from the orbits it is drawn beside, a wait lost.
        [Theory]
        [InlineData(0.0, true)]
        [InlineData(137.0, true)]
        [InlineData(0.0, false)]
        [InlineData(137.0, false)]
        public void EveryWindow_ClimbsFromItsGround_AndJoinsAtEveryEdge(double zup, bool turns)
        {
            using (var stock = new StockReaimBodies(zup))
            {
                OrbitDepartureTurn.SwitchOffForTesting = !turns;
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load(stock);
                GhostPlaybackLogic.LoopUnit unit = u.Unit;
                MoonPadWait pad = unit.MoonLaunch.Pad;
                List<IPlaybackTrajectory> all = u.Committed.Cast<IPlaybackTrajectory>().ToList();
                var set = new GhostPlaybackLogic.LoopUnitSet(
                    new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                    unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
                Recording t = u.Committed[u.TransferMemberIndex];
                ReaimMemberKey key = unit.ResolveReaimMemberKey(t.RecordingId, t.OrbitSegments);
                CelestialBody minmus = stock["Minmus"], kerbin = stock["Kerbin"], duna = stock["Duna"], sun = stock["Sun"];
                OrbitSegment lap = u.Committed.SelectMany(r => r.OrbitSegments).Single(s => Math.Abs(s.endUT - pad.ParkEndUT) < 1e-3);
                Assert.Equal(turns, unit.MoonLaunch.Turns != null);
                double Bend(OrbitSegment a, CelestialBody of, double rec, double live, OrbitSegment b, CelestialBody parent, double recB)
                {
                    Vector3d V(OrbitSegment s, CelestialBody c, double ut) => new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis,
                        s.longitudeOfAscendingNode, s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, c).getOrbitalVelocityAtUT(ut);
                    return OrbitDepartureTurn.AngleDeg(V(a, of, rec), V(b, parent, recB) - of.orbit.getOrbitalVelocityAtUT(live));
                }
                double kerbinExit = u.Plan.RecordedSoiExitUT, dunaEntry = u.Plan.RecordedArrivalUT;
                int joins = 0;
                double worstBend = 0, worstJoin = 0, worstEdge = 0, worstDuna = 0, worstJump = 0, worstPoint = 0, worstKerbin = 0, worstOff = 0;
                var revs = new List<long>();
                for (long k = 0; k <= Windows; k++)
                {
                    string at = "window " + k.ToString(IC);
                    MoonWindow w = unit.MoonLaunch.WindowAt(k);
                    revs.Add(w.WaitRevolutions);
                    double launch = unit.LaunchUTForCycle(k), days = (launch - unit.SpanStartUT) / pad.PadDaySeconds;
                    if (!turns)
                        Assert.Equal(Math.Round(days), days, 9);
                    Assert.Equal(!turns, w.TurnDegrees == 0.0);
                    if (turns)
                        Assert.Equal(0, w.WaitRevolutions);
                    Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                        key, t.OrbitSegments, u.Plan, u.Schedule, k, out List<OrbitSegment> drawn, out _), at);
                    double Live(double rec) => launch + (rec - unit.SpanStartUT) + (rec > pad.ParkEndUT ? w.WaitSeconds : 0.0);

                    // Standing, climbing, and every burn and drop out of warp up to Kerbin's edge: how far from
                    // the ground (before the wait) or the place in space (after it) it was recorded at. Turned,
                    // every sample round Minmus is over its own ground, and each one beside an orbit is as near
                    // the drawn orbit as it was to the recorded one.
                    foreach (int m in unit.MemberIndices)
                    {
                        // The samples on the way from Minmus to Kerbin's edge lie on the coast this launch is aimed on.
                        List<TrajectoryPoint> recorded = u.Committed[m].Points;
                        List<TrajectoryPoint> flown = unit.MoonLaunch.Turns?.For(k).Exit.Points(u.Committed[m].RecordingId, recorded) ?? recorded;
                        for (int i = 0; i < recorded.Count && recorded[i].ut < kerbinExit; i++)
                        {
                            TrajectoryPoint p = recorded[i];
                            double live = Live(p.ut);
                            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double shown, out long cycle));
                            Assert.Equal(k, cycle);
                            Assert.Equal(p.ut, shown, 2);
                            BodyFixedTurn turn = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                                m, live, p.ut, all, set, new LoopTurnBackBodiesCache()).BodyFixedShiftFor(p.bodyName);
                            CelestialBody b = stock[p.bodyName];
                            if (turns)
                            {
                                double lat = flown[i].latitude, lon = flown[i].longitude;
                                turn.TurnPlace(ref lat, ref lon, b);
                                Vector3d now = InSpace(b, lat, lon, flown[i].altitude, live, zup),
                                    then = InSpace(b, p.latitude, p.longitude, p.altitude, p.ut, zup);
                                if (p.bodyName == "Minmus")
                                    worstPoint = Math.Max(worstPoint, (now - InSpace(b, p.latitude, p.longitude, p.altitude, live, zup)).magnitude);
                                foreach (OrbitSegment s in t.OrbitSegments.Where(x => x.bodyName == p.bodyName && x.startUT <= p.ut && x.endUT >= p.ut))
                                    foreach (OrbitSegment d in drawn.Where(x => x.bodyName == p.bodyName && x.startUT <= p.ut && x.endUT >= p.ut))
                                    {
                                        worstJoin = Math.Max(worstJoin, Math.Abs((now - OnOrbit(d, b, p.ut)).magnitude - (then - OnOrbit(s, b, p.ut)).magnitude));
                                        joins++;
                                    }
                                continue;
                            }
                            double back = turn.Seconds;
                            if (p.ut < pad.ParkEndUT)
                                Assert.Equal(0.0, back);
                            double turned = OrbitArrivalTurn.Wrap180((live - p.ut - back) / b.rotationPeriod * 360.0);
                            worstPoint = Math.Max(worstPoint, Math.Abs(turned) * Math.PI / 180.0 * (b.Radius + p.altitude));
                        }
                    }

                    // The wait: on the recorded lap all the way, and the place never jumps.
                    double from = launch + (pad.RevolutionStartUT - unit.SpanStartUT), to = from + w.WaitSeconds + pad.ParkPeriodSeconds;
                    Vector3d? before = null;
                    for (double ut = from + 0.5; ut < to - 0.5; ut += 20.0)
                    {
                        Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out double loopUT, out _));
                        Assert.InRange(loopUT, pad.RevolutionStartUT - 1e-6, pad.ParkEndUT + 1e-6);
                        Vector3d here = OnOrbit(lap, minmus, loopUT);
                        if (before.HasValue)
                        {
                            double speed = Math.Sqrt(minmus.gravParameter * (2.0 / ((here + before.Value) * 0.5).magnitude - 1.0 / lap.semiMajorAxis));
                            worstJump = Math.Max(worstJump, Math.Abs((here - before.Value).magnitude - 20.0 * speed));
                        }
                        before = here;
                    }

                    // The edges of Minmus, Kerbin and Duna, in the window the resolver draws.
                    double exitLive = Live(pad.MoonExitUT), shift = u.Plan.RecordedDepartureUT - u.Schedule.DepartureUTForWindow(k);
                    Assert.Equal(Live(u.Plan.RecordedDepartureUT), u.Schedule.DepartureUTForWindow(k), 2);
                    double Gap(OrbitSegment a, CelestialBody of, OrbitSegment b, CelestialBody parent, double rec, double live)
                        => (of.orbit.getRelativePositionAtUT(live) + OnOrbit(a, of, rec) - OnOrbit(b, parent, rec)).magnitude;
                    List<OrbitSegment> legs = drawn.Where(s => s.bodyName == "Sun").ToList();
                    double edge = Gap(drawn.Last(s => s.bodyName == "Minmus"), minmus, drawn.First(s => s.bodyName == "Kerbin"), kerbin, pad.MoonExitUT, exitLive)
                        / minmus.sphereOfInfluence;
                    double kerbinGap = Gap(drawn.Last(s => s.bodyName == "Kerbin"), kerbin, legs[0], sun, kerbinExit, kerbinExit - shift);
                    double dunaGap = Gap(drawn.First(s => s.bodyName == "Duna"), duna, legs[legs.Count - 1], sun, dunaEntry, dunaEntry - shift);
                    worstEdge = Math.Max(worstEdge, edge);
                    worstKerbin = Math.Max(worstKerbin, kerbinGap);
                    worstDuna = Math.Max(worstDuna, dunaGap);
                    worstOff = Math.Max(worstOff, Math.Abs(unit.MoonLaunch.OffBestSeconds(k)));
                    double moonBend = Bend(drawn.Last(s => s.bodyName == "Minmus"), minmus, pad.MoonExitUT, exitLive,
                        drawn.First(s => s.bodyName == "Kerbin"), kerbin, pad.MoonExitUT);
                    double kerbinBend = Bend(drawn.Last(s => s.bodyName == "Kerbin"), kerbin, kerbinExit, kerbinExit - shift, legs[0], sun, kerbinExit);
                    worstBend = Math.Max(worstBend, Math.Max(moonBend, kerbinBend));
                    output.WriteLine(string.Format(IC, "{0}: launch {1:F0}, turn {7:F2} deg, {2} revolutions more, Minmus {3:F4} SOI off bend {8:F2} deg, Kerbin edge {4:F3} km bend {9:F2} deg, Duna edge {5:F0} m, off best {6:F1} d",
                        at, launch, w.WaitRevolutions, edge, kerbinGap / 1000.0, dunaGap, unit.MoonLaunch.OffBestSeconds(k) / 21600.0,
                        w.TurnDegrees, moonBend, kerbinBend));
                }
                output.WriteLine(string.Format(IC, "worst: Minmus {0:F3} SOI, Duna {1:F2} m, Kerbin {2:F0} km, samples {3:F2} m, wait {4:F2} m, off best {5:F1} d, revolutions {6}",
                    worstEdge, worstDuna, worstKerbin / 1000.0, worstPoint, worstJump, worstOff / 21600.0, string.Join(" ", revs))
                    + string.Format(IC, ", bend {0:F2} deg, beside its orbit {1:F2} m ({2} samples)", worstBend, worstJoin, joins));
                Assert.True(worstPoint < 1.0, worstPoint.ToString("R", IC));
                Assert.True(worstJump < 20.0, worstJump.ToString("R", IC));
                Assert.True(worstEdge < MoonLaunchPlanner.MaxMoonExitMissSoi * 1.01, worstEdge.ToString("R", IC));
                Assert.True(worstDuna < 100.0, worstDuna.ToString("R", IC));
                Assert.True(worstOff < 26.0 * 21600.0, worstOff.ToString("R", IC));
                if (turns)
                {
                    Assert.True(worstEdge < 1e-3, worstEdge.ToString("R", IC));
                    Assert.True(worstKerbin < 100.0, worstKerbin.ToString("R", IC));
                    Assert.True(worstOff < 25.0 * 21600.0, worstOff.ToString("R", IC));
                    Assert.True(worstBend < 20.0, worstBend.ToString("R", IC));
                    Assert.True(worstJoin < 5.0, worstJoin.ToString("R", IC));
                    Assert.True(joins > 100, joins.ToString(IC));
                    return;
                }
                Assert.Contains(lines, l => l.Contains("moon turn not eligible reason=switch-off"));
                // Kerbin's edge is the known step of a launch that does not turn (plan section 13): at most one
                // sphere's radius, and the same in every window.
                Assert.True(worstKerbin < 1.001 * kerbin.sphereOfInfluence, worstKerbin.ToString("R", IC));
            }
        }
    }
}
