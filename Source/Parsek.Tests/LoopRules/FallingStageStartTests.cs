using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights to another planet with a dropped stage that still flies when the mission ends (todo
    /// LOOP-START-STILL-WAITS-AT-THE-EDGE). Such a loop kept whole days and its wait at the edge, for the sake of the
    /// stage. Nobody asks for that (owner, 2026-12-30: "we don't care about what debris does"): the ship leaves as it does
    /// without the stage, and the stage is still drawn for every launch.
    /// </summary>
    [Collection("Sequential")]
    public class FallingStageStartTests : IDisposable
    {
        private const double Past = 5000.0;
        private LoopWorld world;
        private readonly List<string> lines = new List<string>();

        public FallingStageStartTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = lines.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private static Stop[] Flight(string start, bool toAStation)
        {
            Stop there = toAStation ? Stop.Station("D", "Duna", 60e3) : Stop.Orbit("Duna", 100e3, 3);
            switch (start)
            {
                case "ground": return new[] { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Kerbin", 100e3, 3), there };
                case "orbit": return new[] { Stop.Orbit("Kerbin", 100e3, 3), there };
                case "moon": return new[] { Stop.Orbit("Mun", 50e3, 3), there };
                case "station": return new[] { Stop.Station("K", "Kerbin", 150e3), there };
                case "ground, then a station": return new[] { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Station("K", "Kerbin", 150e3), there };
                default: return new[] { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Sun", 17e9, 0.1), there };
            }
        }

        // One stage dropped on the last orbit the ship has round each of these bodies, still on it when the mission is over.
        private static ForgedFlight WithStages(ForgedFlight made, params string[] bodies)
        {
            double end = made.Committed.Max(r => r.EndUT);
            foreach (string body in bodies)
            {
                List<Recording> there = made.Committed.FindAll(r => !r.IsDebris && r.VesselName == "Forged ship"
                    && r.OrbitSegments.Exists(s => s.bodyName == body && s.eccentricity < 1.0));
                // At the target on the way in: a route's run ends with the undock there.
                Recording ship = body == "Duna" ? there[0] : there[there.Count - 1];
                OrbitSegment flown = ship.OrbitSegments.Last(s => s.bodyName == body && s.eccentricity < 1.0), rest = flown;
                flown.startUT = Math.Max(flown.startUT, flown.endUT - 100.0);
                rest.startUT = flown.endUT;
                rest.endUT = end + Past;
                rest.isPredicted = true;
                var stage = new Recording
                {
                    RecordingId = "stage-" + body, TreeId = ship.TreeId, IsDebris = true, VesselName = "Stage", VesselPersistentId = 880000u + (uint)made.Committed.Count,
                    LoopSyncParentIdx = made.Committed.IndexOf(ship), ExplicitStartUT = flown.startUT, ExplicitEndUT = rest.endUT,
                    TerminalStateValue = TerminalState.Orbiting,
                };
                stage.OrbitSegments.Add(flown);
                stage.OrbitSegments.Add(rest);
                made.Committed.Add(stage);
                made.Tree.Recordings[stage.RecordingId] = stage;
            }
            return made;
        }

        // catches: the start of a flight held back for its stage again, in one of the kinds of start (today's rule before
        // 1.0.7: edge step of 1.0 in the first five and up to 4 hours at the edge in the last, docks 1,490 km off in the
        // fifth); a stage that vanishes, stops or is drawn on another orbit once the ship's launch is moved.
        [Theory]
        [InlineData("ground", false, "Kerbin,Sun")]
        [InlineData("orbit", false, "Kerbin,Sun")]
        [InlineData("moon", false, "Mun")]
        [InlineData("station", false, "Kerbin")]
        [InlineData("ground, then a station", false, "Kerbin")]
        [InlineData("ground, burn round the Sun", false, "Kerbin")]
        [InlineData("ground", true, "Kerbin,Sun,Duna")]
        [InlineData("station", true, "Kerbin,Duna")]
        public void TheShipLeavesAsWithoutTheStage_AndTheStageIsDrawnForEveryLaunch(string start, bool route, string stages)
        {
            string[] bodies = stages.Split(',');
            Stop[] stops = Flight(start, route);
            LoopFlight plain = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, stops), route);
            double[] launches = Enumerable.Range(0, 5).Select(k => plain.Unit.Launches.LaunchUT(k)).ToArray();
            world.Dispose();
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = lines.Add;

            LoopFlight f = ForgedFlights.Play(world, WithStages(FlightForge.Forge(world, ForgedFlights.FromUT, stops), bodies), route);

            Assert.Null(f.Refusal);
            Assert.DoesNotContain(lines, l => l.Contains(OrbitDepartureTurn.ReasonFallPastSpan));
            for (int k = 0; k < launches.Length; k++)
                Assert.Equal(launches[k], f.Unit.Launches.LaunchUT(k), 1);
            AuditResult r = RuleAudit.Run(f, 4);
            Assert.Equal(4, r.Launches.Count);
            Assert.InRange(r.WorstEdgeFraction, 0.0, 0.01);
            Assert.InRange(r.LongestWait(WaitWhere.Edge), 0.0, 1.0);
            Assert.InRange(r.Worst(LoopEventKind.Dock), 0.0, 1.0);
            Assert.InRange(r.WorstJump, 0.0, 1.0);
            foreach (Recording stage in f.Committed.Where(c => c.IsDebris && c.RecordingId.StartsWith("stage-")).ToList())
                for (long k = 0; k < 3; k++)
                    AssertDrawnToItsEnd(f, stage, k);
        }

        // catches: the ship under way at the update moved to the new launch hour in the middle of its flight.
        [Theory]
        [InlineData("ground", 0.3)]
        [InlineData("ground", 0.8)]
        [InlineData("orbit", 0.5)]
        [InlineData("station", 0.5)]
        public void TheShipUnderWayAtTheUpdate_FinishesAsItLeft(string start, double updatedAt)
        {
            LoopFlight l = ForgedFlights.Play(world, WithStages(FlightForge.Forge(world, ForgedFlights.FromUT, Flight(start, false)), "Kerbin"), false);
            double onUT = l.Mission.LoopAnchorUT, span = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = l.Reload(loadUT, savedByThisBuild: false);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 1000.0 * span, onUT);
            ReaimMissionPlan old = before.Unit.EarlierRun.Unit.ReaimPlan.Value;
            Assert.False(old.MoonTurnEligible || old.DepartureTurnEligible, "1.0.6 did not time this flight to its ground");
            double leftUT = GhostPlaybackLogic.NextLoopLaunchUT(before.Unit, onUT), updatedUT = leftUT + updatedAt * span;
            List<Vector3d> was = Places(before, leftUT, updatedUT, span);
            LoopFlight after = At(updatedUT, updatedUT);
            List<Vector3d> now = Places(after, leftUT, updatedUT, span);
            Assert.True(was.Count > 5);
            Assert.Equal(was.Count, now.Count);
            for (int i = 0; i < was.Count; i++)
                Assert.InRange((was[i] - now[i]).magnitude, 0.0, 1.0);
            Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(after.Unit, updatedUT) >= leftUT + span - 1.0);
            Assert.True(after.Unit.ReaimPlan.Value.MoonTurnEligible || after.Unit.ReaimPlan.Value.DepartureTurnEligible);
        }

        // Where the one ship is drawn from the update to its end.
        private static List<Vector3d> Places(LoopFlight f, double leftUT, double fromUT, double span)
        {
            var places = new List<Vector3d>();
            GhostPlaybackLogic.LoopUnit u = f.Unit;
            for (double ut = fromUT + 1.0; ut < leftUT + span - 30.0; ut += span / 30.0)
            {
                f.SetUnit(u.At(ut));
                places.Add(Assert.Single(new ReplayProbe(f).Flight(ut), g => g.Placed).Pos);
            }
            f.SetUnit(u);
            return places;
        }

        // Every moment between its drop and the end of what is known of it, the time past the mission's end among them.
        private void AssertDrawnToItsEnd(LoopFlight f, Recording stage, long launch)
        {
            GhostPlaybackLogic.LoopUnit u = f.Unit;
            int index = f.Committed.IndexOf(stage);
            double over = u.Launches.EndUT(launch), last = 0.0;
            for (int i = 1; i <= 20; i++)
            {
                // The last ten in the time past the mission's end, the first ten over the hour before it.
                double ut = i <= 10 ? over - 360.0 * (11 - i) : over + (i - 10) * (Past - 10.0) / 10.0;
                f.SetUnit(u.At(ut));
                var drawn = new List<ProbeGhost>();
                new ReplayProbe(f).DroppedStage(index, ut, drawn);
                string at = stage.RecordingId + " launch " + launch + " sample " + i;
                ProbeGhost g = drawn.FirstOrDefault(d => d.Cycle == launch);
                if (i <= 10 && GhostPlaybackLogic.TryComputeUnitLoopUT(u.At(ut), ut, out double head, out _) && head < stage.StartUT)
                    continue; // not dropped yet
                Assert.True(g.Placed && g.Body != null, at + ": not drawn, " + g.Reason);
                OrbitSegment orbit = stage.OrbitSegments[0];
                double radius = (g.Pos - world.BodyPos(g.Body, ut)).magnitude;
                Assert.Equal(orbit.bodyName, g.Body);
                Assert.InRange(radius, orbit.semiMajorAxis * (1.0 - orbit.eccentricity) * 0.9999, orbit.semiMajorAxis * (1.0 + orbit.eccentricity) * 1.0001);
                Assert.True(g.ReplayUT > last, at + ": stands still");
                last = g.ReplayUT;
            }
            Assert.InRange(last, u.SpanEndUT + Past - 20.0, stage.EndUT);
            f.SetUnit(u);
        }
    }
}
