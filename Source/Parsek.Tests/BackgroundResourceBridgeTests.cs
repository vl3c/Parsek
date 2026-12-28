using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Background Resource Processing: the tanks of an unloaded ship are settled before a route
    /// touches them, a time jump produces nothing, and a ship put back keeps a state that is its own
    /// (docs/dev/mod-compatibility-notes.md, "Background Resource Processing").
    /// </summary>
    [Collection("Sequential")]
    public class BackgroundResourceBridgeTests : IDisposable
    {
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        public BackgroundResourceBridgeTests()
        {
            ConverterJumpPolicy.ResetForTesting();
        }

        public void Dispose()
        {
            BackgroundResourceBridge.ResetForTesting();
            ConverterJumpPolicy.ResetForTesting();
        }

        private const uint PartId = 11;
        private const double TankSize = 100.0;

        private sealed class FakeInventory
        {
            public uint FlightId = PartId;
            public uint? ModuleId = null;
            public string ResourceName { get; set; } = "Ore";
            public double Amount = 10.0;
            public double OriginalAmount = 10.0;
            public double Rate = 0.5;
            public ProtoPartResourceSnapshot Snapshot { get; internal set; }

            public bool Full => TankSize - Amount < 1e-6;
            public bool Empty => Amount < 1e-6;
        }

        /// <summary>One tank and one drill, stepped the way the mod's ResourceProcessor steps them:
        /// from the linked snapshot's amount when there is one, nothing at all when no time passed, a
        /// tank within 0.01 s of its end taken as full or empty, and true only when the tank became
        /// one of the two in this very step.</summary>
        private sealed class FakeProcessor
        {
            public double lastUpdate = 100.0;
            public double nextChangepoint = double.PositiveInfinity;
            public List<FakeInventory> inventories = new List<FakeInventory> { new FakeInventory() };
            private bool snapshotsDirty = true;
            public List<ProtoPartSnapshot> Ship;
            public int Links;

            public FakeInventory Tank => inventories[0];

            public void RecordProtoInventories(Vessel vessel)
            {
                if (!snapshotsDirty) return;
                Links++;
                if (Ship != null) Tank.Snapshot = Ship[0].resources[0];
                snapshotsDirty = false;
            }

            public bool UpdateState(double currentTime, bool updateSnapshots)
            {
                double dt = currentTime - lastUpdate;
                if (dt == 0.0) return false;
                bool full = Tank.Full, empty = Tank.Empty;
                if (Tank.Snapshot != null) Tank.Amount = Tank.Snapshot.amount;
                Tank.Amount += Tank.Rate * dt;
                double room = Tank.Rate < 0.0 ? Tank.Amount / -Tank.Rate : (TankSize - Tank.Amount) / Tank.Rate;
                if (Tank.Full || (Tank.Rate > 0.0 && room < 0.01)) Tank.Amount = TankSize;
                else if (Tank.Empty || (Tank.Rate < 0.0 && room < 0.01)) Tank.Amount = 0.0;
                if (Tank.Snapshot != null)
                {
                    Tank.Snapshot.amount = Tank.Amount;
                    Tank.OriginalAmount = Tank.Amount;
                }
                lastUpdate = currentTime;
                return full != Tank.Full || empty != Tank.Empty;
            }
        }

        private sealed class FakeModule
        {
            private readonly FakeProcessor processor = new FakeProcessor();
            public readonly List<string> Calls = new List<string>();
            public double RateOfPendingSolve = double.NaN;
            public double Now = 100.0;
            private bool isDirty;

            public FakeProcessor P => processor;
            public void MarkDirty() { Calls.Add("dirty"); isDirty = true; }
            internal void OnDirtyLateUpdate() { Calls.Add("queue"); processor.nextChangepoint = Now; }
            internal void DebugRecordVesselState() { Calls.Add("record"); }
            private void CompletePendingWork()
            {
                if (double.IsNaN(RateOfPendingSolve)) return;
                processor.Tank.Rate = RateOfPendingSolve;
                RateOfPendingSolve = double.NaN;
            }

            /// <summary>The mod's own next step (OnChangepoint): a drill of 0.5 a second that rests
            /// on a full tank.</summary>
            public void RunDueChange()
            {
                double at = processor.nextChangepoint;
                processor.RecordProtoInventories(null);
                if (!processor.UpdateState(at, true) && !isDirty) return;
                isDirty = false;
                processor.Tank.Rate = processor.Tank.Full ? 0.0 : 0.5;
                processor.nextChangepoint = processor.Tank.Full
                    ? double.PositiveInfinity : at + (TankSize - processor.Tank.Amount) / 0.5;
            }
        }

        private static BackgroundResourceBridge.Members Fake()
            => BackgroundResourceBridge.Members.Read(typeof(FakeModule), typeof(FakeProcessor), typeof(FakeInventory));

        private static List<ProtoPartSnapshot> Ship(double ore)
        {
            var tank = (ProtoPartResourceSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartResourceSnapshot));
            tank.resourceName = "Ore";
            tank.amount = ore;
            tank.maxAmount = TankSize;
            var part = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
            part.flightID = PartId;
            part.resources = new List<ProtoPartResourceSnapshot> { tank };
            return new List<ProtoPartSnapshot> { part };
        }

        private static double Ore(List<ProtoPartSnapshot> ship) => ship[0].resources[0].amount;

        /// <summary>An unloaded ship the mod knows from the start of the scene.</summary>
        private static FakeModule Module(out List<ProtoPartSnapshot> ship, double ore = 10.0, double rate = 0.5)
        {
            ship = Ship(ore);
            var module = new FakeModule();
            module.P.Ship = ship;
            module.P.Tank.Amount = module.P.Tank.OriginalAmount = ore;
            module.P.Tank.Rate = rate;
            module.P.RecordProtoInventories(null);
            return module;
        }

        private static BackgroundResourceBridge.SettleOutcome Settle(FakeModule module,
            List<ProtoPartSnapshot> ship, double ut, bool throughDueChange = false)
        {
            module.Now = ut;
            return BackgroundResourceBridge.SettleModule(Fake(), module, null, ship, ut, throughDueChange);
        }

        [Fact]
        public void Members_AreAllFound_AndAMissingOneTurnsTheBridgeOff()
        {
            Assert.True(Fake().Complete);
            Assert.False(BackgroundResourceBridge.Members.Read(typeof(FakeModule), null, typeof(FakeInventory)).Complete);
            Assert.False(BackgroundResourceBridge.Members.Read(typeof(FakeModule), typeof(FakeProcessor), null).Complete);
            Assert.False(BackgroundResourceBridge.Members.Read(
                typeof(FakeProcessor), typeof(FakeProcessor), typeof(FakeInventory)).Complete);
        }

        [Fact]
        public void WithoutTheMod_NothingIsAvailable()
        {
            BackgroundResourceBridge.ResetForTesting();
            Assert.False(BackgroundResourceBridge.Available);
            BackgroundResourceBridge.Settle(null, "test");
            BackgroundResourceBridge.NoteTanksChanged(null, "test");
        }

        [Fact]
        public void Settle_BringsTheTankUpToNow_OncePerMoment()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.Settled, Settle(module, ship, 140.0));
            Assert.Equal(30.0, Ore(ship), 9);
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.UpToDate, Settle(module, ship, 140.0));
            Assert.Equal(30.0, Ore(ship), 9);
            Assert.Empty(module.Calls);
        }

        [Fact]
        public void Settle_NeverStepsBack_AndLeavesAShipTheModHasNotStarted()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.UpToDate, Settle(module, ship, 99.5));
            module.P.lastUpdate = 0.0;
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.UpToDate, Settle(module, ship, 5000.0));
            Assert.Equal(10.0, Ore(ship), 9);
        }

        [Fact]
        public void Settle_AShipFromALaterTime_StartsProducingNow()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.ClockWasAhead, Settle(module, ship, 40.0));
            Assert.Equal(10.0, Ore(ship), 9);
            module.RunDueChange();
            Settle(module, ship, 50.0);
            Assert.Equal(15.0, Ore(ship), 9);
        }

        [Fact]
        public void Settle_WaitsForAChangeOfRatesThatIsDue()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            module.P.nextChangepoint = 120.0;
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.ChangeDue, Settle(module, ship, 140.0));
            Assert.Equal(10.0, Ore(ship), 9);
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.Settled, Settle(module, ship, 119.0));
        }

        [Fact]
        public void Settle_FinishesASolveInFlightFirst()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            module.RateOfPendingSolve = 0.0;
            Settle(module, ship, 140.0);
            Assert.Equal(10.0, Ore(ship), 9);
        }

        [Fact]
        public void Settle_ThatFillsTheTank_HasTheRatesSolvedAgain()
        {
            // 0.005 s before the tank is full the step already takes it as full. The mod's own step
            // then sees no change any more and would keep the old rate.
            FakeModule module = Module(out List<ProtoPartSnapshot> ship, ore: 90.0);
            module.P.nextChangepoint = 120.0;
            Settle(module, ship, 119.995);
            Assert.Equal(TankSize, Ore(ship), 9);
            Assert.Equal(new[] { "dirty", "queue" }, module.Calls);
            module.RunDueChange();
            Assert.Equal(0.0, module.P.Tank.Rate);
        }

        [Fact]
        public void Settle_AShipThatUnloadedInThisScene_FindsItsNewTanksAndLosesNothing()
        {
            // The mod linked the tanks once; the unload recorded new ones, and stock made a new
            // ProtoVessel after it. The mod then stepped once on its own, on no snapshot.
            FakeModule module = Module(out _);
            List<ProtoPartSnapshot> ship = Ship(10.0);
            module.P.Ship = ship;
            module.P.Tank.Snapshot = null;
            module.P.UpdateState(120.0, true);
            Assert.Equal(10.0, Ore(ship), 9);

            Settle(module, ship, 140.0);
            Assert.Equal(30.0, Ore(ship), 9);
            Assert.Same(ship[0].resources[0], module.P.Tank.Snapshot);
            Settle(module, ship, 150.0);
            Assert.Equal(35.0, Ore(ship), 9);
            Assert.Equal(2, module.P.Links);
        }

        [Fact]
        public void Settle_AShipTheModLinkedToItsOldTanks_FindsTheNewOnes()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> old);
            old[0].resources[0].amount = 3.0;
            List<ProtoPartSnapshot> ship = Ship(10.0);
            module.P.Ship = ship;
            Settle(module, ship, 140.0);
            Assert.Equal(30.0, Ore(ship), 9);
            Assert.Equal(3.0, Ore(old), 9);
        }

        [Fact]
        public void AfterAWrite_ADrillThatRestedOnFullTanksStartsAgain()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship, ore: TankSize, rate: 0.0);
            Settle(module, ship, 140.0);
            ship[0].resources[0].amount = 40.0;
            BackgroundResourceBridge.TakeOverAmounts(Fake(), module, null, ship, 140.0);
            Assert.Equal(new[] { "dirty", "queue" }, module.Calls);
            module.RunDueChange();
            Assert.Equal(0.5, module.P.Tank.Rate);
            Settle(module, ship, 150.0);
            Assert.Equal(45.0, Ore(ship), 9);
        }

        [Fact]
        public void AfterAWrite_AChangeThatIsDueKeepsItsTime()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            module.P.nextChangepoint = 120.0;
            module.Now = 140.0;
            ship[0].resources[0].amount = 5.0;
            BackgroundResourceBridge.TakeOverAmounts(Fake(), module, null, ship, 140.0);
            Assert.Equal(new[] { "dirty" }, module.Calls);
            Assert.Equal(120.0, module.P.nextChangepoint);
            Assert.Equal(5.0, module.P.Tank.Amount);
        }

        [Fact]
        public void SkipSpan_ProducesUpToTheJump_AndNothingOverIt()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            module.P.nextChangepoint = 280.0;
            module.Now = 100000.0;
            Assert.True(BackgroundResourceBridge.SkipSpan(Fake(), module, null, ship, 120.0, 100000.0));
            Assert.Equal(20.0, Ore(ship), 9);
            Assert.Equal(100000.0, module.P.lastUpdate, 9);
            // The old change at 280 must leave the mod's queue, or its next step goes back in time.
            Assert.Equal(new[] { "dirty", "queue" }, module.Calls);

            module.RunDueChange();
            Settle(module, ship, 100010.0);
            Assert.Equal(25.0, Ore(ship), 9);
        }

        [Fact]
        public void SkipSpan_BackwardsOrNotStarted_DoesNothing()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            Assert.False(BackgroundResourceBridge.SkipSpan(Fake(), module, null, ship, 200.0, 150.0));
            module.P.lastUpdate = 0.0;
            Assert.False(BackgroundResourceBridge.SkipSpan(Fake(), module, null, ship, 200.0, 300.0));
            Assert.Empty(module.Calls);
        }

        // ------------------------------------------------------------ vessel nodes

        /// <summary>A vessel node as the mod 0.3.4 saves it (ResourceProcessor.Save,
        /// ResourceInventory.Save, ResourceConverter.Save).</summary>
        private static ConfigNode VesselNode(double lastUpdate, double next = 900.0, double converterNext = 950.0)
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddNode("PART").AddValue("uid", "11");
            ConfigNode modules = vessel.AddNode("VESSELMODULES");
            modules.AddNode("FlightIntegrator");
            ConfigNode state = modules.AddNode("BackgroundResourceProcessor");
            state.AddValue("Initialized", "True");
            state.AddValue("lastUpdate", lastUpdate.ToString("R", ic));
            state.AddValue("nextChangepoint", next.ToString("R", ic));
            ConfigNode tank = state.AddNode("INVENTORY");
            tank.AddValue("flightId", "11");
            tank.AddValue("resourceName", "Ore");
            tank.AddValue("rate", "0.5");
            ConfigNode drill = state.AddNode("CONVERTER");
            drill.AddValue("nextChangepoint", converterNext.ToString("R", ic));
            drill.AddValue("flightId", "12");
            state.AddNode("SHADOW_STATE").AddValue("NextTerminatorEstimate", "910");
            return vessel;
        }

        private static ConfigNode State(ConfigNode vessel)
            => vessel.GetNode("VESSELMODULES").GetNode("BackgroundResourceProcessor");

        [Fact]
        public void Strip_DropsTheStateOfAnOlderSave_AndKeepsItsOwn()
        {
            ConfigNode own = VesselNode(400.0);
            Assert.False(BackgroundResourceBridge.StripStaleState(own, 400.0));
            Assert.NotNull(State(own));

            ConfigNode old = VesselNode(400.0);
            Assert.True(BackgroundResourceBridge.StripStaleState(old, 460.0));
            Assert.Null(State(old));
            Assert.NotNull(old.GetNode("VESSELMODULES").GetNode("FlightIntegrator"));

            ConfigNode empty = VesselNode(400.0);
            State(empty).ClearNodes();
            Assert.False(BackgroundResourceBridge.StripStaleState(empty, 460.0));
            Assert.False(BackgroundResourceBridge.StripStaleState(new ConfigNode("VESSEL"), 460.0));
        }

        [Fact]
        public void Remap_CarriesNewPartIdsIntoTanksAndConverters()
        {
            ConfigNode vessel = VesselNode(400.0);
            int n = BackgroundResourceBridge.RemapFlightIds(vessel,
                new Dictionary<uint, uint> { { 11u, 1011u }, { 12u, 1012u } });
            Assert.Equal(2, n);
            Assert.Equal("1011", State(vessel).GetNode("INVENTORY").GetValue("flightId"));
            Assert.Equal("1012", State(vessel).GetNode("CONVERTER").GetValue("flightId"));
            Assert.Equal(0, BackgroundResourceBridge.RemapFlightIds(vessel, new Dictionary<uint, uint>()));
            Assert.Equal(0, BackgroundResourceBridge.RemapFlightIds(new ConfigNode("VESSEL"),
                new Dictionary<uint, uint> { { 11u, 1u } }));
        }

        [Fact]
        public void ShiftSpawnState_MovesEveryClockByTheJumpedTime()
        {
            ConfigNode vessel = VesselNode(400.0, double.PositiveInfinity);
            double removed = BackgroundResourceBridge.ShiftSpawnState(vessel, last => last == 400.0 ? 5000.0 : -1.0);
            Assert.Equal(5000.0, removed);
            Assert.Equal("5400", State(vessel).GetValue("lastUpdate"));
            Assert.Equal(double.PositiveInfinity.ToString("R", ic), State(vessel).GetValue("nextChangepoint"));
            Assert.Equal("5950", State(vessel).GetNode("CONVERTER").GetValue("nextChangepoint"));
            Assert.Null(State(vessel).GetNode("SHADOW_STATE"));
        }

        [Fact]
        public void ShiftSpawnState_NoJump_LeavesTheNodeAlone()
        {
            ConfigNode vessel = VesselNode(400.0);
            string before = vessel.ToString();
            Assert.Equal(0.0, BackgroundResourceBridge.ShiftSpawnState(vessel, last => 0.0));
            Assert.Equal(before, vessel.ToString());
        }

        [Fact]
        public void Drone_AcceptsTheModsVesselModule()
        {
            var vesselModules = new List<string>(CameraDrone.ExpectedVesselModules) { "BackgroundResourceProcessor" };
            Assert.Empty(CameraDrone.DescribeModuleProblems(CameraDrone.ExpectedStockPartModules, vesselModules));
            vesselModules.Add("SomethingElse");
            Assert.Equal(new[] { "unexpected-vessel-module=SomethingElse" },
                CameraDrone.DescribeModuleProblems(CameraDrone.ExpectedStockPartModules, vesselModules));
        }
    }
}
