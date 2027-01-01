using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The mining start of a flight that lost its mining record (todo
    /// MINER-ROUTE-HAS-NO-MINING-SECTION). The flight, saved as two missions: a launch with 1000
    /// LiquidFuel and 60 MonoPropellant, a landing with little fuel left, a drill and a refinery
    /// running from 1000 s to 5000 s, a take-off at 6000 s, and in the second mission a dock at
    /// 8100 s that delivers fuel made on the ground and MonoPropellant from Kerbin. No
    /// recording holds a harvest window.
    /// </summary>
    [Collection("Sequential")]
    public class LostMiningRecordTests : IDisposable
    {
        private const uint MinerPid = 501, DepotPid = 777, DrillPid = 11, RefineryPid = 12, CellPid = 13;
        private const string Launch = "630a0309b6ae43f39f05d4485eaad4da";

        // The engine burns 0.54 LiquidFuel and 0.66 Oxidizer, 6 kg, per second at 3000 m/s.
        private const double LiquidFuelPerSecond = 0.54, TonsPerSecond = 0.006, DryTons = 5.0, Exhaust = 3000.0;
        private const double SecondsAtTheLanding = 100.0, SecondsAfterTheTakeoff = 220.0, SecondsAtTheDock = 160.0;

        private readonly List<string> logLines = new List<string>();

        public LostMiningRecordTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ----------------------------------------------------------------- the flight

        private static Dictionary<string, ResourceAmount> R(params (string name, double amount)[] entries)
            => entries.ToDictionary(e => e.name, e => new ResourceAmount { amount = e.amount, maxAmount = 1000.0 });

        private static Dictionary<string, ResourceAmount> Aboard(double seconds, double mono = 50.0, double ore = 0.0)
            => R(("LiquidFuel", seconds * LiquidFuelPerSecond), ("Oxidizer", seconds * LiquidFuelPerSecond * 11.0 / 9.0),
                ("MonoPropellant", mono), ("Ore", ore));

        private static DeltaVSnapshot Reading(
            double ut, DeltaVTrigger trigger, double seconds, double lockedTons = 0.0, int stage = 0)
        {
            double dv = Exhaust * Math.Log(1.0 + seconds * TonsPerSecond / (DryTons + lockedTons));
            return new DeltaVSnapshot(ut, trigger, DeltaVSnapshotStatus.Ok, dv, dv, dv,
                new List<DeltaVStageReading> { new DeltaVStageReading(stage, dv, seconds) });
        }

        private static PartEvent Converter(double ut, uint pid, bool on, string part) => new PartEvent
        {
            ut = ut, partPersistentId = pid, partName = part,
            eventType = on ? PartEventType.ConverterActivated : PartEventType.ConverterDeactivated
        };

        private static Recording Row(string id, double start, double end) => new Recording
        {
            RecordingId = id, VesselName = "Miner", VesselPersistentId = MinerPid, RecordedVesselGuid = Launch,
            ExplicitStartUT = start, ExplicitEndUT = end, MergeState = MergeState.Immutable
        };

        private static TrajectoryPoint At(double ut) => new TrajectoryPoint
        {
            ut = ut, bodyName = "Minmus", latitude = 4.0, longitude = 5.0, altitude = 6.0,
            rotation = UnityEngine.Quaternion.identity
        };

        private static ConfigNode Ship()
        {
            var ship = new ConfigNode("VESSEL");
            foreach ((uint pid, string module) in new[]
            {
                (DrillPid, "ModuleSystemHeatHarvester"), (RefineryPid, "ModuleResourceConverter"),
                (CellPid, "ModuleResourceConverter")
            })
            {
                ConfigNode part = ship.AddNode("PART");
                part.AddValue("persistentId", pid.ToString());
                part.AddNode("MODULE").AddValue("name", module);
            }
            return ship;
        }

        private static List<RecordingTree> Flight(double oreAtTheDock = 0.0)
        {
            var a = new RecordingTree { Id = "A", TreeName = "Miner", RootRecordingId = "a-launch", ActiveRecordingId = "a-mine" };
            Recording launch = Row("a-launch", 0.0, 900.0);
            launch.StartBodyName = "Kerbin";
            launch.LaunchSiteName = "Launch Pad";
            launch.StartSituation = "Prelaunch";
            launch.StartResources = R(("LiquidFuel", 1000.0), ("Oxidizer", 1000.0), ("MonoPropellant", 60.0), ("Ore", 0.0));
            launch.ChainId = "chain";
            launch.ChainIndex = 0;
            launch.GhostVisualSnapshot = Ship();
            Recording mine = Row("a-mine", 900.0, 7900.0);
            mine.ChainId = "chain";
            mine.ChainIndex = 1;
            mine.TerminalStateValue = TerminalState.Orbiting;
            mine.EndResources = Aboard(SecondsAtTheDock, ore: oreAtTheDock);
            mine.Points.AddRange(new[] { At(900.0), At(1000.0), At(7900.0) });
            mine.TrackSections.Add(new TrackSection
            {
                startUT = 900.0, endUT = 6000.0, environment = SegmentEnvironment.SurfaceStationary
            });
            mine.PartEvents.AddRange(new[]
            {
                Converter(1000.0, DrillPid, true, "digger"), Converter(1040.0, RefineryPid, true, "isru"),
                Converter(2000.0, DrillPid, false, "digger"), Converter(3000.0, DrillPid, true, "digger"),
                Converter(4900.0, DrillPid, false, "digger"), Converter(5000.0, RefineryPid, false, "isru")
            });
            mine.DeltaVSnapshots = new List<DeltaVSnapshot>
            {
                Reading(920.0, DeltaVTrigger.BurnEnd, SecondsAtTheLanding),
                Reading(6000.0, DeltaVTrigger.BurnStart, SecondsAtTheLanding),
                Reading(6050.0, DeltaVTrigger.BurnEnd, SecondsAfterTheTakeoff),
                Reading(7000.0, DeltaVTrigger.BurnEnd, SecondsAtTheDock)
            };
            a.AddOrReplaceRecording(launch);
            a.AddOrReplaceRecording(mine);

            var b = new RecordingTree { Id = "B", TreeName = "Miner #2", RootRecordingId = "b-root" };
            b.BranchPoints = new List<BranchPoint>
            {
                new BranchPoint
                {
                    Id = "b-dock", UT = 8100.0, Type = BranchPointType.Dock,
                    ParentRecordingIds = new List<string> { "b-root" }, ChildRecordingIds = new List<string> { "b-docked" }
                },
                new BranchPoint
                {
                    Id = "b-undock", UT = 8160.0, Type = BranchPointType.Undock,
                    ParentRecordingIds = new List<string> { "b-docked" }, ChildRecordingIds = new List<string> { "b-post" }
                }
            };
            Recording root = Row("b-root", 8000.0, 8100.0);
            root.StartBodyName = "Minmus";
            root.StartSituation = "Orbiting";
            root.StartResources = Aboard(SecondsAtTheDock, ore: oreAtTheDock);
            root.ChildBranchPointId = "b-dock";
            Recording docked = Row("b-docked", 8100.0, 8160.0);
            docked.ParentBranchPointId = "b-dock";
            docked.ChildBranchPointId = "b-undock";
            docked.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                new RouteConnectionWindow
                {
                    WindowId = "w", DockUT = 8100.0, UndockUT = 8160.0, TransferTargetVesselPid = DepotPid,
                    TransferKind = RouteConnectionKind.DockingPort,
                    DockTransportResources = Aboard(SecondsAtTheDock, ore: oreAtTheDock),
                    UndockTransportResources = Aboard(10.0, mono: 5.0),
                    DockEndpointResources = R(("LiquidFuel", 0.0), ("Oxidizer", 0.0), ("MonoPropellant", 0.0), ("Ore", 0.0)),
                    UndockEndpointResources = Aboard(150.0, mono: 45.0, ore: oreAtTheDock),
                    EndpointAtDock = new RouteEndpoint { VesselPersistentId = DepotPid, BodyName = "Minmus", Altitude = 50000.0 },
                    TransferEndpointSituation = 32
                }
            };
            Recording post = Row("b-post", 8160.0, 8200.0);
            post.ParentBranchPointId = "b-undock";
            post.TerminalStateValue = TerminalState.Orbiting;
            b.AddOrReplaceRecording(root);
            b.AddOrReplaceRecording(docked);
            b.AddOrReplaceRecording(post);
            foreach (Recording rec in a.Recordings.Values)
                rec.TreeId = "A";
            foreach (Recording rec in b.Recordings.Values)
                rec.TreeId = "B";
            return new List<RecordingTree> { a, b };
        }

        private static Recording Mine(List<RecordingTree> flight) => flight[0].Recordings["a-mine"];

        private static RecordingTree Whole(List<RecordingTree> flight)
        {
            RecordingTree whole = JoinedFlight.WholeFlightOf(
                flight[1], flight, new List<RecordingSupersedeRelation>(), out string why);
            Assert.True(whole != null, why);
            return whole;
        }

        private static RouteTrimChoice Mining()
            => new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } };

        private static RouteAnalysisResult AnalyzeMining(List<RecordingTree> flight)
            => RouteAnalysisEngine.AnalyzeTree(Whole(flight), RouteAnalysisLogMode.Diagnostic, Mining());

        private static void AssertNoMiningStart(List<RecordingTree> flight)
        {
            RouteAnalysisResult result = AnalyzeMining(flight);
            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.NoContributingHarvest, result.TrimRefusalReason);
        }

        private static double Delivered(RouteAnalysisResult result, string resource)
        {
            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Single(result.Stops).ResourceDeliveryManifest.TryGetValue(resource, out double amount);
            return amount;
        }

        // ----------------------------------------------------------------- what the player sees

        // catches: a mined flight without its mining record, or any flight saved as several
        // missions, shown as one section from the launch to the dock.
        [Fact]
        public void TheWindowShowsTheFlightOut_TheMining_TheDelivery_AndTheUndock()
        {
            RecordingTree whole = Whole(Flight());
            RouteTrimSectionSet set = RouteTrimService.BuildSections(whole, RouteAnalysisEngine.AnalyzeTree(whole), null);

            Assert.Equal(
                new[]
                {
                    "Launch from KSC, fly to the mining site", "Load by mining on Minmus",
                    "Deliver by docking at Depot S", "Docked at Depot S, then undocked"
                },
                set.Rows.Select(r => RouteTrimPresentation.SectionLabel(r, e => "Depot S")));
            Assert.Equal(new[] { 0.0, 1000.0, 5000.0, 8100.0 }, set.Rows.Select(r => r.StartUT));

            bool[] ticks = { false, true, true, false };
            RouteTrimSelection chosen = RouteTrimService.SelectionToChoice(set.Rows, ticks);
            Assert.True(chosen.Ok, chosen.Sentence);
            Assert.Equal("start=Harvest", RouteTrimChoice.Describe(chosen.Choice));
        }

        // catches: cargo from Kerbin delivered by a route that starts at the mine, or the start
        // and the place of the mine not taken from the flight.
        [Fact]
        public void TheRouteStartsAtTheDrill_AndDeliversOnlyWhatWasMade()
        {
            RecordingTree whole = Whole(Flight());
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(whole, RouteAnalysisLogMode.Diagnostic, Mining());

            Assert.Equal(1000.0, result.HarvestStartUT);
            // 120 of the 220 seconds after the take-off were made on the ground.
            Assert.Equal(120.0 * LiquidFuelPerSecond, Delivered(result, "LiquidFuel"), 6);
            Assert.Equal(120.0 * LiquidFuelPerSecond * 11.0 / 9.0, Delivered(result, "Oxidizer"), 6);
            Assert.Equal(0.0, Delivered(result, "MonoPropellant"));
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("mining record lost, rebuilt from the flight") && l.Contains("rec=a-mine"));

            Route route = RouteBuilder.BuildRoute(result, whole,
                new RouteBuilder.RouteCreationInputs { Name = "r", DispatchIntervalSeconds = 1.0 },
                Game.Modes.SANDBOX, () => "route", RouteStatus.Paused, allowIntervalBelowTransit: true, trim: Mining()).Route;
            Assert.True(route.IsHarvestOrigin);
            Assert.Equal(1000.0, route.SpanStartFloorUT);
            Assert.Equal(7100.0, route.TransitDuration, 6);
            Assert.Equal("Minmus", route.Origin.BodyName);
            Assert.Equal(4.0, route.Origin.Latitude);
            Assert.True(route.Origin.IsSurface);
            Assert.Empty(route.CostManifest);
        }

        private const uint EnginePid = 21, SpentPid = 22;

        private static PartEvent Engine(double ut, uint pid, PartEventType type, float power) => new PartEvent
        {
            ut = ut, partPersistentId = pid, partName = "engine", eventType = type, value = power
        };

        // catches: what the climb itself burned left out, so a ship delivers less than it made.
        [Fact]
        public void WhatTheTakeoffBurned_WasMadeToo()
        {
            List<RecordingTree> flight = Flight();
            List<DeltaVSnapshot> readings = Mine(flight).DeltaVSnapshots;
            readings[2] = Reading(6050.0, DeltaVTrigger.BurnEnd, 170.0);
            Mine(flight).PartEvents.AddRange(new[]
            {
                Engine(6000.04, EnginePid, PartEventType.EngineIgnited, 1f),
                Engine(6000.0, SpentPid, PartEventType.EngineShutdown, 0f),
                Engine(6020.04, EnginePid, PartEventType.EngineThrottle, 0.55f),
                Engine(6040.04, EnginePid, PartEventType.EngineShutdown, 0f)
            });
            // 20 s at 0.95 and 20 s at 0.5: the power less the 0.05 that passes without an event.
            Assert.Equal((170.0 + 29.0 - 100.0) * LiquidFuelPerSecond, Delivered(AnalyzeMining(flight), "LiquidFuel"), 4);

            // Of two engines the one that burned least.
            Mine(flight).PartEvents.Add(Engine(6030.04, 23, PartEventType.EngineIgnited, 1f));
            Mine(flight).PartEvents.Add(Engine(6040.04, 23, PartEventType.EngineShutdown, 0f));
            Assert.Equal((170.0 + 9.5 - 100.0) * LiquidFuelPerSecond, Delivered(AnalyzeMining(flight), "LiquidFuel"), 4);
        }

        // catches: the rebuilt window written into a committed recording, or read by the route
        // that starts at the launch.
        [Fact]
        public void TheRecordings_AndTheLaunchRoute_StayAsTheyAre()
        {
            List<RecordingTree> flight = Flight(), noDrill = Flight();
            Mine(noDrill).PartEvents.Clear();
            string proof = RouteProofHasher.ComputeRouteProofHashFromRecording(Mine(flight));
            Delivered(AnalyzeMining(flight), "LiquidFuel");

            Assert.All(flight.SelectMany(t => t.Recordings.Values), r => Assert.Null(r.RouteHarvestWindows));
            Assert.Equal(proof, RouteProofHasher.ComputeRouteProofHashFromRecording(Mine(flight)));
            RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(Whole(flight));
            Assert.False(whole.IsHarvestOrigin);
            Assert.Equal(RouteAnalysisEngine.AnalyzeTree(Whole(noDrill)).ResourceDeliveryManifest, whole.ResourceDeliveryManifest);
        }

        // ----------------------------------------------------------------- no cargo from nothing

        // catches: fuel the player had locked away at the landing counted as made there.
        [Fact]
        public void FuelLockedAwayAtTheLanding_IsNotCountedAsMade()
        {
            List<RecordingTree> flight = Flight();
            Mine(flight).DeltaVSnapshots[0] = Reading(920.0, DeltaVTrigger.BurnEnd, 40.0, lockedTons: 60.0 * TonsPerSecond);
            AssertNoMiningStart(flight);
        }

        // catches: the engine switched off at the base, which the game reads as no burn time at
        // all, taken for empty tanks.
        [Fact]
        public void AnEngineThatWasOffAtTheIgnition_DoesNotMakeTheLandedFuelNew()
        {
            List<RecordingTree> flight = Flight();
            Mine(flight).DeltaVSnapshots[1] = Reading(6000.0, DeltaVTrigger.BurnStart, 0.0);
            Assert.Equal(120.0 * LiquidFuelPerSecond, Delivered(AnalyzeMining(flight), "LiquidFuel"), 6);
        }

        // catches: a lowered thrust limit, which lengthens the burn and adds no fuel, or a reserve
        // tank opened after the climb, counted as made.
        [Theory]
        [InlineData(7000.0)]
        [InlineData(6050.0)]
        public void ALongerBurnWithoutMoreFuel_IsNotCounted(double limitedFromUT)
        {
            List<RecordingTree> flight = Flight();
            List<DeltaVSnapshot> readings = Mine(flight).DeltaVSnapshots;
            readings[2] = Reading(6050.0, DeltaVTrigger.BurnEnd, 105.0);
            readings[3] = Reading(7000.0, DeltaVTrigger.BurnEnd, 80.0);
            for (int i = 2; i < 4; i++)
            {
                if (readings[i].UT < limitedFromUT)
                    continue;
                DeltaVSnapshot full = readings[i];
                readings[i] = new DeltaVSnapshot(full.UT, full.Trigger, full.Status, full.TotalVacuum, full.TotalSeaLevel,
                    full.TotalActual, new List<DeltaVStageReading>
                    {
                        new DeltaVStageReading(0, full.TotalVacuum, full.Stages[0].BurnTimeSeconds * 2.0)
                    });
            }
            AssertNoMiningStart(flight);
        }

        [Fact]
        public void AReserveTankOpenedAfterTheClimb_IsNotCounted()
        {
            List<RecordingTree> flight = Flight();
            List<DeltaVSnapshot> readings = Mine(flight).DeltaVSnapshots;
            readings[0] = Reading(920.0, DeltaVTrigger.BurnEnd, 40.0, lockedTons: 0.3);
            readings[2] = Reading(6050.0, DeltaVTrigger.BurnEnd, 50.0, lockedTons: 0.3);
            readings[3] = Reading(7000.0, DeltaVTrigger.BurnEnd, 95.0);
            AssertNoMiningStart(flight);
        }

        // catches: the ore left in the tanks at the dock read as a ship that changed.
        [Fact]
        public void OreLeftAboard_DoesNotHideTheFuelThatWasMade()
        {
            List<RecordingTree> flight = Flight(oreAtTheDock: 60.0);
            List<DeltaVSnapshot> readings = Mine(flight).DeltaVSnapshots;
            readings[2] = Reading(6050.0, DeltaVTrigger.BurnEnd, SecondsAfterTheTakeoff, lockedTons: 0.6);
            readings[3] = Reading(7000.0, DeltaVTrigger.BurnEnd, SecondsAtTheDock, lockedTons: 0.6);
            Assert.Equal(120.0 * LiquidFuelPerSecond, Delivered(AnalyzeMining(flight), "LiquidFuel"), 6);
        }

        [Fact]
        public void WithoutAReadingOfTheSameStage_NothingIsCounted()
        {
            List<RecordingTree> flight = Flight();
            Mine(flight).DeltaVSnapshots[0] = Reading(920.0, DeltaVTrigger.BurnEnd, SecondsAtTheLanding, stage: 1);
            AssertNoMiningStart(flight);

            flight = Flight();
            Mine(flight).DeltaVSnapshots.RemoveAt(0);
            AssertNoMiningStart(flight);

            flight = Flight();
            Mine(flight).DeltaVSnapshots = null;
            AssertNoMiningStart(flight);
        }

        // catches: a fuel cell, or a refinery alone, read as mining.
        [Fact]
        public void WithoutADrill_ThereIsNoMiningStart()
        {
            List<RecordingTree> flight = Flight();
            Mine(flight).PartEvents.RemoveAll(e => e.partPersistentId == DrillPid);
            Mine(flight).PartEvents.Add(Converter(950.0, CellPid, true, "fuelCell"));
            AssertNoMiningStart(flight);
        }

        [Fact]
        public void WithoutARefinery_TheFuelIsNotCountedAsMade()
        {
            List<RecordingTree> flight = Flight();
            Mine(flight).PartEvents.RemoveAll(e => e.partPersistentId == RefineryPid);
            AssertNoMiningStart(flight);
        }

        // catches: a tank that holds more liquid fuel than the engines burn with its oxidizer
        // (fuel for something else), where the burn time does not say how much there is.
        [Fact]
        public void FuelThatIsNotTheEnginesMixture_IsNotCounted()
        {
            List<RecordingTree> flight = Flight();
            RouteConnectionWindow dock = flight[1].Recordings["b-docked"].RouteConnectionWindows[0];
            dock.DockTransportResources["LiquidFuel"] = new ResourceAmount { amount = 200.0, maxAmount = 1000.0 };
            AssertNoMiningStart(flight);
        }

        // ----------------------------------------------------------------- ore, docks, stays, kept records

        // catches: ore needing the engine readings, which say nothing about it.
        [Fact]
        public void OreThatWasNotAboardAtTheLaunch_WasMined()
        {
            List<RecordingTree> flight = Flight(oreAtTheDock: 40.0);
            Mine(flight).DeltaVSnapshots = null;

            RouteAnalysisResult result = AnalyzeMining(flight);

            Assert.Equal(40.0, Delivered(result, "Ore"), 6);
            Assert.Equal(0.0, Delivered(result, "LiquidFuel"));
            Assert.Equal(1000.0, result.HarvestStartUT);
        }

        private static List<LostMiningRecord.Rebuilt> RebuildWithDockBefore(RouteConnectionWindow before, bool withWindow)
        {
            List<RecordingTree> flight = Flight(oreAtTheDock: 40.0);
            RecordingTree whole = Whole(flight);
            whole.BranchPoints.Add(new BranchPoint
            {
                Id = "early", UT = 500.0, Type = BranchPointType.Dock,
                ParentRecordingIds = new List<string> { "a-launch" }, ChildRecordingIds = new List<string>()
            });
            var windows = new List<RouteConnectionWindow> { flight[1].Recordings["b-docked"].RouteConnectionWindows[0] };
            if (withWindow)
                windows.Add(before);
            return LostMiningRecord.Rebuild(whole, whole.Recordings.Keys.ToList(), windows);
        }

        // catches: cargo a station gave before the landing counted as mined.
        [Fact]
        public void AfterAnEarlierDock_OnlyWhatCameOnSinceItsUndockCounts()
        {
            var early = new RouteConnectionWindow
            {
                WindowId = "early", DockUT = 500.0, UndockUT = 600.0,
                DockTransportResources = R(("Ore", 0.0)), UndockTransportResources = R(("Ore", 25.0))
            };
            RouteHarvestWindow mined = Assert.Single(RebuildWithDockBefore(early, withWindow: true)).Window;
            Assert.Equal(15.0, mined.EndTransportResources["Ore"].amount, 6);

            // What a dock with no cargo record gave is not known.
            Assert.Empty(RebuildWithDockBefore(early, withWindow: false));
        }

        // catches: a drill tried where nothing came of it taken for the start of the mining.
        [Fact]
        public void TheStartIsTheStayThatMadeTheFuel()
        {
            List<RecordingTree> flight = Flight();
            Recording mine = Mine(flight);
            mine.PartEvents.Insert(0, Converter(905.0, RefineryPid, true, "isru"));
            mine.PartEvents.Insert(0, Converter(904.0, DrillPid, true, "digger"));
            mine.DeltaVSnapshots.InsertRange(0, new[]
            {
                Reading(902.0, DeltaVTrigger.BurnEnd, 130.0), Reading(910.0, DeltaVTrigger.BurnStart, 130.0)
            });
            Assert.Equal(1000.0, AnalyzeMining(flight).HarvestStartUT);
        }

        // catches: a kept record counted a second time, or a fuel cell's window on the way up
        // standing in for the lost one.
        [Fact]
        public void ARecordThatWasKept_IsNotRebuilt_AndAFuelCellsIsNoMiningRecord()
        {
            List<RecordingTree> flight = Flight();
            flight[0].Recordings["a-launch"].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                new RouteHarvestWindow { WindowId = "cell", StartUT = 100.0, EndUT = 200.0 }
            };
            Assert.Equal(1000.0, AnalyzeMining(flight).HarvestStartUT);

            flight = Flight();
            Mine(flight).RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                new RouteHarvestWindow
                {
                    WindowId = "kept", StartUT = 999.98, EndUT = 2000.0,
                    StartTransportResources = Aboard(100.0), EndTransportResources = Aboard(110.0)
                }
            };
            Assert.Equal(10.0 * LiquidFuelPerSecond, Delivered(AnalyzeMining(flight), "LiquidFuel"), 6);

            // The player came back to a running drill: a window with no drill start in it.
            flight = Flight();
            Mine(flight).PartEvents.RemoveAll(e => e.ut > 1100.0 && e.ut < 4000.0);
            Mine(flight).RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                new RouteHarvestWindow
                {
                    WindowId = "the-rest", StartUT = 2500.0, EndUT = 4900.0, OpenedAtRecordingStart = true,
                    StartTransportResources = Aboard(190.0), EndTransportResources = Aboard(220.0)
                }
            };
            RouteAnalysisResult rest = AnalyzeMining(flight);
            Assert.Equal(2500.0, rest.HarvestStartUT);
            Assert.Equal(30.0 * LiquidFuelPerSecond, Delivered(rest, "LiquidFuel"), 6);
        }

        [Theory]
        [InlineData("ModuleResourceHarvester", true)]
        [InlineData("ModuleAsteroidDrill", true)]
        [InlineData("RadialDrill", true)]
        [InlineData("ModuleResourceConverter", false)]
        [InlineData(null, false)]
        public void ADrillIsToldByItsName(string name, bool drill)
            => Assert.Equal(drill, LostMiningRecord.IsDrillName(name));
    }
}
