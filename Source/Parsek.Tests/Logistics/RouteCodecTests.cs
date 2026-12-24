using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    [Collection("Sequential")]
    public class RouteCodecTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteCodecTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // -----------------------------------------------------------------
        // Fixture helpers
        // -----------------------------------------------------------------

        private static ConfigNode BuildStoredPartSnapshot()
        {
            // STOREDPART with nested RESOURCE + MODULE — a realistic stock
            // shape used to assert verbatim preservation.
            var snapshot = new ConfigNode("STOREDPART");
            snapshot.AddValue("partName", "smallSolarPanel");
            snapshot.AddValue("variant", "white");
            ConfigNode resourceNode = snapshot.AddNode("RESOURCE");
            resourceNode.AddValue("name", "ElectricCharge");
            resourceNode.AddValue("amount", "50");
            resourceNode.AddValue("maxAmount", "50");
            ConfigNode moduleNode = snapshot.AddNode("MODULE");
            moduleNode.AddValue("name", "ModuleDeployableSolarPanel");
            moduleNode.AddValue("deployState", "EXTENDED");
            return snapshot;
        }

        private static InventoryPayloadItem BuildPayloadItem(string hash = "8F17")
        {
            return new InventoryPayloadItem
            {
                IdentityHash = hash,
                PartName = "smallSolarPanel",
                VariantName = "white",
                Quantity = 2,
                SlotsTaken = 2,
                StoredResources = new Dictionary<string, ResourceAmount>
                {
                    {
                        "ElectricCharge",
                        new ResourceAmount { amount = 50.0, maxAmount = 50.0 }
                    }
                },
                StoredPartSnapshot = BuildStoredPartSnapshot()
            };
        }

        private static RouteEndpoint BuildKscOrigin()
        {
            return new RouteEndpoint
            {
                BodyName = "Kerbin",
                Latitude = -0.0972,
                Longitude = -74.5577,
                Altitude = 75.2,
                VesselPersistentId = 0,
                IsSurface = true
            };
        }

        private static RouteEndpoint BuildMunStopEndpoint()
        {
            return new RouteEndpoint
            {
                BodyName = "Mun",
                Latitude = 3.2001,
                Longitude = -45.1234,
                Altitude = 612.5,
                VesselPersistentId = 67890,
                IsSurface = true
            };
        }

        private static RouteSourceRef BuildSourceRef(string recId, string treeId, int order)
        {
            return new RouteSourceRef
            {
                RecordingId = recId,
                TreeId = treeId,
                TreeOrder = order,
                RecordingFormatVersion = 13,
                RecordingSchemaGeneration = 2,
                SidecarEpoch = 12,
                StartUT = 42654.0 + order * 1000.0,
                EndUT = 47000.0 + order * 1000.0,
                RouteProofHash = "93C2-" + order
            };
        }

        private static Route BuildFullyPopulatedRoute()
        {
            var stop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                SegmentIndexBefore = 1,
                DeliveryOffsetSeconds = 600.0,
                DeliveryManifest = new Dictionary<string, double>
                {
                    { "LiquidFuel", 150.0 },
                    { "Oxidizer", 183.3 }
                },
                InventoryDeliveryManifest = new List<InventoryPayloadItem>
                {
                    BuildPayloadItem()
                },
                // M3 pickup direction (mixed stop): cargo flowed BOTH ways.
                PickupManifest = new Dictionary<string, double>
                {
                    { "Ore", 42.0 },
                    { "MonoPropellant", 7.5 }
                },
                // M3 inventory pickup: exercise the populated INVENTORY_PICKUP_MANIFEST round-trip
                // (the builder leaves this null until Phase 5, but the codec node is live now).
                InventoryPickupManifest = new List<InventoryPayloadItem>
                {
                    BuildPayloadItem()
                }
            };

            return new RouteFixtureBuilder()
                .WithId("route-guid-1")
                .WithName("Mun Fuel Run")
                .WithStatus(RouteStatus.InTransit)
                .WithKscOrigin(true)
                .WithSchedule(12345.6, 43200.0)
                .WithDispatchWindow(42654.0, 0.0, 258654.0)
                .WithCurrentCycleStartUT(255000.0)
                .WithCurrentSegmentIndex(0)
                .WithPendingDeliveryUT(258654.0 + 600.0, 0)
                .WithCycleCounters(5, 0)
                .WithOrigin(BuildKscOrigin())
                .WithRecordingId("rec-1")
                .WithRecordingId("rec-2")
                .WithSourceRef(BuildSourceRef("rec-1", "tree-1", 0))
                .WithSourceRef(BuildSourceRef("rec-2", "tree-1", 1))
                .WithStop(stop)
                .WithCostManifest(new Dictionary<string, double>
                {
                    { "LiquidFuel", 155.0 },
                    { "Oxidizer", 183.3 }
                })
                .WithInventoryCostManifest(new List<InventoryPayloadItem>
                {
                    BuildPayloadItem()
                })
                .WithCadenceMultiplier(3)
                .WithDispatchPriority(2)
                .WithBackingMissionTreeId("tree-1")
                .WithExcludedIntervalKey("leg-post-undock-survivor")
                .WithExcludedIntervalKey("leg-post-undock-survivor/seg1")
                .WithExcludedIntervalKey("leg-offshoot")
                .WithDockBinding(255600.0, "rec-2")
                .WithLoopAnchorUT(255000.0)
                .WithLastObservedLoopCycleIndex(7)
                .WithLastHold(
                    RouteDispatchEvaluator.EligibilityFailureKind.FundsShort,
                    "funds-short", 1234.5, 257000.0)
                .WithLastPartialDelivery("Oxidizer 60/120; evaJetpack 0/2 (no slot)", 258000.0, "cycle-7")
                .Build();
        }

        // -----------------------------------------------------------------
        // Tests
        // -----------------------------------------------------------------

        // Route-timeline events: SendOnceArmed + CreatedUT round-trip when set
        // and stay sparse (no key on the wire) at their defaults.
        [Fact]
        public void RoundTrip_SendOnceArmedAndCreatedUT_SetAndSparse()
        {
            Route original = BuildFullyPopulatedRoute();
            original.SendOnceArmed = true;
            original.CreatedUT = 123456.789;

            var node = new ConfigNode("ROUTE");
            original.SerializeInto(node);
            Route roundTripped = Route.DeserializeFrom(node);

            Assert.True(roundTripped.SendOnceArmed);
            Assert.Equal(123456.789, roundTripped.CreatedUT);

            // Defaults write NO key so pre-field saves stay byte-identical.
            Route defaults = BuildFullyPopulatedRoute();
            var sparseNode = new ConfigNode("ROUTE");
            defaults.SerializeInto(sparseNode);
            Assert.Null(sparseNode.GetValue("sendOnceArmed"));
            Assert.Null(sparseNode.GetValue("createdUT"));

            Route sparseBack = Route.DeserializeFrom(sparseNode);
            Assert.False(sparseBack.SendOnceArmed);
            Assert.Equal(-1.0, sparseBack.CreatedUT);
        }

        // catches: any single field dropped from the codec.
        [Fact]
        public void RoundTrip_FullyPopulated()
        {
            Route original = BuildFullyPopulatedRoute();

            var node = new ConfigNode("ROUTE");
            original.SerializeInto(node);

            Route roundTripped = Route.DeserializeFrom(node);
            Assert.NotNull(roundTripped);

            // Identity
            Assert.Equal(original.Id, roundTripped.Id);
            Assert.Equal(original.Name, roundTripped.Name);
            Assert.Equal(original.RecordingIds, roundTripped.RecordingIds);

            // SourceRefs deep-equality (uses our Equals).
            Assert.Equal(original.SourceRefs.Count, roundTripped.SourceRefs.Count);
            for (int i = 0; i < original.SourceRefs.Count; i++)
                Assert.Equal(original.SourceRefs[i], roundTripped.SourceRefs[i]);

            // Endpoints + flags
            AssertEndpointsEqual(original.Origin, roundTripped.Origin);
            Assert.Equal(original.IsKscOrigin, roundTripped.IsKscOrigin);

            // Scheduling
            Assert.Equal(original.TransitDuration, roundTripped.TransitDuration);
            Assert.Equal(original.DispatchInterval, roundTripped.DispatchInterval);
            Assert.Equal(original.CadenceMultiplier, roundTripped.CadenceMultiplier);
            Assert.Equal(original.DispatchPriority, roundTripped.DispatchPriority);
            Assert.Equal(original.DispatchWindowEpochUT, roundTripped.DispatchWindowEpochUT);
            Assert.Equal(original.DispatchWindowPeriod, roundTripped.DispatchWindowPeriod);
            Assert.Equal(original.NextDispatchUT, roundTripped.NextDispatchUT);
            Assert.Equal(original.CurrentCycleStartUT, roundTripped.CurrentCycleStartUT);
            Assert.Equal(original.NextEligibilityCheckUT, roundTripped.NextEligibilityCheckUT);
            Assert.Equal(original.PendingDeliveryUT, roundTripped.PendingDeliveryUT);
            Assert.Equal(original.CurrentSegmentIndex, roundTripped.CurrentSegmentIndex);
            Assert.Equal(original.PendingStopIndex, roundTripped.PendingStopIndex);

            // Linking
            Assert.Equal(original.LinkedRouteId, roundTripped.LinkedRouteId);

            // Status
            Assert.Equal(original.Status, roundTripped.Status);
            Assert.Equal(original.PauseAfterCurrentCycle, roundTripped.PauseAfterCurrentCycle);
            Assert.Equal(original.CompletedCycles, roundTripped.CompletedCycles);
            Assert.Equal(original.SkippedCycles, roundTripped.SkippedCycles);

            // Stops
            Assert.Equal(original.Stops.Count, roundTripped.Stops.Count);
            for (int i = 0; i < original.Stops.Count; i++)
                AssertStopsEqual(original.Stops[i], roundTripped.Stops[i]);

            // Cost manifests
            AssertResourceManifestEqual(original.CostManifest, roundTripped.CostManifest);
            AssertInventoryListEqual(original.InventoryCostManifest, roundTripped.InventoryCostManifest);

            // Last hold reason (M6 hold reasons)
            Assert.Equal(original.LastHoldKind, roundTripped.LastHoldKind);
            Assert.Equal(original.LastHoldDetail, roundTripped.LastHoldDetail);
            Assert.Equal(original.LastHoldShortfall, roundTripped.LastHoldShortfall);
            Assert.Equal(original.LastHoldUT, roundTripped.LastHoldUT);

            // Last-partial-delivery report (destination-capacity gate follow-up)
            Assert.Equal(original.LastPartialDeliverySummary, roundTripped.LastPartialDeliverySummary);
            Assert.Equal(original.LastPartialDeliveryUT, roundTripped.LastPartialDeliveryUT);
            Assert.Equal(original.LastPartialDeliveryCycleId, roundTripped.LastPartialDeliveryCycleId);

            // Backing-mission definition (Phase 1)
            Assert.Equal(original.BackingMissionTreeId, roundTripped.BackingMissionTreeId);
            Assert.Equal(original.RecordedDockUT, roundTripped.RecordedDockUT);
            Assert.Equal(original.DockMemberRecordingId, roundTripped.DockMemberRecordingId);
            Assert.Equal(original.LoopAnchorUT, roundTripped.LoopAnchorUT);
            Assert.Equal(original.LastObservedLoopCycleIndex, roundTripped.LastObservedLoopCycleIndex);
            Assert.True(original.IsLoopRoute);
            Assert.True(roundTripped.IsLoopRoute);
            Assert.Equal(
                new SortedSet<string>(original.ExcludedIntervalKeys),
                new SortedSet<string>(roundTripped.ExcludedIntervalKeys));
        }

        // catches: the retired creation-time tree snapshot read or written again, or its node
        // in an old save disturbing the ids next to it. A 1.0 to 1.0.5 save carries it.
        [Fact]
        public void RetiredCreationTreeNode_LoadsIgnored_AndIsNotWrittenBack()
        {
            string Resave(ConfigNode node)
            {
                Route loaded = Route.DeserializeFrom(node);
                Assert.NotNull(loaded);
                var resaved = new ConfigNode("ROUTE");
                loaded.SerializeInto(resaved);
                return resaved.ToString();
            }

            var saved = new ConfigNode("ROUTE");
            BuildFullyPopulatedRoute().SerializeInto(saved);
            Assert.False(saved.HasNode("CREATION_TREE_RECORDINGS"));
            string withoutNode = Resave(saved);

            ConfigNode retired = saved.AddNode("CREATION_TREE_RECORDINGS");
            retired.AddValue("id", "rec-1");
            retired.AddValue("id", "rec-post-undock-survivor");
            Assert.Equal(withoutNode, Resave(saved));
        }

        // catches: EXCLUDED_INTERVALS node written for an empty set (save bloat)
        // AND an empty-definition route mistakenly rejected on load.
        [Fact]
        public void RoundTrip_EmptyBackingMissionDefinition_NoNodeAndNoReject()
        {
            // A route with NO backing-mission definition (all defaults).
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };
            var route = new RouteFixtureBuilder()
                .WithId("no-backing-route")
                .WithName("No Backing")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .Build();

            // Sanity: nothing populated the backing-mission fields.
            Assert.Empty(route.ExcludedIntervalKeys);
            Assert.False(route.IsLoopRoute);

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);

            // Empty set writes NO EXCLUDED_INTERVALS node.
            Assert.False(node.HasNode(RouteCodec.ExcludedIntervalsNode),
                "EXCLUDED_INTERVALS must be omitted when the set is empty");
            // No backing-mission scalars that are themselves optional / sparse.
            Assert.False(node.HasValue("backingMissionTreeId"),
                "backingMissionTreeId must be omitted when null");
            Assert.False(node.HasValue("dockMemberRecordingId"),
                "dockMemberRecordingId must be omitted when null");
            Assert.False(node.HasValue("lastObservedLoopCycleIndex"),
                "lastObservedLoopCycleIndex must be omitted when -1");

            // The empty definition does NOT reject the route, and loads an empty set.
            Route roundTripped = Route.DeserializeFrom(node);
            Assert.NotNull(roundTripped);
            Assert.Empty(roundTripped.ExcludedIntervalKeys);
            Assert.Null(roundTripped.BackingMissionTreeId);
            Assert.Null(roundTripped.DockMemberRecordingId);
            Assert.Equal(-1.0, roundTripped.RecordedDockUT);
            Assert.Equal(-1.0, roundTripped.LoopAnchorUT);
            Assert.Equal(-1L, roundTripped.LastObservedLoopCycleIndex);
            Assert.False(roundTripped.IsLoopRoute);
        }

        // catches: a sparse -1 cycle index written to the wire / read as non-default.
        [Fact]
        public void RoundTrip_SparseCycleIndex_DefaultMinusOne()
        {
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };
            var route = new RouteFixtureBuilder()
                .WithId("sparse-cycle-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .WithBackingMissionTreeId("tree-7")
                .WithLastObservedLoopCycleIndex(-1)
                .Build();

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Assert.False(node.HasValue("lastObservedLoopCycleIndex"),
                "lastObservedLoopCycleIndex must be omitted when -1");

            Route roundTripped = Route.DeserializeFrom(node);
            Assert.NotNull(roundTripped);
            Assert.Equal(-1L, roundTripped.LastObservedLoopCycleIndex);
            // A populated tree id still round-trips and flips IsLoopRoute.
            Assert.Equal("tree-7", roundTripped.BackingMissionTreeId);
            Assert.True(roundTripped.IsLoopRoute);
        }

        // catches (M-MIS-5 P2b): the sparse recordedOriginUndockUT key - the -1
        // default (every launch-rooted route) must write NOTHING (byte-stable
        // saves), a mid-tree-origin value must round-trip, absent must read
        // back -1.
        [Fact]
        public void RoundTrip_RecordedOriginUndockUT_SparseDefaultMinusOne()
        {
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };

            // Default (-1, launch-rooted): the key is omitted and reads back -1.
            var plainRoute = new RouteFixtureBuilder()
                .WithId("plain-origin-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .Build();
            var plainNode = new ConfigNode("ROUTE");
            plainRoute.SerializeInto(plainNode);
            Assert.False(plainNode.HasValue("recordedOriginUndockUT"),
                "recordedOriginUndockUT must be omitted at the -1 default (sparse key)");
            Route plainBack = Route.DeserializeFrom(plainNode);
            Assert.NotNull(plainBack);
            Assert.Equal(-1.0, plainBack.RecordedOriginUndockUT);

            // Mid-tree docked-origin route: the key is written and round-trips.
            var shuttleRoute = new RouteFixtureBuilder()
                .WithId("shuttle-origin-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .Build();
            shuttleRoute.RecordedOriginUndockUT = 1500.25;
            var shuttleNode = new ConfigNode("ROUTE");
            shuttleRoute.SerializeInto(shuttleNode);
            Assert.True(shuttleNode.HasValue("recordedOriginUndockUT"));
            Route shuttleBack = Route.DeserializeFrom(shuttleNode);
            Assert.NotNull(shuttleBack);
            Assert.Equal(1500.25, shuttleBack.RecordedOriginUndockUT);
        }

        // catches (plan-route-loop-start-choice.md 2.6): the sparse loop-start keys.
        // A Default route writes neither key (byte-stable saves) and reads back
        // Default / null; a Stop-start route round-trips both; an unknown kind from
        // a newer build is held as its number and written back unchanged.
        [Fact]
        public void RoundTrip_LoopStartKeys_SparseOnDefault()
        {
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };

            var plainRoute = new RouteFixtureBuilder()
                .WithId("plain-start-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .Build();
            var plainNode = new ConfigNode("ROUTE");
            plainRoute.SerializeInto(plainNode);
            Assert.False(plainNode.HasValue("startKind"));
            Assert.False(plainNode.HasValue("startWindowId"));
            Assert.False(plainNode.HasValue("endWindowId"));
            Route plainBack = Route.DeserializeFrom(plainNode);
            Assert.NotNull(plainBack);
            Assert.Equal(RouteStartKind.Default, plainBack.StartKind);
            Assert.Null(plainBack.StartWindowId);
            Assert.Null(plainBack.EndWindowId);

            var stopRoute = new RouteFixtureBuilder()
                .WithId("stop-start-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .Build();
            stopRoute.StartKind = RouteStartKind.Stop;
            stopRoute.StartWindowId = "w-depot-b";
            stopRoute.EndWindowId = "w-depot-a";
            var stopNode = new ConfigNode("ROUTE");
            stopRoute.SerializeInto(stopNode);
            Assert.Equal("1", stopNode.GetValue("startKind"));
            Assert.Equal("w-depot-b", stopNode.GetValue("startWindowId"));
            Assert.Equal("w-depot-a", stopNode.GetValue("endWindowId"));
            Route stopBack = Route.DeserializeFrom(stopNode);
            Assert.NotNull(stopBack);
            Assert.Equal(RouteStartKind.Stop, stopBack.StartKind);
            Assert.Equal("w-depot-b", stopBack.StartWindowId);
            Assert.Equal("w-depot-a", stopBack.EndWindowId);

            stopNode.SetValue("startKind", "7");
            Route newerBack = Route.DeserializeFrom(stopNode);
            Assert.NotNull(newerBack);
            Assert.Equal(7, (int)newerBack.StartKind);
            var rewritten = new ConfigNode("ROUTE");
            newerBack.SerializeInto(rewritten);
            Assert.Equal("7", rewritten.GetValue("startKind"));
        }

        // catches (M5 D3/D6): the sparse windowed-basis pair. Defaults (-1
        // anchor / false marker) must write NOTHING (pre-M5 route nodes stay
        // byte-identical); set values must round-trip; absent keys must read
        // back the defaults.
        [Fact]
        public void RoundTrip_WindowAnchorAndBasisMarker_SparseOmittedAtDefaults()
        {
            // Defaults: both keys omitted, both read back as defaults.
            Route plain = BuildLeanSingleStopRoute("m5-sparse-defaults");
            var plainNode = new ConfigNode("ROUTE");
            plain.SerializeInto(plainNode);
            Assert.False(plainNode.HasValue("windowAnchorCycleIndex"),
                "windowAnchorCycleIndex must be omitted at the -1 default");
            Assert.False(plainNode.HasValue("reaimWindowBasisEngaged"),
                "reaimWindowBasisEngaged must be omitted at the false default");
            Route plainBack = Route.DeserializeFrom(plainNode);
            Assert.NotNull(plainBack);
            Assert.Equal(-1L, plainBack.WindowAnchorCycleIndex);
            Assert.False(plainBack.ReaimWindowBasisEngaged);

            // Set values: both keys written, both round-trip.
            Route windowed = BuildLeanSingleStopRoute("m5-sparse-set");
            windowed.WindowAnchorCycleIndex = 7;
            windowed.ReaimWindowBasisEngaged = true;
            var windowedNode = new ConfigNode("ROUTE");
            windowed.SerializeInto(windowedNode);
            Assert.True(windowedNode.HasValue("windowAnchorCycleIndex"));
            Assert.True(windowedNode.HasValue("reaimWindowBasisEngaged"));
            Route windowedBack = Route.DeserializeFrom(windowedNode);
            Assert.NotNull(windowedBack);
            Assert.Equal(7L, windowedBack.WindowAnchorCycleIndex);
            Assert.True(windowedBack.ReaimWindowBasisEngaged);
        }

        // catches (warp catch-up step 1, plan 4.2): the cursor seed request lost across a
        // save (a save between an anchor-keeping reset and the next tick would then read
        // the whole old anchor's history as an owed backlog), or written when false (a
        // route node without a pending seed must stay byte-identical).
        [Fact]
        public void RoundTrip_CursorSeedPending_SparseOmittedWhenFalse()
        {
            Route plain = BuildLeanSingleStopRoute("seed-default");
            var plainNode = new ConfigNode("ROUTE");
            plain.SerializeInto(plainNode);
            Assert.False(plainNode.HasValue("cursorSeedPending"),
                "cursorSeedPending must be omitted at the false default");
            Route plainBack = Route.DeserializeFrom(plainNode);
            Assert.NotNull(plainBack);
            Assert.False(plainBack.CursorSeedPending);

            Route pending = BuildLeanSingleStopRoute("seed-set");
            pending.CursorSeedPending = true;
            var pendingNode = new ConfigNode("ROUTE");
            pending.SerializeInto(pendingNode);
            Assert.Equal("True", pendingNode.GetValue("cursorSeedPending"));
            Route pendingBack = Route.DeserializeFrom(pendingNode);
            Assert.NotNull(pendingBack);
            Assert.True(pendingBack.CursorSeedPending);

            // A second save of the loaded route writes the same key (no drift).
            var rewritten = new ConfigNode("ROUTE");
            pendingBack.SerializeInto(rewritten);
            Assert.Equal("True", rewritten.GetValue("cursorSeedPending"));
        }

        // catches: the interval of the run under way, or the launch the next one is spaced from, lost across a save, or
        // written for a route whose clock runs its own interval.
        [Fact]
        public void RoundTrip_FlownInterval_SparseOmittedWhenNone()
        {
            Route route = BuildLeanSingleStopRoute("flown-interval");
            var plain = new ConfigNode("ROUTE");
            route.SerializeInto(plain);
            Assert.False(plain.HasValue("flownIntervalSeconds") || plain.HasValue("spacedFromLaunchUT"));
            Assert.Equal(route.DispatchInterval, Route.DeserializeFrom(plain).ClockIntervalSeconds);

            route.FlownIntervalSeconds = 1234.5;
            route.SpacedFromLaunchUT = 98765.4;
            var flown = new ConfigNode("ROUTE");
            route.SerializeInto(flown);
            Assert.Equal(1234.5, Route.DeserializeFrom(flown).ClockIntervalSeconds);
            Assert.Equal(98765.4, Route.DeserializeFrom(flown).SpacedFromLaunchUT);
        }

        // catches (ROUTE-INTERBODY-SCOPE-NEVER-REACHABLE): the scope fix moved the
        // render authority off Route.DispatchWindowPeriod onto the endpoint bodies
        // WITHOUT touching the wire. An INTER-BODY route (origin Kerbin, stop Duna)
        // must still serialize the same `dispatchWindowPeriod = 0` line every
        // committed save and fixture already carries, and round-trip it. No schema
        // bump, no new key, no dropped key.
        [Fact]
        public void Serialize_InterBodyRoute_StillWritesTheZeroPeriodLine_NoSchemaMove()
        {
            Route route = BuildLeanSingleStopRoute("interbody-scope-wire");
            route.Stops[0].Endpoint = new RouteEndpoint
            {
                VesselPersistentId = route.Stops[0].Endpoint.VesselPersistentId,
                BodyName = "Duna",
                Latitude = route.Stops[0].Endpoint.Latitude,
                Longitude = route.Stops[0].Endpoint.Longitude,
                Altitude = route.Stops[0].Endpoint.Altitude,
                IsSurface = route.Stops[0].Endpoint.IsSurface,
            };
            Assert.Equal(0.0, route.DispatchWindowPeriod);

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            string text = node.ToString().Replace("\r\n", "\n");

            Assert.Contains("dispatchWindowPeriod = 0", text);
            Assert.Single(
                System.Text.RegularExpressions.Regex.Matches(text, "dispatchWindowPeriod"));
            Assert.Contains("bodyName = Duna", text);

            Route back = Route.DeserializeFrom(node);
            Assert.NotNull(back);
            Assert.Equal(0.0, back.DispatchWindowPeriod);
            Assert.Equal("Kerbin", back.Origin.BodyName);
            Assert.Equal("Duna", back.Stops[0].Endpoint.BodyName);
        }

        // catches (M2, plan D7): the sparse isHarvestOrigin key - false (every
        // pre-M2 route) must write NOTHING (byte-stable saves), true must
        // round-trip, absent must read back false.
        [Fact]
        public void RoundTrip_HarvestCaps_SparseNodes()
        {
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "Ore", 75.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };
            Route plain = new RouteFixtureBuilder().WithId("plain").WithOrigin(BuildKscOrigin())
                .WithStop(leanStop).Build();
            var plainNode = new ConfigNode("ROUTE");
            plain.SerializeInto(plainNode);
            Assert.False(plainNode.HasNode(RouteCodec.HarvestCapNode));
            Assert.Null(Route.DeserializeFrom(plainNode).HarvestCaps);

            Route capped = new RouteFixtureBuilder().WithId("capped").WithOrigin(BuildKscOrigin())
                .WithStop(leanStop).Build();
            capped.HarvestCaps = new List<HarvestCapEntry>
            {
                new HarvestCapEntry { Resource = "Ore", Recorded = 100.0, Cap = 75.25 },
                new HarvestCapEntry { Resource = "LiquidFuel", Recorded = 9.5, Cap = 0.0 }
            };
            var node = new ConfigNode("ROUTE");
            capped.SerializeInto(node);
            Route back = Route.DeserializeFrom(node);

            Assert.Equal(2, back.HarvestCaps.Count);
            Assert.Equal("Ore", back.HarvestCaps[0].Resource);
            Assert.Equal(100.0, back.HarvestCaps[0].Recorded);
            Assert.Equal(75.25, back.HarvestCaps[0].Cap);
            Assert.Equal("LiquidFuel", back.HarvestCaps[1].Resource);
            Assert.Equal(0.0, back.HarvestCaps[1].Cap);
        }

        [Fact]
        public void RoundTrip_IsHarvestOrigin_SparseKey()
        {
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "Ore", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };

            // Default (false): the key is omitted and reads back false.
            var plainRoute = new RouteFixtureBuilder()
                .WithId("plain-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .Build();
            var plainNode = new ConfigNode("ROUTE");
            plainRoute.SerializeInto(plainNode);
            Assert.False(plainNode.HasValue("isHarvestOrigin"),
                "isHarvestOrigin must be omitted when false (sparse key)");
            Route plainBack = Route.DeserializeFrom(plainNode);
            Assert.NotNull(plainBack);
            Assert.False(plainBack.IsHarvestOrigin);

            // Harvest origin: the key is written and round-trips true.
            var harvestRoute = new RouteFixtureBuilder()
                .WithId("harvest-route")
                .WithHarvestOrigin()
                .WithOrigin(new RouteEndpoint
                {
                    VesselPersistentId = 0,
                    BodyName = "Minmus",
                    Latitude = 10.0,
                    Longitude = 20.0,
                    Altitude = 30.0,
                    IsSurface = true
                })
                .WithStop(leanStop)
                .Build();
            var harvestNode = new ConfigNode("ROUTE");
            harvestRoute.SerializeInto(harvestNode);
            Assert.True(harvestNode.HasValue("isHarvestOrigin"));
            Route harvestBack = Route.DeserializeFrom(harvestNode);
            Assert.NotNull(harvestBack);
            Assert.True(harvestBack.IsHarvestOrigin);
            Assert.Equal("Minmus", harvestBack.Origin.BodyName);
            Assert.Equal(0u, harvestBack.Origin.VesselPersistentId);
        }

        private static Route BuildLeanKscRoute(string id)
        {
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };
            return new RouteFixtureBuilder()
                .WithId(id)
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .WithBackingMissionTreeId("tree-9")
                .Build();
        }

        // catches: an old save's route money keys (the Space Center dispatch cost and
        // the owed recovery-credit marker) being read back or written again. Supply
        // routes carry no money (todo LOGISTICS-WITHOUT-MONEY): the keys load as
        // ignored and the next save drops them.
        [Fact]
        public void LegacyMoneyKeys_IgnoredOnRead_NeverWritten()
        {
            var node = new ConfigNode("ROUTE");
            BuildLeanKscRoute("legacy-money-route").SerializeInto(node);
            Assert.False(node.HasValue("kscDispatchFundsCost"));
            Assert.False(node.HasValue("pendingRecoveryCreditCycleId"));
            Assert.False(node.HasValue("pendingRecoveryCreditDispatchUT"));

            node.AddValue("kscDispatchFundsCost", "5000");
            node.AddValue("pendingRecoveryCreditCycleId", "cycle-4");
            node.AddValue("pendingRecoveryCreditDispatchUT", "123456.5");

            Route loaded = Route.DeserializeFrom(node);
            Assert.NotNull(loaded);
            Assert.Equal("legacy-money-route", loaded.Id);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") && l.Contains("[Route]"));

            var resaved = new ConfigNode("ROUTE");
            loaded.SerializeInto(resaved);
            Assert.False(resaved.HasValue("kscDispatchFundsCost"));
            Assert.False(resaved.HasValue("pendingRecoveryCreditCycleId"));
            Assert.False(resaved.HasValue("pendingRecoveryCreditDispatchUT"));
        }

        // catches: an old save's FundsShort hold failing to load. The hold kind stays
        // a defined member so a held route and its RouteHeld rows read back unchanged.
        [Fact]
        public void LegacyFundsShortHoldKind_StillLoads()
        {
            var node = new ConfigNode("ROUTE");
            BuildLeanKscRoute("legacy-funds-hold-route").SerializeInto(node);
            node.AddValue("lastHoldKind", "FundsShort");
            node.AddValue("lastHoldDetail", "funds-short");
            node.AddValue("lastHoldShortfall", "750");
            node.AddValue("lastHoldUT", "1150");

            Route loaded = Route.DeserializeFrom(node);

            Assert.NotNull(loaded);
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.FundsShort, loaded.LastHoldKind);
            Assert.Equal("funds-short", loaded.LastHoldDetail);
            Assert.Equal(750.0, loaded.LastHoldShortfall);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") && l.Contains("lastHoldKind"));
        }

        // catches: the cadence multiplier (Phase 6) not round-tripping, or the
        // sparse default (N=1) being written to / read off the wire as non-default.
        [Fact]
        public void RoundTrip_CadenceMultiplier_SparseDefaultOne()
        {
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };

            // N == 1 (default) writes NO cadenceMultiplier value and loads back 1.
            var defaultRoute = new RouteFixtureBuilder()
                .WithId("cadence-default-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .WithCadenceMultiplier(1)
                .Build();
            var defNode = new ConfigNode("ROUTE");
            defaultRoute.SerializeInto(defNode);
            Assert.False(defNode.HasValue("cadenceMultiplier"),
                "cadenceMultiplier must be omitted when 1 (the floor / default)");
            Route defLoaded = Route.DeserializeFrom(defNode);
            Assert.NotNull(defLoaded);
            Assert.Equal(1, defLoaded.CadenceMultiplier);

            // N > 1 round-trips exactly.
            var raisedRoute = new RouteFixtureBuilder()
                .WithId("cadence-raised-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .WithCadenceMultiplier(4)
                .Build();
            var raisedNode = new ConfigNode("ROUTE");
            raisedRoute.SerializeInto(raisedNode);
            Assert.True(raisedNode.HasValue("cadenceMultiplier"),
                "cadenceMultiplier must be written when > 1");
            Route raisedLoaded = Route.DeserializeFrom(raisedNode);
            Assert.NotNull(raisedLoaded);
            Assert.Equal(4, raisedLoaded.CadenceMultiplier);
        }

        // catches: the dispatch priority (M1, D8) not round-tripping, or the
        // sparse default (0) being written to / read off the wire as non-default.
        [Fact]
        public void RoundTrip_DispatchPriority_SparseDefaultZero()
        {
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };

            // priority == 0 (default) writes NO dispatchPriority value and loads back 0.
            var defaultRoute = new RouteFixtureBuilder()
                .WithId("priority-default-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .WithDispatchPriority(0)
                .Build();
            var defNode = new ConfigNode("ROUTE");
            defaultRoute.SerializeInto(defNode);
            Assert.False(defNode.HasValue("dispatchPriority"),
                "dispatchPriority must be omitted when 0 (the floor / default)");
            Route defLoaded = Route.DeserializeFrom(defNode);
            Assert.NotNull(defLoaded);
            Assert.Equal(0, defLoaded.DispatchPriority);

            // priority > 0 round-trips exactly.
            var raisedRoute = new RouteFixtureBuilder()
                .WithId("priority-raised-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .WithDispatchPriority(3)
                .Build();
            var raisedNode = new ConfigNode("ROUTE");
            raisedRoute.SerializeInto(raisedNode);
            Assert.True(raisedNode.HasValue("dispatchPriority"),
                "dispatchPriority must be written when > 0");
            Route raisedLoaded = Route.DeserializeFrom(raisedNode);
            Assert.NotNull(raisedLoaded);
            Assert.Equal(3, raisedLoaded.DispatchPriority);
        }

        // M4c Phase C1 (plan D12 / OQ8): the round-trip linking alternation cursor
        // round-trips, and its 0 default is sparse (omitted) so an unlinked / pre-M4c
        // route writes NOTHING new and is byte-identical.
        // catches: LastConsumedPartnerCycle not persisting (alternation state lost
        // across save/reload), or the sparse 0 default being written and bloating an
        // unlinked route's save.
        [Fact]
        public void RoundTrip_LastConsumedPartnerCycle_SparseDefaultZero()
        {
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };

            // Unlinked route at the 0 default: writes NO lastConsumedPartnerCycle
            // value AND no linkedRouteId -> byte-identical to a pre-M4c route.
            var defaultRoute = new RouteFixtureBuilder()
                .WithId("partner-default-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .Build();
            var defNode = new ConfigNode("ROUTE");
            defaultRoute.SerializeInto(defNode);
            Assert.False(defNode.HasValue("lastConsumedPartnerCycle"),
                "lastConsumedPartnerCycle must be omitted when 0 (the default)");
            Assert.False(defNode.HasValue("linkedRouteId"),
                "an unlinked route writes no linkedRouteId");
            Route defLoaded = Route.DeserializeFrom(defNode);
            Assert.NotNull(defLoaded);
            Assert.Equal(0, defLoaded.LastConsumedPartnerCycle);
            Assert.Null(defLoaded.LinkedRouteId);

            // A linked route mid-alternation round-trips both the link and the cursor.
            var linkedRoute = new RouteFixtureBuilder()
                .WithId("partner-linked-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .WithLinkedRouteId("partner-other-route")
                .WithLastConsumedPartnerCycle(5)
                .Build();
            var linkedNode = new ConfigNode("ROUTE");
            linkedRoute.SerializeInto(linkedNode);
            Assert.True(linkedNode.HasValue("lastConsumedPartnerCycle"),
                "lastConsumedPartnerCycle must be written when non-zero");
            Route linkedLoaded = Route.DeserializeFrom(linkedNode);
            Assert.NotNull(linkedLoaded);
            Assert.Equal("partner-other-route", linkedLoaded.LinkedRouteId);
            Assert.Equal(5, linkedLoaded.LastConsumedPartnerCycle);
        }

        // catches: a hand-edited save with a negative dispatch priority landing a
        // sub-floor value instead of being clamped up to 0 on load.
        [Fact]
        public void Load_NegativeDispatchPriority_ClampedToZero()
        {
            var node = new ConfigNode("ROUTE");
            node.AddValue("id", "bad-priority-route");
            node.AddValue("status", "Active");
            node.AddValue("dispatchPriority", "-3");
            ConfigNode origin = node.AddNode(RouteCodec.OriginNode);
            origin.AddValue("bodyName", "Kerbin");
            origin.AddValue("latitude", "0");
            origin.AddValue("longitude", "0");
            origin.AddValue("altitude", "0");
            origin.AddValue("vesselPersistentId", "0");
            origin.AddValue("isSurface", "True");
            ConfigNode stop = node.AddNode(RouteCodec.StopNode);
            ConfigNode endpoint = stop.AddNode(RouteCodec.EndpointNode);
            endpoint.AddValue("bodyName", "Mun");
            endpoint.AddValue("latitude", "0");
            endpoint.AddValue("longitude", "0");
            endpoint.AddValue("altitude", "0");
            endpoint.AddValue("vesselPersistentId", "12345");
            endpoint.AddValue("isSurface", "True");
            stop.AddValue("connectionKind", "DockingPort");
            stop.AddValue("segmentIndexBefore", "0");
            stop.AddValue("deliveryOffsetSeconds", "0");

            Route route = Route.DeserializeFrom(node);
            Assert.NotNull(route);
            Assert.Equal(0, route.DispatchPriority);
        }

        // catches (ROUTE-HOLD-SHORTFALL-DROPPED): an OriginLacksCargo hold's measured
        // shortfall not surviving save/load. The evaluator used to hardcode 0.0 for
        // this kind, which the codec's sparse "> 0.0" rule then omitted - so the
        // number was invisible in the save as well as in the UI. With the gate's
        // amount threaded through, the key must be written AND read back exactly.
        [Fact]
        public void RoundTrip_OriginLacksCargoShortfall_Persists()
        {
            var stop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };
            var route = new RouteFixtureBuilder()
                .WithId("cargo-hold-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(stop)
                .WithLastHold(
                    RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo,
                    "source:90564594:B:LiquidFuel", 108.79999999999706, 257000.0)
                .Build();

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);

            Assert.True(node.HasValue("lastHoldShortfall"),
                "a measured cargo shortfall must be written (the sparse rule only drops 0)");

            Route roundTripped = Route.DeserializeFrom(node);

            Assert.NotNull(roundTripped);
            Assert.Equal(
                RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo,
                roundTripped.LastHoldKind);
            Assert.Equal("source:90564594:B:LiquidFuel", roundTripped.LastHoldDetail);
            Assert.Equal(108.79999999999706, roundTripped.LastHoldShortfall);
            Assert.Equal(257000.0, roundTripped.LastHoldUT);
        }

        // catches (M6 hold reasons): a never-held route writing any of the four
        // sparse lastHold* keys (save bloat on every healthy route).
        [Fact]
        public void Defaults_WriteNoHoldKeys()
        {
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };
            var route = new RouteFixtureBuilder()
                .WithId("no-hold-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .Build();
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.None, route.LastHoldKind);

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);

            Assert.False(node.HasValue("lastHoldKind"),
                "lastHoldKind must be omitted when None (the default)");
            Assert.False(node.HasValue("lastHoldDetail"),
                "lastHoldDetail must be omitted when null");
            Assert.False(node.HasValue("lastHoldShortfall"),
                "lastHoldShortfall must be omitted when 0");
            Assert.False(node.HasValue("lastHoldUT"),
                "lastHoldUT must be omitted when -1");
            // Same sparse convention for the last-partial-delivery report.
            Assert.False(node.HasValue("lastPartialDeliverySummary"),
                "lastPartialDeliverySummary must be omitted when null");
            Assert.False(node.HasValue("lastPartialDeliveryUT"),
                "lastPartialDeliveryUT must be omitted when -1");
            Assert.False(node.HasValue("lastPartialDeliveryCycleId"),
                "lastPartialDeliveryCycleId must be omitted when null");
        }

        // catches (M6 hold reasons): a pre-M6 save shape (no lastHold* keys)
        // loading anything other than the None / null / 0 / -1 defaults.
        [Fact]
        public void MissingHoldKeys_ReadAsDefaults()
        {
            var node = new ConfigNode("ROUTE");
            node.AddValue("id", "pre-m6-route");
            node.AddValue("status", "Active");
            ConfigNode origin = node.AddNode(RouteCodec.OriginNode);
            origin.AddValue("bodyName", "Kerbin");
            origin.AddValue("latitude", "0");
            origin.AddValue("longitude", "0");
            origin.AddValue("altitude", "0");
            origin.AddValue("vesselPersistentId", "0");
            origin.AddValue("isSurface", "True");
            ConfigNode stop = node.AddNode(RouteCodec.StopNode);
            ConfigNode endpoint = stop.AddNode(RouteCodec.EndpointNode);
            endpoint.AddValue("bodyName", "Mun");
            endpoint.AddValue("latitude", "0");
            endpoint.AddValue("longitude", "0");
            endpoint.AddValue("altitude", "0");
            endpoint.AddValue("vesselPersistentId", "12345");
            endpoint.AddValue("isSurface", "True");
            stop.AddValue("connectionKind", "DockingPort");
            stop.AddValue("segmentIndexBefore", "0");
            stop.AddValue("deliveryOffsetSeconds", "0");

            Route route = Route.DeserializeFrom(node);

            Assert.NotNull(route);
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.None, route.LastHoldKind);
            Assert.Null(route.LastHoldDetail);
            Assert.Equal(0.0, route.LastHoldShortfall);
            Assert.Equal(-1.0, route.LastHoldUT);
        }

        // catches (M6 hold reasons): an unknown lastHoldKind string (future enum
        // value) throwing or loading a wrong kind instead of warn-and-None.
        [Fact]
        public void UnknownHoldKind_MapsToNone_WithWarn()
        {
            var node = new ConfigNode("ROUTE");
            node.AddValue("id", "weird-hold-route");
            node.AddValue("status", "Active");
            node.AddValue("lastHoldKind", "SomeFutureHoldKind");
            node.AddValue("lastHoldDetail", "whatever");
            ConfigNode origin = node.AddNode(RouteCodec.OriginNode);
            origin.AddValue("bodyName", "Kerbin");
            origin.AddValue("latitude", "0");
            origin.AddValue("longitude", "0");
            origin.AddValue("altitude", "0");
            origin.AddValue("vesselPersistentId", "0");
            origin.AddValue("isSurface", "True");
            ConfigNode stop = node.AddNode(RouteCodec.StopNode);
            ConfigNode endpoint = stop.AddNode(RouteCodec.EndpointNode);
            endpoint.AddValue("bodyName", "Mun");
            endpoint.AddValue("latitude", "0");
            endpoint.AddValue("longitude", "0");
            endpoint.AddValue("altitude", "0");
            endpoint.AddValue("vesselPersistentId", "12345");
            endpoint.AddValue("isSurface", "True");
            stop.AddValue("connectionKind", "DockingPort");
            stop.AddValue("segmentIndexBefore", "0");
            stop.AddValue("deliveryOffsetSeconds", "0");

            Route route = Route.DeserializeFrom(node);

            Assert.NotNull(route);
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.None, route.LastHoldKind);
            // The detail token still loads (it is independent of the kind parse).
            Assert.Equal("whatever", route.LastHoldDetail);
            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") &&
                l.Contains("[Route]") &&
                l.Contains("SomeFutureHoldKind") &&
                l.Contains("weird-hold-route"));
        }

        // catches: a hand-edited save with a 0 / negative cadence multiplier
        // landing a sub-floor value instead of being clamped up to 1 on load.
        [Fact]
        public void Load_SubFloorCadenceMultiplier_ClampedToOne()
        {
            var node = new ConfigNode("ROUTE");
            node.AddValue("id", "bad-cadence-route");
            node.AddValue("status", "Active");
            node.AddValue("cadenceMultiplier", "0");
            ConfigNode origin = node.AddNode(RouteCodec.OriginNode);
            origin.AddValue("bodyName", "Kerbin");
            origin.AddValue("latitude", "0");
            origin.AddValue("longitude", "0");
            origin.AddValue("altitude", "0");
            origin.AddValue("vesselPersistentId", "0");
            origin.AddValue("isSurface", "True");
            ConfigNode stop = node.AddNode(RouteCodec.StopNode);
            ConfigNode endpoint = stop.AddNode(RouteCodec.EndpointNode);
            endpoint.AddValue("bodyName", "Mun");
            endpoint.AddValue("latitude", "0");
            endpoint.AddValue("longitude", "0");
            endpoint.AddValue("altitude", "0");
            endpoint.AddValue("vesselPersistentId", "12345");
            endpoint.AddValue("isSurface", "True");
            stop.AddValue("connectionKind", "DockingPort");
            stop.AddValue("segmentIndexBefore", "0");
            stop.AddValue("deliveryOffsetSeconds", "0");

            Route route = Route.DeserializeFrom(node);
            Assert.NotNull(route);
            Assert.Equal(1, route.CadenceMultiplier);
        }

        // catches: an old-save node with no backing-mission keys failing to load
        // or loading non-default backing-mission state.
        [Fact]
        public void Load_OldSaveWithoutBackingMission_GracefulDefault()
        {
            // Hand-author a pre-backing-mission ROUTE node (valid origin + stop,
            // no backing-mission keys at all).
            var node = new ConfigNode("ROUTE");
            node.AddValue("id", "old-save-route");
            node.AddValue("status", "Active");
            ConfigNode origin = node.AddNode(RouteCodec.OriginNode);
            origin.AddValue("bodyName", "Kerbin");
            origin.AddValue("latitude", "0");
            origin.AddValue("longitude", "0");
            origin.AddValue("altitude", "0");
            origin.AddValue("vesselPersistentId", "0");
            origin.AddValue("isSurface", "True");
            ConfigNode stop = node.AddNode(RouteCodec.StopNode);
            ConfigNode endpoint = stop.AddNode(RouteCodec.EndpointNode);
            endpoint.AddValue("bodyName", "Mun");
            endpoint.AddValue("latitude", "0");
            endpoint.AddValue("longitude", "0");
            endpoint.AddValue("altitude", "0");
            endpoint.AddValue("vesselPersistentId", "12345");
            endpoint.AddValue("isSurface", "True");
            stop.AddValue("connectionKind", "DockingPort");
            stop.AddValue("segmentIndexBefore", "0");
            stop.AddValue("deliveryOffsetSeconds", "0");

            Route route = Route.DeserializeFrom(node);

            Assert.NotNull(route);
            Assert.Null(route.BackingMissionTreeId);
            Assert.Empty(route.ExcludedIntervalKeys);
            Assert.Null(route.DockMemberRecordingId);
            Assert.Equal(-1.0, route.RecordedDockUT);
            Assert.Equal(-1.0, route.LoopAnchorUT);
            Assert.Equal(-1L, route.LastObservedLoopCycleIndex);
            // No cadenceMultiplier key on an old save -> the floor (1).
            Assert.Equal(1, route.CadenceMultiplier);
            // No dispatchPriority key on an old save -> the floor (0).
            Assert.Equal(0, route.DispatchPriority);
            Assert.False(route.IsLoopRoute);
        }

        // catches (LST-2): the pre-missing baseline not round-tripping, OR the
        // sparse default (Active) being written to / read off the wire as
        // non-default. A MissingSourceRecording route that remembers a deliberate
        // Paused baseline must keep it across a save/reload so recovery comes back
        // Paused, not Active.
        [Fact]
        public void RoundTrip_PreMissingStatus_SparseAndPaused()
        {
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };

            // Default (Active) pre-missing baseline writes NO value and loads Active.
            var defaultRoute = new RouteFixtureBuilder()
                .WithId("premissing-default-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .Build();
            Assert.Equal(RouteStatus.Active, defaultRoute.PreMissingStatus);
            var defNode = new ConfigNode("ROUTE");
            defaultRoute.SerializeInto(defNode);
            Assert.False(defNode.HasValue("preMissingStatus"),
                "preMissingStatus must be omitted when Active (the sentinel default)");
            Route defLoaded = Route.DeserializeFrom(defNode);
            Assert.NotNull(defLoaded);
            Assert.Equal(RouteStatus.Active, defLoaded.PreMissingStatus);

            // A route parked in MissingSourceRecording that remembers a deliberate
            // Paused baseline round-trips both fields exactly.
            var missingRoute = new RouteFixtureBuilder()
                .WithId("premissing-paused-route")
                .WithStatus(RouteStatus.MissingSourceRecording)
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .Build();
            missingRoute.PreMissingStatus = RouteStatus.Paused;
            var missingNode = new ConfigNode("ROUTE");
            missingRoute.SerializeInto(missingNode);
            Assert.True(missingNode.HasValue("preMissingStatus"),
                "preMissingStatus must be written when not Active");
            Assert.Equal("Paused", missingNode.GetValue("preMissingStatus"));
            Route missingLoaded = Route.DeserializeFrom(missingNode);
            Assert.NotNull(missingLoaded);
            Assert.Equal(RouteStatus.MissingSourceRecording, missingLoaded.Status);
            Assert.Equal(RouteStatus.Paused, missingLoaded.PreMissingStatus);
        }

        // catches (LST-2): an old save with no preMissingStatus key loading a
        // non-default baseline instead of the Active sentinel.
        [Fact]
        public void Load_OldSaveWithoutPreMissingStatus_DefaultsActive()
        {
            var node = new ConfigNode("ROUTE");
            node.AddValue("id", "old-no-premissing-route");
            node.AddValue("status", "Paused");
            ConfigNode origin = node.AddNode(RouteCodec.OriginNode);
            origin.AddValue("bodyName", "Kerbin");
            origin.AddValue("latitude", "0");
            origin.AddValue("longitude", "0");
            origin.AddValue("altitude", "0");
            origin.AddValue("vesselPersistentId", "0");
            origin.AddValue("isSurface", "True");
            ConfigNode stop = node.AddNode(RouteCodec.StopNode);
            ConfigNode endpoint = stop.AddNode(RouteCodec.EndpointNode);
            endpoint.AddValue("bodyName", "Mun");
            endpoint.AddValue("latitude", "0");
            endpoint.AddValue("longitude", "0");
            endpoint.AddValue("altitude", "0");
            endpoint.AddValue("vesselPersistentId", "12345");
            endpoint.AddValue("isSurface", "True");
            stop.AddValue("connectionKind", "DockingPort");
            stop.AddValue("segmentIndexBefore", "0");
            stop.AddValue("deliveryOffsetSeconds", "0");

            Route route = Route.DeserializeFrom(node);

            Assert.NotNull(route);
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.Equal(RouteStatus.Active, route.PreMissingStatus);
        }

        // catches: codec writing noisy empties that bloat saves.
        [Fact]
        public void RoundTrip_Lean_NoSpuriousNodes()
        {
            // Minimum shape: Active status, single stop with NO inventory manifest,
            // all nullable scalars null, no linked route, no cost manifests.
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                // InventoryDeliveryManifest intentionally null.
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };

            var route = new RouteFixtureBuilder()
                .WithId("lean-route")
                .WithName("Lean")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .Build();
            // Explicitly NOT calling WithCurrentCycleStartUT / NextEligibilityCheckUT /
            // PendingDeliveryUT — those stay null.

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);

            // No optional UT scalars on the wire.
            Assert.False(node.HasValue("currentCycleStartUT"),
                "currentCycleStartUT must be omitted when null");
            Assert.False(node.HasValue("nextEligibilityCheckUT"),
                "nextEligibilityCheckUT must be omitted when null");
            Assert.False(node.HasValue("pendingDeliveryUT"),
                "pendingDeliveryUT must be omitted when null");

            // No empty INVENTORY_DELIVERY_MANIFEST under STOP.
            ConfigNode stopNode = node.GetNode(RouteCodec.StopNode);
            Assert.NotNull(stopNode);
            Assert.False(stopNode.HasNode(RouteCodec.InventoryDeliveryManifestNode),
                "INVENTORY_DELIVERY_MANIFEST must be omitted when empty/null");

            // No top-level cost manifests either.
            Assert.False(node.HasNode(RouteCodec.CostManifestNode),
                "COST_MANIFEST must be omitted when empty/null");
            Assert.False(node.HasNode(RouteCodec.InventoryCostManifestNode),
                "INVENTORY_COST_MANIFEST must be omitted when empty/null");
        }

        // catches (M3, plan D8/D9): a stop carrying a PICKUP_MANIFEST not
        // round-tripping its load amounts. The pickup direction is the sign-flip
        // mirror of delivery, written as a sparse PICKUP_MANIFEST node.
        [Fact]
        public void RoundTrip_PickupManifest_Preserved()
        {
            var pickupStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                // A pure-pickup stop: nothing delivered, cargo loaded FROM the endpoint.
                DeliveryManifest = null,
                PickupManifest = new Dictionary<string, double>
                {
                    { "Ore", 120.0 },
                    { "LiquidFuel", 33.5 }
                },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };
            var route = new RouteFixtureBuilder()
                .WithId("pickup-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(pickupStop)
                .Build();

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);

            // The PICKUP_MANIFEST node lands under the STOP.
            ConfigNode stopNode = node.GetNode(RouteCodec.StopNode);
            Assert.NotNull(stopNode);
            Assert.True(stopNode.HasNode(RouteCodec.PickupManifestNode),
                "PICKUP_MANIFEST must be written when the pickup manifest is non-empty");

            Route roundTripped = Route.DeserializeFrom(node);
            Assert.NotNull(roundTripped);
            Assert.Single(roundTripped.Stops);
            RouteStop back = roundTripped.Stops[0];
            Assert.NotNull(back.PickupManifest);
            Assert.Equal(2, back.PickupManifest.Count);
            Assert.Equal(120.0, back.PickupManifest["Ore"]);
            Assert.Equal(33.5, back.PickupManifest["LiquidFuel"]);
            // Empty/absent delivery manifest still reads back null (no lazy alloc).
            Assert.Null(back.DeliveryManifest);
        }

        // catches (M3, plan D8/D9 sparse omission): an empty/null pickup manifest
        // on a delivery-only stop writing a spurious PICKUP_MANIFEST /
        // INVENTORY_PICKUP_MANIFEST node (save bloat) OR round-tripping to a
        // non-null empty manifest. A pre-M3 / delivery-only route must write
        // NOTHING new and read back null.
        [Fact]
        public void RoundTrip_EmptyPickupManifest_OmittedAndNull()
        {
            var deliveryOnlyStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                // No pickup in EITHER direction (pure delivery, the pre-M3 shape).
                PickupManifest = null,
                InventoryPickupManifest = null,
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };
            var route = new RouteFixtureBuilder()
                .WithId("delivery-only-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(deliveryOnlyStop)
                .Build();

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);

            ConfigNode stopNode = node.GetNode(RouteCodec.StopNode);
            Assert.NotNull(stopNode);
            Assert.False(stopNode.HasNode(RouteCodec.PickupManifestNode),
                "PICKUP_MANIFEST must be omitted when the pickup manifest is empty/null");
            Assert.False(stopNode.HasNode(RouteCodec.InventoryPickupManifestNode),
                "INVENTORY_PICKUP_MANIFEST must be omitted when empty/null");

            Route roundTripped = Route.DeserializeFrom(node);
            Assert.NotNull(roundTripped);
            Assert.Single(roundTripped.Stops);
            RouteStop back = roundTripped.Stops[0];
            Assert.Null(back.PickupManifest);
            Assert.Null(back.InventoryPickupManifest);
            // Delivery side unaffected.
            Assert.NotNull(back.DeliveryManifest);
            Assert.Equal(100.0, back.DeliveryManifest["LiquidFuel"]);
        }

        // catches (M3, plan D8): an empty (non-null but zero-count) pickup
        // dictionary leaking a PICKUP_MANIFEST node. SerializeFlatResourceManifest
        // skips a zero-count manifest, so this must behave like null.
        [Fact]
        public void RoundTrip_ZeroCountPickupManifest_OmittedAndNull()
        {
            var stop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                PickupManifest = new Dictionary<string, double>(),
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };
            var route = new RouteFixtureBuilder()
                .WithId("zero-pickup-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(stop)
                .Build();

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);

            ConfigNode stopNode = node.GetNode(RouteCodec.StopNode);
            Assert.NotNull(stopNode);
            Assert.False(stopNode.HasNode(RouteCodec.PickupManifestNode),
                "PICKUP_MANIFEST must be omitted when the manifest is zero-count");

            Route roundTripped = Route.DeserializeFrom(node);
            Assert.NotNull(roundTripped);
            Assert.Null(roundTripped.Stops[0].PickupManifest);
        }

        // catches: an accidental canonicalization that drifts payload identity hashes.
        [Fact]
        public void StoredPartSnapshot_PreservedVerbatim()
        {
            InventoryPayloadItem item = BuildPayloadItem();
            string before = item.StoredPartSnapshot.ToString();

            var stop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                InventoryDeliveryManifest = new List<InventoryPayloadItem> { item },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };

            var route = new RouteFixtureBuilder()
                .WithId("verbatim-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(stop)
                .Build();

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route roundTripped = Route.DeserializeFrom(node);

            Assert.NotNull(roundTripped);
            Assert.Single(roundTripped.Stops);
            Assert.NotNull(roundTripped.Stops[0].InventoryDeliveryManifest);
            Assert.Single(roundTripped.Stops[0].InventoryDeliveryManifest);
            ConfigNode after = roundTripped.Stops[0].InventoryDeliveryManifest[0].StoredPartSnapshot;
            Assert.NotNull(after);
            Assert.Equal(before, after.ToString());
        }

        // catches: the stack-quantity fields (item.Quantity plus the wrapper's
        // quantity/stackCapacity values) drifting across a save/load round-trip —
        // the planner's multi-slot split and the writers' per-slot unit override
        // both read them, so a codec drop would silently re-open Gap C.
        [Fact]
        public void StackQuantityFields_RoundTrip()
        {
            ConfigNode snapshot = BuildStoredPartSnapshot();
            snapshot.AddValue("quantity", "10");
            snapshot.AddValue("stackCapacity", "4");
            var item = new InventoryPayloadItem
            {
                IdentityHash = "stack-hash",
                PartName = "evaRepairKit",
                Quantity = 10,
                SlotsTaken = 3,
                StoredPartSnapshot = snapshot,
            };
            var stop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                InventoryDeliveryManifest = new List<InventoryPayloadItem> { item },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
            };
            var route = new RouteFixtureBuilder()
                .WithId("stack-roundtrip-route")
                .WithOrigin(BuildKscOrigin())
                .WithStop(stop)
                .Build();

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route roundTripped = Route.DeserializeFrom(node);

            InventoryPayloadItem after = roundTripped.Stops[0].InventoryDeliveryManifest[0];
            Assert.Equal(10, after.Quantity);
            Assert.Equal(3, after.SlotsTaken);
            Assert.Equal("10", after.StoredPartSnapshot.GetValue("quantity"));
            Assert.Equal("4", after.StoredPartSnapshot.GetValue("stackCapacity"));
        }

        // catches: forward-compat regression / silent enum drop.
        [Fact]
        public void Load_UnknownStatusValue_MapsToActiveAndWarns()
        {
            // Hand-author a minimum-shape route node carrying an unknown status string.
            var node = new ConfigNode("ROUTE");
            node.AddValue("id", "weird-status-route");
            node.AddValue("status", "SomeFutureValue");
            // Required ORIGIN + at least one STOP so the route is otherwise valid.
            ConfigNode origin = node.AddNode(RouteCodec.OriginNode);
            origin.AddValue("bodyName", "Kerbin");
            origin.AddValue("latitude", "0");
            origin.AddValue("longitude", "0");
            origin.AddValue("altitude", "0");
            origin.AddValue("vesselPersistentId", "0");
            origin.AddValue("isSurface", "True");
            ConfigNode stop = node.AddNode(RouteCodec.StopNode);
            ConfigNode endpoint = stop.AddNode(RouteCodec.EndpointNode);
            endpoint.AddValue("bodyName", "Mun");
            endpoint.AddValue("latitude", "0");
            endpoint.AddValue("longitude", "0");
            endpoint.AddValue("altitude", "0");
            endpoint.AddValue("vesselPersistentId", "12345");
            endpoint.AddValue("isSurface", "True");
            stop.AddValue("connectionKind", "DockingPort");
            stop.AddValue("segmentIndexBefore", "0");
            stop.AddValue("deliveryOffsetSeconds", "0");

            Route route = Route.DeserializeFrom(node);

            Assert.NotNull(route);
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") &&
                l.Contains("[Route]") &&
                l.Contains("SomeFutureValue") &&
                l.Contains("weird-status-route"));
        }

        // catches: ghost route rows that can never dispatch.
        [Fact]
        public void Load_EmptyStops_ReturnsNullAndWarns()
        {
            var node = new ConfigNode("ROUTE");
            node.AddValue("id", "no-stops-route");
            node.AddValue("status", "Active");
            ConfigNode origin = node.AddNode(RouteCodec.OriginNode);
            origin.AddValue("bodyName", "Kerbin");
            origin.AddValue("latitude", "0");
            origin.AddValue("longitude", "0");
            origin.AddValue("altitude", "0");
            origin.AddValue("vesselPersistentId", "0");
            origin.AddValue("isSurface", "True");
            // No STOP children.

            Route route = Route.DeserializeFrom(node);

            Assert.Null(route);
            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") &&
                l.Contains("[Route]") &&
                l.Contains("no-stops-route") &&
                l.Contains("STOP"));
        }

        // catches: partially-loaded routes that look valid but skip integrity checks.
        [Fact]
        public void Load_MalformedSourceRef_RoutewideReject()
        {
            // Build a valid route then surgically drop recordingId from the
            // second SOURCE entry — the whole route must be rejected.
            Route valid = BuildFullyPopulatedRoute();
            var node = new ConfigNode("ROUTE");
            valid.SerializeInto(node);

            ConfigNode refsNode = node.GetNode(RouteCodec.SourceRefsNode);
            Assert.NotNull(refsNode);
            ConfigNode[] srcNodes = refsNode.GetNodes(RouteCodec.SourceChildNode);
            Assert.Equal(2, srcNodes.Length);
            srcNodes[1].RemoveValue("recordingId");

            Route reloaded = Route.DeserializeFrom(node);

            Assert.Null(reloaded);
            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") &&
                l.Contains("[Route]") &&
                l.Contains("route-guid-1") &&
                l.Contains("SOURCE"));
        }

        // -----------------------------------------------------------------
        // M4a Phase A2: N-stop + per-stop fire-state round-trip + byte-identity
        // -----------------------------------------------------------------

        // A lean single-stop route at the single-stop / pre-M4 sentinels: no
        // backing-mission definition, SegmentIndexBefore=0, DeliveryOffsetSeconds=0,
        // and the new per-stop fields at their -1.0 / -1 defaults.
        private static Route BuildLeanSingleStopRoute(string id = "lean-single-stop")
        {
            var leanStop = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0
                // RecordedDockUT / LastFiredCycleIndex left at -1.0 / -1.
            };
            return new RouteFixtureBuilder()
                .WithId(id)
                .WithName("Lean Single Stop")
                .WithOrigin(BuildKscOrigin())
                .WithStop(leanStop)
                .Build();
        }

        // catches (M4a A2): a 2-stop route losing a stop, mis-ordering, or dropping
        // the per-stop RecordedDockUT on the round-trip. The codec STOP region is
        // already list-shaped, so N stops + the new sparse per-stop fields must
        // survive SerializeInto -> DeserializeFrom intact.
        [Fact]
        public void RoundTrip_TwoStops_PerStopRecordedDockUtPreserved()
        {
            var stopA = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 150.0 } },
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 100.0,
                RecordedDockUT = 1100.0,
                LastFiredCycleIndex = -1
            };
            var stopB = new RouteStop
            {
                Endpoint = BuildMunStopEndpoint(),
                ConnectionKind = RouteConnectionKind.DockingPort,
                DeliveryManifest = new Dictionary<string, double> { { "MonoPropellant", 200.0 } },
                SegmentIndexBefore = 1,
                DeliveryOffsetSeconds = 200.0,
                RecordedDockUT = 1200.0,
                // A non-default firing index also round-trips (A3 drives it; the
                // codec must carry it now).
                LastFiredCycleIndex = 4
            };
            Route original = new RouteFixtureBuilder()
                .WithId("two-stop-route")
                .WithName("Two Stop Run")
                .WithOrigin(BuildKscOrigin())
                .WithStop(stopA)
                .WithStop(stopB)
                .Build();

            var node = new ConfigNode("ROUTE");
            original.SerializeInto(node);

            Route roundTripped = Route.DeserializeFrom(node);
            Assert.NotNull(roundTripped);
            Assert.Equal(2, roundTripped.Stops.Count);
            // Order + per-stop fire state preserved.
            Assert.Equal(1100.0, roundTripped.Stops[0].RecordedDockUT);
            Assert.Equal(-1L, roundTripped.Stops[0].LastFiredCycleIndex);
            Assert.Equal(1200.0, roundTripped.Stops[1].RecordedDockUT);
            Assert.Equal(4L, roundTripped.Stops[1].LastFiredCycleIndex);
            // Manifests stayed with their stops.
            Assert.Equal(150.0, roundTripped.Stops[0].DeliveryManifest["LiquidFuel"]);
            Assert.Equal(200.0, roundTripped.Stops[1].DeliveryManifest["MonoPropellant"]);
        }

        // catches (M4a A2 / OQ3): the per-stop fields written NON-sparsely. A
        // single-stop route at the -1.0 / -1 defaults must write NEITHER the
        // recordedDockUT NOR the lastFiredCycleIndex STOP key, and read back the
        // defaults.
        [Fact]
        public void RoundTrip_SingleStop_PerStopFireStateSparseOmitted()
        {
            Route route = BuildLeanSingleStopRoute();

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);

            ConfigNode[] stopNodes = node.GetNodes(RouteCodec.StopNode);
            Assert.Single(stopNodes);
            ConfigNode stopNode = stopNodes[0];
            // The single-stop sentinels are sparse-omitted on the STOP node.
            Assert.False(stopNode.HasValue("recordedDockUT"),
                "single-stop STOP must omit recordedDockUT at the -1.0 default");
            Assert.False(stopNode.HasValue("lastFiredCycleIndex"),
                "single-stop STOP must omit lastFiredCycleIndex at the -1 default");

            Route roundTripped = Route.DeserializeFrom(node);
            Assert.NotNull(roundTripped);
            Assert.Single(roundTripped.Stops);
            Assert.Equal(-1.0, roundTripped.Stops[0].RecordedDockUT);
            Assert.Equal(-1L, roundTripped.Stops[0].LastFiredCycleIndex);
        }

        // catches (M4a A2 / RANK-8): the byte-identity pin. A single-stop route's
        // STOP node carries segmentIndexBefore + deliveryOffsetSeconds=0 and NO new
        // per-stop keys, AND the whole serialized route ConfigNode string is
        // byte-identical to a known-good baseline built the A2 way. If A2 ever
        // changes how a single-stop route serializes, this fails.
        [Fact]
        public void Serialize_SingleStop_ByteIdenticalToBaseline()
        {
            Route route = BuildLeanSingleStopRoute("byte-id-single-stop");

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);

            ConfigNode[] stopNodes = node.GetNodes(RouteCodec.StopNode);
            Assert.Single(stopNodes);
            ConfigNode stopNode = stopNodes[0];
            // The pre-A2 single-stop STOP keys stay present at their placeholders.
            Assert.Equal("0", stopNode.GetValue("segmentIndexBefore"));
            Assert.Equal("0", stopNode.GetValue("deliveryOffsetSeconds"));
            // No new per-stop keys on a single-stop route.
            Assert.False(stopNode.HasValue("recordedDockUT"));
            Assert.False(stopNode.HasValue("lastFiredCycleIndex"));

            // Full serialized-route byte-identity against the known-good baseline.
            // ConfigNode.ToString() is the on-disk text representation, so an
            // identical string is byte-identical persistence.
            const string baseline =
