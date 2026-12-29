using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Parsek.MapRender;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// A looped flight with a big burn round the Sun, aimed from that burn (KeptFirstLeg, steps 1 and 2 of
    /// docs/dev/plans/plan-reaim-two-arc-trips.md): the recorded flights through the real unit builder, clock
    /// and resolver on stock orbit objects, windows 0 to 10; then what is refused, and that everything else,
    /// an older loop of the same flight included, is bit for bit what it is without the kept leg.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimKeptFirstLegTests : IDisposable
    {
        private const long Windows = 10;
        private const string Return = "kerbin-return-recorded";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public ReaimKeptFirstLegTests(ITestOutputHelper output) { this.output = output; Reset(); }

        public void Dispose()
        {
            Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
        }

        private static void Reset()
        {
            KeptFirstLeg.OffForTesting = KeptFirstLeg.FlyWholeStayForTesting = false;
            GroundLaunch.OffForTesting = false;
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

        internal static OrbitArrivalTurnFixtureTests.LoadedUnit Load(string fixture, Action<List<Recording>> mutate = null)
            => OrbitArrivalTurnFixtureTests.BuildUnit(fixture,
                c => { mutate?.Invoke(c); CommittedListOptimizer.PopulateLoopSyncParentIndices(c); },
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true), keptLeg: true);

        internal static bool Ask(OrbitArrivalTurnFixtureTests.LoadedUnit u, long window,
            out List<OrbitSegment> segments, out ReaimPlaybackResolver.WindowDecision decision)
        {
            Recording t = u.Committed[u.TransferMemberIndex];
            ReaimMemberKey key = u.Unit.ResolveReaimMemberKey(t.RecordingId, t.OrbitSegments);
            bool aimed = ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                key, t.OrbitSegments, u.Plan, u.Schedule, window, out segments, out long w);
            Assert.Equal(window, w);
            Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                key, t.OrbitSegments, u.Plan, u.Schedule, window, out decision));
            return aimed;
        }

        internal static Orbit OrbitOf(OrbitSegment s, CelestialBody body)
            => new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body);

        internal static Vector3d At(OrbitSegment s, CelestialBody body, double ut) => OrbitOf(s, body).getRelativePositionAtUT(ut);

        // Turned about the pole in the orbits' own frame (+Z).
        internal static Vector3d Turned(Vector3d p, double deg) => OrbitArrivalTurn.RotateAboutPole(p.xzy, deg).xzy;

        internal static double Field(string line, string name)
            => double.Parse(Regex.Match(line, @"\b" + name + @"=(-?[0-9.]+)").Groups[1].Value, IC);

        internal static GhostPlaybackLogic.LoopUnitSet SetOf(GhostPlaybackLogic.LoopUnit u)
            => new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [u.OwnerIndex] = u },
                u.MemberIndices.ToDictionary(i => i, i => u.OwnerIndex));

        internal static string Med(List<double> v) { v = v.OrderBy(x => x).ToList(); return v[v.Count / 2].ToString("F1", IC) + " / " + v.Last().ToString("F1", IC); }

        // Every hand-over of the drawn path at the instants the unit's clock reaches them, the kept leg against
        // the planet it left, the arrival against the recorded one turned, and the plan's own numbers. The world
        // frame's own angle must not matter.
        // catches: the jump at Jool's edge and at Kerbin's, a hole at the burn, a leg turned the wrong way.
        [Theory]
        [InlineData(0.0)]
        [InlineData(137.0)]
        public void TheReturnFromJool_JoinsEverywhere(double zupAngleDeg)
        {
            using (var stock = new StockReaimBodies(zupAngleDeg))
            {
                Listen();
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load(Return);
                GhostPlaybackLogic.LoopUnit unit = u.Unit;
                ReaimMissionPlan plan = u.Plan;
                Recording rec = u.Committed[u.TransferMemberIndex];
                foreach (string l in lines.Where(l => l.Contains("kept first leg") || l.Contains("departure turn") || l.Contains("[Reaim]")))
                    output.WriteLine(l);
                Assert.NotNull(plan.KeptLeg);
                Assert.True(plan.DepartureTurnInPlace);
                Assert.Single(lines, l => l.Contains("kept first leg: mission='") && l.Contains(" loop=aimed reason=none ")
                    && l.EndsWith(" launch=in-place refusedLaunches=0/11"));
                Assert.Equal(4, (int)Math.Round(u.Schedule.CadenceSeconds / u.Schedule.SynodicPeriodSeconds));
                // The schedule is the burn's; the launch before it still waits for the first play to end.
                Assert.True(unit.LaunchUTForCycle(0) >= unit.SpanEndUT, unit.LaunchUTForCycle(0).ToString("R", IC));
                CelestialBody sun = stock["Sun"], jool = stock["Jool"], kerbin = stock["Kerbin"];
                double exitUT = plan.RecordedSoiExitUT, burnUT = plan.RecordedDepartureUT, entryUT = plan.RecordedArrivalUT;
                double worstEdge = 0, worstBurn = 0, worstFold = 0, worstArrive = 0, worstTurnedIn = 0, worstTurnedOut = 0;
                var burns = new List<double>(); var dvs = new List<double>(); var mids = new List<double>(); var arrs = new List<double>();
                for (long w = 0; w <= Windows; w++)
                {
                    lines.Clear();
                    Assert.True(Ask(u, w, out List<OrbitSegment> drawn, out ReaimPlaybackResolver.WindowDecision d), "window " + w);
                    string said = Assert.Single(lines, l => l.Contains("kept first leg: member="));
                    Assert.Matches("kept first leg: member=" + rec.RecordingId + " window=" + w.ToString(IC)
                        + @" verdict=aimed reason=none psi=-?[0-9.]+ burnUT=[0-9.]+ burnTurn=[0-9.]+ burnDv=[0-9.]+ thrustTurn=[0-9.]+$", said);
                    string plane = Assert.Single(lines, l => l.Contains("transfer plane: member="));
                    burns.Add(Field(said, "burnTurn")); dvs.Add(Field(said, "burnDv"));
                    mids.Add(plane.Contains("legs=two") ? Field(plane, "mid") : 0.0); arrs.Add(Field(plane, "arrive"));
                    Assert.Equal(d.DepartureTurnDeg, Field(said, "psi"), 3);
                    Assert.NotEqual(0.0, d.DepartureTurnDeg);
                    double shift = burnUT - u.Schedule.DepartureUTForWindow(w), launch = unit.LaunchUTForCycle(w) + 1.0;
                    Assert.Equal(u.Schedule.DepartureUTForWindow(w), Field(said, "burnUT"), 1);
                    // The unit's clock reaches the edge, the burn and the arrival when the build says.
                    foreach (double ut in new[] { exitUT, burnUT, entryUT })
                    {
                        Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, launch, ut, out double live));
                        Assert.InRange(live - (ut - shift), -0.01, 0.01);
                    }

                    OrbitSegment escape = drawn.Last(s => s.bodyName == "Jool");
                    List<OrbitSegment> legs = drawn.Where(s => s.bodyName == "Sun").ToList();
                    Assert.Equal(exitUT, legs[0].startUT); Assert.Equal(entryUT, legs.Last().endUT);
                    worstEdge = Math.Max(worstEdge, (At(legs[0], sun, exitUT)
                        - jool.orbit.getRelativePositionAtUT(exitUT - shift) - At(escape, jool, exitUT)).magnitude);
                    for (int i = 1; i < legs.Count; i++)
                    {
                        Assert.Equal(legs[i - 1].endUT, legs[i].startUT);
                        double gap = (At(legs[i - 1], sun, legs[i].startUT) - At(legs[i], sun, legs[i].startUT)).magnitude;
                        if (legs[i].startUT <= burnUT) worstBurn = Math.Max(worstBurn, gap); else worstFold = Math.Max(worstFold, gap);
                    }
                    Assert.Contains(legs, s => s.startUT == burnUT);
                    OrbitSegment arrive = drawn.First(s => s.bodyName == "Kerbin");
                    worstArrive = Math.Max(worstArrive, (At(legs.Last(), sun, entryUT)
                        - kerbin.orbit.getRelativePositionAtUT(entryUT - shift) - At(arrive, kerbin, entryUT)).magnitude);
                    // Both planets' sides are the recorded ones, turned.
                    OrbitSegment recEscape = rec.OrbitSegments.Last(s => s.bodyName == "Jool" && !s.isPredicted),
                        recArrive = rec.OrbitSegments.First(s => s.bodyName == "Kerbin");
                    worstTurnedOut = Math.Max(worstTurnedOut,
                        (At(escape, jool, exitUT) - Turned(At(recEscape, jool, exitUT), d.DepartureTurnDeg)).magnitude);
                    worstTurnedIn = Math.Max(worstTurnedIn,
                        (At(arrive, kerbin, entryUT) - Turned(At(recArrive, kerbin, entryUT), d.OrbitArrivalTurnDeg)).magnitude);
                }
                output.WriteLine(string.Format(IC, "gaps: Jool {0:F1} burn {1:F1} fold {2:F1} Kerbin {3:F1} m; turned out {4:F2} in {5:F2} m; burn {6} deg, dv {7:F0} to {8:F0} m/s, mid {9}, arrive {10}",
                    worstEdge, worstBurn, worstFold, worstArrive, worstTurnedOut, worstTurnedIn, Med(burns), dvs.Min(), dvs.Max(), Med(mids), Med(arrs)));
                Assert.True(worstEdge < 1000.0); Assert.True(worstBurn < 1000.0);
                Assert.True(worstFold < 1000.0); Assert.True(worstArrive < 1000.0);
                Assert.True(worstTurnedOut < 100.0); Assert.True(worstTurnedIn < 1.0);
            }
        }

        // How the ship is held round the Sun, each launch against the drawn orbits: through the coast as the
        // recording leads, turned round before the engine lights, and in the burn with its engines pushing the
        // way the drawn path bends, as far off that push as the recorded nose was.
        // catches: the braking burn drawn nose first.
        [Theory]
        [InlineData(Return)]
        [InlineData("duna3-landing-stock")]
        [InlineData("moho2-landing-stock")]
        public void TheBurnRoundTheSun_PushesTheWayThePathBends(string fixture)
        {
            using (var stock = new StockReaimBodies())
            {
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load(fixture);
                Recording rec = u.Committed[u.TransferMemberIndex];
                ReaimMemberKey key = u.Unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments);
                CelestialBody sun = stock["Sun"];
                var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true);
                double burnUT = u.Plan.RecordedDepartureUT, ignition = rec.PartEvents.First(
                    e => e.eventType == PartEventType.EngineIgnited && e.ut > u.Plan.RecordedSoiExitUT).ut;
                double cutoff = rec.PartEvents.Last(e => e.eventType == PartEventType.EngineShutdown && e.ut <= burnUT).ut;
                Assert.True(cutoff > ignition + 10.0);
                Vector3d Nose(OrbitSegment s, double ut, UnityEngine.Quaternion ofr)
                {
                    Orbit o = OrbitOf(s, sun);
                    UnityEngine.Vector3 n = TrajectoryMath.PureRotateVector(TrajectoryMath.PureMultiply(
                        TrajectoryMath.PureLookRotation(Unit(o.getOrbitalVelocityAtUT(ut).xzy), Unit(o.getRelativePositionAtUT(ut).xzy)),
                        ofr), UnityEngine.Vector3.up);
                    return new Vector3d(n.x, n.y, n.z);
                }
                Vector3d Push(OrbitSegment before, OrbitSegment after)
                    => OrbitOf(after, sun).getOrbitalVelocityAtUT(burnUT).xzy - OrbitOf(before, sun).getOrbitalVelocityAtUT(burnUT).xzy;
                // The recorded nose at the end of the burn, from the orbit recorded there.
                OrbitSegment was = rec.OrbitSegments.Last(s => s.bodyName == "Sun" && s.endUT < burnUT), then = u.Plan.HeliocentricLeg;
                double recordedOff = KeptFirstLeg.BendDegrees(Nose(then, burnUT, then.orbitalFrameRotation), Push(was, then));
                output.WriteLine("recorded nose off the push: " + recordedOff.ToString("F2", IC));
                Assert.True(recordedOff < 20.0);

                GhostCoastAttitudePlan PlanOf(IPlaybackTrajectory t) => GhostCoastAttitudePlan.Build(
                    t, UnityEngine.Vector3.up, b => stock[b].Radius, b => bodies.RotationPeriod(b));
                GhostCoastAttitudePlan recorded = PlanOf(rec);
                for (long w = 0; w <= Windows; w++)
                {
                    var flown = Assert.IsType<ReaimedTrajectory>(ReaimPlaybackResolver.Shared.ResolveForFrame(key, rec, u.Plan, u.Schedule, w, out _));
                    Assert.True(flown.TryGetAimedBurn(out _, out UnityEngine.Quaternion thrustTurn));
                    GhostCoastAttitudePlan plan = PlanOf(flown);
                    GhostCoastRun At(double ut) => plan.Resolve(ut, flown.OrbitSegments.First(s => ut < s.endUT));
                    OrbitSegment before = flown.OrbitSegments.Last(s => s.endUT == burnUT), after = flown.OrbitSegments.First(s => s.startUT == burnUT);
                    Assert.Equal(then.orbitalFrameRotation, after.orbitalFrameRotation);
                    Assert.True(TrajectoryMath.HasOrbitalFrameRotation(before));
                    Vector3d push = Push(before, after);
                    double worst = 0.0, recordedWorst = 0.0, step = 0.0;
                    UnityEngine.Quaternion last = At(ignition).RecordedFrameRotation;
                    for (double ut = ignition; ut < cutoff; ut += 0.5)
                    {
                        GhostCoastRun run = At(ut);
                        Assert.True(run.Source == GhostCoastLeadSource.AsRecorded, run.Source + " at " + ut.ToString("R", IC) + " of " + ignition.ToString("R", IC) + ".." + cutoff.ToString("R", IC) + " run " + run.StartUT + ".." + run.EndUT);
                        Assert.Equal(recorded.Resolve(ignition - 1.0, was).Lead, run.Lead);
                        Assert.False(run.HasPreTurn);
                        worst = Math.Max(worst, KeptFirstLeg.BendDegrees(Nose(before, ut, run.RecordedFrameRotation), push));
                        // The same instant as recorded: the turn taken out, against the recorded path and push.
                        recordedWorst = Math.Max(recordedWorst, KeptFirstLeg.BendDegrees(Nose(was, ut, TrajectoryMath.PureMultiply(
                            TrajectoryMath.PureInverse(thrustTurn), run.RecordedFrameRotation)), Push(was, then)));
                        step = Math.Max(step, TrajectoryMath.ComputeQuaternionAngleDegrees(last, run.RecordedFrameRotation));
                        last = run.RecordedFrameRotation;
                    }
                    output.WriteLine(string.Format(IC, "window {0}: nose off the push at most {1:F2} deg in the burn ({3:F2} recorded), {2:F2} deg a half second", w, worst, step, recordedWorst));
                    Assert.InRange(worst, 0.0, recordedWorst + 1.0);
                    Assert.True(recordedWorst < 19.0); // moho2 steers through its burn
                    Assert.True(step < 2.0);
                    if (fixture != Return) continue; // the coasts below are its own
                    // Every coast leads with the recorded end, and turns into the samples the window draws only.
                    foreach (double ut in new[] { 34000000.0, 37000000.0, burnUT + 1000.0, 45000000.0, 60000000.0, 60380000.0 })
                    {
                        GhostCoastRun drawn = At(ut), asRecorded = recorded.Resolve(ut, rec.OrbitSegments.First(s => ut < s.endUT));
                        Assert.Equal(asRecorded.Lead, drawn.Lead);
                        Assert.Equal(asRecorded.Source, drawn.Source);
                        Assert.Equal(asRecorded.RollDeg, drawn.RollDeg);
                        Assert.Equal(ut < u.Plan.RecordedSoiExitUT || ut > u.Plan.RecordedArrivalUT ? asRecorded.HasPreTurn : false, drawn.HasPreTurn);
                    }
                    Assert.Equal(-1, At(burnUT + 1000.0).Lead);
                    Assert.True(At(60380000.0).HasPreTurn); // the capture burn at Kerbin
                }
            }
        }

        private static UnityEngine.Vector3 Unit(Vector3d v)
            => new UnityEngine.Vector3((float)(v.x / v.magnitude), (float)(v.y / v.magnitude), (float)(v.z / v.magnitude));

        // An F9 to before the switch-on moves the loop's start; it must stay the loop it is.
        // catches: one ship every 40 million s becoming twenty ships with jumps.
        [Fact]
        public void AnF9BehindTheSwitchOn_KeepsTheAim()
        {
            using (new StockReaimBodies())
            {
                OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), Return));
                CommittedListOptimizer.PopulateLoopSyncParentIndices(RecordingStore.CommittedRecordings.ToList());
                MissionStore.ResetForTesting();
                try
                {
                    MissionStore.EnsureDefaultsForTrees(RecordingStore.CommittedTrees.ToList());
                    Mission m = MissionStore.Missions.Single();
                    m.LoopTimeUnit = LoopTimeUnit.Auto;
                    m.LoopIntervalSeconds = 0.0;
                    MissionStore.SetLoopEnabled(m, true, 60393900.0);
                    GhostPlaybackLogic.LoopUnit Built()
                    {
                        Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(m, RecordingStore.CommittedTrees.ToList(),
                            RecordingStore.CommittedRecordings.ToList(), 30.0, new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true),
                            TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit built));
                        return built;
                    }
                    GhostPlaybackLogic.LoopUnit first = Built();
                    Assert.NotNull(first.ReaimPlan.Value.KeptLeg);
                    Assert.Equal(1, MissionStore.RestampLoopsAheadOfClock(60393600.0, false, "test"));
                    GhostPlaybackLogic.LoopUnit again = Built();
                    Assert.True(again.IsReaim);
                    Assert.NotNull(again.ReaimPlan.Value.KeptLeg);
                    Assert.Equal(first.CadenceSeconds, again.CadenceSeconds);
                    Assert.Equal(first.OverlapCadenceSeconds, again.OverlapCadenceSeconds);
                    Assert.Equal(first.PhaseAnchorUT, again.PhaseAnchorUT);
                }
                finally { MissionStore.ResetForTesting(); }
            }
        }

        // The plan's section 5 table, its un-aimed flights, solved from the resolver's own frames.
        [Theory]
        [InlineData("duna3-landing-stock", 4.8, 840, 1119, 0.0, 3.0)]
        [InlineData("moho2-landing-stock", 13.79, 1935, 3451, 6.4, 6.1)]
        [InlineData(Return, 12.5, 1425, 1742, 3.7, 21.8)]
        public void TheResolversSolve_GivesThePlansNumbers(
            string fixture, double burnTurn, double leastDv, double mostDv, double mid, double arrive)
        {
            using (new StockReaimBodies())
            {
                OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
                var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true);
                List<Recording> all = RecordingStore.CommittedRecordings.ToList();
                Recording rec = all.First(r => r.OrbitSegments != null && r.OrbitSegments.Any(s => s.bodyName == "Sun" && !s.isPredicted));
                List<OrbitSegment> segs = rec.OrbitSegments.OrderBy(s => s.startUT).ToList();
                Assert.False(ReaimClassifier.Classify(segs, bodies).Supported);
                ReaimMissionPlan plan = ReaimClassifier.Classify(segs, bodies, keepFirstLeg: true);
                Assert.True(plan.Supported);
                Assert.NotNull(plan.KeptLeg);
                plan.OrbitArrivalTurnEligible = true;
                plan.DepartureTurnEligible = true;
                var tree = all.Where(r => !r.IsDebris && r.TreeId == rec.TreeId).ToList();
                double start = tree.Min(r => r.StartUT), end = tree.Max(r => r.EndUT);
                ReaimWindowPlanner.ReaimWindowSchedule sched = ReaimWindowPlanner.Plan(
                    bodies.OrbitPeriod(plan.LaunchBody), bodies.OrbitPeriod(plan.TargetBody), plan.RecordedDepartureUT,
                    plan.RecordedTransferTofSeconds, start, end, end, plan.KeptLeg.LeftOutSeconds);
                Listen();
                for (long w = 0; w <= Windows; w++)
                    ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                        ReaimMemberKey.Compute(rec.RecordingId, segs, plan, sched), segs, plan, sched, w, out _, out _);
                List<string> said = lines.Where(l => l.Contains("kept first leg: member=")).ToList(),
                    planes = lines.Where(l => l.Contains("transfer plane: member=")).ToList();
                Assert.Equal(11, said.Count);
                List<double> turns = said.Select(l => Field(l, "burnTurn")).ToList(), dvs = said.Select(l => Field(l, "burnDv")).ToList(),
                    mids = planes.Select(l => l.Contains("legs=two") ? Field(l, "mid") : 0.0).ToList(), arrives = planes.Select(l => Field(l, "arrive")).ToList();
                output.WriteLine(string.Format(IC, "{0}: burn turn {1} dv {2:F0} to {3:F0} | mid {4} | arrive {5} | stay {6:F2} turns, burn at {7:F2} of the trip",
                    fixture, Med(turns), dvs.Min(), dvs.Max(), Med(mids), Med(arrives), plan.KeptLeg.StayTurns, plan.KeptLeg.BurnTripFraction));
                Assert.DoesNotContain(said, l => l.Contains("verdict=refused"));
                Assert.InRange(turns.Max(), burnTurn - 0.06, burnTurn + 0.06);
                Assert.InRange(dvs.Min(), leastDv - 1.0, leastDv + 1.0); Assert.InRange(dvs.Max(), mostDv - 1.0, mostDv + 1.0);
                Assert.InRange(mids.Max(), mid - 0.06, mid + 0.06); Assert.InRange(arrives.Max(), arrive - 0.06, arrive + 0.06);
            }
        }

        // A smaller burn during the stay keeps its strength and turns with the leg. Kerbin's orbit is round and
        // flat, so the whole leg must come out as recorded, turned.
        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(0.37, 137.0)]
        public void ABurnInsideTheStay_IsFlownTurned(double kerbinYears, double zupAngleDeg)
        {
            using (var stock = new StockReaimBodies(zupAngleDeg))
            {
                OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), "duna3-landing-stock"));
                List<OrbitSegment> segs = RecordingStore.CommittedRecordings.First(r => r.OrbitSegments != null
                    && r.OrbitSegments.Any(s => s.bodyName == "Sun")).OrbitSegments.OrderBy(s => s.startUT).ToList();
                CelestialBody sun = stock["Sun"], kerbin = stock["Kerbin"];
                // Put a 120 m/s burn ten days into the stay.
                int first = segs.FindIndex(s => s.bodyName == "Sun"), burn = segs.FindIndex(first, s => s.startUT > 44600000.0);
                double kickUT = segs[first].startUT + 216000.0, burnUT = segs[burn].startUT;
                OrbitSegment a = segs[first], b;
                var before = new Orbit(a.inclination, a.eccentricity, a.semiMajorAxis, a.longitudeOfAscendingNode, a.argumentOfPeriapsis, a.meanAnomalyAtEpoch, a.epoch, sun);
                var after = new Orbit();
                after.UpdateFromStateVectors(before.getRelativePositionAtUT(kickUT), before.getOrbitalVelocityAtUT(kickUT) + new Vector3d(70.0, -90.0, 40.0), sun, kickUT);
                b = ReaimOrbitSegmentConverter.ToSegment(after, "Sun");
                a.endUT = kickUT; b.startUT = kickUT; b.endUT = burnUT;
                segs.RemoveRange(first, burn - first);
                segs.InsertRange(first, new[] { a, b });
                ReaimMissionPlan plan = ReaimClassifier.Classify(segs, new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true), keepFirstLeg: true);
                Assert.Equal(new[] { kickUT, burnUT }, plan.KeptLeg.Orbits.Select(o => o.endUT));

                Assert.True(ReaimPlaybackResolver.TryFlyKeptLeg(plan, kerbin, burnUT + kerbinYears * kerbin.orbit.period,
                    out ReaimPlaybackResolver.KeptLegFlight flight, out string detail), detail);
                Assert.InRange(OrbitArrivalTurn.Wrap180(flight.PsiDeg - kerbinYears * 360.0), -1e-4, 1e-4);
                Assert.Equal(2, flight.Orbits.Length);
                Vector3d where = OrbitArrivalTurn.RotateAboutPole(At(b, sun, burnUT).xzy, flight.PsiDeg),
                    fast = OrbitArrivalTurn.RotateAboutPole(after.getOrbitalVelocityAtUT(burnUT).xzy, flight.PsiDeg);
                double off = (flight.BurnPos - where).magnitude, slow = (flight.BurnVel - fast).magnitude;
                output.WriteLine(off.ToString("F0", IC) + " m, " + slow.ToString("F4", IC) + " m/s");
                Assert.True(off < 1e5, off.ToString("R", IC)); // the recorded edge itself is 0.1 km and 1 mm/s off the stock planet
                Assert.True(slow < 0.05, slow.ToString("R", IC));
            }
        }

        // A recorded sample stands over the ground, which has turned since: every reader must put it back by the
        // time and forward by psi, onto the turned orbits.
        internal static int CheckSamples(OrbitArrivalTurnFixtureTests.LoadedUnit u, int index, string body, double beforeUT,
            Func<double, double> liveAt, long k, double psi, double day)
        {
            GhostPlaybackLogic.LoopUnitSet set = SetOf(u.Unit);
            List<IPlaybackTrajectory> all = u.Committed.Cast<IPlaybackTrajectory>().ToList();
            int asked = 0;
            foreach (TrajectoryPoint p in u.Committed[index].Points.Where(p => p.ut < beforeUT && p.bodyName == body).Where((_, i) => i % 7 == 0))
            {
                double live = liveAt(p.ut);
                double map = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                    index, live, p.ut, all, set, new LoopTurnBackBodiesCache()).BodyFixedShiftFor(body).Seconds;
                double turned = (live - p.ut - map) / day * 360.0;
                Assert.True(Math.Abs(OrbitArrivalTurn.Wrap180(turned - psi)) < 1e-4, u.Committed[index].RecordingId + " window " + k + " ut="
                    + p.ut.ToString("R", IC) + " turned " + OrbitArrivalTurn.Wrap180(turned).ToString("R", IC) + " want " + psi.ToString("R", IC));
                var state = new GhostPlaybackState();
                GhostPlaybackLogic.StampLoopTurnBack(state,
                    GhostPlaybackLogic.ResolveLoopTurnBackBodies(new LoopTurnBackBodiesCache(), index, all, set), live);
                state.launchCut = u.Unit.LaunchCutForCycle(k);
                state.bodyFixedShiftSeconds = GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(index, live, p.ut, set);
                Assert.Equal(map, GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, p.ut).BodyFixedShiftFor(body).Seconds, 3);
                Assert.Equal(map, GhostPlaybackLogic.ResolveStateBodyFixedShiftSeconds(state, body).Seconds, 3);
                Assert.Equal(map, ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(state, p.ut).BodyFixedShiftFor(body).Seconds, 3);
                asked++;
            }
            return asked;
        }

        // Every orbit a unit's other launch-side pieces are drawn on is the recorded one turned by psi.
        private static string[] CheckTurnedPieces(OrbitArrivalTurnFixtureTests.LoadedUnit u, long k, double liveUT, CelestialBody body, double psi)
        {
            List<IPlaybackTrajectory> all = u.Committed.Cast<IPlaybackTrajectory>().ToList();
            Assert.Equal(u.Plan.LaunchPieces.TurnedIds.Length, ParsekFlightPlaybackHost.SubstituteLaterPieces(u.Unit, liveUT, all));
            for (int i = 0; i < all.Count; i++)
            {
                if (!(all[i] is ReaimedPieceTrajectory piece)) continue;
                List<OrbitSegment> was = u.Committed[i].OrbitSegments;
                Assert.Equal(was.Count, piece.OrbitSegments.Count);
                for (int s = 0; s < was.Count; s++)
                    Assert.True((At(piece.OrbitSegments[s], body, was[s].startUT) - Turned(At(was[s], body, was[s].startUT), psi)).magnitude < 100.0,
                        u.Committed[i].RecordingId + " window " + k);
            }
            return u.Plan.LaunchPieces.TurnedIds;
        }

        // A stage left in orbit round Jool on the way out, on the ship's own first orbit.
        private static void DropsAStageAtJool(List<Recording> committed)
        {
            RecordingTree tree = RecordingStore.CommittedTrees.Single();
            Recording t = committed.Single();
            OrbitSegment first = t.OrbitSegments.First(s => s.bodyName == "Jool");
            double exit = t.OrbitSegments.Where(s => s.bodyName == "Sun").Min(s => s.startUT), from = t.Points[0].ut;
            var stage = new Recording
            {
                RecordingId = "stage", VesselName = "Stage", TreeId = t.TreeId, IsDebris = true, ParentAnchorRecordingId = t.RecordingId,
                TerminalStateValue = TerminalState.Orbiting, TerminalOrbitBody = "Jool", ExplicitStartUT = from, ExplicitEndUT = exit - 1000.0,
            };
            stage.OrbitSegments.Add(first);
            stage.Points.AddRange(t.Points.Where(p => p.ut < exit - 1000.0 && p.bodyName == "Jool"));
            stage.TrackSections.AddRange(t.TrackSections.Where(x => x.endUT < exit - 1000.0)); // in space all the time
            tree.AddOrReplaceRecording(stage);
            committed.Add(stage);
        }

        // The burns recorded round Jool, the ship's and those of a stage it left there, and the map's list.
        // catches: a burn drawn the whole turn off its orbit in any reader, a stage left where it was.
        [Fact]
        public void EverythingRoundJool_TakesTheTurn_InEveryReader()
        {
            using (var stock = new StockReaimBodies())
            {
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load(Return, DropsAStageAtJool);
                GhostPlaybackLogic.LoopUnit unit = u.Unit;
                int index = u.TransferMemberIndex, stage = u.Committed.FindIndex(r => r.IsDebris);
                Assert.Equal(index, u.Committed[stage].LoopSyncParentIdx);
                Assert.True(u.Plan.KeptLeg != null && u.Plan.DepartureTurnInPlace);
                double exitUT = u.Plan.RecordedSoiExitUT;
                for (long k = 0; k <= 5; k++)
                {
                    Assert.True(Ask(u, k, out List<OrbitSegment> drawn, out ReaimPlaybackResolver.WindowDecision d));
                    double launch = unit.LaunchUTForCycle(k), psi = d.DepartureTurnDeg;
                    double Live(double ut)
                    {
                        Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, launch + 1.0, ut, out double live));
                        return live;
                    }
                    foreach (int i in new[] { index, stage })
                        Assert.True(CheckSamples(u, i, "Jool", exitUT, Live, k, psi, stock["Jool"].rotationPeriod) > 2);
                    Assert.Equal(new[] { "stage" }, CheckTurnedPieces(u, k, launch + 100.0, stock["Jool"], psi));
                    List<OrbitSegment> mapList = GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments(
                        index, u.Committed[index].RecordingId, u.Committed[index].OrbitSegments, launch + 100.0, SetOf(unit),
                        out TurnedBodies bodies);
                    Assert.Same(drawn, mapList);
                    Assert.True(bodies.Covers("Jool"));
                    Assert.False(bodies.Covers("Sun") || bodies.Covers("Kerbin"));
                }
            }
        }

        // A launch with no good path is drawn as recorded, and nothing of it is turned.
        // catches: a half-applied turn (the samples moved and the orbits not, or the other way round).
        [Fact]
        public void ARefusedLaunch_IsTheRecordedFlight_AndTheLogSaysWhy()
        {
            using (var stock = new StockReaimBodies())
            {
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load(Return);
                Recording rec = u.Committed[u.TransferMemberIndex];
                // Kerbin stands a third of its orbit ahead of where the loop expects it.
                Orbit o = stock["Kerbin"].orbit;
                stock["Kerbin"].orbitDriver.orbit = new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN,
                    o.argumentOfPeriapsis, o.meanAnomalyAtEpoch + 2.1, o.epoch, o.referenceBody);
                ReaimPlaybackResolver.Shared.ResetForTesting();
                Listen();
                var why = new List<string>();
                for (long k = 0; k <= 3; k++)
                {
                    lines.Clear();
                    Assert.False(Ask(u, k, out List<OrbitSegment> drawn, out ReaimPlaybackResolver.WindowDecision d));
                    Assert.True(drawn == null || drawn.Count == 0);
                    string said = Assert.Single(lines, l => l.Contains("kept first leg: member="));
                    why.Add(Regex.Match(said, @"verdict=refused reason=([a-z-]+) psi=").Groups[1].Value);
                    Assert.False(d.Reaimed);
                    Assert.Equal(0.0, d.DepartureTurnDeg); Assert.Equal(0.0, d.OrbitArrivalTurnDeg);
                    Assert.Same(rec, ReaimPlaybackResolver.Shared.ResolveForFrame(
                        u.Unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments), rec, u.Plan, u.Schedule, k, out _));
                    Assert.Null(u.Unit.LaunchCutForCycle(k)?.Turn);
                }
                output.WriteLine(string.Join(" ", why));
                Assert.All(why, w => Assert.NotEqual("", w));
                Assert.Contains(KeptFirstLeg.ReasonBurnTurn, why);
            }
        }

        // duna3-landing-stock without its Ike pass and landing: from Kerbin's pad, a dropped stage and two
        // earlier rows, 27 days round the Sun, the burn, and an end in orbit round Duna.
        private static void EndsRoundDuna(List<Recording> committed)
        {
            RecordingTree tree = RecordingStore.CommittedTrees.Single();
            Recording t = committed.Single(r => r.OrbitSegments != null && r.OrbitSegments.Any(s => s.bodyName == "Sun" && !s.isPredicted));
            double arrival = t.OrbitSegments.Where(s => s.bodyName == "Duna").Min(s => s.startUT);
            double cut = t.OrbitSegments.Where(s => s.bodyName == "Ike").Min(s => s.startUT);
            foreach (Recording r in committed.Where(r => r != t && r.StartUT > arrival - 1.0).ToList())
            {
                committed.Remove(r);
                tree.Recordings.Remove(r.RecordingId);
            }
            t.OrbitSegments.RemoveAll(s => s.startUT >= cut);
            t.Points.RemoveAll(p => p.ut >= cut);
            t.TrackSections.RemoveAll(s => s.endUT > cut);
            t.ExplicitEndUT = cut;
            t.ChildBranchPointId = null;
            t.TerminalStateValue = TerminalState.Orbiting;
            t.TerminalOrbitBody = "Duna";
            // The dropped stage stays in orbit (it fell), so its orbit has to turn too.
            Recording stage = committed.Single(r => r.IsDebris);
            stage.TerminalStateValue = TerminalState.Orbiting;
            stage.TerminalOrbitBody = "Kerbin";
            OrbitSegment fall = stage.OrbitSegments[0];
            fall.isPredicted = false;
            stage.OrbitSegments[0] = fall;
        }

        // From the ground the whole flight up to the edge turns with Kerbin itself: the launch hour turns it, with no
        // wait; a start that cannot do that launches up to a day early and waits at the edge. Earlier rows and the stage
        // it dropped go with it.
        // catches: a piece left behind by the launch, a wait that moves the departure, the jump at the edge.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlightFromTheGround_LaunchesWhereItsGroundPoints_AndEveryPieceTurnsWithIt(bool hour)
        {
            using (var stock = new StockReaimBodies())
            {
                GroundLaunch.OffForTesting = !hour;
                Listen();
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load("duna3-landing-stock", EndsRoundDuna);
                Assert.Single(lines, l => l.Contains("kept first leg: mission='") && l.Contains(" loop=aimed reason=none ") && l.EndsWith(" launch=" + (hour ? "hour" : "early") + " refusedLaunches=0/11"));
                GhostPlaybackLogic.LoopUnit unit = u.Unit;
                ReaimMissionPlan plan = u.Plan;
                Assert.False(plan.DepartureTurnInPlace);
                Assert.Equal(!hour, unit.LaunchHoldEngaged);
                CelestialBody sun = stock["Sun"], kerbin = stock["Kerbin"], duna = stock["Duna"];
                double exitUT = plan.RecordedSoiExitUT, burnUT = plan.RecordedDepartureUT, entryUT = plan.RecordedArrivalUT, day = kerbin.rotationPeriod;
                double edgeUT = exitUT - OrbitDepartureTurn.LaunchHoldLeadSeconds;
                if (!hour)
                    Assert.Equal(edgeUT, plan.DepartureTurnHoldUT, 6);
                // Every window on its exact best day, not on whole Kerbin days that drift off it.
                var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true);
                double synodic = TransferWindowMath.SynodicPeriodSeconds(bodies.OrbitPeriod("Kerbin"), bodies.OrbitPeriod("Duna"));
                Assert.Equal(synodic, u.Schedule.SynodicPeriodSeconds, 3);
                double best = (u.Schedule.DepartureUTForWindow(0) - burnUT) / synodic;
                double off = hour ? 0.5 * day / synodic : 1e-9; // the hour moves the launch and the way out together
                Assert.InRange(best - Math.Round(best), -off, off);
                double worst = 0.0;
                var waits = new List<string>();
                for (long k = 0; k <= Windows; k++)
                {
                    Assert.True(Ask(u, k, out List<OrbitSegment> drawn, out ReaimPlaybackResolver.WindowDecision d), "window " + k);
                    double psi = d.DepartureTurnDeg, shift = burnUT - u.Schedule.DepartureUTForWindow(k);
                    Assert.NotEqual(0.0, psi);
                    Assert.Equal(psi, hour ? unit.MoonLaunch.WindowAt(k).TurnDegrees : unit.ArrivalTurnSource.LaunchTurnDegrees(k), hour ? 6 : 9);
                    double advance = GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(unit.PhaseAnchorUT, unit.SpanStartUT, k,
                        unit.CadenceSeconds, unit.LaunchBodyRotationPeriodSeconds, unit.ArrivalTurnSource);
                    Assert.InRange(advance, 0.0, hour ? 0.0 : day);
                    waits.Add(((hour ? unit.MoonLaunch.WindowAt(k).LaunchOffsetSeconds : advance) / 3600.0).ToString("F1", IC));
                    double liftoff = unit.LaunchUTForCycle(k) - advance;
                    double Live(double ut) => liftoff + ut - unit.SpanStartUT;
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, Live(unit.SpanStartUT + 500.0), out double at, out long cycle));
                    Assert.Equal(k, cycle); Assert.InRange(at - unit.SpanStartUT, 499.99, 500.01);
                    foreach (double ut in new[] { exitUT + 1.0, burnUT + 1.0, entryUT + 1.0 })
                    {
                        Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut - shift, out at, out cycle));
                        Assert.Equal(k, cycle); Assert.InRange(at - ut, -0.05, 0.05);
                    }
                    int asked = 0;
                    for (int i = 0; i < u.Committed.Count; i++)
                        asked += CheckSamples(u, i, "Kerbin", edgeUT, Live, k, psi, day);
                    Assert.True(asked > 30, asked.ToString(IC));
                    Assert.Equal(new[] { "683c99abe14442dd8269951245f6e66f", "df77e350f78143209bd507497cd4dce2" },
                        CheckTurnedPieces(u, k, Live(unit.SpanStartUT + 500.0), kerbin, psi).OrderBy(id => id, StringComparer.Ordinal));

                    OrbitSegment escape = drawn.Last(s => s.bodyName == "Kerbin"), arrive = drawn.First(s => s.bodyName == "Duna");
                    List<OrbitSegment> legs = drawn.Where(s => s.bodyName == "Sun").ToList();
                    worst = Math.Max(worst, (At(legs[0], sun, exitUT) - kerbin.orbit.getRelativePositionAtUT(exitUT - shift) - At(escape, kerbin, exitUT)).magnitude);
                    for (int i = 1; i < legs.Count; i++)
                        worst = Math.Max(worst, (At(legs[i - 1], sun, legs[i].startUT) - At(legs[i], sun, legs[i].startUT)).magnitude);
                    worst = Math.Max(worst, (At(legs.Last(), sun, entryUT) - duna.orbit.getRelativePositionAtUT(entryUT - shift) - At(arrive, duna, entryUT)).magnitude);
                }
                output.WriteLine("largest gap " + worst.ToString("F1", IC) + " m; lifts off off the even step by " + string.Join(" ", waits) + " h");
                Assert.True(worst < 1000.0, worst.ToString("R", IC));
            }
        }

        // ------------------------------------------------------------------ what is refused

        private static KeptFirstLeg LegOf(double burn, double arrive, params (double from, double to, double sma)[] orbits)
        {
            var segs = orbits.Select(o => new OrbitSegment { bodyName = "Sun", startUT = o.from, endUT = o.to, semiMajorAxis = o.sma }).ToList();
            segs.Add(new OrbitSegment { bodyName = "Sun", startUT = burn, endUT = arrive, semiMajorAxis = 20e9 });
            return KeptFirstLeg.From(segs, 0, segs.Count - 1, arrive, "Sun", OrbitArrivalTurnFixtureTests.SunMu);
        }

        private static double Period(double sma) => 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / OrbitArrivalTurnFixtureTests.SunMu);

        // catches: a refusal that lets a loop through, or names the wrong cause.
        [Fact]
        public void ALoop_IsRefusedByName()
        {
            string Asked(KeptFirstLeg leg, string arrival = null, string launch = null, bool moon = false, double cut = double.NaN)
                => leg.DecideLoop(arrival, launch, moon, cut);
            KeptFirstLeg early = LegOf(3e6, 10e6, (0.0, 3e6, 14e9));
            double turn = Period(14e9);
            Assert.Null(Asked(early));
            Assert.Null(Asked(LegOf(8e6, 10e6, (0.0, 8e6, 14e9))));
            Assert.Equal("burn-late", Asked(LegOf(8.01e6, 10e6, (0.0, 8.01e6, 14e9))));
            Assert.Equal("arrival-moon-tour", Asked(early, arrival: "moon-tour"));
            Assert.Null(Asked(LegOf(turn * 1.5, turn * 1.7, (0.0, turn * 1.5, 14e9)))); // a stay of a turn or more
            Assert.Null(Asked(LegOf(turn * 0.79, turn, (0.0, turn * 0.79, 14e9))));
            Assert.Equal("launch-moon", Asked(early, moon: true));
            Assert.Equal("cut-in-the-stay", Asked(early, cut: 1e6));
            Assert.Equal("launch-launch-station", Asked(early, launch: "launch-station"));
        }

        // Whole turns of the stay bring the ship back to where it was: they do not make a burn late.
        [Fact]
        public void TheBurnsPlaceInTheTrip_LeavesOutWholeTurns()
        {
            double turn = Period(14e9);
            Assert.Equal(0.3, LegOf(3e6, 10e6, (0.0, 3e6, 14e9)).BurnTripFraction, 9);
            KeptFirstLeg leg = LegOf(5.0 * turn + 3e6, 5.0 * turn + 10e6, (0.0, 5.0 * turn + 3e6, 14e9));
            Assert.Equal(0.3, leg.BurnTripFraction, 6);
            Assert.Equal(5.0 + 3e6 / turn, leg.StayTurns, 9);
        }

        // Holes between the recorded pieces of a leg (physics samples there) are closed: one orbit per orbit
        // flown, each to the start of the next, the last to the burn.
        [Fact]
        public void TheKeptLeg_HasNoHoles()
        {
            KeptFirstLeg leg = LegOf(3e6, 10e6, (0.0, 1e5, 14e9), (1.01e5, 1e6, 14e9), (1.1e6, 2.9e6, 14.5e9));
            Assert.Equal(new[] { (0.0, 1.1e6), (1.1e6, 3e6) }, leg.Orbits.Select(o => (o.startUT, o.endUT)));
            Assert.Null(KeptFirstLeg.From(new List<OrbitSegment>
            {
                new OrbitSegment { bodyName = "Sun", startUT = 0.0, endUT = 1e6, semiMajorAxis = 14e9 },
                new OrbitSegment { bodyName = "Eve", startUT = 1e6, endUT = 2e6, semiMajorAxis = -1e6 },
                new OrbitSegment { bodyName = "Sun", startUT = 2e6, endUT = 3e6, semiMajorAxis = 20e9 },
            }, 0, 2, 3e6, "Sun", OrbitArrivalTurnFixtureTests.SunMu)); // passed a planet: not this shape
        }

        [Fact]
        public void ABurn_MayBendThirtyDegreesMoreThanItDid()
        {
            Assert.False(KeptFirstLeg.BendsTooFar(33.0, 3.2));
            Assert.True(KeptFirstLeg.BendsTooFar(33.3, 3.2));
            Assert.True(KeptFirstLeg.BendsTooFar(double.NaN, 3.2));
            Assert.Equal(90.0, KeptFirstLeg.BendDegrees(new Vector3d(5.0, 0.0, 0.0), new Vector3d(0.0, 0.1, 0.0)), 9);
            Assert.True(ReaimPlaybackResolver.TryKeptLegTurn(OrbitArrivalTurn.RotateAboutPole(new Vector3d(1.0, 0.2, 0.0), -170.0), new Vector3d(3.0, 0.0, 0.0), out double psi));
            Assert.Equal(-170.0, psi, 9);
            Assert.False(ReaimPlaybackResolver.TryKeptLegTurn(new Vector3d(0.0, 1.0, 0.0), new Vector3d(1.0, 0.0, 0.0), out _));
        }

        private static GhostPlaybackLogic.LoopCut Cut(double from, double to)
            => new GhostPlaybackLogic.LoopCut { StartUT = from, LengthSeconds = to - from };

        // Only the leg says what is left out of its stay: a parking orbit's cut there would move the burn
        // against the planets.
        // catches: such a cut kept, the leg's own lost, or a cut elsewhere (the parking orbit) lost with it.
        [Fact]
        public void OnlyTheLegItself_CutsTheStay()
        {
            KeptFirstLeg leg = LegOf(3e6, 10e6, (1e6, 3e6, 14e9));
            var cuts = new List<GhostPlaybackLogic.LoopCut> { Cut(1e5, 1e6), Cut(0.9e6, 1.1e6), Cut(1.5e6, 2e6), Cut(2.9e6, 3.1e6), Cut(3e6, 4e6) };
            Assert.Equal(new[] { 1e5, 3e6 }, MissionLoopUnitBuilder.WithTheStaysOwn(cuts, leg).Select(c => c.StartUT));
            Assert.Same(cuts, MissionLoopUnitBuilder.WithTheStaysOwn(cuts, null));

            double turn = Period(14e9);
            leg = LegOf(1e6 + 2.5 * turn, 3.0 * turn, (1e6, 1e6 + 2.5 * turn, 14e9));
            cuts = new List<GhostPlaybackLogic.LoopCut> { Cut(1e5, 9e5), Cut(1.5e6, 1.5e6 + turn), Cut(2.7 * turn, 2.8 * turn) };
            Assert.Equal(new[] { 1e5, leg.Cuts.Single().StartUT, 2.7 * turn }, MissionLoopUnitBuilder.WithTheStaysOwn(cuts, leg).Select(c => c.StartUT));
        }

        // Whole turns of each orbit are left out, in the middle of its coast.
        // catches: part of a turn left out, a cut that eats the wait at the planet's edge or a burn, one cut over
        // two orbits.
        [Fact]
        public void WholeTurnsOfTheStay_AreLeftOut_InTheMiddleOfEachCoast()
        {
            const double edge = KeptFirstLeg.LeastCoastBesideCutSeconds;
            double t = Period(14e9), t2 = Period(15e9);
            foreach ((double coast, double turns) in new[] { (0.7 * t, 0.0), (t, 0.0), (t + 1.9 * edge, 0.0), (t + 2.1 * edge, 1.0), (1.5 * t, 1.0), (4.0 * t, 3.0), (4.97 * t, 4.0) })
            {
                Assert.Equal(turns > 0.0, KeptFirstLeg.TryCutWholeTurns(5e6, 5e6 + coast, t, out KeptFirstLeg.LeftOutTurns cut));
                Assert.Equal(turns * t, cut.LengthSeconds, 3);
                if (turns > 0.0)
                {
                    Assert.Equal(cut.StartUT - 5e6, 5e6 + coast - cut.EndUT, 3);
                    Assert.InRange(cut.StartUT - 5e6, edge, double.MaxValue);
                }
            }

            // A burn between two orbits, and one that lasts 2,000 s before the second: the coasts end at their burns.
            double kick = 2.4 * t, burn = kick + 1.6 * t2;
            KeptFirstLeg leg = LegOf(burn, burn + 1e7, (0.0, kick - 2000.0, 14e9), (kick, burn - 500.0, 15e9));
            Assert.Equal(2, leg.Cuts.Count);
            Assert.Equal(2.0 * t, leg.Cuts[0].LengthSeconds, 3);
            Assert.Equal(t2, leg.Cuts[1].LengthSeconds, 3);
            Assert.Equal(0.5 * (kick - 2000.0), leg.Cuts[0].StartUT + t, 3);
            Assert.Equal(0.5 * (kick + burn - 500.0), leg.Cuts[1].StartUT + 0.5 * t2, 3);
            Assert.Equal(2.0 * t + t2, leg.LeftOutSeconds, 3);
            Assert.Equal(leg.LeftOutSeconds, leg.LeftOutAfter(0.0), 3);
            Assert.Equal(t2 + 0.25 * leg.Cuts[0].LengthSeconds, leg.LeftOutAfter(leg.Cuts[0].StartUT + 1.5 * t), 3);
            Assert.Equal(t2, leg.LeftOutAfter(kick), 3);
            Assert.Equal(0.0, leg.LeftOutAfter(burn), 3);
            Assert.Equal(0.0, leg.CutOf(0).StartUT - leg.Cuts[0].StartUT, 3);
            Assert.Equal(0.0, leg.CutOf(1).StartUT - leg.Cuts[1].StartUT, 3);
            Assert.Equal(0.0, LegOf(0.7 * t, t, (0.0, 0.7 * t, 14e9)).CutOf(0).LengthSeconds);
        }

        // A slow trip: a transfer of more than a turn is kept to the end of its whole turns, which are left out, and
        // aimed from there. One of up to a turn is aimed from its start, as ever.
        // catches: a trip of a turn or less that gets a kept leg, part of a turn left out, a cut that reaches the edge
        // or the aimed arc, an aim that starts at a place the ship was not at one turn before.
        [Theory]
        [InlineData(0.6, 0)]
        [InlineData(1.0, 0)]
        [InlineData(1.2, 1)]
        [InlineData(1.61, 1)]
        [InlineData(1.9999, 1)]
        [InlineData(5.4, 5)]
        public void ASlowTrip_IsAimedFromTheEndOfItsWholeTurns(double turns, int whole)
        {
            const double start = 5e6, mu = OrbitArrivalTurnFixtureTests.SunMu, atEdge = KeptFirstLeg.LeastCoastBesideCutSeconds;
            // The second piece is a correction on the way: it is part of the turn it was made in.
            double t = Period(17e9), arrive = start + turns * t, left = whole > 0 ? 0.3 * t + (whole - 0.3) * Period(17.01e9) : 0.0;
            var segs = new List<OrbitSegment>
            {
                new OrbitSegment { bodyName = "Sun", startUT = start, endUT = start + 0.3 * t, semiMajorAxis = 17e9 },
                new OrbitSegment { bodyName = "Sun", startUT = start + 0.3 * t, endUT = arrive, semiMajorAxis = 17.01e9 },
            };
            KeptFirstLeg leg = KeptFirstLeg.From(segs, 0, 0, arrive, "Sun", mu);
            Assert.Equal(whole > 0, leg != null);
            if (leg != null)
            {
                OrbitSegment only = Assert.Single(leg.Orbits);
                Assert.Equal((start, leg.BurnUT, 17e9), (only.startUT, only.endUT, only.semiMajorAxis));
                KeptFirstLeg.LeftOutTurns cut = Assert.Single(leg.Cuts);
                Assert.Equal(left, cut.LengthSeconds, 3);
                Assert.InRange(cut.StartUT - start, atEdge, atEdge + 1.0);
                Assert.InRange(leg.BurnUT - cut.EndUT, atEdge, atEdge + 1.0);
                Assert.InRange(leg.BurnTripFraction, 0.0, 0.01);
                Assert.InRange(arrive - leg.BurnUT, atEdge, t);
            }

            // The same trip after a stay of 2.4 turns and a burn: both are cut, each by its own turns.
            double t0 = Period(14e9);
            segs.Insert(0, new OrbitSegment { bodyName = "Sun", startUT = start - 2.4 * t0, endUT = start - 100.0, semiMajorAxis = 14e9 });
            leg = KeptFirstLeg.From(segs, 0, 1, arrive, "Sun", mu);
            Assert.Equal(whole > 0 ? new[] { 14e9, 17e9 } : new[] { 14e9 }, leg.Orbits.Select(o => o.semiMajorAxis));
            Assert.Equal(whole > 0 ? 2 : 1, leg.Cuts.Count);
            Assert.Equal(2.0 * t0 + left, leg.LeftOutSeconds, 3);
            Assert.Equal(whole > 0, leg.BurnUT > start);
        }

        // catches: a correction on the way that makes a trip of less than a turn look like a whole one, or a second turn
        // counted that was not flown (review of 2026-12-24: Kerbin to Eve, 11 launches of 11 without a path).
        [Fact]
        public void EveryPieceOfASlowTrip_CountsByItsOwnPeriod()
        {
            const double slow = 2.093e10, fast = 2.012e10;
            KeptFirstLeg Trip(double first, double a, double second, double b, string on = "Sun")
            {
                double turn = first * Period(a), arrive = turn + second * Period(b);
                return KeptFirstLeg.From(new List<OrbitSegment>
                {
                    new OrbitSegment { bodyName = "Sun", startUT = 0.0, endUT = turn, semiMajorAxis = a },
                    new OrbitSegment { bodyName = on, startUT = turn, endUT = arrive, semiMajorAxis = b },
                }, 0, 0, arrive, "Sun", OrbitArrivalTurnFixtureTests.SunMu);
            }
            Assert.Null(Trip(0.053, fast, 0.93, slow)); // 1.04 turns by the first period
            Assert.Equal(1, Assert.Single(Trip(0.053, fast, 1.90, slow).Cuts).LengthSeconds / Period(slow), 1); // 2.07 by it
            // The turn ends where the whole path has gone round once.
            Assert.Equal(0.25 * Period(slow) + 0.75 * Period(fast), Assert.Single(Trip(0.25, slow, 1.2, fast).Cuts).LengthSeconds, 2);
            Assert.Null(Trip(0.6, slow, 1.2, fast, on: "Eve"));
            Assert.Null(Trip(0.6, slow, 1.2, double.NaN));
        }

        // catches: a slow trip that is not aimed on a launch because it bends where nothing burns.
        [Fact]
        public void OnlyABurnIsHeldToItsBend()
        {
            Assert.False(LegOf(3e6, 10e6, (0.0, 3e6, 14e9)).EndsWithoutABurn);
            Assert.True(KeptFirstLeg.From(new List<OrbitSegment>
                { new OrbitSegment { bodyName = "Sun", startUT = 0.0, endUT = 1.4 * Period(17e9), semiMajorAxis = 17e9 } },
                0, 0, 1.4 * Period(17e9), "Sun", OrbitArrivalTurnFixtureTests.SunMu).EndsWithoutABurn);
        }

        // Flight LH-3, 2026-12-24: the probe left round Kerbin jumped 2,554 km on the map as the ship's turn round the Sun
        // was left out, and 2,157 km as laps round Duna were. It goes on from where it is over every cut of the clock.
        [Theory]
        [InlineData("duna-park-recorded", 2)]
        [InlineData("moho2-landing-stock", 0)]
        [InlineData("duna-slow-trip-recorded", 0)]
        [InlineData("duna-long-park-landing-recorded", 0)]
        public void WhatTheShipLeftBehind_GoesOnOverEveryCut(string fixture, int leastPieces)
        {
            using (var stock = new StockReaimBodies())
            {
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load(fixture);
                Recording t = u.Committed[u.TransferMemberIndex];
                ReaimMemberKey key = u.Unit.ResolveReaimMemberKey(t.RecordingId, t.OrbitSegments);
                int seen = 0;
                foreach (GhostPlaybackLogic.LoopCut cut in u.Unit.LoiterCuts)
                foreach (Recording piece in u.Committed.Where(r => r != t && r.OrbitSegments != null))
                {
                    if (!piece.OrbitSegments.Any(s => s.startUT < cut.StartUT && s.endUT > cut.StartUT)
                        || !u.Plan.TryGetSubstitutedPiece(piece.RecordingId, out LaterPieceSet set, out _, out _)
                        || set.Use != LaterPieceUse.Launch) continue;
                    seen++;
                    // Once the ship has left, it reads its orbit by the live time: the lead takes the cut back
                    // (GhostPlaybackLogic.LeftAtHomeLeadSeconds, ProbeLeftAtHomeTests).
                    bool byLiveTime = GhostPlaybackLogic.GoesOnAtHome(u.Unit, piece.RecordingId, cut.StartUT);
                    double clock = byLiveTime ? cut.StartUT : cut.EndUT;
                    for (long w = 0; w < 3; w++)
                    {
                        IPlaybackTrajectory flown = ReaimPlaybackResolver.Shared.ResolvePieceForFrame(
                            key, t.OrbitSegments, piece, u.Plan, u.Schedule, w, out _);
                        foreach (List<OrbitSegment> list in new[] { flown.OrbitSegments,
                            flown.TrackSections?.Where(s => s.checkpoints != null).SelectMany(s => s.checkpoints).ToList() })
                        {
                            if (list == null || !list.Any(s => s.endUT > cut.EndUT)) continue;
                            OrbitSegment before = list.Last(s => s.startUT < cut.StartUT), after = list.First(s => s.endUT > cut.EndUT);
                            Assert.Equal(before.bodyName, after.bodyName);
                            Assert.InRange((At(before, stock[before.bodyName], cut.StartUT - 0.01)
                                - At(after, stock[after.bodyName], clock + 0.01)).magnitude, 0.0, 200.0);
                            if (!byLiveTime) Assert.False(TrajectoryMath.CanCoalesceOrbitFragments(before, after));
                        }
                    }
                }
                output.WriteLine(fixture + " cuts " + u.Unit.LoiterCuts.Count + ", pieces over them: " + seen);
                Assert.True(seen >= leastPieces);
            }
        }

        // The frame of lane LH-3 (2026-12-24_1448) in which the clock leaves the turn out, with its numbers: the probe
        // left round Kerbin, watched from a ship on Kerbin (its frame turns). The refresh dropped the last frame's seed
        // and drove the orbit at loop time: the icon stood off its own orbit by Kerbin's turn over the new shift
        // (52.41 degrees, 1066 km) until the next drive.
        [Theory]
        [InlineData(true, 52.41)]
        [InlineData(false, 0.0)]
        public void WhereTheClockJumps_TheIconOfTheProbeStaysOnItsOrbit(bool rotatingFrame, double offBefore)
        {
            const uint pid = 2556235248;
            const double live = 5367465844.542, oldShift = 2817989703.5, newShift = 2808302677.55;
            using (var stock = new StockReaimBodies())
            {
                // The orbit up to the jump, and the same one running on over the time left out.
                OrbitSegment Half(double epoch, double clock) => new OrbitSegment
                {
                    bodyName = "Kerbin", startUT = epoch, endUT = epoch + 2e7, epoch = epoch, aimedClockSeconds = clock,
                    semiMajorAxis = 1584504.009, eccentricity = 0.486425, inclination = 0.2586,
                    longitudeOfAscendingNode = 352.168, argumentOfPeriapsis = 159.348, meanAnomalyAtEpoch = 4.9371843489,
                };
                const double epochBefore = 2547281419.766;
                OrbitSegment before = Half(epochBefore, 0.0),
                    after = Half(epochBefore + (oldShift - newShift), oldShift - newShift);
                CelestialBody kerbin = stock["Kerbin"];
                kerbin.inverseRotation = rotatingFrame;
                kerbin.rotPeriodRecip = 1.0 / kerbin.rotationPeriod;
                Planetarium.ZupAtT(live, kerbin, ref Planetarium.Zup);
                ShadowRenderDriver.Reset();
                GhostMapPresence.ResetForTesting();
                try
                {
                    // The place on the drawn orbit, and that of the frame before the jump beside it.
                    Vector3d onOrbit = At(after, kerbin, live - newShift);
                    Assert.InRange((At(before, kerbin, live - oldShift) - onOrbit).magnitude, 0.0, 1000.0);
                    Assert.InRange(onOrbit.magnitude, 1206500.0, 1207700.0);
                    Vector3d Icon(Orbit orbit)
                    {
                        orbit.UpdateFromUT(GhostMapPresence.ResolveUnseededPropagateUT(pid, orbit.epoch, live - newShift, live));
                        return orbit.pos;
                    }

                    Orbit asBefore = OrbitOf(after, kerbin);
                    Assert.InRange(Vector3d.Angle(Icon(asBefore), onOrbit), offBefore - 0.01, offBefore + 0.01);

                    ShadowRenderDriver.SetStockConicSeedForTesting(pid, 10939, before, "Kerbin");
                    Orbit applied = OrbitOf(after, kerbin);
                    Assert.True(GhostMapPresence.ReplaceSeedOfAnotherClock(
                        pid, 10940, applied, after, kerbin, oldShift, newShift, () => live));
                    Assert.False(ShadowRenderDriver.TryGetFreshStockConicSeed(pid, 10940, out _, out _));
                    Assert.InRange((Icon(applied) - onOrbit).magnitude, 0.0, 1.0);

                    // A clock that stands still keeps the seed, and the orbit as it was applied.
                    ShadowRenderDriver.SetStockConicSeedForTesting(pid, 10939, before, "Kerbin");
                    Orbit kept = OrbitOf(after, kerbin);
                    Assert.False(GhostMapPresence.ReplaceSeedOfAnotherClock(
                        pid, 10940, kept, after, kerbin, newShift, newShift, () => before.startUT + newShift));
                    Assert.Equal(after.epoch, kept.epoch);
                }
                finally
                {
                    ShadowRenderDriver.Reset();
                    GhostMapPresence.ResetForTesting();
                }
            }
        }

        // An orbit recorded in pieces goes on as one; an orbit the ship changed to in the meantime is as recorded.
        [Fact]
        public void AnOrbitInPieces_RunsOnAsOne()
        {
            double turn = Period(14e9);
            KeptFirstLeg leg = LegOf(2.5 * turn, 3.0 * turn, (0.0, 2.5 * turn, 14e9));
            KeptFirstLeg.LeftOutTurns cut = Assert.Single(leg.Cuts);
            var cuts = new[] { cut };
            OrbitSegment Piece(double from, double to, double a) => new OrbitSegment
                { bodyName = "Kerbin", startUT = from, endUT = to, semiMajorAxis = a, epoch = from, meanAnomalyAtEpoch = 1.0 };
            var orbits = new List<OrbitSegment>
            {
                Piece(-1e5, cut.StartUT + 1e6, 1584504.0), Piece(cut.StartUT + 1e6, cut.EndUT - 1e6, 1584504.5),
                Piece(cut.EndUT - 1e6, cut.EndUT + 1e5, 1584505.0), Piece(cut.EndUT + 1e5, cut.EndUT + 2e5, 1584505.0),
                Piece(cut.EndUT + 2e5, cut.EndUT + 3e5, 1700000.0),
            };
            var sections = new List<TrackSection>
            {
                new TrackSection { checkpoints = orbits.GetRange(0, 3) }, new TrackSection(),
                new TrackSection { checkpoints = orbits.GetRange(3, 2) },
            };
            List<OrbitSegment> segments = orbits;
            List<TrackSection> flown = sections;
            LeftBehindShips.RunOnOverTheCuts(cuts, ref segments, ref flown);
            foreach (List<OrbitSegment> list in new[] { segments, flown.Where(s => s.checkpoints != null).SelectMany(s => s.checkpoints).ToList() })
            {
                Assert.Equal(new[] { (-1e5, cut.StartUT), (cut.StartUT, cut.EndUT + 1e5), (cut.EndUT + 1e5, cut.EndUT + 2e5), (cut.EndUT + 2e5, cut.EndUT + 3e5) },
                    list.Select(o => (o.startUT, o.endUT)));
                Assert.Equal(new[] { -1e5, -1e5 + cut.LengthSeconds, -1e5 + cut.LengthSeconds, cut.EndUT + 2e5 }, list.Select(o => o.epoch));
                Assert.Equal(new[] { 1584504.0, 1584504.0, 1584504.0, 1700000.0 }, list.Select(o => o.semiMajorAxis));
                Assert.Equal(new[] { cut.LengthSeconds, 0.0, 0.0, 0.0 }, list.Select(o => o.aimedClockSeconds));
            }
            Assert.Equal(2, flown[0].checkpoints.Count);
            Assert.Equal(cut.StartUT + 1e6, orbits[0].endUT); // the recording itself is not touched

            // A ship that lands, or changes its orbit, in the time left out has nothing to go on with.
            List<OrbitSegment> other = new List<OrbitSegment> { Piece(-1e5, cut.StartUT + 1e6, 1584504.0), Piece(cut.StartUT + 1e6, cut.EndUT + 1e6, 1.7e6) }, same = other;
            List<TrackSection> none = null;
            LeftBehindShips.RunOnOverTheCuts(cuts, ref other, ref none);
            Assert.Same(same, other);
            Assert.Null(none);
        }

        // The flown slow trip to Duna, eleven windows: aimed on each, no hole where the kept part ends and the aimed one
        // starts, and no more of a course change there than at the edge of any aimed trip.
        [Fact]
        public void TheSlowTripToDuna_IsAimedOnEveryWindow()
        {
            using (var stock = new StockReaimBodies())
            {
                Listen();
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load("duna-slow-trip-recorded");
                KeptFirstLeg leg = u.Plan.KeptLeg;
                Assert.Equal(1, (int)leg.StayTurns);
                Assert.Equal(1.0, u.Schedule.CadenceSeconds / u.Schedule.SynodicPeriodSeconds, 9);
                for (long w = 0; w <= Windows; w++)
                {
                    lines.Clear();
                    Assert.True(Ask(u, w, out List<OrbitSegment> drawn, out _), "window " + w);
                    string said = Assert.Single(lines, l => l.Contains("kept first leg: member="));
                    output.WriteLine(said);
                    OrbitSegment before = drawn.Last(s => s.endUT == leg.BurnUT), after = drawn.First(s => s.startUT == leg.BurnUT);
                    Assert.InRange((At(before, stock["Sun"], leg.BurnUT) - At(after, stock["Sun"], leg.BurnUT)).magnitude, 0.0, 1000.0);
                    Assert.InRange(Field(said, "burnTurn"), 0.0, 5.0);
                    Assert.Equal(0.0, Field(said, "thrustTurn"));
                }
            }
        }

        // The windows of a flight with time left out: the launch planet stands against the target so that both
        // the start and the burn see the target where they need it. On round orbits that is exact.
        // catches: a sign or a wrap of the offset wrong, for a target further out or further in.
        [Theory]
        [InlineData(9203545.0, 17315400.0)] // Kerbin to Duna
        [InlineData(9203545.0, 2215754.0)] // Kerbin to Moho
        [InlineData(5657995.0, 104661432.0)] // Eve to Jool
        public void TheWindows_MoveWithTheTimeLeftOut(double origin, double target)
        {
            double synodic = Math.Abs(1.0 / (1.0 / target - 1.0 / origin));
            const double burn = 4e7, tof = 3e6;
            foreach (double cut in new[] { 0.0, 1e5, 0.5 * origin, 0.999 * origin, origin, 5.3 * origin })
            {
                double offset = ReaimWindowPlanner.WindowOffsetSeconds(origin, target, cut);
                Assert.InRange(offset, 0.0, synodic);
                ReaimWindowPlanner.ReaimWindowSchedule s = ReaimWindowPlanner.Plan(origin, target, burn, tof, 1e5, 5e7, 6e7, cut, 1e6);
                Assert.True(s.Valid);
                Assert.True(s.FirstDepartureUT >= 6e7 && s.FirstDepartureUT < 6e7 + synodic);
                Assert.Equal(synodic, s.CadenceSeconds, 3); // counted from what is played, not from the recorded span
                for (int w = 0; w < 3; w++)
                {
                    double live = s.FirstDepartureUT + w * synodic;
                    // The leg turns with the launch planet at the edge, which the ship leaves `cut` nearer to its burn.
                    double turned = (live + cut - burn) / origin, needs = (live - burn) / target;
                    double off = turned - needs - Math.Round(turned - needs);
                    Assert.True(Math.Abs(off) < 1e-6, off.ToString("R", IC));
                }
            }
        }

        // Another recording of the unit round the Sun would stay behind: only the ship's own leg turns.
        [Fact]
        public void AnotherRecordingRoundTheSun_RefusesTheLoop()
        {
            using (new StockReaimBodies())
            {
                Listen();
                Assert.Throws<Xunit.Sdk.XunitException>(() => Load(Return, c =>
                {
                    DropsAStageAtJool(c);
                    Recording stage = c.Last();
                    OrbitSegment sun = c[0].OrbitSegments.First(s => s.bodyName == "Sun");
                    stage.OrbitSegments.Add(sun);
                    stage.TerminalOrbitBody = "Sun";
                    stage.ExplicitEndUT = sun.endUT;
                }));
                Assert.Single(lines, l => l.Contains(" loop=refused reason=launch-other-recording-round-the-sun "));
            }
        }

        // catches: two plans that differ only in the kept leg sharing a cached window.
        [Fact]
        public void TheKeptLeg_IsInTheWindowDigest()
        {
            var plan = new ReaimMissionPlan { Supported = true, LaunchBody = "Kerbin", TargetBody = "Duna" };
            var sched = default(ReaimWindowPlanner.ReaimWindowSchedule);
            var seen = new HashSet<ulong> { ReaimWindowDigest.Compute(null, plan, sched) };
            KeptFirstLeg leg = LegOf(3e6, 10e6, (0.0, 3e6, 14e9));
            foreach (KeptFirstLeg l in new[] { leg, LegOf(3.1e6, 10e6, (0.0, 3e6, 14e9)), LegOf(3e6, 10e6, (1.0, 3e6, 14e9)), LegOf(3e6, 10e6, (0.0, 3e6, 14.1e9)) })
            {
                plan.KeptLeg = l;
                seen.Add(ReaimWindowDigest.Compute(null, plan, sched));
            }
            plan.DepartureTurnInPlace = true;
            seen.Add(ReaimWindowDigest.Compute(null, plan, sched));
            Assert.Equal(6, seen.Count);
        }

        // ------------------------------------------------------------------ everything else

        // Every value of a unit that a clock, a ghost or a route could read, and its first windows' orbits.
        internal static string Dump(string fixture, bool keepLegs, bool earlierRules = false)
        {
            OptimizerRepeatPassSweepTests.Reset();
            ReaimPlaybackResolver.Shared.ResetForTesting();
            KeptFirstLeg.OffForTesting = !keepLegs;
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            CommittedListOptimizer.PopulateLoopSyncParentIndices(RecordingStore.CommittedRecordings.ToList());
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            var sb = new StringBuilder();
            foreach (RecordingTree tree in trees)
            {
                var mission = new Mission("m-" + tree.Id, tree.Id, fixture)
                { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0 };
                mission.LoopTrueWindowsFromUT = mission.LoopAnchorUT = 1.0;
                var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true);
                GhostPlaybackLogic.LoopUnit unit;
                if (!(earlierRules
                        ? MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                            mission, trees, committed, 30.0, bodies, TransitedBodyRotationMode.Loose, false, out unit)
                        : MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                            mission, trees, committed, 30.0, bodies, TransitedBodyRotationMode.Loose, false, out unit)))
                { sb.Append("none;"); continue; }
                Walk(sb, unit, 0);
                for (long k = 0; k < 4; k++)
                {
                    sb.Append("\nlaunch ").Append(B(unit.LaunchUTForCycle(k)));
                    Walk(sb, unit.LaunchCutForCycle(k), 0);
                }
                if (!unit.IsReaim) continue;
                Recording t = committed[unit.TransferMemberIndex];
                ReaimMemberKey key = unit.ResolveReaimMemberKey(t.RecordingId, t.OrbitSegments);
                Walk(sb.Append("\nkey "), key, 0);
                for (long w = 0; w < 4; w++)
                {
                    bool aimed = ReaimPlaybackResolver.Shared.TryResolveWindowSegments(key, t.OrbitSegments,
                        unit.ReaimPlan.Value, unit.ReaimSchedule.Value, w, out List<OrbitSegment> segments, out _);
                    Walk(sb.Append("\nw").Append(w).Append(aimed ? " aimed " : " recorded "), segments, 0);
                }
            }
            return sb.ToString();
        }

        private static string B(double v) => BitConverter.DoubleToInt64Bits(v).ToString("X16", IC) + " ";

        private static void Walk(StringBuilder sb, object o, int depth)
        {
            switch (o)
            {
                case null: return;
                case double v: sb.Append(B(v)); return;
                case float f: sb.Append(B(f)); return;
                case string s: sb.Append(s).Append(' '); return;
                case Delegate _: case Recording _: case RecordingTree _: return;
                case IEnumerable list: foreach (object e in list) Walk(sb, e, depth + 1); sb.Append(']'); return;
            }
            Type type = o.GetType();
            if (type.IsPrimitive || type.IsEnum) { sb.Append(Convert.ToString(o, IC)).Append(' '); return; }
            if (type.Namespace == null || !(type.Namespace.StartsWith("Parsek", StringComparison.Ordinal)
                || type.Namespace.StartsWith("System", StringComparison.Ordinal)) || depth > 7) return;
            foreach (FieldInfo f in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                object v = f.GetValue(o);
                if (v == null || v is Delegate) continue;
                sb.Append(f.Name).Append('='); Walk(sb, v, depth + 1);
            }
        }

        // catches: a kept leg on any other flight, and a refused loop that is not today's to the last bit.
        [Fact]
        public void OnlyTheTripsWithABigBurnChange()
        {
            using (new StockReaimBodies())
            {
                ParsekLog.SuppressLogging = true;
                var changed = new List<string>();
                int units = 0;
                foreach (string fx in FixtureCorpus.FixturesWithTrees())
                {
                    string off = Dump(fx, false);
                    if (off.Contains("launch ")) units++;
                    if (off != Dump(fx, true)) changed.Add(fx);
                }
                Assert.True(units > 30, units.ToString(IC));
                Assert.Equal(new[] { "duna-park-recorded", "duna-slow-trip-recorded", "duna3-landing-stock", Return, "moho2-landing-stock" }, changed.OrderBy(f => f, StringComparer.Ordinal));
            }
        }

        // catches: a run started before the update whose launches and arrivals move under it.
        [Theory]
        [InlineData(Return)]
        [InlineData("duna3-landing-stock")]
        [InlineData("moho2-landing-stock")]
        public void ARunStartedBeforeTheUpdate_IsNeverAimedFromItsBurn(string fixture)
        {
            using (new StockReaimBodies())
            {
                string without = Dump(fixture, false, earlierRules: true);
                Listen();
                Assert.Equal(without, Dump(fixture, true, earlierRules: true));
                Assert.DoesNotContain(lines, l => l.Contains("kept first leg: "));
            }
        }
    }
}
