using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// What the harness lanes that deliver stored parts expect of each run, planned over their
    /// fixtures: the recorded cargo of the flown route, and the parts the station of the save holds.
    /// Every kit stack here takes four, so a kit goes on the station's stack before it takes a space.
    /// </summary>
    [Collection("Sequential")]
    public class RouteCargoLaneFixtureTests : IDisposable
    {
        private const string LF = "LiquidFuel";
        private const string Chute = "evaChute", Kit = "evaScienceKit", Central = "DeployedCentralStation";
        private const string RoverRoute = "rover-route-recorded", RelayC = "rover-relay-c-recorded",
            PartsOnly = "rover-relay-c-parts-only";

        public RouteCargoLaneFixtureTests()
        {
            ParsekLog.SuppressLogging = true;
            ResourceTransferability.ResetForTesting();
        }

        public void Dispose()
        {
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        /// <summary>The station of a save: two containers of three slots, and a tank of 400.</summary>
        private sealed class Station
        {
            private readonly List<(InventorySlotAddress At, string Part, int Units, int Stack, string Kind)> held =
                new List<(InventorySlotAddress, string, int, int, string)>();
            internal double Fuel;

            internal Station(string fixture, uint pid, double fuel, bool clear, string fill)
            {
                Fuel = fuel;
                ConfigNode root = ConfigNode.Load(Path.GetFullPath(Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                    "harness", "fixtures", "saves", fixture, "persistent.sfs")));
                ConfigNode vessel = (root.GetNode("GAME") ?? root).GetNode("FLIGHTSTATE").GetNodes("VESSEL")
                    .Single(v => v.GetValue("persistentId") == pid.ToString(CultureInfo.InvariantCulture));
                int container = 0;
                foreach (ConfigNode module in vessel.GetNodes("PART").SelectMany(p => p.GetNodes("MODULE"))
                    .Where(m => m.GetValue("name") == "ModuleInventoryPart"))
                {
                    ConfigNode[] stored = module.GetNode("STOREDPARTS")?.GetNodes("STOREDPART") ?? new ConfigNode[0];
                    for (int slot = 0; slot < 3; slot++)
                    {
                        ConfigNode sp = stored.FirstOrDefault(s => s.GetValue("slotIndex") == slot.ToString());
                        var at = new InventorySlotAddress(0, container, slot);
                        if (sp != null && !clear)
                            held.Add((at, sp.GetValue("partName"), int.Parse(sp.GetValue("quantity")),
                                int.Parse(sp.GetValue("stackCapacity")), VesselSnapshotOps.ComputeInventoryPayloadKindKey(sp)));
                        else if (fill != null)
                            held.Add((at, fill, 1, 1, fill));
                    }
                    container++;
                }
                Assert.Equal(2, container);
            }

            internal Probe Read() => new Probe(this);

            internal void Write(DeliveryPlan plan)
            {
                foreach (ResourceDeliveryLine line in plan.Resources)
                    Fuel += line.Available;
                foreach (InventoryDeliveryLine line in plan.Inventory.Where(l => l.AssignedSlot.IsValid))
                {
                    int i = held.FindIndex(h => h.At.Equals(line.AssignedSlot));
                    Assert.Equal(line.TopUp, i >= 0);
                    var was = line.TopUp ? held[i] : (line.AssignedSlot, line.Item.PartName, 0,
                        int.Parse(line.Item.StoredPartSnapshot.GetValue("stackCapacity")), line.Item.IdentityHash);
                    was.Item3 += line.Units;
                    if (line.TopUp)
                        held[i] = was;
                    else
                        held.Add(was);
                }
            }

            internal sealed class Probe : StoredPartsProbe, IDeliveryCapacityProbe
            {
                private readonly Station station;
                private readonly HashSet<InventorySlotAddress> taken = new HashSet<InventorySlotAddress>();

                internal Probe(Station station)
                {
                    this.station = station;
                    foreach (var h in station.held)
                    {
                        taken.Add(h.At);
                        Stored.Add(h.At, h.Part, h.Units, h.Stack, () => h.Kind);
                    }
                }

                public double ProbeResourceFreeCapacity(string name) => 400.0 - station.Fuel;

                public InventorySlotAddress ProbeFirstEmptyInventorySlot()
                {
                    for (int i = 0; i < 6; i++)
                        if (!taken.Contains(new InventorySlotAddress(0, i / 3, i % 3)))
                            return new InventorySlotAddress(0, i / 3, i % 3);
                    return InventorySlotAddress.None;
                }

                protected override void OnSlotTaken(InventorySlotAddress address) => Assert.True(taken.Add(address));
                public int ProbeInventoryStackableQuantity(InventoryPayloadItem item) => 1;
                public int ProbeInventoryUnitsThatFit(InventoryPayloadItem item, int units) => units;
                public void ConsumeInventoryCapacity(InventoryPayloadItem item, int units) { }
            }
        }

        private static Route RouteOf(string fixture)
        {
            string treeId = fixture == RoverRoute
                ? "73e50f1e3aa24c299919016cd9e92269" : "88c012a6eed94bf09ff73397a4a31410";
            RecordingTree tree = StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1).Single(t => t.Id == treeId);
            RouteAnalysisResult flown = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(flown.IsEligible, flown.Status.ToString());
            return RouteBuilder.BuildRoute(flown, tree, RouteTrimTests.Inputs(1000.0), Game.Modes.SANDBOX,
                idFactory: () => "route-lane", initialStatus: RouteStatus.Paused, allowIntervalBelowTransit: true).Route;
        }

        /// <summary>One run: "held: token", or what lands as "fuel; units part, ...", then "short" with
        /// the units that found no room and "number" with the parts held back by it.</summary>
        private static string Fly(Route route, Station station)
        {
            int stop = route.Stops.Count - 1;
            Station.Probe look = station.Read();
            if (!RouteDestinationCapacityCheck.HasRoom(route, k => k == stop ? look : null, out string token, out _))
                return "held: " + token;
            DeliveryPlan plan = RouteDeliveryPlanner.PrepareDelivery(route, stop, station.Read());
            string fuel = plan.Resources.Sum(r => r.Available).ToString("F1", CultureInfo.InvariantCulture);
            string stored = string.Join(", ", plan.Inventory.Where(l => l.AssignedSlot.IsValid)
                .Select(l => l.Units + (l.TopUp ? "+" : " ") + l.Item.PartName));
            string noRoom = string.Join(", ", plan.Inventory.Where(l => !l.AssignedSlot.IsValid)
                .Select(l => l.Units + " " + l.Item.PartName));
            string number = string.Join(", ", plan.HeldBack.Select(h => h.Amount.ToString("0.#", CultureInfo.InvariantCulture) + (h.LeftOut ? "x " : " ") + h.Name));
            station.Write(plan);
            return fuel + "; " + stored + (noRoom.Length > 0 ? " short " + noRoom : "")
                + (number.Length > 0 ? " number " + number : "");
        }

        private static void Set(Route route, string item, int spaces)
        {
            if (spaces == 0)
                Assert.True(RouteCargoConfig.SetDelivers(route, route.Stops.Count - 1, item, item != LF, false));
            else
                Assert.True(RouteCargoConfig.SetSpaces(route, route.Stops.Count - 1, item, spaces));
        }

        /// <summary>What a pickup stop is asked for: "154.4 LiquidFuel, 1 evaScienceKit".</summary>
        private static string Asked(Route route, Station station)
        {
            int last = route.Stops.Count - 1;
            RouteRunCargo cargo = RouteRunCargo.NewRun(route);
            Station.Probe look = station.Read();
            RouteCargoAmounts asked = cargo.Forecast(0,
                RouteRunRoom.Read(route, cargo, 0, k => k == last ? look : null)).PickupAt(0);
            return string.Join(", ", asked.Resources.Select(r => r.Value.ToString("F1", CultureInfo.InvariantCulture)
                + " " + r.Key).Concat(asked.Parts.Select(p => p.Quantity + " " + p.PartName)));
        }

        // Lane by lane, one string per run. "keep" is the station as the save has it: one evaChute,
        // one DeployedCentralStation, two of four evaScienceKits on a stack, three free slots.
        [Theory]
        // IR-1, IR-2, IR-13, IR-14, IR-19 and H58 / H59 / H79: the route as created.
        [InlineData(RoverRoute, 297.6, false, null, 1, "", new[] {
            "97.6; 1+evaScienceKit number 1 evaChute, 1 DeployedCentralStation",
            "4.8; 1+evaScienceKit number 1 evaChute, 1 DeployedCentralStation",
            "held: LiquidFuel" })]
        // RVR-2: two numbers raised, the slots run out.
        [InlineData(RoverRoute, 297.6, false, null, 9, "", new[] {
            "97.6; 1 evaChute, 1+evaScienceKit, 1 DeployedCentralStation",
            "4.8; 1 evaChute, 1+evaScienceKit short 1 DeployedCentralStation",
            "held: LiquidFuel" })]
        // RVR-16: the same with a full tank.
        [InlineData(RoverRoute, 400.0, false, null, 9, "", new[] {
            "0.0; 1 evaChute, 1+evaScienceKit, 1 DeployedCentralStation",
            "0.0; 1 evaChute, 1+evaScienceKit short 1 DeployedCentralStation",
            "held: LiquidFuel" })]
        // RVR-18, IR-3, V27M: empty containers.
        [InlineData(RoverRoute, 297.6, true, null, 1, "", new[] {
            "97.6; 1 evaChute, 1 evaScienceKit, 1 DeployedCentralStation",
            "4.8; 1+evaScienceKit number 1 evaChute, 1 DeployedCentralStation" })]
        // IR-6, IR-6T: a low tank.
        [InlineData(RoverRoute, 200.0, false, null, 1, "", new[] {
            "97.6; 1+evaScienceKit number 1 evaChute, 1 DeployedCentralStation",
            "97.6; 1+evaScienceKit number 1 evaChute, 1 DeployedCentralStation",
            "4.8;  number 1 evaChute, 1 evaScienceKit, 1 DeployedCentralStation",
            "held: LiquidFuel" })]
        // The relay as created (RVR-10, RVR-11, RVR-12, GUI-21 and the lanes that read no part).
        [InlineData(RelayC, 200.0, false, null, 1, "154.4 LiquidFuel, 1 evaScienceKit", new[] {
            "200.0; 2+evaScienceKit number 1 evaChute, 1 DeployedCentralStation",
            "held: LiquidFuel" })]
        // RVR-7, RVR-9, H74; RVR-8, RVR-14, H75 and GUI-20 with other tanks: empty containers.
        [InlineData(RelayC, 200.0, true, null, 1,
            "154.4 LiquidFuel, 1 evaChute, 1 evaScienceKit, 1 DeployedCentralStation", new[] {
            "200.0; 1 evaChute, 2 evaScienceKit, 1 DeployedCentralStation" })]
        // RVR-13, GUI-22: a full tank and six slots of evaChute.
        [InlineData(RelayC, 400.0, true, Chute, 1, "", new[] { "held: LiquidFuel" })]
        // RVR-20: the same slots, an empty tank.
        [InlineData(RelayC, 0.0, true, Chute, 1, "154.4 LiquidFuel", new[] {
            "200.0;  short 2 evaScienceKit, 1 DeployedCentralStation number 1 evaChute" })]
        // RVR-33: a route that records no resource.
        [InlineData(PartsOnly, 200.0, false, null, 2,
            "1 evaChute, 1 evaScienceKit, 1 DeployedCentralStation", new[] {
            "0.0; 1 evaChute, 2+evaScienceKit, 1 DeployedCentralStation",
            "held: part-number:evaChute" })]
        public void ALanesRuns_LandWhatItsSpecPins(string fixture, double fuel, bool clear, string fill,
            int numbers, string asked, string[] runs)
        {
            Route route = RouteOf(fixture);
            if (numbers > 1)
            {
                Set(route, Chute, numbers);
                Set(route, Central, numbers);
            }
            var station = new Station(fixture, fixture == RoverRoute ? 2123618197u : 4280917262u, fuel, clear, fill);

            if (fixture != RoverRoute)
                Assert.Equal(asked, Asked(route, station));
            Assert.Equal(runs, runs.Select(_ => Fly(route, station)).ToArray());
        }

        [Fact]
        public void Rvr35_SettingsChangedBetweenRuns()
        {
            Route route = RouteOf(RoverRoute);
            var station = new Station(RoverRoute, 2123618197u, 297.6, true, null);
            Assert.Equal("97.6; 1 evaChute, 1 evaScienceKit, 1 DeployedCentralStation", Fly(route, station));

            Set(route, LF, 0);
            Set(route, Kit, 0);
            Assert.Equal("held: part-number:evaChute", Fly(route, station));

            Set(route, Chute, 2);
            Assert.True(RouteCargoConfig.SetDelivers(route, 0, Kit, true, true));
            Assert.Equal("0.0; 1 evaChute, 1+evaScienceKit number 97.6x LiquidFuel, 1 DeployedCentralStation",
                Fly(route, station));

            Set(route, Chute, 0);
            Set(route, Kit, 0);
            Set(route, Central, 0);
            Assert.Equal("held: cargo-left-out", Fly(route, station));
            Assert.Equal("0:LiquidFuel=off,0:DeployedCentralStation=off,0:evaChute=off,0:evaScienceKit=off,0:evaChute=2",
                RouteCargoConfig.Describe(route));
            Assert.Equal(395.2, station.Fuel, 6);
        }
    }
}
