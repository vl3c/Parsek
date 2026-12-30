using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo ROUTE-CARGO-STARTS-A-RECORDING (lane FFL-173, run 2026-12-30_1925): the watch armed on
    /// the ship the player sits in compares its tanks and stored parts with a picture taken at the
    /// switch, and read a supply route's own delivery there as the player changing the ship. The
    /// real writers move the cargo here, and the comparison is the watch's own.
    /// </summary>
    [Collection("Sequential")]
    public class PostSwitchRouteCargoTests : IDisposable
    {
        private const uint StationPid = 4711u;
        private const string Kit = "evaRepairKit";
        private readonly List<string> logLines = new List<string>();
        private readonly ParsekFlight.PostSwitchAutoRecordState watch;
        private readonly ConfigNode storedParts;
        private readonly Vessel station;

        public PostSwitchRouteCargoTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            station = Station(out storedParts, StoredPart(Kit, 0, 2));
            watch = new ParsekFlight.PostSwitchAutoRecordState { VesselPid = StationPid };
            TakePicture(watch);
            RouteCargoMoves.ResourceMoved += OnResource;
            RouteCargoMoves.StoredPartsMoved += OnStoredParts;
        }

        public void Dispose()
        {
            RouteCargoMoves.ResourceMoved -= OnResource;
            RouteCargoMoves.StoredPartsMoved -= OnStoredParts;
            ParsekLog.ResetTestOverrides();
        }

        private void OnResource(uint pid, string name, double amount) =>
            ParsekFlightPostSwitchAutoRecord.TakeRouteResource(watch, pid, name, amount);

        private void OnStoredParts(uint pid, string part, int units, int slots) =>
            ParsekFlightPostSwitchAutoRecord.TakeRouteStoredParts(watch, pid, part, units, slots);

        // catches: the fault itself, a delivery counted as a change by the player.
        [Fact]
        public void ADelivery_IsNotAChange()
        {
            Deliverer().WriteResource("LiquidFuel", 10.0);

            Assert.Equal(110.0, Tank("LiquidFuel").amount);
            Assert.Equal(0, ChangedResources());
            Assert.Contains(logLines, l => l.Contains("[Flight]") && l.Contains("took route cargo")
                && l.Contains("pid=4711 resource=LiquidFuel amount=10 "));
        }

        // catches: only what fitted moved, but the picture moved by what was asked.
        [Fact]
        public void ADeliveryThatFillsTheTank_MovesByWhatWentIn()
        {
            Deliverer().WriteResource("LiquidFuel", 1000.0);

            Assert.Equal(200.0, Tank("LiquidFuel").amount);
            Assert.Equal(0, ChangedResources());
        }

        // catches: the mirror direction, a route loading at the ship the player sits in.
        [Fact]
        public void APickup_IsNotAChange()
        {
            new LiveOriginDebitWriters("route", station, OriginDebitPlan.Empty(), isLoaded: false).WriteResourceDebit("Oxidizer", 30.0);

            Assert.Equal(70.0, Tank("Oxidizer").amount);
            Assert.Equal(0, ChangedResources());
        }

        // catches: the picture taken again at the delivery, which would hide what the player did
        // since the last comparison.
        [Fact]
        public void WhatThePlayerBurnsInTheSameMoment_StillCounts()
        {
            Tank("LiquidFuel").amount -= 1.0;
            Deliverer().WriteResource("LiquidFuel", 10.0);

            Assert.Equal(1, ChangedResources());
        }

        // catches: electric charge, which the comparison leaves out, put into the picture by a
        // delivery and then missed in the ship.
        [Fact]
        public void AResourceTheComparisonLeavesOut_StaysOut()
        {
            Deliverer().WriteResource("ElectricCharge", 10.0);

            Assert.Equal(110.0, Tank("ElectricCharge").amount);
            Assert.False(watch.BaselineResources.ContainsKey("ElectricCharge"));
            Assert.Equal(0, ChangedResources());
        }

        // catches: another ship's cargo taken into the picture of the ship the player sits in, and
        // a delivery before the picture was taken counted twice.
        [Fact]
        public void AnotherShip_OrNoPictureYet_IsLeftAlone()
        {
            ParsekFlightPostSwitchAutoRecord.TakeRouteResource(watch, 1u, "LiquidFuel", 10.0);
            ParsekFlightPostSwitchAutoRecord.TakeRouteStoredParts(watch, 1u, Kit, 1, 1);
            ParsekFlightPostSwitchAutoRecord.TakeRouteResource(null, StationPid, "LiquidFuel", 10.0);
            ParsekFlightPostSwitchAutoRecord.TakeRouteStoredParts(null, StationPid, Kit, 1, 1);
            Assert.Equal(0, ChangedResources());
            Assert.Equal(0, ChangedStoredParts());

            watch.BaselineCaptured = false;
            Deliverer().WriteResource("LiquidFuel", 10.0);
            TakePicture(watch);
            Assert.Equal(0, ChangedResources());
        }

        // catches: stored parts, whose count and whose slots are both compared: a new slot, units
        // on a stack that is there, a part the ship did not hold, and a ship that held none.
        [Theory]
        [InlineData(Kit, 1, 2)]
        [InlineData(Kit, 0, 1)]
        [InlineData("evaChute", 1, 1)]
        public void StoredPartsDelivered_AreNotAChange(string part, int slot, int units)
        {
            Deliverer().WriteInventory(Payload(part), new InventorySlotAddress(0, 0, slot), units);

            Assert.Equal(2 + units, StoredUnits());
            Assert.Equal(0, ChangedStoredParts());
        }

        [Fact]
        public void StoredPartsDeliveredToAShipThatHeldNone_AreNotAChange()
        {
            storedParts.ClearNodes();
            TakePicture(watch);
            Assert.Null(watch.BaselineInventory);

            Deliverer().WriteInventory(Payload(Kit), new InventorySlotAddress(0, 0, 0), 1);

            Assert.Equal(1, StoredUnits());
            Assert.Equal(0, ChangedStoredParts());
        }

        // catches: a pickup that shrinks a stack counted as one that empties its slot, or the reverse.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void StoredPartsPickedUp_AreNotAChange(int units)
        {
            var writer = new LiveInventoryPickupWriter(station, isLoaded: false);
            for (int i = 0; i < units; i++) Assert.True(writer.RemoveOne(Payload(Kit)));

            Assert.Equal(2 - units, StoredUnits());
            Assert.Equal(0, ChangedStoredParts());

            // What a kerbal takes out by hand still counts.
            if (units == 1)
            {
                storedParts.ClearNodes();
                Assert.Equal(1, ChangedStoredParts());
            }
        }

        // catches: heavy cargo off the centre of a landed base or a station, which moves the centre of
        // mass and with it the position and orbit KSP gives, read as the ship driving or being pushed.
        [Fact]
        public void AfterCargo_PositionAndOrbitAreTakenAgain_ThenComparedAsBefore()
        {
            var compare = ParsekFlightPostSwitchAutoRecord.RouteCargoMassStep.Compare;
            Assert.Equal(compare, ParsekFlightPostSwitchAutoRecord.StepRouteCargoMass(watch));

            foreach (Action cargo in new Action[]
            {
                () => Deliverer().WriteResource("LiquidFuel", 10.0),
                () => new LiveInventoryPickupWriter(station, isLoaded: false).RemoveOne(Payload(Kit)),
            })
            {
                cargo();
                for (int i = 1; i < ParsekFlightPostSwitchAutoRecord.RouteCargoMassSettleFrames; i++)
                    Assert.Equal(ParsekFlightPostSwitchAutoRecord.RouteCargoMassStep.Wait,
                        ParsekFlightPostSwitchAutoRecord.StepRouteCargoMass(watch));
                Assert.Equal(ParsekFlightPostSwitchAutoRecord.RouteCargoMassStep.TakeAgain,
                    ParsekFlightPostSwitchAutoRecord.StepRouteCargoMass(watch));
                Assert.Equal(compare, ParsekFlightPostSwitchAutoRecord.StepRouteCargoMass(watch));
            }

            ParsekFlightPostSwitchAutoRecord.TakeRouteResource(watch, 1u, "LiquidFuel", 10.0);
            Assert.Equal(compare, ParsekFlightPostSwitchAutoRecord.StepRouteCargoMass(watch));
        }

        // catches: the watch no longer told, or told by a flight scene that is gone.
        [Fact]
        public void TheFlightSceneListensOnce_AndStops()
        {
            string source = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadAll(
                Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", "..", "Source", "Parsek"))));
            foreach (string pair in new[] { "ResourceMoved {0}= OnRouteMovedResource;", "StoredPartsMoved {0}= OnRouteMovedStoredParts;" })
                foreach (string sign in new[] { "+", "-" })
                {
                    string line = string.Format(CultureInfo.InvariantCulture, pair, sign);
                    int at = source.IndexOf(line, StringComparison.Ordinal);
                    Assert.True(at >= 0, line);
                    Assert.Equal(-1, source.IndexOf(line, at + 1, StringComparison.Ordinal));
                }
        }

        private LiveDeliveryWriters Deliverer() =>
            new LiveDeliveryWriters(new Route { Id = "route" }, station, DeliveryPlan.Empty(), isLoaded: false);

        private int ChangedResources() => ParsekFlightPostSwitchAutoRecord.CountMeaningfulResourceDelta(
            ResourceManifest.ComputeResourceDelta(watch.BaselineResources,
                VesselSnapshotOps.ExtractResourceManifest(Snapshot())));

        private int ChangedStoredParts() => ParsekFlightPostSwitchAutoRecord.CountMeaningfulInventoryDelta(
            InventoryManifest.ComputeInventoryDelta(watch.BaselineInventory,
                VesselSnapshotOps.ExtractInventoryManifest(Snapshot(), out _)));

        private int StoredUnits()
        {
            int units = 0;
            foreach (ConfigNode node in storedParts.GetNodes("STOREDPART"))
                units += int.Parse(node.GetValue("quantity"), CultureInfo.InvariantCulture);
            return units;
        }

        private void TakePicture(ParsekFlight.PostSwitchAutoRecordState state)
        {
            state.BaselineResources = VesselSnapshotOps.ExtractResourceManifest(Snapshot());
            state.BaselineInventory = VesselSnapshotOps.ExtractInventoryManifest(Snapshot(), out _);
            state.BaselineCaptured = true;
        }

        private ProtoPartResourceSnapshot Tank(string name) =>
            station.protoVessel.protoPartSnapshots[0].resources.Find(r => r.resourceName == name);

        /// <summary>The ship as KSP would save it now.</summary>
        private ConfigNode Snapshot()
        {
            var vessel = new ConfigNode("VESSEL");
            ConfigNode part = vessel.AddNode("PART");
            foreach (ProtoPartResourceSnapshot tank in station.protoVessel.protoPartSnapshots[0].resources)
            {
                ConfigNode node = part.AddNode("RESOURCE");
                node.AddValue("name", tank.resourceName);
                node.AddValue("amount", tank.amount.ToString("R", CultureInfo.InvariantCulture));
                node.AddValue("maxAmount", tank.maxAmount.ToString("R", CultureInfo.InvariantCulture));
            }
            part.AddNode(station.protoVessel.protoPartSnapshots[0].modules[0].moduleValues.CreateCopy());
            return vessel;
        }

        private static ConfigNode StoredPart(string partName, int slot, int quantity)
        {
            var node = new ConfigNode("STOREDPART");
            node.AddValue("slotIndex", slot.ToString(CultureInfo.InvariantCulture));
            node.AddValue("partName", partName);
            node.AddValue("quantity", quantity.ToString(CultureInfo.InvariantCulture));
            node.AddValue("stackCapacity", "4");
            node.AddValue("variantName", "");
            node.AddNode("PART").AddValue("name", partName);
            return node;
        }

        private static InventoryPayloadItem Payload(string partName)
        {
            ConfigNode node = StoredPart(partName, 0, 1);
            return new InventoryPayloadItem
            {
                PartName = partName, Quantity = 1, StoredPartSnapshot = node,
                IdentityHash = VesselSnapshotOps.ComputeInventoryPayloadKindKey(node),
            };
        }

        private static T Bare<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));

        private static Vessel Station(out ConfigNode storedParts, ConfigNode stored)
        {
            var values = new ConfigNode("MODULE");
            values.AddValue("name", "ModuleInventoryPart");
            values.AddValue("InventorySlots", "4");
            storedParts = values.AddNode("STOREDPARTS");
            storedParts.AddNode(stored);
            var module = Bare<ProtoPartModuleSnapshot>();
            module.moduleName = "ModuleInventoryPart";
            module.moduleValues = values;
            var part = Bare<ProtoPartSnapshot>();
            part.resources = new List<ProtoPartResourceSnapshot>();
            foreach (string name in new[] { "LiquidFuel", "Oxidizer", "ElectricCharge" })
            {
                var tank = Bare<ProtoPartResourceSnapshot>();
                tank.resourceName = name;
                tank.amount = 100.0;
                tank.maxAmount = 200.0;
                tank.flowState = true;
                part.resources.Add(tank);
            }
            part.modules = new List<ProtoPartModuleSnapshot> { module };
            var vessel = Bare<Vessel>();
            // Alive to Unity's == without native code.
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(vessel, new IntPtr(1));
            vessel.persistentId = StationPid;
            vessel.vesselName = "Station";
            vessel.protoVessel = Bare<ProtoVessel>();
            vessel.protoVessel.protoPartSnapshots = new List<ProtoPartSnapshot> { part };
            return vessel;
        }
    }
}
