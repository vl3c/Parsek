using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;
using W = Parsek.Tests.RouteWarpLaneFixtureTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A supply route between two orbiting stations under the player's own moves in time, flown with no game: the
    /// route of LSD-10 / LSD-17 on its committed fixture, the production tick, and the production load paths of a
    /// Rewind to Launch and of a Re-Fly. The numbers of the lanes that fly the same steps come from here.
    /// </summary>
    [Collection("Sequential")]
    public class RouteTimelineLaneTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> lines = new List<string>();

        public RouteTimelineLaneTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            W.ResetAll();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
        }

        public void Dispose()
        {
            W.ResetAll();
            RouteCirclingFuel.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public enum Back { RewindToLaunch, ReFly }

        private string[] Docks() => lines.Where(l => l.Contains(" FIRED ") && l.Contains("runUT="))
            .Select(l => double.Parse(l.Substring(l.IndexOf("runUT=", StringComparison.Ordinal) + 6).Split(' ', ';', ')')[0], IC)
                .ToString("F2", IC)).ToArray();

        [Theory]
        [InlineData(Back.RewindToLaunch, 5600.0)]
        [InlineData(Back.RewindToLaunch, 6395.0)]
        [InlineData(Back.RewindToLaunch, 6512.0)]
        [InlineData(Back.ReFly, 5600.0)]
        [InlineData(Back.ReFly, 6400.0)]
        [InlineData(Back.ReFly, 6512.0)]
        public void BackToALaunch_TheLaterDeliveriesHappenAgainOnce_AtTheSameInstants(Back how, double launchUT)
        {
            F.Loaded f = F.Load();
            var env = new RouteLaneCargo { Resource = "Ore" };
            env.Stage(F.StationAPid, 150.0, 225.0);
            env.Stage(F.StationBPid, 45.0, 225.0);
            env.Install();
            Route route = W.CreateAndActivate(f, 3960.0, 0);
            W.TickTo(3961.0, launchUT, 1.0, 50.0, env);
            RouteLaneDryFlight.Save launch = RouteLaneDryFlight.Write(launchUT, env);
            string[] before = Docks();
            lines.Clear();
            W.TickTo(launchUT + 1.0, 8480.0, 1.0, 50.0, env);
            string[] future = Docks();
            Assert.Equal(new[] { "4547.63", "6504.46", "8461.28" }, before.Concat(future));
            Assert.Equal(15.0, env.Amount[F.StationAPid], 6);

            lines.Clear();
            double clock = how == Back.ReFly ? RouteLaneDryFlight.ReFly(launch, env) : RouteLaneDryFlight.RewindToLaunch(launch, env);
            route = RouteStore.CommittedRoutes.Single();
            Assert.Equal(before.Length, route.CompletedCycles);
            Assert.Equal(before.Length, W.Count(RouteEventType.RouteCargoDelivered));
            Assert.Equal(150.0 - 45.0 * before.Length, env.Amount[F.StationAPid], 6);
            ParsekLog.ResetRateLimitsForTesting();
            W.BuildDrawnUnit(f, route, clock);
            W.TickTo(clock + 1.0, 8480.0, 1.0, 50.0, env);
            Assert.Equal(future, Docks());
            Assert.Equal(15.0, env.Amount[F.StationAPid], 6);
            Assert.Equal(180.0, env.Amount[F.StationBPid], 6);
            Assert.Equal(3, route.CompletedCycles);
            Assert.Equal(0, route.SkippedCycles);
            Assert.Equal(3, W.Count(RouteEventType.RouteCargoDelivered));
            Assert.Equal(3L, route.LadderNextCycle);
            Assert.Equal(10255.72, route.LadderNextUT, 2);
        }

        // Lines only the running game writes: a lane pins one as a lane that has flown green pins it.
        private static readonly string[] FlownLanes =
        {
            "LSD-17-route-orbital-f9-and-cold-load.toml", "IR-3-route-refly-discard-merge.toml", "IR-14-route-on-off-back-to-save.toml",
        };

        private static string AnyNames(string s) => Regex.Replace(Regex.Replace(Regex.Replace(s, "[0-9a-f]{32}", "TREE"),
            @"label=[a-z0-9-]+", "label=L"), @"name='[^']*'", "name=N");

        // The whole log of the lane's steps.
        private string Fly(string spec, bool late, bool forgetful)
        {
            List<ReplayLaneSpecTests.Step> steps = ReplayLaneSpecTests.Steps(spec);
            F.Loaded f = F.Load();
            if (spec.Contains("addTanks"))
                RouteStationLadderFixtureTests.LoadShipsThatBurnRcsFuel(f);
            var dry = new RouteLaneDryFlight(f, 3900.37, lines) { RoutesKeepTheirFuture = forgetful };
            if (late)
            {
                dry.BootSeconds = 180.0;
                dry.SceneSeconds = 30.0;
            }
            dry.Names[F.StationAPid] = "Station A";
            dry.Names[F.StationBPid] = "Station B";
            dry.Capacity[F.StationAPid] = dry.Capacity[F.StationBPid] = 225.0;
            foreach (ReplayLaneSpecTests.Step first in steps.Where(s => s.Cmd == "ReadVesselResources" && s.Label.StartsWith("r0", StringComparison.Ordinal)
                         && s.Args["expect"].StartsWith("Ore:", StringComparison.Ordinal)))
                dry.Env.Stage(uint.Parse(first.Args["pid"], IC), double.Parse(first.Args["expect"].Split(':')[1], IC), 225.0);
            dry.Env.Install();
            dry.Fly(steps);
            return string.Join("\n", lines) + "\n";
        }

        // Late: the scene loads and the walk to the pad take far longer than on the flights measured so far.
        [Theory]
        [InlineData("LSD-20-route-orbital-rewind-to-launch.toml", false)]
        [InlineData("LSD-20-route-orbital-rewind-to-launch.toml", true)]
        [InlineData("LSD-21-route-orbital-refly-merge.toml", false)]
        [InlineData("LSD-21-route-orbital-refly-merge.toml", true)]
        [InlineData("LSD-22-route-orbital-later-runs-long-warp.toml", false)]
        [InlineData("LSD-22-route-orbital-later-runs-long-warp.toml", true)]
        public void ALaneFliesItsSteps_AndItsPatternsReadTheCodesOwnLines(string lane, bool late)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(lane);
            Assert.Contains("fixtures/saves/bdock-redock-transfer-recorded\"", spec);
            List<ReplayLaneSpecTests.Step> steps = ReplayLaneSpecTests.Steps(spec);
            List<string> want = DepartureTurnLaneSyncTests.Patterns(spec, "required"),
                forbidden = DepartureTurnLaneSyncTests.Patterns(spec, "forbidden");
            Assert.NotEmpty(want);
            Assert.NotEmpty(forbidden);
            string all = Fly(spec, late, false);

            string proven = string.Concat(FlownLanes.Select(DepartureTurnLaneSyncTests.ReadSpec)
                .SelectMany(s => DepartureTurnLaneSyncTests.Patterns(s, "required")).Select(p => AnyNames(p) + "\n"));
            var missing = new List<string>();
            foreach (string p in want)
            {
                Match m = Regex.Match(all, p);
                if (!m.Success)
                {
                    if (!proven.Contains(AnyNames(p) + "\n")) missing.Add("no line for " + p);
                    continue;
                }
                // Without the line it ends on, a pattern must not find its proof elsewhere.
                int end = m.Index + m.Length - 1, from = all.LastIndexOf('\n', end) + 1, to = all.IndexOf('\n', end) + 1;
                if (Regex.IsMatch(all.Remove(from, to - from), p)) missing.Add("also matches another line: " + p);
            }
            missing.AddRange(forbidden.Where(p => Regex.IsMatch(all, p)).Select(p => "a good run writes " + p));
            // Every delivery on the timeline that holds, made twice, must red the lane.
            int back = !steps.Any(s => s.Cmd.StartsWith("InvokeRewind", StringComparison.Ordinal)) ? 0 : all.LastIndexOf("name='" + RouteStore.CommittedRoutes.Single().Name + "' status=Active completed=1 skipped=0", StringComparison.Ordinal);
            Assert.True(back >= 0);
            foreach (Match fired in Regex.Matches(all.Substring(back), @"[^\n]* FIRED full cycle [^\n]*\n"))
                if (!forbidden.Any(p => Regex.IsMatch(all + fired.Value, p))) missing.Add("a second one passes: " + fired.Value);
            Assert.True(missing.Count == 0, string.Join("\n", missing) + "\n" + string.Join("\n", lines.Where(l => Regex.IsMatch(l,
                "MISSIONMARK|FIRED|listhandles|expect res|ladder base|go-back|rewind|Delivery write"))));
        }

        [Theory]
        [InlineData("LSD-20-route-orbital-rewind-to-launch.toml")]
        [InlineData("LSD-21-route-orbital-refly-merge.toml")]
        public void ALoadThatLeavesTheRoutesInTheFuture_RedsTheLane(string lane)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(lane);
            string all = Fly(spec, false, true);
            Assert.Contains("match=false", all);
            Assert.Contains(DepartureTurnLaneSyncTests.Patterns(spec, "required"),
                p => p.Contains("listhandles route index=0") && !Regex.IsMatch(all, p));
        }
    }
}
