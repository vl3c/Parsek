using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The endpoints' cargo by vessel pid, moved by the production planners.</summary>
    internal sealed class RouteLaneCargo : IRouteRuntimeEnvironment
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>The cargo the lane counts in <see cref="Amount"/>; any other is in <see cref="Others"/>.</summary>
        internal string Resource;
        internal readonly Dictionary<uint, double> Amount = new Dictionary<uint, double>();
        /// <summary>What was debited (negative) or delivered of every other resource.</summary>
        internal readonly Dictionary<(uint, string), double> Others = new Dictionary<(uint, string), double>();
        internal readonly Dictionary<uint, List<InventoryPayloadItem>> Stored =
            new Dictionary<uint, List<InventoryPayloadItem>>();
        internal readonly Dictionary<uint, int> FreeSlots = new Dictionary<uint, int>();
        private readonly Dictionary<uint, double> capacity = new Dictionary<uint, double>();
        /// <summary>Told each move: vessel pid, resource, amount moved, amount held before (<see cref="Others"/>: the net so far).</summary>
        internal Action<uint, string, double, double> Moved;
        private uint[] stopPids;
        /// <summary>Root part to vessel, for a station that has another pid since it was recorded: the game finds it by its root part first.</summary>
        internal readonly Dictionary<uint, uint> ByRootPart = new Dictionary<uint, uint>();

        /// <summary>The same tanks as vessels of the game, for a lane whose launches count the cargo already on its way: that check
        /// reads the vessel itself. Null leaves every vessel unread.</summary>
        internal Logistics.RouteFillUntilFullTests.World Vessels;

        /// <summary>A one-stop lane whose station has room for a part of the cargo only. The game's delivery asks the origin for what
        /// fits (RouteOrchestrator.PayOriginShare over the plan); with a stand-in for the delivery it asks for the recorded load
        /// (PayForRecordedDelivery), so <see cref="Install"/> takes what fits here.</summary>
        internal bool FillsUp;

        internal uint Pid(RouteEndpoint e) => ByRootPart.TryGetValue(e.RootPartUId, out uint now) ? now : e.VesselPersistentId;

        internal void Stage(uint pid, double amount, double max)
        {
            Amount[pid] = amount;
            capacity[pid] = max;
            Vessels?.Place(pid, amount, max);
        }

        internal void Hold(uint pid, double amount)
        {
            Amount[pid] = amount;
            if (Vessels != null) Vessels[pid] = amount;
        }

        internal void Install()
        {
            RouteOrchestrator.OriginDebitApplierForTesting = (route, ut, e, due) =>
                new RouteOrchestrator.OriginDebitOutcome
                {
                    ActualDebited = Take(Pid(route.Origin), FillsUp ? WhatFits(Pid(route.Stops.Single().Endpoint), due.Resources) : due.Resources),
                    OriginVesselPid = Pid(route.Origin),
                };
            // At the stop the run is at; only a run with one stop ends there (RouteOrchestrator.EmitMultiStopWindow).
            RouteOrchestrator.DeliveryApplierForTesting = (route, ut, e) => Deliver(
                Pid(route.Stops[Math.Max(0, route.PendingStopIndex)].Endpoint), route, ut,
                "cycle-" + (route.CompletedCycles + route.SkippedCycles).ToString(IC),
                Math.Max(0, route.PendingStopIndex), route.Stops.Count == 1);
        }

        /// <summary>A route with several stops: the tick asks for each stop's delivery by its number and counts the run itself.</summary>
        internal void InstallEveryStop()
        {
            RouteOrchestrator.DeliveryApplierForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = (route, ut, e, cycleId, stop, completes) =>
                Deliver(Pid(route.Stops[stop].Endpoint), route, ut, cycleId, stop, false);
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

        private void Move(uint pid, string resource, double amount)
        {
            if (resource == Resource)
            {
                double held = Amount[pid];
                Hold(pid, held + amount);
                Moved?.Invoke(pid, resource, amount, held);
                return;
            }
            Others.TryGetValue((pid, resource), out double was);
            Others[(pid, resource)] = was + amount;
            Moved?.Invoke(pid, resource, amount, was);
        }

        private Dictionary<string, double> Take(uint pid, Dictionary<string, double> manifest)
        {
            foreach (KeyValuePair<string, double> r in manifest)
                Move(pid, r.Key, -r.Value);
            Assert.True(Amount[pid] >= 0.0);
            return new Dictionary<string, double>(manifest);
        }

        private void Deliver(uint pid, Route route, double ut, string cycleId, int stop, bool completes)
        {
            DeliveryPlan plan = RouteDeliveryPlanner.PrepareDelivery(route, stop, new TankProbe(this, pid), null);
            Assert.True(FillsUp || !plan.IsPartial);
            var written = new Dictionary<string, double>();
            int units = 0;
            var unitsOfPart = new Dictionary<string, int>();
            RouteOrchestrator.ApplyDeliveryFromPlan(route, plan, new RouteOrchestrator.ApplyDeliveryContext
            {
                CycleId = cycleId, CurrentUT = ut, StopIndex = stop, BumpCompletedCycle = completes,
                ResourceWriter = (name, amount) => { written[name] = amount; Move(pid, name, amount); },
                ResourceActualReader = name => written.TryGetValue(name, out double w) ? w : 0.0,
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
            new TankProbe(this, stopPids != null ? stopPids[stop] : Pid(route.Stops[stop].Endpoint));

        private Dictionary<string, double> WhatFits(uint pid, Dictionary<string, double> load) =>
            load.ToDictionary(r => r.Key, r => Math.Min(r.Value, Free(pid, r.Key)));

        private double Free(uint pid, string name) => name == Resource ? capacity[pid] - Amount[pid] : 1e9;

        public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
        public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason)
        {
            vessel = null;
            reason = "";
            return Vessels == null || Vessels.TryResolveEndpointVessel(new RouteEndpoint { VesselPersistentId = Pid(endpoint) }, out vessel, out reason);
        }
        // The space center has everything.
        public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall) =>
            RouteOriginCargoCheck.HasRequired(route.IsKscOrigin ? null : route.CostManifest,
                r => r == Resource ? Amount[Pid(route.Origin)] : 1e9, out lackingResource, out shortfall);
        public bool DestinationHasCapacity(Route route, out string fullResource) =>
            RouteDestinationCapacityCheck.HasRoom(route, i => Probe(route, i), out fullResource, out _);
        public bool RouteHasValidSourcesInErs(Route route) => true;

        private sealed class TankProbe : Logistics.StoredPartsProbe, IDeliveryCapacityProbe
        {
            private readonly RouteLaneCargo cargo;
            private readonly uint pid;
            private int slotsPlanned;
            internal TankProbe(RouteLaneCargo cargo, uint pid) { this.cargo = cargo; this.pid = pid; }
            public double ProbeResourceFreeCapacity(string name) => cargo.Free(pid, name);
            public InventorySlotAddress ProbeFirstEmptyInventorySlot() =>
                cargo.FreeSlots.TryGetValue(pid, out int free) && (free -= slotsPlanned) > 0
                    ? new InventorySlotAddress(0, 0, free) : InventorySlotAddress.None;
            protected override void OnSlotTaken(InventorySlotAddress address) { slotsPlanned++; }
            public int ProbeInventoryStackableQuantity(InventoryPayloadItem item) => 1;
            public int ProbeInventoryUnitsThatFit(InventoryPayloadItem item, int requestedUnits) => requestedUnits;
            public void ConsumeInventoryCapacity(InventoryPayloadItem item, int units) { }
        }
    }
}