@"ROUTE
{
	id = byte-id-single-stop
	name = Lean Single Stop
	isKscOrigin = False
	transitDuration = 0
	dispatchInterval = 0
	dispatchWindowEpochUT = 0
	dispatchWindowPeriod = 0
	nextDispatchUT = 0
	currentSegmentIndex = -1
	pendingStopIndex = -1
	status = Active
	pauseAfterCurrentCycle = False
	completedCycles = 0
	skippedCycles = 0
	recordedDockUT = -1
	loopAnchorUT = -1
	ORIGIN
	{
		bodyName = Kerbin
		latitude = -0.0972
		longitude = -74.5577
		altitude = 75.2
		isSurface = True
	}
	STOP
	{
		connectionKind = DockingPort
		segmentIndexBefore = 0
		deliveryOffsetSeconds = 0
		ENDPOINT
		{
			vesselPersistentId = 67890
			bodyName = Mun
			latitude = 3.2001
			longitude = -45.1234
			altitude = 612.5
			isSurface = True
		}
		DELIVERY_MANIFEST
		{
			LiquidFuel = 100
		}
	}
}
";
            Assert.Equal(
                Normalize(baseline),
                Normalize(node.ToString()));
        }

        // Normalize line endings so the byte-identity baseline string compares
        // stably across platforms (the on-disk newline is what matters; CRLF vs LF
        // is an editor artifact, not a serialization change).
        private static string Normalize(string s)
        {
            return s.Replace("\r\n", "\n").Replace("\r", "\n");
        }

        // -----------------------------------------------------------------
        // Deep-compare helpers (test-private)
        // -----------------------------------------------------------------

        private static void AssertEndpointsEqual(RouteEndpoint a, RouteEndpoint b)
        {
            Assert.Equal(a.BodyName, b.BodyName);
            Assert.Equal(a.Latitude, b.Latitude);
            Assert.Equal(a.Longitude, b.Longitude);
            Assert.Equal(a.Altitude, b.Altitude);
            Assert.Equal(a.VesselPersistentId, b.VesselPersistentId);
            Assert.Equal(a.IsSurface, b.IsSurface);
        }

        private static void AssertStopsEqual(RouteStop a, RouteStop b)
        {
            AssertEndpointsEqual(a.Endpoint, b.Endpoint);
            Assert.Equal(a.ConnectionKind, b.ConnectionKind);
            Assert.Equal(a.SegmentIndexBefore, b.SegmentIndexBefore);
            Assert.Equal(a.DeliveryOffsetSeconds, b.DeliveryOffsetSeconds);
            // M4a per-stop fire state (plan OQ3/D5).
            Assert.Equal(a.RecordedDockUT, b.RecordedDockUT);
            Assert.Equal(a.LastFiredCycleIndex, b.LastFiredCycleIndex);
            AssertResourceManifestEqual(a.DeliveryManifest, b.DeliveryManifest);
            AssertInventoryListEqual(a.InventoryDeliveryManifest, b.InventoryDeliveryManifest);
            // M3 pickup direction (plan D8/D9).
            AssertResourceManifestEqual(a.PickupManifest, b.PickupManifest);
            AssertInventoryListEqual(a.InventoryPickupManifest, b.InventoryPickupManifest);
        }

        private static void AssertResourceManifestEqual(
            Dictionary<string, double> a,
            Dictionary<string, double> b)
        {
            if (a == null && b == null) return;
            Assert.NotNull(a);
            Assert.NotNull(b);
            Assert.Equal(a.Count, b.Count);
            foreach (var kvp in a)
            {
                Assert.True(b.ContainsKey(kvp.Key), "missing key: " + kvp.Key);
                Assert.Equal(kvp.Value, b[kvp.Key]);
            }
        }

        private static void AssertInventoryListEqual(
            List<InventoryPayloadItem> a,
            List<InventoryPayloadItem> b)
        {
            if (a == null && b == null) return;
            Assert.NotNull(a);
            Assert.NotNull(b);
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++)
            {
                // 2026-09-02 kind ruling: a loaded item that carries a STOREDPART
                // snapshot has its KIND key RECOMPUTED at load (the self-heal), so
                // compare the DECODED side against the key its own snapshot
                // derives rather than against an authored placeholder string. An
                // item with no snapshot keeps whatever the codec persisted.
                if (b[i].StoredPartSnapshot != null)
                {
                    Assert.Equal(
                        VesselSnapshotOps.ComputeInventoryPayloadKindKey(b[i].StoredPartSnapshot),
                        b[i].IdentityHash);
                }
                else
                {
                    Assert.Equal(a[i].IdentityHash, b[i].IdentityHash);
                }
                Assert.Equal(a[i].PartName, b[i].PartName);
                Assert.Equal(a[i].VariantName, b[i].VariantName);
                Assert.Equal(a[i].Quantity, b[i].Quantity);
                Assert.Equal(a[i].SlotsTaken, b[i].SlotsTaken);
                if (a[i].StoredResources != null || b[i].StoredResources != null)
                {
                    Assert.NotNull(a[i].StoredResources);
                    Assert.NotNull(b[i].StoredResources);
                    Assert.Equal(a[i].StoredResources.Count, b[i].StoredResources.Count);
                    foreach (var kvp in a[i].StoredResources)
                    {
                        Assert.True(b[i].StoredResources.ContainsKey(kvp.Key));
                        Assert.Equal(kvp.Value.amount, b[i].StoredResources[kvp.Key].amount);
                        Assert.Equal(kvp.Value.maxAmount, b[i].StoredResources[kvp.Key].maxAmount);
                    }
                }
                if (a[i].StoredPartSnapshot != null || b[i].StoredPartSnapshot != null)
                {
                    Assert.NotNull(a[i].StoredPartSnapshot);
                    Assert.NotNull(b[i].StoredPartSnapshot);
                    Assert.Equal(a[i].StoredPartSnapshot.ToString(), b[i].StoredPartSnapshot.ToString());
                }
            }
        }
    }

    /// <summary>
    /// LST-2 recovery-target tests for <see cref="RouteStore.RevalidateSources"/>.
    /// A route flipped to <see cref="RouteStatus.MissingSourceRecording"/> must
    /// remember the status it held BEFORE the flip and return to it (not always
    /// Active) when its sources come back into ERS, so a deliberately Paused
    /// route comes back Paused. Lives in this file (Fix Agent C's owned test set)
    /// rather than RouteStoreValidationTests; mirrors that file's ERS-driving
    /// harness (RecordingStore + installed ParsekScenario -> EffectiveState.ComputeERS).
    /// </summary>
    [Collection("Sequential")]
    public class RoutePreMissingStatusRecoveryTests : System.IDisposable
    {
        private readonly System.Collections.Generic.List<string> logLines =
            new System.Collections.Generic.List<string>();
        private readonly bool priorParsekLogSuppress;
        private readonly bool priorStoreSuppress;
        private readonly bool? priorVerbose;

        public RoutePreMissingStatusRecoveryTests()
        {
            priorParsekLogSuppress = ParsekLog.SuppressLogging;
            priorStoreSuppress = RecordingStore.SuppressLogging;
            priorVerbose = ParsekLog.VerboseOverrideForTesting;

            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.SuppressLogging = true;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RouteStore.ResetForTesting();

            logLines.Clear();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = priorParsekLogSuppress;
            RecordingStore.SuppressLogging = priorStoreSuppress;
            ParsekLog.VerboseOverrideForTesting = priorVerbose;

            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        // -----------------------------------------------------------------
        // Fixture helpers (mirror RouteStoreValidationTests)
        // -----------------------------------------------------------------

        private static void InstallScenario()
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new System.Collections.Generic.List<RecordingSupersedeRelation>(),
                LedgerTombstones = new System.Collections.Generic.List<LedgerTombstone>(),
                RewindPoints = new System.Collections.Generic.List<RewindPoint>(),
                ActiveReFlySessionMarker = null
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            scenario.BumpTombstoneStateVersion();
            EffectiveState.ResetCachesForTesting();
        }

        private static Recording BuildRouteSourceRecording(string id, int sidecarEpoch = 1)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = id,
                MergeState = MergeState.Immutable,
                TreeId = "tree-" + id,
                TreeOrder = 0,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                SidecarEpoch = sidecarEpoch,
                ExplicitStartUT = 100.0,
                ExplicitEndUT = 500.0,
                RouteConnectionWindows = new System.Collections.Generic.List<RouteConnectionWindow>
                {
                    new RouteConnectionWindow
                    {
                        WindowId = "win-" + id,
                        DockUT = 150.0,
                        UndockUT = 450.0,
                        TransferTargetVesselPid = 9999u,
                        TransferKind = RouteConnectionKind.DockingPort,
                        DockTransportResources = new System.Collections.Generic.Dictionary<string, ResourceAmount>
                        {
                            { "LiquidFuel", new ResourceAmount { amount = 1000.0, maxAmount = 1000.0 } }
                        }
                    }
                },
                RouteOriginProof = new RouteOriginProof
                {
                    StartDockedOriginVesselPid = 7777u
                }
            };
        }

        private static RouteSourceRef BuildMatchingSourceRef(Recording rec)
        {
            return new RouteSourceRef
            {
                RecordingId = rec.RecordingId,
                TreeId = rec.TreeId,
                TreeOrder = rec.TreeOrder,
                RecordingFormatVersion = rec.RecordingFormatVersion,
                RecordingSchemaGeneration = rec.RecordingSchemaGeneration,
                SidecarEpoch = rec.SidecarEpoch,
                StartUT = rec.StartUT,
                EndUT = rec.EndUT,
                RouteProofHash = RouteProofHasher.ComputeRouteProofHashFromRecording(rec)
            };
        }

        private static RouteEndpoint BuildKscOrigin()
        {
            return new RouteEndpoint
            {
                BodyName = "Kerbin",
                Latitude = -0.0972,
                Longitude = -74.5577,
                Altitude = 75.2,
                VesselPersistentId = 0,
                IsSurface = true
            };
        }

        private static RouteStop BuildStop()
        {
            return new RouteStop
            {
                Endpoint = new RouteEndpoint
                {
                    BodyName = "Mun",
                    Latitude = 3.2001,
                    Longitude = -45.1234,
                    Altitude = 612.5,
                    VesselPersistentId = 67890,
                    IsSurface = true
                },
                ConnectionKind = RouteConnectionKind.DockingPort,
                SegmentIndexBefore = 0,
                DeliveryOffsetSeconds = 0.0,
                DeliveryManifest = new System.Collections.Generic.Dictionary<string, double> { { "LiquidFuel", 100.0 } }
            };
        }

        private static Route BuildRoute(string id, RouteStatus status, RouteSourceRef sourceRef)
        {
            return new RouteFixtureBuilder()
                .WithId(id)
                .WithName(id)
                .WithStatus(status)
                .WithOrigin(BuildKscOrigin())
                .WithStop(BuildStop())
                .WithRecordingId(sourceRef.RecordingId)
                .WithSourceRef(sourceRef)
                .Build();
        }

        // -----------------------------------------------------------------
        // Tests
        // -----------------------------------------------------------------

        // catches (LST-2 core): a deliberately Paused route whose sources flicker
        // out and back must come back Paused, NOT silently un-paused to Active.
        [Fact]
        public void PausedThroughMissingAndBack_RecoversToPaused()
        {
            var rec = BuildRouteSourceRecording("rec-paused-flicker");
            var sourceRef = BuildMatchingSourceRef(rec);

            // Start the route Paused with its source recording absent from the
            // store (flickered out). First pass: capture Paused + flip to Missing.
            InstallScenario();
            RouteStore.AddRoute(BuildRoute("route-paused-flicker", RouteStatus.Paused, sourceRef));
            logLines.Clear();

            int firstPass = RouteStore.RevalidateSources("flicker-out");

            Assert.Equal(1, firstPass);
            Assert.True(RouteStore.TryGetRoute("route-paused-flicker", out Route afterMissing));
            Assert.Equal(RouteStatus.MissingSourceRecording, afterMissing.Status);
            Assert.Equal(RouteStatus.Paused, afterMissing.PreMissingStatus);
            Assert.Contains(logLines, l =>
                l.Contains("[VERBOSE]")
                && l.Contains("[Route]")
                && l.Contains("capturing preMissingStatus=Paused"));

            // Source flickers back in. Second pass: recover -> the captured Paused.
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            RecordingStore.BumpStateVersion();
            EffectiveState.ResetCachesForTesting();
            logLines.Clear();

            int secondPass = RouteStore.RevalidateSources("flicker-in");

            Assert.Equal(1, secondPass);
            Assert.True(RouteStore.TryGetRoute("route-paused-flicker", out Route afterRecover));
            Assert.Equal(RouteStatus.Paused, afterRecover.Status);
            // Baseline cleared back to the Active sentinel after recovery.
            Assert.Equal(RouteStatus.Active, afterRecover.PreMissingStatus);
            Assert.Contains(logLines, l =>
                l.Contains("[INFO]")
                && l.Contains("[Route]")
                && l.Contains("MissingSourceRecording")
                && l.Contains("Paused")
                && l.Contains("source-restored")
                && l.Contains("preMissing=Paused"));
        }

        // catches: an Active route over-corrected to Paused by the new baseline
        // logic. Active in -> Missing -> Active out (the original contract).
        [Fact]
        public void ActiveThroughMissingAndBack_RecoversToActive()
        {
            var rec = BuildRouteSourceRecording("rec-active-flicker");
            var sourceRef = BuildMatchingSourceRef(rec);

            InstallScenario();
            RouteStore.AddRoute(BuildRoute("route-active-flicker", RouteStatus.Active, sourceRef));
            logLines.Clear();

            RouteStore.RevalidateSources("flicker-out");
            Assert.True(RouteStore.TryGetRoute("route-active-flicker", out Route afterMissing));
            Assert.Equal(RouteStatus.MissingSourceRecording, afterMissing.Status);
            // Active baseline == the sentinel default, so nothing is captured.
            Assert.Equal(RouteStatus.Active, afterMissing.PreMissingStatus);

            RecordingStore.AddRecordingWithTreeForTesting(rec);
            RecordingStore.BumpStateVersion();
            EffectiveState.ResetCachesForTesting();
            logLines.Clear();

            int secondPass = RouteStore.RevalidateSources("flicker-in");

            Assert.Equal(1, secondPass);
            Assert.True(RouteStore.TryGetRoute("route-active-flicker", out Route afterRecover));
            Assert.Equal(RouteStatus.Active, afterRecover.Status);
            Assert.Contains(logLines, l =>
                l.Contains("[INFO]")
                && l.Contains("[Route]")
                && l.Contains("Active")
                && l.Contains("source-restored"));
        }

        // catches: SourceChanged being treated as a recovery target. The into-missing
        // capture excludes source-problem statuses, and a load that hand-seeds
        // PreMissingStatus=SourceChanged must still recover to Active (the safe
        // sentinel), never auto-flip back into SourceChanged (design §7.4).
        [Fact]
        public void SourceChangedBaseline_NeverRecoversToSourceChanged()
        {
            var rec = BuildRouteSourceRecording("rec-sc-baseline");
            var sourceRef = BuildMatchingSourceRef(rec);

            RecordingStore.AddRecordingWithTreeForTesting(rec);
            InstallScenario();

            // A route already Missing on load, with a (defensive) hand-seeded
            // SourceChanged baseline. Recovery must land Active, not SourceChanged.
            var route = BuildRoute("route-sc-baseline", RouteStatus.MissingSourceRecording, sourceRef);
            route.PreMissingStatus = RouteStatus.SourceChanged;
            RouteStore.AddRoute(route);
            logLines.Clear();

            int transitioned = RouteStore.RevalidateSources("recover");

            Assert.Equal(1, transitioned);
            Assert.True(RouteStore.TryGetRoute("route-sc-baseline", out Route resolved));
            // The production capture path can never seed SourceChanged as a baseline;
            // a hand-edited / corrupt save that does is guarded: recovery falls back to
            // Active (never auto-flips INTO SourceChanged, design §7.4) and warns.
            Assert.Equal(RouteStatus.Active, resolved.Status);
            Assert.Contains(logLines, l =>
                l.Contains("[WARN]")
                && l.Contains("[Route]")
                && l.Contains("invalid preMissingStatus=SourceChanged")
                && l.Contains("falling back to Active"));
        }

        // catches: re-capturing / clobbering the baseline on a repeated Missing pass.
        // A route that stays Missing across two passes must keep its FIRST captured
        // baseline (Paused), not overwrite it with the Missing status itself.
        [Fact]
        public void RepeatedMissingPass_KeepsFirstBaseline()
        {
            var sourceRef = new RouteSourceRef
            {
                RecordingId = "rec-never-there",
                RouteProofHash = "deadbeef00000000"
            };

            InstallScenario();
            RouteStore.AddRoute(BuildRoute("route-repeat-missing", RouteStatus.Paused, sourceRef));

            RouteStore.RevalidateSources("pass-1");
            Assert.True(RouteStore.TryGetRoute("route-repeat-missing", out Route afterFirst));
            Assert.Equal(RouteStatus.MissingSourceRecording, afterFirst.Status);
            Assert.Equal(RouteStatus.Paused, afterFirst.PreMissingStatus);

            // Second pass: still missing (recording never added). Baseline unchanged.
            int secondPass = RouteStore.RevalidateSources("pass-2");
            Assert.Equal(0, secondPass);
            Assert.True(RouteStore.TryGetRoute("route-repeat-missing", out Route afterSecond));
            Assert.Equal(RouteStatus.MissingSourceRecording, afterSecond.Status);
            Assert.Equal(RouteStatus.Paused, afterSecond.PreMissingStatus);
        }
    }
}
