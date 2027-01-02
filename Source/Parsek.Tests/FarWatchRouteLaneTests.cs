using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Lane FW-45 with no game: the supply route it makes, flown over the unit the product builds, and the stops of its
    /// spec against where the watched ship is (todo ROUTE-WATCH-PASS-AND-DOCK-CAMERA).
    /// </summary>
    [Collection("Sequential")]
    public class FarWatchRouteLaneTests : IDisposable
    {
        private const string Lane = "FW-45-far-watch-supply-route-to-its-dock.toml";
        private const uint Station = 2710512000u;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        public void Dispose() => LoopFlight.ResetProduct();

        // catches: a stop of the lane that no longer holds the pass or the dock it is named for, and a pass over the launch
        // site that the far watch would hand back. The seconds: how long after the save's clock the route is made.
        [Theory]
        [InlineData(60.0)]
        [InlineData(180.0)]
        public void TheLanesStopsHoldItsPassesAndItsDocks(double boot)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(Lane);
            List<ReplayLaneSpecTests.Step> steps = ReplayLaneSpecTests.Steps(spec);
            using (var m = new ReplayLaneModel("pad-runway-pair", null, double.NaN, ReplayLaneSpecTests.Forged(spec)))
            {
                Assert.All(steps.Where(s => s.Args.ContainsKey("tree")), s => Assert.Equal(m.Tree.Id, s.Args["tree"]));
                Assert.Contains("count = { min = " + m.Committed.Count.ToString(IC) + ", max = " + m.Committed.Count.ToString(IC) + " }", spec);
                ConfigNode ship = m.FlightState.GetNodes("VESSEL").Single(v => v.GetValue("persistentId") == steps[0].Args["focusPid"]);
                double lat = double.Parse(ship.GetValue("lat"), IC), lon = double.Parse(ship.GetValue("lon"), IC);
                LoopWorld world = m.World;
                LoopFlight route = LoopFlight.FromStore(world, "lane");
                route.NowUT = m.SwitchOnUT - 5.0 + boot;
                route = route.AsRoute();
                Assert.True(route.Refusal == null, route.Refusal);
                LoopStationApproachPlan plan = route.Unit.StationApproach;
                Assert.Equal(Station, plan.StationPid);
                Assert.True(double.IsNaN(plan.DockedHoldEndUT)); // the run ends at its dock
                var probe = new ReplayProbe(route);

                Vector3d Ground(double ut) => world.SurfaceOffset("Kerbin", lat, lon, 70.0, ut);
                bool Drawn(double ut, out Vector3d at)
                {
                    ProbeGhost g = probe.Flight(ut).FirstOrDefault(x => x.Placed && !route.Committed[x.Member].IsDebris);
                    at = g.Body == null ? Vector3d.zero : g.Pos - world.BodyPos("Kerbin", ut);
                    return g.Body != null;
                }
                double Away(double ut) => Drawn(ut, out Vector3d at) ? (at - Ground(ut)).magnitude : double.NaN;

                // The marks and what lies between them.
                double now = route.NowUT;
                var marks = new Dictionary<string, double>();
                foreach (ReplayLaneSpecTests.Step s in steps)
                {
                    if (s.Cmd == "WarpToUT")
                    {
                        double to = double.Parse(s.Args["ut"], IC);
                        Assert.True(to > now, "goes back to " + s.Args["ut"]);
                        now = to;
                    }
                    if (s.Cmd == "MissionMark") marks[s.Args["label"]] = now;
                    if (s.Cmd == "EnterWatchMode") Assert.InRange(Away(now), 0.0, 5e3);
                    if (s.Cmd == "FarWatch" && s.Args["op"] == "start") Assert.True(Away(now) > FarWatchDecisions.TakeoverDistanceMeters);
                }

                foreach ((string from, string till) in new[] { ("fw45-far0", "fw45-pass1"), ("fw45-pass1", "fw45-pass2"), ("fw45-far1", "fw45-pass3") })
                {
                    Assert.True(Away(marks[from]) > FarWatchDecisions.TakeoverDistanceMeters, from);
                    Assert.True(Away(marks[till]) > FarWatchDecisions.TakeoverDistanceMeters, till);
                    // It comes over the launch site again at 101 to 141 km: beyond the near watch's range.
                    double closest = double.MaxValue;
                    for (double ut = marks[from]; ut < marks[till]; ut += 1.0)
                        if (Drawn(ut, out _)) closest = Math.Min(closest, Away(ut));
                    Assert.True(closest > FarWatchDecisions.TakeoverDistanceMeters, from + ": " + closest.ToString("F0", IC));
                }

                // Each end of the wait in the low orbit, by the far watch's tick between the frame before it and the one
                // after (50x, a second a tick): the drone looked 310 and 187 km beside the ship.
                int waits = 0;
                GhostPlaybackState stamped = null;
                for (double ut = marks["fw45-watch0"]; ut < marks["fw45-docked1"]; ut += 1.0)
                {
                    ProbeGhost before = probe.Flight(ut).FirstOrDefault(x => x.Placed && !route.Committed[x.Member].IsDebris);
                    bool waited = before.Body != null && probe.Circling(before.Member, ut, before.ReplayUT);
                    if (waited) stamped = probe.LastState;
                    ProbeGhost after = probe.Flight(ut + 1.0).FirstOrDefault(x => x.Placed && !route.Committed[x.Member].IsDebris);
                    if (!waited || after.Body == null || probe.Circling(after.Member, ut + 1.0, after.ReplayUT)) continue;
                    waits++;
                    double wait = stamped.bodyFixedShiftSeconds;
                    Assert.NotNull(stamped.circling);
                    Assert.True(probe.ReadBetweenFrames(after.Member, ut + 1.0, after.ReplayUT, stamped, out Vector3d read));
                    Assert.True((read - after.Pos).magnitude < 1.0, "off by " + (read - after.Pos).magnitude.ToString("F0", IC) + " m");
                    Assert.Null(stamped.circling);
                    // With the stamps of the wait it is far off.
                    stamped.bodyFixedShiftSeconds = wait;
                    Assert.True(probe.ReadBetweenFrames(after.Member, ut + 1.0, after.ReplayUT, stamped, out Vector3d stale, stamps: false));
                    Assert.True((stale - after.Pos).magnitude > 100e3);
                }
                Assert.Equal(2, waits);

                // The docks: under way at the mark before, 20 s of the station alone at the mark after, no next launch yet.
                foreach ((string from, string till) in new[] { ("fw45-pass2", "fw45-docked0"), ("fw45-pass3", "fw45-docked1") })
                {
                    double dock = double.NaN;
                    for (double ut = marks[from]; ut < marks[till] && double.IsNaN(dock); ut += 0.5)
                        if (!Drawn(ut, out _)) dock = ut;
                    Assert.True(marks[till] - dock >= 20.0, till + ": dock at " + dock.ToString("F1", IC));
                    Assert.False(Drawn(marks[till], out _));
                    Assert.False(Drawn(marks[till] + 60.0, out _));
                }
            }
        }
    }
}
