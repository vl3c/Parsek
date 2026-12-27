using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The cargo settings of a route (owner rulings 2026-12-27: "a cargo configurator for the supply
    /// route where we can select what we leave out of delivery" and "a route should start with a part
    /// type occupying only one inventory slot"): what a run stores, what the ship is forecast to
    /// bring and pay, what is saved, and what the unloaded destination ends up holding.
    /// </summary>
    [Collection("Sequential")]
    public class RouteCargoSettingsTests : IDisposable
    {
        private const string LF = "LiquidFuel";
        private const string Ox = "Oxidizer";
        private const string Kit = "evaRepairKit";
        private const string Chute = "evaChute";

        private readonly List<string> logLines = new List<string>();

        public RouteCargoSettingsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------
        // Fixtures
        // ------------------------------------------------------------------

        /// <summary>A station with <c>Empty</c> free slots, one container.</summary>
        private sealed class Station : StoredPartsProbe, IDeliveryCapacityProbe
        {
            private readonly Queue<InventorySlotAddress> empty = new Queue<InventorySlotAddress>();
            internal readonly Dictionary<string, double> Tanks = new Dictionary<string, double>();
            internal readonly Dictionary<string, int> StackOf = new Dictionary<string, int>();
            /// <summary>Units more the containers' volume takes.</summary>
            internal int VolumeLeft = int.MaxValue;

            internal Station(int emptySlots)
            {
                for (int i = 0; i < emptySlots; i++)
                    empty.Enqueue(At(100 + i));
            }

            internal int EmptySlots => empty.Count;

            public double ProbeResourceFreeCapacity(string name) =>
                name != null && Tanks.TryGetValue(name, out double free) ? free : 0.0;

            public InventorySlotAddress ProbeFirstEmptyInventorySlot() =>
                empty.Count == 0 ? InventorySlotAddress.None : empty.Peek();

            protected override void OnSlotTaken(InventorySlotAddress address) => Assert.Equal(address, empty.Dequeue());

            public int ProbeInventoryStackableQuantity(InventoryPayloadItem item) =>
                StackOf.TryGetValue(item.PartName, out int stack) ? stack : 1;

            public int ProbeInventoryUnitsThatFit(InventoryPayloadItem item, int units) => Math.Min(units, VolumeLeft);

            public void ConsumeInventoryCapacity(InventoryPayloadItem item, int units)
            {
                if (VolumeLeft != int.MaxValue)
                    VolumeLeft -= units;
            }
        }

        private static InventorySlotAddress At(int slot) => new InventorySlotAddress(0, 0, slot);

        private static InventoryPayloadItem Part(string name, int quantity = 1, string kind = null) =>
            new InventoryPayloadItem { PartName = name, IdentityHash = kind ?? name, Quantity = quantity };

        private static RouteStop Drop(params InventoryPayloadItem[] parts) =>
            new RouteStop { InventoryDeliveryManifest = parts.ToList() };

        private static Route RouteOf(params RouteStop[] stops) => new Route { Id = "route-cargo", Stops = stops.ToList() };

        private static DeliveryPlan Plan(RouteStop stop, Station station) =>
            RouteDeliveryPlanner.PrepareDelivery(RouteOf(stop), 0, station);

        private static string[] Stored(DeliveryPlan plan) =>
            plan.Inventory.Where(l => l.AssignedSlot.IsValid)
                .Select(l => l.Units + "x" + l.Item.IdentityHash + (l.TopUp ? " on " : " in ") + l.AssignedSlot.SlotIndex)
                .ToArray();

        private static string[] Held(DeliveryPlan plan) =>
            plan.HeldBack.Select(h => (h.LeftOut ? "out " : "number ") + h.Amount + "x" + h.Name).ToArray();

        // ------------------------------------------------------------------
        // The number of spaces
        // ------------------------------------------------------------------

        // catches: every run filling new slots until the station is full (the reported problem), the
        // slots a part holds already not counting, or a number raised by the player not used.
        [Theory]
        [InlineData(0, 1, 1)]
        [InlineData(1, 1, 0)]
        [InlineData(2, 1, 0)]
        [InlineData(0, 3, 2)]
        [InlineData(1, 3, 2)]
        [InlineData(2, 3, 1)]
        [InlineData(4, 3, 0)]
        public void ARunStoresAPartUpToItsNumber(int alreadyThere, int spaces, int storedNow)
        {
            RouteStop stop = Drop(Part(Kit, 2));
            RouteCargoSettings.SetSpaces(stop, Kit, spaces);
            var station = new Station(10);
            for (int i = 0; i < alreadyThere; i++)
                station.Store(At(i), Part(Kit));

            DeliveryPlan plan = Plan(stop, station);

            Assert.Equal(storedNow, Stored(plan).Length);
            Assert.Equal(storedNow == 0, plan.IsZero);
            // What the number keeps out is no partial delivery.
            Assert.False(plan.IsPartial);
            Assert.Equal(2 - storedNow, plan.HeldBack.Sum(h => h.Amount));
            Assert.Equal(alreadyThere + storedNow, station.CountInventorySlotsHolding(Kit));
        }

        // catches: each variant of a part getting its own number, or the variant a station holds
        // already not counting for the other.
        [Theory]
        [InlineData(1, 1)]
        [InlineData(2, 2)]
        public void TheVariantsOfAPartShareOneNumber(int spaces, int stored)
        {
            RouteStop stop = Drop(Part(Kit, 1, "kit-white"), Part(Kit, 1, "kit-orange"));
            RouteCargoSettings.SetSpaces(stop, Kit, spaces);

            Assert.Equal(stored, Stored(Plan(stop, new Station(5))).Length);

            var holdsAnother = new Station(5);
            holdsAnother.Store(At(0), Part(Kit, 1, "kit-grey"));
            Assert.Equal(stored - 1, Stored(Plan(stop, holdsAnother)).Length);
        }

        // catches: a part at its number using the room the next part needs.
        [Fact]
        public void APartAtItsNumber_LeavesTheSlotToTheNextPart()
        {
            RouteStop stop = Drop(Part(Kit, 3), Part(Chute, 1));
            var station = new Station(1);
            station.Store(At(0), Part(Kit));

            DeliveryPlan plan = Plan(stop, station);

            Assert.Equal(new[] { "1xevaChute in 100" }, Stored(plan));
            Assert.Equal(new[] { "number 3xevaRepairKit" }, Held(plan));
            Assert.False(plan.IsPartial);
        }

        // catches: two parts and one slot, where the one that finds no slot is told as held back by its
        // number instead of short of room.
        [Fact]
        public void TwoPartsOneSlot_TheSecondIsShortOfRoom()
        {
            DeliveryPlan plan = Plan(Drop(Part(Kit), Part(Chute)), new Station(1));

            Assert.Equal(new[] { "1xevaRepairKit in 100" }, Stored(plan));
            Assert.True(plan.IsPartial);
            Assert.Empty(plan.HeldBack);
        }

        // catches: the units over the number reported with those that found no slot. 5 kits, number 3,
        // 1 free slot: 2 are short of room, 2 are over the number.
        [Fact]
        public void ShortOfRoomAndOverTheNumber_AreToldApart()
        {
            RouteStop stop = Drop(Part(Kit, 5));
            RouteCargoSettings.SetSpaces(stop, Kit, 3);

            DeliveryPlan plan = Plan(stop, new Station(1));

            Assert.Equal(new[] { "1xevaRepairKit in 100" }, Stored(plan));
            Assert.True(plan.IsPartial);
            Assert.Equal(new[] { "number 2xevaRepairKit" }, Held(plan));
        }

        // ------------------------------------------------------------------
        // Stacks
        // ------------------------------------------------------------------

        // catches: a stack with room not filled up first, a top-up refused at the number, or units
        // that do not fit on the stack taking a space past the number.
        [Theory]
        [InlineData(1, 3, "1xevaRepairKit on 0|", 2)]
        [InlineData(2, 3, "1xevaRepairKit on 0|2xevaRepairKit in 100|", 0)]
        [InlineData(1, 1, "1xevaRepairKit on 0|", 0)]
        [InlineData(2, 8, "1xevaRepairKit on 0|4xevaRepairKit in 100|", 3)]
        public void AStackIsFilledUpBeforeANewSpaceIsUsed(int spaces, int units, string stored, int overTheNumber)
        {
            RouteStop stop = Drop(Part(Kit, units));
            RouteCargoSettings.SetSpaces(stop, Kit, spaces);
            var station = new Station(5) { StackOf = { [Kit] = 4 } };
            station.Store(At(0), Part(Kit), units: 3, stackCapacity: 4);

            DeliveryPlan plan = Plan(stop, station);

            Assert.Equal(stored, string.Concat(Stored(plan).Select(s => s + "|")));
            Assert.Equal(overTheNumber, plan.HeldBack.Sum(h => h.Amount));
            Assert.False(plan.IsPartial);
        }

        // catches: another variant's stack, or a part that does not stack, topped up.
        [Fact]
        public void OnlyAStackOfTheSameKindTakesMore()
        {
            RouteStop stop = Drop(Part(Kit, 1, "kit-orange"));
            RouteCargoSettings.SetSpaces(stop, Kit, 9);
            var station = new Station(5) { StackOf = { [Kit] = 4 } };
            station.Store(At(0), Part(Kit, 1, "kit-white"), units: 1, stackCapacity: 4);
            station.Store(At(1), Part(Kit, 1, "kit-orange"), units: 4, stackCapacity: 4);

            Assert.Equal(new[] { "1xkit-orange in 100" }, Stored(Plan(stop, station)));
        }

        // catches: a top-up skipping the volume and mass check, or not using up what it takes.
        [Fact]
        public void ATopUpNeedsVolumeToo()
        {
            RouteStop stop = Drop(Part(Kit, 3));
            var station = new Station(5) { StackOf = { [Kit] = 4 }, VolumeLeft = 2 };
            station.Store(At(0), Part(Kit), units: 1, stackCapacity: 4);

            DeliveryPlan plan = Plan(stop, station);

            Assert.Equal(new[] { "2xevaRepairKit on 0" }, Stored(plan));
            Assert.Equal(0, station.VolumeLeft);
            Assert.True(plan.IsPartial);
        }

        // ------------------------------------------------------------------
        // Left out
        // ------------------------------------------------------------------

        // catches: cargo left out still delivered, told as a partial delivery, or its slot kept from
        // other parts.
        [Fact]
        public void WhatIsLeftOut_IsNotDeliveredAndNotShort()
        {
            RouteStop stop = Drop(Part(Kit), Part(Chute));
            stop.DeliveryManifest = new Dictionary<string, double> { { LF, 100.0 }, { Ox, 50.0 } };
            RouteCargoSettings.SetDelivers(stop, Ox, isPart: false, deliver: false);
            RouteCargoSettings.SetDelivers(stop, Kit, isPart: true, deliver: false);
            var station = new Station(1) { Tanks = { [LF] = 500.0, [Ox] = 0.0 } };

            DeliveryPlan plan = Plan(stop, station);

            Assert.Equal(LF, Assert.Single(plan.Resources).Name);
            Assert.Equal(new[] { "1xevaChute in 100" }, Stored(plan));
            Assert.False(plan.IsPartial);
            Assert.Equal(new[] { "out 50xOxidizer", "out 1xevaRepairKit" }, Held(plan));
        }

        // catches: a ship sent when everything is left out, or the hold blaming a full station or the
        // item left out, for a tank, a part and a part at its number.
        [Fact]
        public void TheHoldNamesTheTrueReason()
        {
            RouteStop stop = Drop(Part(Kit));
            stop.DeliveryManifest = new Dictionary<string, double> { { LF, 100.0 } };
            Route route = RouteOf(stop);
            string Token(Station station) =>
                RouteDestinationCapacityCheck.HasRoom(route, _ => station, out string token, out int at)
                    ? "goes" : token + "@" + at;
            Station HasKit(int emptySlots)
            {
                var station = new Station(emptySlots);
                station.Store(At(0), Part(Kit));
                return station;
            }

            Assert.Equal("goes", Token(new Station(3)));
            Assert.Equal("LiquidFuel@0", Token(HasKit(3)));

            RouteCargoSettings.SetDelivers(stop, LF, isPart: false, deliver: false);
            Assert.Equal("part-number:evaRepairKit@0", Token(HasKit(3)));
            Assert.Equal("stored-part:evaRepairKit@0", Token(new Station(0)));

            RouteCargoSettings.SetSpaces(stop, Kit, 2);
            Assert.Equal("goes", Token(HasKit(3)));

            RouteCargoSettings.SetDelivers(stop, Kit, isPart: true, deliver: false);
            Assert.Equal("cargo-left-out@0", Token(new Station(3)));
        }

        // ------------------------------------------------------------------
        // What the run is forecast to bring and pay
        // ------------------------------------------------------------------

        private static double Sum(double[][] perLine, RouteRunCargo cargo, string key) =>
            perLine[cargo.Lines.ToList().FindIndex(l => l.Key == key)].Sum();

        private static RouteRunForecast Forecast(Route route, Func<int, IDeliveryCapacityProbe> station)
        {
            RouteRunCargo cargo = RouteRunCargo.NewRun(route);
            return cargo.Forecast(0, RouteRunRoom.Read(route, cargo, 0, station));
        }

        // catches: a depot paying for what it is told to leave out. 60 Oxidizer and 3 kits loaded, 50
        // and 1 of them delivered: a resource's surplus is still taken home, a part's is not.
        [Theory]
        [InlineData(false, false, 60.0, 3.0)]
        [InlineData(true, false, 10.0, 3.0)]
        [InlineData(false, true, 60.0, 0.0)]
        public void TheDepotDoesNotPayForWhatIsLeftOut(bool outOx, bool outKit, double paysOx, double paysKits)
        {
            RouteStop stop = Drop(Part(Kit));
            stop.DeliveryManifest = new Dictionary<string, double> { { Ox, 50.0 } };
            Route route = RouteOf(stop);
            route.CostManifest = new Dictionary<string, double> { { Ox, 60.0 } };
            route.InventoryCostManifest = new List<InventoryPayloadItem> { Part(Kit, 3) };
            RouteCargoSettings.SetDelivers(stop, Ox, isPart: false, deliver: !outOx);
            RouteCargoSettings.SetDelivers(stop, Kit, isPart: true, deliver: !outKit);
            var station = new Station(5) { Tanks = { [Ox] = 1000.0 } };

            RouteRunForecast run = Forecast(route, _ => station);

            Assert.Equal(outOx ? 0.0 : 50.0, Sum(run.Delivered, run.Cargo, Ox));
            Assert.Equal(outKit ? 0.0 : 1.0, Sum(run.Delivered, run.Cargo, Kit));
            Assert.Equal(paysOx, Sum(run.Paid, run.Cargo, Ox));
            Assert.Equal(paysKits, Sum(run.Paid, run.Cargo, Kit));
        }

        // catches: a pickup stop giving cargo that no later stop takes any more.
        [Fact]
        public void APickupStopGivesNothingThatIsLeftOutLater()
        {
            var load = new RouteStop { PickupManifest = new Dictionary<string, double> { { Ox, 50.0 } } };
            var drop = new RouteStop { DeliveryManifest = new Dictionary<string, double> { { Ox, 50.0 } } };
            Route route = RouteOf(load, drop);
            var station = new Station(0) { Tanks = { [Ox] = 1000.0 } };

            Assert.Equal(50.0, Sum(Forecast(route, k => k == 1 ? station : null).PickedUp,
                RouteRunCargo.NewRun(route), Ox));
            RouteCargoSettings.SetDelivers(drop, Ox, isPart: false, deliver: false);
            Assert.Equal(0.0, Sum(Forecast(route, k => k == 1 ? station : null).PickedUp,
                RouteRunCargo.NewRun(route), Ox));
        }

        // catches: two stops at one station sharing one stop's settings, or the second not counting
        // what the first stores. The first may fill 1 space, the second 2.
        [Fact]
        public void TwoStopsAtOneStation_EachHasItsOwnSettings()
        {
            RouteStop first = Drop(Part(Kit, 2)), second = Drop(Part(Kit, 3), Part(Chute));
            RouteCargoSettings.SetSpaces(second, Kit, 2);
            RouteCargoSettings.SetDelivers(second, Chute, isPart: true, deliver: false);
            Route route = RouteOf(first, second);
            var station = new Station(9);

            RouteRunForecast run = Forecast(route, _ => station);

            int kit = run.Cargo.Lines.ToList().FindIndex(l => l.Key == Kit);
            Assert.Equal(new[] { 1.0, 1.0 }, run.Delivered[kit]);
            Assert.Equal(0.0, Sum(run.Delivered, run.Cargo, Chute));
            Assert.True(RouteCargoSettings.Delivers(first, Chute, isPart: true));
        }

        // ------------------------------------------------------------------
        // Ships under way
        // ------------------------------------------------------------------

        // catches: the slots a ship under way will fill not counting for the number, so that two ships
        // each bring the station's one kit, or its units that go on a stack counted as a new space.
        [Theory]
        [InlineData(1, 1, 0, 0)]
        [InlineData(2, 1, 0, 1)]
        [InlineData(1, 4, 3, 0)]
        [InlineData(2, 4, 3, 2)]
        public void AShipUnderWayCounts(int spaces, int stack, int unitsThere, int unitsNow)
        {
            RouteStop stop = Drop(Part(Kit, 2));
            RouteCargoSettings.SetSpaces(stop, Kit, spaces);
            Route route = RouteOf(stop);
            var station = new Station(9) { StackOf = { [Kit] = stack } };
            if (unitsThere > 0)
                station.Store(At(0), Part(Kit), unitsThere, stack);
            var claims = new RouteRoomClaims();
            claims.Add(1u, null, new RouteCargoAmounts { Parts = { Part(Kit) } });

            RouteRunForecast run = Forecast(route, _ => claims.Limit(1u, null, station));

            Assert.Equal(unitsNow, Sum(run.Delivered, run.Cargo, Kit));
        }

        // catches: a claim cut to the default number. The ship under way brings what its own route's
        // settings allow: 3 spaces of 3 slots, so nothing is left for another part.
        [Fact]
        public void AClaimIsNotLimitedToOneSpace()
        {
            var station = new Station(3);
            RouteDeliveryPlanner.ClaimRoomForParts(new List<InventoryPayloadItem> { Part(Kit, 3) }, station);

            Assert.Equal(0, station.EmptySlots);
            Assert.Equal(3, station.CountInventorySlotsHolding(Kit));
        }

        // ------------------------------------------------------------------
        // The unloaded station: what the probe reads and the writer writes
        // ------------------------------------------------------------------

        private static ConfigNode StoredPartNode(string partName, int quantity, int stackCapacity, string variant = "")
        {
            var node = new ConfigNode("STOREDPART");
            node.AddValue("slotIndex", "0");
            node.AddValue("partName", partName);
            node.AddValue("quantity", quantity.ToString());
            node.AddValue("stackCapacity", stackCapacity.ToString());
            node.AddValue("variantName", variant);
            node.AddNode("PART").AddValue("name", partName);
            return node;
        }

        private static InventoryPayloadItem Payload(string partName, int quantity, int stackCapacity)
        {
            ConfigNode node = StoredPartNode(partName, 1, stackCapacity);
            return new InventoryPayloadItem
            {
                PartName = partName, Quantity = quantity, StoredPartSnapshot = node,
                IdentityHash = VesselSnapshotOps.ComputeInventoryPayloadKindKey(node),
            };
        }

        /// <summary>An unloaded vessel with one container; returns its STOREDPARTS node.</summary>
        private static Vessel UnloadedStation(int slots, out ConfigNode storedParts, params ConfigNode[] stored)
        {
            var values = new ConfigNode("MODULE");
            values.AddValue("name", "ModuleInventoryPart");
            values.AddValue("InventorySlots", slots.ToString());
            storedParts = values.AddNode("STOREDPARTS");
            for (int i = 0; i < stored.Length; i++)
            {
                stored[i].SetValue("slotIndex", i.ToString());
                storedParts.AddNode(stored[i]);
            }
            var module = (ProtoPartModuleSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartModuleSnapshot));
            module.moduleName = "ModuleInventoryPart";
            module.moduleValues = values;
            var part = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
            part.resources = new List<ProtoPartResourceSnapshot>();
            part.modules = new List<ProtoPartModuleSnapshot> { module };
            var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.protoPartSnapshots = new List<ProtoPartSnapshot> { part };
            var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            // Alive to Unity's == without native code.
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(vessel, new IntPtr(1));
            vessel.vesselName = "Station";
            vessel.protoVessel = pv;
            return vessel;
        }

        // catches: the probe of an unloaded station missing a stored part, its stack or its kind.
        [Fact]
        public void Unloaded_TheProbeCountsWhatIsStored()
        {
            Vessel station = UnloadedStation(6, out _,
                StoredPartNode(Kit, 4, 4), StoredPartNode(Kit, 1, 4), StoredPartNode(Kit, 1, 4, "Orange"),
                StoredPartNode(Chute, 1, 1));
            var probe = new LiveDeliveryCapacityProbe(station, isLoaded: false);

            Assert.Equal(3, probe.CountInventorySlotsHolding(Kit));
            Assert.Equal(1, probe.CountInventorySlotsHolding(Chute));
            Assert.Equal(0, probe.CountInventorySlotsHolding("solarPanels5"));
            Assert.True(probe.TryFindInventoryStack(Payload(Kit, 1, 4), out InventorySlotAddress at, out int space));
            Assert.Equal(1, at.SlotIndex);
            Assert.Equal(3, space);
            Assert.False(probe.TryFindInventoryStack(Payload(Chute, 1, 1), out _, out _));

            probe.ConsumeInventoryStackSpace(at, 3);
            Assert.False(probe.TryFindInventoryStack(Payload(Kit, 1, 4), out _, out _));
            probe.ConsumeInventorySlot(new InventorySlotAddress(0, 0, 4), Payload(Kit, 1, 4), 2, 4);
            Assert.Equal(4, probe.CountInventorySlotsHolding(Kit));
            Assert.True(probe.TryFindInventoryStack(Payload(Kit, 1, 4), out at, out space));
            Assert.Equal(4, at.SlotIndex);
            Assert.Equal(2, space);
        }

        // catches: the unloaded writer adding a second STOREDPART to an occupied slot (stock keeps one
        // of them), filling a stack past its capacity, or counting units that did not go on it.
        [Theory]
        [InlineData(1, 2, "3", 2)]
        [InlineData(3, 2, "4", 1)]
        [InlineData(4, 1, "4", 0)]
        public void Unloaded_TheWriterRaisesTheStack(int there, int units, string quantity, int written)
        {
            Vessel station = UnloadedStation(6, out ConfigNode storedParts, StoredPartNode(Kit, there, 4));
            InventoryPayloadItem item = Payload(Kit, units, 4);
            var line = new InventoryDeliveryLine(item, At(0), units, topUp: true);
            var writer = new LiveDeliveryWriters(RouteOf(), station,
                new DeliveryPlan(new List<ResourceDeliveryLine>(), new[] { line }, false, false), isLoaded: false);

            writer.WriteInventory(item, At(0), units);

            ConfigNode slot = Assert.Single(storedParts.GetNodes("STOREDPART"));
            Assert.Equal(quantity, slot.GetValue("quantity"));
            Assert.Contains(logLines, l => l.Contains("Inventory store:")
                && l.Contains($"units={written}/{units} path=unloaded topUp=1"));
        }

        // catches: a stored part of another kind thrown away or turned into the delivered one.
        [Fact]
        public void Unloaded_ASlotWithAnotherPartIsLeftAlone()
        {
            Vessel station = UnloadedStation(6, out ConfigNode storedParts, StoredPartNode(Chute, 1, 1));
            string before = storedParts.ToString();
            InventoryPayloadItem item = Payload(Kit, 1, 4);
            var writer = new LiveDeliveryWriters(RouteOf(), station, DeliveryPlan.Empty(), isLoaded: false);

            writer.WriteInventory(item, At(0), 1);
            Assert.Equal(before, storedParts.ToString());
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("holds another kind of part than evaRepairKit"));

            writer.WriteInventory(item, At(1), 1);
            Assert.Equal(2, storedParts.GetNodes("STOREDPART").Length);
            Assert.Contains(logLines, l => l.Contains("units=1/1 path=unloaded topUp=0"));
        }

        // ------------------------------------------------------------------
        // What is saved
        // ------------------------------------------------------------------

        private static ConfigNode Save(Route route)
        {
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            return node;
        }

        // catches: a setting lost in a save, or a route with none writing a key (a save of this build
        // without settings reads the same in an older one).
        [Fact]
        public void SettingsAreSaved_DefaultsAreNot()
        {
            RouteStop stop = Drop(Part(Kit), Part(Chute));
            stop.DeliveryManifest = new Dictionary<string, double> { { LF, 100.0 }, { Ox, 50.0 } };
            Route route = RouteOf(new RouteStop(), stop);
            Assert.DoesNotContain("CARGO_SETTING", Save(route).ToString());

            RouteCargoSettings.SetDelivers(stop, Ox, isPart: false, deliver: false);
            RouteCargoSettings.SetDelivers(stop, Chute, isPart: true, deliver: false);
            RouteCargoSettings.SetSpaces(stop, Chute, 7);
            RouteCargoSettings.SetSpaces(stop, Kit, 3);
            Assert.Equal("1:Oxidizer=off,1:evaChute=off,1:evaChute=7,1:evaRepairKit=3", RouteCargoConfig.Describe(route));

            Route loaded = RouteCodec.DeserializeFrom(Save(route));
            Assert.Equal(RouteCargoConfig.Describe(route), RouteCargoConfig.Describe(loaded));
            Assert.Null(loaded.Stops[0].CargoSettings);

            RouteStop back = loaded.Stops[1];
            RouteCargoSettings.SetDelivers(back, Ox, isPart: false, deliver: true);
            RouteCargoSettings.SetDelivers(back, Chute, isPart: true, deliver: true);
            RouteCargoSettings.SetSpaces(back, Chute, 1);
            RouteCargoSettings.SetSpaces(back, Kit, 1);
            Assert.Null(back.CargoSettings);
            Assert.DoesNotContain("CARGO_SETTING", Save(loaded).ToString());
        }

        // catches: a hand-edited or damaged number taken as it is.
        [Theory]
        [InlineData("0", 1)]
        [InlineData("-3", 1)]
        [InlineData("250", 99)]
        [InlineData("many", 1)]
        public void ASavedNumberOutOfRange(string saved, int spaces)
        {
            RouteStop stop = Drop(Part(Kit));
            RouteCargoSettings.SetSpaces(stop, Kit, 5);
            ConfigNode node = Save(RouteOf(stop));
            node.GetNode("STOP").GetNode("CARGO_SETTING").SetValue("spaces", saved);

            Assert.Equal(spaces, RouteCargoSettings.SpacesFor(RouteCodec.DeserializeFrom(node).Stops[0], Kit));
        }

        // ------------------------------------------------------------------
        // The click body
        // ------------------------------------------------------------------

        // catches: a change that is not logged, a press that changes nothing told as a change, or a
        // setting for cargo the stop does not have.
        [Fact]
        public void AChangeIsLogged()
        {
            RouteStop stop = Drop(Part(Kit));
            stop.DeliveryManifest = new Dictionary<string, double> { { LF, 100.0 } };
            Route route = RouteOf(stop);

            Assert.True(RouteCargoConfig.SetDelivers(route, 0, LF, isPart: false, deliver: false));
            Assert.True(RouteCargoConfig.SetSpaces(route, 0, Kit, RouteCargoSettings.StepSpaces(1, 1)));
            Assert.Contains(logLines, l => l.Contains("[INFO][Route]")
                && l.Contains("stop=0 resource=LiquidFuel deliver True->False"));
            Assert.Contains(logLines, l => l.Contains("[INFO][Route]")
                && l.Contains("stop=0 part=evaRepairKit spaces 1->2"));

            int lines = logLines.Count;
            Assert.False(RouteCargoConfig.SetDelivers(route, 0, LF, isPart: false, deliver: false));
            Assert.False(RouteCargoConfig.SetSpaces(route, 0, Kit, 2));
            Assert.False(RouteCargoConfig.SetDelivers(route, 0, Ox, isPart: false, deliver: false));
            Assert.False(RouteCargoConfig.SetDelivers(route, 0, LF, isPart: true, deliver: false));
            Assert.False(RouteCargoConfig.SetSpaces(route, 1, Kit, 5));
            Assert.Equal(lines, logLines.Count);
            Assert.Equal(1, RouteCargoSettings.StepSpaces(1, -1));
            Assert.Equal(99, RouteCargoSettings.StepSpaces(99, 1));
        }

        // ------------------------------------------------------------------
        // Trim
        // ------------------------------------------------------------------

        // catches: settings given to the wrong stop of a trimmed route: by order, or by vessel although
        // the docks tell the two visits apart.
        [Fact]
        public void ATrimmedRoute_KeepsTheSettingsOfTheStopsItKeeps()
        {
            RouteStop Visit(uint pid, double dockUT, int spaces)
            {
                RouteStop stop = Drop(Part(Kit));
                stop.Endpoint = new RouteEndpoint { VesselPersistentId = pid };
                stop.RecordedDockUT = dockUT;
                RouteCargoSettings.SetSpaces(stop, Kit, spaces);
                return stop;
            }
            Route from = RouteOf(Visit(7u, 100.0, 2), Visit(8u, 200.0, 3), Visit(7u, 300.0, 4), Visit(9u, 400.0, 5));
            Route to = RouteOf(Visit(8u, 200.0, 1), Visit(7u, 300.0, 1), Visit(9u, 450.0, 1), Visit(6u, 500.0, 1));

            Assert.Equal(3, RouteTrimService.CarryOverCargoSettings(from, to));

            Assert.Equal(new[] { 3, 4, 5, 1 }, to.Stops.Select(s => RouteCargoSettings.SpacesFor(s, Kit)));
        }
    }
}
