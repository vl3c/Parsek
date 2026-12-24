using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The docked time of a loop or route whose station lives: the docking ship stands on the live station's port from its dock
    /// to its undock (<c>GhostPlaybackLogic.TryGetStationDockedHold</c>), the merged recording of ship and station stays hidden,
    /// and the ship's own next piece takes over in the same instant. Over the committed fixtures and the forged flights; the
    /// engine's side is in <c>StationApproachPlanTests.DockedHold.cs</c>.
    /// </summary>
    [Collection("Sequential")]
    public class DockedHoldTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public DockedHoldTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private LoopFlight Load(string name, bool route)
        {
            if (!name.EndsWith("-recorded", StringComparison.Ordinal))
                return ForgedFlights.Play(world, name, route);
            LoopFlight f = LoopFlight.Fixture(world, name);
            return route ? f.AsRoute() : f.Loop();
        }

        /// <summary>What the scene draws of the ship and the docked pair: the carrier, the pieces its station hides, the next one.</summary>
        private static List<ProbeGhost> Drawn(ReplayProbe probe, LoopStationApproachPlan plan, double live)
            => probe.Flight(live).Where(g => !g.NextCopy
                && (g.Member == plan.CarrierIndex || g.Member == plan.DockedHoldNextIndex || plan.IsHiddenAfterDock(g.Member))).ToList();

        // catches: the ship gone for the docked time, the station drawn twice, a step at the dock, a gap or a double ship at the
        // undock, and a hold read off another clock than the loop's (a stay that is cut short, or one that waits docked).
        [Theory]
        [InlineData("station-stay-recorded", true, 0, 1969)]            // 9,799 s when recorded
        [InlineData("station-trio-recorded", true, 1, 1970)]            // 5,884 s
        [InlineData("kerbin-ground-two-stations", true, 0, 600)]
        [InlineData("kerbin-ground-two-stations", true, 1, 7115)]       // 600 s, then docked until the next station lines up
        [InlineData("kerbin-three-stations", true, 0, 7287)]
        [InlineData("kerbin-station-and-back", true, 1, 600)]
        [InlineData("kerbin-station-long-stay", true, 1, 5363)]         // 60 hours
        [InlineData("kerbin-ground-mun-station-base", true, 0, 600)]
        [InlineData("minmus-station-recorded", false, 0, 40)]
        [InlineData("bdock-relative-recorded", false, 0, 3)]
        [InlineData("kerbin-ground-station", false, 1, 600)]
        public void WhileDocked_TheShipStandsOnTheLiveStation(string name, bool route, int launch, double seconds)
        {
            LoopFlight f = Load(name, route);
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            output.WriteLine(plan.Describe());
            double dock = RuleAudit.Run(f, launch + 1).Rows.First(r => r.Launch == launch && r.Event.Kind == LoopEventKind.Dock
                && Math.Abs(r.Event.UT - plan.DockUT) < 1.0).LiveUT;
            Assert.True(GhostPlaybackLogic.TryGetDockOffset(plan, f.Committed[plan.CarrierIndex], out Vector3d offset, out _));
            Assert.True(world.TryFindStation(plan.StationPid, plan.StationGuid, out uint station));
            var probe = new ReplayProbe(f);

            double held = 0.0, off = double.NaN, step = 0.0;
            bool next = false;
            const double Tick = 0.05, After = 3.0;
            for (double live = dock - 2.0; !next || live < dock + held + After; live += held > 5.0 && held < seconds - 5.0 ? 1.0 : Tick)
            {
                List<ProbeGhost> drawn = Drawn(probe, plan, live);
                bool over = live > dock + 1.0 && !drawn.Any(g => g.Held);
                if (next && live - dock - held > f.Committed[plan.DockedHoldNextIndex].EndUT - plan.DockedHoldEndUT - Tick)
                    break; // the flight ends a second after its undock
                ProbeGhost ship = Assert.Single(drawn);
                Assert.Equal(station, ship.Beside);
                double away = (ship.Pos - world.StationPos(station, live)).magnitude;
                if (!double.IsNaN(off) && !next) // past its undock the ship flies away
                    step = Math.Max(step, Math.Abs(away - off));
                off = away;
                if (ship.Held)
                {
                    Assert.False(next, "held again at " + live);
                    Assert.Equal(plan.CarrierIndex, ship.Member);
                    Assert.Equal(plan.DockUT, ship.ReplayUT);
                    Assert.InRange(away, offset.magnitude - 1e-3, offset.magnitude + 1e-3);
                    held = live - dock;
                }
                else if (over)
                {
                    Assert.Equal(plan.DockedHoldNextIndex, ship.Member);
                    next = true;
                }
            }
            output.WriteLine("held " + held + " s at " + offset.magnitude + " m, worst step " + step + " m");
            Assert.InRange(held, seconds - 2.0, seconds + 2.0);
            Assert.InRange(step, 0.0, 1.0);
        }

        // The merged recording stands alone where it was recorded, as before.
        [Theory]
        [InlineData("station-stay-recorded", true)]
        [InlineData("kerbin-ground-station", false)]
        public void WithTheStationGone_TheDockedPairIsDrawnAsRecorded(string name, bool route)
        {
            LoopFlight f = Load(name, route);
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            double dock = RuleAudit.Run(f, 1).Rows.First(r => r.Event.Kind == LoopEventKind.Dock).LiveUT;
            var probe = new ReplayProbe(f);
            Assert.True(Assert.Single(Drawn(probe, plan, dock + 100.0)).Held);
            world.RemoveStation(plan.StationPid);
            ProbeGhost pair = Assert.Single(Drawn(probe, plan, dock + 100.0));
            Assert.False(pair.Held);
            Assert.Contains(pair.Member, plan.HiddenAfterDockMembers);
        }

        // An old recording has no place beside the station: nothing is guessed, and the ship is gone while docked.
        [Theory]
        [InlineData("depot-route-recorded", true)]
        [InlineData("bdock-recorded", false)]
        public void WithNoRecordedPlace_NothingIsHeld(string name, bool route)
        {
            LoopFlight f = Load(name, route);
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            Assert.Equal(StationApproachMode.TimingOnly, plan.Mode);
            Assert.NotEmpty(plan.HiddenAfterDockMembers);
            Assert.True(double.IsNaN(plan.DockedHoldEndUT));
            double dock = RuleAudit.Run(f, 1).Rows.First(r => r.Event.Kind == LoopEventKind.Dock).LiveUT;
            Assert.Empty(Drawn(new ReplayProbe(f), plan, dock + 1.0));
        }

        // On the map the ship is not drawn while docked: the live station has its own icon there.
        [Fact]
        public void TheMap_ShowsNoDockedShip()
        {
            LoopFlight f = Load("station-stay-recorded", true);
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            double dock = RuleAudit.Run(f, 1).Rows.First(r => r.Event.Kind == LoopEventKind.Dock).LiveUT;
            var probe = new ReplayProbe(f);
            Assert.True(probe.Map(plan.CarrierIndex, dock - 1.0, out _));
            for (double after = 1.0; after < 1900.0; after += 100.0)
            {
                Assert.False(probe.Map(plan.CarrierIndex, dock + after, out _));
                Assert.False(probe.Map(plan.HiddenAfterDockMembers[0], dock + after, out _));
            }
        }
    }
}
