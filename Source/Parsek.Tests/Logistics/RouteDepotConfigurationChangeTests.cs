using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Owner request 2026-12-12: a press of a route's Add docked modules posts a notification
    /// that the depot configuration was updated (or is unchanged), and a press that changed it
    /// writes a Route History row with the parts added and removed and the storage they carry.
    /// Pinned here: the pure diff (<see cref="RouteDepotConfigurationChange.AccumulateEndpoint"/>),
    /// the message and row text, the route event and its codec, the history row, and the live
    /// press path over a docked composite (<see cref="RouteEndpointPartAdoption.AnnounceDepotChange"/>).
    /// </summary>
    [Collection("Sequential")]
    public class RouteDepotConfigurationChangeTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> messages = new List<string>();

        public RouteDepotConfigurationChangeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (msg, _) => messages.Add(msg);
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
        }

        public void Dispose()
        {
            RouteEventLog.ResetForTesting();
            RouteStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static PartStorageCapacity Cap(int slots = 0, double litres = 0.0,
            params (string Name, double Max)[] resources)
        {
            var cap = new PartStorageCapacity { InventorySlots = slots, InventoryVolumeLitres = litres };
            if (resources.Length > 0)
            {
                cap.ResourceMax = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (var r in resources) cap.ResourceMax[r.Name] = r.Max;
            }
            return cap;
        }

        // ==================================================================
        // The pure diff
        // ==================================================================

        // catches: counting a part both scopes admit, missing a removed part, or summing a
        // removed part's storage with the wrong sign.
        [Fact]
        public void Accumulate_CountsAddedAndRemovedParts_AndSignsTheirStorage()
        {
            var change = new DepotConfigurationChange();
            bool[] before = { true, true, true, false, false };
            bool[] after = { true, false, true, true, true };
            var caps = new List<PartStorageCapacity>
            {
                Cap(resources: ("LiquidFuel", 999)),
                Cap(slots: 3, litres: 100, resources: ("Oxidizer", 50)),
                null,
                Cap(resources: ("LiquidFuel", 360)),
                Cap(slots: 2, litres: 600, resources: ("Oxidizer", 440)),
            };

            RouteDepotConfigurationChange.AccumulateEndpoint(change, 5, before, after, caps,
                out int added, out int removed);

            Assert.Equal(2, added);
            Assert.Equal(1, removed);
            Assert.Equal(2, change.PartsAdded);
            Assert.Equal(1, change.PartsRemoved);
            Assert.Equal(360.0, change.ResourceCapacityDelta["LiquidFuel"]);
            Assert.Equal(390.0, change.ResourceCapacityDelta["Oxidizer"]);
            Assert.Equal(-1, change.InventorySlotDelta);
            Assert.Equal(500.0, change.InventoryVolumeDelta);
            Assert.True(change.Changed);
        }

        // catches: a null mask (the scope's "every part") read as "no part", which would report
        // a whole undocked vessel as added on every press.
        [Fact]
        public void Accumulate_NullMaskIsEveryPart()
        {
            var change = new DepotConfigurationChange();
            RouteDepotConfigurationChange.AccumulateEndpoint(change, 3, null, null, null, out int a, out int r);
            Assert.Equal(0, a);
            Assert.Equal(0, r);
            Assert.False(change.Changed);

            RouteDepotConfigurationChange.AccumulateEndpoint(change, 3, new[] { true, false, false }, null,
                new List<PartStorageCapacity> { Cap(), Cap(slots: 1) }, out a, out r);
            Assert.Equal(2, a);
            Assert.Equal(0, r);
            Assert.Equal(1, change.InventorySlotDelta);
        }

        // catches: a tank swapped for an equal one showing as "LiquidFuel 0" in the message
        // and the row.
        [Fact]
        public void Normalize_DropsDeltasThatCancel()
        {
            var change = new DepotConfigurationChange { PartsAdded = 1, PartsRemoved = 1, InventoryVolumeDelta = 0.01 };
            change.ResourceCapacityDelta["LiquidFuel"] = 0.0;
            change.ResourceCapacityDelta["Ore"] = 1500.0;

            RouteDepotConfigurationChange.Normalize(change);

            Assert.Equal(new[] { "Ore" }, change.ResourceCapacityDelta.Keys.ToArray());
            Assert.Equal(0.0, change.InventoryVolumeDelta);
        }

        // ==================================================================
        // Text
        // ==================================================================

        private static DepotConfigurationChange OwnerExample()
        {
            var change = new DepotConfigurationChange { PartsAdded = 2, InventorySlotDelta = 2 };
            change.ResourceCapacityDelta["LiquidFuel"] = 360.0;
            change.ResourceCapacityDelta["Oxidizer"] = 440.0;
            return change;
        }

        [Fact]
        public void Message_Changed_NamesPartsResourcesAndInventory()
        {
            Assert.Equal(
                "Depot configuration updated for 'Fuel run': +2 parts (Oxidizer +440, LiquidFuel +360, inventory +2 slots)",
                RouteDepotConfigurationChange.FormatScreenMessage("Fuel run", OwnerExample(), true));
        }

        // catches: a long resource list making the one-line message run off the screen.
        [Fact]
        public void Message_CapsTheResourceListLargestFirst()
        {
            var change = new DepotConfigurationChange { PartsAdded = 1, PartsRemoved = 1 };
            change.ResourceCapacityDelta["A"] = 10;
            change.ResourceCapacityDelta["B"] = -500;
            change.ResourceCapacityDelta["C"] = 30;
            change.ResourceCapacityDelta["D"] = 20;
            change.ResourceCapacityDelta["E"] = 1;

            Assert.Equal(
                "Depot configuration updated for 'R': +1 part, -1 part (B -500, C +30, D +20, +2 more)",
                RouteDepotConfigurationChange.FormatScreenMessage("R", change, true));
        }

        [Fact]
        public void Message_RemovedOnly_AndVolumeOnly()
        {
            var change = new DepotConfigurationChange { PartsRemoved = 3, InventoryVolumeDelta = -600 };
            Assert.Equal("Depot configuration updated for 'R': -3 parts (inventory -600 L)",
                RouteDepotConfigurationChange.FormatScreenMessage("R", change, true));
        }

        // catches: no notification on a press that changed nothing (the owner asked for one on
        // every press), or a silent press when no endpoint could be read at all.
        [Fact]
        public void Message_Unchanged()
        {
            Assert.Equal("Depot configuration for 'Fuel run' is unchanged",
                RouteDepotConfigurationChange.FormatScreenMessage("Fuel run", new DepotConfigurationChange(), true));
            Assert.Equal("Depot configuration for 'Fuel run' is unchanged: no endpoint vessel could be read",
                RouteDepotConfigurationChange.FormatScreenMessage("Fuel run", new DepotConfigurationChange(), false));
            Assert.Equal("Depot configuration is unchanged",
                RouteDepotConfigurationChange.FormatScreenMessage(null, null, true));
        }

        [Fact]
        public void HistoryRow_OwnerShape()
        {
            DepotConfigurationChange change = OwnerExample();
            Assert.Equal(
                "Depot configuration updated: +2 parts, -0 parts; LiquidFuel +360, Oxidizer +440; inventory +2 slots",
                RouteDepotConfigurationChange.FormatHistoryRow(change.PartsAdded, change.PartsRemoved,
                    change.ResourceCapacityDelta, change.InventorySlotDelta, change.InventoryVolumeDelta));
            Assert.Equal("Depot configuration updated: +0 parts, -1 part; inventory -1 slot +12.5 L",
                RouteDepotConfigurationChange.FormatHistoryRow(0, 1, null, -1, 12.5));
            Assert.Equal("Depot configuration updated: +1 part, -0 parts",
                RouteDepotConfigurationChange.FormatHistoryRow(1, 0, new Dictionary<string, double>(), 0, 0.0));
        }

        // catches: a culture-dependent decimal comma in the row or the message.
        [Fact]
        public void Text_IsCultureInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("+12.5", RouteDepotConfigurationChange.FormatDelta(12.46));
                Assert.Equal("-0.1", RouteDepotConfigurationChange.FormatDelta(-0.05));
                Assert.Equal("0", RouteDepotConfigurationChange.FormatDelta(0.04));
                Assert.Equal("+1500", RouteDepotConfigurationChange.FormatDelta(1500));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // ==================================================================
        // The route event and the Route History row
        // ==================================================================

        // catches: an unchanged press writing a row, or a row missing its route id.
        [Fact]
        public void BuildEvent_OnlyForAChangeOnARoute()
        {
            Assert.Null(RouteEndpointPartAdoption.BuildDepotChangeEvent("route-a", 10.0, new DepotConfigurationChange()));
            Assert.Null(RouteEndpointPartAdoption.BuildDepotChangeEvent(null, 10.0, OwnerExample()));

            RouteEvent e = RouteEndpointPartAdoption.BuildDepotChangeEvent("route-a", 10.0, OwnerExample());
            Assert.Equal(RouteEventType.RouteDepotConfigurationUpdated, e.Type);
            Assert.Null(e.RouteCycleId);
            Assert.Equal(-1, e.RouteStopIndex);
            Assert.Equal(2, e.RouteDepotPartsAdded);
            Assert.Equal(360.0, e.RouteDepotCapacityDelta["LiquidFuel"]);
            Assert.Equal(2, e.RouteDepotInventorySlotDelta);
        }

        // catches: a signed (negative) capacity or slot delta not surviving the EVENT codec,
        // or the new keys written on every other event type (sparse: absent = 0).
        [Fact]
        public void Event_RoundTripsSignedDeltas_AndWritesNoDepotKeysOtherwise()
        {
            var e = new RouteEvent
            {
                Type = RouteEventType.RouteDepotConfigurationUpdated, UT = 5.5, RouteId = "route-a",
                RouteDepotPartsAdded = 1, RouteDepotPartsRemoved = 4,
                RouteDepotCapacityDelta = new Dictionary<string, double> { { "Ore", -1500.25 } },
                RouteDepotInventorySlotDelta = -9, RouteDepotInventoryVolumeDelta = -600.5,
            };
            var parent = new ConfigNode("LOG");
            e.SerializeInto(parent);
            RouteEvent read = RouteEvent.DeserializeFrom(parent.GetNode(RouteEvent.NodeName), out string reject);

            Assert.Null(reject);
            Assert.Equal(RouteEventType.RouteDepotConfigurationUpdated, read.Type);
            Assert.Equal(1, read.RouteDepotPartsAdded);
            Assert.Equal(4, read.RouteDepotPartsRemoved);
            Assert.Equal(-1500.25, read.RouteDepotCapacityDelta["Ore"]);
            Assert.Equal(-9, read.RouteDepotInventorySlotDelta);
            Assert.Equal(-600.5, read.RouteDepotInventoryVolumeDelta);

            var other = new ConfigNode("LOG");
            new RouteEvent { Type = RouteEventType.RoutePaused, UT = 1, RouteId = "route-a" }.SerializeInto(other);
            ConfigNode paused = other.GetNode(RouteEvent.NodeName);
            foreach (string key in new[] { "depotPartsAdded", "depotPartsRemoved", "depotCapacity",
                         "depotInventorySlots", "depotInventoryVolume" })
                Assert.False(paused.HasValue(key), key);
        }

        [Fact]
        public void History_RendersTheDepotRow()
        {
            RouteEvent e = RouteEndpointPartAdoption.BuildDepotChangeEvent("route-a", 250.0, OwnerExample());
            var rows = RouteHistoryBuilder.Build(new List<RouteEvent>
                {
                    new RouteEvent { Type = RouteEventType.RouteDispatched, UT = 100, RouteId = "route-a", RouteCycleId = "c1" },
                    e,
                },
                "route-a", "KSC", null, _ => "Mun (orbit)", _ => "Depot", _ => null);

            Assert.Equal(2, rows.Count);
            StructureStep row = rows[1];
            Assert.Equal(250.0, row.UT);
            Assert.Equal(
                "Depot configuration updated: +2 parts, -0 parts; LiquidFuel +360, Oxidizer +440; inventory +2 slots",
                row.Label);
            Assert.Equal("-", row.Location);
            Assert.Equal("-", row.VesselName);
        }

        // ==================================================================
        // The press, over a docked composite
        // ==================================================================

        // Station 100/101/102/103 (pids 1001..1004, recorded) with a smaller module 200/201
        // docked to its port 102; the module's tank 201 holds LiquidFuel 360 / Oxidizer 440
        // and its port part 200 carries a 2-slot, 600 L inventory.
        private static RouteEndpointPartAdoption.CapturedVessel StationWithModule()
        {
            var craft = new RouteEndpointPartScopeTests.Craft()
                .Part(100u, 1001u)
                .Part(101u, 1002u, 100u)
                .Part(102u, 1003u, 101u)
                .Part(103u, 1004u, 100u)
                .Part(200u, 2001u, 102u)
                .Part(201u, 2002u, 200u)
                .Node(102u, 200u, ownRoot: 100u)
                .Node(200u, 102u, ownRoot: 200u);
            return new RouteEndpointPartAdoption.CapturedVessel
            {
                Name = "Station",
                Parts = craft.PartRecords(),
                Nodes = craft.NodeRecords(),
                Capacities = new List<PartStorageCapacity>
                {
                    Cap(resources: ("LiquidFuel", 1000)),
                    Cap(), Cap(), Cap(),
                    Cap(slots: 2, litres: 600),
                    Cap(resources: new[] { ("LiquidFuel", 360.0), ("Oxidizer", 440.0) }),
                },
            };
        }

        private static Route StationRoute()
        {
            return new RouteFixtureBuilder()
                .WithId("route-depot-0001")
                .WithName("Fuel run")
                .WithKscOrigin(true)
                .WithOrigin(new RouteEndpoint { BodyName = "Kerbin" })
                .WithStop(new RouteStop
                {
                    Endpoint = new RouteEndpoint { RootPartUId = 100u, VesselPersistentId = 10u, BodyName = "Kerbin" },
                    ConnectionKind = RouteConnectionKind.DockingPort,
                    DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                })
                .Build();
        }

        private static bool Capture(RouteEndpoint endpoint,
            out RouteEndpointPartAdoption.CapturedVessel vessel, out string reason)
        {
            reason = null;
            vessel = endpoint.RootPartUId == 100u ? StationWithModule() : null;
            if (vessel == null) reason = "no-vessel-near";
            return vessel != null;
        }

        // catches: the press reporting nothing for a module it opted in, the "before" read from
        // the whole composite instead of the scope the deliveries used (recorded station parts),
        // no history row, or a second identical press reporting the module again.
        [Fact]
        public void Press_ReportsTheModule_ThenUnchangedOnASecondPress()
        {
            Route route = StationRoute();
            Func<RouteEndpoint, HashSet<uint>> recorded = ep =>
                ep.RootPartUId == 100u ? new HashSet<uint> { 1001u, 1002u, 1003u, 1004u } : null;

            RouteEndpointPartAdoption.AdoptionResult first =
                RouteEndpointPartAdoption.AdoptCurrentParts(route, 300.0, Capture, recorded);
            string message = RouteEndpointPartAdoption.AnnounceDepotChange(route, 300.0, first);

            Assert.Equal(2, first.Change.PartsAdded);
            Assert.Equal(0, first.Change.PartsRemoved);
            Assert.Equal(2, first.Endpoints.Single(e => e.Adopted).PartsAdded);
            Assert.Equal(
                "Depot configuration updated for 'Fuel run': +2 parts (Oxidizer +440, LiquidFuel +360, inventory +2 slots +600 L)",
                message);
            Assert.Equal(new[] { message }, messages);
            RouteEvent row = Assert.Single(RouteEventLog.Events);
            Assert.Equal(RouteEventType.RouteDepotConfigurationUpdated, row.Type);
            Assert.Equal("route-depot-0001", row.RouteId);
            Assert.Equal(300.0, row.UT);
            Assert.Equal(600.0, row.RouteDepotInventoryVolumeDelta);
            Assert.Contains(logLines, l => l.Contains("[INFO][Route]") && l.Contains("Depot configuration change:")
                && l.Contains("changed=true partsAdded=2 partsRemoved=0")
                && l.Contains("capacity=[LiquidFuel:+360,Oxidizer:+440]")
                && l.Contains("inventorySlots=+2 inventoryVolume=+600")
                && l.Contains("rowWritten=true")
                && l.Contains("[stop1:+2/-0]"));

            messages.Clear();
            logLines.Clear();
            RouteEndpointPartAdoption.AdoptionResult second =
                RouteEndpointPartAdoption.AdoptCurrentParts(route, 400.0, Capture, recorded);
            string again = RouteEndpointPartAdoption.AnnounceDepotChange(route, 400.0, second);

            Assert.False(second.Change.Changed);
            Assert.Equal("Depot configuration for 'Fuel run' is unchanged", again);
            Assert.Equal(new[] { again }, messages);
            Assert.Single(RouteEventLog.Events);
            Assert.Contains(logLines, l => l.Contains("Depot configuration change:")
                && l.Contains("changed=false") && l.Contains("rowWritten=false"));
        }

        // catches: a press narrowing a never-recorded endpoint (its scope was the whole composite,
        // a larger visitor included) reporting nothing, though the visitor stopped taking cargo.
        [Fact]
        public void Press_ReportsPartsTheScopeNoLongerUses()
        {
            Route route = StationRoute();
            var craft = new RouteEndpointPartScopeTests.Craft()
                .Part(100u, 1001u)
                .Part(101u, 1002u, 100u)
                .Part(200u, 2001u, 101u)
                .Part(201u, 2002u, 200u)
                .Part(202u, 2003u, 201u)
                .Node(101u, 200u, ownRoot: 100u)
                .Node(200u, 101u, ownRoot: 200u);
            RouteEndpointPartAdoption.EndpointPartCapture capture =
                (RouteEndpoint ep, out RouteEndpointPartAdoption.CapturedVessel vessel, out string reason) =>
                {
                    reason = null;
                    vessel = new RouteEndpointPartAdoption.CapturedVessel
                    {
                        Name = "Station", Parts = craft.PartRecords(), Nodes = craft.NodeRecords(),
                        Capacities = new List<PartStorageCapacity>
                        {
                            Cap(), Cap(), Cap(), Cap(resources: ("Ore", 1500)), Cap(),
                        },
                    };
                    return true;
                };

            RouteEndpointPartAdoption.AdoptionResult result =
                RouteEndpointPartAdoption.AdoptCurrentParts(route, 50.0, capture);
            string message = RouteEndpointPartAdoption.AnnounceDepotChange(route, 50.0, result);

            Assert.Equal(0, result.Change.PartsAdded);
            Assert.Equal(3, result.Change.PartsRemoved);
            Assert.Equal("Depot configuration updated for 'Fuel run': -3 parts (Ore -1500)", message);
            Assert.Single(RouteEventLog.Events);
        }

        // catches: a press whose endpoints all fail to resolve writing a row or posting nothing.
        [Fact]
        public void Press_NothingResolved_PostsUnchangedAndWritesNoRow()
        {
            Route route = StationRoute();
            route.Stops[0].Endpoint = new RouteEndpoint { RootPartUId = 999u, VesselPersistentId = 9u };

            RouteEndpointPartAdoption.AdoptionResult result =
                RouteEndpointPartAdoption.AdoptCurrentParts(route, 60.0, Capture);
            string message = RouteEndpointPartAdoption.AnnounceDepotChange(route, 60.0, result);

            Assert.Equal("Depot configuration for 'Fuel run' is unchanged: no endpoint vessel could be read", message);
            Assert.Empty(RouteEventLog.Events);
            Assert.Null(RouteEndpointPartAdoption.AnnounceDepotChange(null, 1.0, result));
        }

        // ==================================================================
        // The confirm dialog: the dry run and its body (owner request 2026-12-12)
        // ==================================================================

        private static readonly Func<RouteEndpoint, HashSet<uint>> StationRecorded = ep =>
            ep.RootPartUId == 100u ? new HashSet<uint> { 1001u, 1002u, 1003u, 1004u } : null;

        // catches: a preview that stores the adoption, prunes an entry, writes a route event or
        // posts a message (the press would then apply on open, before the player confirms),
        // or a preview whose numbers differ from what the real press then applies.
        [Fact]
        public void Preview_GivesTheApplySummary_AndMutatesNothing()
        {
            Route route = StationRoute();
            // A stale entry no current endpoint names: a real press prunes it, a preview must not.
            var stale = new RouteEndpointAdoptedParts
            {
                EndpointRootPartUId = 777u, AdoptedUT = 5.0, PartFlightIds = new HashSet<uint> { 7u },
            };
            var stored = new List<RouteEndpointAdoptedParts> { stale };
            route.AdoptedEndpointParts = stored;

            RouteEndpointPartAdoption.AdoptionResult preview =
                RouteEndpointPartAdoption.PreviewCurrentParts(route, 300.0, Capture, StationRecorded);

            Assert.True(preview.IsPreview);
            Assert.Same(stored, route.AdoptedEndpointParts);
            Assert.Equal(new[] { stale }, route.AdoptedEndpointParts);
            Assert.Equal(new HashSet<uint> { 7u }, stale.PartFlightIds);
            Assert.Equal(5.0, stale.AdoptedUT);
            Assert.Empty(RouteEventLog.Events);
            Assert.Empty(messages);
            Assert.Equal(1, preview.PrunedCount);
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][Route]")
                && l.Contains("Endpoint part adoption preview: route=")
                && l.Contains("preview only, nothing stored"));
            Assert.DoesNotContain(logLines, l => l.Contains("Endpoint part adoption: route="));

            RouteEndpointPartAdoption.AdoptionResult applied =
                RouteEndpointPartAdoption.AdoptCurrentParts(route, 300.0, Capture, StationRecorded);

            Assert.False(applied.IsPreview);
            Assert.Equal(RouteDepotConfigurationChange.FormatLogBody(applied.Change),
                RouteDepotConfigurationChange.FormatLogBody(preview.Change));
            Assert.Equal(RouteEndpointPartAdoption.FormatConfirmBody(route.Name, applied),
                RouteEndpointPartAdoption.FormatConfirmBody(route.Name, preview));
            Assert.Equal(applied.AdoptedCount, preview.AdoptedCount);
            Assert.Equal(applied.PrunedCount, preview.PrunedCount);
            Assert.Equal(applied.Endpoints.Select(e => e.PartsAdded), preview.Endpoints.Select(e => e.PartsAdded));
            Assert.Equal(2, preview.Change.PartsAdded);
            // The real press did store (and pruned the stale entry).
            Assert.NotSame(stored, route.AdoptedEndpointParts);
            Assert.DoesNotContain(stale, route.AdoptedEndpointParts);

            // After the press a preview sees nothing left to change, and still stores nothing.
            List<RouteEndpointAdoptedParts> afterPress = route.AdoptedEndpointParts;
            double pressUT = afterPress[0].AdoptedUT;
            RouteEndpointPartAdoption.AdoptionResult again =
                RouteEndpointPartAdoption.PreviewCurrentParts(route, 900.0, Capture, StationRecorded);
            Assert.False(again.Change.Changed);
            Assert.Same(afterPress, route.AdoptedEndpointParts);
            Assert.Equal(pressUT, afterPress[0].AdoptedUT);
        }

        // catches: the dialog body losing the storage line, the owner's wording, or the hint.
        [Fact]
        public void ConfirmBody_OneEndpoint_OwnerSample()
        {
            Route route = StationRoute();
            RouteEndpointPartAdoption.AdoptionResult preview =
                RouteEndpointPartAdoption.PreviewCurrentParts(route, 300.0, Capture, StationRecorded);

            Assert.Equal(
                "Update the depot configuration of 'Fuel run'?\n" +
                "\nStation: +2 parts" +
                "\n  LiquidFuel +360, Oxidizer +440, inventory +2 slots +600 L" +
                "\n\nSmaller docked ships are added too: undock visiting ships first.",
                RouteEndpointPartAdoption.FormatConfirmBody(route.Name, preview));
        }

        private static RouteEndpointPartAdoption.EndpointAdoptionResult Adopted(
            string name, int stopIndex, DepotConfigurationChange change)
        {
            return new RouteEndpointPartAdoption.EndpointAdoptionResult
            {
                IsOrigin = stopIndex < 0, StopIndex = stopIndex, Adopted = true,
                VesselName = name, PartsAdded = change.PartsAdded, PartsRemoved = change.PartsRemoved,
                Change = change,
            };
        }

        private static DepotConfigurationChange Delta(int added, int removed,
            int slots = 0, double litres = 0.0, params (string Name, double Value)[] resources)
        {
            var c = new DepotConfigurationChange
            {
                PartsAdded = added, PartsRemoved = removed,
                InventorySlotDelta = slots, InventoryVolumeDelta = litres,
            };
            foreach (var r in resources) c.ResourceCapacityDelta[r.Name] = r.Value;
            return c;
        }

        // catches: no Total for a multi-endpoint press, an unchanged endpoint listed as a
        // change, a structural-only change hiding that it adds no storage, or a not-found
        // endpoint dropped from the list.
        [Fact]
        public void ConfirmBody_SeveralEndpoints_TotalAndNotUpdated()
        {
            var preview = new RouteEndpointPartAdoption.AdoptionResult();
            DepotConfigurationChange rover = Delta(2, 0, 2, 600.0, ("LiquidFuel", 360.0), ("Oxidizer", 440.0));
            DepotConfigurationChange station = Delta(1, 0);
            preview.Endpoints.Add(Adopted("Fuel Rover 1", -1, rover));
            preview.Endpoints.Add(Adopted("Station", 0, station));
            preview.Endpoints.Add(Adopted("Mun Base", 1, new DepotConfigurationChange()));
            preview.Endpoints.Add(new RouteEndpointPartAdoption.EndpointAdoptionResult
            {
                StopIndex = 2, Reason = "no-vessel-near",
            });
            preview.Endpoints.Add(new RouteEndpointPartAdoption.EndpointAdoptionResult
            {
                StopIndex = 3, Refused = true, VesselName = "Lander",
                Reason = RouteEndpointPartAdoption.RefusedEndpointNotAboard,
            });
            preview.AdoptedCount = 3;
            RouteDepotConfigurationChange.AddTo(preview.Change, rover);
            RouteDepotConfigurationChange.AddTo(preview.Change, station);

            Assert.Equal(
                "Update the depot configuration of 'Fuel run'?\n" +
                "\nFuel Rover 1: +2 parts" +
                "\n  LiquidFuel +360, Oxidizer +440, inventory +2 slots +600 L" +
                "\nStation: +1 part" +
                "\n  no storage" +
                "\nTotal: +3 parts" +
                "\n  LiquidFuel +360, Oxidizer +440, inventory +2 slots +600 L" +
                "\n" +
                "\nStop 3: not found" +
                "\nLander: skipped, its own parts are not aboard" +
                "\n\nSmaller docked ships are added too: undock visiting ships first.",
                RouteEndpointPartAdoption.FormatConfirmBody("Fuel run", preview));
        }

        // catches: a no-change dialog that still offers the press, or that hides the
        // endpoints it could not read.
        [Fact]
        public void ConfirmBody_NothingWouldChange()
        {
            Route route = StationRoute();
            RouteEndpointPartAdoption.AdoptCurrentParts(route, 300.0, Capture, StationRecorded);
            RouteEndpointPartAdoption.AdoptionResult preview =
                RouteEndpointPartAdoption.PreviewCurrentParts(route, 400.0, Capture, StationRecorded);
            Assert.False(preview.Change.Changed);
            Assert.Equal("Nothing would change: no new modules are docked.",
                RouteEndpointPartAdoption.FormatConfirmBody(route.Name, preview));

            route.Stops[0].Endpoint = new RouteEndpoint { RootPartUId = 999u, VesselPersistentId = 9u };
            RouteEndpointPartAdoption.AdoptionResult none =
                RouteEndpointPartAdoption.PreviewCurrentParts(route, 500.0, Capture, StationRecorded);
            Assert.Equal("Nothing would change: no endpoint could be updated.\n\nStop 1: not found",
                RouteEndpointPartAdoption.FormatConfirmBody(route.Name, none));
            Assert.Equal(RouteEndpointPartAdoption.ConfirmNoEndpointLine,
                RouteEndpointPartAdoption.FormatConfirmBody(route.Name, null));
        }

        // The reviewer's case (PR #3178): a never-recorded station with a smaller module docked.
        // Its scope already used the whole vessel, so the press moves no part, yet it stores an
        // adoption that keeps a ship docked later out.
        // catches: the dialog offering only Close (the press could no longer record the
        // configuration), the body opening with the nothing line, a row written for a press
        // that moved no part, or the "unchanged" message after a press that stored something.
        [Fact]
        public void Preview_NoRecordedSet_NoStorageChange_StillOffersTheUpdate()
        {
            Route route = StationRoute();
            Func<RouteEndpoint, HashSet<uint>> noRecorded = ep => null;

            RouteEndpointPartAdoption.AdoptionResult preview =
                RouteEndpointPartAdoption.PreviewCurrentParts(route, 300.0, Capture, noRecorded);

            Assert.False(preview.Change.Changed);
            Assert.True(preview.AdoptionsChanged);
            Assert.True(RouteEndpointPartAdoption.WouldUpdate(preview));
            Assert.Null(route.AdoptedEndpointParts);
            string body = RouteEndpointPartAdoption.FormatConfirmBody(route.Name, preview);
            Assert.False(body.StartsWith(RouteEndpointPartAdoption.ConfirmNothingLine, StringComparison.Ordinal));
            Assert.Equal(
                "Update the depot configuration of 'Fuel run'?\n" +
                "\nNo storage changes now; Update records the modules docked now as the depot configuration, so ships docked later stay out." +
                "\n\nSmaller docked ships are added too: undock visiting ships first.",
                body);
            Assert.Contains(logLines, l => l.Contains("Endpoint part adoption preview: route=")
                && l.Contains("adoptionsChanged=true"));

            RouteEndpointPartAdoption.AdoptionResult applied =
                RouteEndpointPartAdoption.AdoptCurrentParts(route, 300.0, Capture, noRecorded);
            string message = RouteEndpointPartAdoption.AnnounceDepotChange(route, 300.0, applied);

            RouteEndpointAdoptedParts entry = Assert.Single(route.AdoptedEndpointParts);
            Assert.Equal(100u, entry.EndpointRootPartUId);
            Assert.Equal(new HashSet<uint> { 100u, 101u, 102u, 103u, 200u, 201u }, entry.PartFlightIds);
            Assert.Equal("Depot configuration recorded for 'Fuel run' (no storage change)", message);
            Assert.Empty(RouteEventLog.Events);
            Assert.Contains(logLines, l => l.Contains("Depot configuration change:")
                && l.Contains("changed=false") && l.Contains("rowWritten=false") && l.Contains("adoptionsChanged=true"));

            // Pressed again later: same parts, only AdoptedUT would move, so nothing to offer.
            RouteEndpointPartAdoption.AdoptionResult again =
                RouteEndpointPartAdoption.PreviewCurrentParts(route, 900.0, Capture, noRecorded);
            Assert.False(again.AdoptionsChanged);
            Assert.False(RouteEndpointPartAdoption.WouldUpdate(again));
            Assert.Equal(RouteEndpointPartAdoption.ConfirmNothingLine,
                RouteEndpointPartAdoption.FormatConfirmBody(route.Name, again));
            Assert.Equal("Depot configuration for 'Fuel run' is unchanged",
                RouteDepotConfigurationChange.FormatScreenMessage(route.Name, again.Change, true, again.AdoptionsChanged));
        }

        // catches: the stored-adoption comparison counting AdoptedUT or entry order as a change,
        // or missing a pruned entry, a different part set or a different binding.
        [Fact]
        public void AdoptionsDiffer_IgnoresUtAndOrder_SeesPartsBindingsAndPrunes()
        {
            RouteEndpointAdoptedParts A(uint root, double ut, params uint[] ids) => new RouteEndpointAdoptedParts
            {
                EndpointRootPartUId = root, AdoptedUT = ut, PartFlightIds = new HashSet<uint>(ids),
            };
            var before = new List<RouteEndpointAdoptedParts> { A(1u, 10.0, 1u, 2u), A(5u, 10.0, 5u) };

            Assert.False(RouteEndpointPartAdoption.AdoptionsDiffer(null, new List<RouteEndpointAdoptedParts>()));
            Assert.False(RouteEndpointPartAdoption.AdoptionsDiffer(before,
                new List<RouteEndpointAdoptedParts> { A(5u, 99.0, 5u), A(1u, 99.0, 2u, 1u) }));
            Assert.True(RouteEndpointPartAdoption.AdoptionsDiffer(before,
                new List<RouteEndpointAdoptedParts> { A(1u, 10.0, 1u, 2u) }));
            Assert.True(RouteEndpointPartAdoption.AdoptionsDiffer(before,
                new List<RouteEndpointAdoptedParts> { A(1u, 10.0, 1u, 2u, 3u), A(5u, 10.0, 5u) }));
            Assert.True(RouteEndpointPartAdoption.AdoptionsDiffer(before,
                new List<RouteEndpointAdoptedParts> { A(1u, 10.0, 1u, 2u), A(6u, 10.0, 5u) }));
            Assert.True(RouteEndpointPartAdoption.AdoptionsDiffer(null, before));
        }

        // catches: the per-endpoint changes not summing to the press total.
        [Fact]
        public void AddTo_SumsEveryField()
        {
            var total = Delta(1, 0, 1, 100.0, ("Ore", 50.0));
            RouteDepotConfigurationChange.AddTo(total, Delta(2, 1, -1, 50.0, ("Ore", 25.0), ("LiquidFuel", 10.0)));
            Assert.Equal(3, total.PartsAdded);
            Assert.Equal(1, total.PartsRemoved);
            Assert.Equal(0, total.InventorySlotDelta);
            Assert.Equal(150.0, total.InventoryVolumeDelta);
            Assert.Equal(75.0, total.ResourceCapacityDelta["Ore"]);
            Assert.Equal(10.0, total.ResourceCapacityDelta["LiquidFuel"]);
            Assert.Equal("+2 parts, -1 part", RouteDepotConfigurationChange.FormatPartCounts(Delta(2, 1)));
            Assert.Null(RouteDepotConfigurationChange.FormatStorageDetails(Delta(1, 0)));
        }

        private static string ReadParsekSource(string relPath)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string full = Path.Combine(root, "Source", "Parsek", relPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "missing source file " + full);
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(full));
        }

        // catches: the button applying on the click again (no confirm), or the dialog's Update
        // applying without the rewatch refusal or before re-reading the route.
        [Fact]
        public void Button_OpensTheConfirm_AndUpdateRefusesInARewatch()
        {
            string detail = ReadParsekSource("UI/LogisticsWindowUI.Detail.cs");
            int start = detail.IndexOf("case RouteDetailSlot.UpdateParts:", StringComparison.Ordinal);
            int end = detail.IndexOf("case RouteDetailSlot.", start + 10, StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start);
            string slot = detail.Substring(start, end - start);
            Assert.Contains("pendingConfirmUpdatePartsRoute = route", slot);
            Assert.DoesNotContain("AdoptCurrentParts", slot);

            string actions = ReadParsekSource("UI/LogisticsWindowUI.Actions.cs");
            Assert.Contains("\"Confirm: Update depot configuration\"", actions);
            Assert.Contains("\"ParsekLogisticsUpdatePartsConfirm\"", actions);
            Assert.Contains("PreviewCurrentParts(route)", actions);
            Assert.Contains("RouteEndpointPartAdoption.WouldUpdate(preview)", actions);
            int apply = actions.IndexOf("private void ApplyConfirmedUpdateParts", StringComparison.Ordinal);
            Assert.True(apply >= 0);
            string body = actions.Substring(apply);
            int refuse = body.IndexOf("RewatchEditLock.RefuseEdit(\"logistics-update-parts\")", StringComparison.Ordinal);
            int lookup = body.IndexOf("RouteStore.TryGetRoute(", StringComparison.Ordinal);
            int adopt = body.IndexOf("AdoptCurrentParts(route)", StringComparison.Ordinal);
            Assert.True(refuse >= 0 && lookup > refuse && adopt > lookup,
                "ApplyConfirmedUpdateParts must refuse in a rewatch, then re-read the route, then adopt");
            Assert.True(body.IndexOf("lastLegibilityComputeRealtime = -1f", StringComparison.Ordinal) > adopt,
                "ApplyConfirmedUpdateParts must refresh the hover after the adoption");
            Assert.Contains("if (pendingConfirmUpdatePartsRoute != null) return \"logistics-update-parts\";", actions);
        }
    }
}
