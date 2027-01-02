using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Dropped stages that every launch draws, let go round a big burn soon after the moon; and the stages of a ship that is left
    /// out, as the further ships of a flight read them (todo ROUTE-STAGE-OF-THE-CLIMB-HOLDS-THE-LAUNCHES).
    /// </summary>
    [Collection("Sequential")]
    public class StagesLetGoOnTheWayTests : IDisposable
    {
        private const double Day = 21600.0;
        private readonly LoopWorld world;
        private readonly List<string> lines = new List<string>();

        public StagesLetGoOnTheWayTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.StockAsTheGameReadsIt();
            ParsekLog.TestSinkForTesting = lines.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private AuditResult Audit(ForgedFlight made, bool route, out LoopFlight f)
        {
            f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.Contains("method=moon-station ", lines.Last(l => l.Contains("Launch plan:")));
            AuditResult r = RuleAudit.Run(f, 4);
            Assert.InRange(r.Worst(LoopEventKind.Dock), 0.0, 1.0);
            Assert.InRange(r.Worst(LoopEventKind.Undock), 0.0, 1.0);
            Assert.InRange(r.WorstEdgeFraction, 0.0, 0.01);
            Assert.InRange(r.WorstJump, 0.0, 1.0);
            return r;
        }

        // catches: a flight that parts from a stage before its big burn, or right after it, aimed after that burn all the same. The
        // ship has to be back on its recorded path by then, so nothing was left to aim, no method timed it and it docked 1,487 km off.
        [Theory]
        [InlineData(3000.0, true)]
        [InlineData(3600.0, false)]
        [InlineData(3900.0, true)]
        [InlineData(3900.0, false)]
        public void AStageLetGoRoundTheBurn_LeavesTheAimBeforeIt(double afterTheEdge, bool route)
        {
            ForgedFlight made = HomeFromMinmus.Make(world);
            HomeFromMinmus.LetGo(made, HomeFromMinmus.EdgeUT + afterTheEdge);

            Audit(made, route, out _);
        }

        // catches: the clock of a longer coast changed before the burn that is kept. Such a launch was listed and timed, and could
        // not be drawn on its new coast: it stepped 120 and 411 km.
        [Theory]
        [InlineData(double.NaN, 20000.0, true)]
        [InlineData(double.NaN, 20000.0, false)]
        [InlineData(8000.0, 50000.0, true)]
        public void TheClockChangesAfterTheBurnThatIsKept(double burnAfter, double stageAfter, bool route)
        {
            ForgedFlight made = HomeFromMinmus.Make(world, burnAfter);
            if (!double.IsNaN(stageAfter))
                HomeFromMinmus.LetGo(made, HomeFromMinmus.EdgeUT + stageAfter);

            AuditResult r = Audit(made, route, out LoopFlight f);

            Assert.Contains(lines, l => l.Contains("keepsBurnUT="));
            Assert.InRange((r.Launches[3].LaunchUT - r.Launches[0].LaunchUT) / 3.0, 0.0, 30.0 * Day);
        }

        // catches: a burn kept where the aim before it leaves as often. Kept, a burn 19,000 s after the edge has its first launch
        // after 33 days, not 8.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ABurnIsNotKept_WhereTheAimBeforeItLeavesAsOften(bool route)
        {
            AuditResult r = Audit(HomeFromMinmus.Make(world, 19000.0), route, out LoopFlight f);

            Assert.InRange(r.Launches[0].LaunchUT - f.NowUT, 0.0, 20.0 * Day);
            Assert.InRange((r.Launches[3].LaunchUT - r.Launches[0].LaunchUT) / 3.0, 0.0, 30.0 * Day);
        }

        // catches: a launch whose new coast cannot be written in two pieces round the change of its clock, said to be flown.
        [Fact]
        public void ACoastWhoseClockChangesBeforeItIsAimed_IsNoLaunch()
        {
            var at = new Vector3d(4.0e7, 0.0, 0.0);
            var moves = new Vector3d(-200.0, 200.0, 0.0);
            MoonBend Made(double holdUT) => new MoonBend(1u, false, 0.0, 50000.0, 3.5316e12, new Vector3d(2.0e7, 1.5e7, 0.0), new Vector3d(-400.0, 100.0, 0.0), at, moves)
                { HoldUT = holdUT, Burn = new MoonBend.EarlyBurn(new List<double> { 4000.0 }, new List<Vector3d> { new Vector3d(-100.0, 0.0, 0.0) }) };
            foreach (double extra in new[] { -300.0, 0.0, 300.0 })
                foreach (double holdUT in new[] { double.NaN, 1000.0, 3999.0, 5000.0, 51000.0 })
                {
                    MoonBend bend = Made(holdUT);
                    bool aimed = bend.TryAim(0.0, 0.0, Vector3d.zero, Vector3d.zero, out MoonBend.Aim aim, new MoonLaunch.Way(extra, 0.0));
                    Assert.Equal(extra == 0.0 || holdUT == 5000.0, aimed);
                    if (aimed)
                        Assert.True(bend.TryAddSegments(aim, "Kerbin", new List<OrbitSegment>()));
                }
        }

        // catches: a further ship that reads the stage of a ship the mission leaves out, which the first ship does not: its row has no
        // link there, and that read as "not linked yet". The ships then turned unlike, and 19 or 20 became one.
        [Theory]
        [InlineData("kerbin-jool-orbit")]
        [InlineData("kerbin-eeloo-orbit")]
        [InlineData("moho-eeloo-landing")]
        public void EveryShipOfAFlight_LeavesOutTheStageOfAShipThatIsLeftOut(string name)
        {
            string home = name.StartsWith("moho", StringComparison.Ordinal) ? "Moho" : "Kerbin";
            ForgedFlight made = ForgedFlights.Make(world, name);
            List<OrbitSegment> flown = made.Committed.SelectMany(r => r.OrbitSegments).ToList();
            OrbitSegment there = flown.Where(s => s.bodyName != "Sun" && s.eccentricity < 0.5).OrderBy(s => s.startUT).Last();
            // The stage comes off at the other planet, by a probe that the recording leaves in orbit at home.
            Recording stage = HomeFromMinmus.LetGo(made, there.startUT + 20.0);
            stage.ParentAnchorRecordingId = AddProbe(made, flown.First(s => s.bodyName == home && s.eccentricity < 0.5)).RecordingId;
            made.AddStationsTo(world);
            made.PutInStore();

            LoopFlight f = LoopFlight.FromStore(world, made.Name).Loop(m => m.ExcludedIntervalKeys.Add("probe"));

            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(f.Ships > 1, "ships " + f.Ships + ": " + lines.LastOrDefault(l => l.Contains("keeps ONE ship")));
            string Turns(GhostPlaybackLogic.LoopUnit u) => string.Join("|", u.ReaimPlan?.DepartureTurnDecline,
                u.ReaimPlan?.OrbitArrivalTurnDecline, u.ReaimPlan?.LandingTurnDecline);
            string first = Turns(f.EveryShip[0]);
            Assert.DoesNotContain("debris", first);
            for (int ship = 1; ship < f.Ships; ship++)
                Assert.Equal(first, Turns(f.EveryShip[ship]));
        }

        private static Recording AddProbe(ForgedFlight made, OrbitSegment orbit)
        {
            double parts = orbit.startUT + 10.0;
            Recording from = made.Committed.First(r => !r.IsDebris && r.StartUT <= parts && r.EndUT >= parts);
            orbit.startUT = parts;
            orbit.endUT = made.Committed.Max(r => r.EndUT) - 1000.0;
            var probe = new Recording
            {
                RecordingId = "probe", TreeId = made.Tree.Id, VesselName = "Probe", VesselPersistentId = 777u, RecordedVesselGuid = ForgeIds.Id("probe", 1),
                ParentAnchorRecordingId = from.RecordingId, StartBodyName = orbit.bodyName, StartSituation = "Orbiting", ParentBranchPointId = "parts",
                ExplicitStartUT = parts, ExplicitEndUT = orbit.endUT,
            };
            probe.OrbitSegments.Add(orbit);
            ForgeWriter.EndInOrbit(probe, orbit);
            var parting = new BranchPoint { Id = "parts", UT = parts, Type = BranchPointType.JointBreak };
            parting.ParentRecordingIds.Add(from.RecordingId);
            parting.ChildRecordingIds.Add(probe.RecordingId);
            made.Tree.BranchPoints.Add(parting);
            made.Tree.AddOrReplaceRecording(probe);
            made.Committed.Add(probe);
            return probe;
        }
    }
}
