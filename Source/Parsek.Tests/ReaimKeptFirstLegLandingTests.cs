using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;
using Loaded = Parsek.Tests.OrbitArrivalTurnFixtureTests.LoadedUnit;

namespace Parsek.Tests
{
    /// <summary>
    /// A looped flight that burns big round the Sun and then lands (KeptFirstLeg, step 4 of
    /// docs/dev/plans/plan-reaim-two-arc-trips.md): the recorded flights through the real unit builder, clock
    /// and resolver on stock orbit objects, launches 0 to 10. The joins up to the burn and after it close; the
    /// arrival turns to meet the path where a landing may turn, else it stands as recorded and the log names why.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimKeptFirstLegLandingTests : IDisposable
    {
        private const long Windows = 10;
        private const string Duna3 = "duna3-landing-stock", Moho2 = "moho2-landing-stock";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public ReaimKeptFirstLegLandingTests(ITestOutputHelper output) { this.output = output; Reset(); }

        public void Dispose()
        {
            Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
        }

        private static void Reset()
        {
            KeptFirstLeg.OffForTesting = false;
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

        private static Vector3d At(OrbitSegment s, CelestialBody body, double ut) => ReaimKeptFirstLegTests.At(s, body, ut);

        /// <summary>The largest gaps of launches 0 to 10, metres.</summary>
        private struct Gaps
        {
            public double LaunchEdge, Joins, TargetEdge, LeastTargetEdge, TargetCentre;
        }

        // The drawn list of one launch against the live planets: recorded time + shift is live time.
        private static void Measure(StockReaimBodies stock, List<OrbitSegment> drawn, in ReaimMissionPlan plan,
            double shift, ref Gaps g, double later = 0.0)
        {
            CelestialBody sun = stock["Sun"], launch = stock[plan.LaunchBody], target = stock[plan.TargetBody];
            double exitUT = plan.KeptLeg.ExitUT, entryUT = plan.RecordedArrivalUT;
            List<OrbitSegment> legs = drawn.Where(s => s.bodyName == "Sun" && s.startUT < entryUT).ToList();
            OrbitSegment escape = drawn.Last(s => s.bodyName == launch.bodyName && s.endUT <= exitUT + 1.0),
                arrive = drawn.First(s => s.bodyName == target.bodyName);
            Assert.Equal(entryUT, arrive.startUT, 3);
            g.LaunchEdge = Math.Max(g.LaunchEdge, (At(legs[0], sun, exitUT)
                - launch.orbit.getRelativePositionAtUT(exitUT + shift + plan.KeptLeg.LeftOutAfter(exitUT)) - At(escape, launch, exitUT)).magnitude);
            for (int i = 1; i < legs.Count; i++)
            {
                // The two pieces of an orbit with turns left out meet at one live instant, not one recorded.
                double stays = legs[i - 1].aimedClockSeconds != 0.0 && legs[i].aimedClockSeconds != 0.0
                    ? legs[i].aimedClockSeconds - legs[i - 1].aimedClockSeconds : 0.0;
                g.Joins = Math.Max(g.Joins, (At(legs[i - 1], sun, legs[i].startUT + stays) - At(legs[i], sun, legs[i].startUT)).magnitude);
            }
            Vector3d end = At(legs.Last(), sun, entryUT + later) - target.orbit.getRelativePositionAtUT(entryUT + later + shift);
            double step = (end - At(arrive, target, entryUT)).magnitude;
            g.TargetEdge = Math.Max(g.TargetEdge, step);
            g.LeastTargetEdge = g.LeastTargetEdge == 0.0 ? step : Math.Min(g.LeastTargetEdge, step);
            g.TargetCentre = Math.Max(g.TargetCentre, end.magnitude);
        }

        private Gaps MeasureAimed(StockReaimBodies stock, Loaded u, out List<double> burns, out List<double> dvs,
            out List<double> mids, out List<double> arrives)
        {
            var g = new Gaps();
            burns = new List<double>(); dvs = new List<double>(); mids = new List<double>(); arrives = new List<double>();
            ReaimMissionPlan plan = u.Plan;
            var drawnOf = new List<OrbitSegment>[Windows + 1];
            for (long w = 0; w <= Windows; w++)
                Assert.True(ReaimKeptFirstLegTests.Ask(u, w, out drawnOf[w], out _), "window " + w);
            for (long w = 0; w <= Windows; w++)
            {
                List<OrbitSegment> drawn = drawnOf[w];
                string of = " window=" + w.ToString(IC) + " ";
                string said = Assert.Single(lines, l => l.Contains("kept first leg: member=") && l.Contains(of)),
                    plane = Assert.Single(lines, l => l.Contains("transfer plane: member=") && l.Contains(of));
                Assert.Contains(of + "verdict=aimed reason=none ", said);
                burns.Add(ReaimKeptFirstLegTests.Field(said, "burnTurn")); dvs.Add(ReaimKeptFirstLegTests.Field(said, "burnDv"));
                mids.Add(plane.Contains("legs=two") ? ReaimKeptFirstLegTests.Field(plane, "mid") : 0.0);
                arrives.Add(ReaimKeptFirstLegTests.Field(plane, "arrive"));
                double shift = u.Schedule.DepartureUTForWindow(w) - plan.RecordedDepartureUT;
                Measure(stock, drawn, plan, shift, ref g, u.Unit.ArrivalTurnSource?.ArrivesLaterSeconds(w) ?? 0.0);
                foreach (double ut in new[] { plan.KeptLeg.ExitUT + 1.0, plan.KeptLeg.BurnUT + 1.0, plan.RecordedArrivalUT - 2.0 })
                {
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(
                        u.Unit, ut + shift + plan.KeptLeg.LeftOutAfter(ut), out double at, out long cycle));
                    Assert.Equal(w, cycle); Assert.InRange(at - ut, -0.05, 0.05);
                }
            }
            return g;
        }

        private string Say(in Gaps g) => string.Format(IC, "launch edge {0:F1} m, joins {1:F1} m, target edge {2:F0} to {3:F0} m",
            g.LaunchEdge, g.Joins, g.LeastTargetEdge, g.TargetEdge);

        // Today's loop of the same flight: the recording again and again, the planets elsewhere.
        private Gaps MeasureFaithful(StockReaimBodies stock, string fixture, in ReaimMissionPlan plan)
        {
            KeptFirstLeg.OffForTesting = true;
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(System.IO.Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
            var mission = new Mission("m", trees.Single().Id, fixture)
            { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopTrueWindowsFromUT = 1.0, LoopAnchorUT = 1.0 };
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0,
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true), TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit unit));
            KeptFirstLeg.OffForTesting = false;
            Assert.False(unit.IsReaim);
            List<OrbitSegment> drawn = committed.Single(r => r.OrbitSegments != null
                && r.OrbitSegments.Any(s => s.bodyName == "Sun" && !s.isPredicted)).OrbitSegments;
            var g = new Gaps();
            for (long k = 0; k <= Windows; k++)
                Measure(stock, drawn, plan, unit.PhaseAnchorUT + k * unit.OverlapCadenceSeconds - unit.SpanStartUT, ref g);
            return g;
        }

        // The whole trip of a landing whose arrival may not turn. It is aimed at the target's centre, and the
        // arrival stands at the sphere's edge as recorded: one step of one sphere, as every aimed landing has whose arrival is refused.
        // catches: a landing left flying into empty space; a jump at the launch planet, at the burn or at a kept orbit's end.
        [Theory]
        [InlineData(Duna3, "moon-pass", 2, 4.9, 1126.0, 3.1)]
        public void ALandingWhoseArrivalKeepsItsPlace_IsAimedFromTheBurn(
            string fixture, string why, int windows, double mostBurnTurn, double mostDv, double mostArrive)
        {
            using (var stock = new StockReaimBodies())
            {
                Listen();
                Loaded u = ReaimKeptFirstLegTests.Load(fixture);
                string built = Assert.Single(lines, l => l.Contains("kept first leg: mission='" + fixture + "' "));
                output.WriteLine(built);
                Assert.Contains(" loop=aimed reason=none ", built);
                Assert.EndsWith(" arrival=" + why + " launch=early refusedLaunches=0/11", built);
                Assert.False(ReaimPlaybackResolver.MayTurnArrival(u.Plan));
                Assert.Equal(why, u.Plan.LandingTurnDecline);
                Assert.Equal(windows, (int)Math.Round(u.Schedule.CadenceSeconds / u.Schedule.SynodicPeriodSeconds));
                Assert.Equal(u.Unit.CadenceSeconds, u.Unit.OverlapCadenceSeconds); // one ship at a time
                Gaps g = MeasureAimed(stock, u, out List<double> burns, out List<double> dvs, out List<double> mids, out List<double> arrives);
                Gaps was = MeasureFaithful(stock, fixture, u.Plan);
                output.WriteLine("before: " + Say(was));
                output.WriteLine("after:  " + Say(g));
                output.WriteLine(string.Format(IC, "burn turn {0}, dv {1:F0} to {2:F0} m/s, mid-course {3}, arrive {4}",
                    ReaimKeptFirstLegTests.Med(burns), dvs.Min(), dvs.Max(), ReaimKeptFirstLegTests.Med(mids), ReaimKeptFirstLegTests.Med(arrives)));
                double sphere = stock[u.Plan.TargetBody].sphereOfInfluence;
                Assert.True(g.LaunchEdge < 1000.0); Assert.True(g.Joins < 1000.0);
                Assert.True(g.TargetCentre < 1000.0, g.TargetCentre.ToString("R", IC));
                Assert.InRange(g.LeastTargetEdge / sphere, 0.99, 1.01); Assert.InRange(g.TargetEdge / sphere, 0.99, 1.01);
                Assert.True(was.LaunchEdge > 1e9 && was.TargetEdge > 1e9);
                Assert.True(burns.Max() < mostBurnTurn && dvs.Max() < mostDv && arrives.Max() < mostArrive);
            }
        }

        private static readonly Dictionary<string, string> Lander = new Dictionary<string, string>
        { [Duna3] = "b4d7ac0cf0da4dbab567f5e399288ad9", [Moho2] = "bbdc6f08533a40fe864720396083cfcb" };

        // The ground under a landing turns; the orbit it comes down from does not. They meet when the planet
        // stands, at the live descent, as it stood at the recorded one (plus the arrival's own turn).
        private void LandsOverTheRecordedGround(StockReaimBodies stock, Loaded u, string landerId, Func<long, double> arrivalTurn)
        {
            CelestialBody target = stock[u.Plan.TargetBody];
            double day = target.rotationPeriod, worst = 0.0;
            int lander = u.Committed.FindIndex(r => r.RecordingId == landerId);
            Recording rec = u.Committed[lander];
            Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
            double from = rec.StartUT + 1.0, to = rec.EndUT - 1.0;
            for (long w = 0; w <= Windows; w++)
            {
                double psi = arrivalTurn(w), near = u.Schedule.DepartureUTForWindow(w) + rec.StartUT - u.Plan.RecordedDepartureUT;
                Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(u.Unit, u.Unit.LaunchUTForCycle(w) + 1.0, from, out double live));
                Assert.InRange(live - near, 0.0 - 2e7, day + 1.0);
                worst = Math.Max(worst, Math.Abs(OrbitArrivalTurn.Wrap180((live - from) / day * 360.0 - psi)));
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(u.Unit, live + (to - from), out double at, out long cycle));
                Assert.Equal(w, cycle); Assert.InRange(at - to, -0.05, 0.05);
                int asked = 0;
                double Live(double ut)
                {
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(u.Unit, u.Unit.LaunchUTForCycle(w) + 1.0, ut, out double l));
                    return l;
                }
                for (int i = 0; i < u.Committed.Count; i++)
                    if (!u.Committed[i].IsDebris)
                        asked += ReaimKeptFirstLegTests.CheckSamples(u, i, target.bodyName, double.MaxValue, Live, w, psi, day);
                Assert.True(asked > 10, asked.ToString(IC));
            }
            // The ship's own samples there (its capture burn) are drawn, not skipped with the ship standing still.
            Recording ship = u.Committed[u.TransferMemberIndex];
            var flown = Assert.IsType<ReaimedTrajectory>(ReaimPlaybackResolver.Shared.ResolveForFrame(
                u.Unit.ResolveReaimMemberKey(ship.RecordingId, ship.OrbitSegments), ship, u.Plan, u.Schedule, 1, out _));
            Assert.All(ship.TrackSections.Where(s => s.referenceFrame == ReferenceFrame.Absolute && s.frames != null
                    && s.frames.Count > 0 && s.frames[0].bodyName == target.bodyName),
                s => Assert.True(flown.TryFindLandingTurnSection((s.startUT + s.endUT) / 2.0, out _), s.startUT.ToString("R", IC)));
            output.WriteLine("ground off the recorded one at the descent: at most " + worst.ToString("F5", IC) + " deg");
            Assert.True(worst < 1e-3, worst.ToString("R", IC));
        }

        [Theory]
        [InlineData(Duna3, false)]
        [InlineData(Moho2, true)]
        public void TheLanding_ComesDownOverTheRecordedGround(string fixture, bool turns)
        {
            using (var stock = new StockReaimBodies())
            {
                Loaded u = ReaimKeptFirstLegTests.Load(fixture);
                Assert.Equal(turns, u.Plan.LandingTurnEligible);
                LandsOverTheRecordedGround(stock, u, Lander[fixture], w =>
                {
                    Assert.True(ReaimKeptFirstLegTests.Ask(u, w, out _, out ReaimPlaybackResolver.WindowDecision d));
                    Assert.Equal(turns, d.OrbitArrivalTurnDeg != 0.0);
                    return d.OrbitArrivalTurnDeg;
                });
            }
        }

        // moho2 dropped a stage at Moho that flew off round the Sun again. The landing turns with it and waits
        // nowhere at Moho's edge, where it stood for up to eight days. The trip waited 5.4 turns round the Sun: five are
        // left out, so it flies every third window and not every eighteenth.
        // catches: a stage that leaves again, back to holding the whole landing at the edge; a wait flown whole.
        [Fact]
        public void ALandingWhoseStageFliesOffAgain_TurnsAndWaitsNowhere()
        {
            using (var stock = new StockReaimBodies())
            {
                Listen();
                Loaded u = ReaimKeptFirstLegTests.Load(Moho2);
                string built = Assert.Single(lines, l => l.Contains("kept first leg: mission='" + Moho2 + "' "));
                Assert.EndsWith(" arrival=turned launch=early refusedLaunches=0/11", built);
                Assert.Equal(3, (int)Math.Round(u.Schedule.CadenceSeconds / u.Schedule.SynodicPeriodSeconds));
                Gaps g = MeasureAimed(stock, u, out List<double> burns, out List<double> dvs, out _, out List<double> arrives);
                output.WriteLine(Say(g) + string.Format(IC, " burn {0:F1} dv {1:F0} arrive {2:F1}", burns.Max(), dvs.Max(), arrives.Max()));
                Assert.True(g.LaunchEdge < 1000.0); Assert.True(g.Joins < 1000.0);
                Assert.InRange(g.TargetEdge / stock["Moho"].sphereOfInfluence, 0.0, 2.01);
                for (long w = 0; w <= Windows; w++)
                {
                    Assert.True(ReaimKeptFirstLegTests.Ask(u, w, out _, out _));
                    double before = u.Unit.ArrivalHoldAtUT - 60.0, after = u.Unit.ArrivalHoldAtUT + 60.0, from = u.Unit.LaunchUTForCycle(w) + 1.0;
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(u.Unit, from, before, out double a));
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(u.Unit, from, after, out double b));
                    Assert.Equal(after - before, b - a, 3);
                }
            }
        }

        // The stage moho2 drops at Moho flies on for 42 minutes after the ship has landed. The wait before the next
        // launch is long enough to draw all of it, once per launch.
        // catches: the falling stage gone with the ship's last second, or drawn twice.
        [Fact]
        public void AStageStillFlyingWhenTheShipHasLanded_IsDrawnOnThroughTheWait()
        {
            using (new StockReaimBodies())
            {
                Loaded u = ReaimKeptFirstLegTests.Load(Moho2);
                Assert.False(GhostPlaybackLogic.UnitHasUniformCycles(u.Unit));
                List<int> late = Enumerable.Range(0, u.Committed.Count).Where(i => u.Committed[i].EndUT > u.Unit.SpanEndUT + 1.0).ToList();
                foreach (int i in late)
                    output.WriteLine(u.Committed[i].RecordingId + " " + (u.Committed[i].EndUT - u.Unit.SpanEndUT).ToString("F0", IC) + " s past the end, debris " + u.Committed[i].IsDebris);
                Recording stage = u.Committed[Assert.Single(late)];
                Assert.True(GhostPlaybackLogic.DebrisHasLoopFall(u.Unit, stage)); // what the engine asks for a dropped stage
                for (long k = 0; k <= Windows; k++)
                {
                    Assert.True(GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(u.Unit, k, out double endLive));
                    Assert.True(endLive + stage.EndUT - u.Unit.SpanEndUT < u.Unit.LaunchUTForCycle(k + 1));
                    foreach (double past in new[] { 1.0, stage.EndUT - u.Unit.SpanEndUT - 1.0 })
                    {
                        Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(u.Unit, endLive + past, out _, out long cycle));
                        Assert.Equal(k, cycle);
                        Assert.True(GhostPlaybackLogic.TryComputeFallLoopUT(u.Unit, k, endLive + past, out double at));
                        Assert.Equal(u.Unit.SpanEndUT + past, at, 3);
                    }
                }
            }
        }

        // duna3 without its pass of Ike and the stage it left on the way in: nothing is left that may not turn.
        private static void MissesIke(List<Recording> committed)
        {
            RecordingTree tree = RecordingStore.CommittedTrees.Single();
            double arrival = committed.SelectMany(r => r.OrbitSegments ?? new List<OrbitSegment>())
                .Where(s => s.bodyName == "Duna").Min(s => s.startUT);
            foreach (Recording r in committed.Where(r => r.IsDebris && r.StartUT > arrival).ToList())
            {
                committed.Remove(r);
                tree.Recordings.Remove(r.RecordingId);
            }
            foreach (Recording r in committed)
            {
                r.OrbitSegments?.RemoveAll(s => s.bodyName == "Ike");
                r.Points?.RemoveAll(p => p.bodyName == "Ike");
                r.TrackSections?.RemoveAll(s => (s.frames != null && s.frames.Any(p => p.bodyName == "Ike"))
                    || (s.checkpoints != null && s.checkpoints.Any(c => c.bodyName == "Ike")));
            }
        }

        // A landing that may turn meets the path at the target's edge, and waits for the ground to turn as far.
        // catches: a kept first leg that switches the landing turn off, or turns the arrival and not the wait.
        [Fact]
        public void ALandingThatMayTurn_MeetsThePathAtTheEdge()
        {
            using (var stock = new StockReaimBodies())
            {
                Listen();
                Loaded u = ReaimKeptFirstLegTests.Load(Duna3, MissesIke);
                string built = Assert.Single(lines, l => l.Contains("kept first leg: mission='"));
                output.WriteLine(built);
                foreach (string l in lines.Where(l => l.Contains("landing turn"))) output.WriteLine(l);
                Assert.EndsWith(" arrival=turned launch=early refusedLaunches=0/11", built);
                Assert.True(u.Plan.LandingTurnEligible);
                var turns = new double[Windows + 1];
                Gaps g = MeasureAimed(stock, u, out _, out _, out _, out _);
                for (long w = 0; w <= Windows; w++)
                {
                    Assert.True(ReaimKeptFirstLegTests.Ask(u, w, out _, out ReaimPlaybackResolver.WindowDecision d));
                    turns[w] = d.OrbitArrivalTurnDeg;
                    Assert.NotEqual(0.0, turns[w]);
                }
                output.WriteLine(Say(g));
                Assert.True(g.LaunchEdge < 1000.0); Assert.True(g.Joins < 1000.0); Assert.True(g.TargetEdge < 1000.0);
                LandsOverTheRecordedGround(stock, u, Lander[Duna3], w => turns[w]);
            }
        }

        // catches: a refusal that lets a loop through, or an arrival that does not say why it keeps its place.
        [Fact]
        public void AnArrival_RefusesTheLoop_OrSaysWhyItKeepsItsPlace()
        {
            Assert.Null(KeptFirstLeg.ArrivalRefusal(true, null, null, false, out string why)); Assert.Null(why);
            Assert.Null(KeptFirstLeg.ArrivalRefusal(true, "landing", null, false, out why)); Assert.Null(why);
            Assert.Null(KeptFirstLeg.ArrivalRefusal(false, "landing", "moon-pass", false, out why)); Assert.Equal("moon-pass", why);
            Assert.Null(KeptFirstLeg.ArrivalRefusal(false, "landing", null, false, out why)); Assert.Equal("not-decided", why);
            Assert.Equal("descent-trigger", KeptFirstLeg.ArrivalRefusal(false, "landing", "moon-pass", true, out why)); Assert.Null(why);
            Assert.Equal("station", KeptFirstLeg.ArrivalRefusal(false, "station", null, false, out why)); Assert.Null(why);
            Assert.Equal("not-decided", KeptFirstLeg.ArrivalRefusal(false, null, null, false, out why)); Assert.Null(why);
        }
    }
}
