using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using HarmonyLib;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>Priority at a shared depot (<see cref="RouteKeptCargo"/>) with stored parts: what a container
    /// still takes is asked as a delivery would fill it, slots and all.</summary>
    [Collection("Sequential")]
    public class RouteKeptPartsTests : IDisposable
    {
        private const uint Depot = 10u, BusyStation = 30u, RareStation = 40u;
        private const double Day = 1000.0, Start = 200000.0;
        private readonly Harmony harmony = new Harmony("parsek.tests.kept-parts");
        private readonly Env env = new Env();
        private readonly Dictionary<string, GhostPlaybackLogic.LoopUnit> units =
            new Dictionary<string, GhostPlaybackLogic.LoopUnit>();

        public RouteKeptPartsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            Reset();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => units[r.Id];
            RouteOrchestrator.RunRoomForTesting = (route, cargo, stop) => null;
            harmony.Patch(AccessTools.Method(typeof(LiveDeliveryCapacityProbe), "TryGetPerUnitFootprint"),
                new HarmonyMethod(AccessTools.Method(typeof(RouteKeptPartsTests), nameof(Footprint))));
            harmony.Patch(AccessTools.Method(typeof(LiveDeliveryCapacityProbe), "TryResolveContainerLimits"),
                new HarmonyMethod(AccessTools.Method(typeof(RouteKeptPartsTests), nameof(Limits))));
        }

        public void Dispose()
        {
            harmony.UnpatchAll("parsek.tests.kept-parts");
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.RunRoomForTesting = null;
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            Ledger.ResetForTesting();
        }

        // What PartLoader says in the game: a chute of 8 L, a container of 60 L. Seven would fit by volume.
        private static bool Footprint(ref bool __result, out double perUnitVolume, out double perUnitMass)
        {
            perUnitVolume = 8.0;
            perUnitMass = 0.004;
            __result = true;
            return false;
        }

        private static bool Limits(ref bool __result, out double volumeLimit, out double massLimit)
        {
            volumeLimit = 60.0;
            massLimit = 0.0;
            __result = true;
            return false;
        }

        private sealed class Env : IRouteRuntimeEnvironment
        {
            internal readonly RouteFillUntilFullTests.World World = new RouteFillUntilFullTests.World();
            public bool TryResolveEndpoint(RouteEndpoint e, out string r) => World.TryResolveEndpoint(e, out r);
            public bool TryResolveEndpointVessel(RouteEndpoint e, out Vessel v, out string r) => World.TryResolveEndpointVessel(e, out v, out r);
            public bool DestinationHasCapacity(Route route, out string full) => World.DestinationHasCapacity(route, out full);
            public bool RouteHasValidSourcesInErs(Route route) => true;

            internal Vessel Of(uint pid)
            {
                World.TryResolveEndpointVessel(new RouteEndpoint { VesselPersistentId = pid }, out Vessel vessel, out _);
                return vessel;
            }

            public bool OriginHasCargo(Route route, out string lacking, out double shortfall)
            {
                lacking = string.Empty;
                shortfall = 0.0;
                uint pid = route.Origin.VesselPersistentId;
                var stored = new LiveInventoryPickupWriter(Of(pid), false);
                foreach (InventoryPayloadItem part in route.InventoryCostManifest)
                    if (stored.CountStored(part.IdentityHash) - RouteStore.OtherRoutesReservedFor(route.Id, pid,
                            RouteOrchestrator.PartEscrowKey(part.IdentityHash), RouteOrchestrator.RunIdOfCheck(route)) < part.Quantity)
                    {
                        lacking = "inventory:" + part.PartName;
                        return false;
                    }
                return true;
            }
        }

        private static ConfigNode StoredChute(int slot)
        {
            var node = new ConfigNode("STOREDPART");
            node.AddValue("slotIndex", slot);
            node.AddValue("partName", "evaChute");
            node.AddValue("quantity", 1);
            node.AddValue("stackCapacity", 1);
            node.AddNode("PART").AddValue("name", "evaChute");
            return node;
        }

        private static InventoryPayloadItem Chutes(int count) => new InventoryPayloadItem
        {
            PartName = "evaChute", Quantity = count, StoredPartSnapshot = StoredChute(0),
            IdentityHash = VesselSnapshotOps.ComputeInventoryPayloadIdentityHash(StoredChute(0)),
        };

        private void PutFullContainer(uint pid, int slots)
        {
            var module = (ProtoPartModuleSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartModuleSnapshot));
            module.moduleName = "ModuleInventoryPart";
            module.moduleValues = new ConfigNode("MODULE");
            module.moduleValues.AddValue("InventorySlots", slots);
            ConfigNode stored = module.moduleValues.AddNode("STOREDPARTS");
            for (int i = 0; i < slots; i++)
                stored.AddNode(StoredChute(i));
            var part = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
            part.partName = "ConformalStorageUnit";
            part.resources = new List<ProtoPartResourceSnapshot>();
            part.modules = new List<ProtoPartModuleSnapshot> { module };
            env.Of(pid).protoVessel.protoPartSnapshots.Add(part);
        }

        private Route Add(string name, int more, double first, double every, uint station, double dockDay, int chutes)
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: Start, spanEndUT: Start + (dockDay + 0.05) * Day,
                cadenceSeconds: every * Day, phaseAnchorUT: Start + first * Day);
            var stop = new RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = station }, RecordedDockUT = Start + dockDay * Day,
                LastFiredCycleIndex = -1, InventoryDeliveryManifest = new List<InventoryPayloadItem> { Chutes(chutes) },
            };
            var route = new Route
            {
                Id = name, Name = name, Status = RouteStatus.Active, CreatedUT = Start, DispatchPriority = -more,
                Origin = new RouteEndpoint { VesselPersistentId = Depot },
                BackingMissionTreeId = "tree-1", DockMemberRecordingId = "rec-1", RecordedDockUT = stop.RecordedDockUT,
                DispatchInterval = unit.CadenceSeconds, TransitDuration = unit.SpanEndUT - unit.SpanStartUT,
                CostManifest = new Dictionary<string, double>(),
                InventoryCostManifest = new List<InventoryPayloadItem> { Chutes(chutes) },
                Stops = new List<RouteStop> { stop },
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef { RecordingId = "rec-1", TreeId = "tree-1", RouteProofHash = "deadbeef" },
                },
            };
            units[name] = unit;
            RouteStore.AddRoute(route);
            RouteOrchestrator.RestartLoopObservation(route, unit.PhaseAnchorUT);
            return route;
        }

        // catches: the container's size read from its volume alone. Its three slots are full, so it cannot hold both loads
        // and the first half of the wait is free; a load of four never fits and keeps nothing at any time.
        [Theory]
        [InlineData(3, 1.0, true)]
        [InlineData(3, 390.0, false)]
        [InlineData(4, 390.0, true)]
        public void AContainerWithoutAFreeSlotIsFull(int importantLoad, double day, bool leaves)
        {
            foreach (uint pid in new[] { Depot, BusyStation, RareStation })
                env.World.Place(pid, 0.0, 1.0);
            PutFullContainer(Depot, 3);
            Route busy = Add("busy", 0, day, 1.0, BusyStation, 0.5, 1);
            Add("rare", 1, 400.0, 400.0, RareStation, 300.0, importantLoad);
            for (int i = 0; i < 3; i++)
                RouteOrchestrator.Tick(Start + (day + i * 0.1) * Day + 0.01, env);
            Assert.Equal(leaves ? 1 : 0,
                RouteOrchestrator.CyclesInTheAirForTesting(busy, units["busy"], Start + (day + 0.2) * Day).Count);
        }
    }
}
