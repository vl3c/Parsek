using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// The numbers of the two warp catch-up lanes (plan-route-warp-catch-up.md section 6, step 5),
    /// read from the committed fixture each lane flies: the route is analyzed and built from the
    /// fixture's own recorded flight, its loop unit is the production build, and the route tick flies
    /// the runs over a tank model that starts from the lane's staged amounts. Set
    /// PARSEK_LANE_LINE_DUMP to a folder to write the lane's log lines there.
    /// </summary>
    [Collection("Sequential")]
    public class RouteWarpLaneFixtureTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> lines = new List<string>();

        public RouteWarpLaneFixtureTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            ResetAll();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
        }

        public void Dispose()
        {
            ResetAll();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetAll()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RecordingStore.ResetForTesting();
            RouteOrchestrator.DeliveryApplierForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.PickupDebitApplierForTesting = null;
            RouteOrchestrator.InventoryPickupApplierForTesting = null;
            GhostPlaybackLogic.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        // The route of the fixture's recorded flight, created Paused and activated at `activateUT`,
        // with its loop unit built again whenever a run moves the route's cursor or ladder base.
        private static Route StartRoute(F.Loaded f, double activateUT)
        {
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(analysis.IsEligible, analysis.RejectDetail);
            Route route = RouteBuilder.BuildRoute(analysis, f.Tree,
                new RouteBuilder.RouteCreationInputs { Name = "Lane", DispatchIntervalSeconds = 1.0 }, Game.Modes.SANDBOX, () => "route-lane",
                RouteStatus.Paused, allowIntervalBelowTransit: true).Route;
            Assert.NotNull(route);
            RouteStore.AddRoute(route);
            string built = null;
            var unit = default(GhostPlaybackLogic.LoopUnit);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) =>
            {
                string key = r.LoopAnchorUT.ToString("R", IC) + "|" + r.LastObservedLoopCycleIndex.ToString(IC)
                    + "|" + r.LadderBaseCycle.ToString(IC) + "|" + r.RunLengthSeconds.ToString("R", IC);
                if (built != key)
                {
                    unit = MissionLoopUnitBuilder.Build(new List<Mission> { RouteBackingMission.BuildMission(r, ut) },
                        new[] { f.Tree }, f.Committed, 30.0, f.Source).UnitsByOwner.Values.Single();
                    built = key;
                }
                return unit;
            };
            Assert.True(RouteOrchestrator.TryActivate(route, activateUT));
            return route;
        }

        private static void TickTo(double fromUT, double toUT, double step, double rate, IRouteRuntimeEnvironment env)
        {
            RouteOrchestrator.SetClockRate(rate);
            for (double ut = fromUT; ut < toUT; ut += step)
                RouteOrchestrator.Tick(ut, env);
            RouteOrchestrator.SetClockRate(1.0);
            RouteOrchestrator.Tick(toUT, env);
        }

        private static List<string> History(Route route) => RouteHistoryBuilder.Build(
            RouteEventLog.StoredRows, route.Id, "origin", "origin", i => "stop" + i, i => "stop" + i, null)
            .Select(r => r.Label).ToList();

        private void Dump(string name)
        {
            string dir = Environment.GetEnvironmentVariable("PARSEK_LANE_LINE_DUMP");
            if (!string.IsNullOrEmpty(dir))
                System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, name + ".txt"), lines);
        }

        private List<string> Docks() => lines.Where(l => l.Contains(" FIRED ") && l.Contains("runUT="))
            .Select(l => double.Parse(l.Substring(l.IndexOf("runUT=", StringComparison.Ordinal) + 6).Split(' ', ';', ')')[0], IC)
                .ToString("F2", IC)).ToList();

        // Lane IR-6b (harness/scenarios/IR-6b-route-warp-runs-folded.toml): the two-station route of
        // bdock-redock-transfer-recorded with Station A's Ore tanks full and Station B's empty.
        [Fact]
        public void LaneIr6b_WarpThenJump_FourRunsFold_TheNextRunAtNormalSpeedDoesNot()
        {
            F.Loaded f = F.Load();
            var env = new Cargo { Resource = "Ore" };
            Action stage = () =>
            {
                env.Stage(F.StationAPid, 225.0, 225.0);
                env.Stage(F.StationBPid, 0.0, 225.0);
            };
            stage();
            env.Install();
            Route route = StartRoute(f, 3960.0);
            TickTo(3961.0, 4000.0, 5.0, 1.0, env);
            int startRows = RouteEventLog.StoredRows.Count;
            var start = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(start);

            // Act 1: four runs under warp, one per tick.
            const string folded = "Activated|Runs 1 to 4: Delivered 180.0 Ore (cost 180.0 Ore)";
            TickTo(4001.0, 10600.0, 100.0, 50.0, env);
            Dump("ir6b-warp");
            Assert.Equal(new[] { "4547.63", "6504.46", "8461.28", "10418.10" }, Docks());
            Assert.DoesNotContain(lines, l => System.Text.RegularExpressions.Regex.IsMatch(l, "Route catch-up: flew [2-9] "));
            Assert.Single(lines, l => l.Contains("Run table: ") && l.Contains(" opened runs=4 "));
            Assert.Equal(folded, string.Join("|", History(route)));
            Assert.Equal(startRows + 1, RouteEventLog.StoredRows.Count);
            Assert.Equal(45.0, env.Amount[F.StationAPid], 6);
            Assert.Equal(180.0, env.Amount[F.StationBPid], 6);

            // Act 2: a save and a load give the same rows.
            List<string> before = History(route);
            var saved = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(saved);
            RouteStore.LoadRoutesFrom(saved);
            route = RouteStore.CommittedRoutes.Single();
            RouteOrchestrator.Tick(10605.0, env);
            Assert.Equal(before, History(route));
            Assert.Equal(4, route.CompletedCycles);

            // Act 3: the save from before the runs, then one jump of four laps.
            lines.Clear();
            RouteStore.LoadRoutesFrom(start);
            route = RouteStore.CommittedRoutes.Single();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            stage();
            Assert.Equal(startRows, RouteEventLog.StoredRows.Count);
            RouteOrchestrator.Tick(4002.0, env);
            RouteOrchestrator.NoteTimeJump("test", 4002.0, 4002.0 + JumpSeconds);
            RouteOrchestrator.Tick(4002.0 + JumpSeconds, env);
            RouteOrchestrator.Tick(4004.0 + JumpSeconds, env);
            Dump("ir6b-jump");
            Assert.Single(lines, l => l.Contains("Route catch-up: flew 4 window(s) for 1 route(s)")
                && l.Contains(" held=0 carried=0 "));
            Assert.Single(lines, l => l.Contains("Run table: ") && l.Contains(" opened runs=4 "));
            Assert.Equal(folded, string.Join("|", History(route)));

            // Act 4: the next run, its dock at normal speed, is an ordinary run.
            lines.Clear();
            TickTo(4005.0 + JumpSeconds, 12360.0, 100.0, 50.0, env);
            TickTo(12361.0, 12380.0, 1.0, 1.0, env);
            Dump("ir6b-next");
            Assert.Equal(new[] { "12374.93" }, Docks());
            Assert.DoesNotContain(lines, l => l.Contains("Run table: "));
            Assert.Equal(folded + "|Run 5: Sent, cost 45.0 Ore|Run 5: Delivered 45.0 Ore",
                string.Join("|", History(route)));
            Assert.Equal(0.0, env.Amount[F.StationAPid], 6);
            Assert.Equal(225.0, env.Amount[F.StationBPid], 6);
            Assert.Equal(5, route.CompletedCycles);
            Assert.Equal(0, route.SkippedCycles);
        }

        // Four of Station A's laps, the lane's jump.
        private const double JumpSeconds = 7827.29;

        // Lane RVR-22's second half (harness/scenarios/RVR-22-relay-middle-stop-ghost.toml): the
        // two-stop relay of rover-relay-c-recorded with rover B stocked for two runs and rover A empty.
        [Fact]
        public void LaneRvr22_WarpOverTwoMultiStopRuns_EachStopsCargoMovesTwice()
        {
            const uint roverB = 90564594u, roverA = 4280917262u;
            const double press = 415.0;
            F.Loaded f = F.Load("rover-relay-c-recorded", "88c012a6eed94bf09ff73397a4a31410");
            var env = new Cargo { Resource = "LiquidFuel" };
            env.Stage(roverB, 400.0, 400.0);
            env.Stage(roverA, 0.0, 400.0);
            env.Stored[roverB] = RoverBStock();
            env.FreeSlots[roverA] = 6;
            env.InstallMultiStop(roverB, roverA);
            // The game's own state: the source tree committed and Kerbin loaded, so the route
            // leaves out the docked wait at B beyond 10 s from its activation on.
            foreach (Recording rec in f.Tree.Recordings.Values)
                RecordingStore.AddCommittedInternal(rec);
            RecordingStore.CommittedTrees.Add(f.Tree);
            RouteOrchestrator.LoopUnitBodyInfoForTesting = f.Source;
            Route route = StartRoute(f, press);
            Assert.Equal(116.02, route.RunLengthSeconds, 3);
            // The lane's first warp ends in the middle of the pause at B (44.38 .. 54.38).
            TickTo(press + 1.0, press + 49.0, 1.0, 1.0, env);
            TickTo(press + 50.0, press + 255.0, 5.0, 100.0, env);
            lines.AddRange(History(route));
            Dump("rvr22");

            Assert.Equal(2, route.Stops.Count);
            Assert.Equal(new[] { "44.38", "116.02", "160.40", "232.04" },
                RouteEventLog.StoredRows.Where(r => r.Type == RouteEventType.RouteCargoPickedUp
                    || r.Type == RouteEventType.RouteCargoDelivered)
                    .Select(r => (r.HistoryUT - press).ToString("F2", IC)));
            // Two runs keep their own rows: sent, picked up at B, delivered at A.
            Assert.Equal(1 + 2 * 3, History(route).Count);
            Assert.Equal(3, History(route).Count(l => l.StartsWith("Run 2: ", StringComparison.Ordinal)));
            Assert.Equal(91.2, env.Amount[roverB], 6);
            Assert.Equal(400.0, env.Amount[roverA], 6);
            Assert.Equal(0, env.FreeSlots[roverA]);
            Assert.Equal(2, route.CompletedCycles);
            Assert.Equal(0, route.SkippedCycles);
            Assert.DoesNotContain(lines, l => l.Contains("Run table: "));
        }

        // Rover B's stored parts as the lane stages them: the save's own, and the three clones its
        // `fill = { part = "evaChute,DeployedCentralStation", slots = 3 }` adds.
        private static List<InventoryPayloadItem> RoverBStock()
        {
            ConfigNode save = FixtureCorpus.LoadTextNode(System.IO.Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), "rover-relay-c-recorded", "persistent.sfs"));
            ConfigNode game = save.GetNode("GAME") ?? save;
            ConfigNode b = game.GetNode("FLIGHTSTATE").GetNodes("VESSEL")
                .Single(v => v.GetValue("persistentId") == "90564594");
            List<InventoryPayloadItem> stock = VesselSnapshotOps.ExtractInventoryPayloadItems(b);
            stock.Single(i => i.PartName == "evaChute").Quantity += 2;
            stock.Single(i => i.PartName == "DeployedCentralStation").Quantity += 1;
            return stock;
        }

        // The endpoints' cargo by vessel pid, moved by the production planners.
        private sealed class Cargo : IRouteRuntimeEnvironment
        {
            internal string Resource;
            internal readonly Dictionary<uint, double> Amount = new Dictionary<uint, double>();
            internal readonly Dictionary<uint, List<InventoryPayloadItem>> Stored =
                new Dictionary<uint, List<InventoryPayloadItem>>();
            internal readonly Dictionary<uint, int> FreeSlots = new Dictionary<uint, int>();
            private readonly Dictionary<uint, double> capacity = new Dictionary<uint, double>();
            private uint[] stopPids;

            internal void Stage(uint pid, double amount, double max)
            {
                Amount[pid] = amount;
                capacity[pid] = max;
            }

            internal void Install()
            {
                RouteOrchestrator.OriginDebitApplierForTesting = (route, ut, e, due) =>
                    new RouteOrchestrator.OriginDebitOutcome
                    {
                        ActualDebited = Take(route.Origin.VesselPersistentId, route.CostManifest),
                        OriginVesselPid = route.Origin.VesselPersistentId,
                    };
                RouteOrchestrator.DeliveryApplierForTesting = (route, ut, e) => Deliver(
                    route.Stops[0].Endpoint.VesselPersistentId, route, ut,
                    "cycle-" + (route.CompletedCycles + route.SkippedCycles).ToString(IC), 0, true);
            }

            // The relay's own endpoints name the pids the rovers had when the recording was made,
            // which the game resolves by root part and place; the model is told the live rovers.
            internal void InstallMultiStop(uint pickup, uint delivery)
            {
                stopPids = new[] { pickup, delivery };
                RouteOrchestrator.PickupDebitApplierForTesting = (endpoint, manifest, e) =>
                    new RouteOrchestrator.OriginDebitOutcome
                    {
                        ActualDebited = Take(pickup, manifest),
                        OriginVesselPid = pickup,
                    };
                RouteOrchestrator.InventoryPickupApplierForTesting = (endpoint, manifest, e) =>
                {
                    List<InventoryPayloadItem> stock = Stored[pickup];
                    Assert.True(RouteOriginCargoCheck.HasRequiredInventory(manifest,
                        hash => stock.Where(i => i.IdentityHash == hash).Sum(i => i.Quantity),
                        out string lacking, out int shortBy), lacking + " short " + shortBy.ToString(IC));
                    foreach (InventoryPayloadItem item in manifest)
                        stock.First(i => i.IdentityHash == item.IdentityHash).Quantity -= item.Quantity;
                    return new RouteOrchestrator.InventoryPickupOutcome
                    {
                        ActualPickedUp = manifest, EndpointVesselPid = pickup,
                    };
                };
                RouteOrchestrator.DeliveryRowEmitterForTesting = (route, ut, e, cycleId, stop, completes) =>
                    Deliver(delivery, route, ut, cycleId, stop, false);
            }

            private Dictionary<string, double> Take(uint pid, Dictionary<string, double> manifest)
            {
                Assert.Equal(Resource, Assert.Single(manifest.Keys));
                Amount[pid] -= manifest[Resource];
                Assert.True(Amount[pid] >= 0.0);
                return new Dictionary<string, double>(manifest);
            }

            private void Deliver(uint pid, Route route, double ut, string cycleId, int stop, bool completes)
            {
                DeliveryPlan plan = RouteDeliveryPlanner.PrepareDelivery(route, stop, new TankProbe(this, pid), null);
                Assert.False(plan.IsPartial);
                double written = 0.0;
                int units = 0;
                var unitsOfPart = new Dictionary<string, int>();
                RouteOrchestrator.ApplyDeliveryFromPlan(route, plan, new RouteOrchestrator.ApplyDeliveryContext
                {
                    CycleId = cycleId, CurrentUT = ut, StopIndex = stop, BumpCompletedCycle = completes,
                    ResourceWriter = (name, amount) => { written = amount; Amount[pid] += amount; },
                    ResourceActualReader = name => written,
                    InventoryWriter = (item, slot, count) =>
                    {
                        units += count;
                        unitsOfPart.TryGetValue(item.IdentityHash, out int already);
                        unitsOfPart[item.IdentityHash] = already + count;
                        FreeSlots[pid]--;
                    },
                    InventoryActualCountReader = () => units,
                    InventoryActualReader = hash => unitsOfPart.TryGetValue(hash, out int stored) ? stored : 0,
                    EventEmitter = RouteEventLog.Add,
                });
            }

            private IDeliveryCapacityProbe Probe(Route route, int stop) =>
                new TankProbe(this, stopPids != null ? stopPids[stop] : route.Stops[stop].Endpoint.VesselPersistentId);

            private double Free(uint pid, string name) => name == Resource ? capacity[pid] - Amount[pid] : 0.0;

            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason)
            {
                vessel = null;
                reason = "";
                return true;
            }
            public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall) =>
                RouteOriginCargoCheck.HasRequired(route.CostManifest,
                    r => r == Resource ? Amount[route.Origin.VesselPersistentId] : 0.0, out lackingResource, out shortfall);
            public bool DestinationHasCapacity(Route route, out string fullResource) =>
                RouteDestinationCapacityCheck.HasRoom(route, i => Probe(route, i), out fullResource, out _);
            public bool RouteHasValidSourcesInErs(Route route) => true;

            private sealed class TankProbe : IDeliveryCapacityProbe
            {
                private readonly Cargo cargo;
                private readonly uint pid;
                private int slotsPlanned;
                internal TankProbe(Cargo cargo, uint pid) { this.cargo = cargo; this.pid = pid; }
                public double ProbeResourceFreeCapacity(string name) => cargo.Free(pid, name);
                public InventorySlotAddress ProbeFirstEmptyInventorySlot() =>
                    cargo.FreeSlots.TryGetValue(pid, out int free) && (free -= slotsPlanned) > 0
                        ? new InventorySlotAddress(0, 0, free) : InventorySlotAddress.None;
                public void ConsumeInventorySlot(InventorySlotAddress address) { slotsPlanned++; }
                public int ProbeInventoryStackableQuantity(InventoryPayloadItem item) => 1;
                public int ProbeInventoryUnitsThatFit(InventoryPayloadItem item, int requestedUnits) => requestedUnits;
                public void ConsumeInventoryCapacity(InventoryPayloadItem item, int units) { }
            }
        }
    }
}
