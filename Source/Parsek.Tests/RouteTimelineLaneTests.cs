using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Logistics;
using Parsek.MapRender;
using Parsek.Tests.LoopRules;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;
using W = Parsek.Tests.RouteWarpLaneFixtureTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A supply route between two orbiting stations under the player's own moves in time, flown with no game: the
    /// route of LSD-10 / LSD-17 on its committed fixture, the production tick, and the production load paths of a
    /// Rewind to Launch and of a Re-Fly; and a route its save holds between two planets. The numbers of the lanes
    /// that fly the same steps come from here.
    /// </summary>
    [Collection("Sequential")]
    public class RouteTimelineLaneTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> lines = new List<string>();
        private readonly Dictionary<string, Action<RouteLaneDryFlight>> moments = new Dictionary<string, Action<RouteLaneDryFlight>>();
        private string stops = "";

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

        // Lane RDK-10: the route of RDK-1's host, whose Station B docks to a heavier station before the first run.
        // catches: a route held for good because its station is a part of another vessel now, and a lane whose numbers are another run's.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStationOnABiggerStation_TheRunsAreTheSame(bool docked)
        {
            const uint big = 2710534000u, rootOfB = 1710013000u;
            string spec = System.IO.File.ReadAllText(System.IO.Path.Combine(FixtureCorpus.RepoRoot(), "harness", "scenarios",
                "RDK-10-route-to-a-station-on-a-bigger-station.toml")).Replace("\r\n", "\n");
            List<ReplayLaneSpecTests.Step> steps = ReplayLaneSpecTests.Steps(spec);
            double[] waits = steps.Where(s => s.Cmd == "WarpToUT").Select(s => double.Parse(s.Args["ut"], IC)).ToArray();
            F.Loaded f = F.Load("route-station-big-station");
            LoopWorld world = LoopWorld.Stock();
            try
            {
                Assert.Equal(4, world.AddStationsFromSave(FixtureCorpus.LoadTextNode(System.IO.Path.Combine(
                    FixtureCorpus.HarnessSavesRoot(), "route-station-big-station", "persistent.sfs"))));
                Assert.Equal(rootOfB, world.RootPartOf(F.StationBPid));
                var env = new RouteLaneCargo { Resource = "Ore" };
                env.Stage(F.StationAPid, 150.0, 225.0);
                env.Stage(docked ? big : F.StationBPid, 45.0, 225.0);
                env.Install();
                if (docked)
                {
                    world.DockInto(F.StationBPid, big);
                    env.ByRootPart[rootOfB] = big;
                }
                Route route = W.CreateAndActivate(f, waits[0], 0);
                RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
                W.TickTo(waits[0] + 1.0, waits[waits.Length - 1], 1.0, 50.0, env);
                Assert.Equal(new[] { "4547.63" }, Docks());
                Assert.InRange(4547.63, waits[2] + 2.0, waits[3] - 2.0);
                Assert.Equal((105.0, 90.0), (Math.Round(env.Amount[F.StationAPid], 6), Math.Round(env.Amount[docked ? big : F.StationBPid], 6)));
                Assert.Equal((1, 0), (route.CompletedCycles, route.SkippedCycles));
                string log = string.Join("\n", lines).Replace("site=loop-world", "site=station-orbit") + "\n";
                foreach (string what in new[] { "Dock absorb row recorded", "Live station identity", "Station route reading seeded" })
                {
                    string pattern = Regex.Matches(spec, @"(?m)^  ""(.*)"",$").Cast<Match>().Select(m => m.Groups[1].Value.Replace(@"\\", @"\"))
                        .First(r => r.Contains(what));
                    pattern = pattern.Substring(pattern.IndexOf(what, StringComparison.Ordinal));
                    Assert.True(docked == Regex.IsMatch(log, pattern) || !docked && what.StartsWith("Station route", StringComparison.Ordinal), pattern + "\n" + log);
                }
            }
            finally { world.Dispose(); }
        }

        // Lines only the running game writes: a lane pins one as a lane that has flown green pins it.
        private static readonly string[] FlownLanes =
        {
            "LSD-17-route-orbital-f9-and-cold-load.toml", "IR-5-mun-route-dispatch-delivery.toml", "IR-3-route-refly-discard-merge.toml", "IR-14-route-on-off-back-to-save.toml",
            "FFL-172-docked-start-second-station-landing-loop.toml",
        };

        // A log's lines, each with its end. A pattern that looks for the line round a word tries again at every letter of it: seconds.
        private static IEnumerable<string> Lines(string log) => log.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l + "\n");

        private static string AnyNames(string s) => Regex.Replace(Regex.Replace(Regex.Replace(s, "[0-9a-f]{32}", "TREE"),
            @"label=[a-z0-9-]+", "label=L"), @"name='[^']*'", "name=N");

        // The whole log of the lane's steps.
        private string Fly(string spec, bool late, bool forgetful)
        {
            List<ReplayLaneSpecTests.Step> steps = ReplayLaneSpecTests.Steps(spec);
            if (spec.Contains("fixtures/saves/interbody-route-recorded\""))
                return FlyBetweenPlanets(steps, late);
            if (ReplayLaneSpecTests.Forged(spec) != null || spec.Contains("fixtures/saves/minmus-station-recorded\""))
                return FlyFromCreate(spec, steps, late);
            Assert.Contains("fixtures/saves/bdock-redock-transfer-recorded\"", spec);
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

        // A lane that makes its route of the one flight in its save: a recorded one, or one nobody recorded that its preset writes.
        private string FlyFromCreate(string spec, List<ReplayLaneSpecTests.Step> steps, bool late)
        {
            string preset = ReplayLaneSpecTests.Forged(spec), host = Regex.Match(spec, @"saveTemplate\s*=\s*""fixtures/saves/([^""]+)""").Groups[1].Value;
            using (var m = new ReplayLaneModel(host, null, double.NaN, preset))
            {
                Assert.Contains("count = { min = " + m.Committed.Count.ToString(IC) + ", max = " + m.Committed.Count.ToString(IC) + " }", spec);
                Assert.All(steps.Where(s => s.Args.ContainsKey("tree")), s => Assert.Equal(m.Tree.Id, s.Args["tree"]));
                RouteTrimChoice trim = null;
                if (steps.Any(s => s.Cmd == "RouteCommand" && s.Args["action"] == "create" && s.Args.TryGetValue("start", out string start) && start == "mining"))
                {
                    trim = new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } };
                    m.LoadSnapshots();
                }
                lines.Clear(); // what reading the fixture wrote
                ParsekLog.ResetRateLimitsForTesting();
                MissionLoopUnitBuilder.SuppressLogging = false;
                // Stations the lane pushes before it makes its route: the whole lane flies with them there.
                foreach (ReplayLaneSpecTests.Step push in steps.TakeWhile(x => x.Cmd != "RouteCommand").Where(x => x.Cmd == "SetVesselOrbit" && x.Args["op"] == "shift"))
                    m.World.ShiftStation(uint.Parse(push.Args["pid"], IC), m.SwitchOnUT - 5.0, RouteLaneDryFlight.Number(push, "dSma"), RouteLaneDryFlight.Number(push, "dInc"));
                // What the player sees of the route: the unit the scene draws, and where its ships are.
                LoopFlight drawn = LoopFlight.FromStore(m.World, preset ?? host);
                drawn.Mode = ParsekSettings.LandingBodyAlignmentMode;
                double boot = late ? 180.0 : 60.0;
                drawn.NowUT = m.SwitchOnUT - 5.0 + boot; // when the steps make the route: a launch before it is not the route's
                // A lane that lets time pass before its route goes on: its launches count from there.
                ReplayLaneSpecTests.Step waited = steps.TakeWhile(x => !(x.Cmd == "RouteCommand" && x.Args["action"] == "activate")).LastOrDefault(x => x.Cmd == "WarpToUT");
                if (waited != null) drawn.NowUT = double.Parse(waited.Args["ut"], IC) + boot;
                ConfigNode savedRoutes = null;
                if (preset != null && ForgedSave.IsOldRoute(preset))
                {
                    savedRoutes = m.Scenario;
                    drawn.NowUT = m.SwitchOnUT - 5.0;
                    RouteStore.LoadRoutesFrom(savedRoutes);
                    RouteLoadReconcile.CountTodaysTimingFrom(RouteStore.CommittedRoutes, drawn.NowUT);
                    drawn.Route = RouteStore.CommittedRoutes.Single();
                    drawn.Mission = RouteBackingMission.BuildMission(drawn.Route, drawn.NowUT);
                    drawn.Build();
                }
                else
                    drawn = drawn.AsRoute(trim);
                Assert.True(drawn.Refusal == null, drawn.Refusal);
                RouteStore.ResetForTesting();
                List<string> plans = lines.ToList();
                AuditResult seen = RuleAudit.Run(drawn, 2); // no lane stays for a third launch
                plans.AddRange(lines.Where(l => l.Contains("] way down after the wait: rec="))); // the player watches it
                // How a ship leaves its station is worked out, and said, once for each launch: the audit was the first to ask.
                plans.AddRange(lines.Where(l => l.Contains("] coast from the station: ")));
                var probe = new ReplayProbe(drawn);
                lines.Clear();
                lines.AddRange(plans);
                ParsekLog.ResetRateLimitsForTesting();
                Parsek.Reaim.ReaimPlaybackResolver.Shared.ResetForTesting(); // a window the audit solved says its lines no more

                var dry = new RouteLaneDryFlight(savedRoutes, m.SwitchOnUT - 5.0, lines) { Source = m.Tree, Trim = trim, World = m.World, Moments = moments, BootSeconds = boot, SceneSeconds = late ? 30.0 : 4.0 };
                dry.Env.Resource = "LiquidFuel";
                if (drawn.Ships > 1)
                    dry.Drawn = new RouteShipsLaneScene(m, lines);
                if (drawn.Ships > 1 || moments.Count > 0)
                    dry.Env.Vessels = new Logistics.RouteFillUntilFullTests.World();
                Assert.All(Regex.Matches(spec, @"\[\[fixture\.liveState\]\]\npid = (\d+)\n").Cast<Match>(),
                    p => Assert.Contains(m.FlightState.GetNodes("VESSEL"), v => v.GetValue("persistentId") == p.Groups[1].Value));
                foreach (ConfigNode v in m.FlightState.GetNodes("VESSEL"))
                {
                    uint pid = uint.Parse(v.GetValue("persistentId"), IC);
                    ConfigNode[] tanks = v.GetNodes("PART").SelectMany(p => p.GetNodes("RESOURCE")).Where(r => r.GetValue("name") == dry.Env.Resource).ToArray();
                    // What the lane's own first reading says, for a tank it fills otherwise (`fixture.liveState`).
                    ReplayLaneSpecTests.Step first = steps.FirstOrDefault(s => s.Cmd == "ReadVesselResources" && s.Args["pid"] == pid.ToString(IC));
                    double held = first != null && spec.Contains("[[fixture.liveState]]\npid = " + pid.ToString(IC) + "\n") ? double.Parse(first.Args["expect"].Split(':')[1], IC)
                        : tanks.Sum(t => double.Parse(t.GetValue("amount"), IC));
                    dry.Names[pid] = v.GetValue("name");
                    dry.Capacity[pid] = tanks.Sum(t => double.Parse(t.GetValue("maxAmount"), IC));
                    dry.Env.Stage(pid, held, dry.Capacity[pid]);
                    ConfigNode[] parts = v.GetNodes("PART");
                    if (parts.Length > 0) dry.Env.ByRootPart[uint.Parse(parts[int.Parse(v.GetValue("root"), IC)].GetValue("uid"), IC)] = pid;
                }
                List<AuditRow> docks = seen.Of(LoopEventKind.Dock).ToList();
                List<double> events = seen.Rows.Select(r => r.LiveUT).Where(ut => !double.IsNaN(ut)).ToList();
                dry.Near = ut => events.Any(e => Math.Abs(e - ut) < 60.0) ? ShipsNear(m.World, probe, m.Committed, dry.Loaded, ut) : Enumerable.Empty<string>();
                dry.Census = ut =>
                {
                    List<FlightGhostCensusRow> rows = ReplayLaneModel.RowsAt(drawn.Unit, m.Committed, ut);
                    return FlightGhostCensus.FormatLine(ut, 1f, rows, FlightGhostCensus.FormatRows(rows), false);
                };
                dry.Docked = (from, to) => docks.Where(d => d.LiveUT > from && d.LiveUT <= to
                    && RouteStore.CommittedRoutes[0].Stops.Any(x => x.Endpoint.VesselPersistentId == d.Event.StationPid && dry.Env.Pid(x.Endpoint) == dry.Loaded)
                    && drawn.Unit.StationApproachOf(d.Event.Member) != null).Select(d => RouteLaneDryFlight.DockLine(d, drawn.Unit, d.Event.StationDistance))
                    .Concat(HoldEnds(drawn.Unit, seen, dry.Loaded, from, to));
                GhostPlaybackLogic.LoopUnitSet live = null;
                dry.Frame = ut =>
                {
                    if (dry.Drawn == null && RouteStore.CommittedRoutes.Count > 0 && RouteStatusPolicy.GhostDriving(RouteStore.CommittedRoutes[0].Status))
                        live = MissionLoopUnitBuilder.ResolveLiveUnits("Flight", drawn.Units, live, ut);
                };
                var leaves = new List<string>();
                dry.Anew = ut =>
                {
                    if (drawn.Ships > 1) return; // RouteShipsLaneScene builds every ship again itself, by the changed signature
                    drawn.Route = RouteStore.CommittedRoutes.Single();
                    drawn.Mission = RouteBackingMission.BuildMission(drawn.Route, ut);
                    drawn.BuildAgain(ut);
                    Assert.True(drawn.Refusal == null, drawn.Refusal);
                    // The run under way, by the clock that flies it, is what this lane still sees.
                    drawn.SetUnit(drawn.Unit.At(ut));
                    int said = lines.Count;
                    ParsekLog.ResetRateLimitsForTesting();
                    drawn.BuildAgain(ut); // what a build says each minute is said already
                    drawn.SetUnit(drawn.Unit.At(ut));
                    StationsLeft.Forget(); // the audit before it flew on past undocks that are still to come
                    seen = RuleAudit.Run(drawn, 2);
                    // How its ships leave the stations where they are now is said once, for the last push before they do.
                    List<string> before = leaves;
                    leaves = lines.Skip(said).Where(l => l.Contains("] coast from the station: ")).ToList();
                    lines.RemoveRange(said, lines.Count - said);
                    lines.RemoveAll(before.Contains);
                    lines.AddRange(leaves);
                    docks = seen.Of(LoopEventKind.Dock).ToList();
                    events = seen.Rows.Select(r => r.LiveUT).Where(at => !double.IsNaN(at)).ToList();
                    probe = new ReplayProbe(drawn);
                    m.Show(drawn.Unit);
                };
                m.Show(drawn.Unit);
                SeamCrossingTracker census = m.NewCensus();
                dry.Crossed = ut => m.ObserveAt(census, ut).Select(c => SeamCrossingTracker.FormatCrossing(c));
                dry.Env.Install();
                if (drawn.Route.Stops.Count > 1) dry.Env.InstallEveryStop();
                dry.Fly(steps);
                stops = dry.Drawn?.Where(RouteStore.CommittedRoutes[0], 4) ?? "";
                return string.Join("\n", lines) + "\n";
            }
        }

        // The ends of the docked holds the player sees from the station they are at.
        private static IEnumerable<string> HoldEnds(GhostPlaybackLogic.LoopUnit unit, AuditResult seen, uint station, double from, double to)
        {
            for (LoopStationApproachPlan p = unit.StationApproach; p != null; p = p.Next)
                if (!p.IsStartDock && p.StationPid == station)
                    foreach (AuditRow leave in seen.Of(LoopEventKind.Undock).Where(u => u.Event.StationPid == station
                                 && Math.Abs(p.DockedHoldEndUT - u.Event.UT) < 0.5 && u.LiveUT > from && u.LiveUT <= to))
                        yield return RouteLaneDryFlight.HoldEndLine(leave, p);
        }

        private static IEnumerable<string> ShipsNear(LoopWorld world, ReplayProbe probe, List<Recording> committed, uint vessel, double ut)
        {
            if (vessel == 0u) yield break;
            string body = world.StationOrbit(vessel).bodyName;
            Vector3d station = world.StationPos(vessel, ut);
            foreach (ProbeGhost g in probe.Flight(ut).Where(g => g.Placed))
            {
                Vector3d gap = g.Pos - station;
                if (gap.magnitude <= GhostNearVesselTrace.MaxDistanceMeters
                    && GhostNearVesselTrace.TrySplit(gap, station - world.BodyPos(body, ut), world.StationVel(vessel, ut), out double radial, out double along, out double cross))
                    yield return GhostNearVesselTrace.FormatLine(committed[g.Member].RecordingId, vessel, false, ut, 1, radial, along, cross);
            }
        }

        private const uint DunaStation = 1413036399u, MunStation = 4277041026u;

        private string FlyBetweenPlanets(List<ReplayLaneSpecTests.Step> steps, bool late)
        {
            using (var m = new ReplayLaneModel("interbody-route-recorded", "3daf0cff159d413794c626137cd81002", gameSun: true))
            {
                ConfigNode held = FixtureCorpus.ScenarioNode(System.IO.Path.Combine(FixtureCorpus.HarnessSavesRoot(), "interbody-route-recorded"));
                StationLockMemo.ResetForTesting();
                var dry = new RouteLaneDryFlight(held, m.SwitchOnUT - 5.0, lines) { BootSeconds = late ? 180.0 : 7.0, SceneSeconds = late ? 30.0 : 4.0 };
                dry.Env.Resource = "LiquidFuel";
                dry.Names[DunaStation] = "Depot Station Duna I";
                dry.Names[MunStation] = "Depot";
                dry.Capacity[DunaStation] = dry.Capacity[MunStation] = 1320.0;
                ReplayLaneSpecTests.Step mun = steps.FirstOrDefault(s => s.Cmd == "ReadVesselResources" && s.Args["expect"].StartsWith("LiquidFuel:", StringComparison.Ordinal) && s.Args["pid"] == MunStation.ToString(IC));
                dry.Env.Stage(MunStation, mun == null ? 0.0 : double.Parse(mun.Args["expect"].Split(':')[1], IC), 1080.0); // the spec's own tanks
                dry.Env.Stage(DunaStation, 443.825304, 1080.0);
                dry.Near = ut => ShipsNearTheStation(m, ut);
                dry.Env.Install();
                lines.Clear(); // what reading the fixture wrote
                dry.Fly(steps);
                // The window planner's own diagnostics and the chain bases of a Mun route's 320 runs are half the log,
                // and no route pattern reads them.
                return string.Join("\n", lines.Where(l => !Regex.IsMatch(l, @"\[(?:VERBOSE|INFO)\]\[(?:Reaim|Mission|Route\] (?:Route ladder base|PartnerGate):)"))) + "\n";
            }
        }

        // The Duna route's ships within the trace's reach of its live station at an instant.
        private static IEnumerable<string> ShipsNearTheStation(ReplayLaneModel m, double ut)
        {
            Route route = RouteStore.CommittedRoutes.Single(x => x.Stops[0].Endpoint.VesselPersistentId == DunaStation);
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(RouteBackingMission.BuildMission(route, ut), RecordingStore.CommittedTrees.ToList(),
                m.Committed, 30.0, m.World.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit unit));
            var set = new GhostPlaybackLogic.LoopUnitSet(new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
            return ShipsNear(m.World, new ReplayProbe(m.World, set, m.Committed), m.Committed, DunaStation, ut).ToList();
        }

        // Late: the scene loads and the walk to the pad take far longer than on the flights measured so far.
        [Theory]
        [InlineData("LSD-20-route-orbital-rewind-to-launch.toml", false)]
        [InlineData("LSD-20-route-orbital-rewind-to-launch.toml", true)]
        [InlineData("LSD-21-route-orbital-refly-merge.toml", false)]
        [InlineData("LSD-21-route-orbital-refly-merge.toml", true)]
        [InlineData("LSD-22-route-orbital-later-runs-long-warp.toml", false)]
        [InlineData("LSD-22-route-orbital-later-runs-long-warp.toml", true)]
        [InlineData("IR-16-duna-route-two-deliveries-watched.toml", false)]
        [InlineData("IR-16-duna-route-two-deliveries-watched.toml", true)]
        [InlineData("IR-17-minmus-route-two-deliveries-watched.toml", false)]
        [InlineData("IR-17-minmus-route-two-deliveries-watched.toml", true)]
        [InlineData("IR-18-routes-every-second-window.toml", false)]
        [InlineData("IR-18-routes-every-second-window.toml", true)]
        [InlineData("FFL-1-forged-synchronous-station-route.toml", false)]
        [InlineData("FFL-1-forged-synchronous-station-route.toml", true)]
        [InlineData("FFL-2-forged-low-mun-stations-route.toml", false)]
        [InlineData("FFL-2-forged-low-mun-stations-route.toml", true)]
        [InlineData("OPM-13-zore-stations-supply-route.toml", false)]
        [InlineData("OPM-13-zore-stations-supply-route.toml", true)]
        [InlineData("FFL-57-mun-station-minmus-station-route.toml", false)]
        [InlineData("FFL-57-mun-station-minmus-station-route.toml", true)]
        [InlineData("FFL-20-forged-minmus-base-route.toml", false)]
        [InlineData("FFL-20-forged-minmus-base-route.toml", true)]
        [InlineData("MINE-22-fuel-made-on-minmus-for-its-own-station.toml", false)]
        [InlineData("MINE-22-fuel-made-on-minmus-for-its-own-station.toml", true)]
        [InlineData("FFL-108-gilly-base-eve-base-route.toml", false)]
        [InlineData("FFL-108-gilly-base-eve-base-route.toml", true)]
        [InlineData("FFL-24-forged-duna-base-route.toml", false)]
        [InlineData("FFL-24-forged-duna-base-route.toml", true)]
        [InlineData("FFL-146-route-of-1-0-6-under-way-past-ike.toml", false)]
        [InlineData("FFL-146-route-of-1-0-6-under-way-past-ike.toml", true)]
        [InlineData("FFL-149-route-of-1-0-6-two-ships-under-way.toml", false)]
        [InlineData("FFL-149-route-of-1-0-6-two-ships-under-way.toml", true)]
        [InlineData("FFL-124-duna-tilted-station-base-route.toml", false)]
        [InlineData("FFL-124-duna-tilted-station-base-route.toml", true)]
        [InlineData("FFL-34-kerbin-station-duna-station-route.toml", false)]
        [InlineData("FFL-34-kerbin-station-duna-station-route.toml", true)]
        [InlineData("FFL-183-supply-ship-under-way-when-its-station-is-pushed.toml", false)]
        [InlineData("FFL-183-supply-ship-under-way-when-its-station-is-pushed.toml", true)]
        [InlineData("FFL-204-supply-ship-when-the-station-it-left-is-pushed.toml", false)]
        [InlineData("FFL-204-supply-ship-when-the-station-it-left-is-pushed.toml", true)]
        [InlineData("FFL-206-supply-ship-to-eve-when-a-station-is-pushed.toml", false)]
        [InlineData("FFL-206-supply-ship-to-eve-when-a-station-is-pushed.toml", true)]
        [InlineData("FFL-159-start-station-moved-behind-the-ship-route.toml", false)]
        [InlineData("FFL-159-start-station-moved-behind-the-ship-route.toml", true)]
        [InlineData("FFL-38-ground-station-duna-station-route.toml", false)]
        [InlineData("FFL-38-ground-station-duna-station-route.toml", true)]
        [InlineData("FFL-92-kerbin-past-eve-duna-station-route.toml", false)]
        [InlineData("FFL-92-kerbin-past-eve-duna-station-route.toml", true)]
        [InlineData("FFL-145-kerbin-past-eve-burn-duna-station-route.toml", false)]
        [InlineData("FFL-145-kerbin-past-eve-burn-duna-station-route.toml", true)]
        [InlineData("FFL-63-forged-kerbin-station-mun-station-route.toml", false)]
        [InlineData("FFL-63-forged-kerbin-station-mun-station-route.toml", true)]
        [InlineData("FFL-64-forged-mun-station-kerbin-station-route.toml", false)]
        [InlineData("FFL-64-forged-mun-station-kerbin-station-route.toml", true)]
        [InlineData("FFL-207-home-from-a-minmus-station-after-a-climb-route.toml", false)]
        [InlineData("FFL-207-home-from-a-minmus-station-after-a-climb-route.toml", true)]
        [InlineData("FFL-65-forged-kerbin-station-then-mun-station-route.toml", false)]
        [InlineData("FFL-65-forged-kerbin-station-then-mun-station-route.toml", true)]
        [InlineData("FFL-132-duna-station-ike-station-kerbin-station-route.toml", false)]
        [InlineData("FFL-132-duna-station-ike-station-kerbin-station-route.toml", true)]
        [InlineData("FFL-179-eve-station-gilly-station-kerbin-station-route.toml", false)]
        [InlineData("FFL-179-eve-station-gilly-station-kerbin-station-route.toml", true)]
        [InlineData("FFL-141-three-stations-turned-at-the-dock-route.toml", false)]
        [InlineData("FFL-141-three-stations-turned-at-the-dock-route.toml", true)]
        [InlineData("FFL-173-two-stations-then-a-base-route.toml", false)]
        [InlineData("FFL-173-two-stations-then-a-base-route.toml", true)]
        [InlineData("FFL-187-circles-from-beside-the-station-route.toml", false)]
        [InlineData("FFL-187-circles-from-beside-the-station-route.toml", true)]
        [InlineData("FFL-174-lands-between-two-stations-route.toml", false)]
        [InlineData("FFL-174-lands-between-two-stations-route.toml", true)]
        [InlineData("FFL-175-ground-two-stations-back-route.toml", false)]
        [InlineData("FFL-175-ground-two-stations-back-route.toml", true)]
        [InlineData("FFL-189-two-mun-stations-pushed-under-way-route.toml", false)]
        [InlineData("FFL-189-two-mun-stations-pushed-under-way-route.toml", true)]
        [InlineData("FFL-164-route-to-pushed-stations.toml", false)]
        [InlineData("FFL-164-route-to-pushed-stations.toml", true)]
        [InlineData("FFL-166-route-follows-stations-farther-than-a-push.toml", false)]
        [InlineData("FFL-166-route-follows-stations-farther-than-a-push.toml", true)]
        [InlineData("FFL-61-mun-stations-tug-route.toml", false)]
        [InlineData("FFL-61-mun-stations-tug-route.toml", true)]
        [InlineData("OPM-2-tekto-stations-supply-route.toml", false)]
        [InlineData("OPM-2-tekto-stations-supply-route.toml", true)]
        [InlineData("FFL-50-jool-route-two-ships-under-way.toml", false)]
        [InlineData("FFL-50-jool-route-two-ships-under-way.toml", true)]
        [InlineData("FFL-51-jool-route-third-ship-stays-home.toml", false)]
        [InlineData("FFL-51-jool-route-third-ship-stays-home.toml", true)]
        [InlineData("FFL-52-jool-route-two-stops-five-runs.toml", false)]
        [InlineData("FFL-52-jool-route-two-stops-five-runs.toml", true)]
        [InlineData("FFL-45-laythe-station-tylo-station-route.toml", false)]
        [InlineData("FFL-45-laythe-station-tylo-station-route.toml", true)]
        [InlineData("FFL-190-docked-supply-ship-when-a-station-is-pushed.toml", false)]
        [InlineData("FFL-190-docked-supply-ship-when-a-station-is-pushed.toml", true)]
        [InlineData("OPM-3-kerbin-ground-sarnus-station-supply-route.toml", false)]
        [InlineData("OPM-3-kerbin-ground-sarnus-station-supply-route.toml", true)]
        [InlineData("OPM-4-jool-station-sarnus-station-supply-route.toml", false)]
        [InlineData("OPM-4-jool-station-sarnus-station-supply-route.toml", true)]
        [InlineData("PP-138-rescaled-mun-station-minmus-station-route.toml", false)]
        [InlineData("PP-138-rescaled-mun-station-minmus-station-route.toml", true)]
        [InlineData("PP-168-jnsq-kerbin-minmus-station-route.toml", false)]
        [InlineData("PP-168-jnsq-kerbin-minmus-station-route.toml", true)]
        public void ALaneFliesItsSteps_AndItsPatternsReadTheCodesOwnLines(string lane, bool late)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(lane);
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
                // Written over and over; the plan of a flight with several ships by the route's clock and by the scene.
                string many = new[] { "GhostNearVessel", "GhostCensus", "BLOCKED kind=WaitingForPartner", " flies ships=", " route ships=" }
                    .Concat(all.Contains(" flies ships=") || all.Contains(" route ships=") ? new[] { "MissionLoopUnit: mission=", "ground launch " } : new string[0]).FirstOrDefault(p.Contains);
                string rest = many != null ? string.Concat(Lines(all).Where(l => !l.Contains(many))) : all.Remove(from, to - from);
                if (Regex.IsMatch(rest, p)) missing.Add("also matches another line: " + p);
            }
            missing.AddRange(forbidden.Where(p => Regex.IsMatch(all, p)).Select(p => "a good run writes " + p));
            // Every delivery on the timeline that holds, made twice, must red the lane.
            int back = !steps.Any(s => s.Cmd.StartsWith("InvokeRewind", StringComparison.Ordinal)) ? 0 : all.LastIndexOf("name='" + RouteStore.CommittedRoutes[0].Name + "' status=Active completed=1 skipped=0", StringComparison.Ordinal);
            Assert.True(back >= 0);
            foreach (string fired in Lines(all.Substring(back)).Where(l => l.Contains(" FIRED full cycle ") || l.Contains(" last dock reached ")))
                if (!forbidden.Any(p => Regex.IsMatch(all + fired, p))) missing.Add("a second one passes: " + fired);
            Assert.True(missing.Count == 0, string.Join("\n", missing) + "\n" + stops + string.Join("\n", lines.Where(l => Regex.IsMatch(l,
                "MISSIONMARK|FIRED|last dock reached|dispatch fired|listhandles|expect res|ladder base|go-back|rewind|Delivery write|LaunchCheck|LoopRoute[(]multi|Loop units live| tour=|launch worked out|\\[StationApproach\\]|station approach plan|not timed past"))));
        }

        private const uint StartStation = 2710512000u, FarStation = 2710513000u;

        // A route made of a flight between two stations nobody recorded, and the steps after it is on: a UT to jump to,
        // one with a plus to wait for, or one of the moments.
        private void FlyBetweenStations(string flight, double atTheFarStation, params string[] steps)
        {
            string preset = "forged-" + flight, tree;
            int recordings;
            double onUT;
            using (var m = new ReplayLaneModel("pad-runway-pair", null, double.NaN, preset))
            {
                tree = m.Tree.Id;
                recordings = m.Committed.Count;
                onUT = m.SwitchOnUT;
            }
            string n = recordings.ToString(IC);
            string Line(string cmd, string args) => "  { cmd = \"" + cmd + "\", args = { " + args + " }, expect = \"OK\" },\n";
            Fly("injectedRecordings = \"" + preset + "\"\nsaveTemplate = \"fixtures/saves/pad-runway-pair\"\n[[fixture.liveState]]\npid = " + FarStation.ToString(IC)
                + "\nresources = { LiquidFuel = 700 }\ncount = { min = " + n + ", max = " + n + " }\n[driver]\nkind = \"seam\"\nsteps = [\n"
                + Line("LoadGame", "save = \"x\", name = \"persistent\"")
                + Line("ReadVesselResources", "pid = \"" + FarStation.ToString(IC) + "\", resources = \"LiquidFuel\", expect = \"LiquidFuel:" + atTheFarStation.ToString("R", IC) + "\", tolerance = \"0.01\"")
                + Line("RouteCommand", "action = \"create\", tree = \"" + tree + "\", name = \"Test Run\"")
                + Line("RouteCommand", "action = \"activate\", route = \"Test Run\"") + Line("WarpToUT", "ut = \"" + (onUT + 100.0).ToString("R", IC) + "\", maxRate = \"1\"")
                + string.Concat(steps.Select(s => s[0] == '+' ? Line("WarpToUT", "ut = \"" + s.Substring(1) + "\", maxRate = \"1\"")
                    : char.IsDigit(s[0]) ? Line("TimeJump", "ut = \"" + s + "\"") : Line("Do", "name = \"" + s + "\""))) + "]\n", false, false);
        }

        private string Story() => stops + string.Join("\n", lines.Where(l => Regex.IsMatch(l, "FIRED|LaunchCheck|HELD|BLOCKED|keeps the clock")));

        // The numbers of the runs that brought their cargo.
        private int[] Brought(double firstUT, double stepUT) =>
            Docks().Select(d => (int)Math.Round((double.Parse(d, IC) - firstUT) / stepUT)).ToArray();

        // catches: a ship that stayed home drawn on its way, and bringing its cargo, because its start station is elsewhere on its
        // orbit than when the launch was held and the launches are minutes away from where they were (they were matched by a minute).
        [Theory]
        [InlineData(0.0)]
        [InlineData(90.0)]
        [InlineData(-90.0)]
        public void AShipThatStayedHome_IsNotDrawnAndBringsNothing_WhereverItsStartStationIsByThen(double degrees)
        {
            var drawn = new List<double>();
            int looks = 0;
            moments["drift"] = d => d.World.DriftStation(StartStation, degrees);
            moments["room"] = d => d.Env.Hold(FarStation, 600.0);
            moments["look"] = d =>
            {
                d.Drawn.Look(d.Now, "Flight");
                drawn.AddRange(d.Drawn.LaunchesDrawn(d.Now));
                looks++;
            };
            FlyBetweenStations("kerbin-station-jool-station", 700.0, "64934717", "+64934729", "look", "drift", "+64934829", "look", "room",
                "70000000", "look", "77960000", "look", "88060000", "look", "98154000", "look", "108250000");
            Assert.True(lines.Any(l => l.Contains("LaunchCheck") && l.Contains("loopCycle=2 HELD kind=DestinationFull")), Story());
            Assert.Equal(6, looks);
            Assert.True(!drawn.Any(ut => Math.Abs(ut - 64901909.7) < 1.0e6), string.Join(" ", drawn.Select(ut => ut.ToString("F0", IC))) + "\n" + Story());
            Assert.Contains(drawn, ut => Math.Abs(ut - 74993217.1) < 5000.0);
            Assert.True(Brought(77866791.2, 10093742.0).SequenceEqual(new[] { 0, 1, 3 }), Story());
        }

        // As above for a route that has one ship: its flight is over before the next window.
        [Theory]
        [InlineData(0.0)]
        [InlineData(90.0)]
        [InlineData(-90.0)]
        public void TheOnlyShipOfARoute_ThatStayedHome_BringsNothing_WhereverItsStartStationIsByThen(double degrees)
        {
            moments["drift"] = d => d.World.DriftStation(StartStation, degrees);
            moments["room"] = d => d.Env.Hold(FarStation, 600.0);
            FlyBetweenStations("kerbin-station-duna-station", 720.0, "24780000", "drift", "+24780100", "room", "30400000", "50100000");
            Assert.True(lines.Any(l => l.Contains("LaunchCheck") && l.Contains("loopCycle=0 HELD kind=DestinationFull")), Story());
            Assert.True(Brought(30341900.0, 19642957.0).SequenceEqual(new[] { 1 }), Story());
        }

        // catches: a dock ahead read as passed, and its run as lost, while the start station is off its orbit: the loop is
        // timed without that station then, and its docks are weeks earlier.
        [Theory]
        [InlineData(false, "nothing", new[] { 0, 1 })]
        [InlineData(true, "nothing", new[] { 0, 1 })]
        [InlineData(true, "another flight is committed", new[] { 0, 1 })]
        [InlineData(false, "every second window", new[] { 0 })]
        [InlineData(true, "every second window", new[] { 0 })]
        public void ADockAhead_IsNotLost_WhileTheStartStationIsOffItsOrbitForAMoment(bool pushed, string meanwhile, int[] brought)
        {
            moments["push"] = d => { if (pushed) d.World.PushStation(StartStation, 1.05); };
            moments["meanwhile"] = d =>
            {
                if (meanwhile == "another flight is committed")
                    RecordingStore.AddCommittedInternal(new Recording { RecordingId = "another", VesselName = "Another" });
                else if (meanwhile == "every second window")
                    RouteCadence.ApplyMultiplier(RouteStore.CommittedRoutes[0], 2, d.Now);
            };
            moments["back"] = d => { if (pushed) d.World.PushStation(StartStation, 1.0 / 1.05); };
            FlyBetweenStations("kerbin-station-jool-station", 500.0, "76500000", "push", "+76500010", "meanwhile", "+76500020", "back", "+76500030", "78000000", "88060000");
            Assert.Equal(pushed, lines.Any(l => l.Contains("keeps the clock it had: origin-endpoint-station-off-orbit")));
            Assert.True(Brought(77866791.2, 10093742.0).SequenceEqual(brought), Story());
        }

        // catches: a press of "every N loops" on a running route paying its last run again, with no ship at the station
        // (todo ROUTE-INTERVAL-CHANGE-PAYS-A-RUN-AGAIN).
        [Theory]
        [InlineData("Mun", new[] { 2 })]
        [InlineData("Mun", new[] { 8 })]
        [InlineData("Mun", new[] { 2, 1 })]
        [InlineData("Duna", new[] { 2 })]
        [InlineData("Duna", new[] { 2, 1, 2, 1 })]
        public void ChangingEveryNLoopsOnARunningRoute_DeliversNothing(string where, int[] presses)
        {
            // Hours after the first dock, with a day and more to go to the next one.
            uint pid = where == "Mun" ? MunStation : DunaStation;
            double at = where == "Mun" ? 87780000.0 : 111660000.0;
            string id = where == "Mun" ? "8f644e71b1164df3bb735330127d2ee7" : "71a983a16dc04d78bc2a2b90f1d184b0";
            ReplayLaneSpecTests.Step Do(string cmd, params string[] args)
            {
                var d = new Dictionary<string, string>();
                for (int i = 0; i < args.Length; i += 2) d[args[i]] = args[i + 1];
                return new ReplayLaneSpecTests.Step { Cmd = cmd, Args = d };
            }
            ReplayLaneSpecTests.Step Warp(double ut) => Do("WarpToUT", "ut", ut.ToString("R", IC), "maxRate", "100000");
            var steps = new List<ReplayLaneSpecTests.Step>
            {
                Do("LoadGame", "name", "persistent"), Do("RouteCommand", "action", "pause", "route", "71a983a16dc04d78bc2a2b90f1d184b0"),
                Do("RouteCommand", "action", "activate", "route", id), Warp(at),
            };
            for (int i = 0; i < presses.Length; i++)
            {
                steps.Add(Do("RouteCommand", "action", "set-cadence", "route", id, "cadence", presses[i].ToString(IC)));
                steps.Add(Warp(at + 60.0 * (i + 1)));
            }
            FlyBetweenPlanets(steps, false);
            string[] docks = Docks();
            Assert.Single(docks);
            Assert.Equal(1, lines.Count(l => l.Contains("Delivery write: ") && l.Contains("resource=LiquidFuel")));
        }

        // catches: a press moving the ship that is on its way to the Mun, losing or repeating its cargo, or a next
        // launch closer than N runs. The runs from launch to dock are those of an undisturbed route.
        [Theory]
        [InlineData(new[] { 8 })]
        [InlineData(new[] { 2 })]
        [InlineData(new[] { 5, 1 })]
        [InlineData(new[] { 2, 3, 4 })]
        public void ChangingEveryNLoopsWithAShipOnItsWayToTheMun_ItDocksWhenItWasDue(int[] presses)
        {
            const string id = "8f644e71b1164df3bb735330127d2ee7";
            foreach (double beforeDock in new[] { 80000.0, 20000.0, -60.0 })
                using (var m = new ReplayLaneModel("interbody-route-recorded", "3daf0cff159d413794c626137cd81002"))
                {
                    lines.Clear();
                    RouteStore.ResetForTesting();
                    RouteEventLog.ResetForTesting();
                    RouteOrchestrator.FreezeCatchUpClockForTesting();
                    m.RouteUnit(id, m.SwitchOnUT, out Route route);
                    var env = new RouteLaneCargo { Resource = "LiquidFuel" };
                    env.Stage(MunStation, 0.0, 1.0e6);
                    env.Install();
                    route.Status = RouteStatus.Paused;
                    if (RouteStore.CommittedRoutes.Count == 0) RouteStore.AddRoute(route);
                    double onUT = m.SwitchOnUT;
                    Assert.True(RouteOrchestrator.TryActivate(route, onUT));
                    GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, onUT).Value;
                    Assert.True(unit.Launches.IsListed);
                    Assert.True(RouteLoopClock.TryGetDockInstant(unit, route.RecordedDockUT, 1, onUT, onUT + 1.0e8,
                        out double dockUT, out _, out _));
                    double launchUT = unit.Launches.LaunchUT(1), pressUT = dockUT - beforeDock;
                    Assert.True(launchUT < pressUT);
                    RouteOrchestrator.Tick(pressUT, env);
                    Assert.True(RouteLoopClock.TryGetRouteLoopState(unit, pressUT, out double drawn, out _, out _));
                    foreach (int n in presses)
                    {
                        Assert.True(RouteCadence.ApplyMultiplier(route, n, pressUT));
                        Assert.Equal(n * route.RunSeconds, route.DispatchInterval, 2);
                        GhostPlaybackLogic.LoopUnit moved = RouteOrchestrator.ResolveLoopUnit(route, pressUT).Value;
                        Assert.True(RouteLoopClock.TryGetRouteLoopState(moved, pressUT, out double still, out _, out _));
                        Assert.Equal(drawn, still, 1);
                    }
                    RouteOrchestrator.Tick(pressUT + 1.0, env);
                    RouteOrchestrator.Tick(dockUT + 5.0, env);
                    string[] docks = Docks();
                    Assert.True(docks.Length == 2, string.Join(" ", docks));
                    Assert.Equal(dockUT, double.Parse(docks[1], IC), 0);
                    double undisturbedUT = unit.Launches.LaunchUT(2);
                    double nextUT = RouteOrchestrator.ResolveLoopUnit(route, pressUT).Value.Launches.NextLaunchUT(launchUT + 10.0);
                    Assert.True(nextUT - launchUT >= presses.Last() * route.RunSeconds - 1.0
                        && nextUT - launchUT < presses.Last() * route.RunSeconds + 700000.0, (nextUT - launchUT).ToString("R", IC));
                    Assert.True(presses.Last() != 1 || Math.Abs(nextUT - undisturbedUT) < 1.0);
                    RouteOrchestrator.Tick(nextUT + (dockUT - launchUT) + 80000.0, env);
                    Assert.Equal(3, Docks().Length);
                }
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
