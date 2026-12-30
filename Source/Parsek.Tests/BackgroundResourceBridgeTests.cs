using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Background Resource Processing: the tanks of an unloaded ship are settled before a route
    /// touches them, a time jump is working time, and a ship put back keeps a state that is its own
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
            /// <summary>When the drill's input runs out.</summary>
            public double InputLastsTo = double.PositiveInfinity;
            /// <summary>Seconds between changes of rates that change nothing (day and night).</summary>
            public double IdleChangeEvery = double.PositiveInfinity;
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

            /// <summary>The mod's own next step: a drill of 0.5 a second that rests on a full tank or
            /// without input.</summary>
            internal void OnChangepoint(double at)
            {
                Calls.Add("change@" + at.ToString("R", ic));
                processor.RecordProtoInventories(null);
                bool idle = !processor.UpdateState(at, true) && !isDirty && at < InputLastsTo;
                if (idle && double.IsPositiveInfinity(IdleChangeEvery)) return;
                isDirty = false;
                bool rests = processor.Tank.Full || at >= InputLastsTo;
                processor.Tank.Rate = rests ? 0.0 : 0.5;
                processor.nextChangepoint = rests ? double.PositiveInfinity
                    : Math.Min(Math.Min(at + (TankSize - processor.Tank.Amount) / 0.5, InputLastsTo), at + IdleChangeEvery);
            }

            public void RunDueChange() => OnChangepoint(processor.nextChangepoint);
        }

        private static class FakeDispatcher
        {
            public static void UnregisterChangepointCallbacks(FakeModule module) => module.Calls.Add("unregister");
        }

        private static BackgroundResourceBridge.Members Fake()
            => BackgroundResourceBridge.Members.Read(typeof(FakeModule), typeof(FakeProcessor), typeof(FakeInventory),
                typeof(FakeDispatcher));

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
            double ut)
        {
            module.Now = ut;
            return BackgroundResourceBridge.SettleModule(Fake(), module, null, ut);
        }

        [Fact]
        public void Members_AreAllFound_AndAMissingOneTurnsTheBridgeOff()
        {
            Assert.True(Fake().Complete);
            Assert.False(BackgroundResourceBridge.Members.Read(typeof(FakeModule), null, typeof(FakeInventory),
                typeof(FakeDispatcher)).Complete);
            Assert.False(BackgroundResourceBridge.Members.Read(typeof(FakeModule), typeof(FakeProcessor), null,
                typeof(FakeDispatcher)).Complete);
            Assert.False(BackgroundResourceBridge.Members.Read(typeof(FakeModule), typeof(FakeProcessor),
                typeof(FakeInventory), null).Complete);
            Assert.False(BackgroundResourceBridge.Members.Read(
                typeof(FakeProcessor), typeof(FakeProcessor), typeof(FakeInventory), typeof(FakeDispatcher)).Complete);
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
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.Settled, Settle(module, 140.0));
            Assert.Equal(30.0, Ore(ship), 9);
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.UpToDate, Settle(module, 140.0));
            Assert.Equal(30.0, Ore(ship), 9);
            Assert.Empty(module.Calls);
        }

        [Fact]
        public void Settle_NeverStepsBack_AndLeavesAShipTheModHasNotStarted()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.UpToDate, Settle(module, 99.5));
            module.P.lastUpdate = 0.0;
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.UpToDate, Settle(module, 5000.0));
            Assert.Equal(10.0, Ore(ship), 9);
        }

        [Fact]
        public void Settle_AShipFromALaterTime_StartsProducingNow()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.ClockWasAhead, Settle(module, 40.0));
            Assert.Equal(10.0, Ore(ship), 9);
            module.RunDueChange();
            Settle(module, 50.0);
            Assert.Equal(15.0, Ore(ship), 9);
        }

        [Fact]
        public void Settle_AfterAJump_RunsTheDueChangesEachAtItsTime()
        {
            // The input lasts to 120: 10 more, however long the jump was.
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            module.InputLastsTo = module.P.nextChangepoint = 120.0;
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.Settled, Settle(module, 100000.0));
            Assert.Equal(20.0, Ore(ship), 9);
            // The mod's own entry for the change goes before it runs, or it would run twice.
            Assert.Equal(new[] { "unregister", "change@120" }, module.Calls);
            Assert.Equal(100000.0, module.P.lastUpdate);
        }

        [Fact]
        public void ARouteThatLoadsRightAfterAJump_MakesNothingFromNothing()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            module.InputLastsTo = module.P.nextChangepoint = 120.0;
            Settle(module, 100000.0);
            ship[0].resources[0].amount -= 5.0;
            Assert.True(BackgroundResourceBridge.TakeOverAmounts(Fake(), module, null, ship, 100000.0));
            module.RunDueChange();
            Assert.Equal(15.0, Ore(ship), 9);
        }

        [Fact]
        public void ADueChangeThatNeverGoes_IsTriedTwice()
        {
            // The fake leaves its next change where it is when nothing changed.
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            module.P.nextChangepoint = 120.0;
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.ChangeDue, Settle(module, 100000.0));
            Assert.Equal(new[] { "unregister", "change@120", "unregister", "change@120" }, module.Calls);
        }

        [Fact]
        public void MoreDueChangesThanOneSettleRuns_AWriteLeavesThemToTheMod()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship, rate: 0.5);
            module.IdleChangeEvery = 0.1;
            module.P.nextChangepoint = 100.1;
            module.InputLastsTo = 130.0;
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.ChangeDue, Settle(module, 100000.0));
            Assert.Equal(20.0, Ore(ship), 3);
            Assert.True(module.P.nextChangepoint < 121.0);

            ship[0].resources[0].amount -= 5.0;
            module.Calls.Clear();
            Assert.False(BackgroundResourceBridge.TakeOverAmounts(Fake(), module, null, ship, 100000.0));
            Assert.Empty(module.Calls);
            // The rest of the changes, by the mod: 5 more to 130, from the tank the route left.
            while (module.P.nextChangepoint <= 100000.0) module.RunDueChange();
            Assert.Equal(20.0, Ore(ship), 3);
        }

        [Fact]
        public void Settle_FinishesASolveInFlightFirst()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship);
            module.RateOfPendingSolve = 0.0;
            Settle(module, 140.0);
            Assert.Equal(10.0, Ore(ship), 9);
        }

        [Fact]
        public void Settle_ThatFillsTheTank_HasTheRatesSolvedAgain()
        {
            // 0.005 s before the tank is full the step already takes it as full. The mod's own step
            // then sees no change any more and would keep the old rate.
            FakeModule module = Module(out List<ProtoPartSnapshot> ship, ore: 90.0);
            module.P.nextChangepoint = 120.0;
            Settle(module, 119.995);
            Assert.Equal(TankSize, Ore(ship), 9);
            Assert.Equal(new[] { "dirty", "queue" }, module.Calls);
            module.RunDueChange();
            Assert.Equal(0.0, module.P.Tank.Rate);
        }

        [Fact]
        public void AfterAnUnload_TheModStepsTheNewTanksAndLosesNothing()
        {
            // The mod linked the tanks once; stock made a new ProtoVessel when the ship unloaded.
            FakeModule module = Module(out List<ProtoPartSnapshot> old);
            List<ProtoPartSnapshot> ship = Ship(10.0);
            module.P.Ship = ship;
            BackgroundResourceBridge.LinkAfterUnload(Fake(), module, null);
            Assert.Same(ship[0].resources[0], module.P.Tank.Snapshot);
            Assert.Equal(10.0, Ore(ship), 9);

            // One step of the mod's own, then one of Parsek's.
            module.P.UpdateState(120.0, true);
            Settle(module, 140.0);
            Assert.Equal(30.0, Ore(ship), 9);
            Assert.Equal(10.0, Ore(old), 9);
            Assert.Equal(2, module.P.Links);
        }

        [Fact]
        public void AfterAWrite_ADrillThatRestedOnFullTanksStartsAgain()
        {
            FakeModule module = Module(out List<ProtoPartSnapshot> ship, ore: TankSize, rate: 0.0);
            Settle(module, 140.0);
            ship[0].resources[0].amount = 40.0;
            BackgroundResourceBridge.TakeOverAmounts(Fake(), module, null, ship, 140.0);
            Assert.Equal(new[] { "dirty", "queue" }, module.Calls);
            module.RunDueChange();
            Assert.Equal(0.5, module.P.Tank.Rate);
            Settle(module, 150.0);
            Assert.Equal(45.0, Ore(ship), 9);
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
