using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Display;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // The map's line and icon of a burn between two orbits, on the leg the ship of a loop is on.
    [Collection("Sequential")]
    public class MapBurnLineTests : IDisposable
    {
        public MapBurnLineTests() => LoopFlight.ResetProduct();

        public void Dispose() => LoopFlight.ResetProduct();

        // catches: a burn stretched between two orbits that the launch turns by different angles or comes to at another place on
        // them (Eve 1,167 km, Duna 210 km, Tylo 273 km, the Mun 454 km beside the ship), and the burn of a pass that the
        // launch no longer makes, drawn at the planet while the ship is millions of km away.
        [Theory]
        [InlineData("kerbin-duna-orbit-and-back", 6, 0)]
        [InlineData("kerbin-eve-orbit-duna-orbit-and-back", 10, 0)]
        [InlineData("kerbin-bop-tylo-landing", 6, 0)]
        [InlineData("mun-station-kerbin-station-duna-station", 6, 0)]
        [InlineData("kerbin-ground-orbit-high-station", 2, 0)]
        [InlineData("kerbin-past-duna-jool", 2, 2)]
        [InlineData("kerbin-duna-burn-round-the-sun", 2, 4)]
        public void TheLineOfABurn_GoesThroughTheShip(string name, int atLeast, int flownElsewhere)
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = ForgedFlights.Play(world, name, false);
                var probe = new ReplayProbe(f);
                int through = 0, elsewhere = 0;
                foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 3).Skip(1))
                    foreach (int i in f.Unit.MemberIndices)
                        foreach (GhostTrajectoryPolylineRenderer.LegPolyline leg in GhostTrajectoryPolylineRenderer.BuildLegsForRecording(f.Committed[i]))
                        {
                            if (!GhostTrajectoryPolylineRenderer.IsRunLegAnchorCandidate(f.Committed[i].OrbitSegments, leg.bodyName, leg.startUT, leg.endUT))
                                continue;
                            double live = LiveAt(f.Unit, 0.5 * (leg.startUT + leg.endUT), launch);
                            ProbeGhost ship = probe.Flight(live).FirstOrDefault(g => g.Member == i && g.ReplayUT > leg.startUT && g.ReplayUT < leg.endUT);
                            if (ship.Body == null || !ship.Placed)
                                continue;
                            Recording drawn = probe.DrawnOnTheMap(i, live);
                            if (GhostTrajectoryPolylineRenderer.TryResolveReaimedLegFilter(i, drawn, live, f.Units, out ReaimedLegFilter flownElse)
                                && flownElse.Supersedes(drawn.OrbitSegments, leg.bodyName, leg.startUT, leg.endUT))
                            {
                                elsewhere++;
                                continue;
                            }
                            double off = (MapHead(world, f, drawn, i, leg, ship.ReplayUT, live) - ship.Pos).magnitude;
                            Assert.True(off < 1.0, string.Format(CultureInfo.InvariantCulture,
                                "{0}: launch {1}, the {2} burn at {3:F0} is drawn {4:F0} m beside the ship", name, launch.Cycle, leg.bodyName, leg.startUT, off));
                            through++;
                        }
                Assert.True(through >= atLeast, name + ": only " + through + " burns");
                Assert.Equal(flownElsewhere, elsewhere);
            }
        }

        // As the map's walk asks for it: the head of the leg, from the orbits of the launch and its turn there.
        private static Vector3d MapHead(LoopWorld world, LoopFlight f, Recording drawn, int i,
            GhostTrajectoryPolylineRenderer.LegPolyline leg, double ut, double live)
        {
            List<OrbitSegment> arrival = GhostMapPresence.ResolveLandingTurnedMapOrbitSegments(
                i, drawn.RecordingId, drawn.OrbitSegments, live, f.Units, out TurnedBodies arrivalBodies);
            List<OrbitSegment> departure = GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments(
                i, drawn.RecordingId, drawn.OrbitSegments, live, f.Units, out TurnedBodies departureBodies);
            world.StandAt(live, leg.bodyName);
            LoopTurnBack turnBack = GhostPlaybackLogic.ResolveSampleLoopTurnBack(i, live, ut, f.Committed, f.Units, new LoopTurnBackBodiesCache())
                .For(0.5 * (leg.startUT + leg.endUT));
            Assert.True(GhostTrajectoryPolylineRenderer.IsDrawnAsFlown(true, turnBack));
            Orbit before = null, after = null;
            PolylineHeadPoint head = GhostTrajectoryPolylineRenderer.ComputeLegHead(drawn, leg, 0, world[leg.bodyName], ut,
                double.NaN, double.NaN, 1, ref before, ref after, GhostPlaybackLogic.MapBodyFixedShiftSeconds(turnBack, leg.bodyName), turnBack,
                GhostTrajectoryPolylineRenderer.SelectLegAnchorSegments(arrival, arrivalBodies, departure, departureBodies, leg.bodyName),
                flownHeadUT: ut);
            Assert.True(head.Anchored);
            return head.BodyRelative.xzy + world.BodyPos(leg.bodyName, live);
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

        // catches: a leg ahead of the ship, or one outside a loop, taken off the orbits that hold it.
        [Fact]
        public void OnlyTheShipsOwnLegInALoop_IsDrawnAsFlown()
        {
            var late = new LoopTurnBack(5000.0, null);
            Assert.True(GhostTrajectoryPolylineRenderer.IsDrawnAsFlown(true, late));
            Assert.False(GhostTrajectoryPolylineRenderer.IsDrawnAsFlown(false, late));
            Assert.False(GhostTrajectoryPolylineRenderer.IsDrawnAsFlown(true, default(LoopTurnBack)));
        }

        // catches: the line and the icon that ride one leg placed by two rules.
        [Fact]
        public void TheLineAndTheIcon_TakeTheSameHead()
        {
            string poly = Read("GhostTrajectoryPolylineRenderer.cs");
            Assert.Contains("asFlown = IsDrawnAsFlown(!deorbitTailLeg, legTurnBack),", poly);
            Assert.Contains("double flownUT = p.asFlown ? p.clipHeadUT : double.NaN;", poly);
            Assert.Equal(2, poly.Split(new[] { "flownHeadUT: flownUT)" }, StringSplitOptions.None).Length - 1);
            Assert.Contains("p.asFlown ? p.clipHeadUT : double.NaN);", Read("GhostTrajectoryPolylineRenderer.HeadPublish.cs"));
        }

        private static string Read(string file) => SourceScanText.ReadCode(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Display", file));
    }
}
